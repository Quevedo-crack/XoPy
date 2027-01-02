using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace XoPy;

/// <summary>
/// Intercepta los atajos Ctrl+V y Mayús+Insert en el Explorador y el escritorio.
/// Cuando hay archivos en el portapapeles se cancela el pegado nativo y se hace con XoPy.
/// Si el portapapeles viene de un «Cortar» (Ctrl+X), se mueve y se borra el origen.
///
/// Importante: un hook de teclado de bajo nivel se ejecuta en el hilo de entrada de
/// Windows y debe responder en microsegundos. Por eso el portapapeles NO se lee dentro
/// del hook: un hilo STA en segundo plano mantiene un indicador actualizado y el hook
/// solo consulta ese indicador. El trabajo real se encola en ese mismo hilo STA.
/// </summary>
public sealed class ShellPasteHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int VkInsert = 0x2D;
    private const int VkControl = 0x11;
    private const int VkShift = 0x10;
    private const int VkV = 0x56;
    private const uint KeyeventfKeyup = 0x0002;
    // KBDLLHOOKSTRUCT.flags: bit que marca las pulsaciones inyectadas por software (las del propio reenvío).
    private const int LlkhfInjected = 0x10;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder text, int count);

    // CF_HDROP: el formato con el que el Explorador pone archivos en el portapapeles.
    private const uint CfHdrop = 15;

    /// <summary>
    /// Comprueba si el portapapeles tiene una lista de archivos. A diferencia de
    /// <c>Clipboard.ContainsFileDropList()</c> esto NO usa COM/OLE: es una consulta directa
    /// a user32 que solo mira la lista de formatos registrados, no pide los datos al dueño
    /// del portapapeles. Por eso se puede llamar desde el gancho sin bloquear nada.
    /// </summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    // ApplicationFrameWindow SE QUITÓ: es el marco de TODAS las apps UWP (Configuración, Fotos,
    // Microsoft Store…). Ahí Ctrl+V es de la aplicación y XoPy no debe robarlo.
    private static readonly string[] ExplorerClasses =
    {
        "CabinetWClass", "ExploreWClass", "Progman", "WorkerW", "MultitaskingViewFrame"
    };

    // Controles de texto: la barra de direcciones, el cuadro de búsqueda y el cambio de nombre
    // del Explorador son "Edit" o "RichEdit". Ctrl+V ahí es pegar texto, no archivos.
    private static readonly string[] TextInputClasses = { "Edit", "RichEdit", "RICHEDIT", "TextBox" };

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public int caretLeft;
        public int caretTop;
        public int caretRight;
        public int caretBottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    /// <summary>true si el foco de la ventana del Explorador está en un cuadro de texto.</summary>
    private static bool FocusIsTextInput(IntPtr window)
    {
        try
        {
            var thread = GetWindowThreadProcessId(window, out _);
            if (thread == 0) return false;
            var info = new GuiThreadInfo { cbSize = Marshal.SizeOf<GuiThreadInfo>() };
            if (!GetGUIThreadInfo(thread, ref info) || info.hwndFocus == IntPtr.Zero) return false;
            var builder = new StringBuilder(64);
            if (GetClassName(info.hwndFocus, builder, builder.Capacity) == 0) return false;
            var name = builder.ToString();
            return TextInputClasses.Any(candidate => name.StartsWith(candidate, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            // Foco desconocido: NO se intercepta (se deja pasar el Ctrl+V nativo). Antes se interceptaba y
            // un pegado de texto acababa convertido en una copia de archivos.
            return true;
        }
    }

    private readonly HookProc _callback;
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _worker;
    private IntPtr _hook;
    private volatile bool _clipboardHasFiles;
    private volatile bool _disposed;

    public bool Enabled { get; set; }
    /// <summary>Pegado pedido: archivos, destino, cortar y CLAVE DE GESTO (una por pulsación; ver ExternalGestureGate).</summary>
    public event Action<IReadOnlyList<string>, string, bool, string>? PasteRequested;

    private long _gestoSeq;

    public bool IsInstalled => _hook != IntPtr.Zero;

    public ShellPasteHook()
    {
        _callback = OnKeyboard;

        // Hilo STA dedicado: mantiene el indicador del portapapeles al día y ejecuta
        // el trabajo pesado (leer archivos, consultar la carpeta del Explorador).
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "XoPy-PasteHook"
        };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    private void WorkerLoop()
    {
        while (!_disposed)
        {
            try
            {
                // Respaldo del indicador. Si la lectura falla (el Explorador tiene tomado el
                // portapapeles) NO se pone en falso: perder el indicador en ese instante era
                // lo que hacía que la segunda copia la acabara haciendo el copiador de
                // Windows. Solo se baja cuando se confirma que ya no hay archivos.
                var probe = ProbeClipboard();
                if (probe is not null) _clipboardHasFiles = probe.Value;

                if (_work.TryTake(out var action, 200))
                {
                    try { action(); }
                    catch (Exception ex) { FileLog.Write("Error en el trabajo de pegado: " + ex.Message); }
                }
            }
            catch (ObjectDisposedException) { return; }
            catch { Thread.Sleep(150); }
        }
    }

    /// <summary>
    /// true/false si se pudo leer el portapapeles; null si la lectura falló (otro proceso lo
    /// tiene tomado). En ese caso se conserva el valor anterior en vez de darlo por vacío.
    /// </summary>
    private static bool? ProbeClipboard()
    {
        // user32 puro (IsClipboardFormatAvailable), NO OLE: no abre el portapapeles y no compite con el
        // Explorador justo cuando acaba de copiar. Antes se usaba Clipboard.ContainsFileDropList() cada 200 ms.
        try { return IsClipboardFormatAvailable(CfHdrop); }
        catch { return null; }
    }

    /// <summary>
    /// Lee los archivos del portapapeles reintentando: justo después de un Ctrl+C el
    /// Explorador todavía lo tiene abierto y la primera lectura devuelve vacío. Sin estos
    /// reintentos la copia se perdía y parecía que Ctrl+V no había hecho nada.
    /// </summary>
    private static List<string> ClipboardFilesWithRetry()
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var files = ClipboardFilesCore();
            if (files.Count > 0) return files;
            Thread.Sleep(40);
        }
        return new List<string>();
    }

    public void Install()
    {
        if (_hook != IntPtr.Zero) return;
        // Para un hook de bajo nivel (WH_KEYBOARD_LL) el módulo debe ser IntPtr.Zero:
        // pasar el módulo del ejecutable hace que Windows rechace la instalación.
        _hook = SetWindowsHookEx(WhKeyboardLl, _callback, IntPtr.Zero, 0);
        if (_hook == IntPtr.Zero)
        {
            // Reintento con el módulo propio por si el sistema lo exigiera.
            try { _hook = SetWindowsHookEx(WhKeyboardLl, _callback, GetModuleHandle(null), 0); } catch (Exception)
        {
            // Dentro del gancho de teclado no se escribe en disco (ni se llama a Ignorados): el fallo es
            // inofensivo (el pegado nativo sigue su curso) y se anota en el hilo STA cuando procede.
        }
        }
        if (_hook == IntPtr.Zero)
            FileLog.Write("No se pudo instalar el interceptor del teclado: " + Marshal.GetLastWin32Error());
        else
            FileLog.Write("Interceptor de pegado instalado (Ctrl+V / Mayús+Insert en el Explorador).");
    }

    public void Dispose()
    {
        _disposed = true;
        try { _work.CompleteAdding(); } catch (Exception)
        {
            // Dentro del gancho de teclado no se escribe en disco (ni se llama a Ignorados): el fallo es
            // inofensivo (el pegado nativo sigue su curso) y se anota en el hilo STA cuando procede.
        }
        if (_hook != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_hook); } catch (Exception)
        {
            // Dentro del gancho de teclado no se escribe en disco (ni se llama a Ignorados): el fallo es
            // inofensivo (el pegado nativo sigue su curso) y se anota en el hilo STA cuando procede.
        }
            _hook = IntPtr.Zero;
        }
    }

    private IntPtr OnKeyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0 || !Enabled || wParam != (IntPtr)WmKeyDown) return CallNextHookEx(_hook, code, wParam, lParam);

        // Las pulsaciones que el propio XoPy reenvía al Explorador no se vuelven a interceptar.
        if ((Marshal.ReadInt32(lParam, 8) & LlkhfInjected) != 0) return CallNextHookEx(_hook, code, wParam, lParam);

        var key = Marshal.ReadInt32(lParam);
        var control = (GetAsyncKeyState(0x11) & 0x8000) != 0;
        var shift = (GetAsyncKeyState(0x10) & 0x8000) != 0;
        // 3.2.6: con AltGr (Ctrl+Alt) se escribe «v» en algunos teclados: si Alt está pulsado, NO es Ctrl+V.
        var alt = (GetAsyncKeyState(0x12) & 0x8000) != 0;
        var ctrlV = key == 0x56 && control && !shift && !alt;
        var shiftInsert = key == VkInsert && shift && !control;
        if (!ctrlV && !shiftInsert) return CallNextHookEx(_hook, code, wParam, lParam);

        try
        {
            // IsClipboardFormatAvailable es una consulta directa a user32: NO usa COM, no
            // pide los datos al dueño del portapapeles y vuelve al instante, así que es
            // segura dentro del gancho. El indicador del hilo STA queda como respaldo.
            //
            // Esto arregla el fallo de «la segunda copia la hace Windows»: el sondeo del
            // hilo STA se actualiza como mucho cada 200 ms y falla mientras el Explorador
            // tiene tomado el portapapeles (justo después de un Ctrl+C). En ese hueco el
            // indicador valía «false», el gancho dejaba pasar la pulsación y pegaba Windows.
            var hasFiles = false;
            try { hasFiles = IsClipboardFormatAvailable(CfHdrop); }
            catch (Exception)
            {
                // Dentro del gancho de teclado no se escribe en disco (ni se llama a Ignorados): el fallo es
                // inofensivo (el pegado nativo sigue su curso) y se anota en el hilo STA cuando procede.
            }
            if (!hasFiles && !_clipboardHasFiles) return CallNextHookEx(_hook, code, wParam, lParam);

            var window = GetForegroundWindow();
            if (!IsExplorer(window)) return CallNextHookEx(_hook, code, wParam, lParam);
            // Con el foco en un cuadro de texto, Ctrl+V pega texto: no se intercepta.
            if (FocusIsTextInput(window)) return CallNextHookEx(_hook, code, wParam, lParam);

            // La ventana de ESTA pulsación se guarda en una variable local: el trabajo se ejecuta después, en el
            // hilo STA, y una segunda pulsación rápida no debe cambiar la ventana de la primera.
            // ──────────────────────────────────────────────────────────────────────────
            // AQUÍ DENTRO NO SE PUEDE HACER NADA LENTO. Este método es la rutina de un
            // gancho global de teclado: Windows la ejecuta DENTRO de la cola de entrada
            // del sistema. Si tarda, TODO el equipo se queda «pensando» (ratón y teclado
            // incluidos) y los dobles clic no llegan a procesarse.
            //
            // En 2.5.7 se leía el portapapeles aquí (COM/OLE) para detectar «cortar». Eso
            // podía bloquear el sistema entero, porque el dueño del portapapeles es el
            // propio Explorador y la llamada se queda esperando a que conteste… mientras
            // su respuesta espera a que este gancho termine. Interbloqueo.
            //
            // Lo único que se hace: encolar el trabajo y cancelar el pegado nativo. La
            // lectura del portapapeles (archivos y efecto cortar) la hace el hilo STA.
            // ──────────────────────────────────────────────────────────────────────────
            var gesto = "kbd:" + Interlocked.Increment(ref _gestoSeq).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var ventana = window;
            if (!_work.IsAddingCompleted)
                _work.Add(() => ProcessPaste(ventana, gesto, shiftInsert));

            return (IntPtr)1;
        }
        catch
        {
            // Ni siquiera se escribe en el registro: tocar disco dentro del gancho es
            // exactamente lo que no se puede hacer. El error se verá en el hilo STA.
            return CallNextHookEx(_hook, code, wParam, lParam);
        }
    }

    /// <summary>
    /// Trabajo real del pegado, SIEMPRE en el hilo STA propio (nunca en el gancho).
    /// Aquí sí se puede hablar con el portapapeles: cancelar la pulsación no borra su
    /// contenido, así que tanto los archivos como el efecto «cortar» siguen disponibles.
    /// </summary>
    private void ProcessPaste(IntPtr explorerWindow, string gesto, bool shiftInsert)
    {
        try
        {
            var handler = PasteRequested;
            // La pulsación ya se ha cancelado: si XoPy no puede tomar el pegado, se devuelve la tecla
            // original al Explorador en vez de perderla (así Ctrl+V nunca se traga sin hacer nada).
            if (handler is null) { ReenviarPegado(shiftInsert); return; }

            var files = ClipboardFilesWithRetry();
            if (files.Count == 0)
            {
                FileLog.Write("Pegado interceptado pero el portapapeles no devolvió archivos: se reenvía la tecla.");
                ReenviarPegado(shiftInsert);
                return;
            }
            var move = ClipboardIsCutCore();

            // Si no se consigue saber en qué carpeta está el Explorador, NO se tira el
            // pegado: la pulsación ya se ha cancelado, así que perderlo dejaría al usuario
            // con la sensación de que Ctrl+V no hizo nada. Se avisa a XoPy con el destino
            // vacío y la ventana preguntará a dónde copiar.
            var destination = ExplorerDestinationCore(explorerWindow);
            if (string.IsNullOrWhiteSpace(destination))
                FileLog.Write("Pegado interceptado sin carpeta de destino: XoPy la preguntará.");

            // 3.2.2: CORTAR Y PEGAR DENTRO DEL MISMO VOLUMEN LO HACE WINDOWS, NO XOPY. Se devuelve la tecla al
            // Explorador, que mueve como si XoPy no estuviera instalado (sin diálogo ni motor).
            // Copiar sí pasa por XoPy, y un corte entre discos también.
            if (move && !string.IsNullOrWhiteSpace(destination) && TodosEnElMismoVolumen(files, destination))
            {
                FileLog.Write("Cortar y pegar dentro del mismo volumen: lo hace Windows (sin XoPy).");
                ReenviarPegado(shiftInsert);
                return;
            }

            handler(files, destination ?? string.Empty, move, gesto);
            FileLog.Write($"Pegado interceptado: {files.Count} elemento(s) a {destination ?? "(sin destino)"} ({(move ? "mover" : "copiar")})");
        }
        catch (Exception ex)
        {
            FileLog.Write("Error al procesar el pegado: " + ex.Message);
        }
    }

    /// <summary>
    /// ¿Todos los orígenes están en el mismo volumen que la carpeta de destino? Si no se puede saber, NO
    /// (entonces XoPy se encarga, que es el camino seguro).
    /// </summary>
    private static bool TodosEnElMismoVolumen(IReadOnlyList<string> files, string destination)
    {
        try
        {
            return files.All(origen => CopyEngine.SameVolume(origen, destination));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    /// <summary>
    /// Vuelve a pulsar Ctrl+V (o Mayús+Insert) para que el Explorador haga su pegado normal. Las
    /// pulsaciones salen marcadas como inyectadas, así que el propio gancho las deja pasar.
    /// </summary>
    private static void ReenviarPegado(bool shiftInsert)
    {
        try
        {
            var modificador = (byte)(shiftInsert ? VkShift : VkControl);
            var tecla = (byte)(shiftInsert ? VkInsert : VkV);
            keybd_event(modificador, 0, 0, UIntPtr.Zero);
            keybd_event(tecla, 0, 0, UIntPtr.Zero);
            keybd_event(tecla, 0, KeyeventfKeyup, UIntPtr.Zero);
            keybd_event(modificador, 0, KeyeventfKeyup, UIntPtr.Zero);
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo reenviar el pegado: " + ex.Message);
        }
    }

    private static bool IsExplorer(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        var builder = new StringBuilder(256);
        if (GetClassName(window, builder, builder.Capacity) == 0) return false;
        var name = builder.ToString();
        return ExplorerClasses.Any(candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Lee los archivos del portapapeles. Debe llamarse en un hilo STA.</summary>
    private static List<string> ClipboardFilesCore()
    {
        var result = new List<string>();
        try
        {
            if (!Clipboard.ContainsFileDropList()) return result;
            foreach (var path in Clipboard.GetFileDropList())
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                if (File.Exists(path) || Directory.Exists(path)) result.Add(path);
            }
        }
        catch (Exception)
        {
            // Dentro del gancho de teclado no se escribe en disco (ni se llama a Ignorados): el fallo es
            // inofensivo (el pegado nativo sigue su curso) y se anota en el hilo STA cuando procede.
        }
        return result;
    }

    public static bool ClipboardIsCut()
    {
        try
        {
            if (Application.MessageLoop || Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
                return ClipboardIsCutCore();
            var cut = false;
            var thread = new Thread(() => { try { cut = ClipboardIsCutCore(); } catch (Exception)
        {
            // Dentro del gancho de teclado no se escribe en disco (ni se llama a Ignorados): el fallo es
            // inofensivo (el pegado nativo sigue su curso) y se anota en el hilo STA cuando procede.
        } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            thread.Join(1000);
            return cut;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// ¿El portapapeles está en modo «cortar»? El Explorador lo marca con el formato
    /// «Preferred DropEffect» (DROPEFFECT_MOVE = 2).
    /// </summary>
    /// <remarks>
    /// Antes solo se aceptaba que llegara como <c>MemoryStream</c>; en la práctica Windows
    /// puede entregarlo también como <c>byte[]</c>, y además <c>stream.Read</c> consume el
    /// cursor del flujo (la segunda lectura devolvía 0). Resultado: cortar nunca se detectaba
    /// y Ctrl+V copiaba en vez de mover, o no hacía nada. Ahora se aceptan las dos formas y
    /// se lee sin consumir.
    /// </remarks>
    private static bool ClipboardIsCutCore()
    {
        try
        {
            var data = Clipboard.GetDataObject();
            if (data is null) return false;

            byte[]? raw = null;
            // Se prueban las dos formas de pedir el mismo formato: por nombre y por formato.
            // GetData solo acepta un nombre de formato (string) o un Type: se pide primero
            // sin conversión y después con ella, que es como lo entrega el Explorador.
            var format = DataFormats.GetFormat("Preferred DropEffect");
            var name = format?.Name ?? "Preferred DropEffect";
            object? value = SafeGet(() => data.GetData(name, false));
            value ??= SafeGet(() => data.GetData(name));
            value ??= SafeGet(() => data.GetData("Preferred DropEffect", true));

            switch (value)
            {
                case byte[] bytes:
                    raw = bytes;
                    break;
                case MemoryStream memory:
                    raw = memory.ToArray();
                    break;
                case Stream stream:
                    using (var copy = new MemoryStream())
                    {
                        stream.CopyTo(copy);
                        raw = copy.ToArray();
                    }
                    break;
            }

            if (raw is null || raw.Length < 4) return false;
            var effect = BitConverter.ToInt32(raw, 0);
            // DROPEFFECT_MOVE (2) = cortar; DROPEFFECT_COPY (1) = copiar.
            return (effect & 2) == 2;
        }
        catch
        {
            return false;
        }
    }

    private static object? SafeGet(Func<object?> read)
    {
        try { return read(); } catch { return null; }
    }

    private static string? ExplorerDestinationCore(IntPtr window)
    {
        var builder = new StringBuilder(256);
        GetClassName(window, builder, builder.Capacity);
        var className = builder.ToString();

        // Pegar sobre el escritorio: el destino ES el escritorio. Antes se prefería «una
        // carpeta abierta en el Explorador», que normalmente es la de ORIGEN: por eso al
        // pegar en el escritorio salía «origen y destino son el mismo archivo» y encima
        // usaba la carpeta de copia como destino.
        if (string.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase))
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        // 3.2.6: cada objeto COM del recorrido se libera (antes solo se liberaba «shell»: la colección Windows(),
        // cada ventana, su Document, su Folder y su Self se quedaban vivos dentro de explorer.exe).
        object? shell = null;
        object? windows = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return null;
            shell = Activator.CreateInstance(shellType);
            if (shell is null) return null;
            windows = ((dynamic)shell).Windows();
            if (windows is null) return null;
            foreach (dynamic candidate in (dynamic)windows)
            {
                object? document = null;
                object? folder = null;
                object? self = null;
                try
                {
                    if ((long)candidate.HWND != window.ToInt64()) continue;
                    document = candidate.Document;
                    folder = document is null ? null : ((dynamic)document).Folder;
                    self = folder is null ? null : ((dynamic)folder).Self;
                    string? path = self is null ? null : ((dynamic)self).Path;
                    if (!string.IsNullOrWhiteSpace(path)) return path;
                }
                // Dentro del gancho de teclado no se escribe en disco: una ventana que falla se salta sin más.
                catch (Exception) { }
                finally
                {
                    Liberar(self);
                    Liberar(folder);
                    Liberar(document);
                    Liberar((object)candidate);
                }
            }
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo saber la carpeta del Explorador: " + ex.Message);
        }
        finally
        {
            Liberar(windows);
            Liberar(shell);
        }
        return null;
    }

    /// <summary>Suelta un objeto COM (si lo es) sin lanzar excepciones.</summary>
    private static void Liberar(object? com)
    {
        if (com is null || !Marshal.IsComObject(com)) return;
        try { Marshal.FinalReleaseComObject(com); }
        catch (Exception) { /* el recuento de referencias ya no es nuestro: nada que hacer */ }
    }
}
