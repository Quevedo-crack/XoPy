using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;

namespace XoPy;

/// <summary>
/// Ajustes y opciones de la ventana (panel de Opciones, guardado, bandeja). Separado de MainForm.cs
/// sin cambiar código.
/// </summary>
public sealed partial class MainForm
{
    // ---------------------------------------------------------------- ajustes

    /// <summary>
    /// Tamaño con el que XoPy abre en vista reducida: el mínimo compacto (la barra de botones completa), a
    /// la altura de la banda. Pura, para la prueba de regresión: no depende de nada guardado.
    /// </summary>
    internal static Size CompactStartSize(int compactMinWidth, int compactHeight, int workingAreaWidth)
    {
        var ancho = Math.Min(Math.Max(compactMinWidth, 1), Math.Max(compactMinWidth, workingAreaWidth));
        return new Size(ancho, Math.Max(1, compactHeight));
    }

    private void ApplyWindowGeometry()
    {
        // 3.1.3 (P2 12): la posición guardada se valida contra el MONITOR donde está, no contra el primario
        // (un monitor secundario, o uno ya desconectado, dejaba la ventana fuera de pantalla). Posición y tamaño
        // se fijan en UNA sola llamada, para que no haya dos desplazamientos visibles.
        var primaria = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var areas = Screen.AllScreens.Select(s => s.WorkingArea).ToArray();
        if (areas.Length == 0) areas = new[] { primaria };

        // ANCHO MÍNIMO = LO QUE PIDE LA BARRA. Si los botones no caben, Windows esconde los
        // últimos («Detener», el primero en caer) en el desplegable « » y el usuario abre
        // el programa con medio juego de botones.
        var barra = EnsureToolbarFits();

        // NUNCA se abre maximizada. El usuario lo pidió expresamente.
        WindowState = FormWindowState.Normal;

        Size tamano;
        Size minimo;
        if (_compactView)
        {
            // VISTA REDUCIDA AL ARRANCAR: alto EXACTO de lo que se ve (barra + cabecera) y el ancho mínimo
            // compacto que pide la barra, sin pasar por ningún ancho guardado.
            var compactHeight = CompactWindowHeight();
            var compactMin = Math.Max(CompactMinimumWidth(), barra);
            tamano = CompactStartSize(compactMin, compactHeight, primaria.Width);
            minimo = new Size(compactMin, compactHeight);
        }
        else
        {
            minimo = new Size(MinimumSize.Width, MinimumSize.Height);
            if (_settings.WindowWidth > 400 && _settings.WindowHeight > 300)
                tamano = new Size(Math.Max(_settings.WindowWidth, minimo.Width), _settings.WindowHeight);
            else
                tamano = Size;
        }

        // Posición guardada, o centrada en el primario si no hay ninguna.
        var posX = _settings.WindowX != int.MinValue ? _settings.WindowX : primaria.X + (primaria.Width - tamano.Width) / 2;
        var posY = _settings.WindowY != int.MinValue ? _settings.WindowY : primaria.Y + (primaria.Height - tamano.Height) / 2;

        var sitio = GeometriaVentana.EnMonitor(new Rectangle(posX, posY, tamano.Width, tamano.Height), areas, primaria);

        // Pantalla pequeña: el mínimo nunca puede ser mayor que el área donde cabe la ventana.
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(Math.Min(minimo.Width, sitio.Width), Math.Min(minimo.Height, sitio.Height));
        try { SetBounds(sitio.X, sitio.Y, sitio.Width, sitio.Height); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Genera un PNG con el aspecto real de la ventana y cierra la aplicación. Se usa desde
    /// el workflow «UI preview» para revisar la interfaz en Windows sin tocar el equipo.
    /// </summary>
    /// <summary>Espera a que no haya transferencia en curso y guarda la captura.</summary>
    private async Task WaitForEngineIdleAndCaptureAsync()
    {
        for (var waited = 0; waited < 60000 && AnyEngineRunning; waited += 250)
            await Task.Delay(250);
        // Un margen generoso para que la ventana esté totalmente pintada antes de fotografiar.
        await Task.Delay(2000);
        try { CaptureScreenshot(_startupRequest.ScreenshotPath); }
        catch (Exception ex) { Program.Log("MF16. CaptureScreenshot FATAL: " + ex.Message); }
    }

    private void CaptureScreenshot(string? path)
    {
        var target = string.IsNullOrWhiteSpace(path)
            ? Path.Combine(Path.GetTempPath(), "xopy.png")
            : path!;
        try { Directory.CreateDirectory(Path.GetDirectoryName(target) ?? "."); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        var mode = _startupRequest.ScreenshotMode;
        try
        {
            // Traer la ventana al frente: si está detrás, CopyFromScreen captura otro programa.
            Application.DoEvents();
            Activate();
            BringToFront();
            SetForegroundWindow(Handle);
            Update();
            Application.DoEvents();

            switch (mode)
            {
                case "tabs":
                    // Una imagen por pestaña: tab-0.png, tab-1.png, …
                    var stem = Path.Combine(Path.GetDirectoryName(target) ?? ".",
                        Path.GetFileNameWithoutExtension(target));
                    for (var index = 0; index < 5; index++)
                    {
                        SelectTab(index);
                        Application.DoEvents();
                        Update();
                        SaveWindowPng($"{stem}-{index}.png");
                    }
                    break;

                case "menus":
                    // Ventana + desplegable principal y menú contextual de la lista.
                    SaveWindowPng(target + "-menu.png");
                    SaveControlPng(_listMenu, target + "-context.png");
                    break;

                case "options":
                    CaptureDialogPng(() => new OptionsDialog(_settings, _palette), target);
                    break;

                case "compact":
                    // La ventana pequeña, tal cual la ve el usuario al abrir XoPy.
                    ApplyCompactView(true, persist: false);
                    // Y con su alto real: si la ventana se queda con el alto grande, la
                    // foto enseña el hueco negro que precisamente hay que vigilar.
                    try { Bounds = new Rectangle(Left, Top, Math.Max(Width, CompactMinimumWidth()), CompactWindowHeight()); }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    Application.DoEvents();
                    Update();
                    SaveWindowPng(target);
                    break;

                case "advanced":
                    // Regresión del informe: «Opciones avanzadas» lanzaba
                    // «No se puede agregar 'Button' a 'TabControl'». Se abre de verdad y se
                    // pulsa el botón; si vuelve a fallar, la captura lo muestra.
                    CaptureAdvancedPng(target);
                    break;

                case "conflict":
                    // La ventana REAL de conflicto (ConflictDialog), no el cuadro de texto
                    // antiguo: así la captura enseña lo que de verdad ve el usuario.
                    CaptureDialogPng(() => new ConflictDialog(_palette, new ConflictPrompt(
                        @"C:\xopytest\informe.pdf", @"C:\xopytest\destino\informe.pdf",
                        10_240, 7_168,
                        new DateTime(2026, 11, 20, 18, 42, 0), new DateTime(2025, 4, 3, 9, 15, 0))), target);
                    break;

                case "history":
                    CaptureDialogPng(() => new HistoryDialog(_history, _palette), target);
                    break;

                default:
                    SaveWindowPng(target);
                    break;
            }
            Program.Log("MF16. Capturas guardadas con modo " + mode);
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(target + ".error.txt", ex.ToString()); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            Program.Log("MF16. No se pudo capturar: " + ex.Message);
        }

        // La imagen ya está escrita: quien llama decide cuándo cerrar (OnShown).
        try { _timer.Stop(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void SaveWindowPng(string target)
    {
        // Se fuerza un repintado completo: al arrancar, la ventana aún no había pintado la
        // barra ni la lista y la captura salía recortada por abajo.
        // Ajuste final de columnas: si la ventana se redimensionó al abrirse, el reparto
        // podía quedarse atrás y el ListView mostraba su barra de desplazamiento horizontal
        // (una línea blanca) al pie de la lista. Se reparten y se deja repintar.
        Application.DoEvents();
        ResizeColumns();
        Application.DoEvents();
        Thread.Sleep(150);
        ResizeColumns();
        Refresh();
        foreach (Control child in Controls) child.Refresh();
        // Varios ciclos de mensajes: la ventana acaba de crearse y Windows todavía está
        // enviando WM_PAINT; con una sola pasada la captura salía a medio pintar.
        for (var pass = 0; pass < 12; pass++)
        {
            // Se reaplica el reparto en cada ciclo: al asentarse el layout la lista podía
            // recuperar su alto completo y aparecer la barra de desplazamiento blanca.
            ResizeColumns();
            Application.DoEvents();
            Thread.Sleep(80);
        }
        Update();

        using var bitmap = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
        using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(Location, Point.Empty, Size);
        bitmap.Save(target, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>Captura las «Opciones avanzadas» pulsando el botón como el usuario.</summary>
    private void CaptureAdvancedPng(string target)
    {
        using var dialog = new OptionsDialog(_settings, _palette);
        dialog.StartPosition = FormStartPosition.Manual;
        dialog.Location = new Point(Location.X + 30, Location.Y + 30);
        dialog.Show(this);
        try
        {
            for (var pass = 0; pass < 8; pass++) { Application.DoEvents(); Thread.Sleep(60); }
            var button = FindButtonByText(dialog, "Opciones avanzadas");
            if (button is null)
            {
                try { File.WriteAllText(target + ".error.txt", "No se encontró el botón"); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                return;
            }
            try { button.PerformClick(); }
            catch (Exception ex) { try { File.WriteAllText(target + ".error.txt", ex.ToString()); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); } }
            for (var pass = 0; pass < 14; pass++) { Application.DoEvents(); dialog.Update(); Thread.Sleep(60); }
            var area = dialog.Bounds;
            using var bitmap = new Bitmap(Math.Max(1, area.Width), Math.Max(1, area.Height));
            using (var graphics = Graphics.FromImage(bitmap))
                graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
            bitmap.Save(target, System.Drawing.Imaging.ImageFormat.Png);
        }
        finally { dialog.Close(); }
    }

    private static Button? FindButtonByText(Control parent, string text)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is Button candidate && candidate.Text.Contains(text, StringComparison.OrdinalIgnoreCase))
                return candidate;
            var nested = FindButtonByText(child, text);
            if (nested is not null) return nested;
        }
        return null;
    }

    private static void SaveControlPng(Control? control, string target)
    {
        if (control is null) return;
        using var bitmap = new Bitmap(Math.Max(1, control.Width), Math.Max(1, control.Height));
        control.DrawToBitmap(bitmap, new Rectangle(0, 0, control.Width, control.Height));
        bitmap.Save(target, System.Drawing.Imaging.ImageFormat.Png);
    }

    private void CaptureDialogPng(Func<Form> factory, string target)
    {
        using var dialog = factory();
        dialog.StartPosition = FormStartPosition.Manual;
        dialog.Location = new Point(Location.X + 40, Location.Y + 40);
        dialog.Show(this);
        // El diálogo se dibuja con el tema oscuro, pero tarda varios ciclos de mensajes en
        // pintarse: sin esta espera la captura salía en blanco y a medio construir.
        dialog.Activate();
        for (var pass = 0; pass < 14; pass++)
        {
            Application.DoEvents();
            dialog.Update();
            Thread.Sleep(70);
        }
        try
        {
            // Se captura también el borde y la sombra del formulario (Bounds, no Size).
            var area = dialog.Bounds;
            using var bitmap = new Bitmap(Math.Max(1, area.Width), Math.Max(1, area.Height));
            using (var graphics = Graphics.FromImage(bitmap))
                graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
            bitmap.Save(target, System.Drawing.Imaging.ImageFormat.Png);
        }
        finally
        {
            dialog.Close();
        }
    }

    private void SaveWindowGeometry()
    {
        try
        {
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            // La vista reducida NO guarda su tamaño: el tamaño guardado es el de la vista completa
            // (la «última copia» con la lista abierta). Si se guardara el compacto, el arranque
            // siguiente tomaría un tamaño que no es el de la vista completa.
            if (!_compactView && bounds.Width > 400 && bounds.Height > 300)
            {
                _settings.WindowWidth = bounds.Width;
                _settings.WindowHeight = bounds.Height;
                _settings.WindowX = bounds.X;
                _settings.WindowY = bounds.Y;
            }
            _settings.WindowMaximized = WindowState == FormWindowState.Maximized;
            SaveSettingsFile();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void LoadSettingsIntoUi()
    {
        // El destino NUNCA se rellena solo: el usuario lo elige al añadir o al copiar.
        // (Antes se pintaba el último destino guardado y por eso aparecía «Descargas».)
        if (_activeList is not null && string.IsNullOrWhiteSpace(_activeList.Destination))
            _destination.Text = string.Empty;
        else
            _destination.Text = _settings.Destination;

        // Opciones de la pantalla de Preferencias.
        // «Siempre visible» se aplica en el acto.
        try { TopMost = _settings.AlwaysOnTop; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        // El selector de modo refleja lo guardado en Preferencias sin volver a guardar.
        UpdateMultiThreadButton();

        _verifyCheck.Checked = _settings.VerifyAfterCopy;
        _verifyCheck.Text = _settings.VerifyAfterCopy
            ? $"Verificar ({Format.Algorithm(_settings.Verify)})"
            : "Verificar";
        SyncQuickOptions();
    }

    private void AddFavorite()
    {
        var path = _destination.Text.Trim();
        if (path.Length == 0 || !Directory.Exists(path)) { SetStatus("Elige primero una carpeta de destino existente."); return; }
        if (!_settings.Favorites.Any(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)))
            _settings.Favorites.Add(path);
        _settings.Destination = path;
        SaveSettingsFile();
        UpdateTargetTab();
        SetStatus("Carpeta añadida a favoritos: " + path);
    }

    private void WireEngine()
    {
        // Los motores se cablean uno a uno según se van creando (ver EngineOf); aquí solo
        // se prepara el de la lista que ya esté abierta, para no dejar nada a medias.
        if (_activeList is not null) EngineOf(_activeList);
    }

    /// <summary>Deja un motor listo para trabajar: conflictos, errores y aviso de fin.</summary>
    private void WireEngine(CopyEngine engine)
    {
        engine.ConflictResolver = ResolveConflict;
        engine.ReplaceSpaceResolver = ResolveReplaceSpace;
        engine.ErrorResolver = ResolveError;
        engine.Finished += (_, _) =>
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => AlTerminarMotor(engine)));
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        };
    }

    /// <summary>
    /// EL MOTOR DE ESA LISTA. Si todavía no tiene, se le crea uno ahora mismo. Cada lista
    /// con el suyo es lo que permite copiar varias a la vez y que cada botón mande sobre
    /// la lista que tienes delante.
    /// </summary>
    private CopyEngine EngineOf(TransferList? list)
    {
        if (list is null) return _idleEngine;
        if (_engines.TryGetValue(list.Id, out var found)) return found;
        var engine = new CopyEngine();
        WireEngine(engine);
        _engines[list.Id] = engine;
        return engine;
    }

    /// <summary>La lista a la que pertenece ese motor (null si ya se cerró).</summary>
    private TransferList? ListOf(CopyEngine engine)
    {
        foreach (var list in _lists)
            if (_engines.TryGetValue(list.Id, out var mine) && ReferenceEquals(mine, engine)) return list;
        return null;
    }

    /// <summary>
    /// Motor de la lista que se está VIENDO. Es el que mandan a enseñar la cabecera, el
    /// pie, el título, los botones y la barra de tareas, y el que reciben Pausar, Parar y
    /// Saltar: lo que ves en pantalla es siempre sobre lo que actúas.
    /// </summary>
    private CopyEngine ViewEngine => EngineOf(_activeList);

    /// <summary>¿Hay alguna copia en marcha, en cualquiera de las listas?</summary>
    private bool AnyEngineRunning
    {
        get
        {
            foreach (var engine in _engines.Values) if (engine.IsRunning) return true;
            return false;
        }
    }

    /// <summary>Las listas que están copiando ahora mismo, en el orden del panel TRABAJOS.</summary>
    private List<TransferList> RunningLists()
    {
        var running = new List<TransferList>();
        foreach (var list in _lists)
            if (_engines.TryGetValue(list.Id, out var engine) && engine.IsRunning) running.Add(list);
        return running;
    }

    /// <summary>La primera lista que está copiando (para los mensajes que hablan de «la copia en curso»).</summary>
    private TransferList? FirstRunningList()
    {
        foreach (var list in _lists)
            if (_engines.TryGetValue(list.Id, out var engine) && engine.IsRunning) return list;
        return null;
    }

    /// <summary>¿Esta lista es la que está copiando ahora mismo?</summary>
    private bool IsListRunning(TransferList? list)
        => list is not null && _engines.TryGetValue(list.Id, out var engine) && engine.IsRunning;

    /// <summary>
    /// Copiando de verdad. Una lista EN PAUSA cuenta como «en marcha» para el motor (sigue viva),
    /// pero no está copiando: al cerrarla o cerrar varias, la pausada se detiene y pasa al Historial.
    /// </summary>
    private bool IsListCopying(TransferList? list)
        => list is not null && _engines.TryGetValue(list.Id, out var engine) && engine.IsRunning && !engine.IsPaused;

    private void ApplyCopierReplacement()
    {
        // Modo seguro: ni se toca el registro ni la integración con el Explorador.
        if (_startupRequest.SafeMode)
        {
            FileLog.Write("Modo seguro: no se aplica la integración con el Explorador.");
            SetStatus("Modo seguro: XoPy funciona sin integración con el Explorador ni interceptor de Ctrl+V.");
            return;
        }
        try
        {
            // Registro y Explorador. Si el sello no ha cambiado (mismo equipo, misma versión), no se toca nada.
            // La primera vez (o tras actualizar) se hace en segundo plano para no congelar la ventana.
            var activar = _settings.ReplaceWindowsCopier;
            void AplicarExplorador()
            {
                try { ShellIntegration.ApplyIfChanged(activar); }
                catch (Exception ex) { FileLog.Write("Integración con el Explorador: " + ex.Message); }
            }
#if XOPY_AUTOPRUEBAS
            if (_startupRequest.EnAutopruebas) AplicarExplorador();
            else
#endif
            Task.Run(AplicarExplorador);

            // El interceptor de Ctrl+V sólo existe mientras XoPy se ejecuta: sin arranque
            // automático, al reiniciar el equipo Windows vuelve a copiar con su copiador y la
            // sustitución no se nota. Se registra el arranque con Windows, pero NO se fuerza
            // «minimizar a la bandeja»: hacerlo hacía que al cerrar con la X la ventana
            // reapareciera en vez de comportarse como el usuario eligió en Preferencias.
            // SOLO en la copia instalada: la portable se queda como el usuario la dejó (de fábrica,
            // sin arranque con Windows). Antes se apuntaba sola al inicio por la configuración compartida.
            if (ShellIntegration.EsCopiaInstalada() && _settings.ReplaceWindowsCopier && !_settings.StartWithWindows)
            {
                _settings.StartWithWindows = true;
                SaveSettingsFile();
                Task.Run(() => ShellIntegration.SetAutoStart(true));
                FileLog.Write("Sustitución real: se activa el arranque de XoPy con Windows " +
                              "para que Ctrl+V siga pasando por XoPy tras reiniciar.");
            }

            if (_settings.ReplaceWindowsCopier)
            {
                if (_pasteHook is not null) return;
                _pasteHook = new ShellPasteHook { Enabled = true };
                _pasteHook.PasteRequested += (files, destination, move, gesto) =>
                {
                    try
                    {
                        if (IsHandleCreated && !IsDisposed)
                            BeginInvoke(new Action(() => HandleExplorerPaste(files.Select(RutasDeRed.ParaElevado).ToList(), destination, move, gesto)));
                    }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                };
                // El hook de teclado se instala después de que la ventana se muestra (en OnShown)
                // para evitar desbordamiento de pila durante el arranque.
                _shellHookInstalled = false;
            }
            else if (_pasteHook is not null)
            {
                _pasteHook.Dispose();
                _pasteHook = null;
                _shellHookInstalled = false;
            }
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo activar el copiador de Windows: " + ex.Message);
        }
    }

    /// <summary>Instala el hook de pegado de teclado tras mostrarse la ventana.</summary>
    /// <summary>Marca de «gancho de teclado puesto». Si sobrevive a la sesión es que XoPy
    /// no cerró bien con el gancho activo (se colgó o lo mataron).</summary>
    private string HookGuardPath => Path.Combine(_store.DataFolder, "gancho.marca");

    /// <summary>
    /// Instala el interceptor de Ctrl+V con un fusible: un gancho global de teclado que se
    /// porte mal puede dejar TODO el equipo sin responder, y entonces el usuario no puede
    /// ni abrir XoPy para desactivarlo. Si dos arranques seguidos terminan sin retirarlo,
    /// no se vuelve a poner y se avisa; se puede reactivar desde Preferencias.
    /// </summary>
    private void InstallShellHookIfNeeded()
    {
        if (_shellHookInstalled || _pasteHook is null) return;
        if (_startupRequest.NoShellHook || _startupRequest.SafeMode)
        {
            FileLog.Write("Modo seguro: no se instala el interceptor de Ctrl+V.");
            return;
        }
        try
        {
            var fallos = 0;
            if (File.Exists(HookGuardPath) && int.TryParse(File.ReadAllText(HookGuardPath).Trim(), out var leidos))
                fallos = leidos;
            if (fallos >= 2)
            {
                FileLog.Write($"Interceptor de Ctrl+V desactivado: {fallos} arranques sin cierre limpio.");
                SetStatus("El interceptor de Ctrl+V se ha desactivado solo porque la sesión anterior no cerró bien. " +
                          "Puedes volver a activarlo en Preferencias → Integración con el Explorador.");
                _settings.ReplaceWindowsCopier = false;
                try { SaveSettingsFile(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                try { File.Delete(HookGuardPath); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                return;
            }
            Directory.CreateDirectory(_store.DataFolder);
            File.WriteAllText(HookGuardPath, (fallos + 1).ToString());

            _pasteHook.Install();
            _shellHookInstalled = true;
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo instalar el hook de pegado: " + ex.Message);
        }
    }

    /// <summary>Cierre limpio: se borra la marca, así el fusible no salta sin motivo.</summary>
    private void ClearHookGuard()
    {
        try { if (File.Exists(HookGuardPath)) File.Delete(HookGuardPath); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Punto de entrada del pegado interceptado. Puede llegar desde el hilo STA del hook
    /// de teclado, así que SIEMPRE se transfiere al hilo de la interfaz antes de tocar
    /// cualquier control: en otro hilo esas llamadas lanzaban NullReferenceException.
    /// </summary>
    private void HandleExplorerPaste(IReadOnlyList<string> files, string destination, bool move, string? gestureKey = null)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(() => HandleExplorerPaste(files, destination, move, gestureKey))); }
            catch (ObjectDisposedException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            catch (InvalidOperationException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            return;
        }
        _ = HandleExplorerPasteAsync(files, destination, move, gestureKey);
    }

    private async Task HandleExplorerPasteAsync(IReadOnlyList<string> files, string destination, bool move, string? gestureKey = null)
    {
        try
        {
            if (IsDisposed) return;
            if (!_uiReady)
            {
                // Si el arranque falló, no hay nada que esperar: se dice y se suelta el pegado.
                if (_arranqueFallido)
                {
                    SetStatus("XoPy no pudo preparar la ventana. Ciérrala y ábrela de nuevo.");
                    return;
                }
                // La UI aún no está construida: se reintenta cuando el formulario esté listo
                // en lugar de descartar el pegado (eso rompía el Ctrl+V al abrir XoPy).
                var captured = files;
                var capturedKey = gestureKey;
                void Retry()
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (IsDisposed) return;
                            if (_uiReady) _ = HandleExplorerPasteAsync(captured, destination, move, capturedKey);
                            else if (_arranqueFallido) SetStatus("XoPy no pudo preparar la ventana. Ciérrala y ábrela de nuevo.");
                            else Retry();
                        }));
                    }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                }
                Retry();
                return;
            }
            // 3.2.6: pegar es una copia: la ventana se reduce ANTES de cualquier selector o aviso (HandleExternalFiles
            // puede abrir uno) y antes de mostrarla. Así no aparece grande y después pequeña.
            if (!_startupRequest.Screenshot) { try { ShrinkToCopyMinimum(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); } }
            await HandleExternalFiles(files, destination, move, isPaste: true, gestureKey: gestureKey);
        }
        catch (NullReferenceException ex)
        {
            FileLog.Write("Error al pegar con XoPy (referencia nula): " + ex);
            SetStatus("No se pudo pegar: la ventana aún se está preparando. Inténtalo otra vez.");
        }
        catch (Exception ex)
        {
            FileLog.Write("Error al pegar con XoPy: " + ex);
            SetStatus("No se pudo pegar desde el Explorador: " + ex.Message);
        }
    }

    /// <summary>
    /// Texto del icono del área de notificación: SOLO EL NOMBRE. Antes ponía «(reemplazo
    /// del copiador de Windows)» y el usuario lo pidió fuera: XoPy sustituye al copiador,
    /// pero no hace falta que lo vaya diciendo al pasar el ratón por el reloj.
    /// </summary>
    internal const string TrayBaseText = "XoPy";

    private ToolStripMenuItem? _trayCopierItem;

    /// <summary>Pone «Desactivar» o «Activar» según esté o no sustituido el copiador.</summary>
    private ToolStripMenuItem? _traySkipItem;
    private ToolStripMenuItem? _trayStopItem;

    /// <summary>
    /// «Saltar» y «Detener» del icono solo tienen sentido con una copia viva (copiando o en pausa).
    /// Sin copia salen apagados, como «Pausar».
    /// </summary>
    private void RefreshTrayTransferItems()
    {
        var viva = RunningLists().Count > 0;
        if (_traySkipItem is not null) _traySkipItem.Enabled = viva;
        if (_trayStopItem is not null) _trayStopItem.Enabled = viva;
    }

    private void RefreshTrayCopierItem()
    {
        if (_trayCopierItem is null) return;
        _trayCopierItem.Text = _settings.ReplaceWindowsCopier ? "Desactivar" : "Activar";
    }

    private Icon? _greyTrayIcon;
    private Icon? _greySource;

    /// <summary>
    /// Icono de la bandeja según el copiador: el que toque (base o progreso de una copia) a
    /// color si está activo, y el mismo en gris si está desactivado.
    /// </summary>
    internal void ApplyTrayCopierIcon()
    {
        _baseIcon ??= Icons.AppIcon();
        var normal = _percentIcon ?? _baseIcon;
        if (_settings.ReplaceWindowsCopier)
        {
            _tray.Icon = normal;
            return;
        }
        if (_greyTrayIcon is null || !ReferenceEquals(_greySource, normal))
        {
            var viejo = _greyTrayIcon;
            _greyTrayIcon = TrayIcons.Disabled(normal);
            _greySource = normal;
            _tray.Icon = _greyTrayIcon;
            viejo?.Dispose();
            return;
        }
        _tray.Icon = _greyTrayIcon;
    }

    /// <summary>Activa o desactiva la sustitución del copiador desde la bandeja. XoPy no se cierra.</summary>
    private void ToggleCopierFromTray()
    {
        _settings.ReplaceWindowsCopier = !_settings.ReplaceWindowsCopier;
        SaveSettingsFile();
        try { ApplyCopierReplacement(); } catch (Exception ex) { FileLog.Write("Desactivar desde bandeja: " + ex.Message); }
        RefreshTrayCopierItem();
        ApplyTrayCopierIcon();
        SetStatus(_settings.ReplaceWindowsCopier
            ? "Copiador de Windows sustituido: Ctrl+V vuelve a pasar por XoPy."
            : "XoPy desactivado como copiador: Ctrl+V usa el de Windows. XoPy sigue abierto.");
    }
    private void BuildTray()
    {
        // Idempotente: si ya está construida (EnsureTrayIcon puede llamarla otra vez)
        // no se duplican elementos de menú ni manejadores de eventos.
        if (_trayBuilt)
        {
            _tray.Visible = true;
            return;
        }
        _trayBuilt = true;

        ApplyTrayCopierIcon();
        // NotifyIcon.Text admite como mucho 63 caracteres.
        _tray.Text = TrayBaseText;
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => RestoreWindow(expandirSinCopias: true);
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreWindow(expandirSinCopias: true);
        };
        Ui.StyleMenu(_trayMenu, _palette);
        var pauseItem = new ToolStripMenuItem("Pausar");
        pauseItem.Click += (_, _) => TogglePause();
        _trayPauseItem = pauseItem;
        _trayMenu.Items.Add("Abrir XoPy", null, (_, _) => RestoreWindow(expandirSinCopias: true));
        _trayMenu.Items.Add(pauseItem);
        _traySkipItem = new ToolStripMenuItem("Saltar el archivo actual", null, (_, _) => SkipCurrent());
        _trayStopItem = new ToolStripMenuItem("Detener", null, (_, _) => StopTransfer());
        _trayMenu.Items.Add(_traySkipItem);
        _trayMenu.Items.Add(_trayStopItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add("Historial", null, (_, _) => ShowHistory());
        _trayMenu.Items.Add("Opciones", null, (_, _) => ShowOptions());
        // «Desactivar» apaga SOLO la sustitución del copiador (Ctrl+V y Mayús+Insert vuelven a
        // Windows) y XoPy sigue abierto. «Activar» la vuelve a encender. No cierra nada.
        _trayCopierItem = new ToolStripMenuItem("Desactivar", null, (_, _) => ToggleCopierFromTray());
        _trayMenu.Items.Add(_trayCopierItem);
        _trayMenu.Opening += (_, _) => { RefreshTrayCopierItem(); RefreshTrayTransferItems(); };
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add("Reiniciar XoPy en segundo plano", null, (_, _) => RestartBackground());
        _trayMenu.Items.Add("Cerrar XoPy", null, (_, _) => ExitApplication());
        _tray.ContextMenuStrip = _trayMenu;
    }
}
