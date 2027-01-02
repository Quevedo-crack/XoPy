using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace XoPy;

/// <summary>
/// QUIÉN TIENE EL ARCHIVO ABIERTO.
///
/// «El archivo está siendo usado por otro programa» no sirve de nada: el usuario se queda
/// mirando el cuadro sin saber a qué ventana ir. Windows sabe perfectamente quién lo tiene
/// cogido —lo usa el instalador de Windows para pedirte que cierres el Word antes de
/// actualizar— y lo cuenta a través del ADMINISTRADOR DE REINICIO (rstrtmgr.dll). Aquí se
/// le pregunta y se devuelve la lista de programas con su nombre y su número de proceso,
/// para poder decir «lo tiene abierto: VLC (14032)» en vez de «otro programa».
///
/// Todo va envuelto en try/catch: si la API no estuviera disponible o fallara, se devuelve
/// una lista vacía y el mensaje se queda como estaba. Nunca puede tumbar una copia.
/// </summary>
internal static class LockFinder
{
    private const int RmRebootReasonNone = 0;
    private const int CchRmMaxAppName = 255;
    private const int CchRmMaxSvcName = 63;
    private const int ErrorMoreData = 234;

    [StructLayout(LayoutKind.Sequential)]
    private struct RmUniqueProcess
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RmProcessInfo
    {
        public RmUniqueProcess Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchRmMaxAppName + 1)]
        public string strAppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchRmMaxSvcName + 1)]
        public string strServiceShortName;

        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;

        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle,
        uint nFiles, string[] rgsFilenames,
        uint nApplications, RmUniqueProcess[]? rgApplications,
        uint nServices, string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded,
        ref uint pnProcInfo, [In, Out] RmProcessInfo[]? rgAffectedApps, ref uint lpdwRebootReasons);

    /// <summary>
    /// Programas que tienen abierto <paramref name="path"/>, con el formato «Nombre (1234)».
    /// Lista vacía si no hay ninguno, si el archivo no existe o si Windows no contesta.
    /// </summary>
    public static List<string> WhoHasIt(string? path)
    {
        var holders = new List<string>();
        if (string.IsNullOrWhiteSpace(path)) return holders;

        uint session = 0;
        var started = false;
        try
        {
            var key = Guid.NewGuid().ToString("N");
            if (RmStartSession(out session, 0, key) != 0) return holders;
            started = true;

            if (RmRegisterResources(session, 1, new[] { path }, 0, null, 0, null) != 0) return holders;

            uint needed = 0;
            uint count = 0;
            uint reasons = 0;
            var result = RmGetList(session, out needed, ref count, null, ref reasons);
            if (result != ErrorMoreData) return holders;      // 0 = nadie lo tiene abierto
            if (needed == 0) return holders;

            // Un poco de margen: entre la consulta y la segunda llamada puede abrirlo alguien más.
            count = needed + 4;
            var info = new RmProcessInfo[count];
            reasons = 0;
            if (RmGetList(session, out needed, ref count, info, ref reasons) != 0) return holders;

            for (var index = 0; index < count && index < info.Length; index++)
            {
                var pid = info[index].Process.dwProcessId;
                if (pid <= 0) continue;
                var name = info[index].strAppName;
                if (string.IsNullOrWhiteSpace(name))
                {
                    try { using var proceso = Process.GetProcessById(pid); name = proceso.ProcessName; }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); name = "proceso " + pid; }
                }
                var line = $"{name.Trim()} ({pid})";
                if (!holders.Contains(line, StringComparer.OrdinalIgnoreCase)) holders.Add(line);
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); /* si Windows no contesta, el mensaje se queda como estaba */ }
        finally
        {
            if (started)
            {
                try { RmEndSession(session); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
        }
        return holders;
    }

    /// <summary>
    /// Frase lista para pegar en un mensaje de error: «Lo tiene abierto VLC (14032).» o
    /// cadena vacía si no se ha podido averiguar. Si el que lo tiene es el propio XoPy se
    /// dice con todas las letras, porque entonces el fallo es nuestro y no del usuario.
    /// </summary>
    public static string Sentence(string? path)
    {
        var holders = WhoHasIt(path);
        if (holders.Count == 0) return string.Empty;

        var yo = Environment.ProcessId;
        var soyYo = holders.Any(line => line.EndsWith($"({yo})", StringComparison.Ordinal));
        if (soyYo && holders.Count == 1)
            return "Lo tiene abierto el propio XoPy (está comprobándolo): espera un momento y vuelve a intentarlo.";

        var lista = string.Join(", ", holders.Take(4));
        if (holders.Count > 4) lista += $" y {holders.Count - 4} más";
        return holders.Count == 1
            ? $"Lo tiene abierto: {lista}. Cierra ese programa y vuelve a intentarlo."
            : $"Lo tienen abierto: {lista}. Ciérralos y vuelve a intentarlo.";
    }
}
