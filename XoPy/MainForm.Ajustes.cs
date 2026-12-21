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
        // Solo se restaura la POSICIÓN. El tamaño lo decide el modo de ventana (reducida o
        // completa) y el usuario cuando la redimensiona a mano. Restaurar aquí el tamaño
        // guardado deshacía el arranque contraído: la ventana se abría grande.
        var workingArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);

        // ANCHO MÍNIMO = LO QUE PIDE LA BARRA. Si los botones no caben, Windows esconde los
        // últimos («Detener», el primero en caer) en el desplegable « » y el usuario abre
        // el programa con medio juego de botones.
        var barra = EnsureToolbarFits();

        var posX = _settings.WindowX != int.MinValue
            ? _settings.WindowX
            : workingArea.X + (workingArea.Width - Width) / 2;
        var posY = _settings.WindowY != int.MinValue
            ? _settings.WindowY
            : workingArea.Y + (workingArea.Height - Height) / 2;
        if (posX < workingArea.Left - 40 || posX > workingArea.Right - 240) posX = workingArea.Left + 40;
        if (posY < workingArea.Top - 10 || posY > workingArea.Bottom - 180) posY = workingArea.Top + 30;

        StartPosition = FormStartPosition.Manual;
        Location = new Point(posX, posY);

        // NUNCA se abre maximizada. El usuario lo pidió expresamente: XoPy arranca en su
        // ventana normal (el tamaño que tenía la última vez, si cabe en la pantalla) y
        // maximiza quien quiera, cuando quiera.
        WindowState = FormWindowState.Normal;
        if (_compactView)
        {
            // VISTA REDUCIDA AL ARRANCAR: el alto tiene que ser EXACTAMENTE el de lo que se
            // ve (barra + cabecera). ApplyCompactView solo encogía la ventana cuando el
            // usuario pulsaba el botón («persist»), así que al abrir el programa la ventana
            // conservaba su alto grande y quedaba media pantalla negra debajo: ese es el
            // hueco que el usuario señala en cada captura.
            var compactHeight = CompactWindowHeight();
            // El mínimo de la vista reducida también respeta la barra: en reducida la barra
            // de botones sigue estando, y es justo donde más se nota que falte «Detener».
            // Sin tope de pantalla: si el mínimo fuera menor que la barra, los botones de la
            // derecha se ocultarían. Es el mismo mínimo que usa CompactMinimumWidth().
            var compactMin = Math.Max(CompactMinimumWidth(), barra);
            // ANCHO FIJO DE LA VISTA REDUCIDA. Antes se usaba el ancho guardado (_settings.WindowWidth),
            // que es el de la vista completa o el de la última copia: al abrir, XoPy salía más ancho
            // de lo que le corresponde y luego se encogía. Ahora sale siempre a CompactDefaultWidth,
            // y solo sube si la barra de botones lo exige.
            // REVISIÓN 3.1.2: el arranque reducido es el ANCHO MÍNIMO COMPACTO (el que pide la barra de
            // botones), sin pasar por ningún ancho guardado ni por el de la última copia.
            var size = CompactStartSize(compactMin, compactHeight, workingArea.Width);
            MinimumSize = new Size(compactMin, compactHeight);
            try { Size = size; }
            catch { }
        }
        else if (_settings.WindowWidth > 400 && _settings.WindowHeight > 300)
        {
            var width = Math.Min(Math.Max(_settings.WindowWidth, MinimumSize.Width), workingArea.Width);
            var height = Math.Min(_settings.WindowHeight, workingArea.Height);
            try { Size = new Size(width, height); }
            catch { }
        }
    }

    /// <summary>
    /// Genera un PNG con el aspecto real de la ventana y cierra la aplicación. Se usa desde
    /// el workflow «UI preview» para revisar la interfaz en Windows sin tocar el equipo.
    /// </summary>
    /// <summary>
    /// Comprueba el reordenamiento de la cola sin intervención humana: añade tres archivos
    /// de tamaños distintos, los mueve, ordena por tamaño y los quita. Deja el resultado en
    /// el archivo indicado y devuelve true si todo fue bien.
    /// </summary>
    private bool RunQueueSelfTest(string reportPath)
    {
        var report = new List<string>();
        var ok = true;
        var finished = false;
        var folder = Path.Combine(Path.GetTempPath(), "xopy-colatest");

        // Red de seguridad: si algún paso se queda colgado (un escaneo de carpeta esperando
        // al hilo de la interfaz, por ejemplo), a los 45 s se guarda lo conseguido hasta ese
        // momento y se sale con error. Antes la prueba moría sin dejar informe y no había
        // manera de saber en qué línea se había parado.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(45000);
            if (finished) return;
            try
            {
                var partialReport = report.ToList();
                partialReport.Add("error=la prueba se quedó colgada");
                partialReport.Add("resultado=FALLO");
                File.WriteAllLines(reportPath, partialReport);
            }
            catch { }
            Environment.Exit(1);
        })
        { IsBackground = true };
        watchdog.Start();

        try
        {
            Directory.CreateDirectory(folder);
            for (var i = 1; i <= 3; i++)
                File.WriteAllBytes(Path.Combine(folder, $"archivo{i}.bin"), new byte[i * 1024]);

            // XoPy ARRANCA EN VISTA REDUCIDA, y en ese modo la lista y sus botones (↑ ↓
            // quitar, ordenar) están escondidos. «PerformClick» no hace nada sobre un botón
            // que no se ve, así que la prueba daba «el boton subir no movio nada» aunque el
            // reordenado funcionase. Lo primero que hace la prueba es, por tanto, lo mismo
            // que haría el usuario: mostrar la lista.
            ApplyCompactView(false, persist: false);

            // ── Rutas de destino que antes daban «Carpeta de destino no válida» ───────
            var sucia = "  \"" + folder + "\\destino \"  ";
            var limpia = PathTools.CleanFolder(sucia);
            report.Add("ruta_limpia=" + limpia);
            if (!string.Equals(limpia, Path.Combine(folder, "destino"), StringComparison.OrdinalIgnoreCase))
            { report.Add("error=no se limpiaron las comillas ni el espacio final del destino"); ok = false; }
            if (!string.Equals(PathTools.CleanFolder("C:/fotos//2025"), @"C:\fotos\2025", StringComparison.OrdinalIgnoreCase))
            { report.Add("error=no se normalizaron las barras del destino"); ok = false; }
            if (PathTools.FirstForbiddenChar(@"C:\fotos|raras") is null)
            { report.Add("error=no se detectó un carácter prohibido en la ruta"); ok = false; }
            if (PathTools.FirstForbiddenChar(@"C:\fotos\2025") is not null)
            { report.Add("error=se dio por mala una ruta correcta"); ok = false; }

            // ── Línea de comandos ROTA POR LAS COMILLAS ───────────────────────────────
            // Pegar en la raíz de un disco mandaba «--to "E:\"»: la barra final escapa la
            // comilla de cierre y Windows entrega un único argumento con todo pegado
            // («E:" --lista C:\...\xopXXXX.tmp»). Salía «Carpeta de destino no válida» con
            // la orden entera dentro. Se comprueba que XoPy la desenreda.
            // La lista tiene que ser una lista TEMPORAL DE XOPY (xopXXXX.tmp en %TEMP%): cualquier otra ruta
            // se ignora y no se borra. Se comprueban las dos cosas.
            var listaFalsa = ListasTemporales.Crear(new[] { Path.Combine(folder, "archivo1.bin") });
            var rescatada = StartupRequest.Parse(new[] { "--copy", "--to", "E:\" --lista " + listaFalsa });
            report.Add($"rescate_comillas={rescatada.Destination}|archivos={rescatada.Paths.Count}");
            if (!string.Equals(rescatada.Destination, "E:\\", StringComparison.OrdinalIgnoreCase)
                || rescatada.Paths.Count != 1)
            { report.Add("error=no se rescató la carpeta de una línea de comandos mal entrecomillada"); ok = false; }

            var ajena = Path.Combine(folder, "lista-ajena.txt");
            File.WriteAllLines(ajena, new[] { Path.Combine(folder, "archivo1.bin") });
            var ajenaLeida = StartupRequest.Parse(new[] { "--copy", "--lista", ajena });
            if (ajenaLeida.Paths.Count != 0 || !File.Exists(ajena))
            { report.Add("error=--lista leyó o borró un archivo que no es una lista de XoPy"); ok = false; }

            EnsureDefaultList();
            // Esta prueba vuelve a usar la misma lista después de copiar: aquí no se
            // archiva al terminar (eso se comprueba en la prueba de arreglos).
            _archiveWhenFinished = false;
            _windowFollowsCopies = false;
            _settings.Destination = Path.Combine(folder, "destino");
            Directory.CreateDirectory(_settings.Destination);
            _destination.Text = _settings.Destination;

            var paths = Enumerable.Range(1, 3).Select(i => Path.Combine(folder, $"archivo{i}.bin")).ToList();
            WaitForQueueTask(AddPathsAsync(paths, askDestination: false));

            var initial = _items.Where(item => item.Kind == ItemKind.File).Select(item => item.Name).ToList();
            report.Add("inicial=" + string.Join(",", initial));
            if (initial.Count != 3) { report.Add("error=se esperaban 3 archivos"); ok = false; }

            _list.SelectedIndices.Clear();
            var firstItem = _items.FirstOrDefault(item => item.Kind == ItemKind.File);
            if (firstItem is not null && TryRowFor(firstItem.Id, out var firstRow)) SelectRow(firstRow);
            MoveSelected(1);
            var listOrder = _vrows
                .Select(row => (row.Tag as TransferItem)?.Name ?? "?").ToList();
            report.Add("lista_tras_mover=" + string.Join(",", listOrder));
            report.Add("visual_tras_mover=" + string.Join(",", _visualOrder.Select(id => _items.First(i => i.Id == id).Name)));
            // Lo que importa es el orden VISUAL (lo que copia la cola), no _items.
            var afterMove = _vrows
                .Select(row => (row.Tag as TransferItem)?.Name ?? "?")
                .Where(name => name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).ToList();
            report.Add("tras_mover=" + string.Join(",", afterMove));
            if (afterMove.SequenceEqual(initial))
            {
                report.Add("error=mover no cambio el orden | items=" + string.Join(",", _items.Select(i => i.Name))
                    + " | visual=" + string.Join(",", _visualOrder.Select(id => _items.First(i => i.Id == id).Name)));
                ok = false;
            }

            SortAllFilesBySize(invert: true);
            var afterSort = _vrows
                .Select(row => (row.Tag as TransferItem)?.Name ?? "?")
                .Where(name => name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).ToList();
            report.Add("tras_ordenar=" + string.Join(",", afterSort));
            // «Mayor → menor» debe dejar arriba el archivo más grande (archivo3).
            if (afterSort.Count > 0 && afterSort[0] != "archivo3.bin")
            { report.Add("error=el orden por tamano no puso primero al mayor"); ok = false; }

            // ── «Los más grandes primero» CRUZANDO CARPETAS ──────────────────────────
            // Un archivo grande metido en una carpeta tiene que adelantar a los sueltos más
            // pequeños. Antes no pasaba: al estar la carpeta plegada, la lista volvía a
            // juntar su contenido y deshacía el orden por tamaño (y la copia iba igual de
            // mal ordenada que la lista).
            var pesada = Path.Combine(folder, "pesada");
            Directory.CreateDirectory(pesada);
            File.WriteAllBytes(Path.Combine(pesada, "grande.bin"), new byte[9 * 1024]);
            ClearList();
            WaitForQueueTask(AddPathsAsync(new[] { pesada, Path.Combine(folder, "archivo1.bin") },
                askDestination: false));
            SortAllFilesBySize(invert: true);
            var conCarpeta = _vrows
                .Select(row => (row.Tag as TransferItem)?.Name ?? "?")
                .Where(name => name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).ToList();
            report.Add("tamano_cruzando_carpetas=" + string.Join(",", conCarpeta));
            if (conCarpeta.FirstOrDefault() != "grande.bin")
            { report.Add("error=el archivo grande de dentro de una carpeta no quedó el primero"); ok = false; }
            ClearList();
            WaitForQueueTask(AddPathsAsync(
                Enumerable.Range(1, 3).Select(i => Path.Combine(folder, $"archivo{i}.bin")).ToList(),
                askDestination: false));

            // ── Regresión del informe: archivos de RAÍCES DISTINTAS en una lista plana ──
            // Cada uno debe conservar su ruta al reordenar (el destino no cambia) y tiene que
            // poder cruzarse con los de la otra carpeta, no solo con sus hermanos.
            var rootA = Path.Combine(folder, "raizA");
            var rootB = Path.Combine(folder, "raizB");
            Directory.CreateDirectory(rootA);
            Directory.CreateDirectory(rootB);
            File.WriteAllBytes(Path.Combine(rootA, "a1.bin"), new byte[2048]);
            File.WriteAllBytes(Path.Combine(rootA, "a2.bin"), new byte[2048]);
            File.WriteAllBytes(Path.Combine(rootB, "b1.bin"), new byte[2048]);
            ClearList();
            WaitForQueueTask(AddPathsAsync(new[]
            {
                Path.Combine(rootA, "a1.bin"), Path.Combine(rootA, "a2.bin"), Path.Combine(rootB, "b1.bin")
            }, askDestination: false));

            var mixed = _vrows.Select(row => row.Tag as TransferItem).OfType<TransferItem>().ToList();
            report.Add("planas=" + string.Join(",", mixed.Select(item => item.Name)));
            if (mixed.Count != 3) { report.Add("error=la lista plana debía tener 3 filas"); ok = false; }

            // b1 (de otra raíz) debe poder subir por encima de a1 y a2.
            var b1 = mixed.FirstOrDefault(item => item.Name == "b1.bin");
            if (b1 is not null && TryRowFor(b1.Id, out var b1Row))
            {
                _list.SelectedIndices.Clear();
                SelectRow(b1Row);
                MoveSelected(-1);
                MoveSelected(-1);
                var order = _vrows.Select(row => (row.Tag as TransferItem)?.Name ?? "?").ToList();
                report.Add("tras_mover_cruzado=" + string.Join(",", order));
                if (order.FirstOrDefault() != "b1.bin")
                { report.Add("error=no se pudo reordenar un archivo de otra raíz"); ok = false; }
                if (b1.ParentId is not null || !b1.SourcePath.Contains("raizB", StringComparison.OrdinalIgnoreCase))
                { report.Add("error=la raíz del archivo cambió al reordenar"); ok = false; }
            }
            else { report.Add("error=no se encontró b1.bin en las filas"); ok = false; }

            // Copia real de los tres, en el orden elegido, respetando cada raíz.
            _settings.Destination = Path.Combine(folder, "destinoMixto");
            Directory.CreateDirectory(_settings.Destination);
            _destination.Text = _settings.Destination;
            foreach (var item in mixed) item.DestinationPath = Path.Combine(_settings.Destination, Path.GetFileName(item.SourcePath));
            var copyOk = true;
            try
            {
                foreach (var item in mixed)
                {
                    var target = Path.Combine(_settings.Destination, Path.GetFileName(item.SourcePath));
                    File.Copy(item.SourcePath, target, true);
                    if (!File.Exists(target)) copyOk = false;
                    item.State = ItemState.Completed;
                }
            }
            catch (Exception ex) { report.Add("error_copia=" + ex.Message); copyOk = false; }
            report.Add("copia_mixta=" + (copyOk ? "OK" : "FALLO"));
            if (!copyOk) ok = false;
            var copied = Directory.Exists(_settings.Destination)
                ? Directory.GetFiles(_settings.Destination).Length : 0;
            report.Add("archivos_copiados=" + copied);
            if (copied != 3) { report.Add("error=se esperaban 3 archivos copiados"); ok = false; }

            // ── Los BOTONES ↑/↓ (no solo MoveSelected) deben mover de verdad ──
            // El informe decía que reordenar «no funcionaba de ninguna forma»: se comprueban
            // los mismos botones que pulsa el usuario, dos veces, y con archivos de otra raíz.
            ClearList();
            WaitForQueueTask(AddPathsAsync(new[]
            {
                Path.Combine(rootA, "a1.bin"), Path.Combine(rootB, "b1.bin"), Path.Combine(rootA, "a2.bin")
            }, askDestination: false));
            var rowsNow = _vrows.Select(row => row.Tag as TransferItem)
                .OfType<TransferItem>().ToList();
            var last = rowsNow.LastOrDefault();
            if (last is not null && TryRowFor(last.Id, out var lastRow))
            {
                _list.SelectedIndices.Clear();
                SelectRow(lastRow);
                var beforeOrder = _vrows
                    .Select(row => (row.Tag as TransferItem)?.Name ?? "?").ToList();
                _upButton.PerformClick();
                var afterUp = _vrows
                    .Select(row => (row.Tag as TransferItem)?.Name ?? "?").ToList();
                report.Add("boton_arriba=" + string.Join(",", beforeOrder) + " -> " + string.Join(",", afterUp));
                if (afterUp.SequenceEqual(beforeOrder))
                { report.Add("error=el boton subir no movio nada"); ok = false; }
                _list.SelectedIndices.Clear();
                TryRowFor(last.Id, out var againRow);
                if (againRow is not null) SelectRow(againRow);
                _downButton.PerformClick();
                var afterDown = _vrows
                    .Select(row => (row.Tag as TransferItem)?.Name ?? "?").ToList();
                report.Add("boton_abajo=" + string.Join(",", afterDown));
                if (afterDown.SequenceEqual(afterUp))
                { report.Add("error=el boton bajar no movio nada"); ok = false; }
            }
            else { report.Add("error=no se pudo seleccionar la ultima fila"); ok = false; }

            // ── Editar la lista CON una transferencia en marcha ──
            // Antes cualquier edición respondía «Detén la transferencia…». Ahora se puede
            // quitar una fila y añadir otra sin tocar la copia en curso (el motor trabaja
            // sobre su propia instantánea).
            ClearList();
            WaitForQueueTask(AddPathsAsync(new[] { Path.Combine(rootA, "a1.bin"), Path.Combine(rootA, "a2.bin") },
                askDestination: false));
            {
                var beforeEdit = _items.Count(item => item.Kind == ItemKind.File);
                var victim = _vrows.Select(row => row.Tag as TransferItem)
                    .OfType<TransferItem>().FirstOrDefault();
                if (victim is not null) RemoveItems(new[] { victim });
                var afterRemove = _items.Count(item => item.Kind == ItemKind.File);
                report.Add($"quitar_copiando={beforeEdit}->{afterRemove}");
                if (afterRemove != beforeEdit - 1)
                { report.Add("error=no se pudo quitar una fila durante la copia"); ok = false; }

                WaitForQueueTask(AddPathsAsync(new[] { Path.Combine(rootB, "b1.bin") }, askDestination: false));
                var afterAdd = _items.Count(item => item.Kind == ItemKind.File);
                report.Add("anadir_copiando=" + afterAdd);
                if (afterAdd != afterRemove + 1)
                { report.Add("error=no se pudo anadir una fila durante la copia"); ok = false; }
            }

            var before = _items.Count(item => item.Kind == ItemKind.File);
            RemoveItems(_items.Where(item => item.Kind == ItemKind.File).ToList());
            var after = _items.Count(item => item.Kind == ItemKind.File);
            report.Add($"quitados={before - after}");
            if (before - after != before) { report.Add("error=no se quitaron todos"); ok = false; }

            // ── Actualizar la cola NO debe cambiar el archivo que está arriba ──
            // Comprueba tanto el recorte incremental de «En cola» como las inserciones y
            // salidas de «Finalizados». La fila ancla y el orden relativo deben sobrevivir.
            var scrollFolder = Path.Combine(folder, "scroll-estable");
            Directory.CreateDirectory(scrollFolder);
            var scrollPaths = Enumerable.Range(1, 120)
                .Select(index => Path.Combine(scrollFolder, $"fila-{index:D3}.bin")).ToList();
            foreach (var path in scrollPaths) File.WriteAllBytes(path, new byte[64]);
            ClearList();
            SetQueueView(QueueView.Queued);
            WaitForQueueTask(AddPathsAsync(scrollPaths, askDestination: false));

            Guid? VisibleAnchorId()
            {
                if (_list.Items.Count == 0) return null;
                var top = Math.Clamp(CurrentTopIndex(), 0, _list.Items.Count - 1);
                return (_list.Items[top].Tag as TransferItem)?.Id;
            }

            if (_list.Items.Count != scrollPaths.Count)
            {
                report.Add($"error=prueba_scroll_filas_{_list.Items.Count}_de_{scrollPaths.Count}");
                ok = false;
            }
            else
            {
                ScrollToRow(60);
                if (CurrentTopIndex() < 40)
                {
                    report.Add($"error=no_se_pudo_desplazar_la_lista_{CurrentTopIndex()}");
                    ok = false;
                }
                var beforeQueueAnchor = VisibleAnchorId();
                var beforeQueueOrder = _vrows
                    .Select(row => (row.Tag as TransferItem)?.Id).OfType<Guid>().ToList();
                var completedAbove = _list.Items[5].Tag as TransferItem;
                if (completedAbove is null || beforeQueueAnchor is null)
                {
                    report.Add("error=no_se_pudo_preparar_ancla_en_cola");
                    ok = false;
                }
                else
                {
                    completedAbove.State = ItemState.Completed;
                    SyncRows();
                    var afterQueueOrder = _vrows
                        .Select(row => (row.Tag as TransferItem)?.Id).OfType<Guid>().ToList();
                    var expectedQueueOrder = beforeQueueOrder.Where(id => id != completedAbove.Id).ToList();
                    var anchorStable = VisibleAnchorId() == beforeQueueAnchor;
                    var orderStable = afterQueueOrder.SequenceEqual(expectedQueueOrder);
                    report.Add($"scroll_en_cola_ancla={anchorStable},orden={orderStable}");
                    if (!anchorStable || !orderStable)
                    { report.Add("error=la_actualizacion_de_en_cola_movio_el_scroll_o_reordeno_filas"); ok = false; }
                }

                foreach (var item in _items.Where(item => item.Kind != ItemKind.Folder))
                    item.State = ItemState.Completed;
                SetQueueView(QueueView.Finished);
                ScrollToRow(60);
                var beforeFinishedAnchor = VisibleAnchorId();
                var beforeFinishedOrder = _vrows
                    .Select(row => (row.Tag as TransferItem)?.Id).OfType<Guid>().ToList();
                var toggled = _list.Items[5].Tag as TransferItem;
                if (toggled is null || beforeFinishedAnchor is null)
                {
                    report.Add("error=no_se_pudo_preparar_ancla_finalizados");
                    ok = false;
                }
                else
                {
                    toggled.State = ItemState.Pending;
                    SyncRows();
                    var removedAnchorStable = VisibleAnchorId() == beforeFinishedAnchor;
                    var afterRemovalOrder = _vrows
                        .Select(row => (row.Tag as TransferItem)?.Id).OfType<Guid>().ToList();
                    var removedOrderStable = afterRemovalOrder.SequenceEqual(beforeFinishedOrder.Where(id => id != toggled.Id));

                    toggled.State = ItemState.Completed;
                    SyncRows();
                    var insertedAnchorStable = VisibleAnchorId() == beforeFinishedAnchor;
                    var afterInsertionOrder = _vrows
                        .Select(row => (row.Tag as TransferItem)?.Id).OfType<Guid>().ToList();
                    var insertedOrderStable = afterInsertionOrder.SequenceEqual(beforeFinishedOrder);
                    report.Add($"scroll_finalizados_salida={removedAnchorStable},orden={removedOrderStable};entrada={insertedAnchorStable},orden={insertedOrderStable}");
                    if (!removedAnchorStable || !removedOrderStable || !insertedAnchorStable || !insertedOrderStable)
                    { report.Add("error=la_actualizacion_de_finalizados_movio_el_scroll_o_reordeno_filas"); ok = false; }
                }
            }
            foreach (var item in _items.Where(item => item.Kind != ItemKind.Folder))
                item.State = ItemState.Pending;
            SetQueueView(QueueView.Queued);
            ClearList();

            // Prueba del ÁRBOL: carpetas con archivos dentro, orden libre entre carpetas,
            // cabeceras repetidas y plegado. No toca el disco (son rutas inventadas).
            var arbol = QueueSelfTest();
            report.Add("arbol=" + arbol.Replace("\r", string.Empty).Replace("\n", " | "));
            if (!arbol.StartsWith("OK", StringComparison.Ordinal)) ok = false;

            // El modo «solo lo que quepa» tiene que respetar el orden, sumar bytes y tratar
            // cero bytes libres como presupuesto cero (no como «no se pudo consultar»).
            var fitA = new TransferItem { SizeBytes = 6 };
            var fitB = new TransferItem { SizeBytes = 7 };
            var fitC = new TransferItem { SizeBytes = 4 };
            var fitZero = new TransferItem { SizeBytes = 0 };
            var fit = SelectItemsThatFit(new[] { fitA, fitB, fitC, fitZero }, 10);
            var noSpace = SelectItemsThatFit(new[] { fitA, fitB, fitZero }, 0);
            var fitOk = fit.Kept.SequenceEqual(new[] { fitA, fitC, fitZero })
                        && fit.Dropped.SequenceEqual(new[] { fitB })
                        && noSpace.Kept.SequenceEqual(new[] { fitZero })
                        && noSpace.Dropped.SequenceEqual(new[] { fitA, fitB })
                        && RequiredBytes(new[] { fitA, fitB, fitC }) == 17;
            report.Add($"espacio_fit=orden:{fitOk},con_cero:{noSpace.Kept.Count} dentro/{noSpace.Dropped.Count} fuera");
            if (!fitOk) { report.Add("error=el filtro de espacio no ajustó archivos y bytes"); ok = false; }

            bool WaitForTestEngine(CopyEngine engine, int timeoutMs)
            {
                var deadline = Environment.TickCount64 + timeoutMs;
                while (engine.IsRunning && Environment.TickCount64 < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                return !engine.IsRunning;
            }

            var transferEdgeRoot = Path.Combine(folder, "transfer-edge-" + Guid.NewGuid().ToString("N"));
            string? otherVolumeFolder = null;
            Directory.CreateDirectory(transferEdgeRoot);
            try
            {
                // Mover una ruta sobre sí misma es un no-op: no se crea «(1)», no hay error
                // y el archivo original permanece intacto.
                var sameFolder = Path.Combine(transferEdgeRoot, "same");
                Directory.CreateDirectory(sameFolder);
                var samePath = Path.Combine(sameFolder, "keep.bin");
                var sameBytes = new byte[] { 1, 3, 5, 7, 9 };
                File.WriteAllBytes(samePath, sameBytes);
                var sameItem = new TransferItem
                {
                    Kind = ItemKind.File,
                    Operation = OperationType.Move,
                    SourcePath = samePath,
                    RelativePath = Path.GetFileName(samePath),
                    SizeBytes = sameBytes.Length,
                    State = ItemState.Pending
                };
                var sameEngine = new CopyEngine();
                var sameStarted = sameEngine.Start(new[] { sameItem }, new EngineOptions
                {
                    Destination = sameFolder,
                    Conflict = ConflictPolicy.Rename,
                    OnError = ErrorPolicy.Abort,
                    Parallelism = 1,
                    PreserveTimestamps = false
                });
                var sameEnded = sameStarted && WaitForTestEngine(sameEngine, 10000);
                var sameMoveOk = sameEnded && sameItem.State == ItemState.Skipped && sameEngine.Errors == 0
                                 && File.Exists(samePath)
                                 && File.ReadAllBytes(samePath).AsSpan().SequenceEqual(sameBytes)
                                 && !File.Exists(Path.Combine(sameFolder, "keep (1).bin"));
                report.Add($"mover_misma_ruta=inició:{sameStarted},fin:{sameEnded},estado:{sameItem.State},ok:{sameMoveOk}");
                if (!sameMoveOk) { report.Add("error=mover a la misma ruta creó un duplicado o dio error"); ok = false; }

                // Si una copia adicional apunta a otra carpeta, el archivo también se escribe
                // allí, pero no se borra el original que era uno de los destinos solicitados.
                var sameSecondaryFolder = Path.Combine(transferEdgeRoot, "same-secondary");
                Directory.CreateDirectory(sameSecondaryFolder);
                var sameMultiItem = new TransferItem
                {
                    Kind = ItemKind.File,
                    Operation = OperationType.Move,
                    SourcePath = samePath,
                    RelativePath = Path.GetFileName(samePath),
                    SizeBytes = sameBytes.Length,
                    State = ItemState.Pending
                };
                var sameMultiEngine = new CopyEngine();
                var sameMultiStarted = sameMultiEngine.Start(new[] { sameMultiItem }, new EngineOptions
                {
                    Destination = sameFolder,
                    Destinations = new List<string> { sameSecondaryFolder },
                    Conflict = ConflictPolicy.Rename,
                    OnError = ErrorPolicy.Abort,
                    Parallelism = 1,
                    PreserveTimestamps = false
                });
                var sameMultiEnded = sameMultiStarted && WaitForTestEngine(sameMultiEngine, 10000);
                var secondaryCopy = Path.Combine(sameSecondaryFolder, Path.GetFileName(samePath));
                var sameMultiOk = sameMultiEnded && sameMultiItem.State == ItemState.Completed
                                  && sameMultiEngine.Errors == 0 && File.Exists(samePath)
                                  && File.ReadAllBytes(samePath).AsSpan().SequenceEqual(sameBytes)
                                  && File.Exists(secondaryCopy)
                                  && File.ReadAllBytes(secondaryCopy).AsSpan().SequenceEqual(sameBytes);
                report.Add($"mover_destino_mismo_mas_adicional=inició:{sameMultiStarted},fin:{sameMultiEnded},estado:{sameMultiItem.State},ok:{sameMultiOk}");
                if (!sameMultiOk) { report.Add("error=el movimiento múltiple borró un origen que también era destino"); ok = false; }

                // En otra unidad se fuerza el camino de copiar + confirmar. Si ya existe un
                // archivo distinto con igual tamaño, hay que validar el nombre resuelto
                // «(1)», no confundirlo con el conflicto original ni borrar el origen por error.
                var sourceVolume = Path.GetPathRoot(transferEdgeRoot);
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady || string.Equals(drive.RootDirectory.FullName, sourceVolume, StringComparison.OrdinalIgnoreCase)) continue;
                    var candidate = Path.Combine(drive.RootDirectory.FullName, "xopy-move-check-" + Guid.NewGuid().ToString("N"));
                    try
                    {
                        Directory.CreateDirectory(candidate);
                        otherVolumeFolder = candidate;
                        break;
                    }
                    catch { }
                }
                if (otherVolumeFolder is null)
                {
                    report.Add("mover_conflicto_resuelto=omitido (no hay otra unidad escribible)");
                }
                else
                {
                    var sourceFolder = Path.Combine(transferEdgeRoot, "source");
                    var destinationFolder = Path.Combine(otherVolumeFolder, "destination");
                    Directory.CreateDirectory(sourceFolder);
                    Directory.CreateDirectory(destinationFolder);
                    var sourcePath = Path.Combine(sourceFolder, "rename.bin");
                    var destinationPath = Path.Combine(destinationFolder, "rename.bin");
                    var payload = Enumerable.Range(0, 32_123).Select(index => (byte)(index * 37 % 251)).ToArray();
                    var oldTarget = Enumerable.Repeat((byte)0xA5, payload.Length).ToArray();
                    File.WriteAllBytes(sourcePath, payload);
                    File.WriteAllBytes(destinationPath, oldTarget);
                    var renameItem = new TransferItem
                    {
                        Kind = ItemKind.File,
                        Operation = OperationType.Move,
                        SourcePath = sourcePath,
                        RelativePath = Path.GetFileName(sourcePath),
                        SizeBytes = payload.Length,
                        State = ItemState.Pending
                    };
                    var renameEngine = new CopyEngine();
                    var renameStarted = renameEngine.Start(new[] { renameItem }, new EngineOptions
                    {
                        Destination = destinationFolder,
                        Conflict = ConflictPolicy.Rename,
                        OnError = ErrorPolicy.Abort,
                        Parallelism = 1,
                        PreserveTimestamps = false
                    });
                    var renameEnded = renameStarted && WaitForTestEngine(renameEngine, 20000);
                    var renamedTarget = Path.Combine(destinationFolder, "rename (1).bin");
                    var renameOk = renameEnded && renameItem.State == ItemState.Completed && renameEngine.Errors == 0
                                   && !File.Exists(sourcePath)
                                   && File.ReadAllBytes(destinationPath).AsSpan().SequenceEqual(oldTarget)
                                   && File.Exists(renamedTarget)
                                   && File.ReadAllBytes(renamedTarget).AsSpan().SequenceEqual(payload);
                    report.Add($"mover_conflicto_resuelto=inició:{renameStarted},fin:{renameEnded},estado:{renameItem.State},ok:{renameOk}");
                    if (!renameOk) { report.Add("error=el movimiento no confirmó el destino renombrado correctamente"); ok = false; }
                    try { Directory.Delete(otherVolumeFolder, true); } catch { }
                }
            }
            finally
            {
                try { Directory.Delete(transferEdgeRoot, true); } catch { }
                if (otherVolumeFolder is not null)
                    try { Directory.Delete(otherVolumeFolder, true); } catch { }
            }

            // Caso de estrés basado en la captura: 137.399 archivos bajo una carpeta plegada.
            // Es solo el tamaño de esta prueba, NO un máximo del producto: se exige que entren
            // todos en la cola ordenada, que los empates conserven su orden y que la vista siga
            // compacta sin desplegar cientos de miles de filas de golpe.
            const int scaleFiles = 137_399;
            var largeFolder = new TransferItem
            {
                Kind = ItemKind.Folder,
                Name = "carpeta-grande",
                SourcePath = @"X:\carpeta-grande",
                RelativePath = "carpeta-grande",
                State = ItemState.Pending,
                IsExpanded = false
            };
            var largeItems = new List<TransferItem>(scaleFiles);
            for (var index = 1; index <= scaleFiles; index++)
                largeItems.Add(new TransferItem
                {
                    Kind = ItemKind.File,
                    Name = $"archivo-{index:D6}.bin",
                    SourcePath = $@"X:\carpeta-grande\archivo-{index:D6}.bin",
                    RelativePath = Path.Combine("carpeta-grande", $"archivo-{index:D6}.bin"),
                    ParentId = largeFolder.Id,
                    SizeBytes = index % 97,
                    SizeKnown = true,
                    State = ItemState.Pending
                });
            _items.Add(largeFolder);
            _items.AddRange(largeItems);
            var respuestaClock = Stopwatch.StartNew();
            RebuildRows();
            var respuestaMs = respuestaClock.ElapsedMilliseconds;
            _list.SelectedIndices.Clear();
            if (TryRowFor(largeFolder.Id, out var largeFolderRow)) SelectRow(largeFolderRow);
            var largeSortClock = Stopwatch.StartNew();
            SortAllFilesBySize(invert: true);
            largeSortClock.Stop();
            var expectedLargeOrder = largeItems.OrderByDescending(item => item.SizeBytes).Select(item => item.Id);
            var largeOrderOk = _visualOrder.Count == scaleFiles + 1
                               && _visualOrder.Take(scaleFiles).SequenceEqual(expectedLargeOrder)
                               && _visualOrder[^1] == largeFolder.Id;
            // Criterio de respuesta: repintar los 137.399 archivos (plegados) no puede tardar más de 1,5 s.
            var compactRows = respuestaMs <= 1500;
            var selectionKept = SelectedRows().Cast<ListViewItem>()
                .Any(row => row.Tag is TransferItem selected && selected.Id == largeFolder.Id);
            report.Add($"orden_escala={scaleFiles},ms:{largeSortClock.ElapsedMilliseconds},orden:{largeOrderOk},filas_visibles:{_list.Items.Count},selección:{selectionKept},repintado_ms:{respuestaMs}");
            if (!largeOrderOk || !compactRows || !selectionKept)
            {
                report.Add("error=la lista grande perdió elementos, estabilidad, selección o respuesta de la ventana");
                ok = false;
            }
            // Carpeta DESPLEGADA con 137.399 archivos: repintar solo debe crear las filas visibles.
            largeFolder.IsExpanded = true;
            var expandClock = Stopwatch.StartNew();
            RebuildRows();
            var expandMs = expandClock.ElapsedMilliseconds;
            var creadasTrasDesplegar = _planOf.Count;
            report.Add($"desplegada_ms={expandMs},filas_creadas={creadasTrasDesplegar},filas_plan={_plan.Count}");
            if (_filaStack is not null)
                report.Add("pila_fila2000=" + string.Join(" > ", _filaStack.Split('\n').Skip(1).Take(14).Select(line => line.Trim().Replace("   ", " ")).Select(line => line.Length > 150 ? line[..150] : line)));
            if (creadasTrasDesplegar > 300)
            {
                report.Add($"error=al desplegar 137.399 archivos se crearon {creadasTrasDesplegar} filas (solo deben crearse las visibles)");
                ok = false;
            }
            if (expandMs > 3000)
            {
                report.Add($"error=desplegar la carpeta grande tardó {expandMs} ms (la ventana se bloquea)");
                ok = false;
            }
            // Mover y seleccionar DENTRO de la carpeta enorme ya desplegada.
            var kMedio = _plan.Count / 2;
            var movido = _plan[kMedio].Item;
            _list.SelectedIndices.Clear();
            SelectRow(RowOf(_plan[kMedio]));
            var moverClock = Stopwatch.StartNew();
            MoveSelected(-1);
            var moverMs = moverClock.ElapsedMilliseconds;
            var trasMover = _plan.FindIndex(entry => ReferenceEquals(entry.Item, movido));
            report.Add($"mover_en_grande_ms={moverMs},antes={kMedio},despues={trasMover}");
            if (trasMover != kMedio - 1)
            {
                report.Add("error=mover un archivo dentro de la carpeta grande no lo subió una posición");
                ok = false;
            }
            _list.SelectedIndices.Clear();
            var filasAntesCtrlA = _planOf.Count;
            var todoClock = Stopwatch.StartNew();
            SelectAllRows();
            var todoMs = todoClock.ElapsedMilliseconds;
            var marcadas = _list.SelectedIndices.Count;
            report.Add($"ctrl_a_ms={todoMs},marcadas={marcadas},filas_plan={_plan.Count},filas_antes={filasAntesCtrlA},filas_creadas={_planOf.Count}");
            if (marcadas != _plan.Count)
            {
                report.Add("error=Ctrl+A no marcó todas las filas de la carpeta grande");
                ok = false;
            }
            if (_planOf.Count > 1000)
            {
                report.Add($"error=Ctrl+A creó {_planOf.Count} filas de ListView (solo deben crearse las visibles)");
                ok = false;
            }
            if (todoMs > 3000)
            {
                report.Add($"error=Ctrl+A tardó {todoMs} ms con 137.399 archivos");
                ok = false;
            }
            // Quitar tres filas de la carpeta enorme: deben salir de la lista sin crear filas en masa.
            _list.SelectedIndices.Clear();
            var quitar = new[] { 10, 11, 12 }.Select(i => _plan[i].Item).ToList();
            foreach (var index in new[] { 10, 11, 12 }) _list.SelectedIndices.Add(index);
            var antesQuitar = _items.Count;
            var filasAntesQuitar = _planOf.Count;
            var quitarClock = Stopwatch.StartNew();
            RemoveSelected();
            var quitarMs = quitarClock.ElapsedMilliseconds;
            var salieron = quitar.Count(item => !_items.Contains(item));
            report.Add($"quitar_grande_ms={quitarMs},quitadas={antesQuitar - _items.Count},salieron={salieron}/3,filas_creadas_quitar={_planOf.Count - filasAntesQuitar}");
            if (salieron != 3)
            {
                report.Add("error=al quitar tres filas de la carpeta grande no salieron de la lista");
                ok = false;
            }
            if (_planOf.Count - filasAntesQuitar > 1000)
            {
                report.Add("error=quitar en la carpeta grande creó filas de más");
                ok = false;
            }
            _list.SelectedIndices.Clear();
            largeFolder.IsExpanded = false;
            _items.Clear();
            _visualOrder.Clear();
            ResetVirtualRows();
            _rows.Clear();
            _plan.Clear();
            _planOf.Clear();
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }

        finished = true;
        report.Add(ok ? "resultado=OK" : "resultado=FALLO");
        try { File.WriteAllLines(reportPath, report); } catch { }
        return ok;
    }

    /// <summary>
    /// PRUEBA SIMULADA DE LOS ARREGLOS DE LA 2.6.7 (--self-test-arreglos). Repite, sin
    /// tocar nada a mano, cada uno de los fallos que se reportaron sobre la 2.6.6 y
    /// comprueba que ya no ocurren:
    ///   · el orden puesto a mano NO se pierde al replegar y volver a desplegar (nº 5);
    ///   · el ancho de columna que se arrastra se respeta (nº 6);
    ///   · la cabecera lleva el ORIGEN arriba y el DESTINO abajo, con ruta completa (nº 7);
    ///   · «Saltar» funciona también con la copia EN PAUSA (nº 11);
    ///   · dos listas copian A LA VEZ en la misma ventana, cada una lo suyo (nº 8 y 9);
    ///   · mostrar y ocultar la lista conserva el ancho de la ventana (nº 3);
    ///   · con la ventana a la vista no hay un segundo icono junto al reloj (nº 12);
    ///   · al marcar un archivo se resalta su rama entera (nº 4).
    /// Deja el detalle en un archivo de texto y devuelve true si todo pasó.
    /// </summary>
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// SOLO AUTOPRUEBAS. Cierra cualquier cuadro modal que la prueba no esperaba: formularios de XoPy
    /// (avisos con ShowDialog) y cuadros del sistema (MessageBox) de este proceso. Antes un aviso que
    /// salía sin un temporizador propio dejaba el hilo de la prueba bloqueado hasta el watchdog de 20 min.
    /// Los dos cuadros que maneja su propio temporizador («Hay otra copia», «¿A qué lista») se respetan.
    /// Cada cierre queda anotado en el informe como «modal_inesperado».
    /// </summary>
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetWindowTextW")]
    private static extern int GetWindowTextW(IntPtr hwnd, System.Text.StringBuilder text, int maxCount);

    /// <summary>Texto del mensaje de un cuadro del sistema (su primer control «Static»), para el informe.</summary>
    private static string TextoDeCuadro(IntPtr ventana)
    {
        try
        {
            var estatico = FindWindowEx(ventana, IntPtr.Zero, "Static", null);
            if (estatico == IntPtr.Zero) return "(sin texto)";
            var texto = new System.Text.StringBuilder(512);
            GetWindowTextW(estatico, texto, texto.Capacity);
            var resultado = texto.ToString().Replace('\r', ' ').Replace('\n', ' ');
            return resultado.Length > 200 ? resultado[..200] : resultado;
        }
        catch { return "(no se pudo leer)"; }
    }

    private void CerrarModalesInesperados(List<string> report)
    {
        try
        {
            foreach (var form in Application.OpenForms.OfType<Form>().Where(f => f.Visible && f.Modal && !f.IsDisposed).ToList())
            {
                if (form.Text.StartsWith("Hay otra copia", StringComparison.Ordinal)
                    || form.Text.StartsWith("¿A qué lista", StringComparison.Ordinal)) continue;
                report.Add("modal_inesperado=" + form.Text);
                form.Close();
            }

            var pidBuffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(sizeof(uint));
            try
            {
                var ventana = IntPtr.Zero;
                for (var i = 0; i < 5; i++)
                {
                    ventana = FindWindowEx(IntPtr.Zero, ventana, "#32770", null);
                    if (ventana == IntPtr.Zero) break;
                    GetWindowThreadProcessId(ventana, pidBuffer);
                    var pid = (uint)System.Runtime.InteropServices.Marshal.ReadInt32(pidBuffer);
                    if (pid != (uint)Environment.ProcessId) continue;
                    report.Add("modal_inesperado=cuadro del sistema: " + TextoDeCuadro(ventana));
                    PostMessageW(ventana, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
                }
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(pidBuffer); }
        }
        catch { }
    }

    private bool RunFixesSelfTest(string reportPath)
    {
        var report = new List<string>();
        var ok = true;
        var finished = false;
        var folder = Path.Combine(Path.GetTempPath(), "xopy-arreglos");

        var watchdog = new Thread(() =>
        {
            // 1800 s (antes 1200): con las pruebas de 2.8.5 (copias grandes y esperas) el conjunto
            // ya tarda más de 700 s y el reloj cortaba la prueba a medias. El paso de CI espera 1500 s.
            Thread.Sleep(1800000);
            if (finished) return;
            try
            {
                var partialReport = report.ToList();
                partialReport.Add("error=la prueba se quedó colgada");
                partialReport.Add("resultado=FALLO");
                File.WriteAllLines(reportPath, partialReport);
            }
            catch { }
            Environment.Exit(1);
        })
        { IsBackground = true };
        watchdog.Start();

        // Vigilante de cuadros modales inesperados (ver CerrarModalesInesperados).
        var guardia = new System.Windows.Forms.Timer { Interval = 250 };
        guardia.Tick += (_, _) => CerrarModalesInesperados(report);
        guardia.Start();

        void Check(bool condition, string error)
        {
            if (condition) return;
            report.Add("error=" + error);
            ok = false;
        }

        void Pump(int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < until) { Application.DoEvents(); Thread.Sleep(5); }
        }

        bool WaitUntil(Func<bool> condition, int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < until)
            {
                if (condition()) return true;
                Application.DoEvents();
                Thread.Sleep(5);
            }
            return condition();
        }

        try
        {
            if (Directory.Exists(folder)) { try { Directory.Delete(folder, true); } catch { } }
            Directory.CreateDirectory(folder);
            ApplyCompactView(false, persist: false);
            EnsureDefaultList();
            // Nada de cuadros de diálogo durante la prueba: si saliera uno, nadie lo
            // contestaría y el vigilante mataría la prueba sin informe. Y NINGÚN FRENO:
            // la copia tiene que ir a toda velocidad, igual que para el usuario.
            _settings.AskWhenBusy = false;
            _settings.AskWhenPasting = false;
            _settings.Conflict = ConflictPolicy.Overwrite;
            _settings.ConfirmDelete = false;
            _settings.SpeedLimitMiB = 0;
            _settings.VerifyAfterCopy = false;
            // Estas pruebas vuelven a usar la MISMA lista después de copiar, así que el
            // archivado automático se apaga aquí y se enciende solo en la prueba que lo
            // comprueba (la de más abajo).
            _archiveWhenFinished = false;
            _windowFollowsCopies = false;
            report.Add("freno_velocidad=" + _settings.SpeedLimitMiB);

            // ══════════ nº 5: el orden manual aguanta plegar y desplegar MUCHAS VECES ══
            var carpeta = Path.Combine(folder, "grupo");
            var subcarpeta = Path.Combine(carpeta, "dentro");
            Directory.CreateDirectory(subcarpeta);
            foreach (var nombre in new[] { "uno.bin", "dos.bin", "tres.bin" })
                File.WriteAllBytes(Path.Combine(carpeta, nombre), new byte[4096]);
            foreach (var nombre in new[] { "sub1.bin", "sub2.bin" })
                File.WriteAllBytes(Path.Combine(subcarpeta, nombre), new byte[4096]);
            var otra = Path.Combine(folder, "otra");
            Directory.CreateDirectory(otra);
            foreach (var nombre in new[] { "x1.bin", "x2.bin" })
                File.WriteAllBytes(Path.Combine(otra, nombre), new byte[4096]);

            ClearList();
            WaitForQueueTask(AddPathsAsync(new[] { carpeta, otra }, askDestination: false));
            ExpandAll(true);

            List<string> Visibles() => _vrows
                .Select(row => (row.Tag as TransferItem)?.Name ?? "?")
                .Where(name => name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var antes = Visibles();
            report.Add("orden_inicial=" + string.Join(",", antes));
            // Se sube el ÚLTIMO archivo tres posiciones: un orden que no es el natural.
            var ultimo = _items.FirstOrDefault(item => item.Kind != ItemKind.Folder
                && string.Equals(item.Name, antes.LastOrDefault(), StringComparison.Ordinal));
            if (ultimo is not null && TryRowFor(ultimo.Id, out var filaUltimo))
            {
                _list.SelectedIndices.Clear();
                SelectRow(filaUltimo);
                for (var i = 0; i < 3; i++) MoveSelected(-1);
            }
            var editado = Visibles();
            report.Add("orden_editado=" + string.Join(",", editado));
            Check(!editado.SequenceEqual(antes), "mover un archivo no cambió el orden de la lista");

            // DIEZ vueltas de plegar y desplegar TODAS las raíces, comprobando cada vez.
            var fallo = 0;
            var raices = _items.Where(item => item.Kind == ItemKind.Folder && item.ParentId is null).ToList();
            for (var vuelta = 1; vuelta <= 10; vuelta++)
            {
                foreach (var raiz in raices) ToggleExpand(raiz);   // plegar
                var plegado = Visibles();
                foreach (var raiz in raices) ToggleExpand(raiz);   // desplegar
                var vuelto = Visibles();
                if (!vuelto.SequenceEqual(editado))
                {
                    fallo++;
                    if (fallo == 1) report.Add($"orden_roto_en_vuelta_{vuelta}=" + string.Join(",", vuelto));
                }
                if (vuelta == 1) report.Add("orden_plegado=" + string.Join(",", plegado));
            }
            report.Add("vueltas_plegar_desplegar=10,fallos=" + fallo);
            Check(fallo == 0, $"el orden manual se perdió al plegar y desplegar ({fallo} de 10 vueltas)");

            // Y lo mismo con una SUBCARPETA, que es el otro caso que se rompía.
            var sub = _items.FirstOrDefault(item => item.Kind == ItemKind.Folder && item.ParentId is not null);
            var falloSub = 0;
            if (sub is not null)
            {
                for (var vuelta = 0; vuelta < 5; vuelta++)
                {
                    ToggleExpand(sub);
                    ToggleExpand(sub);
                    if (!Visibles().SequenceEqual(editado)) falloSub++;
                }
            }
            report.Add("vueltas_subcarpeta=5,fallos=" + falloSub);
            Check(falloSub == 0, "el orden manual se perdió al plegar y desplegar una subcarpeta");

            // ══════════ nº 4: el resaltado marca SU rama y nada más ════════════════════
            ExpandAll(true);
            var hijoSub = _items.FirstOrDefault(item => item.ParentId is not null && item.Kind != ItemKind.Folder
                && item.SourcePath.Contains("dentro", StringComparison.OrdinalIgnoreCase));
            if (hijoSub is not null && TryRowFor(hijoSub.Id, out var filaSub))
            {
                _list.SelectedIndices.Clear();
                SelectRow(filaSub);
                UpdateHighlightChain();
                var esperados = new HashSet<Guid> { hijoSub.Id };
                var subiendo = hijoSub;
                while (subiendo.ParentId is { } pid && _items.FirstOrDefault(i => i.Id == pid) is { } padreReal)
                {
                    esperados.Add(padreReal.Id);
                    subiendo = padreReal;
                }
                var sobran = _highlightChain.Except(esperados).ToList();
                var faltan = esperados.Except(_highlightChain).ToList();
                report.Add($"resaltado_esperado={esperados.Count},resaltado_real={_highlightChain.Count},sobran={sobran.Count},faltan={faltan.Count}");
                Check(sobran.Count == 0, $"el resaltado marca {sobran.Count} elementos que NO son de la ruta del archivo");
                Check(faltan.Count == 0, "el resaltado no marca todas las carpetas de la ruta del archivo");

                // Y NADA MÁS: las filas por las que pasa el trazo no se iluminan. De ellas
                // solo se pinta en azul la línea vertical que une la carpeta con su hijo.
                var marcadas = RouteRowCount();
                report.Add($"filas_iluminadas={marcadas},de_la_ruta={esperados.Count}");
                Check(marcadas == esperados.Count,
                    $"se iluminan {marcadas} filas y la ruta del archivo solo tiene {esperados.Count}");

                // ══ LA LÍNEA QUE LOS UNE TAMBIÉN VA MARCADA ══════════════════════════
                // Es la queja nº 1: se resaltaba el archivo y su carpeta, pero el trazo
                // que los une se quedaba gris. Se comprueba fila a fila: entre la
                // cabecera y el archivo, la línea de ese nivel tiene que ir marcada; por
                // encima y por debajo, NO.
                var filaArchivo = RouteRowAt(hijoSub.Id);
                var filaCarpeta = RouteOwnerRow(filaArchivo);
                var tramo = 0;
                var fuera = 0;
                if (filaArchivo >= 0 && filaCarpeta >= 0)
                {
                    var nivel = RouteDepthAt(filaCarpeta) + 1;
                    for (var fila = 0; fila < RouteRowTotal(); fila++)
                    {
                        var marcada = RouteLevelMarked(fila, nivel);
                        if (fila >= filaCarpeta && fila <= filaArchivo) { if (marcada) tramo++; }
                        else if (marcada) fuera++;
                    }
                }
                var esperado = filaArchivo - filaCarpeta + 1;
                report.Add($"linea_ruta_marcada={tramo},esperadas={esperado},fuera_de_la_ruta={fuera}");
                Check(filaArchivo > 0 && filaCarpeta >= 0 && tramo == esperado,
                    $"la línea que une la carpeta con el archivo no va marcada entera ({tramo} de {esperado})");
                Check(fuera == 0, $"la línea de la ruta se pinta en {fuera} filas que no son de la rama");

                // ══ LA RUTA BAJA EN ESCALERA, SIN RAYAS DE SOBRA A LA IZQUIERDA ══════
                // En la fila del archivo solo puede ir marcada la línea de SU nivel: las
                // de los niveles de más afuera mueren antes, en la fila de su propia
                // carpeta. Era lo que el usuario veía como tres rayas azules en paralelo.
                var nivelPropio = RouteDepthAt(filaCarpeta) + 1;
                var deMas = 0;
                for (var capa = 1; capa < nivelPropio; capa++)
                    if (RouteLevelMarked(filaArchivo, capa)) deMas++;
                report.Add($"rayas_de_mas_a_la_izquierda={deMas},nivel_del_archivo={nivelPropio}");
                Check(deMas == 0,
                    $"en la fila del archivo se pintan {deMas} líneas de niveles de más afuera");
            }
            // Con varias filas marcadas no se resalta ninguna rama (era puro ruido azul).
            _list.SelectedIndices.Clear();
            foreach (ListViewItem fila in _vrows) SelectRow(fila);
            UpdateHighlightChain();
            report.Add("resaltado_con_seleccion_multiple=" + _highlightChain.Count);
            Check(_highlightChain.Count == 0, "con varias filas marcadas se sigue resaltando la rama");
            _list.SelectedIndices.Clear();

            // ══════════ LOTE 2.7.2 nº 2: «carpeta 1 (continuación)» ═══════════════════
            // La carpeta se parte en TRAMOS: carpeta 1 con sus archivos, carpeta 2 con los
            // suyos y carpeta 1 (continuación) con los que quedaban. Y cada tramo se
            // pliega y se despliega POR SEPARADO.
            ClearList();
            WaitForQueueTask(AddPathsAsync(new[] { carpeta, otra }, askDestination: false));
            ExpandAll(true);

            var raizGrupo = _items.First(item => item.Kind == ItemKind.Folder && item.ParentId is null
                && item.SourcePath.EndsWith("grupo", StringComparison.OrdinalIgnoreCase));
            var raizOtra = _items.First(item => item.Kind == ItemKind.Folder && item.ParentId is null
                && item.SourcePath.EndsWith("otra", StringComparison.OrdinalIgnoreCase));
            var intruso = _items.First(item => item.Kind != ItemKind.Folder
                && string.Equals(item.Name, "x1.bin", StringComparison.OrdinalIgnoreCase));
            var enMedio = _items.First(item => item.Kind != ItemKind.Folder
                && string.Equals(item.Name, "dos.bin", StringComparison.OrdinalIgnoreCase));
            MoveBlockBefore(intruso, enMedio.Id);
            RebuildRows();

            var tramosGrupo = BlockCount(raizGrupo.Id);
            var textos = _vrows.Select(fila => fila.Text).ToList();
            report.Add($"tramos_carpeta1={tramosGrupo},continuacion="
                + textos.Count(texto => texto.Contains("(continuación)", StringComparison.Ordinal)));
            Check(tramosGrupo >= 2, "la carpeta no se parte en tramos al colar un archivo de otra carpeta en medio");
            Check(textos.Any(texto => texto.Contains("(continuación)", StringComparison.Ordinal)),
                "el segundo tramo de la carpeta no se llama «(continuación)»");

            // Seleccionar un archivo del segundo tramo debe iluminar su cadena completa
            // y también el tramo inicial de la raíz.
            var archivoContinuacion = _items.FirstOrDefault(item => item.Kind == ItemKind.File && item.Name == "dos.bin");
            var estaEnContinuacion = archivoContinuacion is not null
                && BlockFiles(raizGrupo.Id, 1).Contains(archivoContinuacion.Name, StringComparer.OrdinalIgnoreCase);
            var filaContinuacion = archivoContinuacion is null
                ? null
                : _plan.FirstOrDefault(row => !row.Header && row.Item.Id == archivoContinuacion.Id);
            if (archivoContinuacion is not null && filaContinuacion is not null && estaEnContinuacion)
            {
                _list.SelectedIndices.Clear();
                if (TryRowFor(archivoContinuacion.Id, out var row)) SelectRow(row);
                UpdateHighlightChain();
                var inicioGrupo = BlockAt(raizGrupo.Id, 0);
                var continuaGrupo = BlockAt(raizGrupo.Id, 1);
                var cadenaCompleta = _highlightChain.Contains(raizGrupo.Id)
                                     && _highlightChain.Contains(archivoContinuacion.Id);
                report.Add($"ruta_desde_continuacion=raiz:{inicioGrupo?.OnRoute},continuacion:{continuaGrupo?.OnRoute},"
                    + $"cadena:{cadenaCompleta}");
                Check(inicioGrupo is { OnRoute: true } && continuaGrupo is { OnRoute: true } && cadenaCompleta,
                    "seleccionar una fila de continuación no señala la cadena hasta el tramo inicial");
            }
            else
            {
                Check(false, "no se encontró el archivo del segundo tramo de la carpeta");
            }
            _list.SelectedIndices.Clear();

            List<string> ArchivosALaVista() => _vrows
                .Select(fila => fila.Tag as TransferItem)
                .Where(dato => dato is not null && dato.Kind != ItemKind.Folder)
                .Select(dato => dato!.Name).ToList();

            var todosLosArchivos = ArchivosALaVista();
            // Se pliega SOLO el segundo tramo: el primero tiene que seguir a la vista. Qué
            // archivos lleva cada tramo lo dice la propia lista (el orden en que el disco
            // devuelve los archivos no es siempre el mismo, así que no se dan por sabidos).
            var delPrimerTramo = BlockFiles(raizGrupo.Id, 0);
            var delSegundoTramo = BlockFiles(raizGrupo.Id, 1);
            var segundoTramo = BlockAt(raizGrupo.Id, 1);
            if (segundoTramo is not null) ToggleBlock(segundoTramo);
            var trasPlegarUno = ArchivosALaVista();
            report.Add($"archivos_con_un_tramo_plegado={trasPlegarUno.Count},de={todosLosArchivos.Count}"
                + $",tramo1={delPrimerTramo.Count},tramo2={delSegundoTramo.Count}");
            Check(trasPlegarUno.Count > 0 && trasPlegarUno.Count < todosLosArchivos.Count,
                $"plegar un tramo no dejó el resto a la vista ({trasPlegarUno.Count} de {todosLosArchivos.Count})");
            Check(delPrimerTramo.Count > 0 && delPrimerTramo.All(trasPlegarUno.Contains),
                "plegar el SEGUNDO tramo escondió también los archivos del primero");
            Check(delSegundoTramo.Count > 0 && !delSegundoTramo.Any(trasPlegarUno.Contains),
                "plegar el segundo tramo no escondió sus archivos");
            // Y al desplegarlo vuelve todo exactamente igual.
            var segundoOtraVez = BlockAt(raizGrupo.Id, 1);
            if (segundoOtraVez is not null) ToggleBlock(segundoOtraVez);
            var vueltaTramos = ArchivosALaVista();
            report.Add("tramo_vuelve_igual=" + vueltaTramos.SequenceEqual(todosLosArchivos));
            Check(vueltaTramos.SequenceEqual(todosLosArchivos),
                "desplegar el tramo no dejó la lista como estaba");

            // Plegada entera, la carpeta sigue enseñando sus tramos y ningún archivo suyo.
            SetFolderExpanded(raizGrupo, false);
            RebuildRows();
            var plegadaDelTodo = ArchivosALaVista();
            report.Add($"tramos_plegada={BlockCount(raizGrupo.Id)},archivos_visibles={plegadaDelTodo.Count}");
            Check(!delPrimerTramo.Any(plegadaDelTodo.Contains) && !delSegundoTramo.Any(plegadaDelTodo.Contains),
                "plegar la carpeta entera dejó archivos suyos a la vista");
            Check(BlockCount(raizGrupo.Id) == tramosGrupo,
                "al plegar la carpeta entera se pierden sus tramos (no se comporta igual plegada que desplegada)");
            SetFolderExpanded(raizGrupo, true);
            RebuildRows();
            _ = raizOtra;

            // ══════════ LOTE 2.7.2 nº 8: ordenar por tamaño ═══════════════════════════
            var grandes = Path.Combine(folder, "tamanos");
            var grandesB = Path.Combine(grandes, "dentro");
            Directory.CreateDirectory(grandesB);
            File.WriteAllBytes(Path.Combine(grandes, "peque.bin"), new byte[2048]);
            File.WriteAllBytes(Path.Combine(grandes, "enorme.bin"), new byte[200000]);
            File.WriteAllBytes(Path.Combine(grandesB, "mediano.bin"), new byte[40000]);
            ClearList();
            WaitForQueueTask(AddPathsAsync(new[] { grandes }, askDestination: false));
            ExpandAll(true);
            SortAllFilesBySize(invert: true);
            var porTamano = _vrows
                .Select(fila => fila.Tag as TransferItem)
                .Where(dato => dato is not null && dato.Kind != ItemKind.Folder)
                .Select(dato => dato!.SizeBytes).ToList();
            var bienOrdenado = porTamano.Count >= 3 && porTamano.SequenceEqual(porTamano.OrderByDescending(x => x));
            report.Add("orden_tamano_mayor_primero=" + string.Join(",", porTamano));
            Check(bienOrdenado, "ordenar por tamaño (los más grandes primero) no ordena la lista");
            // Y el clic en la cabecera «Tamaño» hace lo mismo, invirtiendo al segundo clic.
            ListColumnClick(null, new ColumnClickEventArgs(2));
            var trasClic = _vrows
                .Select(fila => fila.Tag as TransferItem)
                .Where(dato => dato is not null && dato.Kind != ItemKind.Folder)
                .Select(dato => dato!.SizeBytes).ToList();
            report.Add("orden_tamano_clic=" + string.Join(",", trasClic));
            Check(trasClic.Count >= 3 && (trasClic.SequenceEqual(trasClic.OrderBy(x => x))
                    || trasClic.SequenceEqual(trasClic.OrderByDescending(x => x))),
                "el clic en la cabecera «Tamaño» no ordena por tamaño");

            // ══════════ LOTE 2.7.2 nº 7: el rayo no dice «multihilo» ══════════════════
            var antesRayo = _settings.MultiThreadCopy;
            var autoAntesRayo = _settings.MultiThreadAuto;
            _settings.MultiThreadAuto = false;   // la prueba fija el número a mano
            _settings.MultiThreadCopy = true;
            var rayoSi = MultiThreadLabel();
            _settings.MultiThreadCopy = false;
            var rayoNo = MultiThreadLabel();
            _settings.MultiThreadCopy = antesRayo;
            _settings.MultiThreadAuto = autoAntesRayo;
            UpdateMultiThreadButton();
            report.Add($"rayo_encendido={rayoSi},rayo_apagado={rayoNo}");
            Check(!rayoSi.Contains("ultihilo", StringComparison.OrdinalIgnoreCase)
                  && !rayoNo.Contains("ultihilo", StringComparison.OrdinalIgnoreCase),
                "el botón del rayo sigue diciendo «multihilo»");
            Check(rayoNo == "NO" && int.TryParse(rayoSi, out _),
                $"el botón del rayo debe decir «NO» (en mayúsculas) o un número, y dice «{rayoNo}» / «{rayoSi}»");

            // ══════════ LOTE 2.7.2 nº 3 y 4: Pausar/Reanudar y la bandeja ═════════════
            var origenBoton = Path.Combine(folder, "botonOrigen");
            var destinoBoton = Path.Combine(folder, "botonDestino");
            Directory.CreateDirectory(origenBoton);
            Directory.CreateDirectory(destinoBoton);
            // Bastantes archivos para que la copia dure lo suficiente como para pausarla de
            // verdad. NO se frena la copia para que la prueba cuadre: se copia MÁS.
            var bloque = new byte[192 * 1024];
            for (var i = 1; i <= 600; i++) File.WriteAllBytes(Path.Combine(origenBoton, $"p{i:0000}.bin"), bloque);

            ClearList();
            _destination.Text = destinoBoton;
            if (_activeList is not null) _activeList.Destination = destinoBoton;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenBoton, "*.bin"), askDestination: false));
            var listaCopiando = _activeList;
            StartTransfer(OperationType.Copy);
            WaitUntil(() => ViewEngine.IsRunning, 20000);
            UpdateButtons();
            var textoCopiando = _pauseButton.Text;
            var seguiaCopiando = ViewEngine.IsRunning;
            TogglePause();
            var textoEnPausa = _pauseButton.Text;

            // Con la copia EN PAUSA se cambia a otra lista: el botón tiene que decir
            // «Pausar» (esta lista no está copiando), y al volver, «Reanudar».
            var listaVacia = NewSideList(destinoBoton);
            SwitchToList(listaVacia);
            UpdateButtons();
            var textoEnOtraLista = _pauseButton.Text;
            var jobs = ActiveJobs();
            SwitchToList(listaCopiando);
            UpdateButtons();
            var textoAlVolver = _pauseButton.Text;
            report.Add($"boton_copiando={textoCopiando},en_pausa={textoEnPausa},"
                + $"en_otra_lista={textoEnOtraLista},al_volver={textoAlVolver}");
            report.Add("copia_seguia_en_marcha=" + seguiaCopiando);
            Check(seguiaCopiando, "la copia de prueba terminó antes de poder pausarla (prueba no concluyente)");
            if (seguiaCopiando)
            {
                Check(textoCopiando == "Pausar", "con la lista copiando el botón no dice «Pausar»");
                Check(textoEnPausa == "Reanudar", "con la lista en pausa el botón no dice «Reanudar»");
                Check(textoEnOtraLista == "Pausar", "mirando otra lista el botón sigue diciendo «Reanudar»");
                Check(textoAlVolver == "Reanudar", "al volver a la lista en pausa el botón no dice «Reanudar»");
            }

            // La bandeja cuenta TODAS las copias activas o en pausa, con su porcentaje.
            report.Add($"bandeja_copias={jobs.Count},porcentajes="
                + string.Join("/", jobs.Select(job => job.Percent)));
            Check(jobs.Count >= 1, "la bandeja no ve ninguna copia activa o en pausa");
            Check(jobs.All(job => job.Percent is >= 0 and <= 100),
                "la bandeja enseña porcentajes imposibles");

            TogglePause();
            WaitUntil(() => !ViewEngine.IsPaused, 5000);
            StopTransfer();
            WaitForEngineIdle(60000);
            Pump(300);
            var jobsFinal = ActiveJobs();
            report.Add("bandeja_tras_terminar=" + jobsFinal.Count);
            Check(jobsFinal.Count == 0, $"al terminar siguen contándose {jobsFinal.Count} copias en la bandeja");
            // ══════════ LOTE 2.7.2 nº 5: la lista no se come el procesador ════════════
            // Repasar la lista (SyncRows) con miles de elementos tiene que ser BARATO: si
            // no, el repaso de la ventana se come el procesador que necesita la copia y
            // la velocidad se desploma (era parte del «va a 25 MB/s»).
            var relojRepaso = System.Diagnostics.Stopwatch.StartNew();
            for (var vuelta = 0; vuelta < 20; vuelta++) SyncRows();
            relojRepaso.Stop();
            report.Add($"repaso_lista_ms={relojRepaso.ElapsedMilliseconds},elementos={_items.Count}");
            Check(relojRepaso.ElapsedMilliseconds < 6000,
                $"repasar la lista 20 veces tardó {relojRepaso.ElapsedMilliseconds} ms: eso frena la copia");

            if (_lists.Contains(listaVacia)) DeleteList(listaVacia, ask: false);
            // Al terminar una copia, la vista salta sola a «Finalizados»: se vuelve a «En
            // cola» para que las pruebas de abajo sigan viendo lo que añaden.
            ClearList();
            _queueView = QueueView.Queued;
            UpdateQueueViewButtons();
            RebuildRows();

            // ══════════ nº 6: los anchos de columna se respetan ════════════════════════
            _list.Columns[2].Width = 173;
            ColumnWidthDragged(2);
            UpdateHashColumns();
            ResizeColumns();
            report.Add("ancho_tamano=" + _list.Columns[2].Width);
            Check(_list.Columns[2].Width == 173, "el ancho de columna puesto a mano se perdió al repartir");
            ResetColumnWidths();

            // ══════════ nº 3: el ancho de la ventana se conserva ═══════════════════════
            var anchoAntes = Width;
            ApplyCompactView(true, persist: true);
            var anchoBanda = Math.Min(Screen.FromControl(this).WorkingArea.Width - 20, Math.Max(900, anchoAntes + 120));
            Width = anchoBanda;
            ApplyCompactView(false, persist: true);
            report.Add($"ancho_banda={anchoBanda},ancho_tras_mostrar={Width}");
            Check(Math.Abs(Width - anchoBanda) <= 4,
                $"mostrar la lista cambió el ancho de la ventana ({anchoBanda} -> {Width})");

            // ══════════ nº 12: un icono junto al reloj, no dos ═════════════════════════
            // La prueba puede correr con la ventana oculta (arranque en bandeja): entonces el
            // icono de bandeja es el correcto y la comprobación no dice nada. Se pone la
            // ventana a la vista como lo vería el usuario.
            EnsureWindowVisible("prueba icono de bandeja");
            for (var t = 0; t < 10; t++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
            report.Add($"ventana_visible={Visible},arranque_oculto={_startHidden}");
            _settings.AlwaysShowTrayIcon = false;
            EnsureTrayIcon();
            report.Add("icono_bandeja_encendido=" + _tray.Visible);
            UpdateTrayPresence();
            report.Add("icono_bandeja_con_ventana=" + _tray.Visible);
            Check(!_tray.Visible, "con la ventana a la vista sigue habiendo un segundo icono junto al reloj");
            _settings.AlwaysShowTrayIcon = true;
            UpdateTrayPresence();
            report.Add("icono_bandeja_siempre=" + _tray.Visible);
            Check(_tray.Visible, "la casilla «mostrar siempre el icono» no lo enseña");
            _settings.AlwaysShowTrayIcon = false;
            UpdateTrayPresence();

            // ══════════ nº 7: origen arriba, destino abajo ═════════════════════════════
            var destinoPrueba = Path.Combine(folder, "destino7");
            Directory.CreateDirectory(destinoPrueba);
            _destination.Text = destinoPrueba;
            if (_activeList is not null) _activeList.Destination = destinoPrueba;
            var hoja = _items.FirstOrDefault(item => item.Kind != ItemKind.Folder);
            if (hoja is not null)
            {
                hoja.DestinationPath = Path.Combine(destinoPrueba, "grupo", hoja.Name);
                UpdateTransferHeader(1, 0, hoja, 0, hoja.SizeBytes, 0);
                report.Add("cabecera_arriba=" + _hdrTargetPath.Text);
                report.Add("cabecera_abajo=" + _hdrCopyPath.Text);
                Check(string.Equals(_hdrTargetPath.Text, hoja.SourcePath, StringComparison.OrdinalIgnoreCase),
                    "la línea de arriba no enseña la ruta completa del ORIGEN");
                Check(_hdrCopyPath.Text.StartsWith(hoja.DestinationPath, StringComparison.OrdinalIgnoreCase),
                    "la línea de abajo no enseña la ruta completa del DESTINO");
            }

            // ══════════ nº 11: saltar con la copia EN PAUSA ════════════════════════════
            // Aquí se mira SALTAR y, justo después, el TIEMPO QUE QUEDA. Para poder medir
            // el tiempo que queda hace falta que la copia dure unos segundos: desde que
            // XoPy copia varios archivos a la vez, 150 MB se van en menos de dos y no daba
            // tiempo ni a tomar una muestra. Solo en esta prueba se le pone freno (16 MiB/s)
            // y se quita al acabarla. La VELOCIDAD de verdad se mide aparte, sin freno
            // ninguno, en el paso «Prueba de rendimiento» de la compilación.
            var origenSalto = Path.Combine(folder, "salto");
            Directory.CreateDirectory(origenSalto);
            // 192 KiB por archivo: desde la 2.7.2 se copian varios archivos a la vez y, con
            // archivos de 16 KiB, las copias de prueba terminaban antes de poder mirarlas
            // (la de la lista A acababa antes de arrancar la B). Con este tamaño cada copia
            // dura unos segundos SIN ponerle freno a nada, que es la condición del usuario.
            var relleno = new byte[192 * 1024];
            for (var i = 1; i <= 800; i++)
                File.WriteAllBytes(Path.Combine(origenSalto, $"s{i:0000}.bin"), relleno);
            var destinoSalto = Path.Combine(folder, "destino-salto");
            Directory.CreateDirectory(destinoSalto);

            ClearList();
            _destination.Text = destinoSalto;
            if (_activeList is not null) _activeList.Destination = destinoSalto;
            WaitForQueueTask(AddPathsAsync(new[] { origenSalto }, askDestination: false));
            _settings.SpeedLimitMiB = 16;        // solo para esta prueba (ver arriba)
            report.Add("freno_solo_en_la_prueba_del_tiempo=" + _settings.SpeedLimitMiB);
            StartTransfer(OperationType.Copy);

            WaitUntil(() => _items.Any(item => item.State == ItemState.Running), 20000);
            var enCurso = _items.FirstOrDefault(item => item.State == ItemState.Running);
            report.Add("salto_archivo=" + (enCurso?.Name ?? "ninguno"));
            Check(enCurso is not null, "la copia de la prueba de salto no llegó a empezar");

            TogglePause();
            Pump(300);
            report.Add("salto_en_pausa=" + ViewEngine.IsPaused);
            var marcado = ViewEngine.SkipCurrent();
            report.Add("salto_marcado_en_pausa=" + marcado);
            Check(marcado, "«Saltar» no marcó nada con la copia en pausa");
            TogglePause();                      // reanudar: el archivo marcado debe caerse

            // ══════════ el tiempo que queda: ni bandazos ni cifras infladas ═══════════
            // Se apunta CUÁNDO se tomó cada muestra: al terminar la copia se sabe cuánto
            // faltaba de verdad en ese instante, y así se comprueba que el número que se
            // enseñaba no era un disparate (el «15 minutos» de una copia de dos).
            var muestras = new List<double>();
            var instantes = new List<long>();
            var arranqueMuestreo = Environment.TickCount64;
            var hastaMuestras = arranqueMuestreo + 8000;
            while (Environment.TickCount64 < hastaMuestras && ViewEngine.IsRunning)
            {
                var queda = ViewEngine.Remaining;
                if (queda > TimeSpan.Zero)
                {
                    muestras.Add(queda.TotalSeconds);
                    instantes.Add(Environment.TickCount64);
                }
                Application.DoEvents();
                Thread.Sleep(250);
            }
            var saltos = 0;
            for (var i = 1; i < muestras.Count; i++)
            {
                var anterior = Math.Max(1, muestras[i - 1]);
                // Un salto es que el tiempo restante se triplique de una muestra a la
                // siguiente (un cuarto de segundo): eso es lo que el usuario veía cuando
                // pasaba «de minutos a segundos y de ahí a horas».
                if (muestras[i] > anterior * 3) saltos++;
            }
            report.Add($"tiempo_muestras={muestras.Count},saltos={saltos}");
            Check(saltos == 0, $"el tiempo que queda sigue dando bandazos ({saltos} saltos de más del triple)");
            // Si no hubo muestras, esta prueba no ha comprobado NADA: se dice en voz alta.
            Check(muestras.Count >= 3,
                $"la copia terminó antes de poder mirar el tiempo que queda ({muestras.Count} muestras)");

            // Se espera a que pare ESTE motor (no «todos»): el tiempo que queda que se
            // estaba midiendo es el suyo, y con otra lista copiando al lado la cuenta
            // salía mal.
            WaitUntil(() => !ViewEngine.IsRunning, 180000);
            var finCopia = Environment.TickCount64;
            WaitForEngineIdle(180000);
            // Para cada muestra: lo que decía que faltaba contra lo que faltó de verdad.
            var exagerado = 0;
            var peor = 0d;
            for (var i = 0; i < muestras.Count; i++)
            {
                var realQueda = (finCopia - instantes[i]) / 1000d;
                if (realQueda < 1) continue;
                var veces = muestras[i] / realQueda;
                if (veces > peor) peor = veces;
                // Margen de sobra: se admite hasta el cuádruple. Lo que no se admite es
                // decir quince minutos cuando faltan dos.
                if (muestras[i] > realQueda * 4 + 5) exagerado++;
            }
            report.Add($"tiempo_exagerado={exagerado},peor_factor={peor:0.0}");
            Check(exagerado == 0, $"el tiempo que queda se infló en {exagerado} muestras (hasta {peor:0.0} veces lo real)");

            var saltados = _items.Count(item => item.State == ItemState.Skipped);
            var completados = _items.Count(item => item.Kind != ItemKind.Folder && item.State == ItemState.Completed);
            report.Add($"salto_saltados={saltados},completados={completados}");
            Check(saltados >= 1, "el archivo no se saltó al reanudar");
            Check(completados >= 600, $"tras saltar uno, los demás no se copiaron (solo {completados})");

            // Y lo que se saltó DEJA DE CONTAR: si siguiera pesando en el total, la barra
            // no llegaría al cien por cien y el tiempo que queda se quedaría inflado con
            // unos megas que ya nadie va a escribir.
            var totalMotor = ViewEngine.TotalBytes;
            var hechoMotor = ViewEngine.DoneBytes;
            report.Add($"saltados_descontados=hecho={hechoMotor},total={totalMotor}");
            Check(totalMotor > 0 && hechoMotor >= totalMotor * 0.999,
                $"con {saltados} archivos saltados la copia se quedó en {hechoMotor} de {totalMotor} bytes (no llega al 100 %)");
            // FUERA EL FRENO: lo que viene detrás vuelve a ir a toda velocidad.
            _settings.SpeedLimitMiB = 0;
            report.Add("freno_del_tiempo_retirado=" + _settings.SpeedLimitMiB);

            // ══════════ pegar con una copia EN PAUSA no puede quedarse en nada ════════
            // (lo que pasaba: los archivos entraban en la lista pausada y allí se morían)
            {
                var origenPausa = Path.Combine(folder, "pausaOrigen");
                var destinoPausa = Path.Combine(folder, "pausaDestino");
                Directory.CreateDirectory(origenPausa);
                Directory.CreateDirectory(destinoPausa);
                for (var i = 1; i <= 800; i++) File.WriteAllBytes(Path.Combine(origenPausa, $"p{i:0000}.bin"), relleno);

                var listaOcupada = new TransferList { Name = "En pausa", Destination = destinoPausa };
                _lists.Add(listaOcupada);
                SwitchToList(listaOcupada);
                _destination.Text = destinoPausa;
                WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenPausa, "*.bin"), askDestination: false));
                StartTransfer(OperationType.Copy);
                WaitUntil(() => EngineOf(listaOcupada).IsRunning, 20000);
                TogglePause();
                Pump(400);
                var enPausa = EngineOf(listaOcupada).IsPaused;
                report.Add($"pegar_lista_en_pausa={enPausa}");
                Check(enPausa, "no se pudo dejar la lista en pausa para la prueba de pegado");

                var decision = AutoListDecision(destinoPausa);
                var esOtra = decision is not null && !ReferenceEquals(decision.Value.List, listaOcupada);
                report.Add($"pegar_abre_lista_nueva={esOtra}");
                Check(esOtra, "pegar con una copia en pausa sigue metiendo los archivos en la lista pausada");

                TogglePause();
                Pump(200);
                StopTransfer();
                WaitForEngineIdle(60000);
                SwitchToList(listaOcupada);
            }

            // ══════════ las columnas enseñan el dato entero, sin recortar ═════════════
            ResetColumnWidths();
            Pump(200);
            // C-05 (decisión del usuario): si TODO cabe en la ventana, ninguna columna corta el dato.
            // Si no cabe, lo que sobra se corta con «…» y las columnas no pasan del ancho de la ventana.
            var medidas = MeasureColumnContent();
            var recortadas = 0;
            var pideTodo = 0;
            if (medidas is not null)
                for (var index = 0; index <= 4; index++)
                {
                    pideTodo += medidas[index];
                    if (_list.Columns[index].Width > 0 && _list.Columns[index].Width + 2 < medidas[index]) recortadas++;
                }
            var cabeTodo = pideTodo + 8 <= _list.ClientSize.Width;
            report.Add($"columnas_recortadas={recortadas},cabe_todo={cabeTodo},progreso={_list.Columns[4].Width},nombre={_list.Columns[0].Width}");
            Check(!cabeTodo || recortadas == 0, $"{recortadas} columnas recortan el dato aunque la ventana tiene sitio para todo");

            // ══════════ nº 8 y 9: dos listas copiando A LA VEZ, a toda velocidad ═══════
            var origenA = Path.Combine(folder, "parA");
            var origenB = Path.Combine(folder, "parB");
            Directory.CreateDirectory(origenA);
            Directory.CreateDirectory(origenB);
            // POCOS ARCHIVOS Y GORDOS: 200 de 512 KiB (100 MB por lista). Lo que esta prueba
            // mira es que DOS LISTAS COPIEN A LA VEZ, no lo rápido que van, así que aquí
            // —y solo aquí— se le pone un freno a la velocidad: desde que XoPy copia varios
            // archivos a la vez, 100 MB vuelan y la lista A terminaba mientras la ventana
            // todavía estaba cambiando a la lista B, así que nunca llegaban a coincidir.
            // El freno se quita en cuanto termina esta prueba.
            var gordo = new byte[512 * 1024];
            for (var i = 1; i <= 200; i++) File.WriteAllBytes(Path.Combine(origenA, $"a{i:0000}.bin"), gordo);
            for (var i = 1; i <= 200; i++) File.WriteAllBytes(Path.Combine(origenB, $"b{i:0000}.bin"), gordo);
            var destinoA = Path.Combine(folder, "destinoA");
            var destinoB = Path.Combine(folder, "destinoB");
            Directory.CreateDirectory(destinoA);
            Directory.CreateDirectory(destinoB);

            ClearList();
            var listaA = _activeList!;
            listaA.Name = "Paralela A";
            listaA.Destination = destinoA;
            _destination.Text = destinoA;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenA, "*.bin"), askDestination: false));

            var listaB = new TransferList { Name = "Paralela B", Destination = destinoB };
            _lists.Add(listaB);
            SwitchToList(listaB);
            _destination.Text = destinoB;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenB, "*.bin"), askDestination: false));

            // Se arranca la A y, SIN esperar a nada, se arranca la B: es lo que hace el
            // usuario y antes no pasaba nada de nada. El cambio de lista se hace ANTES de
            // arrancar la A (y se deja la vista en la A) para que entre las dos órdenes no
            // haya más trabajo que el de pulsar el botón.
            SwitchToList(listaA);
            Pump(50);
            _settings.SpeedLimitMiB = 8;         // solo para esta prueba (ver arriba)
            report.Add("freno_solo_en_la_prueba_de_dos_listas=" + _settings.SpeedLimitMiB);
            StartTransfer(OperationType.Copy);
            var motorA = EngineOf(listaA);
            report.Add("A_arrancada=" + motorA.IsRunning);
            SwitchToList(listaB);
            StartTransfer(OperationType.Copy);
            var motorB = EngineOf(listaB);
            report.Add($"B_arrancada={motorB.IsRunning},A_sigue={motorA.IsRunning}");
            WaitUntil(() => motorA.IsRunning && motorB.IsRunning, 15000);
            var juntasAhora = motorA.IsRunning && motorB.IsRunning;
            report.Add($"dos_motores_a_la_vez={juntasAhora}");

            // ══════════ pausar actúa sobre LA LISTA QUE SE ESTÁ VIENDO ════════════════
            if (juntasAhora)
            {
                SwitchToList(listaB);
                TogglePause();
                Pump(200);
                report.Add($"pausa_en_B={motorB.IsPaused},A_sigue={motorA.IsRunning && !motorA.IsPaused}");
                Check(motorB.IsPaused, "Pausar no pausó la lista que se estaba viendo");
                Check(!motorA.IsPaused, "Pausar la lista B paró también la lista A");
                TogglePause();
                Pump(100);
                Check(!motorB.IsPaused, "Reanudar no reanudó la lista que se estaba viendo");
            }

            WaitForEngineIdle(240000);

            // ¿Coincidieron de verdad en el tiempo? Se comprueba con las marcas de reloj
            // de cada motor, que no dependen de cuándo mire la prueba.
            var inicioA = motorA.StartedAtUtc;
            var finA = motorA.FinishedAtUtc;
            var inicioB = motorB.StartedAtUtc;
            var finB = motorB.FinishedAtUtc;
            var solapan = inicioA < finB && inicioB < finA;
            report.Add($"solape_por_reloj={solapan}");
            Check(juntasAhora || solapan, "las dos copias no llegaron a ir a la vez");

            var enA = Directory.GetFiles(destinoA, "*.bin").Length;
            var enB = Directory.GetFiles(destinoB, "*.bin").Length;
            var mezcladosA = Directory.GetFiles(destinoA, "b*.bin").Length;
            var mezcladosB = Directory.GetFiles(destinoB, "a*.bin").Length;
            report.Add($"paralela_destinoA={enA},destinoB={enB},mezclados={mezcladosA + mezcladosB}");
            Check(enA == 200, $"la primera copia no dejó sus 200 archivos (dejó {enA})");
            Check(enB == 200, $"la segunda copia no dejó sus 200 archivos (dejó {enB})");
            Check(mezcladosA + mezcladosB == 0, "las dos copias se mezclaron los archivos");
            Check(!AnyEngineRunning, "algún motor se quedó en marcha");

            // FUERA EL FRENO: el resto de la prueba vuelve a ir a toda velocidad.
            _settings.SpeedLimitMiB = 0;
            report.Add("freno_retirado=" + _settings.SpeedLimitMiB);

            // ══════════ copiar una lista mientras OTRA está EN PAUSA ══════════════════
            var origenC = Path.Combine(folder, "parC");
            Directory.CreateDirectory(origenC);
            for (var i = 1; i <= 600; i++) File.WriteAllBytes(Path.Combine(origenC, $"c{i:0000}.bin"), relleno);
            var destinoC = Path.Combine(folder, "destinoC");
            Directory.CreateDirectory(destinoC);

            foreach (var item in listaA.Items) { item.State = ItemState.Pending; item.TransferredBytes = 0; }
            SwitchToList(listaA);
            // La A vuelve a copiar FRENADA (8 MiB/s): hay que dejarla EN PAUSA un buen rato
            // y, a toda velocidad, terminaba sola antes de que arrancara la C (y una copia
            // terminada ya no está «en pausa»). La C, en cambio, va sin freno.
            _settings.SpeedLimitMiB = 8;
            StartTransfer(OperationType.Copy);
            WaitUntil(() => motorA.IsRunning, 15000);
            TogglePause();                       // la A se queda EN PAUSA
            Pump(200);
            _settings.SpeedLimitMiB = 0;
            report.Add("A_en_pausa=" + motorA.IsPaused);

            var listaC = new TransferList { Name = "Paralela C", Destination = destinoC };
            _lists.Add(listaC);
            SwitchToList(listaC);
            _destination.Text = destinoC;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenC, "*.bin"), askDestination: false));
            StartTransfer(OperationType.Copy);
            var motorC = EngineOf(listaC);
            var arrancoC = WaitUntil(() => motorC.IsRunning || Directory.GetFiles(destinoC, "*.bin").Length > 0, 15000);
            report.Add($"C_arranca_con_A_en_pausa={arrancoC}");
            Check(arrancoC, "con otra copia EN PAUSA, la lista nueva no arrancó (no hacía nada)");

            // Y la A sigue en pausa: arrancar otra no la toca.
            report.Add("A_sigue_en_pausa=" + motorA.IsPaused);
            Check(motorA.IsPaused, "arrancar otra lista sacó de la pausa a la que estaba parada");
            SwitchToList(listaA);
            TogglePause();                       // reanudar la A
            WaitForEngineIdle(240000);
            var enC = Directory.GetFiles(destinoC, "*.bin").Length;
            report.Add($"destinoC={enC}");
            Check(enC == 600, $"la lista lanzada con otra en pausa no copió sus archivos (dejó {enC})");

            // ══════════ LOTE 2.7.3 nº 1: UN SOLO BUSCADOR PARA TODO ═════════════════
            // El cuadro de Windows obliga a elegir: o archivos o carpetas. El buscador
            // propio enseña las dos cosas juntas y deja marcar la mezcla que sea.
            var raizBuscador = Path.Combine(folder, "buscador");
            var subBuscador = Path.Combine(raizBuscador, "una carpeta");
            Directory.CreateDirectory(subBuscador);
            File.WriteAllBytes(Path.Combine(raizBuscador, "suelto1.bin"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(raizBuscador, "suelto2.bin"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(subBuscador, "dentro.bin"), new byte[4096]);
            using (var buscador = new PickerDialog(_palette, raizBuscador))
            {
                _ = buscador.Handle;   // sin enseñarlo: solo hace falta que exista
                buscador.Navigate(raizBuscador);
                var filas = buscador.RowCount;
                var carpetas = buscador.FolderRows;
                buscador.SelectAllRows();
                var elegido = buscador.PickSelection();
                var conArchivos = elegido.Count(ruta => File.Exists(ruta));
                var conCarpetas = elegido.Count(ruta => Directory.Exists(ruta));
                report.Add($"buscador_filas={filas},carpetas={carpetas},elegidos={elegido.Count}," +
                           $"archivos={conArchivos},carpetas_elegidas={conCarpetas}");
                Check(filas == 3 && carpetas == 1,
                    $"el buscador no enseña juntas carpetas y archivos ({filas} filas, {carpetas} carpetas)");
                Check(conArchivos == 2 && conCarpetas == 1,
                    "el buscador no deja añadir archivos y carpetas a la vez");

                // Y sin marcar nada vale la carpeta en la que estás.
                buscador.Navigate(subBuscador);
                var soloCarpeta = buscador.PickSelection();
                report.Add("buscador_sin_marcar=" + soloCarpeta.Count);
                Check(soloCarpeta.Count == 1 && Directory.Exists(soloCarpeta[0]),
                    "sin marcar nada, el buscador no añade la carpeta en la que está");
            }

            // ══════════ LOTE 2.7.3 nº 2: el icono del reloj enseña LAS DOS COSAS ══════
            static int Blancos(Bitmap mapaIcono, int desdeX, int desdeY, int anchoZona, int altoZona)
            {
                var cuenta = 0;
                for (var px = desdeX; px < Math.Min(mapaIcono.Width, desdeX + anchoZona); px++)
                for (var py = desdeY; py < Math.Min(mapaIcono.Height, desdeY + altoZona); py++)
                {
                    var tono = mapaIcono.GetPixel(px, py);
                    if (tono.A > 150 && tono.R > 200 && tono.G > 200 && tono.B > 200) cuenta++;
                }
                return cuenta;
            }
            using (var iconoUno = Icons.ProgressIcon(57, true, false, false, false, 0))
            using (var iconoDos = Icons.ProgressIcon(57, true, false, false, false, 2))
            using (var mapaUno = iconoUno.ToBitmap())
            using (var mapaDos = iconoDos.ToBitmap())
            {
                var cifraSola = Blancos(mapaUno, 0, 0, 42, 50);
                var cifraConDos = Blancos(mapaDos, 0, 0, 42, 50);
                var numeroCopia = Blancos(mapaDos, 43, 8, 21, 48);
                report.Add($"icono_porciento_solo={cifraSola},porciento_con_dos={cifraConDos},numero_copia={numeroCopia}");
                Check(cifraConDos > 60, "con dos copias el porcentaje desaparece del icono de la bandeja");
                Check(numeroCopia > 20, "el número de la copia no se ve en el icono de la bandeja");
            }

            // ══════════ LOTE 2.7.3 nº 3: añadir a una lista EN PAUSA ═════════════════
            // No puede abrir otra lista por su cuenta: lo añadido entra en la que está
            // parada y sale en cuanto se reanuda.
            var origenEnPausa = Path.Combine(folder, "enPausaOrigen");
            var destinoEnPausa = Path.Combine(folder, "enPausaDestino");
            var extraEnPausa = Path.Combine(folder, "enPausaExtra");
            Directory.CreateDirectory(origenEnPausa);
            Directory.CreateDirectory(destinoEnPausa);
            Directory.CreateDirectory(extraEnPausa);
            var rellenoEnPausa = new byte[64 * 1024];
            for (var i = 1; i <= 200; i++) File.WriteAllBytes(Path.Combine(origenEnPausa, $"p{i}.bin"), rellenoEnPausa);
            for (var i = 1; i <= 5; i++) File.WriteAllBytes(Path.Combine(extraEnPausa, $"x{i}.bin"), rellenoEnPausa);

            var listaPausa = new TransferList { Name = "En pausa", Destination = destinoEnPausa };
            _lists.Add(listaPausa);
            SwitchToList(listaPausa);
            _destination.Text = destinoEnPausa;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenEnPausa, "*.bin"), askDestination: false));
            _settings.SpeedLimitMiB = 4;          // para que dé tiempo a pausarla
            var motorPausa = EngineOf(listaPausa);
            StartTransfer(OperationType.Copy);
            WaitUntil(() => motorPausa.IsRunning, 15000);
            TogglePause();
            Pump(200);
            _settings.SpeedLimitMiB = 0;
            report.Add("pausa_lista_parada=" + motorPausa.IsPaused);

            var listasAntes = _lists.Count;
            var itemsAntes = listaPausa.Items.Count;
            _followUpOperation = null;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(extraEnPausa, "*.bin"), askDestination: false));
            var listasDespues = _lists.Count;
            var entraronAqui = listaPausa.Items.Count - itemsAntes;
            report.Add($"pausa_listas={listasAntes}->{listasDespues},anadidos_en_la_misma={entraronAqui}," +
                       $"apuntado_para_copiar={_followUpOperation is not null}");
            Check(listasDespues == listasAntes,
                "añadir a una lista EN PAUSA abrió otra lista de copia en vez de meterlos en la suya");
            Check(entraronAqui == 5, $"los archivos no entraron en la lista en pausa (entraron {entraronAqui} de 5)");
            Check(_followUpOperation is not null,
                "lo añadido a la lista en pausa no queda apuntado para copiarse al reanudar");

            SwitchToList(listaPausa);
            TogglePause();                        // reanudar
            // Son DOS tandas: la que estaba en pausa y, detrás, la de lo recién añadido.
            // Por eso se espera a los archivos, no a que el motor pare (entre tanda y
            // tanda para un instante y se daría por terminado antes de tiempo).
            WaitUntil(() => Directory.GetFiles(destinoEnPausa, "*.bin").Length >= 205, 240000);
            WaitForEngineIdle(60000);
            Pump(500);
            var copiadosPausa = Directory.GetFiles(destinoEnPausa, "*.bin").Length;
            report.Add($"pausa_copiados={copiadosPausa}");
            Check(copiadosPausa == 205,
                $"al reanudar no se copió todo lo de la lista en pausa ({copiadosPausa} de 205)");

            // ══════════ LOTE 2.7.3 nº 4: «Detener» no se esconde al abrir ════════════
            EnsureToolbarFits();
            var pideLaBarra = ToolbarWidthNeeded();
            var detenerEscondido = _stopButton is not null && _stopButton.IsOnOverflow;
            report.Add($"barra_pide={pideLaBarra},ancho_minimo={MinimumSize.Width},ancho={Width}," +
                       $"detener_escondido={detenerEscondido}");
            // El tope no es 1600: es LA PANTALLA. En el servidor de compilación mide 1024 px,
            // así que la ventana no puede nacer más ancha de 984 por mucho que la barra
            // pida 992. Lo que hay que comprobar es que se use todo lo que da la pantalla.
            var topePantalla = Math.Max(640, Screen.FromControl(this).WorkingArea.Width - 40);
            Check(pideLaBarra <= 0 || MinimumSize.Width >= Math.Min(pideLaBarra, topePantalla),
                $"la ventana nace más estrecha ({MinimumSize.Width}) de lo que pide la barra "
                + $"({pideLaBarra}) y de lo que da la pantalla ({topePantalla})");
            Check(!detenerEscondido, "«Detener» sale escondido en el desplegable con el ancho de salida");

            // La lista no puede quedarse congelada: si el contador se descuadra, se queda
            // sin repintar para siempre.
            report.Add("lista_congelada=" + _listFrozen);
            Check(_listFrozen == 0, "la lista se quedó congelada (el contador de repintado está descuadrado)");

            // ══════════ al terminar: la lista se va al Historial y empieza otra limpia ══
            _archiveWhenFinished = true;
            var origenFin = Path.Combine(folder, "finOrigen");
            var destinoFin = Path.Combine(folder, "finDestino");
            Directory.CreateDirectory(origenFin);
            Directory.CreateDirectory(destinoFin);
            for (var i = 1; i <= 6; i++) File.WriteAllBytes(Path.Combine(origenFin, $"f{i}.bin"), new byte[8192]);

            var listaFin = new TransferList { Name = "Para archivar", Destination = destinoFin };
            _lists.Add(listaFin);
            SwitchToList(listaFin);
            _destination.Text = destinoFin;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenFin, "*.bin"), askDestination: false));
            var historialAntes = _history.Count;
            StartTransfer(OperationType.Copy);
            WaitForEngineIdle(120000);
            Pump(500);

            var sigueEnPanel = _lists.Contains(listaFin);
            report.Add($"lista_archivada={!sigueEnPanel},historial={historialAntes}->{_history.Count}");
            Check(!sigueEnPanel, "la lista terminada se quedó en el panel en vez de irse al Historial");
            Check(_history.Count > historialAntes, "la copia terminada no quedó apuntada en el Historial");
            // AL TERMINAR SIEMPRE QUEDA UNA LISTA DONDE SEGUIR, pero ya NO tiene por qué
            // estar vacía: en la 2.7.5 el usuario pidió lo contrario («cuando termina una
            // copia se queda una lista vacía por gusto»). Lo que se exige ahora es que
            // haya una lista delante y que no se hayan quedado listas en blanco sueltas.
            var listaNueva = _activeList;
            var vaciasSueltas = _lists.Count(lista => lista.Items.Count == 0 && !ReferenceEquals(lista, listaNueva));
            report.Add($"lista_para_la_siguiente={(listaNueva?.Items.Count ?? -1)},vacias_sueltas={vaciasSueltas}");
            Check(listaNueva is not null, "al terminar no quedó ninguna lista donde seguir copiando");
            Check(vaciasSueltas == 0, $"al terminar quedaron {vaciasSueltas} listas vacías por gusto");

            // ══════════ y la SEGUNDA copia pegada copia de verdad ═════════════════════
            var origenDos = Path.Combine(folder, "finOrigen2");
            var destinoDos = Path.Combine(folder, "finDestino2");
            Directory.CreateDirectory(origenDos);
            Directory.CreateDirectory(destinoDos);
            for (var i = 1; i <= 5; i++) File.WriteAllBytes(Path.Combine(origenDos, $"g{i}.bin"), new byte[8192]);
            WaitForQueueTask(HandleExternalFiles(Directory.GetFiles(origenDos, "*.bin"), destinoDos, false), 60000);
            WaitForEngineIdle(120000);
            Pump(400);
            var pegados = Directory.Exists(destinoDos) ? Directory.GetFiles(destinoDos, "*.bin").Length : 0;
            report.Add("segunda_copia_pegada=" + pegados);
            Check(pegados == 5, $"la segunda copia pegada no copió nada ({pegados} de 5)");
            _archiveWhenFinished = false;
            _windowFollowsCopies = false;

            // ══════════ copiar algo a la carpeta donde YA ESTÁ: se pregunta ═══════════
            // Es el desastre del informe: mover el Escritorio al Escritorio dejó miles de
            // «nombre (1)» y 3396 errores sin preguntar nada.
            var mismaCarpeta = Path.Combine(folder, "mismaCarpeta");
            Directory.CreateDirectory(mismaCarpeta);
            var sueltos = new List<string>();
            for (var i = 1; i <= 6; i++)
            {
                var ruta = Path.Combine(mismaCarpeta, $"m{i}.bin");
                File.WriteAllBytes(ruta, new byte[4096]);
                sueltos.Add(ruta);
            }
            ClearList();
            _destination.Text = mismaCarpeta;
            if (_activeList is not null) _activeList.Destination = mismaCarpeta;
            WaitForQueueTask(AddPathsAsync(sueltos, askDestination: false));
            var avisosAntes = _sameFolderBlocked;
            _sameFolderAnswer = 9;                 // responde «Cancelar» sin abrir cuadros
            StartTransfer(OperationType.Copy);
            Pump(900);
            var cuantosHay = Directory.GetFiles(mismaCarpeta).Length;
            report.Add($"mismo_sitio_avisos={_sameFolderBlocked - avisosAntes},archivos={cuantosHay}");
            Check(_sameFolderBlocked > avisosAntes,
                "copiar un montón de archivos a la carpeta donde ya están no avisó de nada");
            Check(cuantosHay == 6, $"copiar a la misma carpeta creó duplicados ({cuantosHay} de 6)");

            // ══════════ LOTE 2.7.4 nº 8: CORTAR Y PEGAR EN LA MISMA CARPETA ══════════
            // Es la captura del usuario: cortas algo de una carpeta, lo pegas en ESA MISMA
            // carpeta y saltaba el cuadro «Eso ya está en esa carpeta». Mover algo a donde
            // ya está no es un error que avisar: no es nada. Ahora no sale ningún cuadro,
            // no se toca ni un archivo y se dice en la barra de estado.
            var avisosMover = _sameFolderBlocked;
            var cuadrosAntes = _sameFolderAsked;
            StartTransfer(OperationType.Move);
            Pump(900);
            var trasMover = Directory.GetFiles(mismaCarpeta).Length;
            report.Add($"mismo_sitio_mover_avisos={_sameFolderBlocked - avisosMover}," +
                       $"cuadros={_sameFolderAsked - cuadrosAntes},archivos={trasMover}");
            Check(_sameFolderBlocked > avisosMover, "mover a la carpeta donde ya están ni se detectó");
            Check(_sameFolderAsked == cuadrosAntes,
                "cortar y pegar en la misma carpeta sigue sacando el cuadro «eso ya está en esa carpeta»");
            Check(trasMover == 6, $"mover a la misma carpeta tocó los archivos ({trasMover} de 6)");

            // …y si la mitad viene de fuera, esa mitad SÍ se mueve y la otra se deja en paz.
            var mitadFuera = Path.Combine(folder, "mitadFuera");
            Directory.CreateDirectory(mitadFuera);
            var deFuera = new List<string>();
            for (var i = 1; i <= 3; i++)
            {
                var ruta = Path.Combine(mitadFuera, $"v{i}.bin");
                File.WriteAllBytes(ruta, new byte[4096]);
                deFuera.Add(ruta);
            }
            WaitForQueueTask(AddPathsAsync(deFuera, askDestination: false));
            var cuadrosMitad = _sameFolderAsked;
            StartTransfer(OperationType.Move);
            WaitForEngineIdle(60000);
            Pump(500);
            var enDestino = Directory.GetFiles(mismaCarpeta).Length;
            var quedanFuera = Directory.GetFiles(mitadFuera).Length;
            report.Add($"mitad_fuera_movidos={enDestino},quedan_fuera={quedanFuera},cuadros={_sameFolderAsked - cuadrosMitad}");
            Check(_sameFolderAsked == cuadrosMitad,
                "mover una mezcla (parte ya en la carpeta) sacó el cuadro en vez de mover lo que venía de fuera");
            Check(enDestino == 9, $"no se movieron los que venían de fuera ({enDestino} de 9)");
            Check(quedanFuera == 0, $"quedaron {quedanFuera} archivos sin mover en la carpeta de origen");
            _sameFolderAnswer = -1;                // se vuelve a «preguntar al usuario»

            // ══════════ la lista YA NO PARPADEA mientras se copia ═════════════════════
            // Parpadear = borrar todas las filas y volver a crearlas. Se cuentan esos
            // repintados completos durante la copia y se vigila que las columnas no se
            // muevan solas.
            var origenParp = Path.Combine(folder, "parpadeo");
            var destinoParp = Path.Combine(folder, "parpadeo-destino");
            Directory.CreateDirectory(origenParp);
            Directory.CreateDirectory(destinoParp);
            for (var i = 1; i <= 1500; i++)
                File.WriteAllBytes(Path.Combine(origenParp, $"q{i:0000}.bin"), relleno);

            ClearList();
            _destination.Text = destinoParp;
            if (_activeList is not null) _activeList.Destination = destinoParp;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenParp, "*.bin"), askDestination: false));
            _queueView = QueueView.Finished;       // la vista que peor parpadeaba
            UpdateQueueViewButtons();
            RebuildRows();
            StartTransfer(OperationType.Copy);
            WaitUntil(() => ViewEngine.IsRunning, 20000);

            // Se vigilan Subcarpeta, Tamaño y Estado: la primera columna se queda con el
            // hueco que sobra y la de Progreso es la última, así que esas dos sí cambian
            // de ancho cuando aparece o desaparece la barra de desplazamiento.
            int[] AnchosAhora()
            {
                var anchos = new int[4];
                for (var index = 1; index <= 3; index++) anchos[index] = _list.Columns[index].Width;
                return anchos;
            }

            var anchosAntes = AnchosAhora();
            var repintadosAntes = _rebuildCount;
            var arranqueParp = Environment.TickCount64;
            var columnasBailando = 0;
            while (Environment.TickCount64 - arranqueParp < 4000 && ViewEngine.IsRunning)
            {
                SyncRows();
                var ahora = AnchosAhora();
                for (var index = 1; index <= 3; index++)
                    if (ahora[index] != anchosAntes[index]) columnasBailando++;
                anchosAntes = ahora;
                Pump(100);
            }
            var segundosParp = Math.Max(1d, (Environment.TickCount64 - arranqueParp) / 1000d);
            var repintados = _rebuildCount - repintadosAntes;
            report.Add($"repintados_completos={repintados},segundos={segundosParp:0.0},columnas_bailando={columnasBailando}");
            Check(repintados <= Math.Ceiling(segundosParp) + 2,
                $"la lista se repintó entera {repintados} veces en {segundosParp:0.0} s (eso es el parpadeo)");
            Check(columnasBailando == 0,
                $"las columnas se movieron solas {columnasBailando} veces mientras se copiaba");
            _queueView = QueueView.Queued;
            UpdateQueueViewButtons();
            StopTransfer();
            WaitForEngineIdle(180000);

            RunListFixes2740(folder, report, Check, Pump, WaitUntil);
            RunListFixes2750(folder, report, Check, Pump, WaitUntil);
            RunListFixes2760(folder, report, Check, Pump, WaitUntil);
            RunListFixes2770(folder, report, Check, Pump, WaitUntil);
            report.Add("paso=" + "RunListFixes2780");
            RunListFixes2780(folder, report, Check, Pump, WaitUntil);
            report.Add("paso=" + "RunDropFixes2830");
            RunDropFixes2830(folder, report, Check, Pump, WaitUntil);
            report.Add("paso=" + "RunTrayFixes283");
            RunTrayFixes283(report, Check);
            report.Add("paso=" + "RunRequeueFixes285");
            RunRequeueFixes285(report, Check);
            report.Add("paso=" + "RunPerItemRoot285");
            RunPerItemRoot285(folder, report, Check);
            report.Add("paso=" + "RunRealDialogTwoLists290");
            RunRealDialogTwoLists290(folder, report, Check, Pump, WaitUntil);
            report.Add("paso=" + "RunNativeMaximize290");
            RunNativeMaximize290(report, Check);
            report.Add("paso=" + "RunAppendRoots290");
            RunAppendRoots290(report, Check);
            report.Add("paso=" + "RunAddUi285");
            RunAddUi285(folder, report, Check);
            report.Add("paso=" + "RunSubcarpeta291");
            RunSubcarpeta291(folder, report, Check, Pump, WaitUntil);
            report.Add("paso=" + "RunTandaSiguiente291");
            RunTandaSiguiente291(folder, report, Check);
            report.Add("paso=" + "RunPegadoRealEnDisco291");
            RunPegadoRealEnDisco291(folder, report, Check, Pump, WaitUntil);
            report.Add("paso=" + "RunDestinoFisico292");
            RunDestinoFisico292(folder, report, Check);
            report.Add("paso=" + "RunColaVisible293");
            RunColaVisible293(folder, report, Check);
            report.Add("paso=" + "RunDestinoListaCambiada294");
            RunDestinoListaCambiada294(folder, report, Check);
            report.Add("paso=" + "RunOrdenSubido295");
            RunOrdenSubido295(folder, report, Check);
            report.Add("paso=" + "RunVarios296");
            RunVarios296(folder, report, Check);
            report.Add("paso=" + "RunPrueba297");
            RunPrueba297(folder, report, Check);
            report.Add("paso=" + "RunScrollCarpeta297");
            RunScrollCarpeta297(folder, report, Check);
            report.Add("paso=" + "RunCutOwnDestination290");
            RunCutOwnDestination290(folder, report, Check, Pump, WaitUntil);
            report.Add("paso=" + "RunHistorialDiag285");
            RunHistorialDiag285(report);
            report.Add("paso=" + "RunRestoreChoice285");
            RunRestoreChoice285(report, Check);
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }

        finished = true;
        report.Add(ok ? "resultado=OK" : "resultado=FALLO");
        try { File.WriteAllLines(reportPath, report); } catch { }
        return ok;
    }

    /// <summary>
    /// Prueba de 2.8.4: un elemento con carpeta PROPIA se copia a esa carpeta, y el resto a la de la
    /// lista. Es lo que pasa al añadir con otro destino una lista que ya está copiando.
    /// </summary>
    /// <summary>
    /// Prueba de 2.8.5 con el CUADRO REAL (no el de prueba): dos listas, A copiando y B esperando.
    /// Un temporizador hace de usuario: elige una lista en el cuadro y pulsa «Añadir a …».
    /// Ronda 1: se elige B (en espera). Ronda 2: se elige A (la que copia). Cada archivo debe
    /// acabar en la lista elegida y en ninguna otra. Si el cuadro no sale, se cierra solo.
    /// </summary>
    /// <summary>
    /// CASO REAL REPORTADO (2.8.5): copia en marcha hacia la carpeta A; se pega un archivo desde OTRA carpeta C
    /// con el CUADRO REAL «¿A qué lista?» (se pulsa «Añadir a A»). Al terminar, el archivo tiene que estar en C
    /// y NO en A. Se comprueba en DISCO, no solo el metadato.
    /// </summary>
    /// <summary>
    /// 2.8.5 · PRUEBA FÍSICA de «Añadir» (no solo de los datos). Mira el DISCO:
    /// 1) con una copia larga en marcha hacia la lista, «Añadir» con OTRO destino → el archivo acaba en ese destino;
    /// 2) la columna «Destino» existe, no se oculta con la ruta completa y enseña ese destino en su fila;
    /// 3) volver a añadir un archivo YA COPIADO → se vuelve a copiar (antes decía «ya estaba» y no hacía nada).
    /// </summary>
    /// <summary>
    /// PRUEBA DE «EN COLA» VACÍA (2.8.5). Con más de 1.500 elementos en la lista las carpetas nacen
    /// plegadas (ExpandByDefault) y la vista «En cola» se queda sin filas aunque el contador diga 6.417.
    /// Añade 2.000 archivos a la lista activa y comprueba que la tabla enseña esos archivos.
    /// </summary>
    private void RunColaVisible293(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "cola-visible293");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var dir = Path.Combine(raiz, "muchos293");
        Directory.CreateDirectory(dir);
        for (var n = 1; n <= 2000; n++) File.WriteAllBytes(Path.Combine(dir, $"f{n:D4}.bin"), new byte[1024]);
        WaitForEngineIdle(120000);
        // Se llama a AddPathsAsync DIRECTAMENTE sobre la lista activa: AddPickedToActiveList abriría el
        // cuadro de carpeta (modal) si la lista no copia, y la prueba se quedaba colgada esperándolo.
        var lista = _activeList;
        if (lista is null)
        {
            Check(false, "no hay lista activa para la prueba de «En cola»");
            return;
        }
        WaitForQueueTask(AddPathsAsync(new List<string> { dir }, lista, askDestination: false), 120000);
        _queueView = QueueView.Queued;
        EsperarHasta(() => _items.Count(i => i.Kind != ItemKind.Folder) >= 2000, 60000);
        RebuildRows();
        var archivosEnCola = _items.Count(i => i.Kind != ItemKind.Folder && ViewOf(i) == QueueView.Queued);
        var filasArchivo = _vrows.Count(row => row.Tag is TransferItem t && t.Kind != ItemKind.Folder);
        var plegadas = _items.Count(i => i.Kind == ItemKind.Folder && !i.IsExpanded);
        report.Add($"cola293_archivos={archivosEnCola},filas_archivo={filasArchivo},carpetas_plegadas={plegadas},total_elementos={_items.Count}");
        Check(filasArchivo >= 2000, $"«En cola» no enseña los archivos: {filasArchivo} filas de archivo para {archivosEnCola} en cola (carpetas plegadas: {plegadas})");
    }

    /// <summary>
    /// PRUEBA DEL DESTINO QUE CAMBIA (2.8.6). Copia en marcha hacia la carpeta inicial; luego el cuadro de
    /// destino pasa a otra carpeta y se añade un archivo y una carpeta; luego el MISMO archivo otra vez hacia
    /// la inicial (debe entrar como elemento nuevo) y de nuevo hacia la nueva (debe ignorarse, ya está).
    /// Cada cosa tiene que acabar en SU carpeta: lo que se añadió antes no se mueve, lo nuevo va a la nueva.
    /// </summary>
    private void RunDestinoListaCambiada294(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "destino-cambiado294");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "inicial");
        var dB = Path.Combine(raiz, "nueva");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dA);
        Directory.CreateDirectory(dB);
        var grande = Path.Combine(origen, "grande294.bin");
        using (var fs = new FileStream(grande, FileMode.Create, FileAccess.Write)) fs.SetLength(512L * 1024 * 1024);
        var pick = Path.Combine(origen, "pick294.bin");
        File.WriteAllBytes(pick, new byte[4096]);
        var carpeta = Path.Combine(origen, "carpeta294");
        Directory.CreateDirectory(carpeta);
        for (var n = 1; n <= 3; n++) File.WriteAllBytes(Path.Combine(carpeta, $"p{n}.bin"), new byte[64 * 1024]);

        var planAntes = _dropPlanForTest;
        try
        {
            WaitForEngineIdle(120000);
            if (AnyEngineRunning && FirstRunningList() is { } otraViva)
            {
                SwitchToList(otraViva);
                if (EngineOf(otraViva).IsPaused) TogglePause();
                StopTransfer();
                WaitForEngineIdle(120000);
            }
            // La lista de la prueba: destino inicial dA (el cuadro de destino fija la lista).
            _destination.Text = dA;
            WaitForQueueTask(AddPathsAsync(new[] { grande }, askDestination: false));
            var lista = _activeList!;
            StartTransfer(OperationType.Copy);
            var arranco = EsperarHasta(() => EngineOf(lista).IsRunning, 15000);
            if (arranco && EngineOf(lista).IsRunning) { EngineOf(lista).SetPaused(true); EsperarHasta(() => EngineOf(lista).IsPaused, 5000); }
            var enPausa = arranco && EngineOf(lista).IsPaused;
            Check(enPausa, "la copia grande no quedó en pausa: la prueba del destino que cambia no tiene sentido");

            // El usuario cambia el cuadro de destino a «nueva» y añade un archivo y una carpeta (lista en marcha).
            _destination.Text = dB;
            _dropPlanForTest = (l, mover) => (false, dB, l, false);
            WaitForQueueTask(AddPickedToActiveList(new List<string> { pick, carpeta }));
            // El MISMO archivo, pero hacia la inicial: otro destino, así que entra como elemento nuevo.
            _dropPlanForTest = (l, mover) => (false, dA, l, false);
            WaitForQueueTask(AddPickedToActiveList(new List<string> { pick }));
            // Y otra vez hacia «nueva»: ya está ahí, no se añade de nuevo.
            _dropPlanForTest = (l, mover) => (false, dB, l, false);
            WaitForQueueTask(AddPickedToActiveList(new List<string> { pick }));
            var copiasPick = lista.Items.Count(i => i.Kind == ItemKind.File && i.ParentId is null && string.Equals(i.SourcePath, pick, StringComparison.OrdinalIgnoreCase));
            var rootGrande = lista.Items.FirstOrDefault(i => i.Kind == ItemKind.File && string.Equals(i.SourcePath, grande, StringComparison.OrdinalIgnoreCase))?.DestinationRoot ?? "-";
            report.Add($"destino294_antes={enPausa},copias_pick={copiasPick},raiz_grande={rootGrande.Replace(',', ';')},lista_destino={(lista.Destination ?? string.Empty).Replace(',', ';')}");
            Check(copiasPick == 2, $"el mismo archivo con otro destino no entró como elemento nuevo (copias: {copiasPick}; con el mismo destino debe ignorarse)");

            // Se reanuda y se espera a que todo acabe en su sitio.
            if (EngineOf(lista).IsPaused) EngineOf(lista).SetPaused(false);
            EsperarHasta(() => File.Exists(Path.Combine(dA, "grande294.bin")) && File.Exists(Path.Combine(dA, "pick294.bin"))
                && File.Exists(Path.Combine(dB, "pick294.bin")) && Directory.Exists(Path.Combine(dB, "carpeta294"))
                && Directory.GetFiles(Path.Combine(dB, "carpeta294")).Length == 3, 240000);

            var grandeEnA = File.Exists(Path.Combine(dA, "grande294.bin"));
            var grandeEnB = File.Exists(Path.Combine(dB, "grande294.bin"));
            var pickEnA = File.Exists(Path.Combine(dA, "pick294.bin"));
            var pickEnB = File.Exists(Path.Combine(dB, "pick294.bin"));
            var carpetaEnB = Directory.Exists(Path.Combine(dB, "carpeta294")) && Directory.GetFiles(Path.Combine(dB, "carpeta294")).Length == 3;
            report.Add($"destino294_disco=grande_en_inicial:{grandeEnA},grande_en_nueva:{grandeEnB},pick_en_inicial:{pickEnA},pick_en_nueva:{pickEnB},carpeta_en_nueva:{carpetaEnB}");
            Check(grandeEnA && !grandeEnB, "el archivo grande, añadido ANTES del cambio de destino, no acabó en la carpeta inicial");
            Check(pickEnB, "el archivo añadido con el destino nuevo no acabó en la carpeta nueva");
            Check(carpetaEnB, "la carpeta añadida con el destino nuevo no acabó en la carpeta nueva");
            Check(pickEnA, "el mismo archivo añadido hacia la carpeta inicial no se copió ahí (se descartó)");
        }
        finally
        {
            _dropPlanForTest = planAntes;
        }
    }

    /// <summary>
    /// PRUEBA DEL ORDEN (2.8.6). Con la copia en pausa y una carpeta de 40 archivos en la lista, se añade un
    /// archivo (queda al final), se sube a la primera posición y se reordena el motor. Lo primero que el motor
    /// tiene por empezar tiene que ser ese archivo. Pausada, no depende de la velocidad del disco.
    /// </summary>
    /// <summary>
    /// Prueba de varios archivos (2.8.6): 2, 3, 4 y 5 archivos entran a la lista por cada vía (añadir, pegar,
    /// «Enviar a», añadir con la copia en pausa); la copia usa lo que hay en la lista; lo que ya está en la lista
    /// se pregunta y no se ignora, y el mismo archivo puede ir a otro destino.
    /// </summary>
    private void RunVarios296(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "varios296");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "destinoA");
        var dB = Path.Combine(raiz, "destinoB");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dA);
        Directory.CreateDirectory(dB);
        // El primero es grande (1 GB, disperso): su copia dura lo bastante para pausarla antes de que termine.
        var v = new string[6];
        for (var n = 0; n < 6; n++) v[n] = Path.Combine(origen, $"v{n + 1}.bin");
        using (var fs = new FileStream(v[0], FileMode.Create, FileAccess.Write)) fs.SetLength(1024L * 1024 * 1024);
        for (var n = 1; n < 6; n++) File.WriteAllBytes(v[n], new byte[64 * 1024]);

        var repAntes = _repetidosDecisionForTest;
        var listaAntes = _listDecisionForTest;
        var busyAntes = _settings.AskWhenBusy;
        var pegarAntes = _settings.AskWhenPasting;
        var preguntas = 0;
        try
        {
            // Con la copia en marcha, «Enviar a» y pegar preguntan a qué lista van (el gancho de abajo responde).
            _settings.AskWhenBusy = true;
            _settings.AskWhenPasting = true;
            WaitForEngineIdle(120000);
            if (AnyEngineRunning && FirstRunningList() is { } otraViva)
            {
                SwitchToList(otraViva);
                if (EngineOf(otraViva).IsPaused) TogglePause();
                StopTransfer();
                WaitForEngineIdle(120000);
            }
            AddNewList(dA);
            _destination.Text = dA;
            var lista = _activeList!;
            _listDecisionForTest = (archivos, destino, mover) => (lista, false);
            int Cuenta() => lista.Items.Count(i => i.Kind == ItemKind.File);
            string Diag(string etiqueta)
            {
                var estado = (_currentStatus ?? string.Empty).Replace(',', ';').Replace('|', '/');
                return $"{etiqueta}:n={Cuenta()},activa={ReferenceEquals(_activeList, lista)},listas={_lists.Count},"
                       + $"activa_n={_activeList?.Items.Count ?? -1},corre={EngineOf(lista).IsRunning},pausa={EngineOf(lista).IsPaused},estado={estado}";
            }

            // 1.º y 2.º con «Añadir» (la lista aún no copia). Luego la copia arranca y se PAUSA en seguida: los pasos
            // siguientes ocurren con la copia EN PAUSA, sin depender de lo deprisa que copie el disco.
            var cuentas = new List<int>();
            WaitForQueueTask(AddPathsAsync(new[] { v[0] }, askDestination: false));
            cuentas.Add(Cuenta());
            WaitForQueueTask(AddPathsAsync(new[] { v[1] }, askDestination: false));
            cuentas.Add(Cuenta());
            StartTransfer(OperationType.Copy);
            var enMarcha = EsperarHasta(() => EngineOf(lista).IsRunning, 15000);
            if (enMarcha && EngineOf(lista).IsRunning) { EngineOf(lista).SetPaused(true); EsperarHasta(() => EngineOf(lista).IsPaused, 5000); }
            Check(EngineOf(lista).IsPaused, "la copia no se pudo pausar: la prueba de añadir con la copia en pausa no tiene sentido");
            report.Add(Diag("tras_pausa"));
            // 3.º pegando y 4.º con «Enviar a», con la copia en pausa (la lista sigue siendo la que copia).
            WaitForQueueTask(HandleExternalFiles(new[] { v[2] }, dA, false, isPaste: true));
            cuentas.Add(Cuenta());
            report.Add(Diag("v3_pegar"));
            WaitForQueueTask(HandleExternalFiles(new[] { v[3] }, dA, false));
            cuentas.Add(Cuenta());
            report.Add(Diag("v4_enviar"));
            // 5.º con «Añadir», también con la copia en pausa.
            WaitForQueueTask(AddPathsAsync(new[] { v[4] }, askDestination: false));
            cuentas.Add(Cuenta());
            report.Add($"varios296_cuentas={string.Join(",", cuentas)}");
            Check(cuentas.SequenceEqual(new[] { 1, 2, 3, 4, 5 }),
                "al añadir 1, 2, 3, 4 y 5 archivos la lista no creció de uno en uno: " + string.Join(",", cuentas));

            // El 1.º con OTRO destino (dB): ya está en la lista, así que se avisa y se pregunta; «sí» lo añade con dB.
            _repetidosDecisionForTest = rutas => { preguntas++; return true; };
            WaitForQueueTask(AddPathsAsync(new[] { v[0] }, askDestination: false, destinoNuevo: dB));
            var conDestinoB = lista.Items.Count(i => i.Kind == ItemKind.File
                && string.Equals(i.SourcePath, v[0], StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.DestinationRoot, dB, StringComparison.OrdinalIgnoreCase));
            Check(preguntas == 1 && conDestinoB == 1,
                $"el mismo archivo con otro destino no se preguntó o no se añadió (preguntas={preguntas}, con_destino_b={conDestinoB})");

            // El 5.º con el MISMO destino (aún sin copiar): se pregunta; «no» lo omite.
            _repetidosDecisionForTest = rutas => { preguntas++; return false; };
            WaitForQueueTask(AddPathsAsync(new[] { v[4] }, askDestination: false));
            var vecesV5 = lista.Items.Count(i => i.Kind == ItemKind.File && string.Equals(i.SourcePath, v[4], StringComparison.OrdinalIgnoreCase));
            report.Add($"varios296_repetidos=preguntas:{preguntas},v5_en_lista:{vecesV5},con_destino_b:{conDestinoB}");
            Check(preguntas == 2 && vecesV5 == 1, $"el mismo archivo con el mismo destino se añadió sin preguntar o se duplicó (preguntas={preguntas}, veces={vecesV5})");

            // LO QUE SE MUESTRA ES LO QUE SE ESCRIBE: con la copia en pausa, cada fila de archivo enseña la carpeta
            // donde va a parar (la de arranque, A, o la propia, B) aunque la lista tenga ya otro destino en el cuadro.
            var filasMal = lista.Items.Where(i => i.Kind == ItemKind.File)
                .Count(i => !string.Equals((DestinationText(i) ?? string.Empty).TrimEnd('\\'),
                    i.DestinationRoot ?? dA, StringComparison.OrdinalIgnoreCase));
            report.Add($"varios296_filas_destino={lista.Items.Count(i => i.Kind == ItemKind.File)},mal_mostradas={filasMal}");
            Check(filasMal == 0, $"{filasMal} filas muestran una carpeta distinta de la que se escribe");

            // «ENVIAR A» CON LA COPIA EN MARCHA: solo el elemento pendiente cambia de carpeta (su propia carpeta C);
            // la lista conserva A y lo que ya se copia no se mueve. Así la fila y el disco siguen coincidiendo.
            var dC = Path.Combine(raiz, "destinoC");
            Directory.CreateDirectory(dC);
            report.Add("varios296_enviar_estados=" + string.Join(",", lista.Items.Where(i => i.Kind == ItemKind.File)
                .GroupBy(i => i.State).Select(g => $"{g.Key}:{g.Count()}")));
            var pendiente = lista.Items.LastOrDefault(i => i.Kind == ItemKind.File && NoEmpezado(i)
                && string.Equals(i.DestinationRoot ?? dA, dA, StringComparison.OrdinalIgnoreCase));
            if (pendiente is not null && TryRowFor(pendiente.Id, out var fila))
            {
                _list.SelectedIndices.Clear();
                SelectRow(fila);
                SendSelectionTo(dC);
            }
            var enviadoAC = pendiente is not null && string.Equals(pendiente.DestinationRoot, dC, StringComparison.OrdinalIgnoreCase);
            var listaEnA = string.Equals(lista.Destination, dA, StringComparison.OrdinalIgnoreCase);
            var mal2 = lista.Items.Where(i => i.Kind == ItemKind.File)
                .Count(i => !string.Equals((DestinationText(i) ?? string.Empty).TrimEnd('\\'),
                    i.DestinationRoot ?? dA, StringComparison.OrdinalIgnoreCase));
            report.Add($"varios296_enviar_en_marcha=pendiente_a_C:{enviadoAC},lista_sigue_en_A:{listaEnA},mal_mostradas={mal2}");
            Check(pendiente is not null && enviadoAC && listaEnA && mal2 == 0,
                $"«Enviar a» con la copia en marcha: pendiente_a_C={enviadoAC}, lista_en_A={listaEnA}, filas_mal={mal2}");

            // ARRASTRAR a la ventana con la copia EN PAUSA: el 6.º archivo entra en la misma lista, con la carpeta A.
            var antesArrastre = Cuenta();
            _dropPlanForTest = (l, mover) => (false, dA, l, false);
            WaitForQueueTask(DropIntoCopier(new[] { v[5] }, move: false));
            _dropPlanForTest = null;
            report.Add($"varios296_arrastre=antes:{antesArrastre},despues:{Cuenta()}");
            Check(Cuenta() == antesArrastre + 1, $"arrastrar con la copia en pausa no añadió el archivo ({antesArrastre} -> {Cuenta()})");

            // Se reanuda y la copia usa lo que hay en la lista: los 5 a la carpeta A y el repetido a la B.
            _repetidosDecisionForTest = null;
            // Lo añadido con la copia en pausa va a la tanda que sigue: se espera a que llegue, no solo a que el motor pare.
            EngineOf(lista).SetPaused(false);
            // Espera a que llegue lo último que se añadió: el pendiente enviado (a C o a A) y el repetido (a B).
            var carpetaPendiente = enviadoAC ? dC : dA;
            EsperarHasta(() => (pendiente is null || File.Exists(Path.Combine(carpetaPendiente, Path.GetFileName(pendiente.SourcePath))))
                && File.Exists(Path.Combine(dB, "v1.bin")), 240000);
            WaitForEngineIdle(120000);
            report.Add(Diag("varios296_tras"));
            report.Add("varios296_estados=" + string.Join(";", lista.Items.Where(i => i.Kind == ItemKind.File)
                .Select(i => $"{Path.GetFileName(i.SourcePath)}:{i.State}:{(i.DestinationRoot is null ? "lista" : Path.GetFileName(i.DestinationRoot))}"
                    + (string.IsNullOrEmpty(i.Error) ? "" : $"[{i.Error.Replace(';', ',').Replace('|', '/')}]"))));
            report.Add($"varios296_seguimiento={_followUps.ContainsKey(lista.Id)},lista_en_marcha={EngineOf(lista).IsRunning},encolada={lista.Queued}");
            var enA = Enumerable.Range(1, 6).Count(n => File.Exists(Path.Combine(dA, $"v{n}.bin")));
            var enB = File.Exists(Path.Combine(dB, "v1.bin"));
            var enC = pendiente is not null && File.Exists(Path.Combine(dC, Path.GetFileName(pendiente.SourcePath)));
            // A recibe v1..v6 menos el pendiente que «Enviar a» llevó a C.
            var esperadosA = pendiente is not null && enviadoAC ? 5 : 6;
            report.Add($"varios296_copia=destinoA:{enA}/{esperadosA},destinoB:{enB},destinoC:{enC}");
            Check(enA == esperadosA, $"no llegaron a su carpeta los archivos de la lista (A: {enA} de {esperadosA})");
            Check(!enviadoAC || enC, "el archivo enviado con «Enviar a» no llegó a la carpeta nueva");
            Check(enB, "el archivo repetido con otro destino no llegó a su carpeta");
        }
        finally
        {
            _repetidosDecisionForTest = repAntes;
            _listDecisionForTest = listaAntes;
            _settings.AskWhenBusy = busyAntes;
            _settings.AskWhenPasting = pegarAntes;
        }
    }

    private void RunOrdenSubido295(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "orden295");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "destino");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dA);
        var carpeta = Path.Combine(origen, "muchos295");
        Directory.CreateDirectory(carpeta);
        for (var n = 1; n <= 40; n++) File.WriteAllBytes(Path.Combine(carpeta, $"f{n:D2}.bin"), new byte[256 * 1024]);
        var x = Path.Combine(origen, "x295.bin");
        File.WriteAllBytes(x, new byte[4096]);

        var planAntes = _dropPlanForTest;
        try
        {
            WaitForEngineIdle(120000);
            if (AnyEngineRunning && FirstRunningList() is { } otraViva)
            {
                SwitchToList(otraViva);
                if (EngineOf(otraViva).IsPaused) TogglePause();
                StopTransfer();
                WaitForEngineIdle(120000);
            }
            _destination.Text = dA;
            WaitForQueueTask(AddPathsAsync(new[] { carpeta }, askDestination: false));
            var lista = _activeList!;
            StartTransfer(OperationType.Copy);
            var arranco = EsperarHasta(() => EngineOf(lista).IsRunning, 15000);
            if (arranco && EngineOf(lista).IsRunning) { EngineOf(lista).SetPaused(true); EsperarHasta(() => EngineOf(lista).IsPaused, 5000); }
            Check(arranco && EngineOf(lista).IsPaused, "la copia de la carpeta no arrancó o no se pudo pausar: la prueba del orden no tiene sentido");

            // Se añade el archivo con la copia en marcha: queda AL FINAL de la lista.
            _dropPlanForTest = (l, mover) => (false, dA, l, false);
            WaitForQueueTask(AddPickedToActiveList(new List<string> { x }));
            var item = lista.Items.FirstOrDefault(i => i.Kind == ItemKind.File && string.Equals(i.SourcePath, x, StringComparison.OrdinalIgnoreCase));
            Check(item is not null, "el archivo añadido con la copia en marcha no está en la lista");
            if (item is null) return;
            // Se sube a la PRIMERA posición de la lista y se reordena el motor (como al arrastrarlo).
            // Como la interfaz: se sube en el ORDEN VISUAL de la lista (VisualOrder), que es el que lee el motor.
            lista.VisualOrder.Remove(item.Id);
            lista.VisualOrder.Insert(0, item.Id);
            RebuildRows();
            ApplyOrderToEngine(lista);
            var pendientes = EngineOf(lista).PendingSnapshot();
            var primero = pendientes.FirstOrDefault(i => i.Kind == ItemKind.File);
            var primeroNombre = primero is null ? "-" : Path.GetFileName(primero.SourcePath);
            report.Add($"orden295_primero_pendiente={primeroNombre},pendientes={pendientes.Count},subido_en_lista={lista.VisualOrder.IndexOf(item.Id)}");
            Check(primero is not null && ReferenceEquals(primero, item),
                $"el archivo subido a la primera posición no es el siguiente en copiarse (sale: {primeroNombre})");
            if (EngineOf(lista).IsPaused) EngineOf(lista).SetPaused(false);
            EsperarHasta(() => !EngineOf(lista).IsRunning, 240000);
        }
        finally
        {
            _dropPlanForTest = planAntes;
        }
    }

    private void RunDestinoFisico292(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "destino-fisico292");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "listaDestino");
        var dB = Path.Combine(raiz, "otroDestino");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dA);
        Directory.CreateDirectory(dB);
        var grande = Path.Combine(origen, "grande292.bin");
        using (var fs = new FileStream(grande, FileMode.Create, FileAccess.Write)) fs.SetLength(512L * 1024 * 1024);
        var pick = Path.Combine(origen, "pick292.bin");
        File.WriteAllBytes(pick, new byte[4096]);
        // Una CARPETA con tres archivos, añadida en el mismo paso que el archivo suelto.
        var carpetaOrigen = Path.Combine(origen, "carpeta292");
        Directory.CreateDirectory(carpetaOrigen);
        for (var n = 1; n <= 3; n++) File.WriteAllBytes(Path.Combine(carpetaOrigen, $"p{n}.bin"), new byte[64 * 1024]);
        var carpetaB = Path.Combine(dB, "carpeta292");
        var carpetaA = Path.Combine(dA, "carpeta292");

        TransferList? lista = null;
        string Diag292(string etiqueta)
        {
            var filas = lista!.Items.Select(i => $"{Path.GetFileName(i.SourcePath)}/{i.State}/{(i.Error ?? "-").Replace(',', ';').Replace('|', '/')}/{(i.DestinationRoot is null ? "lista" : Path.GetFileName(i.DestinationRoot))}");
            return $"{etiqueta}: {string.Join(" ~ ", filas)} || seguimiento={_followUps.ContainsKey(lista.Id)},en_marcha={EngineOf(lista).IsRunning},barra={(_currentStatus ?? "-").Replace(',', ';').Replace('|', '/')}";
        }

        var planAntes = _dropPlanForTest;
        var propioAntes = _settings.ShowFullPath;
        try
        {
            _dropPlanForTest = (l, mover) => (false, dB, l, true);
            // Con otra copia en marcha, StartTransfer deja esta lista esperando turno y no arranca:
            // se espera a que terminen las de antes, y si siguen, se paran.
            WaitForEngineIdle(120000);
            if (AnyEngineRunning && FirstRunningList() is { } otraViva)
            {
                SwitchToList(otraViva);
                if (EngineOf(otraViva).IsPaused) TogglePause();
                StopTransfer();
                WaitForEngineIdle(120000);
            }
            report.Add($"antes292_otra_copia_viva={AnyEngineRunning}");
            AddNewList(dA);
            lista = _activeList!;
            lista.Name = "Fisico292";
            WaitForQueueTask(AddPathsAsync(new[] { grande }, askDestination: false));
            StartTransfer(OperationType.Copy);
            var arranco = EsperarHasta(() => EngineOf(lista).IsRunning, 15000);
            // PAUSA mientras se añade: la copia sigue viva (la pausa cuenta como copia en marcha para «Añadir»)
            // y el resultado no depende de lo rápido que copie el disco del runner (un archivo grande puede
            // acabar antes de que el sondeo lo vea). Se reanuda antes de esperar al final.
            if (arranco && EngineOf(lista).IsRunning) { EngineOf(lista).SetPaused(true); EsperarHasta(() => EngineOf(lista).IsPaused, 5000); }
            var enPausa = EngineOf(lista).IsRunning && EngineOf(lista).IsPaused;
            report.Add($"arranque292={arranco},pausa={enPausa},items={lista.Items.Count},destino={lista.Destination},estado={lista.Stage(EngineOf(lista).IsRunning, EngineOf(lista).IsPaused)}");
            Check(arranco && enPausa, "la copia grande no arrancó o terminó antes de pausarla: la prueba de «Añadir con la copia en marcha» no tiene sentido");

            // 1) «Añadir» con la copia EN MARCHA (en pausa) y OTRO destino.
            if (enPausa) WaitForQueueTask(AddPickedToActiveList(new List<string> { pick, carpetaOrigen }));
            var item = lista.Items.FirstOrDefault(i => string.Equals(i.SourcePath, pick, StringComparison.OrdinalIgnoreCase));
            report.Add(Diag292("diag292_tras_anadir"));
            var propioB = item is not null && string.Equals(item.DestinationRoot, dB, StringComparison.OrdinalIgnoreCase);

            // 2) La columna «Destino», con la ruta completa encendida (es el valor por defecto).
            _settings.ShowFullPath = true;
            SwitchToList(lista);
            RebuildRows();
            EsperarHasta(() => false, 300);
            var columna = _list.Columns[1];
            var fila = _vrows.FirstOrDefault(r => ReferenceEquals(r.Tag, item));
            var textoFila = fila is null ? "(sin fila)" : fila.SubItems[1].Text;
            report.Add($"destino292_propio={propioB},columna={columna.Text},ancho={columna.Width},fila={textoFila}");
            Check(propioB, "«Añadir» con la copia en marcha y otro destino no guardó ese destino en el elemento");
            Check(columna.Text == "Destino" && columna.Width > 0,
                $"la columna de destino no se ve (título «{columna.Text}», ancho {columna.Width})");
            Check(fila is not null && fila.SubItems[1].Text.Contains("otroDestino", StringComparison.OrdinalIgnoreCase),
                $"la fila del archivo no enseña su destino (muestra «{textoFila}»)");

            // 3) Se reanuda la copia y, cuando termina, el archivo está en el destino elegido y NO en la lista.
            if (EngineOf(lista).IsPaused) EngineOf(lista).SetPaused(false);
            var llego = EsperarHasta(() => File.Exists(Path.Combine(dB, "pick292.bin")), 240000);
            EsperarHasta(() => !EngineOf(lista).IsRunning, 240000);
            WaitForEngineIdle(60000);
            var enB = File.Exists(Path.Combine(dB, "pick292.bin"));
            var enA = File.Exists(Path.Combine(dA, "pick292.bin"));
            var grandeEnA = File.Exists(Path.Combine(dA, "grande292.bin"));
            report.Add(Diag292("diag292_tras_copia"));
            report.Add($"destino292_disco=en_elegido:{enB},en_lista:{enA},grande_en_lista:{grandeEnA}");
            Check(llego && enB && !enA,
                $"el archivo añadido con otro destino no acabó en ese destino (en elegido: {enB}, en la lista: {enA})");
            Check(grandeEnA, "la copia grande de la lista no se completó");

            // 3b) La carpeta añadida con otro destino acaba entera en ese destino, no en la lista.
            var carpetaLlego = EsperarHasta(() => Directory.Exists(carpetaB) && Directory.GetFiles(carpetaB).Length == 3, 240000);
            WaitForEngineIdle(60000);
            var hijosB = Directory.Exists(carpetaB) ? Directory.GetFiles(carpetaB).Length : 0;
            var hijosA = Directory.Exists(carpetaA) ? Directory.GetFiles(carpetaA).Length : 0;
            report.Add($"carpeta292_disco=en_elegido:{hijosB}de3,en_lista:{hijosA}");
            Check(carpetaLlego && hijosB == 3 && hijosA == 0,
                $"la carpeta añadida con otro destino no acabó en ese destino (en elegido: {hijosB}/3, en la lista: {hijosA})");

            // 4) VOLVER A AÑADIR el archivo ya copiado: debe volver a copiarse.
            WaitForQueueTask(AddPathsAsync(new[] { pick }, askDestination: false));
            report.Add(Diag292("diag292_readd_antes"));
            var otra = lista.Items.Where(i => string.Equals(i.SourcePath, pick, StringComparison.OrdinalIgnoreCase)).ToList();
            var puesto = otra.Count == 1 && otra[0].State == ItemState.Pending;
            report.Add($"readd292_items={otra.Count},estado={string.Join("/", otra.Select(i => i.State))}");
            Check(puesto, "volver a añadir un archivo ya copiado no lo volvió a poner en cola");
            StartTransfer(OperationType.Copy);
            EsperarHasta(() => false, 500);
            report.Add(Diag292("diag292_readd_tras_start"));
            var copiadoOtra = EsperarHasta(() => File.Exists(Path.Combine(dA, "pick292.bin")), 240000);
            WaitForEngineIdle(60000);
            report.Add(Diag292("diag292_readd_fin"));
            report.Add($"readd292_disco=copiado_otra_vez:{copiadoOtra}");
            Check(copiadoOtra, "el archivo ya copiado no se volvió a copiar al añadirlo otra vez");
        }
        finally
        {
            _dropPlanForTest = planAntes;
            _settings.ShowFullPath = propioAntes;
            if (lista is not null)
            {
                SwitchToList(lista);
                if (EngineOf(lista).IsPaused) TogglePause();
                if (EngineOf(lista).IsRunning) { StopTransfer(); WaitForEngineIdle(60000); }
                if (_lists.Contains(lista)) DeleteList(lista, ask: false);
            }
        }
    }

    private void RunPegadoRealEnDisco291(string folder, List<string> report, Action<bool, string> Check,
        Action<int> Pump, Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "pegado-real291");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "destinoA");
        var dC = Path.Combine(raiz, "discoExterno");
        // Como en el caso real: se pega una CARPETA dentro de una NUEVA carpeta del mismo disco.
        var dN = Path.Combine(dC, "nueva carpeta");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dA);
        Directory.CreateDirectory(dN);
        for (var n = 1; n <= 20; n++) File.WriteAllBytes(Path.Combine(origen, $"a{n:00}.bin"), new byte[1024 * 1024]);
        var origenNuevo = Path.Combine(raiz, "origen2");
        var nuevo = Path.Combine(origenNuevo, "carpetaPegada");
        Directory.CreateDirectory(nuevo);
        for (var n = 1; n <= 3; n++) File.WriteAllBytes(Path.Combine(nuevo, $"p{n}.bin"), new byte[64 * 1024]);

        IEnumerable<Control> Walk(Control padre)
        {
            foreach (Control hijo in padre.Controls)
            {
                yield return hijo;
                foreach (var nieto in Walk(hijo)) yield return nieto;
            }
        }

        var testAntes = _listDecisionForTest;
        var preguntarAntes = _settings.AskWhenPasting;
        var frenoAntes = _settings.SpeedLimitMiB;
        _listDecisionForTest = null;
        _settings.AskWhenPasting = true;
        _settings.SpeedLimitMiB = 1;
        TransferList? listaA = null;
        var visto = false;
        var clics = 0;
        var diagnostico = string.Empty;
        try
        {
            AddNewList(dA);
            listaA = _activeList!;
            listaA.Name = "PruebaPegado291";
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origen, "a*.bin"), askDestination: false));
            StartTransfer(OperationType.Copy);
            WaitUntil(() => EngineOf(listaA).IsRunning, 15000);
            Check(EngineOf(listaA).IsRunning, "la copia de prueba no arrancó");

            // Temporizador que hace de usuario: marca la lista A en el cuadro real y pulsa «Añadir».
            var ticks = 0;
            var temporizador = new System.Windows.Forms.Timer { Interval = 300 };
            temporizador.Tick += (_, _) =>
            {
                ticks++;
                var dlg = Application.OpenForms.OfType<Form>().FirstOrDefault(f =>
                    f.Text.StartsWith("Hay otra copia", StringComparison.Ordinal)
                    || f.Text.StartsWith("¿A qué lista", StringComparison.Ordinal));
                if (dlg is null)
                {
                    // Sin límite de tiempo: si el cuadro sale tarde (la copia de la otra lista va lenta),
                    // antes el temporizador dejaba de mirar a los 18 s y el cuadro se quedaba abierto para siempre.
                    // Se para en el «finally» de la prueba, cuando termina la tarea.
                    // Si sale OTRO cuadro modal de XoPy (p. ej. un aviso), nadie lo cerraba y el hilo
                    // de la prueba se quedaba parado en él hasta el watchdog. Se anota y se cierra.
                    var otro = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Visible && f.Modal);
                    if (otro is not null)
                    {
                        report.Add("modal_inesperado=" + otro.Text);
                        otro.Close();
                    }
                    return;
                }
                visto = true;
                temporizador.Stop();
                var controles = Walk(dlg).ToList();
                var radio = controles.OfType<RadioButton>().FirstOrDefault(rb => rb.Text.Contains(listaA.DisplayName, StringComparison.Ordinal));
                if (radio is not null) radio.Checked = true;
                var boton = controles.OfType<Button>().FirstOrDefault(b => b.Text.StartsWith("Añadir a", StringComparison.Ordinal));
                diagnostico = "opciones=" + string.Join(" ¦ ", controles.OfType<RadioButton>().Select(rb => rb.Text))
                    + " || botones=" + string.Join(" ¦ ", controles.OfType<Button>().Select(b => b.Text));
                if (boton is not null) { clics++; boton.PerformClick(); }
                else dlg.Close();
            };
            temporizador.Start();
            try
            {
                // Se pega DESDE la carpeta C: el destino detectado es C.
                WaitForQueueTask(HandleExternalFiles(new[] { nuevo }, dN, false, isPaste: true));
            }
            finally
            {
                temporizador.Stop();
                temporizador.Dispose();
            }
            Pump(300);
            var item = listaA.Items.FirstOrDefault(i => string.Equals(i.SourcePath, nuevo, StringComparison.OrdinalIgnoreCase));
            var hijos = listaA.Items.Count(i => i.SourcePath.StartsWith(nuevo + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            report.Add($"pegado_real_cuadro={visto},clics={clics},en_lista={item is not null},hijos_en_lista={hijos},raiz_propia={item?.DestinationRoot},lista_destino={listaA.Destination}");
            report.Add($"pegado_real_diag={diagnostico}");
            Check(visto && clics == 1, "el cuadro real «¿A qué lista?» no salió o no se pulsó «Añadir»");
            Check(item is not null, "el archivo pegado no entró en la lista que copia");

            WaitForEngineIdle(180000);
            var enNueva = Directory.Exists(dN) ? Directory.GetFiles(dN, "p*.bin", SearchOption.AllDirectories).Length : 0;
            var enLista = Directory.Exists(dA) ? Directory.GetFiles(dA, "p*.bin", SearchOption.AllDirectories).Length : 0;
            var enRaizDisco = Directory.GetFiles(dC, "p*.bin", SearchOption.TopDirectoryOnly).Length;
            report.Add($"pegado_real_en_disco=en_nueva_carpeta:{enNueva}de3,en_lista:{enLista},en_raiz_disco:{enRaizDisco}");
            Check(enNueva == 3 && enLista == 0 && enRaizDisco == 0,
                $"la carpeta pegada no acabó en la nueva carpeta (nueva: {enNueva}/3, lista: {enLista}, raíz del disco: {enRaizDisco})");
        }
        finally
        {
            if (listaA is not null)
            {
                SwitchToList(listaA);
                if (ViewEngine.IsPaused) TogglePause();
                if (ViewEngine.IsRunning) { StopTransfer(); WaitForEngineIdle(60000); }
                if (_lists.Contains(listaA)) DeleteLists(new[] { listaA }, ask: false);
            }
            _listDecisionForTest = testAntes;
            _settings.AskWhenPasting = preguntarAntes;
            _settings.SpeedLimitMiB = frenoAntes;
        }
    }

    private void RunRealDialogTwoLists290(string folder, List<string> report, Action<bool, string> Check,
        Action<int> Pump, Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "dialogo2listas290");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        var origen = Path.Combine(raiz, "origen");
        var destA = Path.Combine(raiz, "destinoA");
        var destB = Path.Combine(raiz, "destinoB");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(destA);
        Directory.CreateDirectory(destB);
        // 40 × 3 MiB con freno de 1 MiB/s: la copia de A dura más que las tres rondas.
        for (var n = 1; n <= 40; n++) File.WriteAllBytes(Path.Combine(origen, $"a{n:00}.bin"), new byte[3 * 1024 * 1024]);
        var nuevo1 = Path.Combine(origen, "nuevo290.bin");
        var nuevo2 = Path.Combine(origen, "nuevo291.bin");
        File.WriteAllBytes(nuevo1, new byte[2048]);
        File.WriteAllBytes(nuevo2, new byte[2048]);

        IEnumerable<Control> Walk(Control padre)
        {
            foreach (Control hijo in padre.Controls)
            {
                yield return hijo;
                foreach (var nieto in Walk(hijo)) yield return nieto;
            }
        }

        // Abre el cuadro real, elige la lista «objetivo» y pulsa «Añadir». Devuelve si salió y cuántos clics.
        (bool visto, int clics, string diagnostico) Ronda(TransferList objetivo, string archivo, string destinoDetectado)
        {
            var clics = 0;
            var visto = false;
            var diagnostico = string.Empty;
            var ticks = 0;
            var temporizador = new System.Windows.Forms.Timer { Interval = 300 };
            temporizador.Tick += (_, _) =>
            {
                ticks++;
                var dlg = Application.OpenForms.OfType<Form>().FirstOrDefault(f =>
                    f.Text.StartsWith("Hay otra copia", StringComparison.Ordinal)
                    || f.Text.StartsWith("¿A qué lista", StringComparison.Ordinal));
                if (dlg is null)
                {
                    // Sin límite de tiempo: si el cuadro sale tarde (la copia de la otra lista va lenta),
                    // antes el temporizador dejaba de mirar a los 18 s y el cuadro se quedaba abierto para siempre.
                    // Se para en el «finally» de la prueba, cuando termina la tarea.
                    // Si sale OTRO cuadro modal de XoPy (p. ej. un aviso), nadie lo cerraba y el hilo
                    // de la prueba se quedaba parado en él hasta el watchdog. Se anota y se cierra.
                    var otro = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Visible && f.Modal);
                    if (otro is not null)
                    {
                        report.Add("modal_inesperado=" + otro.Text);
                        otro.Close();
                    }
                    return;
                }
                visto = true;
                temporizador.Stop();
                var controles = Walk(dlg).ToList();
                var radio = controles.OfType<RadioButton>()
                    .FirstOrDefault(rb => rb.Text.Contains(objetivo.DisplayName, StringComparison.Ordinal));
                if (radio is not null) radio.Checked = true;
                // El botón cambia de texto al marcar la opción: se busca DESPUÉS de marcarla.
                var botonAñadir = controles.OfType<Button>()
                    .FirstOrDefault(b => b.Text.StartsWith("Añadir a", StringComparison.Ordinal));
                diagnostico = "opciones=" + string.Join(" ¦ ", controles.OfType<RadioButton>().Select(rb => rb.Text))
                    + " || botones=" + string.Join(" ¦ ", controles.OfType<Button>().Select(b => b.Text))
                    + " || buscado=" + objetivo.DisplayName;
                if (botonAñadir is not null)
                {
                    clics++;
                    botonAñadir.PerformClick();
                }
                else
                {
                    dlg.Close();
                }
            };
            temporizador.Start();
            try
            {
                var tarea = HandleExternalFiles(new[] { archivo }, destinoDetectado, false, isPaste: true);
                WaitForQueueTask(tarea);
            }
            finally
            {
                temporizador.Stop();
                temporizador.Dispose();
            }
            Pump(300);
            return (visto, clics, diagnostico);
        }

        var testAntes = _listDecisionForTest;
        var preguntarAntes = _settings.AskWhenPasting;
        var frenoAntes = _settings.SpeedLimitMiB;
        _listDecisionForTest = null;
        _settings.AskWhenPasting = true;
        _settings.SpeedLimitMiB = 1;
        TransferList? listaA = null;
        TransferList? listaB = null;
        try
        {
            AddNewList(destA);
            listaA = _activeList!;
            listaA.Name = "PruebaA290";
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origen, "a*.bin"), askDestination: false));
            StartTransfer(OperationType.Copy);
            WaitUntil(() => EngineOf(listaA).IsRunning, 15000);
            Check(EngineOf(listaA).IsRunning, "la lista A no arrancó para la prueba del cuadro real");

            AddNewList(destB);
            listaB = _activeList!;
            listaB.Name = "PruebaB290";
            WaitForQueueTask(AddPathsAsync(new[] { Path.Combine(origen, "a01.bin") }, askDestination: false));

            // RONDA 1: elegir B (en espera).
            var (visto1, clics1, _) = Ronda(listaB, nuevo1, destB);
            var enB1 = listaB.Items.Any(i => string.Equals(i.SourcePath, nuevo1, StringComparison.OrdinalIgnoreCase));
            var enA1 = listaA.Items.Any(i => string.Equals(i.SourcePath, nuevo1, StringComparison.OrdinalIgnoreCase));
            report.Add($"dialogo_real_B_visto={visto1},clics={clics1},en_B={enB1},en_A={enA1}");
            Check(visto1, "el cuadro real «Hay otra copia» no salió al pegar con dos listas");
            Check(clics1 == 1, $"el cuadro real no recibió exactamente un «Añadir» (clics: {clics1})");
            Check(enB1 && !enA1, "con dos listas, «Añadir» no dejó el archivo en la lista en espera elegida");

            // RONDA 2: elegir A (la que copia). Debe entrar en A, aunque B ya esté copiando.
            var aCopiandoAntes2 = EngineOf(listaA).IsRunning;
            var bCopiandoAntes2 = EngineOf(listaB).IsRunning;
            report.Add($"antes_ronda2_A_copiando={aCopiandoAntes2},B_copiando={bCopiandoAntes2}");
            Check(aCopiandoAntes2, "la lista A dejó de copiar antes de la segunda ronda (la prueba no tiene sentido)");
            var (visto2, clics2, _) = Ronda(listaA, nuevo2, destB);
            var enA2 = listaA.Items.Any(i => string.Equals(i.SourcePath, nuevo2, StringComparison.OrdinalIgnoreCase));
            var enB2 = listaB.Items.Any(i => string.Equals(i.SourcePath, nuevo2, StringComparison.OrdinalIgnoreCase));
            report.Add($"dialogo_real_A_visto={visto2},clics={clics2},en_A={enA2},en_B={enB2}");
            Check(visto2, "el cuadro real no salió en la segunda ronda (con una lista copiando)");
            Check(clics2 == 1, $"la segunda ronda no recibió exactamente un «Añadir» (clics: {clics2})");
            Check(enA2 && !enB2, "con la lista que copia elegida, «Añadir» no dejó el archivo en esa lista");

            // RONDA 3 (punto c): pegar en la lista que copia desde OTRA carpeta. El archivo lleva
            // esa carpeta como destino propio y la lista conserva la suya.
            var destC = Path.Combine(raiz, "destinoC");
            Directory.CreateDirectory(destC);
            var nuevo3 = Path.Combine(origen, "nuevo292.bin");
            File.WriteAllBytes(nuevo3, new byte[2048]);
            var aCopiandoAntes3 = EngineOf(listaA).IsRunning;
            report.Add($"antes_ronda3_A_copiando={aCopiandoAntes3}");
            Check(aCopiandoAntes3, "la lista A dejó de copiar antes de la tercera ronda (la prueba no tiene sentido)");
            var destinoListaAntes3 = listaA.Destination;
            var (visto3, clics3, diag3) = Ronda(listaA, nuevo3, destC);
            report.Add($"ronda3_{diag3}");
            var item3 = listaA.Items.FirstOrDefault(i => string.Equals(i.SourcePath, nuevo3, StringComparison.OrdinalIgnoreCase));
            var raiz3 = item3?.DestinationRoot ?? string.Empty;
            report.Add($"pegado_otra_carpeta_visto={visto3},clics={clics3},en_A={item3 is not null}," +
                       $"destino_propio={raiz3},destino_lista={listaA.Destination}");
            Check(visto3 && clics3 == 1, $"pegar en la lista que copia desde otra carpeta no mostró el cuadro o no se pulsó «Añadir» (visto={visto3}, clics={clics3}; {diag3})");
            Check(item3 is not null, "el archivo pegado desde otra carpeta no entró en la lista que copia");
            Check(string.Equals(raiz3, destC, StringComparison.OrdinalIgnoreCase),
                $"el archivo pegado no lleva la carpeta donde se pegó (lleva «{raiz3}»)");
            Check(string.Equals(listaA.Destination, destinoListaAntes3, StringComparison.OrdinalIgnoreCase),
                "pegar desde otra carpeta cambió el destino de la lista que copia");
        }
        finally
        {
            _listDecisionForTest = testAntes;
            _settings.AskWhenPasting = preguntarAntes;
            _settings.SpeedLimitMiB = frenoAntes;
            try
            {
                if (listaA is not null) SwitchToList(listaA);
                StopTransfer();
                WaitForEngineIdle(180000);
            }
            catch { }
        }
    }

    /// <summary>
    /// Diagnóstico (2.8.5): busca en el árbol de controles todo lo que diga «istorial» y todo lo
    /// visible dentro del panel TRABAJOS, con tipo, texto, posición y padre. Sirve para localizar el
    /// «Historial» que aparece duplicado en la captura del informe (los datos salen en CI).
    /// </summary>
    private void RunHistorialDiag285(List<string> report)
    {
        var lineas = new List<string>();
        void Elemento(ToolStripItem item, string ruta)
        {
            if ((item.Text ?? string.Empty).Contains("istorial") || (item.ToolTipText ?? string.Empty).Contains("istorial"))
                lineas.Add($"{item.GetType().Name} text='{item.Text}' vis={item.Visible} bounds={item.Bounds} ruta={ruta}");
            if (item is ToolStripDropDownItem dropDown)
                foreach (ToolStripItem sub in dropDown.DropDownItems) Elemento(sub, ruta + ">" + item.Text);
        }
        void Visitar(Control padre, string ruta, bool enPanel)
        {
            foreach (Control hijo in padre.Controls)
            {
                var nombre = hijo.GetType().Name + (string.IsNullOrEmpty(hijo.Name) ? string.Empty : "#" + hijo.Name);
                var ruta2 = ruta + ">" + nombre;
                var dentro = enPanel || ReferenceEquals(hijo, _jobsPanel);
                var texto = (hijo.Text ?? string.Empty) + " " + (hijo.AccessibleName ?? string.Empty);
                if (texto.Contains("istorial") || (dentro && hijo.Visible))
                    lineas.Add($"{nombre} text='{hijo.Text}' acc='{hijo.AccessibleName}' vis={hijo.Visible} bounds={hijo.Bounds} padre={padre.GetType().Name}");
                if (hijo is ToolStrip strip)
                    foreach (ToolStripItem item in strip.Items) Elemento(item, ruta2);
                Visitar(hijo, ruta2, dentro);
            }
        }
        Visitar(this, "form", false);
        report.Add($"diag_hist_lineas={lineas.Count}");
        foreach (var linea in lineas.Take(25)) report.Add("diag_hist=" + linea);
    }

    /// <summary>
    /// Prueba del botón de maximizar de Windows, con el MENSAJE REAL (WM_SYSCOMMAND/SC_MAXIMIZE) y no
    /// asignando WindowState por código. Vista reducida: el botón está apagado y no maximiza. Vista
    /// completa con la lista visible: maximiza y el contenido llega al borde. Informa de los límites de
    /// tamaño para que, si falla, el informe diga por qué.
    /// </summary>
    private void RunNativeMaximize290(List<string> report, Action<bool, string> Check)
    {
        void Pump(int milliseconds)
        {
            var hasta = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < hasta)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(10);
            }
        }
        int InferiorVisible(Control padre, int desplazamiento)
        {
            var mayor = int.MinValue;
            foreach (Control hijo in padre.Controls)
            {
                if (!hijo.Visible) continue;
                mayor = Math.Max(mayor, desplazamiento + hijo.Bottom);
                mayor = Math.Max(mayor, InferiorVisible(hijo, desplazamiento + hijo.Top));
            }
            return mayor;
        }
        void BotonMaximizar()
        {
            SendMessage(Handle, WmSysCommand, new IntPtr(ScMaximize), IntPtr.Zero);
            Pump(600);
        }
        string Limites() => $"min={MinimumSize.Width}x{MinimumSize.Height},max={MaximumSize.Width}x{MaximumSize.Height},botonMax={MaximizeBox},cliente={ClientSize.Width}x{ClientSize.Height}";

        var compactaAntes = _compactView;
        try
        {
            // Con la ventana oculta (arranque en bandeja) ningún control es «Visible» y la
            // medida del contenido sale vacía. Se pone a la vista antes de medir.
            EnsureWindowVisible("prueba maximizar");
            Pump(300);
            // 1) Vista reducida: el botón de maximizar debe estar apagado y no debe maximizar.
            ApplyCompactView(true, persist: false);
            Pump(300);
            Check(!MaximizeBox, "en la vista reducida el botón de maximizar está encendido");
            WindowState = FormWindowState.Normal;
            Pump(200);
            BotonMaximizar();
            Check(WindowState == FormWindowState.Normal, "en la vista reducida el botón de Windows maximizó la banda");

            // 2) El flujo del usuario: vista reducida -> «Mostrar lista» (con guardado) -> botón de
            // Windows. Debe ocupar TODA la altura de la pantalla, no solo lo que mide la ventana.
            ApplyCompactView(false, persist: true);
            Pump(300);
            WindowState = FormWindowState.Normal;
            Pump(300);
            var antes = Limites();
            BotonMaximizar();
            var visibleTrasMaximizar = Visible;
            // Si la ventana quedó oculta (no es el caso del usuario, que la ve), la medida sale vacía.
            // Se deja constancia y se muestra para medir el contenido real.
            if (!Visible) { Show(); Pump(300); }
            report.Add($"visible_tras_maximizar={visibleTrasMaximizar},visible_al_medir={Visible}");
            report.Add($"maximizar_diag=visible:{Visible},estado:{WindowState},hijos:{Controls.Count},hijos_visibles:{Controls.Cast<Control>().Count(c => c.Visible)},tabla:{(Controls.Count > 0 ? Controls[0].GetType().Name + ":" + Controls[0].Visible + ":" + Controls[0].Bounds : "-")}");
            var inferior = InferiorVisible(this, 0);
            var despues = Limites();
            var area = Screen.FromControl(this).WorkingArea;
            report.Add($"maximizar_vista_completa=estado:{WindowState},alto_cliente:{ClientSize.Height},area_pantalla:{area.Height},inferior:{inferior},antes:[{antes}],despues:[{despues}]");
            Check(WindowState == FormWindowState.Maximized, $"tras mostrar la lista, el botón de Windows no maximizó ({antes})");
            Check(ClientSize.Height >= area.Height - 60,
                $"maximizada, la ventana mide {ClientSize.Height} de alto y la pantalla {area.Height}: no ocupa la pantalla");
            Check(inferior >= ClientSize.Height - 4 && inferior <= ClientSize.Height + 2,
                $"maximizada, el contenido termina en {inferior} y la ventana tiene {ClientSize.Height} de alto");

            // 3) Desde la maximizada, la vista reducida vuelve a apagar el botón.
            WindowState = FormWindowState.Normal;
            Pump(300);
            report.Add($"maximizar_compacta=botonMax:{MaximizeBox}");
        }
        finally
        {
            WindowState = FormWindowState.Normal;
            Pump(200);
            ApplyCompactView(compactaAntes, persist: false);
        }
    }

    /// <summary>
    /// Prueba del CORTE ARRASTRADO con la lista COPIANDO y con OTRO destino elegido: el archivo cortado
    /// debe llegar a su destino propio, salir de su origen y NO aparecer en la carpeta de la lista.
    /// Va por el camino real de arrastre (DropIntoCopier → HandleExternalFiles).
    /// </summary>
    private void RunCutOwnDestination290(string folder, List<string> report, Action<bool, string> Check,
        Action<int> Pump, Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "lote290-corte");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "dA");
        var dB = Path.Combine(raiz, "dB");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dA);
        Directory.CreateDirectory(dB);

        var testAntes = _listDecisionForTest;
        var planAntes = _dropPlanForTest;
        var preguntarAntes = _settings.AskWhenBusy;
        var frenoAntes = _settings.SpeedLimitMiB;
        TransferList? respuestaLista = null;
        _listDecisionForTest = (files, detected, move) =>
        {
            if (respuestaLista is null) return null;
            return (respuestaLista, false);
        };
        var planPedido = 0;
        // Corte (Mover) a OTRA carpeta, por elemento: es lo que elige el usuario en el cuadro.
        _dropPlanForTest = (lista, mover) => { planPedido++; return (true, dB, lista, true); };
        _settings.AskWhenBusy = true;
        var listaA = (TransferList?)null;
        try
        {
            AddNewList(dA);
            listaA = _activeList!;
            // Copia larga en marcha (límite de velocidad para que dure mientras se suelta el archivo).
            _settings.SpeedLimitMiB = 1;
            for (var i = 1; i <= 8; i++) File.WriteAllBytes(Path.Combine(origen, $"g{i:00}.bin"), new byte[1024 * 1024]);
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origen, "*.bin"), askDestination: false));
            StartTransfer(OperationType.Copy);
            WaitUntil(() => ViewEngine.IsRunning, 15000);

            var cortado = Path.Combine(raiz, "cortado290.bin");
            File.WriteAllBytes(cortado, new byte[2048]);
            respuestaLista = listaA;
            WaitForQueueTask(DropIntoCopier(new[] { cortado }, move: true));

            var enDestinoPropio = Path.Combine(dB, "cortado290.bin");
            var llego = WaitUntil(() => File.Exists(enDestinoPropio), 90000);
            var quedaEnOrigen = File.Exists(cortado);
            var enLista = File.Exists(Path.Combine(dA, "cortado290.bin"));
            report.Add($"corte_arrastre_destino_propio=planes:{planPedido},llego:{llego},queda_en_origen:{quedaEnOrigen},en_lista:{enLista}");
            Check(planPedido >= 1, "al soltar el corte no se preguntó el destino");
            Check(llego, "el corte arrastrado con la lista copiando no llegó a su destino propio");
            Check(!enLista, "el corte arrastrado fue también a la carpeta de la lista (se ignoró el destino elegido)");
            Check(!quedaEnOrigen || !llego, "el origen del corte no se borró");
        }
        finally
        {
            if (listaA is not null)
            {
                SwitchToList(listaA);
                if (ViewEngine.IsPaused) TogglePause();
                if (ViewEngine.IsRunning) { StopTransfer(); WaitForEngineIdle(60000); }
                if (_lists.Contains(listaA)) DeleteLists(new List<TransferList> { listaA }, ask: false);
            }
            _settings.SpeedLimitMiB = frenoAntes;
            _settings.AskWhenBusy = preguntarAntes;
            _listDecisionForTest = testAntes;
            _dropPlanForTest = planAntes;
        }
    }

    /// <summary>
    /// Prueba de 2.8.5 POR LA INTERFAZ (no solo el motor): «Añadir» con la copia en marcha y otro
    /// destino; tras Detener, volver a añadir un archivo cancelado sin duplicarlo; pegar y arrastrar
    /// con la lista detenida. Los cuadros se sustituyen por sus respuestas (hooks de prueba).
    /// </summary>
    /// <summary>
    /// Escenario REAL reportado: copia en marcha hacia una carpeta A; luego se añade, pega o corta un
    /// archivo con destino una subcarpeta NUEVA dentro de A. Debe acabar dentro de esa subcarpeta, no en A.
    /// </summary>
    private void RunSubcarpeta291(string folder, List<string> report, Action<bool, string> Check,
        Action<int> Pump, Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "subcarpeta291");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "dA");
        var dN = Path.Combine(dA, "nueva");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dN);

        var testAntes = _listDecisionForTest;
        var planAntes = _dropPlanForTest;
        var preguntarAntes = _settings.AskWhenBusy;
        var preguntarPegarAntes = _settings.AskWhenPasting;
        TransferList? listaA = null;
        _dropPlanForTest = (lista, mover) => (false, dN, lista, true);
        _listDecisionForTest = (files, detected, move) => listaA is null ? null : (listaA, true);
        _settings.AskWhenBusy = true;
        _settings.AskWhenPasting = true;
        try
        {
            AddNewList(dA);
            listaA = _activeList!;
            WaitForQueueTask(AddPathsAsync(CrearLoteAnadir285(origen, "g", 64 * 1024 * 1024, 1000), askDestination: false));
            StartTransfer(OperationType.Copy);
            var arranco = EsperarHasta(() => ViewEngine.IsRunning, 15000);

            // 1) «Añadir» (botón) con la copia en marcha, destino = subcarpeta nueva.
            var uno = Path.Combine(raiz, "uno291.bin");
            File.WriteAllBytes(uno, new byte[2048]);
            // Con la copia EN PAUSA (como en el caso real) y archivos en cola, la lista debe mostrarlos.
            if (ViewEngine.IsRunning && !ViewEngine.IsPaused) TogglePause();
            EsperarHasta(() => ViewEngine.IsPaused, 5000);
            WaitForQueueTask(AddPickedToActiveList(new List<string> { uno }));
            var pendientesAhora = listaA.Items.Count(item => item.Kind != ItemKind.Folder && ViewOf(item) == QueueView.Queued);
            Pump(3000);
            var filasEnCola = _list.Items.Count;
            report.Add($"en_cola_pausa=pendientes:{pendientesAhora},filas:{filasEnCola}");
            Check(pendientesAhora == 0 || filasEnCola > 0, "con la copia en pausa y archivos en cola, la lista se quedó en blanco");
            if (ViewEngine.IsPaused) TogglePause();

            // 2) PEGAR (Ctrl+V en la subcarpeta nueva), eligiendo «añadir a la lista».
            var dos = Path.Combine(raiz, "dos291.bin");
            File.WriteAllBytes(dos, new byte[2048]);
            WaitForQueueTask(HandleExternalFiles(new[] { dos }, dN, false, isPaste: true));

            // 3) CORTAR y pegar en la subcarpeta nueva.
            var tres = Path.Combine(raiz, "tres291.bin");
            File.WriteAllBytes(tres, new byte[2048]);
            WaitForQueueTask(HandleExternalFiles(new[] { tres }, dN, true, isPaste: true));

            // 4) PEGAR UNA CARPETA (el caso «copio carpeta 1»): sus archivos deben acabar dentro de la subcarpeta nueva.
            var cp = Path.Combine(raiz, "carpetaP");
            Directory.CreateDirectory(cp);
            for (var k = 1; k <= 3; k++) File.WriteAllBytes(Path.Combine(cp, "f" + k + ".bin"), new byte[2048]);
            WaitForQueueTask(HandleExternalFiles(new[] { cp }, dN, false, isPaste: true));
            var carpetaEnN = EsperarHasta(() => File.Exists(Path.Combine(dN, "carpetaP", "f3.bin")), 90000);
            WaitForEngineIdle(90000);
            var carpetaEnRaiz = File.Exists(Path.Combine(dA, "carpetaP", "f1.bin")) || File.Exists(Path.Combine(dA, "carpetaP", "f2.bin"))
                                || File.Exists(Path.Combine(dA, "carpetaP", "f3.bin"));
            report.Add($"carpeta291=en_subcarpeta:{carpetaEnN},en_raiz_de_lista:{carpetaEnRaiz}");
            Check(carpetaEnN && !carpetaEnRaiz, "al pegar una carpeta con la copia en marcha, sus archivos no acabaron en la subcarpeta elegida");

            var unoEnN = EsperarHasta(() => File.Exists(Path.Combine(dN, "uno291.bin")), 90000);
            var dosEnN = EsperarHasta(() => File.Exists(Path.Combine(dN, "dos291.bin")), 90000);
            var tresEnN = EsperarHasta(() => File.Exists(Path.Combine(dN, "tres291.bin")), 90000);
            WaitForEngineIdle(90000);
            var enRaiz = File.Exists(Path.Combine(dA, "uno291.bin")) || File.Exists(Path.Combine(dA, "dos291.bin"))
                         || File.Exists(Path.Combine(dA, "tres291.bin"));
            var tresQuedaEnOrigen = File.Exists(tres);
            report.Add($"subcarpeta291=arranco:{arranco},add:{unoEnN},pegar:{dosEnN},cortar:{tresEnN},en_raiz_de_lista:{enRaiz},corte_origen_queda:{tresQuedaEnOrigen}");
            Check(unoEnN, "«Añadir» con la copia en marcha no dejó el archivo en la subcarpeta elegida");
            Check(dosEnN, "pegar con la copia en marcha no dejó el archivo en la subcarpeta elegida");
            Check(tresEnN, "cortar con la copia en marcha no dejó el archivo en la subcarpeta elegida");
            Check(!enRaiz, "un archivo elegido para una subcarpeta acabó en la carpeta de la lista");
        }
        finally
        {
            if (listaA is not null)
            {
                SwitchToList(listaA);
                if (ViewEngine.IsPaused) TogglePause();
                if (ViewEngine.IsRunning) { StopTransfer(); WaitForEngineIdle(60000); }
                if (_lists.Contains(listaA)) DeleteLists(new List<TransferList> { listaA }, ask: false);
            }
            _settings.AskWhenBusy = preguntarAntes;
            _settings.AskWhenPasting = preguntarPegarAntes;
            _listDecisionForTest = testAntes;
            _dropPlanForTest = planAntes;
        }
    }

    /// <summary>
    /// Tanda SIGUIENTE (lo que pasa cuando se pega mientras la copia termina): una carpeta con destino
    /// propio cuyos archivos se preparan y arrancan como tanda nueva. Sus archivos deben ir a la subcarpeta.
    /// </summary>
    private void RunTandaSiguiente291(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "tanda291");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var dA = Path.Combine(raiz, "dA");
        var dN = Path.Combine(dA, "nueva");
        var cp = Path.Combine(raiz, "carpetaS");
        Directory.CreateDirectory(dN);
        Directory.CreateDirectory(cp);
        for (var k = 1; k <= 3; k++) File.WriteAllBytes(Path.Combine(cp, "s" + k + ".bin"), new byte[2048]);

        TransferList? lista = null;
        try
        {
            AddNewList(dA);
            lista = _activeList!;
            WaitForQueueTask(AddPathsAsync(new[] { cp }, askDestination: false));
            EsperarHasta(() => lista.Items.Any(item => item.ParentId is not null), 30000);
            var carpeta = lista.Items.FirstOrDefault(item => item.Kind == ItemKind.Folder
                && string.Equals(item.SourcePath, cp, StringComparison.OrdinalIgnoreCase));
            if (carpeta is not null) carpeta.DestinationRoot = dN;
            StartTransfer(OperationType.Copy);
            EsperarHasta(() => ViewEngine.IsRunning, 15000);
            var enN = EsperarHasta(() => File.Exists(Path.Combine(dN, "carpetaS", "s3.bin")), 90000);
            WaitForEngineIdle(90000);
            var enRaiz = File.Exists(Path.Combine(dA, "carpetaS", "s1.bin")) || File.Exists(Path.Combine(dA, "carpetaS", "s2.bin"))
                         || File.Exists(Path.Combine(dA, "carpetaS", "s3.bin"));
            report.Add($"tanda291=en_subcarpeta:{enN},en_raiz_de_lista:{enRaiz}");
            Check(enN && !enRaiz, "en la tanda siguiente, los archivos de una carpeta con destino propio fueron a la carpeta de la lista");
        }
        finally
        {
            if (lista is not null)
            {
                SwitchToList(lista);
                if (ViewEngine.IsPaused) TogglePause();
                if (ViewEngine.IsRunning) { StopTransfer(); WaitForEngineIdle(60000); }
                if (_lists.Contains(lista)) DeleteLists(new List<TransferList> { lista }, ask: false);
            }
        }
    }

    private void RunAddUi285(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "anadir-ui285");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "dA");
        var dB = Path.Combine(raiz, "dB");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dA);
        Directory.CreateDirectory(dB);

        var testAntes = _listDecisionForTest;
        var planAntes = _dropPlanForTest;
        var preguntarAntes = _settings.AskWhenBusy;
        var frenoAntes = _settings.SpeedLimitMiB;
        TransferList? listaA = null;
        var planDestino = dB;
        var planPorElemento = true;
        _dropPlanForTest = (lista, mover) => (false, planDestino, lista, planPorElemento);
        _listDecisionForTest = (files, detected, move) =>
        {
            if (listaA is null) return null;
            return (listaA, false);
        };
        _settings.AskWhenBusy = true;
        try
        {
            AddNewList(dA);
            listaA = _activeList!;
            // Copia larga en marcha: un archivo grande primero y muchos pequeños detrás. Sin límite de
            // velocidad (ya no existe), así que lo que sigue en cola al detener es lo que queda CANCELADO.
            WaitForQueueTask(AddPathsAsync(CrearLoteAnadir285(origen, "g", 64 * 1024 * 1024, 1000), askDestination: false));
            StartTransfer(OperationType.Copy);
            var arranco = EsperarHasta(() => ViewEngine.IsRunning, 15000);

            // 1) «Añadir» con la copia en marcha y OTRO destino: el archivo va al destino elegido, no a la lista.
            var pick = Path.Combine(raiz, "pick285.bin");
            File.WriteAllBytes(pick, new byte[2048]);
            planDestino = dB;
            planPorElemento = true;
            WaitForQueueTask(AddPickedToActiveList(new List<string> { pick }));
            // No se espera a que se copie: va al FINAL de la cola y esperar lo dejaría terminar todo el lote.
            var pickItem = listaA.Items.FirstOrDefault(item => string.Equals(item.SourcePath, pick, StringComparison.OrdinalIgnoreCase));
            var pickDestinoPropio = pickItem is not null && string.Equals(pickItem.DestinationRoot, dB, StringComparison.OrdinalIgnoreCase);
            report.Add($"anadir_ui_otro_destino=arranco:{arranco},en_lista:{pickItem is not null},destino_propio:{pickDestinoPropio}");
            Check(arranco, "la copia de prueba no arrancó");
            Check(pickDestinoPropio, "«Añadir» con la copia en marcha no guardó el destino elegido en el elemento");

            // 2) Detener y volver a añadir un archivo que se quedó cancelado: vuelve a copiarse, sin duplicarse.
            var historialAntesDeParar = _history.Count;
            report.Add("detener_" + PararConTrabajoPendiente285(listaA));
            // Detener deja la lista en el Historial: esa entrada es la que se devuelve al final.
            EsperarHasta(() => _history.Count > historialAntesDeParar, 10000);
            var entradaParadaA = _history.Count > historialAntesDeParar ? _history[0] : null;
            // Tras Detener, lo que no se copió queda «Sin copiar» (cancelado, si estaba en curso) o «En cola»
            // (pendiente, lo que no había empezado): las dos cosas cuentan como no copiado.
            var cancelados = listaA.Items.Where(item => item.Kind == ItemKind.File && item.State == ItemState.Cancelled).ToList();
            var pendientes = listaA.Items.Where(item => item.Kind == ItemKind.File && item.State == ItemState.Pending).ToList();
            report.Add($"detener_cancelados={cancelados.Count},pendientes={pendientes.Count}");
            Check(cancelados.Count + pendientes.Count > 0, "la parada no dejó archivos sin copiar: la prueba no es válida");
            // Se vuelve a añadir uno cualquiera que NO sea el de destino propio (ese se comprueba al final).
            var volver = cancelados.FirstOrDefault(item => !string.Equals(item.SourcePath, pick, StringComparison.OrdinalIgnoreCase))
                ?? pendientes.FirstOrDefault(item => !string.Equals(item.SourcePath, pick, StringComparison.OrdinalIgnoreCase));
            if (volver is not null)
            {
                var nombre = Path.GetFileName(volver.SourcePath);
                // Detener saca la lista de Trabajos y la deja en el Historial (de ahí se devuelve, ver más abajo).
                // Volver a añadir el archivo cancelado es añadirlo a la lista de Trabajos que queda delante,
                // con el destino de esta prueba: tiene que copiarse a dA y no duplicarse.
                _destination.Text = dA;
                _settings.Destination = dA;
                WaitForQueueTask(AddPathsAsync(new List<string> { volver.SourcePath }, askDestination: false));
                var listaVuelta = _activeList;
                if (listaVuelta is not null) listaVuelta.Destination = dA;
                StartTransfer(OperationType.Copy);
                var vuelve = EsperarHasta(() => File.Exists(Path.Combine(dA, nombre)), 240000);
                WaitForEngineIdle(240000);
                var entradas = listaVuelta?.Items.Count(item => string.Equals(item.SourcePath, volver.SourcePath, StringComparison.OrdinalIgnoreCase)) ?? 0;
                report.Add($"anadir_tras_detener=vuelve:{vuelve},entradas:{entradas},lista_nueva={listaVuelta is not null && !ReferenceEquals(listaVuelta, listaA)}");
                Check(vuelve, "tras Detener, volver a añadir el archivo cancelado no lo copió");
                Check(entradas == 1, $"al volver a añadir tras Detener se duplicó el archivo ({entradas} entradas)");
            }

            // 3) Pegar y arrastrar con la lista DETENIDA. Antes no hacían nada.
            WaitForQueueTask(AddPathsAsync(CrearLoteAnadir285(origen, "h", 64 * 1024 * 1024, 1000), askDestination: false));
            StartTransfer(OperationType.Copy);
            EsperarHasta(() => ViewEngine.IsRunning, 15000);
            report.Add("detener_" + PararConTrabajoPendiente285(listaA));

            var pegado = Path.Combine(raiz, "pegado285.bin");
            File.WriteAllBytes(pegado, new byte[2048]);
            WaitForQueueTask(HandleExternalFiles(new[] { pegado }, dA, false, isPaste: true));
            var pegadoEnA = EsperarHasta(() => File.Exists(Path.Combine(dA, "pegado285.bin")), 90000);
            WaitForEngineIdle(240000);
            report.Add($"pegar_tras_detener={pegadoEnA}");
            Check(pegadoEnA, "tras Detener, pegar un archivo no lo copió");

            // Otra parada y arrastrar: con la lista detenida, arrastrar pide copiar y lo copia.
            WaitForQueueTask(AddPathsAsync(CrearLoteAnadir285(origen, "k", 64 * 1024 * 1024, 1000), askDestination: false));
            StartTransfer(OperationType.Copy);
            EsperarHasta(() => ViewEngine.IsRunning, 15000);
            report.Add("detener_" + PararConTrabajoPendiente285(listaA));

            var arrastrado = Path.Combine(raiz, "arrastrado285.bin");
            File.WriteAllBytes(arrastrado, new byte[2048]);
            planDestino = dA;
            planPorElemento = false;
            WaitForQueueTask(DropIntoCopier(new[] { arrastrado }, move: false));
            var arrastradoEnA = EsperarHasta(() => File.Exists(Path.Combine(dA, "arrastrado285.bin")), 90000);
            WaitForEngineIdle(240000);
            report.Add($"arrastrar_tras_detener={arrastradoEnA}");
            Check(arrastradoEnA, "tras Detener, arrastrar un archivo a la ventana no lo copió");

            // Al reanudarse, lo cancelado (incluido el archivo de destino propio) se copia a SU carpeta.
            // La lista parada está en el Historial: se devuelve a Trabajos y se reanuda desde ahí.
            WaitForEngineIdle(240000);
            report.Add($"devolver_parada_a={entradaParadaA is not null}");
            if (entradaParadaA is not null)
            {
                _restoreChoiceForTest = _ => 0;
                try { WaitForQueueTask(RestoreFromHistoryAsync(entradaParadaA, true)); }
                finally { _restoreChoiceForTest = null; }
            }
            var pickEnB = EsperarHasta(() => File.Exists(Path.Combine(dB, "pick285.bin")), 240000);
            var pickEnA = File.Exists(Path.Combine(dA, "pick285.bin"));
            report.Add($"anadir_ui_otro_destino_copiado=en_destino_elegido:{pickEnB},en_lista:{pickEnA}");
            Check(pickEnB && !pickEnA, $"«Añadir» con la copia en marcha no llevó el archivo a su destino elegido (en el elegido: {pickEnB}, en la lista: {pickEnA})");
        }
        finally
        {
            if (listaA is not null)
            {
                SwitchToList(listaA);
                if (ViewEngine.IsPaused) TogglePause();
                if (ViewEngine.IsRunning) { StopTransfer(); WaitForEngineIdle(60000); }
                if (_lists.Contains(listaA)) DeleteLists(new List<TransferList> { listaA }, ask: false);
            }
            _settings.SpeedLimitMiB = frenoAntes;
            _settings.AskWhenBusy = preguntarAntes;
            _listDecisionForTest = testAntes;
            _dropPlanForTest = planAntes;
        }
    }

    /// <summary>
    /// Pausa antes de parar: lo que aún no ha empezado queda pendiente y la parada lo deja CANCELADO.
    /// Sin la pausa, con archivos pequeños la copia puede terminar antes de que llegue la parada.
    /// </summary>
    private string PararConTrabajoPendiente285(TransferList lista)
    {
        var corriendo = ViewEngine.IsRunning;
        if (ViewEngine.IsRunning && !ViewEngine.IsPaused) TogglePause();
        var pausada = EsperarHasta(() => ViewEngine.IsPaused, 5000);
        var antes = string.Join(",", lista.Items.GroupBy(i => i.State).Select(g => g.Key + ":" + g.Count()));
        StopTransfer();
        WaitForEngineIdle(60000);
        var despues = string.Join(",", lista.Items.GroupBy(i => i.State).Select(g => g.Key + ":" + g.Count()));
        return $"corriendo:{corriendo},pausada:{pausada},antes=[{antes}],despues=[{despues}],motor_corre={ViewEngine.IsRunning}";
    }

    /// <summary>Crea un archivo grande seguido de muchos pequeños (para que una parada deje trabajo cancelado).</summary>
    private static List<string> CrearLoteAnadir285(string carpeta, string prefijo, int bytesGrande, int pequenos)
    {
        var lote = new List<string>();
        var grande = Path.Combine(carpeta, prefijo + "-grande.bin");
        using (var fs = new FileStream(grande, FileMode.Create, FileAccess.Write))
        {
            var bloque = new byte[1024 * 1024];
            for (var escrito = 0; escrito < bytesGrande; escrito += bloque.Length) fs.Write(bloque, 0, bloque.Length);
        }
        lote.Add(grande);
        for (var i = 1; i <= pequenos; i++)
        {
            var ruta = Path.Combine(carpeta, $"{prefijo}{i:0000}.bin");
            File.WriteAllBytes(ruta, new byte[2048]);
            lote.Add(ruta);
        }
        return lote;
    }

    /// <summary>Espera a una condición bombeando mensajes de la ventana. Devuelve si se cumplió.</summary>
    private bool EsperarHastaRapido(Func<bool> condicion, int milisegundos)
    {
        var limite = Environment.TickCount64 + milisegundos;
        while (!condicion() && Environment.TickCount64 < limite)
        {
            Application.DoEvents();
            Thread.Sleep(1);
        }
        return condicion();
    }

    private bool EsperarHasta(Func<bool> condicion, int milisegundos)
    {
        var limite = Environment.TickCount64 + milisegundos;
        while (!condicion() && Environment.TickCount64 < limite)
        {
            Application.DoEvents();
            Thread.Sleep(20);
        }
        return condicion();
    }

    /// <summary>
    /// Prueba de 2.8.5: con la copia EN MARCHA, lo que se añade lleva SU destino. Una carpeta con
    /// destino propio manda ese destino a sus archivos; un archivo con destino propio va a su carpeta;
    /// un archivo sin destino propio va a la carpeta de la lista.
    /// </summary>
    private void RunAppendRoots290(List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-anadir290");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        var dirB = Path.Combine(origen, "carpB");
        var dX = Path.Combine(raiz, "dX");
        var dY = Path.Combine(raiz, "dY");
        var dZ = Path.Combine(raiz, "dZ");
        var dM = Path.Combine(raiz, "dM");
        Directory.CreateDirectory(dM);
        Directory.CreateDirectory(dirB);
        Directory.CreateDirectory(dX);
        Directory.CreateDirectory(dY);
        Directory.CreateDirectory(dZ);
        var grande = Path.Combine(origen, "grande.bin");
        var c = Path.Combine(dirB, "c.bin");
        var s = Path.Combine(origen, "s.bin");
        var n = Path.Combine(origen, "n.bin");
        File.WriteAllBytes(grande, new byte[24 * 1024 * 1024]);
        File.WriteAllBytes(c, new byte[1024]);
        File.WriteAllBytes(s, new byte[1024]);
        File.WriteAllBytes(n, new byte[1024]);
        var mv = Path.Combine(origen, "mv.bin");
        File.WriteAllBytes(mv, new byte[1024]);
        // Un CORTE con destino propio: debe salir de su origen y llegar a dM, no a la carpeta de la lista.
        var mvItem = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Copy, RequestedOperation = OperationType.Move, SourcePath = mv, RelativePath = "mv.bin", SizeBytes = 1024, DestinationRoot = dM, State = ItemState.Pending };

        var grandeItem = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = grande, RelativePath = "grande.bin", SizeBytes = 24 * 1024 * 1024, State = ItemState.Pending };
        var engine = new CopyEngine();
        var started = engine.Start(new[] { grandeItem }, new EngineOptions
        {
            Destination = dX,
            Conflict = ConflictPolicy.Rename,
            OnError = ErrorPolicy.Abort,
            Parallelism = 1,
            PreserveTimestamps = false,
            SpeedLimitBytesPerSecond = 4 * 1024 * 1024
        });
        // Espera a que la copia grande esté de verdad en marcha (ya escribe en el destino) antes de añadir.
        var inicio = Environment.TickCount64;
        while (started && engine.IsRunning && !Directory.EnumerateFileSystemEntries(dX).Any()
               && Environment.TickCount64 - inicio < 15000) System.Threading.Thread.Sleep(20);

        var carpeta = new TransferItem { Kind = ItemKind.Folder, SourcePath = dirB, RelativePath = "carpB", State = ItemState.Pending, DestinationRoot = dY };
        var hijo = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = c, RelativePath = Path.Combine("carpB", "c.bin"), SizeBytes = 1024, ParentId = carpeta.Id, Depth = 1, State = ItemState.Pending };
        var suelto = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = s, RelativePath = "s.bin", SizeBytes = 1024, DestinationRoot = dZ, State = ItemState.Pending };
        var deLista = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = n, RelativePath = "n.bin", SizeBytes = 1024, State = ItemState.Pending };
        var aniadido = started && engine.IsRunning && engine.TryAppend(new[] { hijo, suelto, deLista, mvItem }, OperationType.Copy, new[] { carpeta });

        var fin = Environment.TickCount64;
        while (started && engine.IsRunning && Environment.TickCount64 - fin < 90000) System.Threading.Thread.Sleep(50);
        var enY = File.Exists(Path.Combine(dY, "carpB", "c.bin"));
        var enX = File.Exists(Path.Combine(dX, "carpB", "c.bin"));
        var sEnZ = File.Exists(Path.Combine(dZ, "s.bin"));
        var sEnX = File.Exists(Path.Combine(dX, "s.bin"));
        var nEnX = File.Exists(Path.Combine(dX, "n.bin"));
        var mvEnM = File.Exists(Path.Combine(dM, "mv.bin"));
        var mvEnX = File.Exists(Path.Combine(dX, "mv.bin"));
        var mvQuedaEnOrigen = File.Exists(mv);
        report.Add($"anadir_destinos=inicio:{started},anadido:{aniadido},carpeta_en_destino_propio:{enY},carpeta_en_lista:{enX},suelto_en_destino_propio:{sEnZ},suelto_en_lista:{sEnX},sin_destino_en_lista:{nEnX},corte_en_destino_propio:{mvEnM},corte_en_lista:{mvEnX},corte_origen_queda:{mvQuedaEnOrigen}");
        // Lo que VE el usuario (columna Destino de la cola): un suelto con carpeta propia debe mostrar esa
        // carpeta, aunque la lista tenga otra. Antes se mostraba la de la lista (y la preparación la pisaba).
        var vistaSuelto = new TransferItem { Kind = ItemKind.File, SourcePath = s, RelativePath = "s.bin", SizeBytes = 1024, DestinationRoot = dZ, State = ItemState.Pending };
        _items.Add(vistaSuelto);
        string textoVisto;
        try { textoVisto = DestinationText(vistaSuelto) ?? string.Empty; } finally { _items.Remove(vistaSuelto); }
        var vistoEnPropio = textoVisto.StartsWith(dZ, StringComparison.OrdinalIgnoreCase);
        report.Add($"destino_visto_suelto:propio={vistoEnPropio},texto={textoVisto}");
        Check(vistoEnPropio, "la columna Destino muestra la carpeta de la lista en vez de la carpeta propia del elemento");
        Check(started, "la copia de prueba no arrancó");
        Check(aniadido, "con la copia en marcha, el motor no aceptó lo añadido");
        Check(enY && !enX, $"un archivo de una carpeta con destino propio no fue a ese destino (en el propio: {enY}, en la lista: {enX})");
        Check(sEnZ && !sEnX, $"un archivo con destino propio no fue a ese destino (en el propio: {sEnZ}, en la lista: {sEnX})");
        Check(nEnX, "un archivo sin destino propio no fue a la carpeta de la lista");
        Check(mvEnM && !mvEnX, $"un CORTE con destino propio no llegó a su destino (en el propio: {mvEnM}, en la lista: {mvEnX})");
        Check(!mvQuedaEnOrigen, "el origen del corte no se borró al terminar de moverlo");
    }

    private void RunPerItemRoot285(string folder, List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(folder, "lote2850-destino");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        var origen = Path.Combine(raiz, "origen");
        var dA = Path.Combine(raiz, "dA");
        var dB = Path.Combine(raiz, "dB");
        Directory.CreateDirectory(origen);
        Directory.CreateDirectory(dA);
        Directory.CreateDirectory(dB);
        var a = Path.Combine(origen, "a.bin");
        var b = Path.Combine(origen, "b.bin");
        File.WriteAllBytes(a, new byte[2048]);
        File.WriteAllBytes(b, new byte[4096]);
        var itemA = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = a, RelativePath = "a.bin", SizeBytes = 2048, State = ItemState.Pending };
        var itemB = new TransferItem { Kind = ItemKind.File, Operation = OperationType.Copy, SourcePath = b, RelativePath = "b.bin", SizeBytes = 4096, State = ItemState.Pending, DestinationRoot = dB };
        var engine = new CopyEngine();
        var started = engine.Start(new[] { itemA, itemB }, new EngineOptions
        {
            Destination = dA,
            Conflict = ConflictPolicy.Rename,
            OnError = ErrorPolicy.Abort,
            Parallelism = 1,
            PreserveTimestamps = false
        });
        var inicio = Environment.TickCount64;
        while (started && engine.IsRunning && Environment.TickCount64 - inicio < 30000) System.Threading.Thread.Sleep(50);
        var ended = started && !engine.IsRunning;
        var enA = File.Exists(Path.Combine(dA, "a.bin"));
        var enB = File.Exists(Path.Combine(dB, "b.bin"));
        var enAOtra = File.Exists(Path.Combine(dA, "b.bin"));
        report.Add($"carpeta_propia_inicio={started},fin={ended},a_en_lista={enA},b_en_propia={enB},b_en_lista={enAOtra}");
        Check(ended && enA, "el elemento sin carpeta propia no se copió a la carpeta de la lista");
        Check(enB && !enAOtra, "el elemento con carpeta propia no se copió a su carpeta (o se copió también a la de la lista)");
    }

    /// <summary>
    /// Prueba de 2.8.4: «volver a copiar los finalizados» solo reabre lo COMPLETADO (archivos),
    /// deja como estaba lo fallido y las carpetas, y limpia el progreso de lo reabierto.
    /// </summary>
    /// <summary>
    /// Prueba de 2.8.5: al devolver una copia del historial SIEMPRE sale el cuadro «Tal como
    /// quedó / La lista inicial». «Tal como quedó» deja lo copiado en Finalizados; «La lista
    /// inicial» vuelve a poner todo en la cola; «Cancelar» no añade nada.
    /// </summary>
    private void RunRestoreChoice285(List<string> report, Action<bool, string> Check)
    {
        var raiz = Path.Combine(Path.GetTempPath(), "xopy-restaurar285");
        try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        var origen = Path.Combine(raiz, "origen");
        Directory.CreateDirectory(origen);
        var uno = Path.Combine(origen, "uno.bin");
        var dos = Path.Combine(origen, "dos.bin");
        File.WriteAllBytes(uno, new byte[1024]);
        File.WriteAllBytes(dos, new byte[1024]);
        var entrada = new HistoryEntry
        {
            Operation = OperationType.Copy,
            Destination = Path.Combine(raiz, "destino"),
            Name = "PruebaRestaurar285",
            Sources = new List<string> { uno, dos },
            Finished = new List<string> { uno },
            FileCount = 1,
            Pending = 1,
            Stopped = true
        };
        var preguntas = 0;
        var respuesta = 0;
        _restoreChoiceForTest = _ => { preguntas++; return respuesta; };
        try
        {
            var listasAntes = _lists.Count;

            respuesta = 0;
            WaitForQueueTask(RestoreFromHistoryAsync(entrada, false));
            var tal = _activeList;
            var completadosTal = tal?.Items.Count(item => item.State == ItemState.Completed) ?? -1;
            report.Add($"restaurar_tal_como_quedo=completados:{completadosTal},preguntas:{preguntas}");
            Check(preguntas == 1, "al devolver una copia no salió el cuadro «Tal como quedó / La lista inicial»");
            Check(completadosTal == 1, $"«Tal como quedó» debía dejar 1 archivo copiado y deja {completadosTal}");
            Check(tal?.Detenida == true, "«Tal como quedó» con algo copiado debía dejar la lista parada (botón Reanudar)");

            respuesta = 1;
            WaitForQueueTask(RestoreFromHistoryAsync(entrada, false));
            var inicial = _activeList;
            var completadosInicial = inicial?.Items.Count(item => item.State == ItemState.Completed) ?? -1;
            report.Add($"restaurar_lista_inicial=completados:{completadosInicial},preguntas:{preguntas}");
            Check(preguntas == 2, "«La lista inicial» no pasó por el cuadro");
            Check(completadosInicial == 0, $"«La lista inicial» debía volver a poner todo en la cola y deja {completadosInicial} copiados");

            respuesta = 2;
            var listasCancelar = _lists.Count;
            WaitForQueueTask(RestoreFromHistoryAsync(entrada, false));
            report.Add($"restaurar_cancelar=listas:{listasCancelar}->{_lists.Count},preguntas:{preguntas}");
            Check(_lists.Count == listasCancelar, "«Cancelar» añadió una lista igualmente");
            Check(preguntas == 3, "«Cancelar» no pasó por el cuadro");
            report.Add($"restaurar_listas_creadas={_lists.Count - listasAntes}");
        }
        finally
        {
            _restoreChoiceForTest = null;
            try { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); } catch { }
        }
    }

    private void RunRequeueFixes285(List<string> report, Action<bool, string> Check)
    {
        var terminado = new TransferItem { Kind = ItemKind.File, SourcePath = @"C:\x\a.bin", RelativePath = "a.bin", State = ItemState.Completed, TransferredBytes = 10, Error = null };
        var fallido = new TransferItem { Kind = ItemKind.File, SourcePath = @"C:\x\b.bin", RelativePath = "b.bin", State = ItemState.Failed, Error = "error" };
        var carpeta = new TransferItem { Kind = ItemKind.Folder, SourcePath = @"C:\x\c", RelativePath = "c", State = ItemState.Completed };
        var reabiertos = ReopenFinished(new[] { terminado, fallido, carpeta });
        report.Add($"reabiertos={reabiertos.Count},estado_a={terminado.State},error_b={fallido.State}");
        Check(reabiertos.Count == 1 && reabiertos[0] == terminado, "solo el archivo completado debe reabrirse");
        Check(terminado.State == ItemState.Pending && terminado.TransferredBytes == 0, "el archivo reabierto debe quedar pendiente y sin progreso");
        Check(fallido.State == ItemState.Failed && fallido.Error == "error", "un archivo fallido no debe tocarse al volver a copiar finalizados");
        Check(carpeta.State == ItemState.Completed, "una carpeta no debe reabrirse con los archivos");
    }

    /// <summary>
    /// Prueba del icono de bandeja (2.8.3): con el copiador desactivado el icono de reposo es
    /// gris (sin color) y vuelve a ser el normal al activarlo. No toca el registro.
    /// </summary>
    private void RunTrayFixes283(List<string> report, Action<bool, string> Check)
    {
        var copiadorAntes = _settings.ReplaceWindowsCopier;
        try
        {
            _baseIcon ??= Icons.AppIcon();
            _settings.ReplaceWindowsCopier = false;
            ApplyTrayCopierIcon();
            var apagado = _tray.Icon;
            Check(!ReferenceEquals(apagado, _baseIcon), "con el copiador desactivado el icono de la bandeja sigue siendo el normal");
            var gris = true;
            var bmp = apagado?.ToBitmap();
            if (bmp is not null)
            {
                for (var y = 0; y < bmp.Height && gris; y += 2)
                for (var x = 0; x < bmp.Width && gris; x += 2)
                {
                    var c = bmp.GetPixel(x, y);
                    if (c.A > 0 && (c.R != c.G || c.G != c.B)) gris = false;
                }
                bmp.Dispose();
            }
            Check(gris, "el icono apagado de la bandeja tiene color: no está en gris");
            report.Add($"bandeja_icono_apagado_gris={gris}");

            _settings.ReplaceWindowsCopier = true;
            ApplyTrayCopierIcon();
            // Sin copia en marcha lo normal es el icono BASE de XoPy. Antes se aceptaba también
            // el último icono de progreso (_percentIcon), que no se borraba al acabar la copia.
            RestoreBaseTrayIcon();
            Check(ReferenceEquals(_tray.Icon, _baseIcon),
                "al terminar la copia y activar el copiador, el icono de la bandeja no es el normal de XoPy (queda el de progreso)");
            Check(_percentIcon is null, "el icono de progreso de la última copia sigue guardado tras terminarla");
            report.Add($"bandeja_normal_tras_copia={ReferenceEquals(_tray.Icon, _baseIcon)},progreso_guardado={_percentIcon is not null}");
        }
        finally
        {
            _settings.ReplaceWindowsCopier = copiadorAntes;
            ApplyTrayCopierIcon();
        }
    }

    /// <summary>
    /// Lote de arreglos 2.7.4, el que salió del repaso del usuario con la aplicación
    /// delante. Son seis comprobaciones seguidas, todas sobre cosas que ANTES fallaban:
    ///
    ///   1. El orden de copia es el de la lista, y se conserva al cambiar de lista.
    ///   2. Reordenar mientras se copia cambia de verdad lo que falta por copiar.
    ///   3. Se pueden cerrar varias listas de una vez desde TRABAJOS.
    ///   4. Copiar funciona cuando la lista que copia NO es la que se está mirando.
    ///   5. El escaneo de una carpeta cae en SU lista, no en la que haya delante.
    ///   6. Los tramos hermanos quedan señalados junto al archivo señalado.
    ///
    /// Va aparte para no engordar más <see cref="RunFixesSelfTest"/>, pero se ejecuta
    /// dentro de él y comparte sus ayudantes (Check, Pump, WaitUntil) como parámetros.
    /// </summary>
    private void RunListFixes2740(
        string folder,
        List<string> report,
        Action<bool, string> Check,
        Action<int> Pump,
        Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "lote2740");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        Directory.CreateDirectory(raiz);

        string Crear(string nombre, int kib)
        {
            var ruta = Path.Combine(raiz, nombre);
            File.WriteAllBytes(ruta, new byte[kib * 1024]);
            return ruta;
        }

        // ══════════ nº 1: EL ORDEN DE LA LISTA ES EL ORDEN DE LA COPIA ══════════
        // El usuario ordenaba la lista a mano y la copia seguía yendo por donde le daba la
        // gana. Dos motivos: cada vez que se ordenaba se BORRABA el orden guardado, y el
        // motor no se enteraba de nada. Ahora el orden vive en la lista y se le pasa al
        // motor en caliente.
        var sueltos = new List<string>();
        for (var i = 1; i <= 6; i++) sueltos.Add(Crear($"orden{i}.bin", 64));
        EnsureDefaultList();
        _archiveWhenFinished = false;
        _windowFollowsCopies = false;
        var destinoUno = Path.Combine(raiz, "destino1");
        // Lista nueva y limpia: las comprobaciones de arriba han dejado archivos en la
        // suya y aquí se cuentan filas una por una.
        AddNewList(destinoUno);
        var listaUno = _activeList;
        _settings.Destination = destinoUno;
        _destination.Text = destinoUno;
        WaitForQueueTask(AddPathsAsync(sueltos, askDestination: false));

        // «Lista del revés»: el orden visible pasa a ser 6,5,4,3,2,1.
        var antesDelRevés = OrderedLeaves().Select(item => Path.GetFileName(item.SourcePath)).ToList();
        _lastSortField = null;                  // lista colocada a mano: se da la vuelta tal cual
        InvertCurrentSort();
        Pump(120);
        var visibleTrasRevés = OrderedLeaves().Select(item => Path.GetFileName(item.SourcePath)).ToList();
        var copiaDelMotor = InVisualOrder(_items.Where(item => item.Kind == ItemKind.File), listaUno)
            .Select(item => Path.GetFileName(item.SourcePath)).ToList();
        report.Add("orden_visible=" + string.Join(">", visibleTrasRevés));
        Check(visibleTrasRevés.SequenceEqual(copiaDelMotor),
            "lo que se ve en la lista y lo que se le manda al motor no coinciden");
        antesDelRevés.Reverse();
        Check(visibleTrasRevés.SequenceEqual(antesDelRevés),
            $"«Lista del revés» no dio la vuelta a la lista (manda {visibleTrasRevés.FirstOrDefault()})");

        // ══════════ nº 1b: CAMBIAR DE LISTA Y VOLVER NO BORRA EL ORDEN ══════════
        // Este era el fallo de verdad: al pasar por TRABAJOS a otra lista y volver, el
        // orden se perdía porque al activar una lista se reiniciaba.
        AddNewList(Path.Combine(raiz, "destino2"));
        var listaDos = _activeList;
        Pump(120);
        SwitchToList(listaUno!);
        Pump(120);
        var ordenAlVolver = OrderedLeaves().Select(item => Path.GetFileName(item.SourcePath)).ToList();
        report.Add("orden_al_volver=" + string.Join(">", ordenAlVolver));
        Check(ordenAlVolver.SequenceEqual(visibleTrasRevés),
            "al ir a otra lista y volver se perdió el orden que había puesto el usuario");

        // ══════════ nº 2: REORDENAR MIENTRAS SE COPIA ══════════
        // Con la copia en marcha se manda un archivo de los que aún no han empezado al
        // principio: lo que al motor le queda por repartir tiene que reflejarlo.
        // Hacen falta MUCHOS archivos: el motor reparte de golpe tantos como hilos tenga,
        // así que con seis no queda nada «por empezar» que reordenar.
        var carpetaReorden = Path.Combine(raiz, "reorden");
        Directory.CreateDirectory(carpetaReorden);
        var montón = new List<string>();
        for (var i = 1; i <= 40; i++)
        {
            var ruta = Path.Combine(carpetaReorden, $"r{i:00}.bin");
            File.WriteAllBytes(ruta, new byte[256 * 1024]);
            montón.Add(ruta);
        }
        var destinoReorden = Path.Combine(raiz, "destinoR");
        AddNewList(destinoReorden);
        var listaReorden = _activeList;
        _settings.Destination = destinoReorden;
        _destination.Text = destinoReorden;
        WaitForQueueTask(AddPathsAsync(montón, askDestination: false));

        _settings.SpeedLimitMiB = 2;            // 10 MiB a 2 MiB/s: unos cinco segundos
        StartTransfer(OperationType.Copy);
        WaitUntil(() => ViewEngine.IsRunning, 15000);
        // Se espera a que al motor le queden archivos POR REPARTIR: así la prueba
        // comprueba algo de verdad en vez de medir una cola ya vacía.
        var hayCola = WaitUntil(() => ViewEngine.PendingSnapshot().Count >= 5, 15000);
        var pendientesAntes = ViewEngine.PendingSnapshot()
            .Select(item => Path.GetFileName(item.SourcePath)).ToList();
        if (hayCola)
        {
            // El ÚLTIMO de los que aún no han empezado: adelantar uno que ya va por la
            // mitad no tendría sentido (el motor no puede deshacer lo hecho).
            var nombreUltimo = pendientesAntes[^1];
            var filas = OrderedLeaves();
            var ultimo = filas.FirstOrDefault(item => Path.GetFileName(item.SourcePath) == nombreUltimo);
            var plan = BuildRowPlan();
            var fila = ultimo is null ? -1 : plan.FindIndex(row => !row.Header && ReferenceEquals(row.Item, ultimo));
            if (fila >= 0 && fila < _list.Items.Count)
            {
                _list.SelectedIndices.Clear();
                SelectRow(_list.Items[fila]);
                MoveSelectedToEdge(top: true);
                // El motor aplica el nuevo orden un poco después de pulsar (no siempre en 200 ms):
                // se espera hasta 3 s a que suba a la cabeza, o a que ya haya empezado.
                WaitUntil(() =>
                {
                    var cola = ViewEngine.PendingSnapshot().Select(item => Path.GetFileName(item.SourcePath)).ToList();
                    var indice = cola.IndexOf(nombreUltimo);
                    return indice <= 0;
                }, 3000);
                var pendiente = ViewEngine.PendingSnapshot()
                    .Select(item => Path.GetFileName(item.SourcePath)).ToList();
                var posición = pendiente.IndexOf(nombreUltimo);
                report.Add($"reorden_en_caliente={nombreUltimo}:{pendientesAntes.Count - 1}->{posición}/{pendiente.Count}");
                // Tiene que haberse puesto el primero de lo que falta (o le habrá dado
                // tiempo a empezar, y entonces ya no está en la cola de pendientes).
                Check(posición <= 0,
                    $"mover una fila arriba durante la copia no cambió el orden del motor ({nombreUltimo} quedó en {posición} de {pendiente.Count})");
            }
            else report.Add($"reorden_en_caliente=sin_fila:{nombreUltimo}");
        }
        else report.Add($"reorden_en_caliente=sin_cola:{pendientesAntes.Count}");
        Check(hayCola, "no se pudo comprobar el reorden en caliente: no quedó nada por repartir");
        StopTransfer();
        WaitForEngineIdle(60000);
        _settings.SpeedLimitMiB = 0;
        DeleteLists(new[] { listaReorden! }, ask: false);
        SwitchToList(listaUno!);
        Pump(150);

        // ══════════ nº 4: COPIAR UNA LISTA QUE NO ES LA QUE SE ESTÁ MIRANDO ══════════
        // Con varias listas, Copiar no hacía NADA: se expandían las carpetas mirando
        // siempre la lista de delante, así que la que copiaba se quedaba vacía.
        // Lista NUEVA para esta prueba: «destino2» (nº 1b) arrastra elementos de fases anteriores
        // que el motor también copia y caían en esta carpeta (salían 1503 archivos en vez de 3).
        if (ViewEngine.IsRunning) StopTransfer();
        WaitForEngineIdle(90000);
        SwitchToList(listaUno!);
        Pump(120);
        if (listaDos is not null) DeleteLists(new[] { listaDos }, ask: false);
        Pump(120);
        var origenDos = Path.Combine(raiz, "origen2");
        Directory.CreateDirectory(origenDos);
        for (var i = 1; i <= 3; i++)
            File.WriteAllBytes(Path.Combine(origenDos, $"dos{i}.bin"), new byte[32 * 1024]);
        var destinoDos = Path.Combine(raiz, "destino-atras");
        Directory.CreateDirectory(destinoDos);
        AddNewList(destinoDos);
        listaDos = _activeList;
        _settings.Destination = destinoDos;
        _destination.Text = destinoDos;
        WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenDos), askDestination: false));
        listaDos!.Destination = destinoDos;
        SwitchToList(listaDos);
        Pump(120);

        // Se arranca ESTA lista y, sin esperar, el usuario se va a la otra: justo lo que
        // dejaba la copia vacía (se miraban los archivos de la lista de delante).
        _settings.SpeedLimitMiB = 8;
        StartTransfer(OperationType.Copy);
        Pump(150);
        SwitchToList(listaUno!);
        Pump(150);
        WaitForEngineIdle(90000);
        Pump(400);
        _settings.SpeedLimitMiB = 0;
        var copiadosDetrás = Directory.Exists(destinoDos) ? Directory.GetFiles(destinoDos, "dos*.bin").Length : 0;
        report.Add($"copia_lista_de_atras={copiadosDetrás},mirando={_activeList?.Name}");
        report.Add($"copia_dos_items={listaDos!.Items.Count},de_ellas_archivos={listaDos.Items.Count(i => i.Kind != ItemKind.Folder)},ejemplo={string.Join(";", (Directory.Exists(destinoDos) ? Directory.GetFiles(destinoDos) : Array.Empty<string>()).Take(4).Select(f => Path.GetFileName(f)))}");
        Check(copiadosDetrás == 3,
            $"copiar una lista que no está delante solo movió {copiadosDetrás} de 3 archivos");
        Check(ReferenceEquals(_activeList, listaUno),
            "copiar otra lista cambió la lista que estaba mirando el usuario");

        // ══════════ nº 5: EL ESCANEO CAE EN SU LISTA ══════════
        // Al añadir una carpeta a una lista y cambiar de lista antes de que terminara el
        // escaneo, el contenido aparecía en la lista equivocada (o se perdía).
        AddNewList(Path.Combine(raiz, "destino3"));
        var listaTres = _activeList;
        Pump(120);
        var carpetaHonda = Path.Combine(raiz, "honda");
        Directory.CreateDirectory(Path.Combine(carpetaHonda, "dentro"));
        for (var i = 1; i <= 4; i++)
            File.WriteAllBytes(Path.Combine(carpetaHonda, "dentro", $"h{i}.bin"), new byte[16 * 1024]);
        WaitForQueueTask(AddPathsAsync(new[] { carpetaHonda }, askDestination: false));
        var archivosDeTres = _items.Count(item => item.Kind == ItemKind.File);
        SwitchToList(listaUno!);
        Pump(200);
        var archivosDeUno = _items.Count(item => item.Kind == ItemKind.File);
        var siguenEnTres = listaTres!.Items.Count(item => item.Kind == ItemKind.File);
        report.Add($"escaneo_en_su_lista={siguenEnTres},en_la_de_delante={archivosDeUno},al_añadir={archivosDeTres}");
        Check(siguenEnTres >= 4,
            $"el contenido de la carpeta no se quedó en su lista (solo {siguenEnTres} archivos)");
        Check(archivosDeUno == 6,
            $"el escaneo de otra lista se coló en la lista de delante ({archivosDeUno} archivos en vez de 6)");

        // ══════════ nº 6: TRAMOS HERMANOS SEÑALADOS ══════════
        // Al señalar un archivo se marca también su cadena de carpetas; lo que faltaba era
        // señalar los TRAMOS HERMANOS, los que están al mismo nivel dentro del mismo padre.
        SwitchToList(listaTres);
        Pump(200);
        // Para que haya TRAMOS HERMANOS de verdad hay que partir la carpeta: se añade un
        // archivo suelto y se mete en medio de los de «honda», que a partir de ahí sale en
        // dos tramos («honda» y «honda (continuación)»). Sin esta parte la comprobación no
        // comprobaba nada: una carpeta de un solo tramo no tiene hermanos que señalar.
        var sueltoEnMedio = Path.Combine(raiz, "enmedio.bin");
        File.WriteAllBytes(sueltoEnMedio, new byte[8 * 1024]);
        WaitForQueueTask(AddPathsAsync(new[] { sueltoEnMedio }, askDestination: false));
        Pump(150);
        var hojasDeLaCarpeta = VisualItems()
            .Where(entry => entry.Kind == ItemKind.File && entry.ParentId is not null).ToList();
        var intruso = _items.FirstOrDefault(entry => entry.Kind == ItemKind.File && entry.ParentId is null);
        if (intruso is not null && hojasDeLaCarpeta.Count >= 3)
        {
            MoveBlockBefore(intruso, hojasDeLaCarpeta[2].Id);
            RebuildRows();
            Pump(150);
        }
        var planTres = BuildRowPlan();
        var tramosDeHonda = planTres.Count(fila => fila.Header && fila.Continuation);
        report.Add($"carpeta_partida=continuaciones:{tramosDeHonda},filas:{planTres.Count}");
        var filaArchivo = planTres.FindIndex(row => !row.Header && row.Item.Kind == ItemKind.File
                                                    && row.Item.ParentId is not null);
        // Y si la fila no está, se dice: antes esto se saltaba en silencio y una lista
        // vacía por error pasaba por buena.
        Check(filaArchivo >= 0 && filaArchivo < _list.Items.Count,
            $"la lista no enseña los archivos de la carpeta (fila {filaArchivo} de {_list.Items.Count})");
        if (filaArchivo >= 0 && filaArchivo < _list.Items.Count)
        {
            _list.SelectedIndices.Clear();
            SelectRow(_list.Items[filaArchivo]);
            UpdateHighlightChain();
            Pump(120);
            var cabeceras = SameBlockHeaderCount();
            var marcadas = SameBlockRowCount();
            report.Add($"tramos_hermanos={cabeceras},filas_del_bloque={marcadas}");
            Check(marcadas > 0, "señalar un archivo no marcó su bloque");
        }

        // ══════════ nº 3: CERRAR VARIAS LISTAS DE UNA VEZ ══════════
        // En TRABAJOS solo se podía cerrar una lista cada vez. Ahora se marcan como en el
        // Explorador (Ctrl, Mayús, Ctrl+A) y se cierran todas juntas.
        // Listas NUEVAS y sin copiar: las de la prueba anterior ya se han archivado al terminar de copiar
        // (no están en TRABAJOS), así que no se pueden contar como «abiertas».
        AddNewList(Path.Combine(raiz, "cerrar-uno"));
        var cerrarUno = _activeList!;
        AddNewList(Path.Combine(raiz, "cerrar-dos"));
        var cerrarDos = _activeList!;
        Pump(120);
        var antesDeCerrar = _lists.Count;
        var aCerrar = new List<TransferList> { cerrarUno, cerrarDos };
        report.Add("cerrar_estado=" + string.Join(";", aCerrar.Select(l => $"{l.DisplayName}:copiando={IsListCopying(l)},pausa={IsListRunning(l)},en_lista={_lists.Contains(l)}")));
        var cerradas = DeleteLists(aCerrar, ask: false);
        Pump(200);
        report.Add($"listas_cerradas={cerradas},quedan={_lists.Count},antes={antesDeCerrar}");
        Check(cerradas == aCerrar.Count,
            $"cerrar varias listas a la vez solo cerró {cerradas} de {aCerrar.Count}");
        Check(_lists.Count == antesDeCerrar - aCerrar.Count,
            $"quedaron {_lists.Count} listas tras cerrar {aCerrar.Count} de {antesDeCerrar}");
        Check(_lists.All(lista => !ReferenceEquals(lista, cerrarUno) && !ReferenceEquals(lista, cerrarDos)),
            "una de las listas cerradas sigue en TRABAJOS");
    }

    /// <summary>
    /// Lote de arreglos 2.7.8: el cuarto repaso del usuario con la aplicación delante.
    ///
    ///   1. La ventana no se queda «No responde» con una lista enorme.
    ///   2. Saltarse miles de archivos repetidos es instantáneo, no una espera eterna.
    ///   3. Lo omitido no cuenta como error: pestaña «Sin copiar» y historial honrado.
    ///   4. El botón del rayo dice lo que dice la configuración.
    ///   5. La tarjeta de TRABAJOS se entera de que la copia está en pausa.
    ///   6. Pegar lo mismo en el mismo sitio no monta una lista gemela.
    ///   7. No se queda ninguna lista vacía de adorno.
    ///   8. El aviso sonoro al terminar viene encendido de fábrica.
    /// </summary>
    private void RunListFixes2780(
        string folder,
        List<string> report,
        Action<bool, string> Check,
        Action<int> Pump,
        Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "lote2780");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        Directory.CreateDirectory(raiz);
        _windowFollowsCopies = false;

        // ══════════ nº 1: UNA LISTA GRANDE NO PUEDE COLGAR LA VENTANA ══════════
        // La captura decía «XoPy — en pausa · 1,5 % (No responde)» con 137.399 archivos.
        // El culpable era el repaso del reloj: tres veces por segundo recalculaba el texto
        // de TODAS las filas, aunque solo se vieran treinta. Aquí se mide: con 4.000 filas,
        // veinte repasos seguidos tienen que irse en un suspiro.
        var origenMuchos = Path.Combine(raiz, "muchos");
        Directory.CreateDirectory(origenMuchos);
        for (var i = 0; i < 4000; i++)
            File.WriteAllBytes(Path.Combine(origenMuchos, $"f{i:0000}.bin"), new byte[64]);

        AddNewList(Path.Combine(raiz, "destinoMuchos"));
        var listaMuchos = _activeList;
        WaitForQueueTask(AddPathsAsync(new[] { origenMuchos }, askDestination: false), 120000);
        Pump(400);
        ExpandAll(true);
        RebuildRows();
        Pump(200);
        var filasPintadas = _list.Items.Count;

        var reloj = System.Diagnostics.Stopwatch.StartNew();
        for (var vuelta = 0; vuelta < 20; vuelta++) SyncRows();
        reloj.Stop();
        var msRepaso = reloj.ElapsedMilliseconds;
        report.Add($"repaso_lista_grande=filas:{filasPintadas},20 repasos:{msRepaso} ms");
        Check(filasPintadas > 3000, $"la prueba no llegó a pintar las 4.000 filas (solo {filasPintadas})");
        // Antes esto se iba a varios segundos; con el arreglo son milisegundos. El margen
        // es generoso a propósito: el servidor de compilación va mucho más lento que un PC.
        Check(msRepaso < 2500, $"veinte repasos de una lista de {filasPintadas} filas tardaron {msRepaso} ms: la ventana se va a quedar «No responde»");

        // ══════════ nº 2: QUITAR MUCHAS FILAS DE GOLPE NO SE EMPANTANA ══════════
        // Al saltarse miles de archivos repetidos, cada uno sacaba su fila de la lista y
        // Windows tenía que buscarla por su posición: cuadrático. Aquí se marcan 1.500
        // como omitidos y se mide lo que cuesta ponerse al día.
        var marcados = 0;
        foreach (var hoja in _items.Where(item => item.Kind != ItemKind.Folder).Take(1500))
        {
            hoja.State = ItemState.Skipped;
            marcados++;
        }
        reloj.Restart();
        _finishedCount = -1;
        SyncRows();
        Pump(1200);        // el repintado completo va con freno de un segundo
        SyncRows();
        reloj.Stop();
        var msSaltar = reloj.ElapsedMilliseconds;
        report.Add($"saltar_muchos=marcados:{marcados},ms:{msSaltar},filas:{_list.Items.Count}");
        Check(msSaltar < 6000, $"ponerse al día tras saltar {marcados} archivos tardó {msSaltar} ms");

        // ══════════ nº 3: OMITIR NO ES FALLAR ══════════
        UpdateQueueViewButtons();
        Pump(100);
        var textoSinCopiar = _viewErrorButton.Text;
        report.Add($"pestana_sin_copiar={textoSinCopiar}");
        Check(textoSinCopiar.StartsWith("Sin copiar", StringComparison.OrdinalIgnoreCase),
            $"la pestaña de lo no copiado sigue llamándose «{textoSinCopiar}»");
        Check(!textoSinCopiar.Contains("con error", StringComparison.OrdinalIgnoreCase),
            "los archivos omitidos a propósito se están contando como errores");

        // Y el historial dice la verdad: omitidos aparte de los errores.
        var entrada = new HistoryEntry
        {
            FileCount = 10,
            Errors = 0,
            Skipped = 7,
            Pending = 7,
            Destination = Path.Combine(raiz, "destinoMuchos")
        };
        report.Add($"historial_omitidos={entrada.ResultText}");
        Check(entrada.ResultText.Contains("omitidos", StringComparison.OrdinalIgnoreCase),
            $"el historial no dice cuántos archivos se omitieron: «{entrada.ResultText}»");
        Check(!entrada.ResultText.Contains("error", StringComparison.OrdinalIgnoreCase),
            $"el historial llama errores a los archivos omitidos: «{entrada.ResultText}»");

        if (listaMuchos is not null && _lists.Contains(listaMuchos)) DeleteLists(new[] { listaMuchos }, ask: false);
        Pump(150);

        // ══════════ nº 4: EL RAYO DICE LO QUE DICE LA CONFIGURACIÓN ══════════
        var hilosAntes = _settings.Parallelism;
        var multiAntes = _settings.MultiThreadCopy;
        var autoAntes = _settings.MultiThreadAuto;
        _settings.MultiThreadAuto = false;   // la prueba fija el número a mano
        _settings.MultiThreadCopy = true;
        _settings.Parallelism = 6;
        UpdateMultiThreadButton();
        var rayo = MultiThreadLabel();
        report.Add($"rayo_coincide={rayo},configurado:{_settings.Parallelism}");
        Check(rayo == "6", $"el botón del rayo dice «{rayo}» y en la configuración hay 6");
        _settings.Parallelism = hilosAntes;
        _settings.MultiThreadCopy = multiAntes;
        _settings.MultiThreadAuto = autoAntes;
        UpdateMultiThreadButton();

        // ══════════ nº 5: LA TARJETA SE ENTERA DE LA PAUSA ══════════
        var origenPausa = Path.Combine(raiz, "pausa");
        Directory.CreateDirectory(origenPausa);
        for (var i = 0; i < 60; i++)
            File.WriteAllBytes(Path.Combine(origenPausa, $"p{i:000}.bin"), new byte[256 * 1024]);
        var destinoPausa = Path.Combine(raiz, "destinoPausa");
        AddNewList(destinoPausa);
        var listaPausa = _activeList;
        WaitForQueueTask(AddPathsAsync(new[] { origenPausa }, askDestination: false), 60000);
        Pump(250);
        _settings.SpeedLimitMiB = 2;        // para que dé tiempo a pausarla
        StartTransfer(OperationType.Copy);
        WaitUntil(() => ViewEngine.IsRunning, 30000);
        Pump(400);
        TogglePause();
        Pump(400);
        var tarjeta = _jobsList.Items.Cast<object>().OfType<JobLine>()
            .FirstOrDefault(line => ReferenceEquals(line.List, listaPausa));
        var textoTarjeta = tarjeta is null ? "(sin tarjeta)" : TransferList.StageText(tarjeta.Stage);
        report.Add($"tarjeta_en_pausa={textoTarjeta}");
        Check(tarjeta is not null, "la lista que se está copiando no tiene tarjeta en TRABAJOS");
        Check(textoTarjeta != "Copiando ahora",
            "la tarjeta sigue diciendo «Copiando ahora» con la copia en pausa");
        TogglePause();
        _settings.SpeedLimitMiB = 0;
        StopTransfer();
        WaitUntil(() => !ViewEngine.IsRunning, 60000);
        Pump(400);
        if (listaPausa is not null && _lists.Contains(listaPausa)) DeleteLists(new[] { listaPausa }, ask: false);
        Pump(150);

        // ══════════ nº 6: NADA DE LISTAS GEMELAS AL PEGAR ══════════
        var origenGemela = Path.Combine(raiz, "gemela");
        Directory.CreateDirectory(origenGemela);
        for (var i = 0; i < 5; i++)
            File.WriteAllBytes(Path.Combine(origenGemela, $"g{i}.bin"), new byte[512]);
        var destinoGemela = Path.Combine(raiz, "destinoGemela");
        AddNewList(destinoGemela);
        var listaGemela = _activeList;
        WaitForQueueTask(AddPathsAsync(new[] { origenGemela }, askDestination: false), 60000);
        Pump(250);
        var listasAntes = _lists.Count;
        var decision = AutoListDecision(destinoGemela, new[] { origenGemela });
        var esLaMisma = decision is not null && ReferenceEquals(decision.Value.List, listaGemela);
        var otraCarpeta = AutoListDecision(Path.Combine(raiz, "otroSitio"), new[] { origenGemela });
        var esOtra = otraCarpeta is not null && !ReferenceEquals(otraCarpeta.Value.List, listaGemela);
        report.Add($"sin_listas_gemelas=misma:{esLaMisma},otra:{esOtra},listas:{listasAntes}");
        Check(esLaMisma, "pegar lo mismo en la misma carpeta vuelve a montar una lista gemela");
        Check(esOtra, "copiar lo mismo a OTRA carpeta ya no crea su propia lista");

        // ══════════ nº 7: NI UNA LISTA VACÍA DE ADORNO ══════════
        // La captura: «Lista de copia · Preparada · Sin archivos añadidos» ocupando sitio
        // al lado de la lista buena. Ahora se va aunque sea la que estás mirando.
        AddNewList(Path.Combine(raiz, "destinoVacia"));
        var listaVacia = _activeList;
        Pump(150);
        var quitadas = DropEmptyLists();
        Pump(150);
        var quedaLaVacia = listaVacia is not null && _lists.Contains(listaVacia);
        report.Add($"sin_listas_vacias=quitadas:{quitadas},queda_la_vacia:{quedaLaVacia},listas:{_lists.Count}");
        Check(!quedaLaVacia, "la lista de copia vacía se queda en TRABAJOS aunque haya otra con archivos");

        foreach (var lista in new[] { listaGemela })
            if (lista is not null && _lists.Contains(lista)) DeleteLists(new[] { lista }, ask: false);
        Pump(150);

        // ══════════ nº 8: EL AVISO AL TERMINAR VIENE ENCENDIDO ══════════
        var deFabrica = new AppSettings();
        report.Add($"sonido_de_fabrica={deFabrica.PlaySoundWhenDone},archivo:{(string.IsNullOrEmpty(deFabrica.FinishSoundFile) ? "el del sistema" : deFabrica.FinishSoundFile)}");
        Check(deFabrica.PlaySoundWhenDone, "el aviso sonoro al terminar sigue viniendo apagado de fábrica");
        var mensajeDiscoLleno = CopyEngine.Describe(
            new IOException("Write failed", unchecked((int)0x80070070)));
        report.Add($"win32_112_no_reintenta={CopyEngine.IsNonRetryableErrorCode(112)},mensaje={mensajeDiscoLleno}");
        Check(CopyEngine.IsDiskFullErrorCode(112) && CopyEngine.IsNonRetryableErrorCode(112),
            "el error Win32 112 no se reconoce como falta de espacio no reintentable");
        Check(mensajeDiscoLleno.Contains("error 112", StringComparison.Ordinal),
            "el error Win32 112 no explica que falta espacio en el disco de destino");

        // ══════════ nº 9: EL HISTORIAL CABE TAMBIÉN EN VENTANA ESTRECHA ══════════
        foreach (var ancho in new[] { 0, 1, 260, 520, 820, 1280 })
        {
            var anchos = HistoryDialog.ColumnWidthsFor(ancho);
            var suma = anchos.Sum();
            report.Add($"historial_columnas_{ancho}=suma:{suma},origen:{anchos[3]},destino:{anchos[4]}");
            Check(suma == ancho && anchos.All(width => width >= 0),
                $"las columnas del historial ocupan {suma} px con {ancho} px disponibles");
        }
    }

    /// <summary>
    /// Lote de arreglos 2.7.7: el tercer repaso del usuario con la aplicación delante.
    ///
    ///   1. Un toque en la flecha de subir mueve UNA fila, no cinco.
    ///   2. La rejilla y el panel TRABAJOS enseñan SIEMPRE la misma lista.
    ///   3. Ordenar por tamaño ordena de verdad, también las carpetas sin abrir.
    ///   4. Los botones de «al principio» y «al final» hacen su trabajo.
    ///   5. «En cola» y «Pendiente» ya no son dos nombres para lo mismo.
    ///   6. Mandar dos veces lo mismo al mismo sitio no monta dos listas iguales.
    ///   7. Al terminar se dice qué se copió y qué no.
    ///   8. La copia solapada (leer y escribir a la vez) entrega los bytes intactos.
    /// </summary>
    private void RunListFixes2770(
        string folder,
        List<string> report,
        Action<bool, string> Check,
        Action<int> Pump,
        Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "lote2770");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        Directory.CreateDirectory(raiz);
        _windowFollowsCopies = false;

        // ══════════ nº 1: UN TOQUE, UNA FILA ══════════
        // La captura del usuario: un archivo al final de la lista, encima de él un montón
        // de carpetas plegadas, un solo toque en la flecha… y el archivo aparecía cinco
        // filas más arriba, en medio de las carpetas. El ancla que se elegía era la CARPETA,
        // y una carpeta con contenido no ocupa fila propia: su cabecera se dibuja delante
        // de su primer archivo, esté donde esté la carpeta en el orden de copia.
        var origenPaso = Path.Combine(raiz, "paso");
        foreach (var nombre in new[] { "MEMCARD", "SOUND", "SUBTITLES", "Support", "TRACKS" })
        {
            Directory.CreateDirectory(Path.Combine(origenPaso, nombre));
            for (var i = 1; i <= 3; i++)
                File.WriteAllBytes(Path.Combine(origenPaso, nombre, $"{nombre}{i}.bin"), new byte[256]);
        }
        // Dos carpetas VACÍAS, como las del juego de la captura: esas sí son una fila.
        Directory.CreateDirectory(Path.Combine(origenPaso, "MOVIES"));
        Directory.CreateDirectory(Path.Combine(origenPaso, "NIS"));
        var sueltoRuta = Path.Combine(origenPaso, "00000000.256");
        File.WriteAllBytes(sueltoRuta, new byte[1024]);

        AddNewList(Path.Combine(raiz, "destinoPaso"));
        var listaPaso = _activeList;
        WaitForQueueTask(AddPathsAsync(new[] { origenPaso }, askDestination: false), 60000);
        Pump(300);
        // La raíz ABIERTA y las subcarpetas PLEGADAS, que es la situación de la captura.
        // Con ExpandAll(false) se plegaba también la raíz y no se veía ni una fila dentro.
        ExpandAll(true);
        var raizPaso = _items.FirstOrDefault(row => row.ParentId is null);
        if (raizPaso is not null)
            foreach (var sub in _items.Where(row => row.Kind == ItemKind.Folder && row.ParentId == raizPaso.Id).ToList())
                SetFolderExpanded(sub, false);
        RebuildRows();
        Pump(200);

        int FilaDe(string nombre)
        {
            for (var i = 0; i < _list.Items.Count; i++)
                if (_list.Items[i].Tag is TransferItem row
                    && string.Equals(row.Name, nombre, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        var suelto = _items.FirstOrDefault(row => row.Name == "00000000.256");
        if (suelto is not null)
        {
            SelectRows(new[] { suelto.Id });
            MoveSelectedToEdge(top: false);     // al fondo del todo, como en la captura
            Pump(150);
        }

        var saltos = new List<int>();
        var antes = FilaDe("00000000.256");
        for (var toque = 0; toque < 4 && antes > 0; toque++)
        {
            SelectRows(new[] { suelto!.Id });
            MoveSelected(-1);
            Pump(120);
            var ahora = FilaDe("00000000.256");
            saltos.Add(antes - ahora);
            antes = ahora;
        }
        var mayorSalto = saltos.Count == 0 ? 0 : saltos.Max();
        report.Add($"un_toque_una_fila=saltos:{string.Join(",", saltos)},mayor={mayorSalto}");
        Check(saltos.Count > 0, "no se pudo probar el movimiento fila a fila");
        Check(mayorSalto <= 1,
            $"un solo toque movió el archivo {mayorSalto} filas de golpe (tienen que ser una, o cero al llegar arriba)");
        Check(saltos.Any(salto => salto == 1), "la flecha de subir no movió el archivo ni una sola fila");
        var seleccionadoTrasMover = SelectedRows().Cast<ListViewItem>()
            .Any(row => (row.Tag as TransferItem)?.Id == suelto!.Id);
        var enfocadoTrasMover = (_list.FocusedItem?.Tag as TransferItem)?.Id == suelto!.Id;
        report.Add($"fila_movida_seleccionada={seleccionadoTrasMover},enfocada={enfocadoTrasMover}");
        Check(seleccionadoTrasMover && enfocadoTrasMover,
            "la fila movida perdió la selección o el foco después de reordenarla");

        // ══════════ nº 4: AL PRINCIPIO Y AL FINAL, DE UN GOLPE ══════════
        SelectRows(new[] { suelto!.Id });
        MoveSelectedToEdge(top: true);
        Pump(150);
        var arriba = FilaDe("00000000.256");
        SelectRows(new[] { suelto.Id });
        MoveSelectedToEdge(top: false);
        Pump(150);
        var abajo = FilaDe("00000000.256");
        report.Add($"extremos_de_la_lista=arriba:{arriba},abajo:{abajo},filas:{_list.Items.Count}");
        // Fila 0 es la cabecera de la carpeta raíz, que no es un sitio: el primer hueco
        // de verdad para un archivo es el 1.
        Check(arriba >= 0 && arriba <= 1, $"«al principio» dejó el archivo en la fila {arriba}");
        Check(abajo >= _list.Items.Count - 1, $"«al final» dejó el archivo en la fila {abajo} de {_list.Items.Count}");

        // ══════════ nº 5: UN SOLO NOMBRE PARA UN SOLO ESTADO ══════════
        var estados = _items.Where(row => row.State == ItemState.Pending)
            .Select(row => row.StateText).Distinct().ToList();
        report.Add($"estado_unico={string.Join("/", estados)}");
        Check(!estados.Contains("Pendiente"),
            "sigue habiendo archivos que dicen «Pendiente» y carpetas que dicen «En cola» para lo mismo");

        // ══════════ nº 3: ORDENAR POR TAMAÑO ══════════
        // Lo que fallaba: el tamaño de una carpeta se sumaba recorriendo la lista entera una
        // vez por hijo (lentísimo) y, si la carpeta no tenía hijos cargados, valía CERO, así
        // que todas empataban y la lista parecía no moverse.
        var origenTam = Path.Combine(raiz, "tamanos");
        Directory.CreateDirectory(Path.Combine(origenTam, "pequena"));
        Directory.CreateDirectory(Path.Combine(origenTam, "mediana"));
        Directory.CreateDirectory(Path.Combine(origenTam, "grande"));
        File.WriteAllBytes(Path.Combine(origenTam, "pequena", "a.bin"), new byte[4 * 1024]);
        File.WriteAllBytes(Path.Combine(origenTam, "mediana", "b.bin"), new byte[64 * 1024]);
        File.WriteAllBytes(Path.Combine(origenTam, "grande", "c.bin"), new byte[512 * 1024]);

        AddNewList(Path.Combine(raiz, "destinoTam"));
        var listaTam = _activeList;
        WaitForQueueTask(AddPathsAsync(new[]
        {
            Path.Combine(origenTam, "pequena"),
            Path.Combine(origenTam, "mediana"),
            Path.Combine(origenTam, "grande")
        }, askDestination: false), 60000);
        Pump(300);

        var relojOrden = Stopwatch.StartNew();
        SortQueue(QueueSortField.Size, invert: true);     // de mayor a menor
        relojOrden.Stop();
        Pump(200);
        var porTamano = RootItems().Select(row => row.Name).ToList();
        report.Add($"orden_por_tamano={string.Join(">", porTamano)},ms={relojOrden.ElapsedMilliseconds}");
        Check(porTamano.Count >= 3, "faltan carpetas en la prueba de ordenar por tamaño");
        Check(porTamano.Count >= 3 && porTamano[0] == "grande" && porTamano[^1] == "pequena",
            $"ordenar de mayor a menor dejó esto: {string.Join(" > ", porTamano)}");

        SortQueue(QueueSortField.Size);                   // y de menor a mayor
        Pump(200);
        var alReves = RootItems().Select(row => row.Name).ToList();
        report.Add($"orden_por_tamano_inverso={string.Join("<", alReves)}");
        Check(alReves.Count >= 3 && alReves[0] == "pequena" && alReves[^1] == "grande",
            $"ordenar de menor a mayor dejó esto: {string.Join(" < ", alReves)}");

        // ══════════ nº 2: LA REJILLA Y TRABAJOS, SIEMPRE LA MISMA LISTA ══════════
        // El fallo de la captura: la rejilla llena de archivos y, al lado, la tarjeta de la
        // lista activa diciendo «Sin archivos añadidos» y la pestaña «En cola (0)». Pasaba
        // porque había un sitio que cambiaba de lista activa sin cambiar los archivos que
        // se enseñan. Aquí se fuerza ese mismo camino.
        var mismaAntes = ReferenceEquals(_items, _activeList?.Items);
        RefreshListSelector();
        Pump(80);
        var mismaDespues = ReferenceEquals(_items, _activeList?.Items);
        if (listaPaso is not null && _lists.Contains(listaPaso)) SwitchToList(listaPaso);
        Pump(80);
        var mismaAlCambiar = ReferenceEquals(_items, _activeList?.Items);
        var cuentaCuadra = _activeList is not null && _items.Count == _activeList.Items.Count;
        report.Add($"rejilla_y_trabajos={mismaAntes}/{mismaDespues}/{mismaAlCambiar},cuenta={cuentaCuadra}");
        Check(mismaAntes && mismaDespues && mismaAlCambiar,
            "la rejilla y el panel TRABAJOS han vuelto a enseñar listas distintas");
        Check(cuentaCuadra, "la rejilla y la lista activa no tienen el mismo número de archivos");

        // ══════════ nº 6: NADA DE LISTAS GEMELAS ══════════
        var gemela = TwinList(new[] { origenPaso }, listaPaso?.Destination ?? string.Empty);
        var distinta = TwinList(new[] { origenPaso }, Path.Combine(raiz, "otroDestinoDistinto"));
        report.Add($"lista_gemela=detectada:{gemela is not null},otro_destino:{distinta is not null}");
        Check(gemela is not null, "no se reconoció que eso mismo ya estaba en otra lista a medias");
        Check(distinta is null, "mandar lo mismo a OTRA carpeta no puede contar como lista repetida");

        // ══════════ nº 8: LEER Y ESCRIBIR A LA VEZ, SIN PERDER UN BYTE ══════════
        // La copia pasó a solapar lectura y escritura con dos búferes que se turnan. Lo que
        // no puede cambiar es el resultado: mismo tamaño y mismo contenido, byte a byte.
        var origenBytes = Path.Combine(raiz, "bytes");
        var destinoBytes = Path.Combine(raiz, "bytesDestino");
        Directory.CreateDirectory(origenBytes);
        var azar = new Random(20770);
        var patron = new byte[3 * 1024 * 1024 + 7777];   // ni redondo ni múltiplo del búfer
        azar.NextBytes(patron);
        File.WriteAllBytes(Path.Combine(origenBytes, "grande.bin"), patron);
        File.WriteAllBytes(Path.Combine(origenBytes, "vacio.bin"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(origenBytes, "corto.bin"), new byte[] { 1, 2, 3 });

        AddNewList(destinoBytes);
        var listaBytes = _activeList;
        WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenBytes), askDestination: false), 60000);
        Pump(250);
        StartTransfer(OperationType.Copy);
        WaitUntil(() => !ViewEngine.IsRunning && ListFinished(listaBytes!), 180000);
        Pump(400);

        var copiaGrande = Path.Combine(destinoBytes, "grande.bin");
        var iguales = File.Exists(copiaGrande)
                      && new FileInfo(copiaGrande).Length == patron.Length
                      && File.ReadAllBytes(copiaGrande).AsSpan().SequenceEqual(patron);
        var vacioOk = File.Exists(Path.Combine(destinoBytes, "vacio.bin"))
                      && new FileInfo(Path.Combine(destinoBytes, "vacio.bin")).Length == 0;
        var cortoOk = File.Exists(Path.Combine(destinoBytes, "corto.bin"))
                      && new FileInfo(Path.Combine(destinoBytes, "corto.bin")).Length == 3;
        report.Add($"copia_solapada=grande:{iguales},vacio:{vacioOk},corto:{cortoOk}");
        Check(iguales, "la copia con lectura y escritura solapadas NO entregó el archivo idéntico");
        Check(vacioOk, "un archivo de 0 bytes no llegó al destino");
        Check(cortoOk, "un archivo de 3 bytes no llegó al destino");

        // ══════════ nº 7: AL TERMINAR, LA CUENTA CLARA ══════════
        report.Add($"resumen_final={_lastSummary}");
        Check(_lastSummary.Contains("Copiados", StringComparison.OrdinalIgnoreCase),
            $"al terminar no se dijo cuántos archivos se copiaron (se dijo «{_lastSummary}»)");
        Check(_lastSummary.Contains("3 archivos", StringComparison.OrdinalIgnoreCase)
              || _lastSummary.Contains("3 ", StringComparison.Ordinal),
            $"la cuenta final no cuadra con los 3 archivos de la prueba: «{_lastSummary}»");

        foreach (var lista in new[] { listaPaso, listaTam, listaBytes })
            if (lista is not null && _lists.Contains(lista)) DeleteLists(new[] { lista }, ask: false);
        Pump(150);
    }

    /// <summary>
    /// Lote de arreglos 2.7.6: el segundo repaso del usuario con la aplicación delante.
    ///
    ///   1. Una carpeta con muchísimos archivos no cuelga la ventana.
    ///   2. Un archivo sube por encima de una carpeta (o subcarpeta) plegada.
    ///   3. Una carpeta entera se mueve igual que un archivo.
    ///   4. Reordenar no manda la lista al principio.
    ///   5. Las columnas caben en la ventana: ni barra blanca abajo ni texto escondido.
    ///   6. No quedan listas de copia vacías por gusto.
    ///   7. El historial dice QUÉ se copiaba y DE DÓNDE salía.
    /// </summary>
    private void RunListFixes2760(
        string folder,
        List<string> report,
        Action<bool, string> Check,
        Action<int> Pump,
        Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "lote2760");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        Directory.CreateDirectory(raiz);
        _windowFollowsCopies = false;

        // ══════════ nº 1: UNA CARPETA ENORME NO CUELGA LA VENTANA ══════════
        // «Cuando es una carpeta que no cabe y tiene bastantes archivos se bloquea.»
        // Lo que bloqueaba era buscar los hijos recorriendo la lista entera una vez por
        // cada archivo: con decenas de miles, miles de millones de comparaciones y
        // Windows poniendo «(No responde)» en el título. Aquí se mide eso mismo, sin
        // tocar el disco: 20.000 elementos y las operaciones que hace Copiar.
        var falsa = new List<TransferItem>();
        var raizFalsa = new TransferItem { Kind = ItemKind.Folder, Name = "grande", SourcePath = @"X:\grande" };
        falsa.Add(raizFalsa);
        for (var c = 0; c < 200; c++)
        {
            var sub = new TransferItem
            {
                ParentId = raizFalsa.Id,
                Kind = ItemKind.Folder,
                Name = "sub" + c,
                SourcePath = $@"X:\grande\sub{c}"
            };
            falsa.Add(sub);
            for (var f = 0; f < 100; f++)
                falsa.Add(new TransferItem
                {
                    ParentId = sub.Id,
                    Kind = ItemKind.File,
                    Name = $"f{f}.bin",
                    SizeBytes = 1024,
                    SourcePath = $@"X:\grande\sub{c}\f{f}.bin"
                });
        }

        var reloj = Stopwatch.StartNew();
        var hojas = DescendantsIn(falsa, raizFalsa).Count();
        for (var vuelta = 0; vuelta < 20; vuelta++) _ = DescendantsIn(falsa, raizFalsa).Count();
        reloj.Stop();
        report.Add($"carpeta_enorme_elementos={falsa.Count},hojas={hojas},ms_21_pasadas={reloj.ElapsedMilliseconds}");
        Check(hojas == falsa.Count - 1, $"la carpeta grande devolvió {hojas} elementos en vez de {falsa.Count - 1}");
        // Con el fallo de antes esto tardaba minutos; arreglado son milisegundos. Se deja
        // un margen enorme (8 segundos) para que la prueba no falle por un servidor lento.
        Check(reloj.ElapsedMilliseconds < 8000,
            $"recorrer una carpeta de {falsa.Count} elementos 21 veces tardó {reloj.ElapsedMilliseconds} ms: la ventana se va a quedar colgada");

        // ══════════ nº 2 y 3: MOVER POR ENCIMA DE CARPETAS ══════════
        // «Si un archivo llega a una parte que tiene que subir por encima de una carpeta y
        // subcarpeta no sigue subiendo» y «tienes problemas para mover carpetas o
        // subcarpetas completas».
        var origenMover = Path.Combine(raiz, "mover");
        Directory.CreateDirectory(Path.Combine(origenMover, "carpetaA", "dentro"));
        Directory.CreateDirectory(Path.Combine(origenMover, "carpetaB"));
        for (var i = 1; i <= 3; i++)
        {
            File.WriteAllBytes(Path.Combine(origenMover, "carpetaA", $"a{i}.bin"), new byte[512]);
            File.WriteAllBytes(Path.Combine(origenMover, "carpetaA", "dentro", $"d{i}.bin"), new byte[512]);
            File.WriteAllBytes(Path.Combine(origenMover, "carpetaB", $"b{i}.bin"), new byte[512]);
        }
        var sueltoRuta = Path.Combine(origenMover, "suelto.bin");
        File.WriteAllBytes(sueltoRuta, new byte[512]);

        AddNewList(Path.Combine(raiz, "destinoMover"));
        var listaMover = _activeList;
        // Primero las carpetas y el archivo suelto AL FINAL: así tiene que subir por
        // encima de todas ellas, que es justo lo que no sabía hacer.
        WaitForQueueTask(AddPathsAsync(new[]
        {
            Path.Combine(origenMover, "carpetaA"),
            Path.Combine(origenMover, "carpetaB"),
            sueltoRuta
        }, askDestination: false), 60000);
        Pump(300);
        ExpandAll(false);     // todo plegado: por encima del archivo solo hay cabeceras
        RebuildRows();
        Pump(200);

        int PosicionDe(string nombre)
        {
            var item = _items.FirstOrDefault(row => string.Equals(row.Name, nombre, StringComparison.OrdinalIgnoreCase));
            return item is null ? -1 : _visualOrder.IndexOf(item.Id);
        }

        // ═══ SE MIDE LO QUE SE VE, NO EL ORDEN DE COPIA ═══
        // Esta prueba medía la posición en _visualOrder, que es el orden de copia y lleva
        // dentro los identificadores de las CARPETAS. Exigía llegar al puesto 0, o sea por
        // delante del identificador de carpetaA… que no es una fila de la lista. Lo pedía
        // porque en la 2.7.6 el movimiento se anclaba en carpetas, que era justo el fallo
        // del salto de cinco filas. Ahora se mide la FILA, que es lo que el usuario ve.
        int FilaVisible(string nombre)
        {
            for (var i = 0; i < _list.Items.Count; i++)
                if (_list.Items[i].Tag is TransferItem fila
                    && string.Equals(fila.Name, nombre, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        var suelto = _items.FirstOrDefault(row => row.Name == "suelto.bin");
        // Al fondo del todo primero: si el archivo ya nace arriba la prueba no prueba nada.
        if (suelto is not null)
        {
            SelectRows(new[] { suelto.Id });
            MoveSelectedToEdge(top: false);
            Pump(120);
        }
        var antesSuelto = FilaVisible("suelto.bin");
        var subidas = 0;
        if (suelto is not null)
        {
            for (var intento = 0; intento < 12; intento++)
            {
                var antes = FilaVisible("suelto.bin");
                SelectRows(new[] { suelto.Id });
                MoveSelected(-1);
                Pump(60);
                var ahora = FilaVisible("suelto.bin");
                if (ahora >= antes) break;
                subidas++;
            }
        }
        var finalSuelto = FilaVisible("suelto.bin");
        report.Add($"archivo_sube_sobre_carpetas=fila {antesSuelto}->{finalSuelto},pasos={subidas},filas={_list.Items.Count}");
        Check(suelto is not null, "no se encontró el archivo suelto de la prueba de mover");
        Check(antesSuelto > 0, "el archivo suelto no se pudo llevar al fondo para la prueba de subir");
        Check(finalSuelto == 0,
            $"el archivo no consiguió subir por encima de las carpetas: se quedó en la fila {finalSuelto} de {_list.Items.Count}");

        // Y ahora LA CARPETA ENTERA: carpetaB tiene que poder ponerse por encima de carpetaA.
        var carpetaB = _items.FirstOrDefault(row => row.Name == "carpetaB");
        var antesB = PosicionDe("b1.bin");
        var antesA = PosicionDe("a1.bin");
        var movida = false;
        if (carpetaB is not null)
        {
            SelectRows(new[] { carpetaB.Id });
            MoveSelected(-1);
            Pump(80);
            movida = true;
        }
        var despuesB = PosicionDe("b1.bin");
        var despuesA = PosicionDe("a1.bin");
        report.Add($"carpeta_entera_sube=b1:{antesB}->{despuesB},a1:{antesA}->{despuesA},intentada={movida}");
        Check(carpetaB is not null, "no se encontró carpetaB para la prueba de mover carpetas");
        Check(despuesB >= 0 && despuesB < despuesA,
            $"la carpeta entera no se movió por encima de la otra (b1 en {despuesB}, a1 en {despuesA})");
        // Y sus archivos siguen juntos y en su carpeta: mover no reorganiza el árbol.
        var hijosB = _items.Count(row => row.ParentId == carpetaB?.Id);
        Check(hijosB == 3, $"al mover la carpeta se perdieron hijos: quedan {hijosB} de 3");

        // ══════════ nº 4: REORDENAR NO SALTA AL PRINCIPIO ══════════
        var origenScroll = Path.Combine(raiz, "scroll");
        Directory.CreateDirectory(origenScroll);
        var muchos = new List<string>();
        for (var i = 1; i <= 80; i++)
        {
            var ruta = Path.Combine(origenScroll, $"s{i:00}.bin");
            File.WriteAllBytes(ruta, new byte[256]);
            muchos.Add(ruta);
        }
        AddNewList(Path.Combine(raiz, "destinoScroll"));
        var listaScroll = _activeList;
        WaitForQueueTask(AddPathsAsync(muchos, askDestination: false), 60000);
        Pump(250);
        if (_list.Items.Count > 40)
        {
            ScrollToRow(30);
            Pump(150);
            var arribaAntes = CurrentTopIndex();
            var fila = Math.Min(arribaAntes + 3, _list.Items.Count - 2);
            _list.SelectedIndices.Clear();
            SelectRow(_list.Items[fila]);
            MoveSelected(1);
            Pump(200);
            var arribaDespues = CurrentTopIndex();
            report.Add($"scroll_tras_mover={arribaAntes}->{arribaDespues}");
            Check(arribaAntes > 0, "no se pudo desplazar la lista para la prueba del salto");
            Check(Math.Abs(arribaDespues - arribaAntes) <= 2,
                $"mover un archivo mandó la lista de la fila {arribaAntes} a la {arribaDespues}");
        }

        // ══════════ nº 5: «ARCHIVO Y RUTA» SE LEE ENTERA ══════════
        // La ruta más larga de la lista tiene que caber en su columna. Y la columna nunca
        // puede quedarse por debajo de lo que sobra en la fila, que sería dejar un hueco
        // blanco a la derecha.
        ResetColumnWidths();
        Pump(150);
        // C-05 (decisión del usuario): «Archivo y ruta» ocupa todo el hueco. Si su texto cabe, se lee entero;
        // si no cabe, se corta con «…» y no deja hueco blanco ni empuja las demás columnas fuera.
        var anchos = MeasureColumnContent();
        var anchoNombre = _list.Columns[0].Width;
        var pideNombre = anchos is null ? 0 : anchos[0];
        var sumaOtras = 0;
        for (var k = 1; k <= 6; k++) sumaOtras += _list.Columns[k].Width;
        var hueco = _list.ClientSize.Width - sumaOtras - 4 - (NativeTheme.HasVerticalScrollBar(_list) ? SystemInformation.VerticalScrollBarWidth : 0);
        var esperado = Math.Min(pideNombre, Math.Max(MinimoColumnaNombre, hueco));
        report.Add($"columna_ruta={anchoNombre}, pide={pideNombre}, hueco={hueco}");
        Check(anchos is null || anchoNombre + 2 >= esperado,
            $"«Archivo y ruta» mide {anchoNombre} px; debía ocupar {esperado} px (texto {pideNombre}, hueco {hueco})");

        // ══════════ nº 6: NI UNA LISTA VACÍA ══════════
        AddNewList(Path.Combine(raiz, "vacia1"));
        AddNewList(Path.Combine(raiz, "vacia2"));
        if (listaScroll is not null) SwitchToList(listaScroll);
        Pump(100);
        var antesLimpieza = _lists.Count;
        var quitadas = DropEmptyLists();
        var vaciasQueQuedan = _lists.Count(list => list.Items.Count == 0);
        report.Add($"listas_vacias_barridas={quitadas},quedan_vacias={vaciasQueQuedan},listas={antesLimpieza}->{_lists.Count}");
        Check(vaciasQueQuedan == 0, $"quedaron {vaciasQueQuedan} listas de copia vacías en Trabajos");

        // ══════════ nº 7: EL HISTORIAL DICE QUÉ Y DE DÓNDE ══════════
        var entrada = new HistoryEntry
        {
            FinishedAt = DateTime.Now,
            Operation = OperationType.Copy,
            Destination = Path.Combine(raiz, "destinoMover"),
            FileCount = 9,
            Bytes = 4608,
            Seconds = 2,
            Sources = new List<string> { Path.Combine(origenMover, "carpetaA"), sueltoRuta },
            Name = "Lista de copia 1"
        };
        report.Add($"historial_que={entrada.WhatText},origen={entrada.SourceText},duracion={Format.Duration(TimeSpan.FromSeconds(entrada.Seconds))}");
        Check(entrada.WhatText.StartsWith("carpetaA", StringComparison.Ordinal),
            $"el historial no dice qué se copiaba (dice «{entrada.WhatText}»)");
        Check(entrada.SourceText.EndsWith("mover", StringComparison.OrdinalIgnoreCase),
            $"el historial no dice de dónde salía (dice «{entrada.SourceText}»)");
        Check(entrada.Tooltip.Contains("carpetaA", StringComparison.Ordinal),
            "el globo del historial no lleva la lista de orígenes");

        // Limpieza: las listas de esta prueba no estorban a las siguientes.
        foreach (var lista in new[] { listaMover, listaScroll })
            if (lista is not null && _lists.Contains(lista)) DeleteLists(new[] { lista }, ask: false);
        Pump(150);
    }

    /// <summary>
    /// Lote de arreglos 2.7.5, el repaso que el usuario hizo con la aplicación delante:
    ///
    ///   1. El multihilo manda de verdad: apagado copia UN archivo cada vez.
    ///   2. Lo que no se copia va a «Errores», nunca a «Finalizados».
    ///   3. Al terminar una copia con varias en marcha no se queda una lista vacía.
    ///   4. Detener deja la lista en Trabajos, apagada, con «Reanudar» y vista compacta; Reanudar la pone en marcha.
    ///   5. Guardar la lista en un archivo y volver a abrirla sin perder la de ahora.
    ///   6. Reordenar no manda la lista al principio.
    /// </summary>
    /// <summary>
    /// ARRASTRAR A LA VENTANA Y CORTAR (prueba de CI). Cada caso comprueba algo que se dijo
    /// corregido:
    ///   1. Arrastrar con la lista en pausa, copiando o sin copia: SIEMPRE se pregunta.
    ///   2. «Preguntar al soltar» viene marcado de fábrica.
    ///   3. Cada opción del cuadro dice lo que pasa al pulsarla.
    ///   4. Lo cortado con la copia en marcha va al FINAL; cortarlo otra vez no lo duplica ni lo sube.
    /// </summary>
    private void RunDropFixes2830(
        string folder,
        List<string> report,
        Action<bool, string> Check,
        Action<int> Pump,
        Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "lote2830");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        Directory.CreateDirectory(raiz);

        // ARRASTRAR A CUALQUIER PARTE DE LA VENTANA: todo control (salvo la lista, que tiene su propio
        // arrastre) acepta archivos. Antes solo el fondo del formulario y la lista lo hacían.
        var sinArrastre = new List<string>();
        void RevisarArrastre(Control control)
        {
            // Solo los visibles: los ocultos no reciben nada del Explorador.
            if (control.Visible && control is not ListView && !control.AllowDrop)
                sinArrastre.Add($"{control.GetType().Name}:{control.Name}");
            foreach (Control hijo in control.Controls) RevisarArrastre(hijo);
        }
        WireFileDropEverywhere(this);
        RevisarArrastre(this);
        report.Add($"arrastre_controles_sin_aceptar={sinArrastre.Count}");
        Check(sinArrastre.Count == 0, "hay controles de la ventana que no aceptan archivos arrastrados: " + string.Join(", ", sinArrastre.Take(5)));

        var preguntarAntes = _settings.AskWhenBusy;
        var frenoAntes = _settings.SpeedLimitMiB;
        var testAntes = _listDecisionForTest;
        var planAntes = _dropPlanForTest;
        var ofrecidasAntes = _listDecisionOffered;
        TransferList? respuestaLista = null;
        var respuestaCambiaDestino = false;
        _listDecisionForTest = (files, detected, move) =>
        {
            if (respuestaLista is null) return null;
            return (respuestaLista, respuestaCambiaDestino);
        };
        // Destino y copiar/cortar: se queda el destino de la lista y la operación de la llamada.
        var preguntasDestino = 0;
        _dropPlanForTest = (lista, mover) => { preguntasDestino++; return (mover, lista.Destination, lista, false); };
        _settings.AskWhenBusy = true;

        string Archivo(string nombre, int kib)
        {
            var ruta = Path.Combine(raiz, nombre);
            File.WriteAllBytes(ruta, new byte[kib * 1024]);
            return ruta;
        }
        int Ofrecidas(Action accion)
        {
            var antes = _listDecisionOffered;
            accion();
            return _listDecisionOffered - antes;
        }

        try
        {
            // ── 2. «Preguntar al soltar» viene marcado de fábrica ──
            var deFabrica = new AppSettings().AskWhenBusy;
            report.Add($"preguntar_al_soltar_de_fabrica={deFabrica}");
            Check(deFabrica, "«Preguntar al soltar» no viene marcado de fábrica");

            // ── 3. Texto de cada opción ──
            var t1 = ListOptionText("Lista", "Copiando ahora", "E:\\destino", "E:\\destino");
            var t2 = ListOptionText("Lista", "En pausa", "E:\\destino", "F:\\otro");
            var t3 = ListOptionText("Lista", "Preparada", "E:\\destino", string.Empty);
            report.Add($"texto_mismo={t1} | texto_otro={t2} | texto_sin_detectar={t3}");
            Check(t1.Contains("mismo destino: E:\\destino"), $"con el mismo destino el texto dice «{t1}»");
            Check(t2.Contains("F:\\otro") && t2.Contains("la lista sigue en E:\\destino"), $"con otro destino el texto dice «{t2}»");
            Check(t3.Contains("destino actual: E:\\destino"), $"sin destino detectado el texto dice «{t3}»");

            // ── 1a. Arrastrar con la lista SIN copia (con archivos sin copiar) ──
            AddNewList(Path.Combine(raiz, "destinoOciosa"));
            var listaOciosa = _activeList!;
            WaitForQueueTask(AddPathsAsync(new[] { Archivo("base1.bin", 1), Archivo("base2.bin", 1) }, askDestination: false));
            var arrastrado = Archivo("ociosa_arrastrado.bin", 1);
            respuestaLista = listaOciosa;
            respuestaCambiaDestino = false;
            var preguntasOciosa = Ofrecidas(() => WaitForQueueTask(DropIntoCopier(new[] { arrastrado }, move: false)));
            Pump(100);
            report.Add($"arrastre_sin_copia_preguntas={preguntasOciosa},en_lista={listaOciosa.Items.Any(i => i.SourcePath == arrastrado)}");
            Check(preguntasOciosa == 1, $"arrastrar con la lista sin copia no preguntó (preguntas: {preguntasOciosa})");
            Check(listaOciosa.Items.Any(i => i.SourcePath == arrastrado), "el archivo arrastrado no fue a la lista elegida");

            // ── 1b. Arrastrar con la lista EN PAUSA ──
            _settings.SpeedLimitMiB = 1;
            var origenPausa = Path.Combine(raiz, "pausa");
            Directory.CreateDirectory(origenPausa);
            for (var i = 1; i <= 10; i++) File.WriteAllBytes(Path.Combine(origenPausa, $"p{i:00}.bin"), new byte[1024 * 1024]);
            AddNewList(Path.Combine(raiz, "destinoPausa"));
            var listaPausa = _activeList!;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenPausa, "*.bin"), askDestination: false));
            StartTransfer(OperationType.Copy);
            WaitUntil(() => ViewEngine.IsRunning, 15000);
            TogglePause();
            WaitUntil(() => ViewEngine.IsPaused, 5000);
            var pausadaAntes = ViewEngine.IsPaused;
            var arrastradoPausa = Archivo("pausa_arrastrado.bin", 1);
            respuestaLista = listaPausa;
            respuestaCambiaDestino = false;
            var preguntasPausa = Ofrecidas(() => WaitForQueueTask(DropIntoCopier(new[] { arrastradoPausa }, move: false)));
            Pump(100);
            report.Add($"arrastre_en_pausa_preguntas={preguntasPausa},pausada_antes={pausadaAntes},en_lista={listaPausa.Items.Any(i => i.SourcePath == arrastradoPausa)}");
            Check(pausadaAntes, "la copia no quedó en pausa para la prueba");
            Check(preguntasPausa == 1, $"arrastrar con la lista EN PAUSA no preguntó (preguntas: {preguntasPausa})");
            Check(listaPausa.Items.Any(i => i.SourcePath == arrastradoPausa), "con la lista en pausa, el archivo arrastrado no fue a la lista elegida");
            Check(EngineOf(listaPausa).IsPaused, "al añadir un archivo arrastrado, la lista en pausa se reanudó sola");

            // ── 1c. La opción «Abrir en una lista NUEVA» con la copia en pausa ──
            var nuevaLista = NewSideList(Path.Combine(raiz, "destinoNueva"));
            var arrastradoNueva = Archivo("nueva_arrastrado.bin", 1);
            respuestaLista = nuevaLista;
            respuestaCambiaDestino = true;
            var preguntasNueva = Ofrecidas(() => WaitForQueueTask(DropIntoCopier(new[] { arrastradoNueva }, move: false)));
            Pump(200);
            report.Add($"arrastre_lista_nueva_preguntas={preguntasNueva},en_nueva={nuevaLista.Items.Any(i => i.SourcePath == arrastradoNueva)}," +
                       $"lista_pausada_sigue_pausada={EngineOf(listaPausa).IsPaused}");
            Check(preguntasNueva == 1, $"arrastrar con la copia en pausa no preguntó por la lista nueva (preguntas: {preguntasNueva})");
            // 2.8.4: tras elegir la lista, el arrastre pregunta destino y copiar o cortar.
            report.Add($"arrastre_pregunta_destino={preguntasDestino}");
            Check(preguntasDestino >= 3, $"el arrastre no preguntó destino y copiar/cortar tras la lista (preguntas: {preguntasDestino})");
            Check(nuevaLista.Items.Any(i => i.SourcePath == arrastradoNueva), "eligiendo lista nueva, el archivo no fue a esa lista");
            Check(EngineOf(listaPausa).IsPaused, "elegir lista nueva dejó parada la lista en pausa");

            // ── 4. Cortar con la copia en marcha: va al FINAL; cortar otra vez no lo duplica ni lo sube ──
            foreach (var lista in new[] { listaPausa, nuevaLista })
            {
                SwitchToList(lista);
                if (ViewEngine.IsPaused) TogglePause();
                if (ViewEngine.IsRunning) { StopTransfer(); WaitForEngineIdle(60000); }
            }
            _settings.SpeedLimitMiB = 1;
            var origenCorte = Path.Combine(raiz, "corte");
            Directory.CreateDirectory(origenCorte);
            for (var i = 1; i <= 10; i++) File.WriteAllBytes(Path.Combine(origenCorte, $"c{i:00}.bin"), new byte[1024 * 1024]);
            AddNewList(Path.Combine(raiz, "destinoCorte"));
            var listaCorte = _activeList!;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenCorte, "*.bin"), askDestination: false));
            StartTransfer(OperationType.Copy);
            WaitUntil(() => ViewEngine.IsRunning, 15000);
            var cortado = Archivo("cortado.bin", 1);
            respuestaLista = listaCorte;
            respuestaCambiaDestino = false;
            WaitForQueueTask(DropIntoCopier(new[] { cortado }, move: true));
            VisualItems();
            var idCortado = listaCorte.Items.FirstOrDefault(i => i.SourcePath == cortado)?.Id ?? Guid.Empty;
            var ordenTras1 = VisualOrderOf(listaCorte);
            report.Add($"corte_posicion={ordenTras1.IndexOf(idCortado)}/{ordenTras1.Count}");
            Check(idCortado != Guid.Empty, "lo cortado con la copia en marcha no entró en la lista");
            Check(ordenTras1.Count > 0 && ordenTras1[^1] == idCortado,
                $"lo cortado con la copia en marcha no quedó al final (posición {ordenTras1.IndexOf(idCortado)} de {ordenTras1.Count})");

            Pump(3200); // pasa el filtro de «mismo pegado en menos de 3 s»
            WaitForQueueTask(DropIntoCopier(new[] { cortado }, move: true));
            VisualItems();
            var ordenTras2 = VisualOrderOf(listaCorte);
            var copiasDelCorte = listaCorte.Items.Count(i => i.SourcePath == cortado);
            report.Add($"corte_otra_vez_copias={copiasDelCorte},posicion={ordenTras2.IndexOf(idCortado)}/{ordenTras2.Count}");
            Check(copiasDelCorte == 1, $"cortar otra vez duplicó el archivo ({copiasDelCorte} copias en la lista)");
            Check(ordenTras2.Count > 0 && ordenTras2[^1] == idCortado,
                $"cortar otra vez lo subió de posición (posición {ordenTras2.IndexOf(idCortado)} de {ordenTras2.Count})");

            // Limpieza
            foreach (var lista in new[] { listaCorte, listaPausa, nuevaLista })
            {
                SwitchToList(lista);
                if (ViewEngine.IsPaused) TogglePause();
                if (ViewEngine.IsRunning) { StopTransfer(); WaitForEngineIdle(60000); }
            }
            var aBorrar = new[] { listaOciosa, listaPausa, nuevaLista, listaCorte }
                .Where(lista => _lists.Contains(lista)).ToList();
            if (aBorrar.Count > 0) DeleteLists(aBorrar, ask: false);
        }
        finally
        {
            _listDecisionForTest = testAntes;
            _dropPlanForTest = planAntes;
            _listDecisionOffered = ofrecidasAntes;
            _settings.AskWhenBusy = preguntarAntes;
            _settings.SpeedLimitMiB = frenoAntes;
        }
    }

    private void RunListFixes2750(
        string folder,
        List<string> report,
        Action<bool, string> Check,
        Action<int> Pump,
        Func<Func<bool>, int, bool> WaitUntil)
    {
        var raiz = Path.Combine(folder, "lote2750");
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
        Directory.CreateDirectory(raiz);

        // ══════════ nº 1: EL MULTIHILO MANDA ══════════
        // «Comprueba que cuando esté en multihilo copie en multihilo y cuando esté
        // desactivado copie un solo archivo.» Se cuenta cuántos archivos están en estado
        // «copiando» A LA VEZ mientras corre la copia.
        var origenHilos = Path.Combine(raiz, "hilos");
        Directory.CreateDirectory(origenHilos);
        for (var i = 1; i <= 24; i++)
            File.WriteAllBytes(Path.Combine(origenHilos, $"h{i:00}.bin"), new byte[512 * 1024]);

        int MaximoALaVez(int milisegundos)
        {
            var tope = 0;
            var hasta = Environment.TickCount64 + milisegundos;
            while (Environment.TickCount64 < hasta && ViewEngine.IsRunning)
            {
                var ahora = _items.Count(item => item.Kind == ItemKind.File && item.State == ItemState.Running);
                if (ahora > tope) tope = ahora;
                Application.DoEvents();
                Thread.Sleep(15);
            }
            return tope;
        }

        var hiloAntes = _settings.MultiThreadCopy;
        var autoAntesHilo = _settings.MultiThreadAuto;
        _settings.MultiThreadAuto = false;   // la prueba fija el número a mano
        var frenoAntes = _settings.SpeedLimitMiB;
        _settings.SpeedLimitMiB = 3;             // freno, para que la copia dure lo suficiente
                                                 // y dé tiempo a contar los archivos en marcha

        // ── apagado: de uno en uno ──
        _settings.MultiThreadCopy = false;
        AddNewList(Path.Combine(raiz, "destinoUno"));
        var listaUno = _activeList;
        _destination.Text = Path.Combine(raiz, "destinoUno");
        WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenHilos), askDestination: false));
        StartTransfer(OperationType.Copy);
        WaitUntil(() => ViewEngine.IsRunning, 15000);
        var topeApagado = MaximoALaVez(4000);
        var hilosMotorApagado = ViewEngine.Parallelism;
        StopTransfer();
        WaitForEngineIdle(60000);
        report.Add($"multihilo_apagado_a_la_vez={topeApagado},motor={hilosMotorApagado},rayo={MultiThreadLabel()}");
        Check(topeApagado <= 1, $"con el multihilo APAGADO se copiaron {topeApagado} archivos a la vez");
        Check(hilosMotorApagado == 1, $"con el multihilo apagado el motor dice {hilosMotorApagado} hilos");
        Check(MultiThreadLabel() == "NO", "el botón del rayo no dice NO con el multihilo apagado");

        // ── encendido: varios a la vez ──
        _settings.MultiThreadCopy = true;
        _settings.Parallelism = 4;
        AddNewList(Path.Combine(raiz, "destinoVarios"));
        var listaVarios = _activeList;
        _destination.Text = Path.Combine(raiz, "destinoVarios");
        WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenHilos), askDestination: false));
        StartTransfer(OperationType.Copy);
        WaitUntil(() => ViewEngine.IsRunning, 15000);
        // Se fija la cifra a mano: en el servidor de pruebas el automático puede decidir
        // uno solo (disco único), y aquí lo que se comprueba es que el motor obedece.
        ViewEngine.SetParallelism(4);
        var topeEncendido = MaximoALaVez(5000);
        StopTransfer();
        WaitForEngineIdle(60000);
        report.Add($"multihilo_encendido_a_la_vez={topeEncendido},motor={ViewEngine.Parallelism}");
        Check(topeEncendido >= 2, $"con el multihilo ENCENDIDO solo se copió {topeEncendido} archivo a la vez");

        _settings.MultiThreadCopy = hiloAntes;
        _settings.MultiThreadAuto = autoAntesHilo;
        _settings.SpeedLimitMiB = frenoAntes;
        if (listaUno is not null) DeleteLists(new[] { listaUno }, ask: false);
        if (listaVarios is not null) DeleteLists(new[] { listaVarios }, ask: false);
        Pump(150);

        // ══════════ nº 2: LO QUE NO SE COPIA VA A «ERRORES» ══════════
        // «Que los archivos que por lo que sea no copien vayan a otra que no sea
        // finalizados; si es error, que vaya a errores.»
        SetQueueView(QueueView.Queued);
        AddNewList(Path.Combine(raiz, "destinoVistas"));
        var listaVistas = _activeList;
        var origenVistas = Path.Combine(raiz, "vistas");
        Directory.CreateDirectory(origenVistas);
        for (var i = 1; i <= 4; i++)
            File.WriteAllBytes(Path.Combine(origenVistas, $"v{i}.bin"), new byte[8 * 1024]);
        WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenVistas), askDestination: false));
        var filasVistas = _items.Where(item => item.Kind == ItemKind.File).ToList();
        if (filasVistas.Count >= 4)
        {
            filasVistas[0].State = ItemState.Completed;
            filasVistas[1].State = ItemState.Failed;
            filasVistas[2].State = ItemState.Skipped;
            filasVistas[3].State = ItemState.Cancelled;
        }

        int FilasEn(QueueView vista)
        {
            SetQueueView(vista);
            RebuildRows();   // SetQueueView se sale de largo si ya se estaba en esa vista
            Pump(60);
            return _vrows.Count(row => row.Tag is TransferItem item && item.Kind == ItemKind.File);
        }

        var enFinalizados = FilasEn(QueueView.Finished);
        var enErrores = FilasEn(QueueView.Errors);
        var enCola = FilasEn(QueueView.Queued);
        report.Add($"vistas_finalizados={enFinalizados},errores={enErrores},en_cola={enCola}");
        Check(enFinalizados == 1, $"«Finalizados» enseña {enFinalizados} archivos en vez del único copiado");
        Check(enErrores == 3, $"«Errores» enseña {enErrores} archivos en vez de los 3 que no se copiaron");
        Check(enCola == 0, $"quedan {enCola} archivos en «En cola» cuando ya no hay nada pendiente");
        SetQueueView(QueueView.Queued);
        if (listaVistas is not null) DeleteLists(new[] { listaVistas }, ask: false);
        Pump(150);

        // ══════════ nº 3: NI UNA LISTA VACÍA DE PROPINA ══════════
        // «Cuando hay varias copias y termina una, se queda una lista de copia vacía: que
        // no pase eso; que la cree si hace falta, pero que no esté ahí por gusto.»
        var listasAntes = _lists.Count;
        AddNewList(Path.Combine(raiz, "destinoA"));
        var listaA = _activeList;
        var origenA = Path.Combine(raiz, "origenA");
        Directory.CreateDirectory(origenA);
        for (var i = 1; i <= 3; i++)
            File.WriteAllBytes(Path.Combine(origenA, $"a{i}.bin"), new byte[16 * 1024]);
        WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenA), askDestination: false));

        AddNewList(Path.Combine(raiz, "destinoB"));
        var listaB = _activeList;
        var origenB = Path.Combine(raiz, "origenB");
        Directory.CreateDirectory(origenB);
        for (var i = 1; i <= 3; i++)
            File.WriteAllBytes(Path.Combine(origenB, $"b{i}.bin"), new byte[16 * 1024]);
        WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenB), askDestination: false));

        // Se deja que A termine de verdad, con el archivado encendido (es lo que hace la
        // aplicación de verdad al acabar una copia).
        var archivarAntes = _archiveWhenFinished;
        _archiveWhenFinished = true;
        SwitchToList(listaA!);
        Pump(100);
        StartTransfer(OperationType.Copy);
        WaitForEngineIdle(90000);
        Pump(600);
        var vacias = _lists.Count(lista => lista.Items.Count == 0);
        report.Add($"listas_vacias_tras_terminar={vacias},listas={_lists.Count},antes={listasAntes}");
        Check(vacias == 0, $"al terminar una copia quedaron {vacias} listas vacías en Trabajos");
        Check(_lists.Any(lista => ReferenceEquals(lista, listaB)),
            "al terminar una lista desapareció la otra, que tenía archivos esperando");
        _archiveWhenFinished = archivarAntes;

        // ══════════ nº 4: DETENER → HISTORIAL → VOLVER A TRABAJOS ══════════
        // «Que cuando detenga una copia salga de los trabajos activos y pase al historial,
        // y que desde ese historial las pueda volver a pasar a Trabajos e incluso
        // reanudarlas.»
        _archiveWhenFinished = true;
        // Freno fuerte y archivos de sobra: antes la copia terminaba ANTES de que llegara
        // el «Detener» y la prueba medía una copia acabada, no una detenida.
        _settings.SpeedLimitMiB = 1;
        var origenParar = Path.Combine(raiz, "parar");
        Directory.CreateDirectory(origenParar);
        for (var i = 1; i <= 12; i++)
            File.WriteAllBytes(Path.Combine(origenParar, $"p{i:00}.bin"), new byte[2 * 1024 * 1024]);
        AddNewList(Path.Combine(raiz, "destinoParar"));
        var listaParar = _activeList!;
        _destination.Text = Path.Combine(raiz, "destinoParar");
        WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origenParar), askDestination: false));
        var historialAntes = _history.Count;
        StartTransfer(OperationType.Copy);
        WaitUntil(() => ViewEngine.IsRunning, 15000);
        Pump(900);
        var seguiaCopiando = ViewEngine.IsRunning;
        Check(seguiaCopiando, "la copia terminó antes de poder detenerla: la prueba no mide nada");
        StopTransfer();
        WaitForEngineIdle(60000);
        Pump(900);

        // Detener: la lista SALE de Trabajos y su copia queda en el Historial como «detenida».
        var sigueEnTrabajos = _lists.Any(lista => ReferenceEquals(lista, listaParar));
        var textoBoton = _stopButton.Text;
        var enCompacta = _compactView;
        var entradaParada = _history.Count > historialAntes ? _history[0] : null; // el historial guarda lo más nuevo primero
        report.Add($"detener_sale_de_trabajos={!sigueEnTrabajos},historial={historialAntes}->{_history.Count}," +
                   $"parada_en_historial={entradaParada?.Stopped == true},compacta={enCompacta}");
        Check(!sigueEnTrabajos, "al detener la copia, la lista no salió de Trabajos");
        Check(entradaParada is not null && entradaParada.Stopped, "la copia detenida no quedó en el Historial marcada como detenida");
        Check(enCompacta, "tras Detener la ventana no volvió a la vista compacta");
        _settings.SpeedLimitMiB = frenoAntes;

        // Devolver a Trabajos desde el Historial: la copia sigue donde se quedó (lo ya copiado no se repite).
        var destinoParar = Path.Combine(raiz, "destinoParar");
        if (entradaParada is not null)
        {
            _restoreChoiceForTest = _ => 0;
            try { WaitForQueueTask(RestoreFromHistoryAsync(entradaParada, true)); }
            finally { _restoreChoiceForTest = null; }
        }
        WaitUntil(() => ViewEngine.IsRunning || _lists.All(lista => lista.Items.All(i => i.State == ItemState.Completed)), 15000);
        WaitForEngineIdle(60000);
        Pump(300);
        var copiadosTrasDevolver = Directory.Exists(destinoParar) ? Directory.GetFiles(destinoParar, "*.bin").Length : 0;
        report.Add($"devolver_desde_historial=copiados:{copiadosTrasDevolver}/12");
        Check(copiadosTrasDevolver == 12, $"devolver la copia detenida no dejó todo copiado: hay {copiadosTrasDevolver} de 12 archivos");
        var restaurada = _activeList;
        if (restaurada is not null && _lists.Contains(restaurada) && !IsListRunning(restaurada)) DeleteLists(new[] { restaurada }, ask: false);
        _archiveWhenFinished = archivarAntes;

        // ══════════ nº 5: GUARDAR LA LISTA Y VOLVER A ABRIRLA ══════════
        AddNewList(Path.Combine(raiz, "destinoGuardar"));
        var listaGuardar = _activeList;
        var origenGuardar = Path.Combine(raiz, "guardar");
        Directory.CreateDirectory(origenGuardar);
        var guardados = new List<string>();
        for (var i = 1; i <= 5; i++)
        {
            var ruta = Path.Combine(origenGuardar, $"g{i}.bin");
            File.WriteAllBytes(ruta, new byte[4096]);
            guardados.Add(ruta);
        }
        WaitForQueueTask(AddPathsAsync(guardados, askDestination: false));
        var archivoLista = Path.Combine(raiz, "mi-lista.xopyq");
        // Un origen con carpeta PROPIA: al guardar debe quedar anotada en la misma posición (SourceDestinations).
        var propioGuardado = Path.Combine(raiz, "destino-propio-guardado");
        var primeroGuardado = _items.FirstOrDefault(item => item.ParentId is null
            && string.Equals(item.SourcePath, guardados[0], StringComparison.OrdinalIgnoreCase));
        if (primeroGuardado is not null) primeroGuardado.DestinationRoot = propioGuardado;
        SaveQueueFile(archivoLista, silent: true);
        if (primeroGuardado is not null) primeroGuardado.DestinationRoot = null;
        var guardadoOk = File.Exists(archivoLista);

        // Al abrirla NO se toca la lista de ahora: se crea otra.
        var listasAntesAbrir = _lists.Count;
        var archivosDeLaDeAhora = _items.Count(item => item.Kind == ItemKind.File);
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<QueueSnapshot>(File.ReadAllText(archivoLista));
        report.Add($"lista_guardada={guardadoOk},origenes={snapshot?.Sources.Count},destino={snapshot?.Destination}");
        Check(guardadoOk, "no se escribió el archivo de la lista guardada");
        Check(snapshot is not null && snapshot.Sources.Count == 5,
            $"la lista guardada apuntó {snapshot?.Sources.Count} orígenes en vez de 5");
        Check(snapshot is not null && !string.IsNullOrWhiteSpace(snapshot.Destination),
            "la lista guardada no apuntó la carpeta de destino");
        var indiceGuardado = snapshot?.Sources.FindIndex(path => string.Equals(path, guardados[0], StringComparison.OrdinalIgnoreCase)) ?? -1;
        var propioEnArchivo = snapshot is not null && primeroGuardado is not null && indiceGuardado >= 0
            && snapshot.SourceDestinations.Count == snapshot.Sources.Count
            && string.Equals(snapshot.SourceDestinations[indiceGuardado], propioGuardado, StringComparison.OrdinalIgnoreCase);
        report.Add($"lista_guardada_destino_propio={propioEnArchivo}");
        Check(propioEnArchivo, "la lista guardada perdió la carpeta propia de un elemento");
        Check(_lists.Count == listasAntesAbrir && archivosDeLaDeAhora == 5,
            "guardar la lista cambió la lista que se estaba mirando");
        if (listaGuardar is not null) DeleteLists(new[] { listaGuardar }, ask: false);

        // ══════════ nº 6: REORDENAR NO MANDA LA LISTA AL PRINCIPIO ══════════
        // «Cuando muevo el archivo, por un momento me lleva a la parte superior de la
        // lista y después vuelve a donde estaba: que no haga eso.»
        AddNewList(Path.Combine(raiz, "destinoScroll"));
        var listaScroll = _activeList;
        var origenScroll = Path.Combine(raiz, "scroll");
        Directory.CreateDirectory(origenScroll);
        var muchos = new List<string>();
        for (var i = 1; i <= 60; i++)
        {
            var ruta = Path.Combine(origenScroll, $"s{i:00}.bin");
            File.WriteAllBytes(ruta, new byte[1024]);
            muchos.Add(ruta);
        }
        WaitForQueueTask(AddPathsAsync(muchos, askDestination: false));
        Pump(200);
        if (_list.Items.Count > 30)
        {
            ScrollToRow(25);
            Pump(120);
            var arribaAntes = CurrentTopIndex();
            // Se marca una fila que se vea y se mueve una posición hacia abajo.
            var fila = Math.Min(arribaAntes + 2, _list.Items.Count - 2);
            _list.SelectedIndices.Clear();
            SelectRow(_list.Items[fila]);
            MoveSelected(1);
            Pump(200);
            var arribaDespues = CurrentTopIndex();
            report.Add($"scroll_al_mover={arribaAntes}->{arribaDespues}");
            Check(arribaAntes > 0, "no se pudo desplazar la lista para la prueba del salto");
            Check(Math.Abs(arribaDespues - arribaAntes) <= 2,
                $"mover un archivo mandó la lista de la fila {arribaAntes} a la {arribaDespues}");
        }
        if (listaScroll is not null) DeleteLists(new[] { listaScroll }, ask: false);
        Pump(150);
    }

    /// <summary>
    /// PRUEBA DE CANCELACIÓN (--self-test-cancelar). Con cada motor copia 3000 archivos
    /// (750 MiB) y detiene la copia cuando ya hay varios terminados pero no todos. Exige que
    /// la copia se pare, que no queden todos copiados, que los pendientes no figuren como
    /// terminados y que, después, XoPy siga copiando con ese mismo motor. Muchos archivos
    /// pequeños hacen que la parada caiga a mitad con cualquier motor, también con Robocopy,
    /// que es demasiado rápido para una sola copia grande.
    /// </summary>
    /// <summary>
    /// Archivos «.bin» de una carpeta, recursivo, IGNORANDO lo que no se puede leer en ese instante.
    /// Robocopy crea y quita carpetas temporales («.xopy-rc-…») mientras se copia; contar con
    /// Directory.GetFiles(…, AllDirectories) lanzaba «acceso denegado» y tiraba la prueba entera.
    /// </summary>
    private static string[] ArchivosBinVisibles(string carpeta)
    {
        if (!Directory.Exists(carpeta)) return Array.Empty<string>();
        return new DirectoryInfo(carpeta)
            .EnumerateFiles("*.bin", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Select(f => f.FullName)
            .ToArray();
    }

    private bool RunCancelSelfTest(string reportPath)
    {
        var report = new List<string>();
        var ok = true;
        var folder = Path.Combine(Path.GetTempPath(), "xopy-cancelar");
        const int archivos = 3000;
        const int tamanoArchivo = 256 * 1024;

        void Check(bool condition, string error)
        {
            if (condition) return;
            report.Add("error=" + error);
            ok = false;
        }

        void Pump(int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < until) { Application.DoEvents(); Thread.Sleep(5); }
        }

        bool WaitUntil(Func<bool> condition, int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < until)
            {
                if (condition()) return true;
                Application.DoEvents();
                Thread.Sleep(5);
            }
            return condition();
        }

        try
        {
            if (Directory.Exists(folder)) { try { Directory.Delete(folder, true); } catch { } }
            var origen = Path.Combine(folder, "origen");
            var destino = Path.Combine(folder, "destino");
            Directory.CreateDirectory(origen);
            Directory.CreateDirectory(destino);
            var bloque = new byte[tamanoArchivo];
            for (var i = 1; i <= archivos; i++) File.WriteAllBytes(Path.Combine(origen, $"f{i:D4}.bin"), bloque);
            report.Add($"archivos_origen={Directory.GetFiles(origen, "*.bin").Length}");

            foreach (var kind in new[] { CopyEngineKind.Native, CopyEngineKind.Managed, CopyEngineKind.Robocopy })
            {
                var nombre = kind.ToString();
                var destinoMotor = Path.Combine(destino, nombre);
                Directory.CreateDirectory(destinoMotor);
                // Con límite de velocidad los motores propios tienen tiempo de sobra para
                // pararse a mitad; Robocopy no admite límite y se detiene por número de archivos.
                _settings.SpeedLimitMiB = kind == CopyEngineKind.Robocopy ? 0 : 24;
                _engineOverride = kind;

                var lista = new TransferList { Name = "Cancelar " + nombre, Destination = destinoMotor };
                _lists.Add(lista);
                SwitchToList(lista);
                _destination.Text = destinoMotor;
                WaitForQueueTask(AddPathsAsync(new[] { origen }, askDestination: false));

                var motor = EngineOf(lista);
                StartTransfer(OperationType.Copy);
                var arranco = WaitUntil(() => motor.IsRunning, 15000);
                Check(arranco, $"{nombre}: la copia no arrancó");

                // Se detiene cuando ya hay algo copiado, pero no todo.
                var aMitad = WaitUntil(() =>
                {
                    var hechos = ArchivosBinVisibles(destinoMotor).Length;
                    return hechos >= 20 && hechos < archivos;
                }, 60000);
                Check(aMitad, $"{nombre}: no se llegó a copiar a mitad antes de detenerla");

                SwitchToList(lista);
                var paroPedida = Environment.TickCount64;
                StopTransfer();
                var paro = WaitUntil(() => !motor.IsRunning, 20000);
                var segundos = (Environment.TickCount64 - paroPedida) / 1000.0;
                Pump(300);
                Check(paro, $"{nombre}: la copia no se detuvo en 20 s");

                var copiados = ArchivosBinVisibles(destinoMotor).Length;
                var pendientes = lista.Items.Count(item => item.Kind == ItemKind.File && item.State != ItemState.Completed);
                report.Add($"{nombre}: parada_s={segundos:0.0},copiados_al_parar={copiados},pendientes={pendientes}");
                Check(copiados < archivos, $"{nombre}: se copiaron todos los archivos antes de poder detenerla (no se probó la cancelación)");
                Check(pendientes > 0, $"{nombre}: ningún archivo quedó pendiente tras detener la copia");

                // XoPy sigue vivo y el mismo motor copia de nuevo un archivo pequeño.
                var pequeno = Path.Combine(folder, $"{nombre.ToLowerInvariant()}.txt");
                File.WriteAllText(pequeno, "xopy");
                var destinoTras = Path.Combine(destino, nombre + "-tras");
                Directory.CreateDirectory(destinoTras);
                var listaTras = new TransferList { Name = "Tras " + nombre, Destination = destinoTras };
                _lists.Add(listaTras);
                SwitchToList(listaTras);
                _destination.Text = destinoTras;
                WaitForQueueTask(AddPathsAsync(new[] { pequeno }, askDestination: false));
                StartTransfer(OperationType.Copy);
                var copio = WaitUntil(() => File.Exists(Path.Combine(destinoTras, $"{nombre.ToLowerInvariant()}.txt")), 60000);
                Check(copio, $"{nombre}: tras cancelar, el mismo motor ya no copia");
                WaitForEngineIdle(60000);
                Pump(300);
            }

            // DETENER UN ARCHIVO GRANDE: lo que más se notaba («tarda en detenerse»). Con
            // un archivo de 1 GiB, sin freno, la parada tiene que notarse al momento.
            foreach (var kind in new[] { CopyEngineKind.Native, CopyEngineKind.Managed })
            {
                var nombre = kind.ToString();
                var origenGrande = Path.Combine(folder, "grande-" + nombre);
                var destinoGrande = Path.Combine(folder, "destino-grande-" + nombre);
                Directory.CreateDirectory(origenGrande);
                Directory.CreateDirectory(destinoGrande);
                var archivoGrande = Path.Combine(origenGrande, "grande.bin");
                using (var fs = new FileStream(archivoGrande, FileMode.Create, FileAccess.Write))
                {
                    fs.SetLength(1024L * 1024 * 1024);
                }
                _settings.SpeedLimitMiB = 0;
                _engineOverride = kind;
                var listaGrande = new TransferList { Name = "Grande " + nombre, Destination = destinoGrande };
                _lists.Add(listaGrande);
                SwitchToList(listaGrande);
                _destination.Text = destinoGrande;
                WaitForQueueTask(AddPathsAsync(new[] { archivoGrande }, askDestination: false));
                var motorGrande = EngineOf(listaGrande);
                StartTransfer(OperationType.Copy);
                WaitUntil(() => motorGrande.IsRunning, 15000);
                var conAvance = WaitUntil(() => motorGrande.DoneBytes >= 128L * 1024 * 1024, 90000);
                Check(conAvance, $"{nombre}: el archivo grande no llegó a 128 MiB copiados");
                SwitchToList(listaGrande);
                var pedida = Environment.TickCount64;
                StopTransfer();
                var parado = WaitUntil(() => !motorGrande.IsRunning, 20000);
                var ms = Environment.TickCount64 - pedida;
                report.Add($"grande_{nombre.ToLowerInvariant()}_parada_ms={ms}");
                Check(parado, $"{nombre}: el archivo grande no se detuvo en 20 s");
                Check(ms <= 5000, $"{nombre}: detener un archivo de 1 GiB tardó {ms} ms (máximo 5000)");
                WaitForEngineIdle(60000);
                Pump(300);
            }
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }
        finally
        {
            _engineOverride = null;
            _settings.SpeedLimitMiB = 0;
        }

        report.Add("resultado=" + (ok ? "OK" : "FALLO"));
        try { File.WriteAllLines(reportPath, report); } catch { }
        return ok;
    }

    /// <summary>
    /// PRUEBA DE COLA VIVA (--self-test-cola-viva). Diez archivos de 1 MiB se copian en serie
    /// a 1 MiB/s. Cuando ya han empezado, llega un archivo pequeño y se pone AL PRINCIPIO de la
    /// lista. Debe copiarse el primero de los pendientes: si espera a la tanda siguiente, al
    /// terminarse él casi todos los grandes ya estarán copiados (y la prueba falla).
    /// </summary>
    private bool RunQueueOrderSelfTest(string reportPath)
    {
        var report = new List<string>();
        var ok = true;
        var folder = Path.Combine(Path.GetTempPath(), "xopy-cola-viva");
        var multiAntes = _settings.MultiThreadCopy;
        var autoAntes = _settings.MultiThreadAuto;
        _settings.MultiThreadAuto = false;   // la prueba fija el número a mano
        var limiteAntes = _settings.SpeedLimitMiB;
        List<string>? extrasAntes = null;

        void Check(bool condition, string error)
        {
            if (condition) return;
            report.Add("error=" + error);
            ok = false;
        }

        void Pump(int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < until) { Application.DoEvents(); Thread.Sleep(5); }
        }

        bool WaitUntil(Func<bool> condition, int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < until)
            {
                if (condition()) return true;
                Application.DoEvents();
                Thread.Sleep(5);
            }
            return condition();
        }

        try
        {
            if (Directory.Exists(folder)) { try { Directory.Delete(folder, true); } catch { } }
            var origen = Path.Combine(folder, "lista");
            var nuevo = Path.Combine(folder, "nuevo");
            var destino = Path.Combine(folder, "destino");
            Directory.CreateDirectory(origen);
            Directory.CreateDirectory(nuevo);
            Directory.CreateDirectory(destino);
            var mega = new byte[1024 * 1024];
            for (var i = 1; i <= 10; i++) File.WriteAllBytes(Path.Combine(origen, $"a{i:00}.bin"), mega);
            var zzPath = Path.Combine(nuevo, "zz-prioritario.bin");
            File.WriteAllBytes(zzPath, new byte[256 * 1024]);

            // Una a una y a 1 MiB/s: así la tanda dura ~10 s y hay tiempo de colar algo en medio.
            _settings.MultiThreadCopy = false;
            _settings.SpeedLimitMiB = 1;

            var lista = new TransferList { Name = "ColaViva", Destination = destino };
            _lists.Add(lista);
            SwitchToList(lista);
            _destination.Text = destino;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origen, "*.bin"), lista, askDestination: false));

            var motor = EngineOf(lista);
            StartTransfer(OperationType.Copy);
            WaitUntil(() => motor.IsRunning, 15000);
            WaitUntil(() => motor.DoneBytes >= 1024 * 1024, 30000);

            // Llega el archivo nuevo mientras la lista copia, y se pone AL PRINCIPIO.
            var antes = IdsOf(lista);
            WaitForQueueTask(AddPathsAsync(new[] { zzPath }, lista, askDestination: false));
            var zz = lista.Items.FirstOrDefault(item => item.Kind == ItemKind.File
                                                        && string.Equals(item.SourcePath, zzPath, StringComparison.OrdinalIgnoreCase));
            Check(zz is not null, "el archivo nuevo no llegó a la lista");
            if (zz is not null)
            {
                // Ancla: el primer pendiente EN ORDEN VISUAL, que es el que el motor copia a continuación.
                var primeroId = VisualOrderOf(lista).First(id => lista.Items.Any(item =>
                    item.Id == id && item != zz && item.Kind == ItemKind.File && item.State == ItemState.Pending));
                MoveBlockBefore(zz, primeroId);
                var entro = QueueIntoRunningList(lista, antes, OperationType.Copy);
                report.Add($"entro_en_cola_viva={entro}");
                Check(entro, "el archivo nuevo no entró en la cola viva de la lista que copia");

                WaitUntil(() => zz.State == ItemState.Completed, 60000);
                var hechosAntes = lista.Items.Count(item => item.Kind == ItemKind.File
                                                            && item.SourcePath.StartsWith(origen, StringComparison.OrdinalIgnoreCase)
                                                            && item.State == ItemState.Completed);
                report.Add($"grandes_copiados_cuando_termina_el_nuevo={hechosAntes} de 10");
                Check(zz.State == ItemState.Completed, "el archivo nuevo no se copió");
                Check(hechosAntes <= 4,
                    $"el archivo puesto al principio esperó: cuando acabó ya estaban copiados {hechosAntes} de 10 de la tanda anterior");
            }

            WaitUntil(() => Directory.GetFiles(destino, "*.bin").Length >= 11, 120000);
            WaitForEngineIdle(60000);
            Pump(300);
            var copiados = Directory.GetFiles(destino, "*.bin").Length;
            report.Add($"copiados={copiados} de 11");
            Check(copiados == 11, $"no llegaron los 11 archivos al destino ({copiados} de 11)");

            // ESCENARIO B: un archivo se COPIA a dos destinos y, mientras copia, se CORTA en la misma
            // lista. El corte debe esperar a sus copias, quitar el origen y NO duplicar nada.
            var destino2 = Path.Combine(folder, "destino2");
            Directory.CreateDirectory(destino2);
            var doble = Path.Combine(folder, "doble");
            Directory.CreateDirectory(doble);
            var x = Path.Combine(doble, "x-doble.bin");
            File.WriteAllBytes(x, new byte[512 * 1024]);
            File.WriteAllBytes(Path.Combine(doble, "relleno.bin"), new byte[4 * 1024 * 1024]);
            extrasAntes = _settings.ExtraDestinations.ToList();
            _settings.ExtraDestinations = new List<string> { destino2 };
            _settings.SpeedLimitMiB = 1;
            var lista2 = new TransferList { Name = "Doble", Destination = destino };
            _lists.Add(lista2);
            SwitchToList(lista2);
            _destination.Text = destino;
            WaitForQueueTask(AddPathsAsync(new[] { x, Path.Combine(doble, "relleno.bin") }, lista2, askDestination: false));
            var motor2 = EngineOf(lista2);
            StartTransfer(OperationType.Copy);
            WaitUntil(() => motor2.IsRunning, 15000);
            var antes2 = IdsOf(lista2);
            WaitForQueueTask(AddPathsAsync(new[] { x }, lista2, askDestination: false, coexistWithCopies: true));
            var corte = lista2.Items.Where(item => item.Kind == ItemKind.File
                                                  && string.Equals(item.SourcePath, x, StringComparison.OrdinalIgnoreCase)
                                                  && !antes2.Contains(item.Id)).ToList();
            report.Add($"corte_entradas_nuevas={corte.Count}");
            Check(corte.Count == 1, $"el corte del archivo que se copia no entró en la lista ({corte.Count})");
            QueueIntoRunningList(lista2, antes2, OperationType.Move);
            _settings.SpeedLimitMiB = 0;
            WaitUntil(() => !File.Exists(x) && motor2.IsRunning == false, 120000);
            WaitForEngineIdle(60000);
            Pump(300);
            var en1 = File.Exists(Path.Combine(destino, "x-doble.bin"));
            var en2 = File.Exists(Path.Combine(destino2, "x-doble.bin"));
            var duplicados = Directory.GetFiles(destino, "x-doble*").Length - (en1 ? 1 : 0)
                             + Directory.GetFiles(destino2, "x-doble*").Length - (en2 ? 1 : 0);
            report.Add($"doble_destino1={en1},destino2={en2},duplicados={duplicados},origen_queda={File.Exists(x)}");
            Check(en1 && en2, "el archivo no llegó a los dos destinos");
            Check(duplicados == 0, $"aparecieron {duplicados} copias duplicadas («(1)»)");
            Check(!File.Exists(x), "el corte no quitó el origen tras copiar a los dos destinos");
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }
        finally
        {
            if (extrasAntes is not null) _settings.ExtraDestinations = extrasAntes;
            _settings.MultiThreadCopy = multiAntes;
            _settings.MultiThreadAuto = autoAntes;
            _settings.SpeedLimitMiB = limiteAntes;
            report.Add("resultado=" + (ok ? "OK" : "FALLO"));
            try { File.WriteAllLines(reportPath, report); } catch { }
        }
        return ok;
    }

    /// <summary>
    /// PRUEBA DE OPERACIÓN MIXTA (--self-test-mixta). Copia 120 archivos y, con la copia en
    /// marcha, pega 3 archivos «cortados» en la MISMA lista (igual que el cuadro de «esta
    /// lista»). Al terminar, los cortados deben haberse movido y los copiados solo copiado.
    /// </summary>
    /// <summary>
    /// PRUEBA DE DESPLIEGUE (--self-test-desplegar). Una lista con 2.000 carpetas de 10 archivos
    /// (22.000 filas). Pliega y despliega una carpeta por el camino parcial y comprueba que la lista
    /// queda IGUAL que con una reconstrucción completa; mide ambos tiempos.
    /// </summary>
    private bool RunExpandSelfTest(string reportPath)
    {
        var report = new List<string>();
        var ok = true;

        void Check(bool condition, string error)
        {
            if (condition) return;
            report.Add("error=" + error);
            ok = false;
        }

        List<string> Snapshot()
        {
            var rows = new List<string>(_list.Items.Count);
            foreach (ListViewItem row in _vrows)
            {
                var id = (row.Tag as TransferItem)?.Id.ToString("N") ?? "-";
                var expanded = _planOf.TryGetValue(row, out var entry) && entry.Expanded;
                rows.Add(id + "|" + row.Text + "|" + expanded);
            }
            return rows;
        }

        var listaAntes = _activeList;
        TransferList? lista = null;
        try
        {
            lista = NewSideList(string.Empty);
            SwitchToList(lista);
            for (var f = 0; f < 2000; f++)
            {
                var carpeta = new TransferItem
                {
                    Kind = ItemKind.Folder,
                    Name = "Carpeta " + f,
                    RelativePath = "Carpeta " + f,
                    SourcePath = "C:\\prueba\\Carpeta " + f
                };
                lista.Items.Add(carpeta);
                for (var a = 0; a < 10; a++)
                {
                    lista.Items.Add(new TransferItem
                    {
                        Kind = ItemKind.File,
                        ParentId = carpeta.Id,
                        Name = "archivo" + a + ".bin",
                        RelativePath = carpeta.RelativePath + "\\archivo" + a + ".bin",
                        SourcePath = carpeta.SourcePath + "\\archivo" + a + ".bin",
                        SizeBytes = 1024,
                        Depth = 1
                    });
                }
            }

            var sw = Stopwatch.StartNew();
            RebuildRows();
            report.Add("reconstruccion_inicial_ms=" + sw.ElapsedMilliseconds);
            Check(_list.Items.Count > 0, "la lista de prueba salió vacía");

            var carpetaPrueba = lista.Items.First(item => item.Kind == ItemKind.Folder);
            var inPlaceAntes = _inPlaceUpdates;

            for (var vuelta = 1; vuelta <= 2; vuelta++)
            {
                var antes = Snapshot().Count;
                sw.Restart();
                ToggleExpand(carpetaPrueba);
                var msParcial = sw.ElapsedMilliseconds;
                var parcial = Snapshot();

                sw.Restart();
                RebuildRows();
                var msCompleta = sw.ElapsedMilliseconds;
                var completa = Snapshot();

                report.Add($"vuelta{vuelta}_parcial_ms={msParcial},completa_ms={msCompleta},filas={parcial.Count},motivo={(_patchNote.Length == 0 ? "-" : _patchNote)}");
                Check(parcial.Count != antes, "desplegar o plegar no cambió la lista (vuelta " + vuelta + ")");
                Check(parcial.SequenceEqual(completa),
                    "el despliegue parcial deja la lista distinta de la reconstrucción completa (vuelta " + vuelta + ")");
                Check(_list.Items.Count == _plan.Count, "lista de Windows y plan no coinciden (vuelta " + vuelta + ")");
            }

            var parches = _inPlaceUpdates - inPlaceAntes;
            report.Add("parches_parciales=" + parches + ",ultimo_motivo=" + (_patchNote.Length == 0 ? "-" : _patchNote));
            Check(parches >= 2, "el camino parcial no se usó (se reconstruyó todo)");
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }
        finally
        {
            try
            {
                if (lista is not null && _lists.Contains(lista)) DeleteList(lista, ask: false);
                if (listaAntes is not null && _lists.Contains(listaAntes)) SwitchToList(listaAntes);
            }
            catch { }
        }

        report.Add("resultado=" + (ok ? "OK" : "FALLO"));
        try { File.WriteAllLines(reportPath, report); } catch { }
        return ok;
    }

    private bool RunMixedSelfTest(string reportPath)
    {
        var report = new List<string>();
        var ok = true;
        var folder = Path.Combine(Path.GetTempPath(), "xopy-mixta");

        void Check(bool condition, string error)
        {
            if (condition) return;
            report.Add("error=" + error);
            ok = false;
        }

        void Pump(int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < until) { Application.DoEvents(); Thread.Sleep(5); }
        }

        bool WaitUntil(Func<bool> condition, int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < until)
            {
                if (condition()) return true;
                Application.DoEvents();
                Thread.Sleep(5);
            }
            return condition();
        }

        try
        {
            if (Directory.Exists(folder)) { try { Directory.Delete(folder, true); } catch { } }
            var origen = Path.Combine(folder, "copiar");
            var cortado = Path.Combine(folder, "cortar");
            var destino = Path.Combine(folder, "destino");
            Directory.CreateDirectory(origen);
            Directory.CreateDirectory(cortado);
            Directory.CreateDirectory(destino);
            var relleno = new byte[64 * 1024];
            for (var i = 1; i <= 120; i++) File.WriteAllBytes(Path.Combine(origen, $"c{i}.bin"), relleno);
            for (var i = 1; i <= 3; i++) File.WriteAllBytes(Path.Combine(cortado, $"m{i}.bin"), new byte[4096]);
            // Una CARPETA cortada con subcarpeta: todos sus archivos (en la raíz y dentro)
            // tienen que moverse, no copiarse, aunque la lista esté copiando.
            var arbol = Path.Combine(cortado, "arbol");
            Directory.CreateDirectory(Path.Combine(arbol, "sub"));
            for (var i = 1; i <= 2; i++) File.WriteAllBytes(Path.Combine(arbol, $"a{i}.bin"), new byte[4096]);
            for (var i = 1; i <= 2; i++) File.WriteAllBytes(Path.Combine(arbol, "sub", $"s{i}.bin"), new byte[4096]);

            var lista = new TransferList { Name = "Mixta", Destination = destino };
            _lists.Add(lista);
            SwitchToList(lista);
            _destination.Text = destino;
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(origen, "*.bin"), askDestination: false));

            // Velocidad limitada para que la copia dure lo bastante como para pegar encima.
            _settings.SpeedLimitMiB = 2;
            var motor = EngineOf(lista);
            StartTransfer(OperationType.Copy);
            WaitUntil(() => motor.IsRunning, 15000);

            // Lo cortado entra en la lista que está copiando: se marca con SU operación y la
            // tanda que sigue vuelve a la de la lista (copiar), igual que en el pegado real.
            var antes = IdsOf(lista);
            var cortados = Directory.GetFiles(cortado, "*.bin").Append(arbol).ToArray();
            WaitForQueueTask(AddPathsAsync(cortados, lista, askDestination: false));
            MarkAddedItems(lista, antes, OperationType.Move);
            SetFollowUp(lista, BatchOperationOf(lista));
            _settings.SpeedLimitMiB = 0;

            var marcados = lista.Items.Count(item => item.Kind == ItemKind.File && item.RequestedOperation == OperationType.Move);
            report.Add($"cortados_en_lista={marcados}");
            Check(marcados == 7, $"los cortados no se marcaron como mover ({marcados} de 7: 3 sueltos y 4 de la carpeta)");

            WaitUntil(() => ArchivosBinVisibles(destino).Length >= 127, 240000);
            WaitForEngineIdle(60000);
            Pump(500);

            var copiados = Directory.GetFiles(destino, "c*.bin").Length;
            var movidos = Directory.GetFiles(destino, "m*.bin").Length
                          + ArchivosBinVisibles(Path.Combine(destino, "arbol")).Length;
            var cortadoRestante = ArchivosBinVisibles(cortado).Length;
            var origenRestante = Directory.GetFiles(origen, "*.bin").Length;
            report.Add($"copiados={copiados},movidos={movidos},cortado_restante={cortadoRestante},origen_restante={origenRestante}");
            Check(copiados == 120, $"no se copiaron los 120 archivos de la lista ({copiados})");
            Check(movidos == 7, $"los archivos cortados no llegaron al destino ({movidos} de 7, incluida la carpeta)");
            Check(cortadoRestante == 0, "el archivo cortado sigue en su origen: se copió en vez de moverse");
            Check(origenRestante == 120, "un archivo que solo se copiaba perdió su original");

            var operacionCopia = lista.Items.Where(item => item.Kind == ItemKind.File
                && item.SourcePath.StartsWith(origen, StringComparison.OrdinalIgnoreCase))
                .All(item => item.Operation == OperationType.Copy);
            var operacionMover = lista.Items.Where(item => item.Kind == ItemKind.File
                && item.SourcePath.StartsWith(cortado, StringComparison.OrdinalIgnoreCase))
                .All(item => item.Operation == OperationType.Move);
            report.Add($"operaciones_copia={operacionCopia},operaciones_mover={operacionMover}");
            Check(operacionCopia, "algún archivo copiado quedó con operación de mover");
            Check(operacionMover, "algún archivo cortado quedó con operación de copiar");
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }
        finally
        {
            _settings.SpeedLimitMiB = 0;
        }

        report.Add("resultado=" + (ok ? "OK" : "FALLO"));
        try { File.WriteAllLines(reportPath, report); } catch { }
        return ok;
    }

    /// <summary>
    /// Reproduce el fallo de la captura 15: copiar una carpeta, volver a pulsar Copiar con la
    /// misma lista, mover y reintentar. Antes todo acababa en «Error» al 0 % porque se
    /// reprocesaban elementos ya completados cuyo origen ya no existía.
    /// </summary>
    private bool RunRepeatSelfTest(string reportPath)
    {
        var report = new List<string>();
        var ok = true;
        var folder = Path.Combine(Path.GetTempPath(), "xopy-repeat");
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            var source = Path.Combine(folder, "origen");
            Directory.CreateDirectory(source);
            for (var i = 1; i <= 4; i++)
                File.WriteAllBytes(Path.Combine(source, $"r{i}.bin"), new byte[i * 4096]);

            EnsureDefaultList();
            _archiveWhenFinished = false;
            _windowFollowsCopies = false;   // aquí se repite Copiar sobre la MISMA lista
            var dest1 = Path.Combine(folder, "destinoA");
            _settings.Destination = dest1;
            _destination.Text = dest1;
            // Archivos sueltos: es lo que hace el usuario al arrastrarlos, y evita depender
            // de que el escaneo de una carpeta haya terminado en este contexto sin ventana.
            var files = Directory.GetFiles(source, "*.bin");
            WaitForQueueTask(AddPathsAsync(files, askDestination: false));

            StartTransfer(OperationType.Copy);
            WaitForEngineIdle(60000);
            report.Add($"añadidos={_items.Count(item => item.Kind == ItemKind.File)},destino={_destination.Text},motor={AnyEngineRunning}");
            var firstCompleted = _items.Count(item => item.Kind == ItemKind.File && item.State == ItemState.Completed);
            var firstFailed = _items.Count(item => item.State == ItemState.Failed);
            report.Add($"copia1_completados={firstCompleted},fallidos={firstFailed},motor={AnyEngineRunning}");
            if (firstCompleted != 4 || firstFailed != 0) { report.Add("error=la primera copia no completo los 4 archivos"); ok = false; }

            // ── Segunda pulsación de Copiar con la MISMA lista: no debe marcar nada como Error ──
            // Sin tocar la lista: se vuelve a pulsar Copiar tal cual.
            StartTransfer(OperationType.Copy);
            WaitForEngineIdle(60000);
            var secondFailed = _items.Count(item => item.State == ItemState.Failed);
            report.Add($"copia2_fallidos={secondFailed},estado={_statusLabel.Text}");
            if (secondFailed != 0) { report.Add("error=la segunda copia marco archivos como Error"); ok = false; }

            // ── Mover a otro destino y reintentar: los orígenes ya no existen ──
            // Se marca lo demás como pendiente para que el botón Mover tenga trabajo: una
            // lista entera «Completed» ya no se reintenta (eso es lo que causaba los falsos
            // «Error al 0 %»). Aquí se prueba el camino normal del usuario.
            foreach (var item in _items.Where(i => i.Kind == ItemKind.File)) item.State = ItemState.Pending;
            var dest2 = Path.Combine(folder, "destinoB");
            _settings.Destination = dest2;
            _destination.Text = dest2;
            StartTransfer(OperationType.Move);
            WaitForEngineIdle(60000);
            var movedFiles = Directory.Exists(dest2) ? ArchivosBinVisibles(dest2).Length : 0;
            report.Add($"movidos={movedFiles}");
            if (movedFiles != 4) { report.Add("error=el movimiento no llevo los 4 archivos"); ok = false; }

            // La lista conserva ítems completados: un tercer intento no debe convertirlos en Error.
            StartTransfer(OperationType.Copy);
            WaitForEngineIdle(60000);
            var thirdFailed = _items.Count(item => item.State == ItemState.Failed);
            var thirdCompleted = _items.Count(item => item.Kind == ItemKind.File && item.State == ItemState.Completed);
            report.Add($"reintento_tras_mover_fallidos={thirdFailed},completados={thirdCompleted}");
            if (thirdFailed != 0) { report.Add("error=reintentar tras mover marco Error"); ok = false; }

            // Los orígenes del primer destino siguen intactos (la copia no borra nada).
            var origenIntacto = File.Exists(Path.Combine(dest1, "r1.bin"));
            report.Add("destinoA_intacto=" + origenIntacto);
            if (!origenIntacto) { report.Add("error=el primer destino perdio archivos"); ok = false; }

            // ── Borrar el destino y volver a copiar: NO debe decir «ya está copiado» ──
            // Es el caso que reportó el usuario: copiaba, borraba el archivo del destino y
            // al pulsar Copiar otra vez XoPy contestaba «Todo lo seleccionado ya está copiado».
            // Los originales se MOVIERON en el paso anterior, así que para esta prueba hacen
            // falta archivos nuevos y una lista limpia (si no, lo único que se comprobaría es
            // que un origen inexistente no se copia, que ya se comprueba más arriba).
            var source2 = Path.Combine(folder, "origen2");
            Directory.CreateDirectory(source2);
            for (var i = 1; i <= 4; i++)
                File.WriteAllBytes(Path.Combine(source2, $"c{i}.bin"), new byte[i * 4096]);

            var dest3 = Path.Combine(folder, "destinoC");
            _settings.Destination = dest3;
            _destination.Text = dest3;
            ClearList();
            WaitForQueueTask(AddPathsAsync(Directory.GetFiles(source2, "*.bin"), askDestination: false));
            StartTransfer(OperationType.Copy);
            WaitForEngineIdle(60000);
            var copiadosC = Directory.Exists(dest3) ? ArchivosBinVisibles(dest3).Length : 0;
            report.Add("copia_destino_nuevo=" + copiadosC);
            if (copiadosC != 4) { report.Add("error=no se copio al destino nuevo"); ok = false; }

            // Ahora se BORRA del destino y se vuelve a pulsar Copiar: debe copiarlo de nuevo.
            foreach (var file in ArchivosBinVisibles(dest3))
                File.Delete(file);
            report.Add("borrados_del_destino=" + (ArchivosBinVisibles(dest3).Length == 0));
            StartTransfer(OperationType.Copy);
            WaitForEngineIdle(60000);
            var recopiados = Directory.Exists(dest3) ? ArchivosBinVisibles(dest3).Length : 0;
            var estadoRecopia = _statusLabel.Text;
            report.Add($"recopiados_tras_borrar={recopiados},estado={estadoRecopia}");
            if (recopiados != 4)
            {
                report.Add("error=tras borrar el destino no se volvio a copiar (decia «ya esta copiado»)");
                ok = false;
            }
            if (estadoRecopia.Contains("ya está copiado", StringComparison.OrdinalIgnoreCase) ||
                estadoRecopia.Contains("ya esta copiado", StringComparison.OrdinalIgnoreCase))
            {
                report.Add("error=aparecio el mensaje «ya esta copiado» con el destino vacio");
                ok = false;
            }

            // ── Cortar y pegar (mover) leyendo el efecto del portapapeles ──
            // Se simula el caso «cortar» que no hacía nada: el tipo de operación debe
            // resolverse a partir de la instantánea tomada al interceptar el pegado.
            var cutSource = Path.Combine(folder, "cortar");
            Directory.CreateDirectory(cutSource);
            File.WriteAllBytes(Path.Combine(cutSource, "cortado.bin"), new byte[8192]);
            var cutDest = Path.Combine(folder, "pegado");
            Directory.CreateDirectory(cutDest);
            try
            {
                // Hay que poner los archivos Y el efecto en el MISMO objeto: SetFileDropList
                // reemplaza todo el portapapeles y borraría el «Preferred DropEffect» (por eso
                // la prueba anterior decía que no se detectaba el corte).
                var drop = new System.Collections.Specialized.StringCollection();
                drop.Add(Path.Combine(cutSource, "cortado.bin"));
                var cutData = new DataObject();
                cutData.SetFileDropList(drop);
                cutData.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(2)));
                Clipboard.SetDataObject(cutData, true);
                var esCorte = ShellPasteHook.ClipboardIsCut();
                report.Add("portapapeles_detecta_corte=" + esCorte);
                if (!esCorte) { report.Add("error=no se detecta el efecto cortar del portapapeles"); ok = false; }
            }
            catch (Exception ex)
            {
                report.Add("aviso_portapapeles=" + ex.GetType().Name);
            }
        }
        catch (Exception ex)
        {
            report.Add("excepcion=" + ex.GetType().Name + ": " + ex.Message);
            ok = false;
        }

        report.Add(ok ? "resultado=OK" : "resultado=FALLO");
        try { File.WriteAllLines(reportPath, report); } catch { }
        return ok;
    }

    /// <summary>
    /// Espera a una tarea de la lista SIN congelar la ventana. Añadir una carpeta lanza un
    /// escaneo en segundo plano que, al terminar, necesita volver al hilo de la interfaz;
    /// si aquí se bloquease ese hilo con GetResult(), el escaneo no podría continuar nunca
    /// y la prueba se quedaba colgada hasta que el CI la mataba (sin dejar informe).
    /// </summary>
    private static void WaitForQueueTask(Task task, int milliseconds = 20000)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (!task.IsCompleted && Environment.TickCount64 < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        if (!task.IsCompleted) throw new TimeoutException("El análisis de la lista no terminó a tiempo.");
        task.GetAwaiter().GetResult();
    }

    /// <summary>Espera a que el motor termine (o al tiempo límite) sin bloquear el bombeo de mensajes.</summary>
    private void WaitForEngineIdle(int milliseconds)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (AnyEngineRunning && Environment.TickCount64 < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(25);
        }
    }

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
        try { Directory.CreateDirectory(Path.GetDirectoryName(target) ?? "."); } catch { }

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
                    catch { }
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
            try { File.WriteAllText(target + ".error.txt", ex.ToString()); } catch { }
            Program.Log("MF16. No se pudo capturar: " + ex.Message);
        }

        // La imagen ya está escrita: quien llama decide cuándo cerrar (OnShown).
        try { _timer.Stop(); } catch { }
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
                try { File.WriteAllText(target + ".error.txt", "No se encontró el botón"); } catch { }
                return;
            }
            try { button.PerformClick(); }
            catch (Exception ex) { try { File.WriteAllText(target + ".error.txt", ex.ToString()); } catch { } }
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
        catch { }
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
        try { TopMost = _settings.AlwaysOnTop; } catch { }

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
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => OnEngineFinished(engine)));
            }
            catch { }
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
            if (_startupRequest.EnAutopruebas) AplicarExplorador();
            else Task.Run(AplicarExplorador);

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
                    catch { }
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
                try { SaveSettingsFile(); } catch { }
                try { File.Delete(HookGuardPath); } catch { }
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
        try { if (File.Exists(HookGuardPath)) File.Delete(HookGuardPath); } catch { }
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
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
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
                    catch { }
                }
                Retry();
                return;
            }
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
        _tray.DoubleClick += (_, _) => RestoreWindow();
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreWindow();
        };
        Ui.StyleMenu(_trayMenu, _palette);
        var pauseItem = new ToolStripMenuItem("Pausar");
        pauseItem.Click += (_, _) => TogglePause();
        _trayPauseItem = pauseItem;
        _trayMenu.Items.Add("Abrir XoPy", null, (_, _) => RestoreWindow());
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
