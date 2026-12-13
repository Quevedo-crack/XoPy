using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace XoPy;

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

    /// <summary>Tarea programada con privilegios máximos que arranca XoPy en segundo plano.</summary>
    public const string TaskName = "XoPyInicio";

    public static bool IsElevated()
    {
        try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { return false; }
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
            proceso.WaitForExit(15000);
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

                    // Una sola línea por mensaje: el cliente no tiene que cerrar la tubería para que se le conteste.
                    var json = await reader.ReadLineAsync().ConfigureAwait(false);
                    var request = json is null ? null : StartupRequest.FromJson(json);
                    if (request is null) continue;

                    // La tubería la puede usar cualquier proceso del mismo usuario, esté o no elevado.
                    // Borrar archivos o fijar un script que la instancia elevada ejecutará NO se acepta
                    // por aquí: no se contesta, y el cliente abre su propia ventana con sus permisos.
                    if (request.Operation == OperationType.Delete || !string.IsNullOrWhiteSpace(request.CompletionScript))
                    {
                        FileLog.Write("Tubería: petición rechazada (borrado o script al terminar no se aceptan por IPC)");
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

    private static bool LanzarVentanaAparte(StartupRequest request)
    {
        try
        {
            var info = new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false };
            foreach (var arg in request.RawArgs) info.ArgumentList.Add(arg);
            return Process.Start(info) is not null;
        }
        catch { return false; }
    }
}

internal static class IpcClient
{
    /// <summary>
    /// Entrega la petición a la instancia elevada y espera su confirmación. Devuelve false si nadie contesta.
    /// </summary>
    public static bool Send(StartupRequest request)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Ipc.PipeName, PipeDirection.InOut);
            client.Connect(1500);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);
            writer.WriteLine(request.ToJson());
            writer.Flush();

            var reply = reader.ReadLineAsync();
            if (!reply.Wait(TimeSpan.FromSeconds(10))) return false;
            return string.Equals(reply.Result?.Trim(), Ipc.Ack, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }
}
