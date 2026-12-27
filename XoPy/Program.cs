using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace XoPy;

internal static class Program
{
    private static string _logPath;

    static Program()
    {
        // Usar LocalAppData que SIEMPRE es escribible, no C:\ que puede fallar por permisos
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var logDir = Path.Combine(appData, "XoPy");
        try { Directory.CreateDirectory(logDir); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        _logPath = Path.Combine(logDir, "startup.log");
    }

    /// <summary>Tamaño a partir del cual el registro de arranque rota (el anterior queda en startup.old.log).</summary>
    private const long MaxLogBytes = 512 * 1024;

    /// <summary>
    /// Cerrojo del registro: el arranque, el motor y los hilos de copia escriben a la vez. Sin él, dos
    /// escrituras podían cruzarse con la rotación (un hilo movía el archivo mientras otro lo abría).
    /// </summary>
    private static readonly object _logLock = new();

    internal static void Log(string step)
    {
        try
        {
            lock (_logLock)
            {
                // Rotación: el registro no crece sin límite. Se conserva el anterior como startup.old.log.
                var info = new FileInfo(_logPath);
                if (info.Exists && info.Length > MaxLogBytes)
                    File.Move(_logPath, Path.ChangeExtension(_logPath, ".old.log"), overwrite: true);
                File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {step}\n");
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        Log("1. Inicio Main");

        // 3.1.5 (a): antes de crear ninguna ventana, el proceso admite el arrastre y la copia del Explorador
        // (WM_DROPFILES, WM_COPYDATA, WM_COPYGLOBALDATA). Sin esto, XoPy elevado no recibe lo soltado.
        ArrastreClasico.PermitirMensajesEnProceso();

#if XOPY_AUTOPRUEBAS
        // Prueba de seguridad de datos del motor de copia (--self-test-motor <informe>): sin ventana
        // ni instancia única, para que CI la ejecute en una sola línea.
        if (args.Length >= 1 && args[0] == "--self-test-motor")
        {
            var motorReport = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "xopy-motor.txt");
            Environment.Exit(CopyEngineSelfTest.Run(motorReport));
            return;
        }

        // Prueba del arranque con Windows de la copia portable (--self-test-arranque <informe>): sin ventana.
        if (args.Length >= 1 && args[0] == "--self-test-arranque")
        {
            var arranqueReport = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "xopy-arranque.txt");
            Environment.Exit(ArranqueSelfTest.Run(arranqueReport));
            return;
        }
#endif

        try
        {
            Log("2. ApplicationConfiguration.Initialize");
            ApplicationConfiguration.Initialize();

            // Un destino relativo se resuelve contra el directorio ACTUAL del proceso. Al arrancar con
            // Windows ese directorio suele ser C:\Windows\System32: sin esto, una ruta relativa acababa
            // escribiendo en una carpeta del sistema. Se cambia a la carpeta del usuario.
            try
            {
                var actual = Environment.CurrentDirectory;
                if (CopyEngine.IsProtectedSystemFolder(actual))
                    Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

            // MODO OSCURO DE WINDOWS PARA LAS PARTES QUE PINTA EL SISTEMA. Las barras de
            // desplazamiento, los menús nativos y los bordes internos los dibuja Windows,
            // y salen BLANCOS mientras la aplicación no diga que prefiere el modo oscuro.
            // Es la franja blanca que asomaba a la derecha de las opciones avanzadas.
            // La función no tiene nombre público (solo número de orden), así que puede no
            // existir en Windows antiguos: por eso va envuelta en su try.
            // Solo si el usuario tiene puesto el tema oscuro (el de fábrica): con el tema
            // claro, unas barras negras quedarían igual de mal que las blancas de ahora.
            Log("2b. Modo oscuro del sistema");
            try
            {
                var darkTheme = true;
                try { darkTheme = new SettingsStore().Load().DarkTheme; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                if (darkTheme) NativeTheme.PreferDarkMode();
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

            Log("3. SetUnhandledExceptionMode");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            Log("4. ThreadException handler");
            Application.ThreadException += (_, e) =>
            {
                Log("6. ThreadException: " + e.Exception.GetType().Name + " - " + e.Exception.Message);
                try { File.AppendAllText(_logPath, e.Exception.ToString() + "\n"); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                try { FileLog.Write("FALLO en la ventana: " + e.Exception); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                // NADA DE CUADROS MODALES AQUÍ. Un cuadro de error se queda esperando una
                // respuesta y, mientras tanto, la ventana no atiende a nadie: el motor de
                // copia, que necesita la ventana para preguntar y para pintar el avance, se
                // queda clavado y la copia parece «lentísima» o parada del todo (pasaba con
                // dos cuadros apilados detrás de la ventana). El fallo se anota en el
                // registro y se avisa en la barra de estado, sin detener la copia.
                try { MainForm.Current?.ReportBackgroundError(e.Exception); }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            };

            Log("5. UnhandledException handler");
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                Log("7. UnhandledException: " + (e.ExceptionObject?.GetType().Name ?? "null"));
                try { File.AppendAllText(_logPath, e.ExceptionObject?.ToString() ?? "null exception object\n"); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            };

            // El instalador llama con --install-hooks: deja XoPy como copiador por defecto
            // (Ctrl+V interceptado) y guarda el arranque con Windows. Así la sustitución del
            // copiador queda activa desde la instalación, sin pasos manuales.
            if (InstallHooks.Solicitado(args))
            {
                // «--sin-arranque» / «--sin-copiador» llegan según las casillas del instalador: lo que el usuario
                // desmarcó NO se activa (antes el arranque se activaba siempre, aunque se hubiera desmarcado).
                var (copiador, arranque) = InstallHooks.Opciones(args);
                ConfigureDefaultCopier(copiador, arranque);
                if (InstallHooks.SoloBanderas(args)) return;
            }

            Log("8. StartupRequest.Parse");
            var request = StartupRequest.Parse(args);

            request.RawArgs = args.ToList();

            Log("9. Crear Mutex");
            // Un proceso sin elevar no puede abrir el mutex de la instancia elevada: cuenta como «ya abierta».
            var isFirstInstance = true;
            Mutex? mutex = null;
            try { mutex = new Mutex(true, Ipc.MutexName, out isFirstInstance); }
            catch (UnauthorizedAccessException) { isFirstInstance = false; }

            // Las autopruebas («--self-test-*») se ejecutan SIEMPRE en este proceso: nunca se entregan a
            // otra instancia ni a la tarea, porque el proceso que las lanza espera un informe que solo
            // escribe quien las ejecuta.
#if XOPY_AUTOPRUEBAS
            var autopruebas = request.EnAutopruebas;
            if (autopruebas) Log("10a. Autoprueba: se ejecuta en este proceso, sin entregar por IPC");
#else
            const bool autopruebas = false;
#endif

            if (!autopruebas && !Ipc.IsElevated())
            {
                // PROCESO SIN ELEVAR (acceso directo, menú contextual, «Enviar a», Ctrl+V): nunca abre una
                // ventana propia. Entrega la petición a la instancia elevada en segundo plano, o la arranca
                // con su tarea programada (sin UAC). Solo si nada de eso funciona se pide UAC una vez.
                Log("10e. Proceso sin elevar: entregar a la instancia en segundo plano");
                // Órdenes que solo se aceptan desde la ventana (borrar, capturas…): aquí no se
                // entregan ni se pide UAC para ellas. Antes podían acabar ejecutadas como administrador.
                if (Ipc.EsPeticionPeligrosa(request))
                {
                    Log("10d. Orden que solo se acepta desde la ventana: rechazada sin UAC");
                    MostrarAviso("Esta orden solo se acepta desde la ventana de XoPy. Ábrela desde el menú Inicio y repítela allí.");
                    return;
                }
                // EL MUTEX SE SUELTA ANTES DE ESPERAR (3.1.4). Esta instancia no elevada reintenta la entrega
                // durante decenas de segundos. Si siguiera teniendo el mutex único, la instancia elevada que
                // arranca a continuación (la tarea de inicio, con --tray) se creería «no primera»: esperaba 14 s
                // a una tubería que nadie servía y abría su ventana tarde y oculta. Registro: 23:09:29 y 23:09:37.
                try { mutex?.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                mutex = null;
                var envio = DeliverOrStartServer(request);
                if (envio == ResultadoEnvio.Entregado)
                {
                    try { mutex?.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    return;
                }
                if (envio is ResultadoEnvio.Rechazado or ResultadoEnvio.OtraCopia or ResultadoEnvio.Fallido)
                {
                    // Hay una instancia viva que no atiende esta orden (o no pudo): NO se pide UAC.
                    Log("10g. La instancia en segundo plano no atiende la orden (" + envio + "): sin UAC");
                    MostrarAviso(envio == ResultadoEnvio.OtraCopia
                        ? "La instancia de XoPy que está en segundo plano es de otra copia. Usa esa copia o ciérrala."
                        : envio == ResultadoEnvio.Fallido
                            ? "La instancia de XoPy en segundo plano recibió la orden pero no pudo procesarla. Revisa el registro de XoPy."
                            : "La instancia de XoPy en segundo plano no ha aceptado la orden.");
                    try { mutex?.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    return;
                }
                Log("10f. Sin instancia en segundo plano ni tarea: arranque elevado");
                LaunchElevatedFallback(args);
                return;
            }

            if (isFirstInstance)
            {
                // Instancia elevada que se queda en segundo plano: la tarea se mantiene al día, sin UAC.
                _ = Task.Run(() => { try { ShellIntegration.SetAutoStart(ShellIntegration.ArranqueSolicitado(new SettingsStore().Load())); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); } });
            }

            Log("10. Verificar primera instancia");
            // --multi: ventana aparte a propósito. La instancia elevada la abre con un proceso hijo, que hereda
            // la elevación; no se mete en la lista principal.
#if XOPY_AUTOPRUEBAS
            if (autopruebas)
            {
                // Sin IPC: la prueba corre aquí aunque otra instancia tenga el mutex.
            }
            else
#endif
            if (!isFirstInstance && request.SeparateWindow)
            {
                Log("10b. --multi: se abre una ventana aparte sin tocar la instancia abierta");
            }
            else if (!isFirstInstance)
            {
                Log("11. No es primera instancia, intentar IPC");
                var delivered = false;
                for (var attempt = 0; attempt < 8 && !delivered; attempt++)
                {
                    var envio = IpcClient.Send(request);
                    delivered = envio == ResultadoEnvio.Entregado;
                    if (envio is ResultadoEnvio.Rechazado or ResultadoEnvio.OtraCopia or ResultadoEnvio.Fallido) break;
                    if (!delivered) Thread.Sleep(250);
                }
                if (delivered)
                {
                    Log("12. IPC confirmado por la instancia abierta, salir");
                    try { mutex?.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    return;
                }
                Log("12b. La instancia anterior no responde: se abre esta ventana igualmente");
            }

            Log("13. Crear MainForm");
            using var form = new MainForm(request);

            Log("14. Iniciar IpcServer");
            // La ventana aparte NO escucha: la tubería es de uno en uno y, si la robara,
            // los pegados del Explorador dejarían de llegar a la ventana principal.
            if (!autopruebas && (isFirstInstance || !request.SeparateWindow)) IpcServer.Start(form);

            Log("15. Application.Run");
            Application.Run(form);

            Log("16. Application.Run terminó");
            GC.KeepAlive(mutex);
        }
        catch (Exception ex)
        {
            Log("FATAL: " + ex.GetType().FullName + " - " + ex.Message);
            Log("FATAL StackTrace: " + ex.StackTrace);
            AvisoSeguro("XoPy no pudo iniciar: " + ex.Message, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Aviso que SIEMPRE llega al usuario: primero con la estética de XoPy; si esa ventana falla
    /// (por ejemplo, al arrancar), con el cuadro nativo de Windows. Nunca se traga el mensaje en silencio.
    /// </summary>
    internal static void AvisoSeguro(string texto, MessageBoxIcon icono)
    {
        try
        {
            XoMessage.Show(texto, "XoPy", MessageBoxButtons.OK, icono);
            return;
        }
        catch (Exception ex)
        {
            Log("Aviso con la ventana de XoPy fallido, se usa el de Windows: " + ex.Message);
        }
        try
        {
            MessageBox.Show(texto, "XoPy", MessageBoxButtons.OK, icono);
        }
        catch (Exception ex)
        {
            Log("Aviso de Windows fallido: " + ex.Message);
        }
    }

    /// <summary>
    /// Entrega la petición a la instancia elevada. Si no contesta, arranca su tarea (sin UAC) y espera
    /// a que la tubería esté lista. Devuelve false si nada de eso funciona.
    /// </summary>
    private static ResultadoEnvio DeliverOrStartServer(StartupRequest request)
    {
        for (var intento = 0; intento < 4; intento++)
        {
            var envio = IpcClient.Send(request);
            if (envio != ResultadoEnvio.SinRespuesta) return envio;
            Thread.Sleep(150);
        }
        if (!Ipc.RunTask()) return ResultadoEnvio.SinRespuesta;
        var limite = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < limite)
        {
            Thread.Sleep(400);
            var envio = IpcClient.Send(request);
            if (envio != ResultadoEnvio.SinRespuesta) return envio;
        }
        return ResultadoEnvio.SinRespuesta;
    }

    /// <summary>Aviso sin ventana elevada: el proceso es el que el usuario abrió, sin privilegios.</summary>
    private static void MostrarAviso(string texto) => AvisoSeguro(texto, MessageBoxIcon.Information);

    /// <summary>
    /// Entrecomilla un argumento con la regla de CommandLineToArgvW: las barras que preceden a una comilla
    /// (y las del final, antes de la comilla de cierre) se duplican. Antes, una ruta como «D:\Carpeta\»
    /// escapaba la comilla de cierre y el argumento se pegaba al siguiente.
    /// </summary>
    internal static string QuoteWindowsArgument(string arg)
    {
        var text = arg ?? string.Empty;
        var sb = new System.Text.StringBuilder("\"");
        for (var i = 0; i < text.Length; i++)
        {
            var backslashes = 0;
            while (i < text.Length && text[i] == '\\') { backslashes++; i++; }
            if (i == text.Length)
            {
                sb.Append('\\', backslashes * 2);
                break;
            }
            if (text[i] == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
            }
            else
            {
                sb.Append('\\', backslashes);
                sb.Append(text[i]);
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>Último recurso (sin tarea programada): arranca XoPy elevado, con la confirmación de UAC.</summary>
    private static void LaunchElevatedFallback(string[] args)
    {
        try
        {
            var info = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath)
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            // ArgumentList: .NET escapa cada argumento; sin comillas a mano (una ruta que acaba en barra invertida rompía la orden).
            foreach (var arg in args) info.ArgumentList.Add(arg);
            System.Diagnostics.Process.Start(info);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Fija las opciones que el usuario marcó en el instalador: copiador predeterminado (Ctrl+V) y arranque
    /// con Windows. Lo que está desmarcado se desactiva de verdad en los ajustes y en el sistema.
    /// </summary>
    private static void ConfigureDefaultCopier(bool copiador, bool arranque)
    {
        try
        {
            var store = new SettingsStore();
            var settings = store.Load();
            settings.StartWithWindows = arranque;
            // Lo que el usuario desmarcó se desactiva también en los ajustes (el valor por defecto es «sí»).
            settings.ReplaceWindowsCopier = copiador;
            if (copiador) settings.MinimizeToTray = true;
            store.Save(settings);

            try { ShellIntegration.Apply(copiador); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            try { ShellIntegration.SetAutoStart(arranque); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

            // Se registra en el log para poder diagnosticarlo desde el equipo del usuario.
            try
            {
                Directory.CreateDirectory(store.DataFolder);
                File.AppendAllText(Path.Combine(store.DataFolder, "install-hooks.log"),
                    $"{DateTime.Now:O} opciones del instalador: copiador={copiador}, arranque={arranque}{Environment.NewLine}");
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(_logPath, "ConfigureDefaultCopier: " + ex + "\n"); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
    }
}
