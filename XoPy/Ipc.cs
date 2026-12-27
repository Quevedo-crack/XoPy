using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace XoPy;

/// <summary>Resultado de entregar una petición a la instancia en segundo plano.</summary>
internal enum ResultadoEnvio { Entregado, Rechazado, OtraCopia, SinRespuesta, Fallido }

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
    /// <summary>La petición se aceptó pero AÚN no se ha procesado (cola de la ventana). No se reenvía.</summary>
    public const string EnCurso = "XOPY-EN-CURSO";
    /// <summary>La instancia recibió la petición pero NO pudo procesarla. No es un éxito.</summary>
    public const string Error = "XOPY-ERROR";

    /// <summary>Tarea programada con privilegios máximos que arranca XoPy en segundo plano.</summary>
    public const string TaskName = "XoPyInicio";

    /// <summary>
    /// Ruta del .exe de ESTA copia para autenticar la tubería. Application.ExecutablePath puede fallar fuera de la
    /// aplicación (por ejemplo, en el host de pruebas): en ese caso se usa la ruta del proceso.
    /// </summary>
    public static string RutaPropia()
    {
        try { return Application.ExecutablePath; }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return Environment.ProcessPath ?? string.Empty; }
    }

    public static bool IsElevated()
    {
        try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>
    /// Órdenes que NUNCA se ejecutan a través de un proceso sin elevar: borrar,
    /// capturas, autopruebas e interruptores que solo sirven a la línea de comandos del instalador.
    /// Se revisan los argumentos crudos, porque la ventana aparte los reenvía a un proceso hijo elevado.
    /// </summary>
    public static bool EsPeticionPeligrosa(StartupRequest request)
    {
        if (request.Operation == OperationType.Delete) return true;
        if (request.Screenshot) return true;
#if XOPY_AUTOPRUEBAS
        if (request.EnAutopruebas || request.SelfTestRepeat || request.SelfTestCancel) return true;
#endif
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

    /// <summary>
    /// P1 (2): una petición que llega por la TUBERÍA no puede imponer opciones peligrosas. Se quitan (y
    /// se devuelve la lista de lo quitado, para el registro):
    ///   · sobrescribir (Overwrite, OverwriteOlder, OverwriteSmaller): la ventana elevada NO puede sobrescribir
    ///     por orden de la tubería, porque el proceso elevado escribe en rutas que el usuario no tocaría. Se
    ///     degrada a «Preguntar», y la ventana elevada decide archivo por archivo.
    ///   · «Preguntar», «Saltar» y «Renombrar» se conservan tal cual (son las políticas seguras);
    ///   · «saltar archivos bloqueados» (CopyLockedFiles): nunca se activa por tubería;
    ///   · borrado seguro (SecureDeletePasses) y motor (Engine): los fija la ventana;
    ///   · destinos extra: solo se aceptan los que la ventana ya tiene guardados.
    /// Así la instancia normal sigue pudiendo pedir copias normales (destino, sobrescribir, mover con
    /// confirmación), sin que una petición ajena cambie la protección de la ventana elevada.
    /// </summary>
    public static List<string> SaneaPeticionTuberia(StartupRequest request, IEnumerable<string> destinosGuardados)
    {
        var quitados = new List<string>();
        if (request.Conflict is ConflictPolicy.Overwrite or ConflictPolicy.OverwriteOlder or ConflictPolicy.OverwriteSmaller)
        {
            quitados.Add("conflicto " + request.Conflict + " (pasa a Preguntar)");
            request.Conflict = ConflictPolicy.Ask;
        }
        if (request.CopyLockedFiles)
        {
            quitados.Add("archivos bloqueados");
            request.CopyLockedFiles = false;
        }
        if (request.SecureDeletePasses is not null)
        {
            quitados.Add("borrado seguro");
            request.SecureDeletePasses = null;
        }
        if (request.Engine is not null)
        {
            quitados.Add("motor");
            request.Engine = null;
        }
        var guardados = new HashSet<string>(destinosGuardados ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var extras = (request.ExtraDestinations ?? new List<string>()).Where(guardados.Contains).ToList();
        if (extras.Count != (request.ExtraDestinations?.Count ?? 0))
            quitados.Add("destinos extra no guardados");
        request.ExtraDestinations = extras;
        return quitados;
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
                try { proceso.Kill(true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                return false;
            }
            return proceso.ExitCode == 0;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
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

    // AUDITORÍA 3.1.3 (P1 4): creación de la PRIMERA instancia de la tubería. Sin esta marca, otro proceso del
    // mismo usuario podía crear antes la tubería y recibir las peticiones de los clientes. Con ella, si el nombre
    // ya existe, la creación falla y no se atiende nada (se registra y se reintenta más tarde).
    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateNamedPipeW(string lpName, uint dwOpenMode, uint dwPipeMode, uint nMaxInstances,
        uint nOutBufferSize, uint nInBufferSize, uint nDefaultTimeOut, ref SecurityAttributes lpSecurityAttributes);

    private const uint PipeAccessDuplex = 0x3;
    private const uint FileFlagFirstPipeInstance = 0x00080000;
    private const uint FileFlagOverlapped = 0x40000000;

    /// <summary>Crea la instancia de la tubería con los mismos permisos y marca «primera instancia».</summary>
    internal static NamedPipeServerStream CrearInstanciaPrimera(string nombre = Ipc.PipeName)
    {
        var descriptor = CrearPermisos().GetSecurityDescriptorBinaryForm();
        var fijado = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var atributos = new SecurityAttributes
            {
                nLength = Marshal.SizeOf<SecurityAttributes>(),
                lpSecurityDescriptor = fijado.AddrOfPinnedObject(),
                bInheritHandle = false,
            };
            var handle = CreateNamedPipeW(@"\\.\pipe\" + nombre,
                PipeAccessDuplex | FileFlagOverlapped | FileFlagFirstPipeInstance,
                0, 1, 1024, 1024, 0, ref atributos);
            if (handle == new IntPtr(-1))
                throw new IOException("La tubería ya existe (otro proceso la creó antes). Error " + Marshal.GetLastWin32Error());
            return new NamedPipeServerStream(PipeDirection.InOut, true, false, new SafePipeHandle(handle, true));
        }
        finally
        {
            fijado.Free();
        }
    }

    /// <summary>Último error del servidor de la tubería (para no repetir el mismo en el registro).</summary>
    private static string? _ultimoErrorServidor;

    // ─── PERMISOS DEL CLIENTE (3.1.3 P1 / 3.1.4) ───────────────────────────────────────────────────
    // La instancia elevada copia con privilegios de administrador. Una petición por tubería puede venir de otro
    // proceso del mismo usuario (la comprobación de la ruta del .exe no basta: quien la envía podría no tener
    // permiso sobre la carpeta de destino ni sobre el origen). Para las rutas NO protegidas, la ventana elevada
    // solo acepta lo que el CLIENTE podría hacer por sí mismo: se comprueba con su identidad (RunAsClient).
    // Las rutas protegidas no se tocan aquí: ya piden confirmación en la ventana (ConfirmarDestinoProtegido).

    /// <summary>
    /// Primera ruta no protegida que el cliente no puede usar, o null si todas están permitidas.
    /// Función pura (las comprobaciones de acceso se pasan como delegados) para poder probarla.
    /// Un origen debe poder leerse; en «mover», además, poder escribirse su carpeta (para borrarlo);
    /// un destino debe poder escribirse.
    /// </summary>
    internal static string? DenegarRutasNoPermitidas(StartupRequest request, Func<string, bool> puedeLeer,
        Func<string, bool> puedeEscribir, Func<string, bool> protegida)
    {
        foreach (var origen in request.Paths ?? new List<string>())
        {
            if (string.IsNullOrWhiteSpace(origen) || protegida(origen)) continue;
            if (!puedeLeer(origen)) return origen;
            if (request.Operation == OperationType.Move)
            {
                var carpeta = Path.GetDirectoryName(origen);
                if (string.IsNullOrEmpty(carpeta) || !puedeEscribir(carpeta)) return origen;
            }
        }
        var destinos = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.Destination)) destinos.Add(request.Destination!);
        destinos.AddRange(request.ExtraDestinations ?? new List<string>());
        foreach (var destino in destinos)
        {
            if (string.IsNullOrWhiteSpace(destino) || protegida(destino)) continue;
            if (!puedeEscribir(destino)) return destino;
        }
        return null;
    }

    /// <summary>
    /// Comprobación real, con la identidad del cliente de la tubería. Cualquier fallo al comprobar cuenta como
    /// denegado (se cierra por defecto). Devuelve la primera ruta denegada, o null.
    /// </summary>
    internal static string? ComprobarComoCliente(NamedPipeServerStream servidor, StartupRequest request)
    {
        string? denegada = null;
        try
        {
            servidor.RunAsClient(() => denegada = DenegarRutasNoPermitidas(request, PuedeLeerComoCliente,
                PuedeEscribirComoCliente, RutasProtegidas.EsProtegida));
        }
        catch (Exception ex)
        {
            FileLog.Write("Tubería: no se pudieron comprobar los permisos del cliente: " + ex.Message);
            return request.Destination ?? string.Empty;
        }
        return denegada;
    }

    /// <summary>Lee la ruta con la identidad actual (la del cliente, dentro de RunAsClient). Inexistente = no es un fallo de permisos.</summary>
    internal static bool PuedeLeerComoCliente(string ruta)
    {
        try
        {
            if (File.Exists(ruta))
            {
                using var flujo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return true;
            }
            if (Directory.Exists(ruta))
            {
                using var entradas = Directory.EnumerateFileSystemEntries(ruta).GetEnumerator();
                entradas.MoveNext();
                return true;
            }
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return true; }
    }

    /// <summary>
    /// Escribe en la carpeta con la identidad actual: crea y borra (al cerrar) un fichero temporal. Si la carpeta
    /// no existe todavía, se comprueba la más cercana que sí existe (la que habría que crear dentro).
    /// </summary>
    internal static bool PuedeEscribirComoCliente(string carpeta)
    {
        try
        {
            var existente = carpeta;
            while (!string.IsNullOrEmpty(existente) && !Directory.Exists(existente))
                existente = Path.GetDirectoryName(existente);
            if (string.IsNullOrEmpty(existente)) return false;
            var prueba = Path.Combine(existente, "." + Guid.NewGuid().ToString("N") + ".xopy-permiso");
            using (new FileStream(prueba, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return false; }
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
                    using var server = CrearInstanciaPrimera();
                    await server.WaitForConnectionAsync().ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
                    using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };

                    // Solo atiende a la MISMA copia de XoPy (mismo .exe) que tiene la ventana. Cualquier otro
                    // programa del mismo usuario, aunque hable el protocolo, recibe un no.
                    var cliente = RutaDelCliente(server.SafePipeHandle.DangerousGetHandle());
                    if (cliente is null || !MismaRuta(cliente, Ipc.RutaPropia()))
                    {
                        FileLog.Write("Tubería: petición de otro programa u otra copia de XoPy (no atendida)");
                        try { await writer.WriteLineAsync(Ipc.OtraCopia).ConfigureAwait(false); await DrenarAsync(server); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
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
                        try { await writer.WriteLineAsync(Ipc.Rechazo).ConfigureAwait(false); await DrenarAsync(server); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                        continue;
                    }
                    // P1 (2): opciones peligrosas que no vienen de la ventana elevada se quitan antes de nada.
                    var quitados = Ipc.SaneaPeticionTuberia(request, form.DestinosExtraGuardados());
                    if (quitados.Count > 0)
                        FileLog.Write("Tubería: opciones no aceptadas por esta vía y quitadas: " + string.Join(", ", quitados));

                    // Borrar, capturas o interruptores de instalación NO se aceptan por aquí.
                    // Se responde «rechazado» y el cliente NO pide UAC: antes el rechazo sin respuesta acababa en
                    // un aviso de UAC que, si se aceptaba, ejecutaba la orden elevada.
                    if (Ipc.EsPeticionPeligrosa(request))
                    {
                        FileLog.Write("Tubería: petición rechazada (orden que solo se acepta desde la ventana)");
                        try { await writer.WriteLineAsync(Ipc.Rechazo).ConfigureAwait(false); await DrenarAsync(server); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                        continue;
                    }

                    // PERMISOS DEL CLIENTE (3.1.3 P1): las rutas no protegidas solo se usan si el cliente podría usarlas.
                    // Se comprueba con su identidad, antes de registrar la petición y de tocar nada.
                    var sinPermiso = ComprobarComoCliente(server, request);
                    if (sinPermiso is not null)
                    {
                        FileLog.Write("Tubería: petición rechazada: el cliente no tiene permiso sobre una ruta no protegida (" + sinPermiso + ").");
                        try { await writer.WriteLineAsync(Ipc.Rechazo).ConfigureAwait(false); await DrenarAsync(server); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                        continue;
                    }

                    // IDEMPOTENCIA (C-08): un reintento de una petición ya conocida recibe su resultado sin repetir la orden.
                    var id = request.RequestId ?? string.Empty;
                    if (id.Length > 0 && Recordadas.TryGetValue(id, out var conocida))
                    {
                        FileLog.Write("Tubería: reintento de una petición ya conocida (no se repite).");
                        try { await writer.WriteLineAsync(RespuestaPara(conocida.Estado)).ConfigureAwait(false); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                        await DrenarAsync(server);
                        continue;
                    }
                    if (id.Length > 0) Recordar(id, EstadoPeticion.EnCurso);

                    // ACK SOLO CON ACEPTACIÓN REAL. Un fallo del manejador se responde como error, no como OK.
                    // Si la ventana tarda más de 8 s, la petición sigue en cola: se responde «en curso» y el
                    // resultado queda anotado para los reintentos.
                    var estado = EstadoPeticion.Error;
                    try
                    {
                        // P1 (2): mover desde fuera exige confirmación en la ventana elevada. Si el usuario
                        // dice que no, la petición se da por atendida y no se mueve nada.
                        if (request.Operation == OperationType.Move && !await form.ConfirmarMoverDesdeTuberiaAsync(request))
                        {
                            FileLog.Write("Tubería: movimiento no confirmado en la ventana; no se mueve nada.");
                            // Respuesta HONESTA: no se hizo nada, así que no es un «hecho» (ni un ACK). El cliente
                            // sin elevar muestra el aviso «no ha aceptado la orden» y no abre ninguna ventana.
                            estado = EstadoPeticion.Error;
                            if (id.Length > 0) Recordar(id, estado);
                            try { await writer.WriteLineAsync(Ipc.Rechazo).ConfigureAwait(false); await DrenarAsync(server); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                            await DrenarAsync(server);
                            continue;
                        }
                        if (request.SeparateWindow)
                        {
                            // Una ventana aparte se abre con un proceso HIJO de esta instancia elevada: hereda la
                            // elevación, así que no hay UAC. No se mezcla con la lista principal.
                            estado = LanzarVentanaAparte(request) ? EstadoPeticion.Hecho : EstadoPeticion.Error;
                        }
                        else if (!form.IsDisposed)
                        {
                            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                            form.BeginInvoke(new Action(() =>
                            {
                                var ok = false;
                                try { form.HandleExternalRequest(request); ok = true; }
                                catch (Exception ex) { FileLog.Write("Tubería: la ventana no pudo procesar la petición: " + ex.Message); }
                                finally { done.TrySetResult(ok); }
                            }));
                            var llego = await Task.WhenAny(done.Task, Task.Delay(8000)).ConfigureAwait(false) == done.Task;
                            if (llego)
                            {
                                estado = await done.Task.ConfigureAwait(false) ? EstadoPeticion.Hecho : EstadoPeticion.Error;
                            }
                            else
                            {
                                estado = EstadoPeticion.EnCurso;
                                if (id.Length > 0)
                                    _ = done.Task.ContinueWith(t => Recordar(id, t.Result ? EstadoPeticion.Hecho : EstadoPeticion.Error),
                                        TaskScheduler.Default);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        FileLog.Write("Tubería: error al atender la petición: " + ex.Message);
                        estado = EstadoPeticion.Error;
                    }
                    if (id.Length > 0 && estado != EstadoPeticion.EnCurso) Recordar(id, estado);

                    try { await writer.WriteLineAsync(RespuestaPara(estado)).ConfigureAwait(false); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    await DrenarAsync(server);
                }
                catch (Exception ex)
                {
                    // DIAGNÓSTICO (3.1.4): antes este error se tragaba. Si la instancia elevada no puede abrir
                    // la tubería, los envíos del Explorador solo veían «sin respuesta» y no había rastro de por qué.
                    // Se registra cada vez que cambia la causa (sin llenar el registro: el bucle reintenta cada 0,5 s).
                    if (ex.Message != _ultimoErrorServidor)
                    {
                        _ultimoErrorServidor = ex.Message;
                        FileLog.Write("Tubería: el servidor no puede atender: " + ex.GetType().Name + ": " + ex.Message);
                    }
                    await Task.Delay(500).ConfigureAwait(false);
                }
            }
        });
    }

    /// <summary>Tamaño máximo de una petición por la tubería. Una petición real de XoPy pesa unos cientos de bytes.</summary>
    internal const int MaxPeticion = 64 * 1024;

    internal enum EstadoPeticion { EnCurso, Hecho, Error }

    private sealed record Registro(EstadoPeticion Estado, DateTime Cuando);

    /// <summary>Peticiones recientes (por RequestId). Se olvidan a los 10 minutos o al pasar de 500.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Registro> Recordadas = new();

    private static void Recordar(string id, EstadoPeticion estado)
    {
        var ahora = DateTime.UtcNow;
        Recordadas[id] = new Registro(estado, ahora);
        if (Recordadas.Count <= 500) return;
        foreach (var vieja in Recordadas.Where(par => ahora - par.Value.Cuando > TimeSpan.FromMinutes(10)).Select(par => par.Key).ToList())
            Recordadas.TryRemove(vieja, out _);
    }

    internal static string RespuestaPara(EstadoPeticion estado) => estado switch
    {
        EstadoPeticion.Hecho => Ipc.Ack,
        EstadoPeticion.EnCurso => Ipc.EnCurso,
        _ => Ipc.Error,
    };

    /// <summary>
    /// Espera ACOTADA a que el cliente lea la respuesta (antes no tenía límite: un cliente parado
    /// bloqueaba al servidor para siempre).
    /// </summary>
    private static async Task DrenarAsync(NamedPipeServerStream servidor)
    {
        try { await Task.Run(() => servidor.WaitForPipeDrain()).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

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
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return null;
        }
    }

    /// <summary>Ruta del .exe del proceso que ATIENDE la tubería (lo usa el cliente para autenticar al servidor).</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint serverProcessId);

    internal static string? RutaDelServidor(IntPtr pipe)
    {
        try
        {
            if (!GetNamedPipeServerProcessId(pipe, out var pid) || pid == 0) return null;
            return RutaDeProceso(pid);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return null;
        }
    }

    private static string? RutaDeProceso(uint pid)
    {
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

    internal static bool MismaRuta(string a, string b) =>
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
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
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
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }
}

internal static class IpcClient
{
    /// <summary>Traduce la línea de respuesta de la instancia elevada (C-08: solo «XOPY-OK» es éxito).</summary>
    internal static ResultadoEnvio InterpretarRespuesta(string? linea) => linea?.Trim() switch
    {
        Ipc.Ack => ResultadoEnvio.Entregado,
        // Aceptada y en cola: la ventana la procesará. NO se vuelve a enviar.
        Ipc.EnCurso => ResultadoEnvio.Entregado,
        Ipc.Error => ResultadoEnvio.Fallido,
        Ipc.Rechazo => ResultadoEnvio.Rechazado,
        Ipc.OtraCopia => ResultadoEnvio.OtraCopia,
        _ => ResultadoEnvio.SinRespuesta,
    };

    /// <summary>
    /// Entrega la petición a la instancia elevada y espera su respuesta. Distingue «rechazada» (la instancia
    /// está viva pero no acepta la orden: NO se debe pedir UAC) de «sin respuesta» (no hay instancia).
    /// </summary>
    /// <summary>Última excepción de un envío fallido (diagnóstico; lo muestran las pruebas si fallan).</summary>
    internal static Exception? UltimaExcepcion { get; private set; }

    public static ResultadoEnvio Send(StartupRequest request)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Ipc.PipeName, PipeDirection.InOut);
            client.Connect(1500);
            // AUTENTICACIÓN DEL SERVIDOR (3.1.3, P1 4): antes de enviar NADA (rutas, destinos, órdenes) se comprueba
            // que quien atiende la tubería es la misma copia de XoPy. Si no se puede comprobar, no se envía nada.
            var rutaServidor = IpcServer.RutaDelServidor(client.SafePipeHandle.DangerousGetHandle());
            if (string.IsNullOrEmpty(rutaServidor) || !IpcServer.MismaRuta(rutaServidor, Ipc.RutaPropia()))
            {
                FileLog.Write("Tubería: el servidor no es esta copia de XoPy; no se envía la petición.");
                return ResultadoEnvio.Fallido;
            }
            using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);
            // Mismo identificador en todos los reintentos: el servidor no repite una orden ya recibida (C-08).
            request.RequestId ??= Guid.NewGuid().ToString("N");
            // Las unidades de red asignadas no existen para la instancia elevada: se envían como UNC.
            request.Paths = request.Paths.Select(RutasDeRed.ParaElevado).ToList();
            request.Destination = request.Destination is null ? null : RutasDeRed.ParaElevado(request.Destination);
            writer.WriteLine(request.ToJson());
            writer.Flush();

            var reply = reader.ReadLineAsync();
            if (!reply.Wait(TimeSpan.FromSeconds(10))) return ResultadoEnvio.SinRespuesta;
            return InterpretarRespuesta(reply.Result);
        }
        catch (Exception ex)
        {
            // Sin respuesta (no hay instancia). Se registra el motivo: antes se tragaba y no había forma de saberlo.
            UltimaExcepcion = ex;
            FileLog.Write("Tubería: no se pudo entregar la petición: " + ex.GetType().Name + ": " + ex.Message);
            return ResultadoEnvio.SinRespuesta;
        }
    }
}
