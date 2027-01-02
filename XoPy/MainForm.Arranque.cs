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
/// Arranque externo: lo que llega de otra instancia, del Explorador o de la línea de comandos
/// (pegar, enviar a, ventana aparte, ajustes de una copia). Separado de MainForm.cs sin cambiar código.
/// </summary>
public sealed partial class MainForm
{
    // ---------------------------------------------------------------- arranque externo

    /// <summary>Registro, Explorador y interceptor de Ctrl+V. Se llama después de mostrar la ventana.</summary>
    private void IntegrarConWindows()
    {
        Program.Log("MF14. ApplyCopierReplacement start");
        try { ApplyCopierReplacement(); Program.Log("MF14. ApplyCopierReplacement done"); }
        catch (Exception ex) { Program.Log("MF14. ApplyCopierReplacement FATAL: " + ex.GetType().FullName + " - " + ex.Message); }

        Program.Log("MF15. InstallShellHookIfNeeded start");
        try { InstallShellHookIfNeeded(); Program.Log("MF15. InstallShellHookIfNeeded done"); }
        catch (Exception ex) { Program.Log("MF15. InstallShellHookIfNeeded FATAL: " + ex.GetType().FullName + " - " + ex.Message); }
    }

    /// <summary>
    /// Verdadero si falló un paso ESENCIAL del arranque (construir la interfaz, cargar los ajustes en ella o la
    /// geometría). En ese caso la ventana no se da por lista: ver FinalizarArranque.
    /// </summary>
    private volatile bool _arranqueFallido;

    /// <summary>
    /// FINALIZACIÓN EXPLÍCITA DEL ARRANQUE (3.1.3, P2 11). Es el ÚNICO sitio que activa <c>_uiReady</c>, y solo si la
    /// interfaz se construyó entera. Tras un fallo esencial la ventana queda sin activar: los pegados y arrastres lo
    /// dicen en vez de esperar para siempre. La integración con Windows va después, en otro turno del bucle.
    /// </summary>
    private void FinalizarArranque(bool interfazLista)
    {
        if (!interfazLista)
        {
            Program.Log("MF-OnShown FALLIDO: la interfaz no está completa; _uiReady no se activa.");
            RevelarVentana();
            return;
        }
        _uiReady = true;
        Program.Log("MF-OnShown end (UI lista)");
        if (SettingsStore.HistorialRoto)
            SetStatus("El historial no se pudo leer. Se ha guardado una copia (history.json.roto-…) en la carpeta de datos de XoPy.");

        // ARRANQUE RÁPIDO: la ventana ya está montada y se pinta. La integración con Windows (registro,
        // «Enviar a», Ctrl+V) va DESPUÉS, en otro turno del bucle de mensajes. Las pruebas automáticas la
        // esperan en línea para que su informe sea determinista.
#if XOPY_AUTOPRUEBAS
        if (_startupRequest.EnAutopruebas) IntegrarConWindows();
        else
#endif
        BeginInvoke(new Action(IntegrarConWindows));
    }

    protected override async void OnShown(EventArgs e)
    {
        if (_shown) return;
        _shown = true;

        Program.Log("MF-OnShown start");

        // Detectar si el formulario se cierra inesperadamente
        FormClosing += (_, ce) =>
        {
            Program.Log("MF-FormClosing: Cancel=" + ce.Cancel + " Reason=" + ce.CloseReason);
        };
        FormClosed += (_, _) =>
        {
            Program.Log("MF-Closed: formulario cerrado");
        };

        try
        {
            base.OnShown(e);
            Program.Log("MF-OnShown base.OnShown done");

            // No llamar Show() aqui: el formulario ya esta siendo mostrado por el evento Shown;
            // llamarlo de nuevo causa reentrancy de Windows Forms y puede desbordar la pila (0xc00000fd).
            // Solo el arranque CON WINDOWS (--tray) empieza en la bandeja. Abrir XoPy a mano
            // siempre muestra la ventana: hacer caso aquí a la casilla guardada dejaba al
            // usuario haciendo doble clic en el icono sin que apareciera nada.
            if (_startupRequest.StartMinimized)
            {
                Program.Log("MF-OnShown arranque en bandeja (--tray)");
                _startHidden = true;
            }
            else
            {
                Program.Log("MF-OnShown Activate");
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
                BringToFront();
                Program.Log("MF-OnShown Activate done");
            }

            // === TODA LA INICIALIZACIÓN se movió del constructor a OnShown ===
            // El constructor solo asigna campos. Toda la UI se construye aquí para
            // evitar reentrancy y stack overflow durante el arranque.

            Program.Log("MF1. BuildUi");
            BuildUi();
            Program.Log("MF1. BuildUi done");

            Program.Log("MF2. LoadSettingsIntoUi");
            LoadSettingsIntoUi();
            Program.Log("MF2. LoadSettingsIntoUi done");

            // Modo de ventana de Preferencias: 0 reducida, 1 completa (por defecto) y
            // 2 automático. «Automático» usa la reducida SOLO cuando XoPy se abre para copiar
            // algo (pegado, menú contextual, --to): ahí interesa una ventanita de progreso.
            // Abierto a mano se ve la ventana entera, porque la vista reducida esconde las
            // pestañas y no habría forma de llegar a Destino, Opciones, Estado ni Registro.
            var startingTransfer = _startupRequest.Paths.Count > 0 || _startupRequest.Operation is not null;
            var compactOnStart = _settings.WindowMode switch
            {
                0 => true,
                2 => startingTransfer,
                _ => false
            };
            // En modo captura nunca se usa la vista reducida: las imágenes de documentación
            // tienen que enseñar la ventana completa, con sus pestañas. La excepción es
            // «--screenshot-compact», que existe justamente para fotografiar la ventana
            // pequeña con la que XoPy arranca.
            if (_startupRequest.Screenshot)
                compactOnStart = string.Equals(_startupRequest.ScreenshotMode, "compact", StringComparison.Ordinal);
            // REVISIÓN 3.1.2: la geometría se fija ANTES de la vista. Antes ApplyCompactView corría con la
            // ventana en su tamaño por defecto y ApplyWindowGeometry lo corregía después: dos cambios de
            // tamaño visibles al arrancar. Ahora sale ya con su tamaño definitivo (compacto mínimo si la
            // vista es reducida, el guardado si es completa).
            _compactView = compactOnStart;
            Program.Log("MF3a. ApplyWindowGeometry (antes de la vista)");
            try { ApplyWindowGeometry(); } catch (Exception ex) { Program.Log("MF3a. ApplyWindowGeometry FATAL: " + ex.Message); }
            Program.Log("MF3. ApplyCompactView");
            ApplyCompactView(compactOnStart, persist: false);
            RevelarVentana();
            Program.Log("MF3. ApplyCompactView done");

            Program.Log("MF4. ApplyJobsCollapsed");
            SetJobsVisible(_settings.ShowJobs, persist: false);
            Program.Log("MF4. ApplyJobsCollapsed done");

            Program.Log("MF5. WireEngine");
            WireEngine();
            Program.Log("MF5. WireEngine done");

            Program.Log("MF6. EnsureDefaultList start");
            try { EnsureDefaultList(); Program.Log("MF6. EnsureDefaultList done"); }
            catch (Exception ex) { Program.Log("MF6. EnsureDefaultList FATAL: " + ex.GetType().FullName + " - " + ex.Message); Program.Log("MF6. EnsureDefaultList Stack: " + ex.StackTrace); }

            Program.Log("MF7. geometría aplicada en MF3a");

            Program.Log("MF8. Timer start");
            try { _timer.Tick += (_, _) => TimerTick(); _timer.Start(); Program.Log("MF8. Timer start done"); }
            catch (Exception ex) { Program.Log("MF8. Timer start FATAL: " + ex.GetType().FullName + " - " + ex.Message); }

            Program.Log("MF9. UpdateButtons start");
            try { UpdateButtons(); Program.Log("MF9. UpdateButtons done"); }
            catch (Exception ex) { Program.Log("MF9. UpdateButtons FATAL: " + ex.GetType().FullName + " - " + ex.Message); }

            Program.Log("MF10. UpdateFooter start");
            try { UpdateFooter(); Program.Log("MF10. UpdateFooter done"); }
            catch (Exception ex) { Program.Log("MF10. UpdateFooter FATAL: " + ex.GetType().FullName + " - " + ex.Message); }

            Program.Log("MF11. UpdateHashColumns start");
            try { UpdateHashColumns(); Program.Log("MF11. UpdateHashColumns done"); }
            catch (Exception ex) { Program.Log("MF11. UpdateHashColumns FATAL: " + ex.GetType().FullName + " - " + ex.Message); }

            Program.Log("MF12. UpdateJobs start");
            try { UpdateJobs(); Program.Log("MF12. UpdateJobs done"); }
            catch (Exception ex) { Program.Log("MF12. UpdateJobs FATAL: " + ex.GetType().FullName + " - " + ex.Message); }

            // La bandeja y la sustitución del copiador se activan al final del arranque,
            // cuando la ventana ya está creada y el selector de listas está estable.
            Program.Log("MF13. BuildTray start");
            try { BuildTray(); Program.Log("MF13. BuildTray done"); }
            catch (Exception ex) { Program.Log("MF13. BuildTray FATAL: " + ex.GetType().FullName + " - " + ex.Message); }

#if XOPY_AUTOPRUEBAS
            // Prueba automática de la cola: reordenar, ordenar por tamaño y quitar.
            if (_startupRequest.SelfTestQueue)
            {
                var reportPath = _startupRequest.ScreenshotPath
                    ?? Path.Combine(Path.GetTempPath(), "cola.txt");
                var ok = RunQueueSelfTest(reportPath);
                Environment.Exit(ok ? 0 : 1);
                return;
            }
#endif

        }
        catch (Exception ex)
        {
            // 3.1.3 (P2 11): un fallo en un paso esencial NO deja la ventana como «lista».
            _arranqueFallido = true;
            RevelarVentana();
            Program.Log($"MF-OnShown-FATAL: {ex.GetType().FullName} - {ex.Message}");
            Program.Log($"MF-OnShown-FATAL Stack: {ex.StackTrace}");
            try
            {
                XoMessage.Show("XoPy error en OnShown: " + ex.Message, "XoPy",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // Pasada final de la interfaz ya montada: el evento Shown del primer show no la dispara (ver SegundaPasadaVisible).
        try { SegundaPasadaVisible(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        // Se muestra ya con la geometría y la interfaz definitivas (ver el constructor).
        try { Opacity = 1; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        FinalizarArranque(!_arranqueFallido);
        if (_arranqueFallido) return;

#if XOPY_AUTOPRUEBAS
        // Prueba de repetición (CI): necesita la UI ya lista, porque arranca transferencias
        // por la misma ruta que el botón Copiar. Antes se ejecutaba en OnShown temprano y
        // StartTransfer la rechazaba con «La ventana aún se está preparando».
        if (_startupRequest.SelfTestRepeat)
        {
            var reportPath = _startupRequest.ScreenshotPath
                ?? Path.Combine(Path.GetTempPath(), "repeticion.txt");
            var repeatOk = RunRepeatSelfTest(reportPath);
            Environment.Exit(repeatOk ? 0 : 1);
            return;
        }

        // Prueba de cancelación en los tres motores: parar a mitad no debe tumbar XoPy.
        if (_startupRequest.SelfTestCancel)
        {
            var reportPath = _startupRequest.ScreenshotPath
                ?? Path.Combine(Path.GetTempPath(), "cancelar.txt");
            var cancelOk = RunCancelSelfTest(reportPath);
            Environment.Exit(cancelOk ? 0 : 1);
            return;
        }

        // Prueba de operación mixta: lo cortado se mueve mientras la lista sigue copiando.
        if (_startupRequest.SelfTestMixed)
        {
            var reportPath = _startupRequest.ScreenshotPath
                ?? Path.Combine(Path.GetTempPath(), "mixta.txt");
            var mixedOk = RunMixedSelfTest(reportPath);
            Environment.Exit(mixedOk ? 0 : 1);
            return;
        }

        // Prueba de despliegue: plegar y desplegar carpetas en una lista grande.
        if (_startupRequest.SelfTestExpand)
        {
            var reportPath = _startupRequest.ScreenshotPath
                ?? Path.Combine(Path.GetTempPath(), "desplegar.txt");
            var expandOk = RunExpandSelfTest(reportPath);
            Environment.Exit(expandOk ? 0 : 1);
            return;
        }

        // Medición del bloqueo con una carpeta de 60.000 archivos (asíncrona: la ventana sigue bombeando).
        if (_startupRequest.SelfTestGrande)
        {
            var reportPath = _startupRequest.ScreenshotPath
                ?? Path.Combine(Path.GetTempPath(), "grande.txt");
            var grandeOk = await RunGrandeSelfTestAsync(reportPath);
            Environment.Exit(grandeOk ? 0 : 1);
            return;
        }

        // Prueba de la 2.8.8.x: reordenar sobre «(continuación)», Cancelar por espacio y destino en tiempo acotado.
        if (_startupRequest.SelfTestContinuacion)
        {
            var reportPath = _startupRequest.ScreenshotPath
                ?? Path.Combine(Path.GetTempPath(), "continuacion.txt");
            var continuacionOk = RunContinuacionSelfTest(reportPath);
            Environment.Exit(continuacionOk ? 0 : 1);
            return;
        }

        // Prueba de cola viva: un archivo añadido al principio de una lista que copia se copia
        // en cuanto hay hueco, no al terminar la tanda.
        if (_startupRequest.SelfTestQueueOrder)
        {
            var reportPath = _startupRequest.ScreenshotPath
                ?? Path.Combine(Path.GetTempPath(), "cola-viva.txt");
            var colaOk = RunQueueOrderSelfTest(reportPath);
            Environment.Exit(colaOk ? 0 : 1);
            return;
        }

        // Prueba de los arreglos de la 2.6.7: también necesita la ventana lista, porque
        // comprueba la cabecera, los anchos de columna y el tamaño de la propia ventana.
        if (_startupRequest.SelfTestFixes)
        {
            var reportPath = _startupRequest.ScreenshotPath
                ?? Path.Combine(Path.GetTempPath(), "arreglos.txt");
            var fixesOk = RunFixesSelfTest(reportPath);
            Environment.Exit(fixesOk ? 0 : 1);
            return;
        }

#endif

        // Petición recibida al arrancar (--copy/--move/--to, archivos del Explorador…).
        // Sin esto, abrir XoPy con archivos solo mostraba la ventana vacía.
        // En modo captura también se añaden los archivos: antes la lista salía siempre vacía
        // en las imágenes porque no había destino y esta condición no se cumplía.
        if (_startupRequest.Paths.Count > 0 || _startupRequest.PasteFromClipboard ||
            !string.IsNullOrWhiteSpace(_startupRequest.Destination) || _startupRequest.Screenshot)
        {
            Program.Log("MF-OnShown HandleExternalAsync(startup) start");
            // Primero se aplican destinos, política de conflicto y motor; después se arranca
            // la transferencia desde el llamador, cuando todo está ya fijado.
            try
            {
                await ApplyStartupRequestSettingsAsync();
                if (_startupRequest.Paths.Count > 0 && _startupRequest.Operation is { } startupOperation
                    && !_startupRequest.Screenshot && !AnyEngineRunning)
                {
                    Program.Log("MF-OnShown start transfer " + startupOperation);
                    StartTransfer(startupOperation);
                }
            }
            catch (Exception ex) { Program.Log("MF-OnShown startup request FATAL: " + ex.Message); }
        }

        // Modo captura (solo CI): se hace AL FINAL, cuando la lista ya tiene los archivos.
        // Antes estaba antes de aplicar la petición y la imagen salía siempre vacía.
        if (_startupRequest.Screenshot)
        {
            for (var waited = 0; waited < 15000 && _items.Count == 0 && _startupRequest.Paths.Count > 0; waited += 200)
                await Task.Delay(200);

            Program.Log("MF16. CaptureScreenshot start");
            await WaitForEngineIdleAndCaptureAsync();
            Program.Log("MF16. CaptureScreenshot end");
            // Proceso de un solo uso: se termina sin pasar por el flujo de la bandeja.
            Environment.Exit(0);
        }

        // ── Ventana a la vista o en la bandeja: SE DECIDE AQUÍ, al final del arranque ──
        // Este punto se alcanza siempre. Ponerlo dentro de HandleExternalAsync era el error:
        // ese método solo se ejecuta si hay archivos, pegado o destino, de modo que con
        // «--tray» (arranque con Windows) no se ocultaba, y en el resto de casos se evaluaba
        // también al activar y volvía a esconder la ventana recién mostrada.
        var arranqueConTrabajo = _startupRequest.Paths.Count > 0 || _startupRequest.PasteFromClipboard
            || _startupRequest.Operation is not null || !string.IsNullOrWhiteSpace(_startupRequest.Destination);
        if (_startupRequest.StartMinimized && !arranqueConTrabajo)
        {
            Program.Log("MF17. Arranque en bandeja (--tray)");
            _startHidden = true;
            MinimizeToTray();
        }
        else
        {
            Program.Log("MF17. Arranque con ventana visible");
            EnsureWindowVisible("arranque");
        }
    }

    public void HandleExternalRequest(StartupRequest request)
    {
        // Si aún no se ha construido la interfaz (segunda instancia que llega durante el
        // arranque) se espera a que el formulario esté listo. Sin esto, cualquier referencia
        // a controles todavía sin crear lanza NullReferenceException (error 16387 = 0x80004003).
        if (_uiReady)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => _ = HandleExternalAsync(request, false))); }
                catch (ObjectDisposedException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                catch (InvalidOperationException errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                return;
            }
            _ = HandleExternalAsync(request, false);
            return;
        }

        // Reintento diferido: se espera a que OnShown termine de construir la UI y
        // se vuelve a llamar en el hilo de la interfaz. Con límite para no girar sin fin
        // si la ventana nunca llega a estar lista.
        var attempts = 0;
        void ScheduleRetry()
        {
            if (IsDisposed || ++attempts > 100) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed) return;
                    if (_uiReady) { _ = HandleExternalAsync(request, false); return; }
                    Task.Delay(50).ContinueWith(_ => { try { ScheduleRetry(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); } });
                }));
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        ScheduleRetry();
    }

    /// <summary>
    /// Aplica todo lo pedido por línea de comandos ANTES de iniciar ninguna copia:
    /// destino principal, destinos adicionales (--to2), política de conflicto y motor.
    /// </summary>
    private async Task ApplyStartupRequestSettingsAsync()
    {
        var request = _startupRequest;
        BeginRunOverrides(request, fromPipe: false);
        if (!string.IsNullOrWhiteSpace(request.Destination))
        {
            EnsureDefaultList();
            if (_activeList is not null) _activeList.Destination = request.Destination!;
            if (_destination is not null) _destination.Text = request.Destination!;
        }

        if (request.Conflict is not null) _settings.Conflict = request.Conflict.Value;
        if (request.VerifyAlgorithm is not null) _settings.Verify = request.VerifyAlgorithm.Value;
        if (request.VerifyAfterCopy) _settings.VerifyAfterCopy = true;
        if (request.CopyLockedFiles) _settings.CopyLockedFiles = true;
        if (!request.ResumePartials) _settings.ResumePartials = false;
        if (request.Engine is not null) _engineOverride = request.Engine.Value;
        if (request.WriteChecksumFile)
        {
            _settings.WriteChecksumFile = true;
            if (_settings.Verify == VerifyAlgorithm.None) _settings.Verify = VerifyAlgorithm.Sha256;
        }
        foreach (var extra in request.ExtraDestinations.Where(Directory.Exists))
            if (!_settings.ExtraDestinations.Contains(extra, StringComparer.OrdinalIgnoreCase))
                _settings.ExtraDestinations.Add(extra);
        RefreshExtraDestinations();
        FileLog.Write($"Arranque: destinos extra=[{string.Join(" | ", request.ExtraDestinations)}] " +
                      $"guardados=[{string.Join(" | ", _settings.ExtraDestinations)}]");

        // Con todo ya aplicado se añaden los archivos: el motor leerá --to2 al arrancar.
        if (request.Paths.Count > 0)
            await HandleExternalFiles(request.Paths, request.Destination, request.Operation == OperationType.Move);
        if (request.PasteFromClipboard) await PasteFromClipboardAsync(request.Destination);
    }

    private async Task HandleExternalAsync(StartupRequest request, bool isStartup)
    {
        if (!isStartup)
        {
            // FORMATO MÍNIMO AL PEGAR. Lo que llega de fuera (Ctrl+V, el menú del
            // Explorador, arrastrar y soltar) es una copia, y para una copia el usuario
            // pidió la ventanita de progreso. Si XoPy ya estaba abierto con la lista
            // desplegada, se recoge ANTES de enseñarla: así no se ve primero la ventana
            // grande y después el salto a la pequeña (el parpadeo del informe).
            var traeTrabajo = request.Paths.Count > 0 || request.PasteFromClipboard
                              || request.Operation is not null;
            var quiereReducida = _settings.WindowMode switch
            {
                0 => true,
                2 => traeTrabajo,
                _ => false
            };
            // Primero el tamaño mínimo y después mostrar: así no aparece un instante con el tamaño guardado (3.1.4).
            // 3.2.6: una copia SIEMPRE arranca compacta. Si la ventana está oculta (bandeja), se reduce ANTES de
            // mostrarla, aunque el modo sea «vista completa»; si no, aparecía grande y después encogía.
            if (traeTrabajo && (quiereReducida || !Visible)) { try { ShrinkToCopyMinimum(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); } }
            RestoreWindow();
        }

        // El destino pedido con --to se aplica a la lista y al cuadro de destino antes de
        // añadir los archivos, para que la transferencia arranque sin preguntar nada.
        // CON LA COPIA EN MARCHA NO SE TOCA EL DESTINO DE LA LISTA: el de la copia que corre ya
        // está escrito en disco y cambiarlo haría que la siguiente tanda (o la lista) lo heredara
        // sin que el usuario lo eligiera. Lo que llega con --to va a sus propios archivos.
        if (!string.IsNullOrWhiteSpace(request.Destination))
        {
            EnsureDefaultList();
            if (_activeList is not null && !IsListRunning(_activeList))
            {
                _activeList.Destination = request.Destination!;
                if (_destination is not null) _destination.Text = request.Destination!;
            }
        }

        // Las opciones de la línea de comandos (--overwrite, --skip, --algo…) se aplican
        // ANTES de la transferencia: si no, se usaba la política guardada y no sobrescribía.
        BeginRunOverrides(request, fromPipe: true);
        if (request.Conflict is not null) _settings.Conflict = request.Conflict.Value;
        if (request.VerifyAlgorithm is not null) _settings.Verify = request.VerifyAlgorithm.Value;
        if (request.VerifyAfterCopy) _settings.VerifyAfterCopy = true;
        if (request.CopyLockedFiles) _settings.CopyLockedFiles = true;

        if (request.Paths.Count > 0)
            await HandleExternalFiles(request.Paths, request.Destination, request.Operation == OperationType.Move);
        else if (!string.IsNullOrWhiteSpace(request.Destination))
        {
            // Mismo cuidado que arriba: con la ventana a medio construir esto era un
            // «Object reference not set» y la pantalla se llenaba de cuadros de error
            // encima de una copia que ya estaba corriendo.
            if (_destination is not null && (_activeList is null || !IsListRunning(_activeList)))
                _destination.Text = request.Destination!;
            UpdateTargetTab();
        }
        if (request.PasteFromClipboard) await PasteFromClipboardAsync(request.Destination);

        if (!request.ResumePartials) _settings.ResumePartials = false;
        if (request.Engine is not null) _engineOverride = request.Engine.Value;
        if (request.WriteChecksumFile)
        {
            _settings.WriteChecksumFile = true;
            if (_settings.Verify == VerifyAlgorithm.None) _settings.Verify = VerifyAlgorithm.Sha256;
        }
        if (request.SecureDeletePasses is not null) _settings.SecureDeletePasses = Math.Clamp(request.SecureDeletePasses.Value, 0, 7);
        FileLog.Write($"Comando: destinos extra recibidos=[{string.Join(" | ", request.ExtraDestinations)}] " +
                      $"existen=[{string.Join(" | ", request.ExtraDestinations.Where(Directory.Exists))}] " +
                      $"guardados=[{string.Join(" | ", _settings.ExtraDestinations)}]");
        foreach (var extra in request.ExtraDestinations.Where(Directory.Exists))
            if (!_settings.ExtraDestinations.Contains(extra, StringComparer.OrdinalIgnoreCase))
                _settings.ExtraDestinations.Add(extra);

        // La transferencia pedida por línea de comandos arranca AHORA, cuando --to2, --algo,
        // --overwrite y el motor ya están aplicados. Antes arrancaba dentro del bloque de
        // rutas y por eso el segundo destino (--to2) nunca se copiaba.
        if (!isStartup && request.Paths.Count > 0 && request.Operation is { } cliOperation && !AnyEngineRunning)
            StartTransfer(cliOperation);
        RefreshExtraDestinations();

        var op = request.Operation;
        if (op is not null && _items.Count > 0 && !AnyEngineRunning)
        {
            if (op == OperationType.Delete)
            {
                StartTransfer(op.Value);
            }
            else if (request.AskDestination || string.IsNullOrWhiteSpace(_destination?.Text?.Trim()))
            {
                PromptDestinationAndStart(op.Value);
            }
            else
            {
                StartTransfer(op.Value);
            }
        }

        // Una ACTIVACIÓN (segunda instancia, doble clic en el icono) siempre termina con la
        // ventana a la vista. Antes se volvía a evaluar aquí la lógica de «arrancar en
        // bandeja» y XoPy se escondía justo después de mostrarse: el usuario abría la
        // aplicación y no aparecía NADA.
        // La decisión del ARRANQUE no se toma aquí: este método solo se ejecuta cuando hay
        // archivos, pegado o destino, así que con «--tray» a secas nunca llegaba a correr.
        // Se decide al final de OnShown, que siempre se ejecuta.
        if (!isStartup) EnsureWindowVisible("activacion");

        // Ajustes de una sola ejecución que NO ha recogido ninguna copia (otra en marcha, o la lista
        // espera turno): se guardan para la lista que los recibió y se devuelven ya los permanentes.
        // Antes quedaban activos y los heredaba la siguiente copia del usuario.
        if (_runOverridePending is not null && HasRunOverrides(request) && _activeList is not null)
        {
            _overridesPorLista[_activeList.Id] = request;
            EndRunOverrides();
        }
    }
}
