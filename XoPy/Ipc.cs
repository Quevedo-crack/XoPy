using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace XoPy;

/// <summary>Resultado de entregar una petición a la instancia en segundo plano.</summary>
internal enum ResultadoEnvio { Entregado, Rechazado, OtraCopia, SinRespuesta }

/// <summary>
/// ARQUITECTURA DE INSTANCIA ÚNICA. XoPy tiene una sola instancia ELEVADA en segundo plano (la que arranca
/// la tarea programada XoPyInicio, con privilegios máximos, sin UAC). Todo lo demás (accesos, «Enviar a»,
/// menú contextual, Ctrl+V) es un proceso SIN elevar que entrega su petición por esta tubería. Así no hay
/// ningún aviso de UAC: el único proceso elevado es el que ya existe.
/// </summary>
internal static class Ipc
{
    public const string MutexName = @"Local\XoPy.SingleInstance.5C1A93";
    public const string PipeName = "XoPy.SingleInstance.5C1A93";

    /// <summary>Respuesta que envía la instancia que SÍ tiene la ventana en pie.</summary>
    public const string Ack = "XOPY-OK";

    /// <summary>Respuesta de la instancia elevada a una orden que no acepta por la tubería (no se pide UAC).</summary>
    public const string Rechazo = "XOPY-RECHAZADO";

    /// <summary>Respuesta a un cliente que no es la misma copia de XoPy (otro programa o un exe distinto).</summary>
    public const string OtraCopia = "XOPY-OTRA-COPIA";

    /// <summary>Tarea programada con privilegios máximos que arranca XoPy en segundo plano.</summary>
    public const string TaskName = "XoPyInicio";

    public static bool IsElevated()
    {
        try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { return false; }
    }

    /// <summary>
    /// Órdenes que NUNCA se ejecutan a través de un proceso sin elevar: borrar,
    /// capturas, autopruebas e interruptores que solo sirven a la línea de comandos del instalador.
    /// Se revisan los argumentos crudos, porque la ventana aparte los reenvía a un proceso hijo elevado.
    /// </summary>
    public static bool EsPeticionPeligrosa(StartupRequest request)
    {
        if (request.Operation == OperationType.Delete) return true;
        if (request.Screenshot || request.EnAutopruebas || request.SelfTestRepeat || request.SelfTestCancel) return true;
        foreach (var raw in request.RawArgs ?? new List<string>())
        {
            var arg = (raw ?? string.Empty).Trim();
            if (arg.StartsWith("--self-test", StringComparison.OrdinalIgnoreCase)) return true;
            if (arg.StartsWith("--screenshot", StringComparison.OrdinalIgnoreCase)) return true;
            if (arg.Equals(InstallHooks.Comando, StringComparison.OrdinalIgnoreCase)) return true;
            if (arg.Equals("--delete", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Arranca la instancia elevada en segundo plano con la tarea. No pide UAC.</summary>
    public static bool RunTask() => RunSchtasks("/Run", "/TN", TaskName);

    public static bool RunSchtasks(params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            using var proceso = Process.Start(info);
            if (proceso is null) return false;
            // Si schtasks no termina a tiempo, NO se lee el código de salida (no existe todavía):
            // se mata el proceso y se da por fallido, en vez de dar un resultado inventado.
            if (!proceso.WaitForExit(15000))
            {
                try { proceso.Kill(true); } catch { }
                return false;
            }
            return proceso.ExitCode == 0;
        }
        catch { return false; }
    }
}

internal static class IpcServer
{
    private static bool _started;

    /// <summary>
    /// La tubería se crea con permisos EXPLÍCITOS: el usuario actual (sin elevar) puede leer y escribir, y
    /// Administradores y SYSTEM tienen control total. Con la ACL por defecto, el proceso sin elevar no
    /// podía conectarse a una instancia elevada.
    /// </summary>
    private static PipeSecurity CrearPermisos()
    {
        var seguridad = new PipeSecurity();
        var usuario = WindowsIdentity.GetCurrent().User;
        if (usuario is not null)
            seguridad.AddAccessRule(new PipeAccessRule(usuario, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        seguridad.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        seguridad.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        return seguridad;
    }

    public static void Start(MainForm form)
    {
        if (_started) return;
        _started = true;

        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var server = NamedPipeServerStreamAcl.Create(Ipc.PipeName, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1024, 1024, CrearPermisos());
                    await server.WaitForConnectionAsync().ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
                    using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };

                    // Solo atiende a la MISMA copia de XoPy (mismo .exe) que tiene la ventana. Cualquier otro
                    // programa del mismo usuario, aunque hable el protocolo, recibe un no.
                    var cliente = RutaDelCliente(server.SafePipeHandle.DangerousGetHandle());
                    if (cliente is null || !MismaRuta(cliente, Application.ExecutablePath))
                    {
                        FileLog.Write("Tubería: petición de otro programa u otra copia de XoPy (no atendida)");
                        try { await writer.WriteLineAsync(Ipc.OtraCopia).ConfigureAwait(false); server.WaitForPipeDrain(); } catch { }
                        continue;
                    }

                    // Una sola línea por mensaje: el cliente no tiene que cerrar la tubería para que se le conteste.
                    // Lectura ACOTADA: un cliente que no envía nada (o envía sin parar) no bloquea el servidor
                    // ni consume memoria sin límite. Pasado el tiempo o el tamaño, la conexión se descarta.
                    var json = await LeerLineaAcotada(reader, MaxPeticion).WaitAsync(TimeSpan.FromSeconds(10))
                        .ConfigureAwait(false);
                    var request = json is null ? null : StartupRequest.FromJson(json);
                    if (request is null)
                    {
                        try { await writer.WriteLineAsync(Ipc.Rechazo).ConfigureAwait(false); server.WaitForPipeDrain(); } catch { }
                        continue;
                    }

                    // Borrar, capturas o interruptores de instalación NO se aceptan por aquí.
                    // Se responde «rechazado» y el cliente NO pide UAC: antes el rechazo sin respuesta acababa en
                    // un aviso de UAC que, si se aceptaba, ejecutaba la orden elevada.
                    if (Ipc.EsPeticionPeligrosa(request))
                    {
                        FileLog.Write("Tubería: petición rechazada (orden que solo se acepta desde la ventana)");
                        try { await writer.WriteLineAsync(Ipc.Rechazo).ConfigureAwait(false); server.WaitForPipeDrain(); } catch { }
                        continue;
                    }

                    var handled = false;
                    try
                    {
                        if (request.SeparateWindow)
                        {
                            // Una ventana aparte se abre con un proceso HIJO de esta instancia elevada: hereda la
                            // elevación, así que no hay UAC. No se mezcla con la lista principal.
                            handled = LanzarVentanaAparte(request);
                        }
                        else if (!form.IsDisposed)
                        {
                            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                            form.BeginInvoke(new Action(() =>
                            {
                                try { form.HandleExternalRequest(request); }
                                catch { }
                                finally { done.TrySetResult(true); }
                            }));
                            handled = await Task.WhenAny(done.Task, Task.Delay(8000)).ConfigureAwait(false) == done.Task;
                        }
                    }
                    catch { handled = false; }

                    if (handled)
                    {
                        try { await writer.WriteLineAsync(Ipc.Ack).ConfigureAwait(false); } catch { }
                    }
                    try { server.WaitForPipeDrain(); } catch { }
                }
                catch
                {
                    await Task.Delay(500).ConfigureAwait(false);
                }
            }
        });
    }

    /// <summary>Tamaño máximo de una petición por la tubería. Una petición real de XoPy pesa unos cientos de bytes.</summary>
    internal const int MaxPeticion = 64 * 1024;

    /// <summary>
    /// Lee una línea (hasta el salto de línea) con un límite de caracteres. Devuelve null si la conexión
    /// se cierra antes del salto (mensaje incompleto) y lanza InvalidDataException si supera el límite.
    /// </summary>
    internal static async Task<string?> LeerLineaAcotada(TextReader reader, int maximo)
    {
        var linea = new StringBuilder();
        var car = new char[1];
        while (true)
        {
            var leidos = await reader.ReadAsync(car, 0, 1).ConfigureAwait(false);
            if (leidos == 0) return null;
            if (car[0] == '\n') return linea.ToString().TrimEnd('\r');
            if (linea.Length >= maximo) throw new InvalidDataException("Petición demasiado larga para la tubería.");
            linea.Append(car[0]);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint length);

    /// <summary>Ruta del .exe del proceso que está al otro lado de la tubería (null si no se puede saber).</summary>
    private static string? RutaDelCliente(IntPtr pipe)
    {
        try
        {
            if (!GetNamedPipeClientProcessId(pipe, out var pid) || pid == 0) return null;
            var proceso = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (proceso == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(32768);
                uint size = (uint)sb.Capacity;
                return QueryFullProcessImageNameW(proceso, 0, sb, ref size) ? sb.ToString(0, (int)size) : null;
            }
            finally
            {
                CloseHandle(proceso);
            }
        }
        catch
        {
            return null;
        }
    }

    private static bool MismaRuta(string a, string b) =>
        string.Equals(NormalizarRuta(a), NormalizarRuta(b), StringComparison.OrdinalIgnoreCase);

    private static string NormalizarRuta(string ruta)
    {
        try
        {
            var completa = Path.GetFullPath(ruta);
            var sb = new StringBuilder(32768);
            var n = GetLongPathNameW(completa, sb, (uint)sb.Capacity);
            return n > 0 && n < sb.Capacity ? sb.ToString(0, (int)n) : completa;
        }
        catch
        {
            return ruta;
        }
    }

    private static bool LanzarVentanaAparte(StartupRequest request)
    {
        try
        {
            var info = new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false };
            // Los argumentos NO se reenvían tal cual: el proceso hijo los volvería a analizar (y a
            // borrar la lista que se le pase). Se quitan las rutas sueltas y la lista original, y las
            // rutas YA VALIDADAS van en una lista temporal propia de XoPy, que el hijo borra al leerla.
            var rutas = new HashSet<string>(request.Paths, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < request.RawArgs.Count; i++)
            {
                var arg = request.RawArgs[i] ?? string.Empty;
                if (arg.Equals("--lista", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("--list-file", StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    continue;
                }
                if (!arg.StartsWith("-", StringComparison.Ordinal) && rutas.Contains(arg.Trim().Trim('"'))) continue;
                info.ArgumentList.Add(arg);
            }
            if (request.Paths.Count > 0)
            {
                info.ArgumentList.Add("--lista");
                info.ArgumentList.Add(ListasTemporales.Crear(request.Paths));
            }
            return Process.Start(info) is not null;
        }
        catch { return false; }
    }
}

internal static class IpcClient
{
    /// <summary>
    /// Entrega la petición a la instancia elevada y espera su respuesta. Distingue «rechazada» (la instancia
    /// está viva pero no acepta la orden: NO se debe pedir UAC) de «sin respuesta» (no hay instancia).
    /// </summary>
    public static ResultadoEnvio Send(StartupRequest request)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Ipc.PipeName, PipeDirection.InOut);
            client.Connect(1500);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);
            // Las unidades de red asignadas no existen para la instancia elevada: se envían como UNC.
            request.Paths = request.Paths.Select(RutasDeRed.ParaElevado).ToList();
            request.Destination = request.Destination is null ? null : RutasDeRed.ParaElevado(request.Destination);
            writer.WriteLine(request.ToJson());
            writer.Flush();

            var reply = reader.ReadLineAsync();
            if (!reply.Wait(TimeSpan.FromSeconds(10))) return ResultadoEnvio.SinRespuesta;
            return reply.Result?.Trim() switch
            {
                Ipc.Ack => ResultadoEnvio.Entregado,
                Ipc.Rechazo => ResultadoEnvio.Rechazado,
                Ipc.OtraCopia => ResultadoEnvio.OtraCopia,
                _ => ResultadoEnvio.SinRespuesta,
            };
        }
        catch
        {
            return ResultadoEnvio.SinRespuesta;
        }
    }
}
