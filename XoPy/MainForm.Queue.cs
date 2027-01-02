using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace XoPy;

public sealed partial class MainForm
{
    private readonly List<Task> _pendingScans = new();
    /// <summary>Preparaciones todavía no iniciadas, por lista; «Detener» también puede cancelarlas.</summary>
    private readonly Dictionary<Guid, CancellationTokenSource> _transferPreparations = new();

    /// <summary>
    /// Orden de la lista cuando todavía no hay ninguna lista de copia creada (arranque).
    /// En cuanto hay lista, el orden vive EN LA LISTA (TransferList.VisualOrder).
    /// </summary>
    private readonly List<Guid> _looseVisualOrder = new();

    /// <summary>
    /// EL ORDEN DE LA LISTA QUE SE ESTÁ VIENDO. Es el de la propia lista, no uno global:
    /// así cada lista de copia conserva su orden (a mano, por tamaño, por nombre…) aunque
    /// se pase a otra y se vuelva, y el motor copia SIEMPRE en el orden que se ve.
    /// </summary>
    private List<Guid> _visualOrder => _activeList is null
        ? _looseVisualOrder
        : OrdenDeVista(_activeList, _queueView);

    /// <summary>
    /// Orden de una vista de la lista. La COLA usa el orden de copia (VisualOrder). Las demás vistas
    /// tienen el suyo: empiezan en el orden natural de la carpeta y se reordenan por separado, sin que
    /// el orden de la cola cambie ni cambie el de las otras vistas.
    /// </summary>
    private static List<Guid> OrdenDeVista(TransferList list, QueueView view)
    {
        if (view == QueueView.Queued) return list.VisualOrder;
        if (list.ViewOrders.TryGetValue(view, out var orden)) return orden;
        orden = list.Items
            .OrderBy(item => item.SourcePath ?? string.Empty, Comparer<string>.Create(OrdenNatural.Comparar))
            .Select(item => item.Id)
            .ToList();
        list.ViewOrders[view] = orden;
        return orden;
    }

    /// <summary>El orden de una lista cualquiera (la activa si no se dice otra cosa).</summary>
    private List<Guid> VisualOrderOf(TransferList? list)
        => list is null ? _visualOrder : list.VisualOrder;

    // ---------------------------------------------------------------- cola

    private void AddFiles()
    {
        // Añadir con la copia en marcha está permitido: los nuevos se suman a la cola como
        // pendientes y se copian después; no se toca el archivo que se está escribiendo.
        // El cuadro se deja como «solo archivos» (AddItems lo abre en modo mixto y hay que
        // devolverlo a su sitio, porque es el MISMO cuadro).
        _openFiles.Title = "Añadir archivos";
        _openFiles.ValidateNames = true;
        _openFiles.CheckFileExists = true;
        _openFiles.CheckPathExists = true;
        if (_openFiles.ShowDialog(this) != DialogResult.OK) return;
        _ = AddPathsAsync(CleanPicked(_openFiles.FileNames));
    }

    private void AddFolder()
    {
        if (_pickFolder.ShowDialog(this) != DialogResult.OK) return;
        _ = AddPathsAsync(new[] { _pickFolder.SelectedPath });
    }

    /// <summary>
    /// AÑADIR, SIN PREGUNTAR SI ES ARCHIVO O CARPETA. Se abre el buscador PROPIO de XoPy,
    /// donde las carpetas y los archivos salen juntos en la misma lista y se marcan los
    /// que sean —uno, varios, mezclados— para añadirlos de una vez. El cuadro de Windows
    /// no permite eso (o archivos o carpetas, nunca las dos cosas), y era justo lo que el
    /// usuario pedía: UN botón que valga para lo que sea.
    /// </summary>
    private void AddItems()
    {
        var inicio = _activeList?.Destination;
        if (string.IsNullOrWhiteSpace(inicio) || !Directory.Exists(inicio)) inicio = _lastBrowsedFolder;
        List<string> paths;
        try
        {
            using var picker = new PickerDialog(_palette, inicio);
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            _lastBrowsedFolder = picker.CurrentFolder;
            paths = CleanPicked(picker.Picked);
        }
        catch (Exception ex)
        {
            // Red de seguridad: si por lo que sea el buscador propio no abre, se cae al
            // cuadro de Windows en lugar de dejar el botón sin hacer nada.
            FileLog.Write("No se pudo abrir el buscador propio: " + ex);
            AddFiles();
            return;
        }
        if (paths.Count == 0)
        {
            SetStatus("No se eligió nada.");
            return;
        }
        _ = AddPickedToActiveList(paths);
    }

    /// <summary>
    /// Añadir con la copia EN MARCHA: lo elegido se pregunta igual que al arrastrar (mismo destino
    /// u otro, y copiar o cortar) y entra en el motor con SU destino y SU acción. Así cada elemento
    /// puede llevar su destino aunque el resto de la lista vaya a otro.
    /// </summary>
    private async Task AddPickedToActiveList(List<string> paths)
    {
        var list = _activeList;
        if (list is null || !IsListRunning(list))
        {
            // Lista DETENIDA: ya tiene su destino, así que no se vuelve a preguntar la carpeta. Añadir
            // es pedir que se copie: lo cancelado vuelve a pendiente y la lista se reanuda sola.
            var detenida = list is not null && list.Detenida;
            await AddPathsAsync(paths, askDestination: !detenida);
            if (detenida && _activeList == list && !IsListRunning(list))
                ResumeStoppedList();
            return;
        }
        var plan = AskDropDestinationAndOperation(list, move: false);
        if (plan is null)
        {
            SetStatus("Cancelado: no se ha añadido nada.");
            return;
        }
        var target = plan.Value.Target;
        var before = IdsOf(target);
        var operation = plan.Value.Move ? OperationType.Move : OperationType.Copy;
        await AddPathsAsync(paths, target, askDestination: false, coexistWithCopies: plan.Value.Move, destinoNuevo: plan.Value.Destination);
        if (plan.Value.PerItem)
        {
            foreach (var nuevo in target.Items.Where(item => !before.Contains(item.Id)))
                nuevo.DestinationRoot = plan.Value.Destination;
        }
        var enCola = QueueIntoRunningList(target, before, operation);
        var verbo = operation == OperationType.Move ? "cortar" : "copiar";
        SetStatus(enCola
            ? $"Añadido a «{target.DisplayName}» para {verbo} en {plan.Value.Destination}. Se hace en el orden de la lista."
            : $"Añadido a «{target.DisplayName}» para {verbo} en {plan.Value.Destination} al terminar la tanda de ahora.");
    }

    /// <summary>
    /// Añade los orígenes de una lista guardada y devuelve a cada uno su carpeta propia (si la tenía).
    /// Va por posición: destinations[i] corresponde a sources[i]. Vacío o ausente = la de la lista.
    /// </summary>
    private async Task AddSnapshotSourcesAsync(IReadOnlyList<string> sources, IReadOnlyList<string> destinations)
    {
        await AddPathsAsync(sources, askDestination: false);
        var lista = _activeList;
        if (lista is null) return;
        for (var i = 0; i < sources.Count && i < destinations.Count; i++)
        {
            var propia = destinations[i];
            if (string.IsNullOrWhiteSpace(propia)) continue;
            var item = lista.Items.FirstOrDefault(candidate => candidate.ParentId is null
                && string.Equals(candidate.SourcePath, sources[i], StringComparison.OrdinalIgnoreCase));
            if (item is not null) item.DestinationRoot = propia;
        }
    }

    /// <summary>La última carpeta que se miró en el buscador de «Añadir».</summary>
    private string? _lastBrowsedFolder;

    /// <summary>
    /// Deja solo rutas que existan de verdad. Si el cuadro devuelve «C:\\fotos\\nombre que
    /// no existe» (el truco de entrar en una carpeta y pulsar Abrir), se queda con la
    /// CARPETA: es lo que el usuario estaba mirando.
    /// </summary>
    private static List<string> CleanPicked(IEnumerable<string> picked)
    {
        var result = new List<string>();
        foreach (var raw in picked)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var path = raw.Trim().Trim('"');
            try
            {
                if (File.Exists(path) || Directory.Exists(path)) { result.Add(path); continue; }
                var parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) result.Add(parent);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Menú de la flechita de «Añadir». Ya NO separa archivos de carpetas: el botón abre
    /// un buscador donde caben las dos cosas. Aquí solo quedan los caminos alternativos
    /// (pegar lo copiado y el cuadro de toda la vida de Windows, por si alguien lo echa
    /// de menos).
    /// </summary>
    private void FillAddMenu(ToolStripItemCollection items)
    {
        items.Clear();
        items.Add(MenuItem("Añadir archivos o carpetas…  (Ctrl+O)", (_, _) => AddItems()));
        items.Add(MenuItem("Pegar lo copiado  (Ctrl+V)", (_, _) => _ = PasteFromClipboardAsync(null)));
        items.Add(new ToolStripSeparator());
        items.Add(MenuItem("Cuadro de Windows: solo archivos…", (_, _) => AddFiles()));
        items.Add(MenuItem("Cuadro de Windows: solo una carpeta…  (Ctrl+Mayús+O)", (_, _) => AddFolder()));
    }

    /// <summary>
    /// TODAS LAS LISTAS DE COPIA, con su estado y su avance, para cambiar de una a otra de
    /// un vistazo. Ocupa el sitio del antiguo botón «Añadir archivos», que es justo lo que
    /// pidió el usuario.
    /// </summary>
    private void FillListsMenu(ToolStripItemCollection items)
    {
        items.Clear();
        foreach (var list in _lists)
        {
            var engine = EngineOf(list);
            var running = engine.IsRunning;
            // Igual que el panel TRABAJOS: una lista de relleno vacía no se enseña (salvo la que se mira).
            if (list.Placeholder && list.Items.Count == 0 && !running && !ReferenceEquals(list, _activeList)) continue;
            var stage = TransferList.StageText(list.Stage(running, engine.IsPaused));
            var files = list.Items.Count(item => item.Kind != ItemKind.Folder);
            var percent = ListPercent(list);
            var mark = ReferenceEquals(list, _activeList) ? "● " : "    ";
            var text = $"{mark}{list.DisplayName} · {stage} · {Format.Files(files)}";
            if (running || list.Queued) text += $" · {percent} %";
            var target = list;
            var entry = new ToolStripMenuItem(text) { Checked = ReferenceEquals(list, _activeList) };
            entry.Click += (_, _) => SwitchToList(target);
            items.Add(entry);
        }
        if (items.Count == 0) items.Add(new ToolStripMenuItem("(todavía no hay listas)") { Enabled = false });
        items.Add(new ToolStripSeparator());
        items.Add(MenuItem("Lista nueva", (_, _) => SwitchToList(NewSideList(_destination.Text))));
        // Guardar y volver a abrir una lista, también desde aquí: es donde el usuario está
        // mirando cuando se le ocurre que quiere conservarla para otro día.
        items.Add(MenuItem("Guardar esta lista…", (_, _) => SaveQueueFile()));
        items.Add(MenuItem("Abrir una lista guardada…", (_, _) => _ = LoadListFileAsync()));
    }

    /// <summary>Cuánto lleva copiado una lista, en tanto por ciento.</summary>
    private int ListPercent(TransferList list)
    {
        var engine = EngineOf(list);
        if (engine.IsRunning && engine.TotalBytes > 0)
            return (int)Math.Clamp(Math.Round(engine.DoneBytes * 100d / engine.TotalBytes), 0, 100);
        var files = list.Items.Where(item => item.Kind != ItemKind.Folder).ToList();
        if (files.Count == 0) return 0;
        var total = files.Sum(item => Math.Max(0, item.SizeBytes));
        if (total <= 0) return 0;
        var done = files.Sum(item => Math.Max(0, Math.Min(item.TransferredBytes, item.SizeBytes)));
        return (int)Math.Clamp(Math.Round(done * 100d / total), 0, 100);
    }

    /// <summary>Arrastre de archivos sobre la ventana: COPIAR por defecto; MOVER con Mayús (si el origen lo permite).</summary>
    private void FileDragEnter(object? sender, DragEventArgs e)
    {
        // REVISIÓN 3.1.4: el diagnóstico de entrada se escribe UNA vez por entrada (DragEnter), con volcado inmediato,
        // y no en cada movimiento del ratón. Dice si Windows entregó los datos y qué efecto admite el origen: si
        // «datos» sale nulo o sin archivos, el «prohibido» de Windows viene de ahí.
        var hasFiles = e.Data?.GetDataPresent(DataFormats.FileDrop) == true;
        FileLog.Ahora($"Arrastre: entra en la ventana (datos={(e.Data is null ? "nulos" : "ok")}, archivos={hasFiles}, " +
                      $"efecto_permitido={e.AllowedEffect}, elevada={ArrastreUipi.EsElevada()}).");
        DecidirEfecto(e, hasFiles);
    }

    private void DecidirEfecto(DragEventArgs e, bool hasFiles)
    {
        var shift = (e.KeyState & 0x04) != 0;
        e.Effect = !hasFiles ? DragDropEffects.None
            : shift && e.AllowedEffect.HasFlag(DragDropEffects.Move) ? DragDropEffects.Move
            : DragDropEffects.Copy;
    }

    /// <summary>
    /// El cursor sigue sobre la ventana: el efecto (copiar/mover/no) se vuelve a decidir en cada movimiento.
    /// Sin esto, el efecto del primer DragEnter podía quedarse fijo y Windows mostraba «no se puede soltar».
    /// </summary>
    private void FileDragOver(object? sender, DragEventArgs e) =>
        DecidirEfecto(e, e.Data?.GetDataPresent(DataFormats.FileDrop) == true);

    /// <summary>
    /// Conecta la entrega de archivos a todos los controles de la ventana. La lista (ListView) tiene su
    /// propio arrastre (reordenar y soltar archivos). Los demás reenvían al mismo sitio que el formulario.
    /// Se aplica también a los controles que se añadan después (ControlAdded).
    /// </summary>
    private readonly HashSet<Control> _dropWired = new();

    private void WireFileDropEverywhere(Control raiz)
    {
        void Wire(Control control)
        {
            // 3.1.5 (c): ningún control tiene destino OLE (taparía al canal clásico). Todos aceptan archivos por
            // WM_DROPFILES (b). La lista activa AllowDrop solo durante su arrastre interno (ListItemDrag).
            if (control is not ListView) control.AllowDrop = false;
            if (_dropWired.Add(control))
            {
                control.HandleCreated += (_, _) =>
                {
                    ArrastreClasico.Aceptar(control.Handle);
                    if (control is not ListView) { PermitDropsFromLowerIntegrity(control.Handle); ArrastreUipi.PermitirEnHiloActual(); }
                };
                control.ControlAdded += (_, e) => { if (e.Control is not null) Wire(e.Control); };
            }
            if (control.IsHandleCreated)
            {
                ArrastreClasico.Aceptar(control.Handle);
                if (control is not ListView) PermitDropsFromLowerIntegrity(control.Handle);
            }
            foreach (Control child in control.Controls) Wire(child);
        }
        Wire(raiz);
    }

    private void DropPaths(DragEventArgs e)
    {
        try
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0)
            {
                FileLog.Write("Arrastre: soltado sin archivos (se ignora).");
                return;
            }
            FileLog.Ahora($"Arrastre: {paths.Length} elemento(s) soltados, efecto {e.Effect}, listo={_uiReady}.");
            DropCore(paths, e.Effect == DragDropEffects.Move);
        }
        catch (Exception ex)
        {
            FileLog.Write("Arrastre: error al procesar lo soltado: " + ex);
            SetStatus("No se pudo añadir lo que soltaste: " + ex.Message);
        }
    }

    /// <summary>
    /// 3.1.5 (b): WM_DROPFILES del canal clásico (Explorador → XoPy elevado). Lee las rutas y las manda por la
    /// misma lógica que el arrastre OLE. Mayús pulsada = mover (como en el resto de la ventana).
    /// </summary>
    private void RecibirArrastreClasico(IntPtr hDrop)
    {
        try
        {
            var rutas = ArrastreClasico.LeerYCerrar(hDrop);
            if (rutas.Count == 0) return;
            var mover = (ModifierKeys & Keys.Shift) != 0;
            DropCore(rutas.ToArray(), mover);
        }
        catch (Exception ex)
        {
            FileLog.Write("Arrastre clásico: error al procesar lo soltado: " + ex);
            SetStatus("No se pudo añadir lo que soltaste: " + ex.Message);
        }
    }

    /// <summary>Lo común a los dos canales de arrastre: rutas de red, estado de arranque y cola.</summary>
    private void DropCore(string[] paths, bool move)
    {
        // Unidades asignadas (Z:…) → su ruta de red: el proceso elevado no siempre las ve.
        paths = paths.Select(RutasDeRed.ParaElevado).ToArray();
        if (!_uiReady)
        {
            // Soltar archivos durante el arranque hacía fallar la UI a medio construir.
            SetStatus(_arranqueFallido
                ? "XoPy no pudo preparar la ventana. Ciérrala y ábrela de nuevo."
                : "La ventana aún se está preparando. Suelta los archivos en un segundo.");
            return;
        }
        // Fire-and-forget con red de seguridad: un error aquí NO puede quedarse en silencio.
        _ = DropIntoCopierSeguro(paths, move);
    }

    private async Task DropIntoCopierSeguro(IReadOnlyList<string> paths, bool move)
    {
        try { await DropIntoCopier(paths, move); }
        catch (Exception ex)
        {
            FileLog.Write("Arrastre: DropIntoCopier falló: " + ex);
            SetStatus("No se pudo añadir lo que soltaste: " + ex.Message);
        }
    }

    /// <summary>
    /// ARRASTRAR ARCHIVOS AL COPIADOR. Se pregunta siempre lo mismo y con las CUATRO
    /// posibilidades que pidió el usuario:
    ///   1. a esta misma lista, al mismo destino que ya tiene;
    ///   2. a esta misma lista, cambiándole el destino (se elige carpeta);
    ///   3. a una lista NUEVA, eligiendo su destino;
    ///   4. a una lista NUEVA, con el mismo destino que la de ahora.
    /// Si todavía no hay nada en la lista ni destino, no hay nada que preguntar: los
    /// archivos entran y XoPy pide la carpeta una sola vez.
    /// </summary>
    /// <summary>
    /// ARRASTRAR SIN NINGUNA COPIA EN MARCHA. No hay nada que decidir sobre listas: se usa
    /// la que esté delante si está vacía (así no se amontonan listas en blanco, que era lo
    /// de la última captura) o se abre una nueva, y se pregunta lo único que importa: a
    /// qué carpeta va y si se copia, se mueve o se deja preparada.
    /// </summary>
    private async Task DropIntoFreshList(IReadOnlyList<string> paths, bool move = false)
    {
        var lista = _activeList is { } actual && actual.Items.Count == 0 && !IsListRunning(actual)
            ? actual
            : NewSideList(string.Empty);
        SwitchToList(lista);
        DropEmptyLists();

        // Primero la carpeta: es lo que el usuario tiene en la cabeza al soltar los archivos.
        var hayDestino = PromptDestinationForList(lista, sayNothingIfCancelled: true)
                         || !string.IsNullOrWhiteSpace(lista.Destination);

        await AddPathsAsync(paths, lista, askDestination: false);
        UpdateJobs();
        UpdateFooter();
        UpdateButtons();

        if (!hayDestino)
        {
            SetStatus($"{Format.Files(paths.Count)} en «{lista.DisplayName}». Elige el destino y pulsa Copiar.");
            return;
        }

        var queHacer = PromptDialog.Ask(this, _palette,
            "¿Qué hago con esto?",
            $"{Format.Files(paths.Count)} {Format.Plural(paths.Count, "listo", "listos")} para ir a esta carpeta.",
            $"Destino: {lista.Destination}\n\n" +
            "· Copiar: los archivos se quedan también donde estaban.\n" +
            "· Mover: se quitan del origen en cuanto estén copiados.\n" +
            "· Dejarla preparada: no se toca nada; la lista espera en Trabajos a que pulses Copiar.",
            new[] { "Copiar", "Mover", "Dejarla preparada" });

        if (queHacer is 0 or 1)
        {
            SetStatus($"«{lista.DisplayName}» → {lista.Destination}");
            StartTransfer(queHacer == 0 ? OperationType.Copy : OperationType.Move);
            return;
        }
        SetStatus($"«{lista.DisplayName}» preparada con {Format.Files(paths.Count)} → {lista.Destination}. Pulsa Copiar cuando quieras.");
    }

    /// <summary>
    /// ¿Esto mismo ya está esperando en otra lista? Devuelve esa lista, o null.
    ///
    /// Es la captura de las DOS LISTAS IGUALES: el mismo «Need for Speed», el mismo
    /// destino, los mismos 1.005 archivos y las dos a medias. Pasaba al mandar otra vez a
    /// copiar algo que ya estaba en Trabajos sin terminar: XoPy montaba una lista gemela y
    /// a partir de ahí las dos se pisaban. Dos copias idénticas al mismo sitio no sirven
    /// para nada, así que ahora se reconoce la que ya había y se sigue en ella.
    ///
    /// Si el destino es OTRO no son gemelas: copiar lo mismo a dos sitios distintos es una
    /// cosa que el usuario hace a propósito y tiene que seguir funcionando.
    /// </summary>
    private TransferList? TwinList(IReadOnlyList<string> paths, string destination)
    {
        if (paths.Count == 0 || string.IsNullOrWhiteSpace(destination)) return null;

        static string Key(string path)
        {
            try { return Path.GetFullPath(path).TrimEnd('\\', '/').ToLowerInvariant(); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return path.Trim().ToLowerInvariant(); }
        }

        var wanted = paths.Select(Key).ToHashSet(StringComparer.Ordinal);
        foreach (var list in _lists)
        {
            if (ReferenceEquals(list, _activeList) && list.Items.Count == 0) continue;
            if (list.Items.Count == 0 || ListFinished(list)) continue;
            if (!string.Equals(list.Destination?.Trim() ?? string.Empty, destination.Trim(),
                    StringComparison.OrdinalIgnoreCase)) continue;

            var roots = list.Items
                .Where(item => item.ParentId is null && !string.IsNullOrWhiteSpace(item.SourcePath))
                .Select(item => Key(item.SourcePath))
                .ToHashSet(StringComparer.Ordinal);
            if (roots.Count > 0 && roots.SetEquals(wanted)) return list;
        }
        return null;
    }

    /// <summary>Ids de los elementos que ya hay en la lista (antes de añadir algo).</summary>
    private static HashSet<Guid> IdsOf(TransferList? list) =>
        list is null ? new HashSet<Guid>() : list.Items.Select(item => item.Id).ToHashSet();

    /// <summary>
    /// Marca con SU operación los elementos que se acaban de añadir a una lista que ya está en
    /// marcha. Así, lo cortado se mueve y lo copiado se copia aunque la tanda sea de copia.
    /// </summary>
    private static void MarkAddedItems(TransferList? list, HashSet<Guid> before, OperationType operation)
    {
        if (list is null) return;
        foreach (var item in list.Items)
        {
            if (before.Contains(item.Id) || item.State == ItemState.Completed) continue;
            item.RequestedOperation = operation;
        }
    }

    /// <summary>
    /// Orígenes de cada tanda al arrancar (foto completa de la lista). Lo lee el historial al
    /// terminar para no perder nada de lo que la lista tenía.
    /// </summary>
    private readonly Dictionary<Guid, List<string>> _runSources = new();
    /// <summary>Confirmaciones de carpeta protegida ya dadas en esta sesión (misma destino y orígenes = no se repregunta).</summary>
    // Autorizaciones de carpetas protegidas de esta sesión: clave → hasta cuándo valen. Caducan (5 min) y
    // la clave incluye TODOS los orígenes y el destino, así que cambiar cualquiera de ellos vuelve a preguntar.
    private readonly Dictionary<string, DateTime> _protectedConfirmedSession = new(StringComparer.Ordinal);
    private static readonly TimeSpan ProtectedConfirmTtl = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Al devolver una lista del historial, lo que ya se había copiado entero entra como
    /// TERMINADO: aparece en Finalizados y no se vuelve a copiar.
    /// </summary>
    /// <summary>Los archivos que dieron error en la copia anterior vuelven como ERROR, con su motivo.</summary>
    private void MarkRestoredAsFailed(TransferList lista, List<string> failed)
    {
        if (failed is null || failed.Count == 0) return;
        var set = new HashSet<string>(failed, StringComparer.OrdinalIgnoreCase);
        foreach (var item in lista.Items.Where(item => item.Kind == ItemKind.File
                     && set.Contains(item.SourcePath) && item.State != ItemState.Completed).ToList())
        {
            item.State = ItemState.Failed;
            item.Error = "Con error en la copia anterior (al devolver la lista a Trabajos).";
        }
        RebuildRows();
        UpdateFooter();
        UpdateButtons();
        UpdateJobs();
    }

    /// <summary>
    /// Reparto puro de un estado de «Sin copiar» (C-06): solo cambia archivos sueltos de «rutas» que no
    /// estén Completed. Lo terminado nunca vuelve a pendiente ni a cancelado.
    /// </summary>
    internal static void ApplyRestoredState(IEnumerable<TransferItem> items, IEnumerable<string> rutas, ItemState estado, string motivo)
    {
        var set = new HashSet<string>(rutas ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        if (set.Count == 0) return;
        foreach (var item in items.Where(item => item.Kind == ItemKind.File
                     && set.Contains(item.SourcePath) && item.State != ItemState.Completed).ToList())
        {
            item.State = estado;
            item.Error = motivo;
        }
    }

    /// <summary>Pone un estado de «Sin copiar» (cancelado o saltado) a los archivos que lo tenían al parar.</summary>
    private void MarkRestoredAsState(TransferList lista, List<string> rutas, ItemState estado, string motivo)
    {
        ApplyRestoredState(lista.Items, rutas, estado, motivo);
        RebuildRows();
        UpdateFooter();
        UpdateButtons();
        UpdateJobs();
    }

    private void MarkRestoredAsFinished(TransferList lista, List<string> finished, List<string>? finishedFiles = null)
    {
        var hayFinalizados = finished is not null && finished.Count > 0;
        var hayArchivos = finishedFiles is not null && finishedFiles.Count > 0;
        if (!hayFinalizados && !hayArchivos) return;
        var set = hayFinalizados ? new HashSet<string>(finished!, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sueltos = hayArchivos ? new HashSet<string>(finishedFiles!, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = ChildIndex(lista.Items);
        if (hayFinalizados)
            foreach (var top in lista.Items.Where(item => item.ParentId is null && set.Contains(item.SourcePath)).ToList())
            {
                if (top.Kind == ItemKind.Folder)
                {
                    foreach (var hijo in DescendantsWith(index, top).ToList())
                    {
                        if (hijo.Kind is not (ItemKind.File or ItemKind.DirectoryEntry)) continue;
                        hijo.State = ItemState.Completed;
                        hijo.TransferredBytes = hijo.SizeBytes;
                    }
                }
                top.State = ItemState.Completed;
                top.TransferredBytes = top.SizeBytes;
            }
        // Los archivos ya copiados de carpetas parciales: cada uno vuelve como terminado.
        if (hayArchivos)
            foreach (var archivo in lista.Items.Where(item => item.Kind == ItemKind.File && item.ParentId is not null
                         && sueltos.Contains(item.SourcePath)).ToList())
            {
                archivo.State = ItemState.Completed;
                archivo.TransferredBytes = archivo.SizeBytes;
            }
        RebuildRows();
        UpdateFooter();
        UpdateButtons();
        UpdateJobs();
    }

    /// <summary>
    /// Lo que llega a una lista que YA ESTÁ COPIANDO (o en pausa) entra en la cola viva del
    /// motor, en el orden visual de la lista. Así un archivo puesto al principio se copia en
    /// cuanto haya hueco y no al terminar la tanda de ahora. Solo si el motor ya no acepta
    /// (está acabando) se deja apuntado para la tanda siguiente. Devuelve true si entró en la
    /// cola viva.
    /// </summary>
    private bool QueueIntoRunningList(TransferList target, HashSet<Guid> before, OperationType operation)
    {
        MaterializeOwnRoots(target.Items);
        MarkAddedItems(target, before, operation);
        var nuevos = target.Items
            .Where(item => !before.Contains(item.Id) && item.State != ItemState.Completed
                           && (item.Kind == ItemKind.File || item.Kind == ItemKind.DirectoryEntry))
            .ToList();
        PinUnpinnedItems(target.Items.Where(item => !before.Contains(item.Id)), target.Destination);
        var engine = EngineOf(target);
        var padres = target.Items.Where(item => item.Kind == ItemKind.Folder).ToList();
        if (engine.TryAppend(nuevos, operation, padres))
        {
            ApplyOrderToEngine(target);
            return true;
        }
        SetFollowUp(target, BatchOperationOf(target));
        RelaunchIfStranded(target);
        return false;
    }

    /// <summary>
    /// RESCATE DE LO AÑADIDO JUSTO AL TERMINAR LA COPIA (2.8.5). Si la copia termina mientras se añade,
    /// OnEngineFinished ya pasó y nadie recoge el apunte de «seguimiento»: los archivos se quedaban en
    /// «Pendiente» hasta pulsar Copiar. Si la lista ya no copia y tiene pendientes, arranca sola.
    /// </summary>
    private void RelaunchIfStranded(TransferList? list)
    {
        if (list is null || IsListRunning(list)) return;
        if (!_followUps.TryGetValue(list.Id, out var operation)) return;
        if (!list.Items.Any(item => item.Kind != ItemKind.Folder && item.State == ItemState.Pending)) return;
        _followUps.Remove(list.Id);
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || !_lists.Contains(list) || IsListRunning(list)) return;
                if (!ReferenceEquals(list, _activeList)) SwitchToList(list);
                StartTransfer(operation, automatica: true);
            }));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Operación con la que corrió la última tanda de esta lista: es la que sigue mandando sobre
    /// los elementos que no tienen operación propia (un fallido que se reintenta, por ejemplo).
    /// </summary>
    private OperationType BatchOperationOf(TransferList? list) =>
        list is not null && _lastRunOfList.TryGetValue(list.Id, out var run) ? run.Operation : OperationType.Copy;

    private async Task DropIntoCopier(IReadOnlyList<string> paths, bool move = false)
    {
        EnsureDefaultList();
        var current = _activeList;
        var currentDestination = current?.Destination?.Trim() ?? string.Empty;

        // ═══ ARRASTRAR A LA VENTANA: SIEMPRE PREGUNTA SI HAY LISTA A LA QUE AÑADIR ═══
        // Esté copiando, en pausa, parada o sin empezar, primero se pregunta: ¿a la lista de
        // ahora o a una nueva? Igual que con la ventana abierta y sin copia en marcha.
        if (_settings.AskWhenBusy && !_startupRequest.Screenshot && _lists.Any(IsOfferableList))
        {
            // Cada llamada es UN arrastre: su clave de gesto es nueva (un arrastre igual, otra vez, no es un eco).
            await HandleExternalFiles(paths, currentDestination, move, fromDrop: true, gestureKey: "drop:" + Guid.NewGuid().ToString("N"));
            return;
        }

        // ═══ ¿HAY QUE PREGUNTAR SIQUIERA? ═══
        // Solo si hay una copia VIVA —copiando o en pausa—, que es cuando de verdad existe
        // la duda de «¿esto va con lo de ahora o aparte?». Si no hay ninguna, preguntar
        // «¿a qué lista lo añado?» no tiene sentido: no hay ninguna lista que valga la
        // pena conservar, solo la de relleno que XoPy deja preparada. En ese caso lo
        // único que hace falta saber es A DÓNDE va, y después qué hacer con ello.
        var viva = _lists.FirstOrDefault(list => IsListRunning(list) || EngineOf(list).IsPaused);
        if (viva is null)
        {
            // ¿Es esto lo mismo que ya está a medias en otra lista? Entonces se sigue allí
            // en vez de montar una gemela (la captura de las dos listas idénticas).
            if (TwinList(paths, currentDestination) is { } repetida)
            {
                SwitchToList(repetida);
                SetStatus($"Eso ya estaba en «{repetida.DisplayName}», a medias. Se sigue en esa lista.");
                UpdateJobs();
                UpdateButtons();
                return;
            }
            await DropIntoFreshList(paths, move);
            return;
        }

        var hasCurrent = current is not null && (current.Items.Count > 0 || currentDestination.Length > 0);
        if (!hasCurrent)
        {
            await HandleExternalFiles(paths, null, move);
            return;
        }

        // ARRASTRAR CON UNA COPIA EN MARCHA: el MISMO cuadro de lista/destino que al pegar o cortar
        // (misma lista, otra lista…). Así el arrastre y el pegado deciden igual. Preferencias
        // (AskWhenBusy) decide si se pregunta; si está desactivado, HandleExternalFiles aplica la
        // decisión automática.
        if (current is not null && (IsListRunning(current) || EngineOf(current).IsPaused))
        {
            await HandleExternalFiles(paths, currentDestination, move);
            return;
        }

        // CON LA LISTA OCUPADA MANDA LO QUE DIGA PREFERENCIAS. Si está marcado «Preguntar
        // qué hacer si ya hay una transferencia en curso» (de fábrica lo está), se enseña
        // el mismo cuadro de siempre y el usuario decide: a esta misma lista (aunque esté
        // copiando o en pausa) o a una nueva. Sin esa marca, XoPy no pregunta y abre una
        // lista nueva que arranca al momento, a la vez que la otra.
        // Antes se abría la lista nueva SIEMPRE, sin preguntar: era la queja del usuario
        // («arrastro un archivo y me monta otra lista en vez de preguntar»).
        var ocupada = current is not null && (IsListRunning(current) || ListFinished(current));
        if (ocupada && !_settings.AskWhenBusy)
        {
            var heredado = currentDestination;
            var nueva = NewSideList(heredado);
            SwitchToList(nueva);
            await AddPathsAsync(paths, nueva, askDestination: false);
            if (string.IsNullOrWhiteSpace(nueva.Destination))
                PromptDestinationForList(nueva, sayNothingIfCancelled: true);
            UpdateJobs();
            UpdateFooter();
            UpdateButtons();
            if (string.IsNullOrWhiteSpace(nueva.Destination))
            {
                SetStatus($"{Format.Files(paths.Count)} en «{nueva.DisplayName}». Elige el destino y pulsa Copiar.");
                return;
            }
            StartTransfer(move ? OperationType.Move : OperationType.Copy);
            SetStatus(current is not null && IsListRunning(current)
                ? $"«{nueva.DisplayName}» copiando a la vez que «{current.DisplayName}» → {nueva.Destination}"
                : $"«{nueva.DisplayName}» copiando → {nueva.Destination}");
            return;
        }

        var destinoActual = currentDestination.Length > 0 ? currentDestination : "sin destino todavía";
        // Textos cortos: el cuadro se hace tan ancho como pidan sus botones y con frases
        // largas no caben los cinco. La explicación completa va en el detalle de abajo.
        var opciones = new[]
        {
            "Esta lista, mismo destino",
            "Esta lista, otro destino…",
            "Lista nueva, otro destino…",
            "Lista nueva, mismo destino",
            "Cancelar"
        };
        var estadoLista = !ocupada
            ? string.Empty
            : EngineOf(current).IsPaused
                ? "\n\nOJO: «" + current!.DisplayName + "» está EN PAUSA. Si los añades a esa misma lista, " +
                  "esperarán ahí y se copiarán en cuanto le des a Reanudar."
                : IsListRunning(current)
                    ? "\n\nOJO: «" + current!.DisplayName + "» está COPIANDO. Si los añades a esa misma lista, " +
                      "entran al final y se copian en cuanto termine la tanda de ahora."
                    : "\n\nOJO: «" + current!.DisplayName + "» ya terminó. Si los añades a esa misma lista, " +
                      "se copiarán solo los nuevos (lo ya copiado no se repite).";
        var elegido = PromptDialog.Ask(this, _palette,
            "Archivos soltados en XoPy",
            $"{Format.Files(paths.Count)} {Format.Plural(paths.Count, "listo", "listos")} para copiar. ¿Dónde van?",
            $"Lista de ahora: «{current!.DisplayName}»  ·  destino: {destinoActual}{estadoLista}\n\n" +
            "· Esta lista, mismo destino: se ponen al final de la lista que estás viendo y van a su misma carpeta.\n" +
            "· Esta lista, otro destino: se añaden a la misma lista con la carpeta que elijas. Lo que ya estaba en la lista conserva su carpeta (o la pedirá al copiar si no tenía).\n" +
            "· Lista nueva, otro destino: se crea otra lista de copia y se elige a dónde va (puede copiarse A LA VEZ que la de ahora).\n" +
            "· Lista nueva, mismo destino: se crea otra lista que copia a la misma carpeta que la de ahora.",
            opciones);
        if (elegido < 0 || elegido >= opciones.Length - 1) { SetStatus("No se ha añadido nada."); return; }

        var nuevaLista = elegido >= 2;
        var preguntarCarpeta = elegido is 1 or 2;

        TransferList destinoLista;
        if (nuevaLista)
        {
            destinoLista = NewSideList(elegido == 3 ? currentDestination : string.Empty);
            SwitchToList(destinoLista);
        }
        else
        {
            destinoLista = current;
        }

        // «Esta lista, otro destino»: la carpeta se elige ANTES, pero se aplica DESPUÉS de añadir
        // y solo a lo nuevo (ver FijarDestinoTrasAnadir). Así lo que ya estaba en la lista no la hereda.
        string? carpetaDeLoNuevo = null;
        if (preguntarCarpeta && !nuevaLista)
        {
            carpetaDeLoNuevo = ElegirCarpetaParaLista(destinoLista, sayNothingIfCancelled: true);
            if (string.IsNullOrWhiteSpace(carpetaDeLoNuevo))
                SetStatus("Archivos añadidos. Elige la carpeta de destino y pulsa Copiar.");
        }
        else if (preguntarCarpeta && !PromptDestinationForList(destinoLista, sayNothingIfCancelled: true))
        {
            // Sin carpeta no se copia a ninguna parte, pero los archivos SÍ se añaden: así
            // no se pierde el arrastre y basta con pulsar «Destino» cuando se decida.
            SetStatus("Archivos añadidos. Elige la carpeta de destino y pulsa Copiar.");
        }

        var idsAntesDeSoltar = IdsOf(destinoLista);
        await AddPathsAsync(paths, destinoLista, askDestination: false,
            destinoNuevo: string.IsNullOrWhiteSpace(carpetaDeLoNuevo) ? null : carpetaDeLoNuevo);
        if (!string.IsNullOrWhiteSpace(carpetaDeLoNuevo))
        {
            var fijada = FijarDestinoTrasAnadir(destinoLista, carpetaDeLoNuevo!, NuevosDesde(destinoLista, idsAntesDeSoltar), IsListRunning(destinoLista));
            if (fijada && destinoLista == _activeList) _destination.Text = carpetaDeLoNuevo;
            if (fijada) { _settings.Destination = carpetaDeLoNuevo!; SaveSettingsFile(); }
            UpdateTargetTab();
        }
        UpdateJobs();
        UpdateFooter();
        UpdateButtons();

        // ═══ Y AHORA, ¿QUÉ HAGO CON ELLA? ═══
        // Al crear una lista nueva y elegirle carpeta, XoPy se quedaba ahí parado: lista
        // montada y a esperar que alguien se acordara de pulsar Copiar. Ahora se pregunta
        // en el momento —copiar, mover o dejarla preparada—, que es lo que el usuario
        // tenía en la cabeza al arrastrar los archivos.
        if (nuevaLista && !IsListRunning(destinoLista)
            && !string.IsNullOrWhiteSpace(destinoLista.Destination))
        {
            var queHacer = PromptDialog.Ask(this, _palette,
                "Lista nueva preparada",
                $"«{destinoLista.DisplayName}» ya tiene {Format.Files(paths.Count)} y su carpeta. ¿Qué hago?",
                $"Destino: {destinoLista.Destination}\n\n" +
                "· Copiar ahora: arranca al momento, a la vez que las demás copias que haya en marcha.\n" +
                "· Mover ahora: lo mismo, pero los archivos se quitan del origen al terminar.\n" +
                "· Dejarla preparada: no se toca nada; la lista se queda en Trabajos y arranca cuando pulses Copiar.",
                new[] { "Copiar ahora", "Mover ahora", "Dejarla preparada" });
            if (queHacer is 0 or 1)
            {
                var operacion = queHacer == 0 ? OperationType.Copy : OperationType.Move;
                SetStatus($"«{destinoLista.DisplayName}» → {destinoLista.Destination}");
                StartTransfer(operacion);
                return;
            }
            SetStatus($"«{destinoLista.DisplayName}» preparada con {Format.Files(paths.Count)} → {destinoLista.Destination}. Pulsa Copiar cuando quieras.");
            return;
        }

        var destinoFinal = destinoLista.Destination?.Trim() ?? string.Empty;
        if (IsListRunning(destinoLista))
        {
            // Lo añadido a una lista que ya está copiando (o en pausa) se copia solo: al
            // acabar la tanda de ahora arranca otra con lo que quedó pendiente. Lo arrastrado
            // es copia siempre, aunque la tanda sea de mover.
            var enCola = QueueIntoRunningList(destinoLista, idsAntesDeSoltar, move ? OperationType.Move : OperationType.Copy);
            SetStatus(EngineOf(destinoLista).IsPaused
                ? $"{Format.Files(paths.Count)} en «{destinoLista.DisplayName}» (EN PAUSA): se copiarán al reanudar."
                : enCola
                    ? $"{Format.Files(paths.Count)} en «{destinoLista.DisplayName}»: se copian en el orden de la lista."
                    : $"{Format.Files(paths.Count)} en «{destinoLista.DisplayName}»: se copiarán al terminar la tanda de ahora.");
            return;
        }
        SetStatus(destinoFinal.Length > 0
            ? $"{Format.Files(paths.Count)} en «{destinoLista.DisplayName}» → {destinoFinal}. Pulsa Copiar cuando quieras."
            : $"{Format.Files(paths.Count)} en «{destinoLista.DisplayName}». Elige el destino y pulsa Copiar.");
    }

    /// <param name="askDestination">
    /// true (por defecto) muestra la pantalla de elegir carpeta al terminar de añadir, aunque
    /// la lista ya tuviera un destino. Solo se pasa false cuando el destino es explícito
    /// (pegado desde el Explorador, --to, «Enviar a»), para no preguntar dos veces.
    /// </param>
    /// <summary>Gancho de prueba: responde a «ya está en la lista» (true = añadir otra vez, false = no añadir).</summary>
#if XOPY_AUTOPRUEBAS
    private Func<IReadOnlyList<string>, bool?>? _repetidosDecisionForTest;
#endif

    /// <summary>Avisa de que algo ya está en la lista y pregunta si se añade otra vez (con el destino nuevo).</summary>
    private bool PreguntarRepetidos(IReadOnlyList<string> rutas, string? destinoNuevo)
    {
        var nombres = string.Join("\n", rutas.Take(6).Select(r => "• " + Path.GetFileName(r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))));
        if (rutas.Count > 6) nombres += $"\n… y {rutas.Count - 6} más";
        var mensaje = rutas.Count == 1
            ? "Eso ya está en la lista.\n\n¿Añadirlo otra vez?"
            : $"{rutas.Count} elementos ya están en la lista.\n\n¿Añadirlos otra vez?";
        var detalle = nombres + (string.IsNullOrWhiteSpace(destinoNuevo) ? string.Empty : $"\n\nDestino nuevo: {destinoNuevo}");
        return PromptDialog.Ask(this, _palette, "Ya está en la lista", mensaje, detalle,
            new[] { "Añadir otra vez", "No añadir" }) == 0;
    }

    private async Task AddPathsAsync(IEnumerable<string> paths, TransferList? targetList = null, bool askDestination = true,
        bool coexistWithCopies = false, string? destinoNuevo = null)
    {
        // Se apunta lo que ya había en TODAS las listas: al terminar, lo nuevo es lo que no estaba.
        var antes = new HashSet<Guid>();
        foreach (var list in _lists)
            foreach (var item in list.Items) antes.Add(item.Id);
        await AddPathsCoreAsync(paths, targetList, askDestination, coexistWithCopies, destinoNuevo);
        // Las carpetas se analizan en segundo plano: hasta que acaben, sus archivos no están en la lista.
        try { if (_pendingScans.Count > 0) await Task.WhenAll(_pendingScans.ToArray()); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        AvisarSiNoCabe(antes);
    }

    /// <summary>
    /// AVISA SI LO QUE HAY EN UNA LISTA NO CABE EN SU DESTINO (2.8.7). La comprobación de espacio
    /// solo se hacía al ARRANCAR la copia: al añadir a una lista nueva o a una que ya copiaba, una
    /// carpeta que no cabía entraba sin decir nada. Ahora, tras cada añadido, se suma lo que falta
    /// por copiar de cada lista tocada y se compara con el espacio libre de su destino.
    /// </summary>
    /// <summary>Último aviso de espacio mostrado (para no repetir el mismo cuadro).</summary>
    private string _ultimoAvisoEspacio = string.Empty;

    private void AvisarSiNoCabe(HashSet<Guid> antes)
    {
        var avisos = AvisosDeEspacioPorDisco(antes);
        if (avisos.Count == 0) { _ultimoAvisoEspacio = string.Empty; return; }
        var textos = avisos.Select(aviso => aviso.Texto).ToList();
        SetStatus("Espacio insuficiente: " + string.Join(" ", textos) + " Al empezar la copia, XoPy preguntará qué hacer.");
        // AVISO VISIBLE (antes solo era la barra de estado y pasaba desapercibido). Un cuadro por cada
        // cambio: si lo que ya estaba avisado sigue igual, no se repite con cada añadido.
        var texto = string.Join("|", textos);
        if (texto == _ultimoAvisoEspacio) return;
        _ultimoAvisoEspacio = texto;
        // En las pruebas automáticas no se abre ningún cuadro (quedarían colgadas).
#if XOPY_AUTOPRUEBAS
        if (_startupRequest.EnAutopruebas) return;
#endif
        if (_startupRequest.Screenshot) return;
        // LAS MISMAS OPCIONES QUE AL EMPEZAR LA COPIA (antes solo había «Entendido», y el usuario se
        // quedaba sin saber qué hacer). El último botón es el de cerrar la ventana: no cambia nada.
        var eleccion = PromptDialog.Ask(this, _palette, "No cabe en el destino",
            "Lo que hay en la lista no cabe en el disco de destino.",
            string.Join("\n\n", textos) + "\n\n" +
            "Qué hacer:\n" +
            "· Continuar de todos modos: se copia en el orden de la lista hasta que el disco se llene.\n" +
            "· Copiar solo lo que quepa: XoPy aparta lo que no cabe y copia el resto (queda en «Sin copiar»).\n" +
            "· Decidir al empezar: no cambia nada; XoPy vuelve a preguntar al pulsar Copiar.",
            new[] { "Continuar de todos modos", "Copiar solo lo que quepa", "Decidir al empezar" });
        if (eleccion is not (0 or 1)) return;
        var modo = eleccion == 0 ? FreeSpaceMode.Ignore : FreeSpaceMode.FitOnly;
        // La respuesta vale para la próxima vez que se pulse Copiar o Reanudar en ese disco (la
        // comprobación de espacio se hace al empezar la copia, igual que el cuadro de siempre).
        foreach (var disco in avisos.Select(aviso => aviso.Disco).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var raiz = Path.GetPathRoot(Path.GetFullPath(disco)) ?? disco;
                _freeSpaceAnswers[raiz] = modo;
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        SetStatus(eleccion == 0
            ? "Espacio: al copiar se seguirá hasta que el disco se llene (decidido en el aviso)."
            : "Espacio: al copiar se apartará lo que no quepa (decidido en el aviso).");
    }

    /// <summary>
    /// Textos de cada DISCO de destino que no tiene sitio para lo pendiente. La suma es por disco y
    /// entre TODAS las listas: lo que ya está en cada lista (copiando, en pausa o esperando) más lo que
    /// acabas de añadir, aunque sea a otra lista que va al mismo disco. Vacío = todo cabe.
    /// Solo se mira el disco de los archivos NUEVOS: si lo añadido va a otro disco, se compara ese.
    /// </summary>
    private List<string> AvisosDeEspacio(HashSet<Guid> antes)
        => AvisosDeEspacioPorDisco(antes).Select(aviso => aviso.Texto).ToList();

    /// <summary>Igual que <see cref="AvisosDeEspacio"/>, pero dice a qué DISCO corresponde cada aviso.</summary>
    private List<(string Disco, string Texto)> AvisosDeEspacioPorDisco(HashSet<Guid> antes)
    {
        var avisos = new List<(string Disco, string Texto)>();
        if (!_settings.CheckFreeSpace) return avisos;
        var activeIndex = BuildItemIndex(_items);

        string DestinoDe(TransferList list, TransferItem item) =>
            item.DestinationRoot
            ?? (ReferenceEquals(list, _activeList) ? OwnRootWith(item, activeIndex) : null)
            ?? list.Destination;

        // Discos tocados por lo añadido ahora.
        var discosNuevos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in _lists)
            foreach (var item in list.Items)
                if (item.Kind == ItemKind.File && !antes.Contains(item.Id))
                {
                    var unidad = UnidadDe(DestinoDe(list, item));
                    if (!string.IsNullOrEmpty(unidad)) discosNuevos.Add(unidad);
                }
        if (discosNuevos.Count == 0) return avisos;

        // Lo pendiente de TODAS las listas, por disco y, dentro de cada disco, por lista.
        var pendientePorDisco = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var listasPorDisco = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in _lists.ToList())
        {
            var porDiscoDeLista = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in list.Items)
            {
                if (item.Kind != ItemKind.File) continue;
                if (item.State is ItemState.Completed or ItemState.Skipped or ItemState.Failed) continue;
                var unidad = UnidadDe(DestinoDe(list, item));
                if (string.IsNullOrEmpty(unidad) || !discosNuevos.Contains(unidad)) continue;
                var falta = Math.Max(0, item.SizeBytes - Math.Max(0, item.TransferredBytes));
                porDiscoDeLista[unidad] = porDiscoDeLista.TryGetValue(unidad, out var previo) ? previo + falta : falta;
            }
            foreach (var pair in porDiscoDeLista)
            {
                if (pair.Value <= 0) continue;
                pendientePorDisco[pair.Key] = pendientePorDisco.TryGetValue(pair.Key, out var suma) ? suma + pair.Value : pair.Value;
                if (!listasPorDisco.TryGetValue(pair.Key, out var nombres)) listasPorDisco[pair.Key] = nombres = new List<string>();
                nombres.Add($"«{list.DisplayName}» ({Format.Bytes(pair.Value)})");
            }
        }

        foreach (var pair in pendientePorDisco)
        {
            try
            {
                var disco = new DriveInfo(pair.Key);
                if (!disco.IsReady) continue;
                var libre = disco.AvailableFreeSpace;
                if (pair.Value <= libre) continue;
                avisos.Add((pair.Key, $"En {pair.Key} hay {Format.Bytes(pair.Value)} por copiar ({string.Join(", ", listasPorDisco[pair.Key])}) " +
                           $"y solo quedan {Format.Bytes(libre)}: faltan {Format.Bytes(pair.Value - libre)}."));
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        return avisos;
    }

    private async Task AddPathsCoreAsync(IEnumerable<string> paths, TransferList? targetList, bool askDestination,
        bool coexistWithCopies, string? destinoNuevo)
    {
        try
        {
            if (targetList is not null && targetList != _activeList) SwitchToList(targetList);
            EnsureDefaultList();
            // Lo que ya había en la lista de destino: la carpeta que se pregunte al final es SOLO para lo nuevo.
            var idsAntesDeAnadir = IdsOf(targetList ?? _activeList);

            var scans = new List<Task>();
            var files = new List<TransferItem>();
            var reencolados = 0;
            // Lo que ya está en la lista (misma ruta). No se descarta en silencio: se avisa y se pregunta.
            // El bool indica si está con OTRO destino (sin respuesta en pruebas, ese se añade y el mismo no).
            var repetidos = new List<(string Ruta, bool OtroDestino)>();
            var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Destino con el que entran los nuevos: el elegido en el cuadro, o (sin preguntar) el de la lista.
            // Solo se fija a los elementos que entran en una lista EN MARCHA (ver PinUnpinnedItems). En las demás,
            // lo que manda es el destino de la próxima copia o movimiento.
            var pinear = IsListRunning(targetList ?? _activeList)
                ? destinoNuevo ?? (askDestination ? null : (targetList ?? _activeList)?.Destination)
                : null;

            void Crear(string path)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        var info = new FileInfo(path);
                        files.Add(new TransferItem
                        {
                            Kind = ItemKind.File,
                            Depth = 0,
                            SourcePath = path,
                            RelativePath = info.Name,
                            SizeBytes = info.Length,
                            SizeKnown = true,
                            State = ItemState.Pending,
                            DestinationRoot = string.IsNullOrWhiteSpace(pinear) ? null : pinear.Trim()
                        });
                    }
                    else if (Directory.Exists(path))
                    {
                        var folder = new TransferItem
                        {
                            Kind = ItemKind.Folder,
                            Depth = 0,
                            SourcePath = path,
                            RelativePath = Path.GetFileName(path),
                            SizeKnown = false,
                            State = ItemState.Measuring,
                            IsExpanded = false,
                            DestinationRoot = string.IsNullOrWhiteSpace(pinear) ? null : pinear.Trim()
                        };
                        _items.Add(folder);
                        var scan = ScanAndApplyAsync(folder);
                        scans.Add(scan);
                        _pendingScans.Add(scan);
                        _ = scan.ContinueWith(_ =>
                        {
                            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => _pendingScans.Remove(scan))); }
                            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                        });
                    }
                }
                catch (Exception ex)
                {
                    FileLog.Write("No se pudo añadir " + path + ": " + ex.Message);
                }
            }

            foreach (var raw in paths)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var path = Path.GetFullPath(raw.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (path.Length == 0 || !vistos.Add(path)) continue;
                    // Un archivo cortado puede entrar aunque el mismo ya esté COPIÁNDOSE en la lista
                    // (copiar a varios destinos y cortar después). Un segundo corte del mismo no.
                    bool MismaRuta(TransferItem existing) => string.Equals(existing.SourcePath, path, StringComparison.OrdinalIgnoreCase)
                                                             && !(coexistWithCopies && (existing.RequestedOperation ?? existing.Operation) == OperationType.Copy);
                    var existente = _items.FirstOrDefault(existing => MismaRuta(existing)
                                                                      && MismoDestino(OwnRootOf(existing) ?? (targetList ?? _activeList)?.Destination, pinear));
                    // VOLVER A COPIAR UN ARCHIVO YA COPIADO (2.8.5). El elemento terminado sale de la lista y entra uno
                    // NUEVO (pendiente, al final), que el motor copia otra vez; si el destino ya tiene ese archivo, se
                    // aplica la política de conflictos de siempre. Solo archivos sueltos: los de dentro de una carpeta
                    // vuelven con su carpeta.
                    if (existente is not null && existente.Kind == ItemKind.File && existente.ParentId is null
                        && existente.State == ItemState.Completed && File.Exists(path))
                    {
                        _items.Remove(existente);
                        existente = null;
                    }
                    if (existente is not null)
                    {
                        // Lo cancelado por una parada o fallido vuelve a la cola al añadirlo otra vez (sin preguntar).
                        // Lo pendiente ya está en cola; una carpeta vuelve con sus archivos, no sola.
                        var sinCopiar = existente.Kind == ItemKind.File
                                        && existente.State is ItemState.Cancelled or ItemState.Failed;
                        if (sinCopiar && !IsListRunning(_activeList))
                        {
                            existente.State = ItemState.Pending;
                            existente.TransferredBytes = 0;
                            existente.Error = null;
                            existente.CopiedTargets = null;
                            reencolados++;
                            continue;
                        }
                        repetidos.Add((path, false));
                        continue;
                    }
                    if (_items.Any(MismaRuta))
                    {
                        repetidos.Add((path, true));
                        continue;
                    }
                    Crear(path);
                }
                catch (Exception ex)
                {
                    FileLog.Write("No se pudo añadir " + raw + ": " + ex.Message);
                }
            }

            var omitidos = 0;
            if (repetidos.Count > 0)
            {
                // AVISAR Y PREGUNTAR (2.8.6): el mismo archivo o carpeta ya está en la lista, con el mismo destino
                // o con otro. Sí = se añade otra vez con el destino nuevo. En pruebas automáticas no se abre ningún
                // cuadro: se añade lo que va a otro destino y se omite lo que va al mismo.
                var rutas = repetidos.Select(r => r.Ruta).ToList();
                bool? respuesta;
#if XOPY_AUTOPRUEBAS
                if (_repetidosDecisionForTest is { } decidir) respuesta = decidir(rutas);
                else if (_startupRequest.EnAutopruebas) respuesta = null;
                else
#endif
                respuesta = PreguntarRepetidos(rutas, pinear ?? (targetList ?? _activeList)?.Destination);
                foreach (var repetido in repetidos)
                {
                    if (respuesta ?? repetido.OtroDestino) Crear(repetido.Ruta);
                    else omitidos++;
                }
            }

            if (files.Count > 0)
            {
                // SIEMPRE AL FINAL. Antes los archivos se metían ANTES de la primera carpeta de la
                // lista (cualquier carpeta, no solo las pendientes de analizar), así que con una
                // carpeta en la lista lo añadido salía arriba del todo, sobre todo al añadir con una
                // copia en marcha. El que añade va detrás de lo que ya hay; el orden se cambia a mano.
                _items.AddRange(files);
            }

            if (reencolados > 0 && files.Count == 0 && scans.Count == 0)
            {
                RebuildRows();
                UpdateFooter();
                UpdateButtons();
                SetStatus(reencolados == 1
                    ? "Ese archivo vuelve a la cola para copiarse."
                    : $"{Format.Files(reencolados)} vuelven a la cola para copiarse.");
            }

            if (files.Count == 0 && scans.Count == 0 && omitidos > 0)
                SetStatus(omitidos == 1
                    ? "Eso ya estaba en la lista: no se añade otra vez."
                    : $"{Format.Files(omitidos)} ya estaban en la lista: no se añaden otra vez.");

            if (files.Count > 0 || scans.Count > 0)
            {
                // LO QUE ACABAS DE AÑADIR SE VE. Si la pestaña de delante era «Finalizados»
                // o «Sin copiar» (ahí deja XoPy la vista al acabar una copia), los archivos
                // recién añadidos caían en «En cola», que no se estaba mirando, y la lista
                // parecía seguir vacía.
                if (_queueView != QueueView.Queued)
                {
                    _queueView = QueueView.Queued;
                    UpdateQueueViewButtons();
                }
                RebuildRows();
                UpdateFooter();
                UpdateButtons();
                SelectTab(0);
                SetStatus(scans.Count > 0
                    ? $"Analizando {Format.Plural(scans.Count, "carpeta")}…"
                    : $"{Format.Files(files.Count)} {(files.Count == 1 ? "añadido" : "añadidos")} a la lista.");
            }

            if (scans.Count > 0)
            {
                await Task.WhenAll(scans);
                RebuildRows();
                UpdateFooter();
                UpdateButtons();
                SetStatus(_items.Count == 0
                    ? "Listo para transferir."
                    : $"Lista preparada: {Format.Files(_items.Count(item => item.Kind == ItemKind.File))} listos para transferir.");
            }

            // Al añadir archivos se pregunta SIEMPRE la carpeta de destino, aunque la lista
            // conserve la última usada: el destino nunca viene prefijado (pedido explícito).
            if (askDestination && (targetList ?? _activeList) is { } list &&
                _items.Count > 0 && !AnyEngineRunning)
                PromptDestinationForList(list, sayNothingIfCancelled: true, nuevos: NuevosDesde(list, idsAntesDeAnadir));

            // AÑADIR A UNA LISTA QUE ESTÁ COPIANDO (o en pausa) SIRVE DE ALGO. El motor
            // trabaja sobre la instantánea que cogió al arrancar, así que lo que entra
            // ahora no lo ve; se deja apuntado y, al terminar esa tanda, arranca sola otra
            // con lo que quedó pendiente. Sin esto, los archivos se quedaban en la lista
            // para siempre y parecía que «Añadir» no hacía nada.
            if ((files.Count > 0 || scans.Count > 0) && IsListRunning(targetList ?? _activeList))
                SetFollowUp(targetList ?? _activeList, OperationType.Copy);
            // Si la copia terminó mientras se añadía (escaneo de carpetas), el apunte de arriba ya no lo recoge nadie.
            RelaunchIfStranded(targetList ?? _activeList);

            UpdateJobs();
        }
        catch (Exception ex)
        {
            FileLog.Write("Error añadiendo elementos: " + ex);
            SetStatus("No se pudieron añadir todos los elementos.");
        }
    }

    private Task<ScanResult> ScanRowsAsync(TransferItem folder, bool followLinks)
    {
        var path = folder.SourcePath;
        var folderId = folder.Id;
        var folderDepth = folder.Depth;
        var folderPath = folder.SourcePath;
        var relativePath = folder.RelativePath;
        return Task.Run(() =>
        {
            var scanned = ScanFolderCore(path, followLinks);
            // Convertir 137.000 ScanNode en TransferItem también se hace en el worker:
            // antes ese bucle corría en el hilo de la ventana justo al terminar el scan.
            if (scanned.Root is { } root && (scanned.Complete || root.Children.Count > 0))
            {
                scanned.Rows = new List<TransferItem>();
                if (root.Children.Count == 0)
                {
                    scanned.Rows.Add(new TransferItem
                    {
                        ParentId = folderId,
                        Depth = folderDepth + 1,
                        Kind = ItemKind.DirectoryEntry,
                        SourcePath = folderPath,
                        RelativePath = relativePath,
                        SizeBytes = 0,
                        SizeKnown = true,
                        State = ItemState.Pending
                    });
                }
                else
                {
                    AppendScanRows(root, folderId, folderDepth, scanned.Rows);
                }
            }
            return scanned;
        });
    }

    private async Task ScanAndApplyAsync(TransferItem folder)
    {
        ScanResult result;
        try
        {
            result = await ScanRowsAsync(folder, false);
        }
        catch (Exception ex)
        {
            result = new ScanResult();
            result.Complete = false;
            result.Error = ex.Message;
        }

        // ENLACES, UNIONES Y ARCHIVOS DE LA NUBE. Antes se saltaban en silencio. Ahora se pregunta:
        // Saltar (no se copian, se avisa), Seguir (se copia lo que apuntan, sin bucles) o Cancelar
        // la carpeta. Esta continuación corre en el hilo de la ventana.
        var skippedLinks = 0;
        if (!IsDisposed && !InvokeRequired && result.Links.Count > 0)
        {
            skippedLinks = result.Links.Count;
            var nombre = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder.SourcePath));
            var eleccion = PromptDialog.Ask(this, _palette, "¿Enlaces o uniones?",
                $"«{nombre}» contiene {skippedLinks} enlace(s), unión(es) o archivo(s) especiales.",
                "· Saltar: no se copian; XoPy lo indica en la barra de estado.\n" +
                "· Seguir: se copia lo que apuntan. Cada carpeta se recorre una sola vez.\n" +
                "· Cancelar: la carpeta no se añade.",
                new[] { "Saltar", "Seguir", "Cancelar" });
            if (eleccion == 1)
            {
                try { result = await ScanRowsAsync(folder, true); }
                catch (Exception ex)
                {
                    result = new ScanResult { Complete = false, Error = ex.Message };
                }
                skippedLinks = 0;
            }
            else if (eleccion != 0)
            {
                result = new ScanResult
                {
                    Complete = false,
                    Error = "Cancelado: la carpeta contiene enlaces o uniones.",
                    Root = new ScanNode { Path = folder.SourcePath, Name = nombre, Relative = nombre, IsDirectory = true }
                };
                skippedLinks = 0;
            }
        }
        if (skippedLinks > 0)
        {
            FileLog.Write($"Enlaces o uniones saltados en «{folder.SourcePath}»: {skippedLinks}");
            SetStatus($"Se saltaron {skippedLinks} enlace(s) o unión(es) de «{Path.GetFileName(Path.TrimEndingDirectorySeparator(folder.SourcePath))}».");
        }

        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(() => ApplyScan(folder, result))); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            return;
        }
        ApplyScan(folder, result);
    }

    private sealed class ScanNode
    {
        public string Path = string.Empty;
        public string Name = string.Empty;
        public string Relative = string.Empty;
        public long Size;
        public bool IsDirectory;
        public readonly List<ScanNode> Children = new();
    }

    private sealed class ScanResult
    {
        public ScanNode? Root;
        public List<TransferItem> Rows = new();
        public long Bytes;
        public int Files;
        public bool Complete = true;
        public string? Error;
        /// <summary>Enlaces, uniones y archivos de la nube (reparse points) encontrados durante el análisis.</summary>
        public List<string> Links = new();
    }

    /// <summary>Ruta absoluta del destino real de un enlace (o de la propia carpeta si no lo es).</summary>
    private static string FullPathOf(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            return (info.ResolveLinkTarget(true)?.FullName ?? info.FullName).TrimEnd('\\', '/');
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return path.TrimEnd('\\', '/');
        }
    }

    private static ScanResult ScanFolderCore(string root, bool followLinks = false)
    {
        var result = new ScanResult();
        var rootName = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        if (string.IsNullOrEmpty(rootName)) rootName = root;

        var rootNode = new ScanNode { Path = root, Name = rootName, Relative = rootName, IsDirectory = true };
        var stack = new Stack<(ScanNode Node, string Directory)>();
        stack.Push((rootNode, root));

        // Con «seguir» cada carpeta real o destino de enlace se recorre una sola vez: un enlace
        // que apunta a un antepasado no puede hacer el bucle infinito.
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (followLinks) visited.Add(FullPathOf(root));

        while (stack.Count > 0)
        {
            var (node, directory) = stack.Pop();
            string[] files;
            string[] directories;
            try
            {
                files = Directory.GetFiles(directory);
                directories = Directory.GetDirectories(directory);
            }
            catch (Exception ex)
            {
                result.Complete = false;
                result.Error ??= ex.Message;
                continue;
            }

            foreach (var file in files)
            {
                try
                {
                    var info = new FileInfo(file);
                    long length = info.Length;
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        // Un enlace a archivo solo se copia (su contenido) si se pidió seguir.
                        if (!followLinks)
                        {
                            result.Links.Add(info.FullName);
                            continue;
                        }
                        length = (info.ResolveLinkTarget(true) as FileInfo)?.Length ?? 0;
                    }
                    node.Children.Add(new ScanNode
                    {
                        Path = info.FullName,
                        Name = info.Name,
                        Relative = Path.Combine(node.Relative, info.Name),
                        Size = length,
                        IsDirectory = false
                    });
                    result.Bytes += length;
                    result.Files++;
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
                    result.Complete = false;
                }
            }

            foreach (var child in directories)
            {
                try
                {
                    var info = new DirectoryInfo(child);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        if (!followLinks)
                        {
                            result.Links.Add(info.FullName);
                            continue;
                        }
                    }
                    // Siguiendo enlaces, cada carpeta real o destino se visita una sola vez.
                    if (followLinks && !visited.Add(FullPathOf(info.FullName)))
                    {
                        result.Links.Add(info.FullName);
                        continue;
                    }
                    var childNode = new ScanNode
                    {
                        Path = info.FullName,
                        Name = info.Name,
                        Relative = Path.Combine(node.Relative, info.Name),
                        IsDirectory = true
                    };
                    node.Children.Add(childNode);
                    stack.Push((childNode, info.FullName));
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
                    result.Complete = false;
                }
            }
        }

        SortNodes(rootNode);
        ComputeNodeSize(rootNode);
        result.Root = rootNode;
        return result;
    }

    private static void SortNodes(ScanNode root)
    {
        // Iterativo: árboles con miles de niveles no deben desbordar la pila.
        var pending = new Stack<ScanNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            node.Children.Sort((left, right) =>
            {
                if (left.IsDirectory != right.IsDirectory) return left.IsDirectory ? -1 : 1;
                return StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            });
            foreach (var child in node.Children)
                if (child.IsDirectory) pending.Push(child);
        }
    }

    private static long ComputeNodeSize(ScanNode root)
    {
        // Primero se recoge solo el árbol de carpetas y después se suman de abajo arriba.
        // Cada archivo ya trae su tamaño; no se recurre ni se vuelve a recorrer el árbol.
        var directories = new List<ScanNode>();
        var pending = new Stack<ScanNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            directories.Add(directory);
            foreach (var child in directory.Children)
                if (child.IsDirectory) pending.Push(child);
        }

        for (var index = directories.Count - 1; index >= 0; index--)
        {
            var directory = directories[index];
            long size = 0;
            foreach (var child in directory.Children) size += child.Size;
            directory.Size = size;
        }
        return root.Size;
    }

    /// <summary>La colección de elementos en la que vive ese elemento (de la lista que sea).</summary>
    private List<TransferItem>? OwnerItemsOf(TransferItem item)
    {
        if (_items.Contains(item)) return _items;
        foreach (var list in _lists)
            if (list.Items.Contains(item)) return list.Items;
        return null;
    }

    private void ApplyScan(TransferItem folder, ScanResult result)
    {
        // EL ANÁLISIS SE APUNTA EN LA LISTA DE LA CARPETA, no en la que se esté viendo.
        // Analizar una carpeta tarda, y si mientras tanto el usuario se pasaba a otra
        // lista, el resultado se tiraba a la basura: la carpeta se quedaba «Midiendo…»
        // para siempre y su contenido no se copiaba nunca. Pasaba siempre que se trabaja
        // con varias listas a la vez, que es justo de lo que se quejaba el usuario.
        var owner = OwnerItemsOf(folder) ?? _items;
        var mine = ReferenceEquals(owner, _items);
        var index = owner.IndexOf(folder);
        if (index < 0 || result.Root is null) return;

        if (!result.Complete && result.Root.Children.Count == 0)
        {
            folder.SizeKnown = false;
            folder.Error = result.Error;
            folder.State = ItemState.Failed;
            if (mine) RebuildRows();
            UpdateFooter();
            UpdateJobs();
            return;
        }

        // El árbol ya se convirtió en el worker; aquí solo se inserta una vez en la lista.
        var rows = result.Rows;
        owner.InsertRange(index + 1, rows);
        folder.SizeBytes = result.Bytes;
        folder.SizeKnown = result.Complete;
        folder.Error = result.Error;
        folder.State = ItemState.Pending;

        // El árbol se enseña ABIERTO: el usuario pidió ver carpeta → subcarpeta → archivo.
        // Con listas enormes se deja plegado para que la ventana no se arrastre; en ese caso
        // basta con pulsar la flecha de la carpeta (o «Expandir todo» en el menú de la lista).
        if (mine)
        {
            ExpandByDefault();
            RebuildRows();
        }
        else
        {
            // La carpeta era de OTRA lista: ahí no hay filas que repintar, pero sus
            // archivos ya están contados y su tarjeta del panel TRABAJOS lo dice.
            foreach (var nueva in rows) nueva.IsExpanded = true;
        }
        UpdateFooter();
        UpdateButtons();
        UpdateJobs();
    }

    /// <summary>
    /// Umbral exclusivamente visual: por encima no se despliegan carpetas automáticamente.
    /// No es ni se usa como límite de cantidad para ordenar o transferir archivos.
    /// </summary>
    private const int AutoExpandFolderRowLimit = 1500;
    /// <summary>Tope de archivos pendientes que se abren solos al añadir (por encima, la carpeta sigue plegada).</summary>
    private const int AutoExpandQueuedRowLimit = 8000;

    /// <summary>
    /// Deja el árbol abierto para que se vea la estructura real (carpeta → subcarpeta →
    /// archivo). Si la lista es muy grande se deja plegada: desplegar 20.000 filas de golpe
    /// deja la ventana inservible.
    /// </summary>
    private void ExpandByDefault()
    {
        // Las filas nacen plegadas; aquí solo se ABREN. Nunca se pliega nada por las malas:
        // si la lista es enorme se deja como está y el usuario abre lo que le interese.
        // Se mide por lo que se DIBUJA en «En cola» (los archivos pendientes), no por el total: con más de
        // 1.500 elementos la carpeta se quedaba plegada y la tabla salía vacía aunque hubiera 6.417 en cola.
        var pendientes = _items.Count(item => item.Kind != ItemKind.Folder && ViewOf(item) == QueueView.Queued);
        if (pendientes > AutoExpandQueuedRowLimit)
        {
            SetStatus($"{Format.Files(pendientes)} en cola: las carpetas se abren con su flecha (o con Ver → Expandir todo) para no congelar la ventana.");
            return;
        }
        foreach (var item in _items)
        {
            if (item.Kind != ItemKind.Folder) continue;
            // Si el usuario ya ha plegado algo a mano, no se le vuelve a abrir.
            if (_userCollapsed.Contains(item.Id)) continue;
            item.IsExpanded = true;
        }
    }

    /// <summary>Carpetas que el usuario ha plegado a mano: no se vuelven a abrir solas.</summary>
    private readonly HashSet<Guid> _userCollapsed = new();

    private static void AppendScanRows(ScanNode root, Guid parentId, int parentDepth, List<TransferItem> rows)
    {
        // Preorden iterativo: conserva carpeta → subcarpeta → archivo sin desbordar la pila
        // y deja todo el trabajo de construcción fuera del hilo de la ventana.
        var pending = new Stack<(ScanNode Node, Guid ParentId, int ParentDepth)>();
        for (var index = root.Children.Count - 1; index >= 0; index--)
            pending.Push((root.Children[index], parentId, parentDepth));

        while (pending.Count > 0)
        {
            var (child, ownerId, depth) = pending.Pop();
            var isLeafDirectory = child.IsDirectory && child.Children.Count == 0;
            var item = new TransferItem
            {
                ParentId = ownerId,
                Depth = depth + 1,
                Kind = child.IsDirectory && !isLeafDirectory ? ItemKind.Folder
                    : isLeafDirectory ? ItemKind.DirectoryEntry
                    : ItemKind.File,
                SourcePath = child.Path,
                RelativePath = child.Relative,
                SizeBytes = child.Size,
                SizeKnown = true,
                State = ItemState.Pending,
                IsExpanded = false
            };
            rows.Add(item);
            if (!child.IsDirectory || isLeafDirectory) continue;
            for (var index = child.Children.Count - 1; index >= 0; index--)
                pending.Push((child.Children[index], item.Id, item.Depth));
        }
    }

    /// <summary>
    /// QUIÉN CUELGA DE QUIÉN, DE UNA SOLA PASADA.
    ///
    /// Esta tabla es lo que quita el cuelgue de las carpetas grandes. Antes, para saber qué
    /// había dentro de una carpeta se recorría la lista ENTERA buscando los hijos… y eso se
    /// repetía en cada subcarpeta y en cada archivo. Con cuatro ficheros no se nota; con una
    /// carpeta de 47 GB y decenas de miles de archivos son miles de millones de
    /// comparaciones y Windows acaba poniendo «(No responde)» en el título, que es
    /// exactamente la captura que mandó el usuario.
    ///
    /// Ahora se construye UNA tabla «padre → hijos» recorriendo la lista una vez y todo lo
    /// demás se resuelve mirando en ella.
    /// </summary>
    private static Dictionary<Guid, List<TransferItem>> ChildIndex(List<TransferItem> source)
    {
        var index = new Dictionary<Guid, List<TransferItem>>(source.Count);
        foreach (var item in source)
        {
            if (item.ParentId is not { } parent) continue;
            if (!index.TryGetValue(parent, out var brothers)) index[parent] = brothers = new List<TransferItem>();
            brothers.Add(item);
        }
        return index;
    }

    /// <summary>
    /// Todo lo que cuelga de un elemento usando una tabla ya construida. Va en bucle (no se
    /// llama a sí misma): un árbol de carpetas muy hondo desbordaba la pila.
    /// </summary>
    private static IEnumerable<TransferItem> DescendantsWith(
        Dictionary<Guid, List<TransferItem>> index, TransferItem parent)
    {
        if (index.Count == 0) yield break;
        var pending = new Stack<TransferItem>();
        pending.Push(parent);
        var guard = 0;
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (guard++ > 2_000_000) yield break;   // cinturón: nunca un bucle infinito
            if (!index.TryGetValue(current.Id, out var children)) continue;
            // Al revés en la pila para que salgan en el orden en que están en la lista.
            for (var i = children.Count - 1; i >= 0; i--) pending.Push(children[i]);
            foreach (var child in children) yield return child;
        }
    }

    private List<TransferItem> Children(TransferItem parent)
    {
        var result = new List<TransferItem>();
        foreach (var item in _items) if (item.ParentId == parent.Id) result.Add(item);
        return result;
    }

    private IEnumerable<TransferItem> Descendants(TransferItem parent)
        => DescendantsWith(ChildIndex(_items), parent);

    private static IEnumerable<TransferItem> DescendantsIn(List<TransferItem> source, TransferItem parent)
        => DescendantsWith(ChildIndex(source), parent);

    private List<TransferItem> RootItems() => _items.Where(item => item.ParentId is null).ToList();

    // Keep display order separate from _items: transfer order and source hierarchy
    // must not change when a file is merely dragged to another visual position.
    private List<TransferItem> VisualItems()
    {
        var byId = _items.ToDictionary(item => item.Id);
        _visualOrder.RemoveAll(id => !byId.ContainsKey(id));
        var present = _visualOrder.ToHashSet();

        // La tabla de posiciones se construye UNA vez y se mantiene mientras lo nuevo se añade
        // al final (el caso normal de una copia). Antes se reconstruía en cada tramo nuevo:
        // con muchos tramos, el coste era cuadrático y la ventana se quedaba parada al final.
        Dictionary<Guid, int>? position = null;
        for (var index = 0; index < _items.Count;)
        {
            if (present.Contains(_items[index].Id))
            {
                index++;
                continue;
            }

            var start = index;
            var additions = new List<Guid>();
            while (index < _items.Count && !present.Contains(_items[index].Id))
            {
                var id = _items[index++].Id;
                present.Add(id);
                additions.Add(id);
            }

            // DÓNDE ENCAJA LO NUEVO. Se busca por tabla, no con IndexOf: buscar la posición
            // recorriendo la lista una vez por cada archivo recién añadido era la otra
            // cuadrática que dejaba la ventana colgada al soltar una carpeta grande.
            if (position is null)
            {
                position = new Dictionary<Guid, int>(_visualOrder.Count);
                for (var i = 0; i < _visualOrder.Count; i++) position[_visualOrder[i]] = i;
            }

            var insertAt = -1;
            for (var previous = start - 1; previous >= 0; previous--)
            {
                if (!position.TryGetValue(_items[previous].Id, out var visualIndex)) continue;
                insertAt = visualIndex + 1;
                break;
            }
            if (insertAt < 0)
            {
                for (var next = index; next < _items.Count; next++)
                {
                    if (!position.TryGetValue(_items[next].Id, out var visualIndex)) continue;
                    insertAt = visualIndex;
                    break;
                }
            }
            // Lo que llega AL FINAL de la lista se queda al final de la vista y de la copia. Sin
            // vecino anterior conocido se buscaba el siguiente y se colocaba delante de él, y con
            // eso un corte añadido con la copia en marcha podía salir el primero.
            if (index >= _items.Count) insertAt = _visualOrder.Count;
            if (insertAt < 0) insertAt = _visualOrder.Count;
            if (insertAt == _visualOrder.Count)
            {
                // Al final no se mueve nada: la tabla se amplía sin reconstruirla.
                for (var k = 0; k < additions.Count; k++) position[additions[k]] = _visualOrder.Count + k;
            }
            else
            {
                // En medio sí se desplazan posiciones: la tabla se rehace en el próximo tramo.
                position = null;
            }
            _visualOrder.InsertRange(insertAt, additions);
        }

        return _visualOrder.Select(id => byId[id]).ToList();
    }

    private void ResetVisualOrder() => _visualOrder.Clear();

    /// <summary>Cuántos hijos directos tiene cada elemento. Se rellena al reconstruir la
    /// lista para no recorrer _items una vez por fila al pintar (con miles de archivos eso
    /// convertía cada repintado en una operación cuadrática).</summary>
    private readonly Dictionary<Guid, int> _childCount = new();

    private int ChildCount(TransferItem item)
        => _childCount.TryGetValue(item.Id, out var count) ? count : 0;

    /// <summary>Un elemento y todo su contenido.</summary>
    private HashSet<Guid> BlockIds(TransferItem item) => BlockIds(item, ChildIndex(_items));

    private static HashSet<Guid> BlockIds(TransferItem item, Dictionary<Guid, List<TransferItem>> index)
    {
        var ids = new HashSet<Guid> { item.Id };
        foreach (var child in DescendantsWith(index, item)) ids.Add(child.Id);
        return ids;
    }

    /// <summary>
    /// Filas de la lista, en el orden en que se ven.
    ///
    /// El orden lo manda <see cref="_visualOrder"/>, que es una sola secuencia PLANA de
    /// archivos: cualquier archivo puede ir a cualquier sitio, aunque salga de otra
    /// carpeta. Las filas de carpeta no se colocan por su cuenta: son cabeceras que se
    /// dibujan delante de cada tramo seguido de archivos suyos. Por eso, si un archivo de
    /// «carpeta 2» se sube al medio de «carpeta 1», la lista enseña carpeta 1 con sus
    /// archivos, luego carpeta 2 con ese archivo, luego carpeta 1 otra vez con lo que
    /// quedaba y luego carpeta 2 con el resto — con las subcarpetas que hagan falta, para
    /// que nunca se pierda de vista de dónde sale cada archivo ni a dónde va.
    ///
    /// Aquí también se decide qué se ve: la vista («En cola» o «Finalizados») filtra los
    /// archivos, y las cabeceras aparecen solas cuando algún archivo suyo queda debajo.
    /// </summary>
    /// <summary>
    /// UNA FILA de la lista. No es lo mismo que un elemento: una carpeta partida en varios
    /// tramos sale UNA VEZ POR TRAMO («Carpeta», «Carpeta (continuación)»…) y cada tramo se
    /// pliega y se despliega por su cuenta.
    /// </summary>
    private sealed class RowPlan
    {
        public TransferItem Item = null!;
        /// <summary>Profundidad real en el árbol (la que manda la sangría).</summary>
        public int Depth;
        /// <summary>Cabecera de carpeta (una carpeta con contenido), no un archivo.</summary>
        public bool Header;
        /// <summary>Segundo, tercer… tramo de la misma carpeta: lleva «(continuación)».</summary>
        public bool Continuation;
        /// <summary>Este tramo está desplegado.</summary>
        public bool Expanded = true;
        /// <summary>Identidad del tramo: carpeta + número de tramo.</summary>
        public string Key = string.Empty;
        /// <summary>Solo cabeceras: el primer archivo del tramo que abre esta cabecera (su ancla al mover).</summary>
        public Guid? FirstId;
        /// <summary>La cabecera que contiene esta fila (null en el primer nivel).</summary>
        public RowPlan? Owner;
        /// <summary>Posición de la fila en la lista (-1 si ya no está).</summary>
        public int Index = -1;
        /// <summary>La fila del ListView que representa este tramo (la que se reutiliza al desplegar).</summary>
        public ListViewItem? Row;
        /// <summary>Niveles cuya línea vertical va pintada como RUTA (uno por bit).</summary>
        public int RouteMask;
        /// <summary>
        /// Niveles cuya línea de ruta SE ACABA en esta fila (aquí está el codo). La ruta
        /// baja en escalera: cada nivel muere en la fila de su hijo en vez de seguir
        /// bajando en paralelo al de dentro.
        /// </summary>
        public int RouteEnd;
        /// <summary>Niveles cuya línea de ruta ARRANCA en la mitad de esta fila.</summary>
        public int RouteStart;
        /// <summary>La fila es de la ruta marcada (el archivo y sus carpetas).</summary>
        public bool OnRoute;
        /// <summary>
        /// Esta fila es OTRO TRAMO de una carpeta de la ruta marcada: la continuación de
        /// la que está señalada, o el tramo del que esta es continuación. Se pinta más
        /// flojita que la ruta, pero se pinta: el usuario pidió ver de un vistazo que una
        /// carpeta partida sigue más abajo (o viene de más arriba).
        /// </summary>
        public bool SameBlock;
    }

    /// <summary>Las filas que se ven, en orden. _plan[i] es la fila i de la lista.</summary>
    private readonly List<RowPlan> _plan = new();

    /// <summary>De cada fila del ListView a su plan (para pintarla y para plegarla).</summary>
    private readonly Dictionary<ListViewItem, RowPlan> _planOf = new();

    /// <summary>
    /// Filas del ListView en MODO VIRTUAL. La fuente de verdad es _plan (una entrada por fila,
    /// en orden). El ListView pide cada fila por su índice y el ListViewItem solo se crea cuando
    /// hace falta (lo que se ve, lo seleccionado, lo enfocado). Una carpeta de 137.000 archivos
    /// no crea 137.000 objetos al desplegarse.
    /// </summary>
    private VirtualRowView _vrows => new(this);

    /// <summary>Vista de las filas del ListView: cada fila se crea al pedirla.</summary>
    private sealed class VirtualRowView : IEnumerable<ListViewItem>
    {
        private readonly MainForm _owner;
        public VirtualRowView(MainForm owner) => _owner = owner;
        public int Count => _owner._plan.Count;
        public ListViewItem this[int index] => _owner.RowOf(_owner._plan[index]);
        public IEnumerator<ListViewItem> GetEnumerator()
        {
            for (var i = 0; i < _owner._plan.Count; i++) yield return _owner.RowOf(_owner._plan[i]);
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Pila de llamadas de la fila 2.000 creada (diagnóstico de la prueba de lista grande).</summary>
    private string? _filaStack;

    /// <summary>ListViewItem de una entrada del plan (se crea la primera vez que hace falta).</summary>
    private ListViewItem RowOf(RowPlan entry)
    {
        if (entry.Row is null)
        {
            entry.Row = CreateRow(entry);
            _planOf[entry.Row] = entry;
            // Diagnóstico: quién crea filas en masa (lo publica la prueba de la lista grande).
            if (_planOf.Count == 2000 && _filaStack is null) _filaStack = Environment.StackTrace;
        }
        return entry.Row;
    }

    /// <summary>Primera fila de un elemento que sigue en la lista.</summary>
    private bool TryRowFor(Guid id, out ListViewItem row)
    {
        row = null!;
        if (!_rows.TryGetValue(id, out var entry) || !IsInPlan(entry)) return false;
        row = RowOf(entry);
        return true;
    }

    /// <summary>Cierto si la entrada sigue en el plan, en la posición que dice su Index.</summary>
    private bool IsInPlan(RowPlan entry)
        => entry.Index >= 0 && entry.Index < _plan.Count && ReferenceEquals(_plan[entry.Index], entry);

    /// <summary>Vacía la lista virtual: plan, filas, selección y tamaño.</summary>
    private void ResetVirtualRows()
    {
        _plan.Clear();
        _planOf.Clear();
        _rows.Clear();
        if (_list is null) return;
        _list.SelectedIndices.Clear();
        _list.VirtualListSize = 0;
    }

    /// <summary>
    /// Pone un plan ya ordenado como contenido de la lista. Numera las entradas, recuerda la
    /// primera fila de cada elemento y vuelve a registrar las filas que ya existían.
    /// </summary>
    private void SetPlan(List<RowPlan> ordered)
    {
        _plan.Clear();
        _plan.AddRange(ordered);
        _planOf.Clear();
        _rows.Clear();
        for (var i = 0; i < _plan.Count; i++)
        {
            var entry = _plan[i];
            entry.Index = i;
            if (entry.Row is not null) _planOf[entry.Row] = entry;
            _rows.TryAdd(entry.Item.Id, entry);
        }
        if (_list is not null) _list.VirtualListSize = _plan.Count;
    }

    /// <summary>
    /// Quita una fila del plan y de la lista, ajustando la selección a la nueva numeración.
    /// Mientras dura, el cambio de selección no refresca nada (lo hace quien llama).
    /// </summary>
    private void RemoveVirtualRowAt(int index)
    {
        if (index < 0 || index >= _plan.Count) return;
        var entry = _plan[index];
        // Una fila seleccionada que quedaba fuera de rango dejaba SelectedRows() vacío.
        var selected = _list.SelectedIndices.Cast<int>()
            .Where(i => i != index)
            .Select(i => i > index ? i - 1 : i)
            .ToList();
        _selectionSilence = true;
        try
        {
            _list.SelectedIndices.Clear();
            _plan.RemoveAt(index);
            if (entry.Row is not null) _planOf.Remove(entry.Row);
            entry.Index = -1;
            // Solo desde el punto cambiado: quitar de abajo arriba cuesta poco.
            for (var i = index; i < _plan.Count; i++) _plan[i].Index = i;
            _list.VirtualListSize = _plan.Count;
            foreach (var i in selected)
                if (i >= 0 && i < _plan.Count) _list.SelectedIndices.Add(i);
        }
        finally { _selectionSilence = false; }
    }

    /// <summary>Mientras es cierto, el cambio de selección no refresca botones ni resaltados (lo hace quien llama).</summary>
    private bool _selectionSilence;

    /// <summary>Posición de la fila en la lista (-1 si no está).</summary>
    private int RowPos(ListViewItem row)
        => _planOf.TryGetValue(row, out var entry) && IsInPlan(entry) ? entry.Index : -1;

    /// <summary>Filas seleccionadas. En modo virtual no se puede usar ListView.SelectedItems: se lee por índice.</summary>
    private List<ListViewItem> SelectedRows()
    {
        var rows = new List<ListViewItem>();
        if (_list is null) return rows;
        foreach (int index in _list.SelectedIndices)
            if (index >= 0 && index < _plan.Count) rows.Add(RowOf(_plan[index]));
        return rows;
    }

    private void SelectRow(ListViewItem row)
    {
        var p = RowPos(row);
        if (p >= 0) _list.SelectedIndices.Add(p);
    }

    /// <summary>
    /// Marca todas las filas con UN solo mensaje. Con 137.000 filas, marcarlas una a una era
    /// lento y creaba todas las filas del ListView.
    /// </summary>
    private void SelectAllRows()
    {
        if (_list is null || !_list.IsHandleCreated || _plan.Count == 0) return;
        var buffer = Marshal.AllocHGlobal(96);
        try
        {
            for (var offset = 0; offset < 96; offset += 4) Marshal.WriteInt32(buffer, offset, 0);
            Marshal.WriteInt32(buffer, 12, LVIS_SELECTED);
            Marshal.WriteInt32(buffer, 16, LVIS_SELECTED);
            SendMessage(_list.Handle, LVM_SETITEMSTATE, new IntPtr(-1), buffer);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        finally { Marshal.FreeHGlobal(buffer); }
        UpdateButtons();
        ShowSelectedError();
        UpdateHighlightChain();
    }

    private bool IsRowSelected(ListViewItem row)
    {
        var p = RowPos(row);
        return p >= 0 && _list.SelectedIndices.Contains(p);
    }

    /// <summary>
    /// Deja la fila a la vista (y lista para el foco del teclado). En modo virtual no se puede
    /// asignar «FocusedItem» a una fila: las filas son objetos temporales. Antes esta función
    /// se llamaba a sí misma (FocusRow(_list.Items[p])) y desbordaba la pila.
    /// </summary>
    private void FocusRow(ListViewItem row)
    {
        var p = RowPos(row);
        if (p < 0 || _list is null || !_list.IsHandleCreated) return;
        // Foco de verdad, por mensaje: solo se cambia el bit «enfocado» (no la selección).
        // LVITEM: mask(0), iItem(4), iSubItem(8), state(12), stateMask(16); el resto a cero.
        var buffer = Marshal.AllocHGlobal(96);
        try
        {
            for (var offset = 0; offset < 96; offset += 4) Marshal.WriteInt32(buffer, offset, 0);
            Marshal.WriteInt32(buffer, 12, LVIS_FOCUSED);
            Marshal.WriteInt32(buffer, 16, LVIS_FOCUSED);
            SendMessage(_list.Handle, LVM_SETITEMSTATE, new IntPtr(p), buffer);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        finally { Marshal.FreeHGlobal(buffer); }
        try { _list.EnsureVisible(p); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void RedrawRow(ListViewItem row)
    {
        var p = RowPos(row);
        if (p >= 0) try { _list.RedrawItems(p, p, false); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Tramos que el usuario ha plegado o desplegado UNO A UNO (clave del tramo →
    /// desplegado). Lo que no esté aquí sigue lo que diga la carpeta entera.
    /// </summary>
    private readonly Dictionary<string, bool> _blockState = new();

    private static string BlockKey(TransferItem folder, int ordinal) => folder.Id.ToString("N") + "#" + ordinal;

    private bool BlockExpanded(TransferItem folder, string key)
        => _blockState.TryGetValue(key, out var open) ? open : folder.IsExpanded;

    /// <summary>Olvida los tramos de carpetas que ya no están en la lista.</summary>
    private void PruneBlockState(Dictionary<Guid, TransferItem> byId)
    {
        if (_blockState.Count == 0) return;
        var dead = new List<string>();
        foreach (var key in _blockState.Keys)
        {
            var cut = key.IndexOf('#');
            if (cut > 0 && Guid.TryParse(key[..cut], out var id) && byId.ContainsKey(id)) continue;
            dead.Add(key);
        }
        foreach (var key in dead) _blockState.Remove(key);
    }

    /// <summary>Todos los tramos que hay ahora mismo de esa carpeta.</summary>
    private List<RowPlan> BlocksOf(TransferItem folder)
        => _plan.Where(row => row.Header && row.Item.Id == folder.Id).ToList();

    /// <summary>
    /// LAS FILAS, UNA A UNA, EN EL ORDEN EN QUE SE VEN.
    ///
    /// El orden lo mandan los ARCHIVOS: <see cref="_visualOrder"/> es una secuencia plana y
    /// cada archivo se queda exactamente donde lo haya dejado el usuario. Las carpetas no
    /// se colocan solas: son CABECERAS que se dibujan delante de cada tramo seguido de
    /// archivos suyos. Por eso, si un archivo de «carpeta 2» se sube al medio de
    /// «carpeta 1», la lista enseña:
    ///
    ///     carpeta 1              → sus primeros archivos
    ///     carpeta 2              → el archivo que se ha subido
    ///     carpeta 1 (continuación) → lo que quedaba de carpeta 1
    ///
    /// …con las subcarpetas que hagan falta y a cualquier profundidad. Cada tramo es un
    /// bloque independiente: se pliega y se despliega por su cuenta, y plegado sigue
    /// enseñando su cabecera (con su «(continuación)» si le toca), así que la lista se
    /// comporta igual extendida que contraída.
    ///
    /// Aquí también se decide qué se ve: la vista («En cola» o «Finalizados») filtra los
    /// archivos y las cabeceras aparecen solas cuando algún archivo suyo queda debajo.
    /// </summary>
    private List<RowPlan> BuildRowPlan()
    {
        var flat = VisualItems();
        var byId = new Dictionary<Guid, TransferItem>(flat.Count);
        foreach (var item in flat) byId[item.Id] = item;

        _childCount.Clear();
        foreach (var item in flat)
        {
            if (item.ParentId is not { } parentId) continue;
            _childCount[parentId] = (_childCount.TryGetValue(parentId, out var count) ? count : 0) + 1;
        }

        // La cadena de carpetas se calcula UNA vez por carpeta y la comparten sus archivos.
        // Antes se creaba una List y se subía por todos los padres por cada hoja: 137.000
        // archivos bajo una misma carpeta suponían 137.000 cadenas temporales idénticas.
        var folderPaths = new Dictionary<Guid, TransferItem[]>(Math.Min(flat.Count, 4096));
        var emptyPath = Array.Empty<TransferItem>();
        TransferItem[] FolderPath(Guid folderId)
        {
            if (folderPaths.TryGetValue(folderId, out var cached)) return cached;
            var pendingFolders = new Stack<TransferItem>();
            var currentId = folderId;
            var prefix = emptyPath;
            while (byId.TryGetValue(currentId, out var folder) && folder.Kind == ItemKind.Folder)
            {
                if (folderPaths.TryGetValue(currentId, out var conocido)) { prefix = conocido; break; }
                pendingFolders.Push(folder);
                if (folder.ParentId is not { } parentId
                    || !byId.TryGetValue(parentId, out var parent)
                    || parent.Kind != ItemKind.Folder)
                {
                    prefix = emptyPath;
                    break;
                }
                currentId = parentId;
            }
            while (pendingFolders.Count > 0)
            {
                var folder = pendingFolders.Pop();
                var path = new TransferItem[prefix.Length + 1];
                Array.Copy(prefix, path, prefix.Length);
                path[^1] = folder;
                folderPaths[folder.Id] = path;
                prefix = path;
            }
            return folderPaths.TryGetValue(folderId, out cached) ? cached : emptyPath;
        }
        TransferItem[] AncestorsOf(TransferItem item)
            => item.ParentId is { } parentId
               && byId.TryGetValue(parentId, out var parent)
               && parent.Kind == ItemKind.Folder
                ? FolderPath(parentId)
                : emptyPath;

        // Profundidad real de cada elemento (la que decide la sangría y la ruta de destino).
        foreach (var item in flat) item.Depth = AncestorsOf(item).Length;

        var plan = new List<RowPlan>(flat.Count);
        var stack = new List<RowPlan>();
        var blocks = new Dictionary<Guid, int>();
        var blocked = false;

        foreach (var item in flat)
        {
            // Las carpetas CON CONTENIDO no ocupan sitio por sí mismas: salen como cabecera
            // delante de cada tramo de archivos suyos.
            if (ChildCount(item) > 0) continue;
            if (ViewOf(item) != _queueView) continue;

            var chain = AncestorsOf(item);
            var common = 0;
            while (common < stack.Count && common < chain.Length && stack[common].Item.Id == chain[common].Id) common++;
            if (stack.Count > common) stack.RemoveRange(common, stack.Count - common);
            blocked = false;
            foreach (var open in stack) if (!open.Expanded) { blocked = true; break; }

            for (var level = common; level < chain.Length; level++)
            {
                var folder = chain[level];
                var ordinal = blocks.TryGetValue(folder.Id, out var seen) ? seen : 0;
                blocks[folder.Id] = ordinal + 1;
                var key = BlockKey(folder, ordinal);
                var header = new RowPlan
                {
                    Item = folder,
                    Depth = level,
                    Header = true,
                    Continuation = ordinal > 0,
                    Key = key,
                    FirstId = item.Id,
                    Expanded = BlockExpanded(folder, key),
                    Owner = stack.Count > 0 ? stack[^1] : null
                };
                if (!blocked)
                {
                    header.Index = plan.Count;
                    plan.Add(header);
                }
                stack.Add(header);
                if (!header.Expanded) blocked = true;
            }

            if (blocked) continue;
            plan.Add(new RowPlan
            {
                Item = item,
                Depth = item.Depth,
                Owner = stack.Count > 0 ? stack[^1] : null,
                Index = plan.Count
            });
        }

        PruneBlockState(byId);
        return plan;
    }

    /// <summary>Los elementos de las filas que se ven, en orden (las carpetas partidas se repiten).</summary>
    private List<TransferItem> OrderedTree() => BuildRowPlan().Select(row => row.Item).ToList();

    /// <summary>
    /// Las filas que de verdad ocupan sitio: los archivos (y las carpetas vacías). Las
    /// cabeceras no cuentan para subir y bajar, porque no tienen un sitio propio en el
    /// orden: aparecen donde hagan falta.
    /// </summary>
    private List<TransferItem> OrderedLeaves() => BuildRowPlan().Where(row => !row.Header).Select(row => row.Item).ToList();

    /// <summary>
    /// EN QUÉ PESTAÑA CAE CADA ARCHIVO. Son tres, no dos:
    ///   · «En cola»      → lo que falta: pendiente, midiéndose, copiándose o en pausa.
    ///   · «Finalizados»  → SOLO lo que se copió de verdad y entero.
    ///   · «Sin copiar»   → lo que, por lo que sea, NO se copió: fallos, cancelados y
    ///                      saltados (incluido lo que ya estaba en el destino).
    /// Antes lo saltado se colaba en «Finalizados» y parecía copiado; eso es justo lo que
    /// el usuario no quería: «que no vaya a finalizados».
    /// </summary>
    private static QueueView ViewOf(TransferItem item) => ContadoresDeCola.PestanaDe(item.State) switch
    {
        ContadoresDeCola.CuentaPestana.Finalizado => QueueView.Finished,
        ContadoresDeCola.CuentaPestana.SinCopiar => QueueView.Errors,
        _ => QueueView.Queued
    };

    /// <summary>
    /// ¿Este archivo ya salió de «En cola»? Sirve para recortar filas y para saber cuándo
    /// la lista ha terminado; lo que distingue «copiado» de «no copiado» es <see cref="ViewOf"/>.
    /// </summary>
    private static bool IsFinished(TransferItem item) => ViewOf(item) != QueueView.Queued;

    /// <summary>Cambia de pestaña sin perder la selección.</summary>
    private void SetQueueView(QueueView view)
    {
        if (_queueView == view) return;
        _queueView = view;
        RebuildRows();
        UpdateQueueViewButtons();
        UpdateFooter();
        UpdateButtons();
    }

    private void UpdateQueueViewButtons()
    {
        if (_viewQueueButton is null || _viewDoneButton is null || _viewErrorButton is null) return;
        // UNA sola pasada y una sola regla de reparto (ContadoresDeCola): cada archivo cae en una pestaña.
        var cuentas = ContadoresDeCola.Calcular(_items);
        var done = cuentas.Finalizados;
        var sinCopiar = cuentas.SinCopiar;
        var conError = cuentas.ConError;
        var pending = cuentas.EnCola;
        _viewQueueButton.Text = $"En cola ({pending})";
        _viewDoneButton.Text = $"Finalizados ({done})";
        // ═══ OMITIR NO ES FALLAR ═══
        // El usuario mandó saltarse los archivos repetidos y XoPy se los apuntó como
        // errores y los metió en una pestaña que se llamaba «Errores». Saltar un archivo
        // porque tú lo has pedido no es un fallo. La pestaña pasa a llamarse «Sin copiar»
        // —ahí está TODO lo que no llegó al destino: lo omitido, lo cancelado y lo que
        // falló— y solo se pinta de rojo si de verdad hay algún error dentro.
        var failed = sinCopiar;
        _viewErrorButton.Text = conError > 0
            ? $"Sin copiar ({sinCopiar}) · {conError} con error"
            : $"Sin copiar ({sinCopiar})";
        // La pestaña de errores solo se enseña cuando hay alguno: con la lista limpia no
        // tiene sentido ofrecer una pestaña que siempre está vacía.
        _viewErrorButton.Visible = failed > 0 || _queueView == QueueView.Errors;
        foreach (var (button, active) in new[]
                 {
                     (_viewQueueButton, _queueView == QueueView.Queued),
                     (_viewDoneButton, _queueView == QueueView.Finished),
                     (_viewErrorButton, _queueView == QueueView.Errors)
                 })
        {
            // Los errores llevan su propio color cuando están delante: enseñar «Errores (7)»
            // en el azul de siempre no decía que ahí hay algo que mirar.
            // Rojo solo si hay errores DE VERDAD; si solo hay omitidos, color normal.
            var esLaDeSinCopiar = ReferenceEquals(button, _viewErrorButton);
            var fondo = esLaDeSinCopiar && conError > 0 ? _palette.Danger : _palette.Accent;
            button.BackColor = active ? fondo : _palette.Raised;
            button.ForeColor = active ? Color.White : esLaDeSinCopiar && conError > 0
                ? _palette.Danger
                : _palette.Muted;
            button.FlatAppearance.BorderColor = active ? fondo : _palette.Border;
        }
    }

    /// <summary>
    /// Lo seleccionado, SIN repetir: una carpeta puede ocupar varias filas (una por tramo)
    /// y al seleccionarla se marcan todas, pero es un solo elemento.
    /// </summary>
    private List<TransferItem> SelectedItems()
    {
        // Se lee directamente del plan: no hace falta crear una fila de ListView por cada
        // elemento seleccionado (con Ctrl+A en 137.000 archivos eso eran 137.000 objetos).
        var items = new List<TransferItem>();
        if (_list is null) return items;
        foreach (int index in _list.SelectedIndices)
            if (index >= 0 && index < _plan.Count && _plan[index].Item is { } item) items.Add(item);
        return items.DistinctBy(item => item.Id).ToList();
    }

    private List<TransferItem> BasisItems()
    {
        var selected = SelectedItems();
        return selected.Count > 0 ? selected : RootItems();
    }

    private void RebuildRows() => RebuildRows(null, preserveTopItem: false);

    /// <summary>
    /// Una fila del plan tal como se pinta. Se factoriza para que la reconstrucción completa y
    /// el despliegue parcial creen exactamente la misma fila.
    /// </summary>
    private ListViewItem CreateRow(RowPlan entry)
    {
        var item = entry.Item;
        // Una carpeta partida sale una vez por tramo. Para que nadie crea que la
        // lista se ha duplicado, los tramos siguientes lo dicen.
        var label = entry.Continuation ? item.Name + "   (continuación)" : item.Name;
        return new ListViewItem(new[] { label, DestinationText(item), item.SizeText, item.StateText, string.Empty, string.Empty, string.Empty })
        {
            Tag = item,
            ToolTipText = entry.Continuation
                ? "Sigue la carpeta de más arriba: aquí van más archivos suyos.\nEste tramo se pliega y se despliega por su cuenta.\n" + BuildTooltip(item)
                : BuildTooltip(item)
        };
    }

    /// <summary>Identidad de una fila del plan: sirve para comparar el plan antes y después de desplegar.</summary>
    private static string PlanIdentity(RowPlan entry)
        => entry.Header ? "H" + entry.Key : "F" + entry.Item.Id.ToString("N");

    /// <summary>
    /// DESPLEGAR O PLEGAR SIN REHACER LA LISTA ENTERA. Con 137.000 filas, vaciar y volver a
    /// crear el ListView al pulsar una flecha dejaba la ventana «No responde» durante mucho
    /// tiempo. Aquí solo se quitan o se insertan las filas del tramo que cambia; las demás
    /// conservan su fila de Windows. Si algo no cuadra, se hace la reconstrucción completa.
    /// </summary>
    private void RebuildRowsInPlace()
    {
        if (_list is null) return;
        // 3.1.7: si no se puede hacer en su sitio, la reconstrucción completa también conserva la fila
        // visible (ancla). Antes usaba la posición por número y, al abrir una carpeta por encima de la
        // vista, la lista saltaba.
        if (!TryPatchRows()) RebuildRowsPreservingTopItem();
    }

    /// <summary>Cuántas veces se ha desplegado o plegado SIN reconstruir la lista (lo mira la prueba).</summary>
    private int _inPlaceUpdates;

    /// <summary>Por qué el último despliegue tuvo que reconstruir la lista entera (vacío si no hizo falta).</summary>
    private string _patchNote = string.Empty;

    private bool TryPatchRows()
    {
        // Solo modo virtual: las filas son objetos reutilizables por identidad. Se reutilizan las
        // filas que se quedan (las ya creadas) y solo se crean las nuevas cuando se piden.
        if (_list is null || !_list.VirtualMode) return false;
        var old = _plan.ToList();
        _patchNote = string.Empty;
        if (old.Count == 0) { _patchNote = "sin filas"; return false; }

        var ordered = BuildRowPlan();
        var oldRows = new Dictionary<string, ListViewItem>(old.Count);
        foreach (var entry in old)
        {
            if (entry.Row is null) continue;
            if (!oldRows.TryAdd(PlanIdentity(entry), entry.Row)) { _patchNote = "identidad repetida"; return false; }
        }
        var newIds = ordered.Select(PlanIdentity).ToArray();
        if (new HashSet<string>(newIds).Count != newIds.Length) { _patchNote = "identidad repetida"; return false; }

        var scrollPosition = CaptureScrollPosition();
        var selected = SelectedRows();
        ListViewItem? focused = null;
        try { focused = _list.FocusedItem; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        foreach (var entry in ordered)
            entry.Row = oldRows.TryGetValue(PlanIdentity(entry), out var previous) ? previous : null;

        // Las filas cambian de posición: la selección vuelve a las mismas filas (no a sus índices).
        _selectionSilence = true;
        try
        {
            _list.SelectedIndices.Clear();
            SetPlan(ordered);
        }
        finally { _selectionSilence = false; }
        foreach (var row in selected) SelectRow(row);
        if (focused is not null && RowPos(focused) >= 0) FocusRow(focused);

        _inPlaceUpdates++;
        RefreshFolders(true);
        _finishedCount = _items.Count(item => item.Kind != ItemKind.Folder && IsFinished(item));
        UpdateHashColumns();
        ResizeColumns();
        RestoreScroll(scrollPosition, null, preserveTopItem: true);
        SyncRows();
        UpdateQueueViewButtons();
        UpdateScrollCover();
        RefreshHighlightAfterRebuild();
        return true;
    }

    /// <summary>
    /// Vuelve a pintar la lista. <paramref name="keepVisible"/> es el elemento que acaba de
    /// moverse: la vista NO salta a otra parte (se conserva la posición de desplazamiento) y
    /// solo se desplaza si ese elemento se ha quedado fuera de la pantalla.
    /// </summary>
    /// <summary>Cuántas veces se ha repintado la lista ENTERA (para medir el parpadeo).</summary>
    private int _rebuildCount;

    private void RebuildRows(Guid? keepVisible) => RebuildRows(keepVisible, preserveTopItem: false);

    /// <summary>Repinta una actualización automática manteniendo anclada la fila visible.</summary>
    private void RebuildRowsPreservingTopItem() => RebuildRows(null, preserveTopItem: true);

    private void RebuildRows(Guid? keepVisible, bool preserveTopItem)
    {
        if (_list is null) return;
        // BeginUpdate es contable y anidable. AddRange tiene su propio BeginUpdate/EndUpdate;
        // el bloqueo exterior evita que ese EndUpdate encienda el dibujo en mitad del rebuild.
        _list.BeginUpdate();
        try { RebuildRowsCore(keepVisible, preserveTopItem); }
        catch (Exception ex)
        {
            // Antes un fallo aquí dejaba la lista EN BLANCO sin decir nada (los archivos seguían en
            // la cola y solo volvían al cambiar de pestaña). Ahora queda registrado; SyncRows lo rehace.
            FileLog.Write("Error al repintar la lista: " + ex);
            _repaintPending = true;
            _lastFullRepaint = 0;
        }
        finally { _list.EndUpdate(); }
    }

    private void RebuildRowsCore(Guid? keepVisible, bool preserveTopItem)
    {
        if (_list is null) return;
        _rebuildCount++;
        _rowsGeneration++;
        // Lo marcado y lo enfocado se leen por índice ANTES de reconstruir: no hace falta crear filas.
        var selectedIds = _list.SelectedIndices.Cast<int>()
            .Where(i => i >= 0 && i < _plan.Count)
            .Select(i => _plan[i].Item.Id)
            .ToHashSet();
        var previouslyFocusedId = (_list.FocusedItem?.Tag as TransferItem)?.Id;
        if (keepVisible is { } keptId) selectedIds.Add(keptId);
        var focusId = keepVisible ?? previouslyFocusedId;

        // En una actualización automática se conserva la fila visible, no solo su número:
        // al completarse archivos delante de ella, las filas se insertan o salen y ese índice
        // pasa a apuntar a otro elemento. En un reordenamiento manual sí se conserva el índice
        // para no perseguir al archivo que el usuario acaba de mover.
        var scrollPosition = CaptureScrollPosition();

        // Árbol: CARPETA → SUBCARPETA → ARCHIVO. Cada fila se dibuja con la sangría de su
        // profundidad y las carpetas se pueden plegar. Las filas NO se crean aquí: solo se
        // crea el plan. El ListView pide cada fila cuando la dibuja (RetrieveVirtualItem).
        ResetVirtualRows();
        SetPlan(BuildRowPlan());

        // Lo marcado vuelve a estar marcado: se marca por índice, sin crear las filas.
        for (var i = 0; i < _plan.Count; i++)
            if (selectedIds.Contains(_plan[i].Item.Id)) _list.SelectedIndices.Add(i);

        // Reordenar no debe dejar la fila seleccionada sin foco: de lo contrario la
        // siguiente tecla ↑/↓ actúa en otra parte o parece que se perdió la selección.
        if (focusId is { } focus && TryRowFor(focus, out var focusedRow))
        {
            FocusRow(focusedRow);
            try { _list.Focus(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        RefreshFolders(true);
        // Se apunta aquí cuántos hay terminados: si no, SyncRows creería que la vista ha
        // cambiado y volvería a llamar a RebuildRows (trabajo doble en cada repaso).
        _finishedCount = _items.Count(item => item.Kind != ItemKind.Folder && IsFinished(item));
        UpdateHashColumns();
        // Al pasar de lista vacía a con filas se reparte de nuevo el alto: ResizeColumns es
        // quien devuelve la fila del ListView a Percent y, si no, las filas no se ven.
        ResizeColumns();
        RestoreScroll(scrollPosition, keepVisible, preserveTopItem);
        // Actualizar después de restaurar el scroll asegura que el repaso barato alcance
        // las filas que el usuario está mirando, no las que habían quedado arriba mientras
        // Windows recibía las filas nuevas.
        SyncRows();
        UpdateQueueViewButtons();
        UpdateScrollCover();
        // El resaltado de la ruta depende de en qué fila ha quedado cada cosa: al rehacer
        // las filas hay que volver a calcularlo o se queda señalando las de antes.
        RefreshHighlightAfterRebuild();
    }

    /// <summary>
    /// Ancla de la vista. Un archivo se busca por su id. Una CABECERA de carpeta se busca por la clave de
    /// su tramo (carpeta + número de tramo): con orden por tamaño una carpeta aparece en varios tramos, y
    /// buscarla por id llevaba la vista al primer tramo, que suele estar arriba del todo.
    /// </summary>
    private readonly record struct ScrollAnchor(Guid ItemId, int Offset, string? HeaderKey = null);
    private sealed record ListScrollPosition(int TopIndex, int RowHeight, List<ScrollAnchor> Anchors);

    /// <summary>
    /// Guarda la primera fila visible y varias filas de respaldo. Si durante una actualización
    /// desaparece la primera (porque acaba de copiarse), se ancla la siguiente que siga en la
    /// vista, en vez de dejar el mismo índice apuntando a un archivo distinto.
    /// </summary>
    private ListScrollPosition CaptureScrollPosition()
    {
        if (_list is null || _list.Items.Count == 0)
            return new(0, Math.Max(1, _list?.Font.Height ?? 1), new List<ScrollAnchor>());

        var count = _list.Items.Count;
        var top = Math.Clamp(CurrentTopIndex(), 0, count - 1);
        var rowHeight = _list.GetItemRect(top).Height;
        if (rowHeight <= 0) rowHeight = _list.Font.Height + 4;
        rowHeight = Math.Max(1, rowHeight);
        var visible = Math.Max(1, _list.ClientSize.Height / rowHeight);
        var end = Math.Min(count, top + visible + 20);
        var anchors = new List<ScrollAnchor>();
        var folderFallbacks = new List<ScrollAnchor>();
        var seen = new HashSet<Guid>();

        for (var index = top; index < end; index++)
        {
            var row = _list.Items[index];
            if (row.Tag is not TransferItem item || !seen.Add(item.Id)) continue;
            if (_planOf.TryGetValue(row, out var plan) && plan.Header)
                folderFallbacks.Add(new ScrollAnchor(item.Id, index - top, plan.Key));
            else
                anchors.Add(new ScrollAnchor(item.Id, index - top));
        }

        // LA FILA DE ARRIBA VA PRIMERA, con desplazamiento 0. Antes el ancla era la primera FILA de la ventana con su
        // distancia a la fila de arriba: si al desplegar una carpeta se insertaban filas ENTRE la de arriba y esa, la
        // distancia cambiaba y la vista saltaba (fallo de «orden por tamaño», vuelta al desplegar). Ahora lo que se
        // inserte o quite debajo o encima de la fila de arriba no la mueve; el resto de anclas queda de respaldo.
        if (_list.Items[top].Tag is TransferItem topItem)
        {
            if (_planOf.TryGetValue(_list.Items[top], out var topPlan) && topPlan.Header)
                anchors.Insert(0, new ScrollAnchor(topItem.Id, 0, topPlan.Key));
            else if (anchors.Count == 0 || anchors[0].ItemId != topItem.Id)
                anchors.Insert(0, new ScrollAnchor(topItem.Id, 0));
        }

        // Los archivos/carpeta vacía no se duplican como filas; se prefieren sobre una
        // cabecera de carpeta, que puede tener varios tramos y cambiar al filtrar la vista.
        if (anchors.Count == 0) anchors = folderFallbacks;
        return new(top, rowHeight, anchors);
    }

    /// <summary>
    /// Devuelve la lista a su posición. En actualizaciones automáticas conserva el elemento
    /// visible (y su altura en pantalla); en reordenamientos manuales conserva el índice para
    /// no perseguir al archivo que el usuario acaba de mover.
    /// </summary>
    /// <summary>Último desplazamiento aplicado al reconstruir (lo leen las pruebas de la vista).</summary>
    private string _ultimaRestauracion = string.Empty;

    /// <summary>Último intento de desplazamiento (ScrollToRow): índices, alturas y resultado (lo lee la prueba).</summary>
    private string _ultimoScroll = string.Empty;

    /// <summary>Fila a la que desplazar cuando la lista vuelva a verse (-1: nada pendiente).</summary>
    private int _scrollPendiente = -1;

    private void RestoreScroll(ListScrollPosition position, Guid? keepVisible, bool preserveTopItem)
    {
        if (_list is null || _list.Items.Count == 0) return;
        var wanted = position.TopIndex;
        var resuelta = "ninguna";
        if (preserveTopItem)
        {
            foreach (var anchor in position.Anchors)
            {
                if (anchor.HeaderKey is { } headerKey)
                {
                    var cabecera = _plan.FirstOrDefault(entry => entry.Header && entry.Key == headerKey);
                    if (cabecera is null || !IsInPlan(cabecera)) { resuelta = "cabecera-no"; continue; }
                    wanted = cabecera.Index - anchor.Offset;
                    resuelta = "cabecera";
                    break;
                }
                if (!TryRowFor(anchor.ItemId, out var anchoredRow)) { resuelta = "archivo-no"; continue; }
                wanted = RowPos(anchoredRow) - anchor.Offset;
                resuelta = "archivo";
                break;
            }
        }
        wanted = Math.Clamp(wanted, 0, _list.Items.Count - 1);
        _ultimaRestauracion = $"anclas={position.Anchors.Count},resuelta={resuelta},top_previo={position.TopIndex},wanted={wanted}";
        ScrollToRow(wanted, position.RowHeight);
        _ultimaRestauracion += $",top_tras={CurrentTopIndex()}";

        if (keepVisible is null) return;
        if (!TryRowFor(keepVisible.Value, out var row)) return;
        try
        {
            var first = CurrentTopIndex();
            var visible = Math.Max(1, _list.ClientSize.Height / Math.Max(1, position.RowHeight) - 1);
            var pos = RowPos(row);
            if (pos >= first && pos <= first + visible - 1) return;
            // La fila movida se ha salido de la pantalla: se desplaza LO JUSTO para verla,
            // sin EnsureVisible, que ignora el cambio mientras el ListView está bloqueado.
            var destino = pos < first ? pos : pos - visible + 1;
            ScrollToRow(Math.Clamp(destino, 0, _list.Items.Count - 1), position.RowHeight);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Primera fila visible según el propio control (vale con el dibujo detenido).</summary>
    private int CurrentTopIndex()
    {
        if (_list is null || !_list.IsHandleCreated) return 0;
        try { return Math.Max(0, (int)SendMessage(_list.Handle, LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero)); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return 0; }
    }

    /// <summary>Desplaza la lista por píxeles sin dibujar, y corrige el índice tras el movimiento.</summary>
    private void ScrollToRow(int index, int rowHeight = 0)
    {
        if (_list is null || _list.Items.Count == 0) return;
        var target = Math.Clamp(index, 0, _list.Items.Count - 1);
        _ultimoScroll = $"pedido={target}";
        // Con la lista escondida (vista reducida) no hay sobre qué desplazar: el control tiene
        // un cliente de 1 píxel y deja la vista donde no toca. Se guarda la fila pedida y se
        // aplica cuando la lista vuelve a verse (ApplyCompactView, tras SyncRows).
        // Se mira el modo (vista reducida), no Visible: Visible también es falso si la ventana entera está
        // oculta, y entonces el desplazamiento se aplazaría sin que nadie lo recuperara.
        if (_compactView) { _scrollPendiente = target; _ultimoScroll += ",oculta"; return; }
        _scrollPendiente = -1;
        try
        {
            if (!_list.IsHandleCreated) { _list.TopItem = _list.Items[target]; _ultimoScroll += ",sinHandle"; return; }
            var height = rowHeight > 0 ? rowHeight : _list.GetItemRect(0).Height;
            if (height <= 0) height = _list.Font.Height + 4;
            height = Math.Max(1, height);
            _ultimoScroll += $",alto={height},visible={_list.Visible},cliente={_list.ClientSize.Height}";

            // Bounds puede valer cero mientras se rehace el ListView con el dibujo bloqueado.
            // Se usa la altura guardada antes del vaciado y se comprueba el resultado real del
            // mensaje: una corrección cubre los redondeos del control y las filas parciales.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var actual = Math.Clamp(CurrentTopIndex(), 0, _list.Items.Count - 1);
                if (actual == target) return;
                var delta = (long)(target - actual) * height;
                var pixels = (int)Math.Clamp(delta, int.MinValue, int.MaxValue);
                SendMessage(_list.Handle, LVM_SCROLL, IntPtr.Zero, new IntPtr(pixels));
                var after = Math.Clamp(CurrentTopIndex(), 0, _list.Items.Count - 1);
                _ultimoScroll += $",intento{attempt}:{actual}->{after}";
                if (after == target || after == actual) break;
            }
            // Si el mensaje no ha dejado la vista donde se pidió (el control aún no ha pintado o ha
            // recortado el movimiento), se fija la primera fila directamente.
            if (Math.Clamp(CurrentTopIndex(), 0, _list.Items.Count - 1) != target)
            {
                _list.TopItem = _list.Items[target];
                _ultimoScroll += $",topItem->{Math.Clamp(CurrentTopIndex(), 0, _list.Items.Count - 1)}";
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            _ultimoScroll += ",error:" + errorIgnorado.GetType().Name;
            try { _list.TopItem = _list.Items[target]; } catch (Exception errorFijar) { Ignorados.Registrar(errorFijar); }
        }
    }

    /// <summary>Cuántos archivos hay terminados. Si cambia, hay que repintar la lista.</summary>
    private int _finishedCount = -1;

    /// <summary>
    /// Quita de la vista «En cola» las filas de lo que ya se ha copiado (y las carpetas que
    /// se quedan sin nada pendiente). No toca la posición de desplazamiento ni los datos:
    /// esos archivos siguen en la lista, solo que ahora se ven en «Finalizados».
    /// </summary>
    private void TrimFinishedRows()
    {
        if (_list is null || _queueView != QueueView.Queued) return;

        var byId = new Dictionary<Guid, TransferItem>(_items.Count);
        foreach (var item in _items) byId[item.Id] = item;

        var remove = new List<RowPlan>();
        var keepFolders = new HashSet<Guid>();
        foreach (var entry in _plan)
        {
            var item = entry.Item;
            if (item.Kind == ItemKind.Folder) continue;
            if (IsFinished(item)) { remove.Add(entry); continue; }

            // Este archivo sigue pendiente: todas las carpetas por encima de él se quedan.
            var parent = item.ParentId;
            var guard = 0;
            while (parent is not null && guard++ < 64)
            {
                if (!keepFolders.Add(parent.Value)) break;
                parent = byId.TryGetValue(parent.Value, out var upper) ? upper.ParentId : null;
            }
        }
        if (remove.Count == 0) return;

        foreach (var entry in _plan)
        {
            var folder = entry.Item;
            if (folder.Kind != ItemKind.Folder) continue;
            if (keepFolders.Contains(folder.Id)) continue;
            // Una carpeta vacía no depende de sus hijos: sigue su propio estado.
            if (ChildCount(folder) == 0 && !IsFinished(folder)) continue;
            remove.Add(entry);
        }

        // ═══ MUCHAS FILAS DE GOLPE: SE REHACE, NO SE QUITAN UNA A UNA ═══
        // A partir de doscientas, sale mucho más barato rehacer la lista entera —y eso ya va
        // con freno: como mucho una vez por segundo—.
        if (remove.Count > 200)
        {
            _repaintPending = true;
            return;
        }

        var scrollPosition = CaptureScrollPosition();
        _list.BeginUpdate();
        try
        {
            // De atrás hacia delante y por posición.
            var fuera = new HashSet<RowPlan>(remove);
            for (var index = _plan.Count - 1; index >= 0; index--)
                if (fuera.Contains(_plan[index])) RemoveVirtualRowAt(index);

            // Al retirar los archivos ya copiados puede quedarse una cabecera de carpeta sin
            // nada debajo (su tramo se ha vaciado). Se quita de abajo arriba, que así caen
            // también las carpetas que solo contenían a esa.
            for (var index = _plan.Count - 1; index >= 0; index--)
            {
                var folder = _plan[index].Item;
                if (folder.Kind != ItemKind.Folder || ChildCount(folder) == 0) continue;
                var next = index + 1 < _plan.Count ? _plan[index + 1].Item : null;
                if (next is null || next.Depth <= folder.Depth) RemoveVirtualRowAt(index);
            }

            // Tras eliminar filas, reconstruir el índice por elemento (una carpeta puede
            // tener varias cabeceras) antes de devolver el scroll a su ancla.
            RebuildRowLookup();
            RestoreScroll(scrollPosition, keepVisible: null, preserveTopItem: true);
        }
        finally { _list.EndUpdate(); }

        // Al quitar filas cambian TODAS las posiciones: el resaltado de la ruta se apoya en
        // ellas, así que se vuelve a calcular una vez, con la lista ya estable.
        RefreshHighlightAfterRebuild();
        UpdateQueueViewButtons();
        UpdateScrollCover();
    }

    /// <summary>Reconstruye el índice de la primera fila de cada elemento que sigue en la lista.</summary>
    private void RebuildRowLookup()
    {
        _rows.Clear();
        for (var i = 0; i < _plan.Count; i++) _rows.TryAdd(_plan[i].Item.Id, _plan[i]);
    }

    /// <summary>Reloj del último repintado completo en la vista «Finalizados».</summary>
    private long _lastFullRepaint;
    private bool _repaintPending;

    /// <summary>Último rehacer por lista vacía con archivos en cola (con freno: una vez cada 5 s).</summary>
    private long _lastEmptyRepair;

    private void SyncRows()
    {
        if (_list is null || !IsHandleCreated) return;
        RefreshFolders();

        // RED DE SEGURIDAD: lista VACÍA con archivos pendientes en «En cola». Se rehace (con freno)
        // y queda anotado en el registro, para no volver a ver la cola en blanco sin explicación.
        if (_queueView == QueueView.Queued && _list.Items.Count == 0
            && Environment.TickCount64 - _lastEmptyRepair > 5000
            && _items.Any(item => item.Kind != ItemKind.Folder && ViewOf(item) == QueueView.Queued))
        {
            _lastEmptyRepair = Environment.TickCount64;
            FileLog.Write("En cola: la lista salió vacía con archivos pendientes; se vuelve a pintar.");
            _repaintPending = true;
            _lastFullRepaint = 0;
        }

        // Los archivos que terminan SALEN de la vista «En cola» y aparecen en «Finalizados»
        // en cuanto se completan, sin esperar a que acabe la copia entera.
        var finished = 0;
        foreach (var item in _items)
            if (item.Kind != ItemKind.Folder && IsFinished(item)) finished++;
        if (finished != _finishedCount)
        {
            _finishedCount = finished;
            // En «Finalizados» ENTRAN filas nuevas: hay que rehacer la lista. En «En cola»
            // solo SALEN, y quitarlas una a una es mucho más barato que reconstruirlo todo
            // en cada archivo terminado (con miles de archivos eso se arrastraba).
            if (_queueView != QueueView.Queued) _repaintPending = true;
            else TrimFinishedRows();
        }

        // ══════════ EL PARPADEO ══════════
        // Rehacer la lista entera borra las filas y las vuelve a crear: la pantalla se
        // queda un instante en blanco. Con mil archivos pequeños eso pasaba varias veces
        // por segundo y la lista no paraba de pestañear. Ahora, mientras la copia corre,
        // los repintados completos se agrupan: como mucho uno por segundo, y el último en
        // cuanto la copia termina (ahí ya no molesta y deja la lista exacta).
        if (_repaintPending)
        {
            var ahora = Environment.TickCount64;
            if (!AnyEngineRunning || ahora - _lastFullRepaint > 1000)
            {
                _lastFullRepaint = ahora;
                _repaintPending = false;
                RebuildRowsPreservingTopItem();
                return;
            }
        }

        // Y lo que sí se hace en cada repaso es barato: se comparan los textos, se apunta
        // lo que ha cambiado DE VERDAD y solo se vuelven a pintar esas filas. Si no ha
        // cambiado nada, no se toca la lista (antes se la congelaba y se la descongelaba
        // tres veces por segundo, y eso ya la obligaba a repintarse entera).
        var cambios = new List<(ListViewItem.ListViewSubItem Sub, string Text)>();
        var dirty = new List<ListViewItem>();

        void Apuntar(ListViewItem row, int column, string text)
        {
            var sub = row.SubItems[column];
            if (string.Equals(sub.Text, text, StringComparison.Ordinal)) return;
            cambios.Add((sub, text));
            if (dirty.Count == 0 || dirty[^1] != row) dirty.Add(row);
        }

        // ═══════════ SOLO SE REPASA LO QUE SE VE ═══════════
        // Esto es lo que dejaba a XoPy «No responde» con una carpeta grande. El repaso se
        // da TRES VECES POR SEGUNDO, y repasaba TODAS las filas: con 137.000 archivos eran
        // casi un millón de textos recalculados por segundo en el hilo de la ventana, que
        // es el mismo que tiene que atender los clics… y el que reparte el trabajo de la
        // copia. De ahí lo de «se bloquea» y lo de «copia cuatro veces más lento que
        // Windows».
        // De una lista de 137.000 filas el usuario ve treinta. Las demás no hace falta
        // tocarlas: cuando desplaza la lista, el siguiente repaso (un tercio de segundo
        // después) pone al día las que hayan entrado en pantalla.
        var desde = 0;
        var hasta = _list.Items.Count - 1;
        if (_list.Items.Count > 200)
        {
            var alto = Math.Max(1, _list.GetItemRect(0).Height);
            var caben = Math.Max(10, _list.ClientSize.Height / alto);
            desde = Math.Clamp(CurrentTopIndex() - 10, 0, Math.Max(0, _list.Items.Count - 1));
            hasta = Math.Clamp(desde + caben + 20, 0, _list.Items.Count - 1);
        }
        for (var indice = desde; indice <= hasta; indice++)
        {
            var row = _list.Items[indice];
            if (row.Tag is not TransferItem item) continue;
            var state = item.StateText;
            if (item.Kind == ItemKind.Folder && item.State is ItemState.Pending or ItemState.Measuring)
            {
                var count = ChildCount(item);
                if (count > 0) state += $" · {count}";
            }
            Apuntar(row, 1, DestinationText(item));
            Apuntar(row, 2, item.SizeText);
            Apuntar(row, 3, state);
            Apuntar(row, 4, $"{RowPercent(item):0} %");
            Apuntar(row, 5, item.HashSource ?? string.Empty);
            Apuntar(row, 6, item.HashTarget ?? string.Empty);
        }

        if (cambios.Count == 0)
        {
            // Aunque no cambie ningún texto, la barra de la fila en curso avanza: se
            // refresca solo esa fila, no la lista entera.
            if (!ViewEngine.IsRunning) return;
            for (var indice = desde; indice <= hasta; indice++)
            {
                if (_list.Items[indice].Tag is TransferItem running && running.State == ItemState.Running)
                {
                    try { _list.RedrawItems(indice, indice, false); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                }
            }
            return;
        }

        // Más de 40 filas cambiadas a la vez: sale más barato congelar la lista, cambiarlo
        // todo de golpe y repintarla entera (pasa al empezar y al terminar una copia).
        var muchas = dirty.Count > 40;
        if (muchas) _list.BeginUpdate();
        try
        {
            foreach (var (sub, text) in cambios) sub.Text = text;
            // El texto del ratón solo se rehace en las filas que han cambiado. Construirlo
            // para las tres mil filas tres veces por segundo tenía ocupado a tiempo
            // completo el hilo de la ventana: por eso la cabecera parecía congelada
            // mientras se copiaban carpetas con muchos archivos.
            foreach (var row in dirty)
            {
                if (row.Tag is not TransferItem item) continue;
                var tooltip = BuildTooltip(item);
                if (!string.Equals(row.ToolTipText, tooltip, StringComparison.Ordinal)) row.ToolTipText = tooltip;
            }
        }
        finally
        {
            if (muchas) _list.EndUpdate();
        }

        if (!muchas)
            foreach (var row in dirty)
            {
                RedrawRow(row);
            }
    }

    /// <summary>
    /// Carpeta real a la que irá (o fue) este elemento: destino elegido + ruta relativa
    /// dentro de la carpeta de origen. Las carpetas muestran su carpeta contenedora.
    /// </summary>
    /// <summary>
    /// Copia a cada elemento la carpeta propia que hereda de su carpeta padre. El motor solo conoce
    /// los padres mientras la tanda que los trae está en marcha: una tanda SIGUIENTE (la que arranca
    /// cuando la anterior termina) no los trae, y sus archivos caían en la carpeta de la lista.
    /// Así cada elemento lleva la suya y el motor la lee directamente. Una pasada con diccionario.
    /// </summary>
    private void MaterializeOwnRoots(IEnumerable<TransferItem> items)
    {
        var todos = items.ToList();
        var porId = new Dictionary<Guid, TransferItem>(todos.Count);
        foreach (var item in todos) porId.TryAdd(item.Id, item);
        foreach (var item in todos)
        {
            if (!string.IsNullOrWhiteSpace(item.DestinationRoot) || item.ParentId is null) continue;
            string? propia = null;
            var cursor = item;
            for (var guard = 0; cursor is not null && guard < 64; guard++)
            {
                if (!string.IsNullOrWhiteSpace(cursor.DestinationRoot)) { propia = cursor.DestinationRoot; break; }
                if (cursor.ParentId is null) break;
                cursor = porId.TryGetValue(cursor.ParentId.Value, out var padre) ? padre : null;
            }
            if (!string.IsNullOrWhiteSpace(propia)) item.DestinationRoot = propia;
        }
    }

    /// <summary>
    /// Carpeta de destino propia del elemento: la suya o la de su carpeta padre (subiendo por
    /// ParentId). Null = usa la de la lista. Es la misma regla que usa el motor (RootFor).
    /// </summary>
    private string? OwnRootOf(TransferItem item) => OwnRootWith(item, null);

    /// <summary>
    /// Igual que OwnRootOf, pero los padres se buscan en un índice por id (ver BuildItemIndex). Sin índice
    /// se recorría _items ENTERO por cada nivel de profundidad: con miles de archivos cada fila costaba
    /// millones de comparaciones, y como el ancho de columnas mira todas las filas, la ventana se
    /// quedaba «No responde» en cada repintado.
    /// </summary>
    private string? OwnRootWith(TransferItem item, Dictionary<Guid, TransferItem>? index)
    {
        var cursor = item;
        for (var guard = 0; cursor is not null && guard < 64; guard++)
        {
            if (!string.IsNullOrWhiteSpace(cursor.DestinationRoot)) return cursor.DestinationRoot;
            if (cursor.ParentId is null) return null;
            var parentId = cursor.ParentId.Value;
            cursor = index is not null
                ? (index.TryGetValue(parentId, out var padre) ? padre : null)
                : _items.FirstOrDefault(candidate => candidate.Id == parentId);
        }
        return null;
    }

    /// <summary>Índice por id de una lista de elementos (si un id se repite, gana el primero).</summary>
    private static Dictionary<Guid, TransferItem> BuildItemIndex(IEnumerable<TransferItem> items)
    {
        var index = new Dictionary<Guid, TransferItem>();
        foreach (var item in items) index.TryAdd(item.Id, item);
        return index;
    }

    private Dictionary<Guid, TransferItem>? _displayIndex;
    private int _displayIndexCount = -1;
    private int _displayIndexGeneration = -1;
    /// <summary>Sube en cada reconstrucción de filas: el índice de lo que se MUESTRA se rehace entonces.</summary>
    private int _rowsGeneration;

    /// <summary>
    /// Índice de _items para textos de pantalla (destino de cada fila). Se rehace si cambia el número de
    /// elementos o se reconstruyen las filas. Solo se usa para mostrar: lo que se ESCRIBE usa un índice nuevo.
    /// </summary>
    private Dictionary<Guid, TransferItem> DisplayIndex()
    {
        if (_displayIndex is null || _displayIndexCount != _items.Count || _displayIndexGeneration != _rowsGeneration)
        {
            _displayIndex = BuildItemIndex(_items);
            _displayIndexCount = _items.Count;
            _displayIndexGeneration = _rowsGeneration;
        }
        return _displayIndex;
    }

    /// <summary>
    /// FIJA EL DESTINO A LOS ELEMENTOS QUE AÚN NO LO TIENEN. Cada elemento copia a la carpeta con la que
    /// entró en la lista y ya no cambia cuando luego cambian el cuadro de destino o la lista. Antes el motor
    /// usaba la carpeta de ARRANQUE y la pantalla la de AHORA: lo que ponía «Destino» no era lo que se escribía.
    /// </summary>
    internal static void PinUnpinnedItems(IEnumerable<TransferItem> items, string? destination)
    {
        if (string.IsNullOrWhiteSpace(destination)) return;
        var limpio = destination.Trim();
        foreach (var item in items)
        {
            if (item.State == ItemState.Completed || !string.IsNullOrWhiteSpace(item.DestinationRoot)) continue;
            // En espera: no hereda el destino de la lista (ver EsperaDestino).
            if (item.EsperaDestino) continue;
            item.DestinationRoot = limpio;
        }
    }

    /// <summary>
    /// EN ESPERA (3.1.8): lo que está en la lista, sin carpeta propia y sin completar, queda sin destino hasta que
    /// el usuario elija el suyo. Así no hereda la carpeta ni la acción de lo añadido después. «excepto» es lo
    /// recién añadido: no se toca.
    /// </summary>
    internal static void EsperarPendientesSinCarpeta(IEnumerable<TransferItem> items, ICollection<Guid>? excepto = null)
    {
        foreach (var item in items)
        {
            if (item.State == ItemState.Completed || !string.IsNullOrWhiteSpace(item.DestinationRoot)) continue;
            if (excepto is not null && excepto.Contains(item.Id)) continue;
            item.EsperaDestino = true;
        }
    }

    /// <summary>Pendiente y sin carpeta propia: sigue al destino de la lista (lo que se copia a «donde diga la lista»).</summary>
    internal static bool PendienteSinCarpeta(TransferItem item) =>
        item.State != ItemState.Completed && string.IsNullOrWhiteSpace(item.DestinationRoot);

    /// <summary>Ids de lo que hay en la lista ahora y no estaba en «antes».</summary>
    internal static HashSet<Guid> NuevosDesde(TransferList list, HashSet<Guid> antes) =>
        list.Items.Select(item => item.Id).Where(id => !antes.Contains(id)).ToHashSet();

    /// <summary>
    /// Fija la carpeta de una lista DESPUÉS de añadirle elementos («nuevos» = lo recién añadido).
    /// REGLA (3.1.7, corrección): lo que ya estaba en la lista y no tenía carpeta propia no puede
    /// heredar ni la carpeta ni la acción de lo añadido después.
    /// · Lista en marcha, o lista SIN destino con pendientes sin carpeta: lo nuevo lleva SU carpeta
    ///   y la lista no cambia. Lo anterior sigue sin carpeta y la pedirá al copiar.
    /// · Lista con destino: lo anterior se fija a ese destino y la lista pasa a la carpeta nueva.
    /// · Lista sin destino y sin pendientes sin carpeta: la lista toma la carpeta nueva.
    /// Devuelve true si la carpeta pasó a la lista.
    /// </summary>
    internal static bool FijarDestinoTrasAnadir(TransferList list, string path, HashSet<Guid> nuevos, bool enMarcha)
    {
        var limpio = path.Trim();
        var anterior = list.Destination?.Trim() ?? string.Empty;
        var viejosSinCarpeta = list.Items.Any(item => !nuevos.Contains(item.Id) && PendienteSinCarpeta(item));
        if (enMarcha || (anterior.Length == 0 && viejosSinCarpeta))
        {
            // La lista no tenía destino: lo que ya estaba sin carpeta queda EN ESPERA (no hereda lo nuevo).
            if (anterior.Length == 0) EsperarPendientesSinCarpeta(list.Items, nuevos);
            foreach (var item in list.Items.Where(item => nuevos.Contains(item.Id) && PendienteSinCarpeta(item)))
                item.DestinationRoot = limpio;
            return false;
        }
        PinUnpinnedItems(list.Items.Where(item => !nuevos.Contains(item.Id)), anterior);
        list.Destination = limpio;
        return true;
    }

    /// <summary>¿Dos carpetas de destino son la misma? (sin distinguir mayúsculas ni la barra final). Si una no se sabe, se considera la misma.</summary>
    private static bool MismoDestino(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return true;
        return string.Equals(a.Trim().TrimEnd('\\', '/'), b.Trim().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ¿Aún no ha empezado a escribirse? Con la copia en pausa los pendientes pasan a «Paused» sin bytes;
    /// un archivo a medias (con bytes escritos) no cuenta: se queda donde está.
    /// </summary>
    private static bool NoEmpezado(TransferItem item)
        => item.State == ItemState.Pending || (item.State == ItemState.Paused && item.TransferredBytes == 0);

    /// <summary>
    /// La carpeta donde se ESCRIBE la lista. Si está copiando, es la de arranque (el motor no cambia de
    /// carpeta a mitad); si está parada, la que tenga ahora. Así la fila y el disco coinciden siempre.
    /// </summary>
    private string DestinationOfList(TransferList? list)
    {
        if (list is not null && _engines.TryGetValue(list.Id, out var engine) && engine.IsRunning
            && !string.IsNullOrWhiteSpace(engine.RunDestination))
            return engine.RunDestination;
        return list?.Destination ?? string.Empty;
    }

    private string DestinationText(TransferItem item)
    {
        // El destino mostrado es el que se usará al copiar: el de la lista activa (que
        // refleja el cuadro de destino) o, si aún no hay, el último usado. Los elementos
        // ya copiados muestran su ruta real vía DestinationPath.
        var baseDestination = DestinationOfList(_activeList);
        if (string.IsNullOrWhiteSpace(baseDestination)) baseDestination = (_destination?.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(baseDestination)) baseDestination = _lastDestination;
        // Con carpeta propia (arrastre o añadido con la copia en marcha) se muestra esa, no la de la lista.
        var propia = OwnRootWith(item, DisplayIndex());
        if (!string.IsNullOrWhiteSpace(propia)) baseDestination = propia;
        if (string.IsNullOrWhiteSpace(baseDestination)) return string.Empty;

        if (!string.IsNullOrWhiteSpace(item.DestinationPath))
        {
            return item.Kind == ItemKind.DirectoryEntry
                ? item.DestinationPath
                : Path.GetDirectoryName(item.DestinationPath) ?? baseDestination;
        }

        var relative = item.RelativePath;
        if (string.IsNullOrWhiteSpace(relative)) return baseDestination;

        if (item.Kind == ItemKind.File)
        {
            var folder = Path.GetDirectoryName(relative);
            return string.IsNullOrEmpty(folder) ? baseDestination : Path.Combine(baseDestination, folder);
        }

        // Carpeta: el destino de la carpeta es su carpeta contenedora dentro del destino.
        var parentRelative = Path.GetDirectoryName(relative);
        return string.IsNullOrEmpty(parentRelative) ? baseDestination : Path.Combine(baseDestination, parentRelative);
    }

    /// <summary>
    /// Deja la ventana en la vista reducida y con el ancho mínimo que pide la barra de botones.
    /// Si está maximizada, ApplyCompactView ya la saca de maximizado y la coloca en su banda.
    /// </summary>
    private void ShrinkToCopyMinimum()
    {
        // 3.2.4: NO se oculta la ventana. Al ocultarla (3.2.3) la ventana maximizada conservaba el estado
        // maximizado al volver a mostrarse: la copia salía grande y se quedaba así (captura 172 del usuario).
        // El cambio se hace con la ventana visible pero sin pintar (SinParpadeo), en una sola colocación nativa.
        SinParpadeo(ShrinkToCopyMinimumCore);
    }

    private void ShrinkToCopyMinimumCore()
    {
        var ancho = CompactMinimumWidth();
        var alto = CompactWindowHeight();
        // 3.1.7: si está MAXIMIZADA, la banda final (ancho mínimo, centrada arriba) se calcula AQUÍ y se
        // pasa a ApplyCompactView, que la coloca en una sola operación. Antes la banda salía con el ancho
        // de la pantalla y después esta función la estrechaba: la ventana se veía grande y luego encogía.
        Rectangle? destino = null;
        if (WindowState == FormWindowState.Maximized)
        {
            var pantalla = Screen.FromControl(this).WorkingArea;
            destino = ClampToWorkArea(new Rectangle(
                pantalla.X + Math.Max(0, (pantalla.Width - ancho) / 2), pantalla.Y, ancho, alto));
        }
        if (!_compactView || destino is not null) ApplyCompactView(true, persist: false, destino);
        if (WindowState != FormWindowState.Normal) return;
        if (Width != ancho || Height != alto) Bounds = new Rectangle(Left, Top, ancho, alto);
        // 3.2.3: el ancho con el que queda la banda es la referencia para saber si el usuario lo cambió.
        _compactEntryWidth = Width;
    }

    /// <summary>
    /// Al seleccionar una fila con error se muestra el motivo completo en la barra de estado.
    /// Antes el texto solo estaba en el tooltip y era difícil de encontrar cuando la lista
    /// entera estaba en «Error» al 0 %.
    /// </summary>
    private void ShowSelectedError()
    {
        if (_list is null || _statusLabel is null) return;
        // Desde el plan: con Ctrl+A esto recorría todas las marcadas y creaba una fila de ListView por cada una.
        var withError = SelectedItems()
            .FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Error));
        if (withError is null) return;
        SetStatus($"{withError.Name}: {withError.Error}");
    }

    private static string BuildTooltip(TransferItem item)
    {
        var text = item.SourcePath;
        if (!string.IsNullOrWhiteSpace(item.DestinationPath)) text += "\n→ " + item.DestinationPath;
        if (!string.IsNullOrWhiteSpace(item.Error)) text += "\n" + item.Error;
        if (!string.IsNullOrWhiteSpace(item.HashSource)) text += "\nHash origen: " + item.HashSource;
        if (!string.IsNullOrWhiteSpace(item.HashTarget)) text += "\nHash destino: " + item.HashTarget;
        return text;
    }

    /// <summary>
    /// Pone al día el tamaño y el estado de cada carpeta a partir de lo que llevan dentro.
    ///
    /// EL ÍNDICE DE HIJOS SE CONSTRUYE UNA VEZ. Antes se preguntaba «¿quiénes son tus
    /// hijos?» recorriendo la lista ENTERA por cada carpeta, y esto se hace tres veces por
    /// segundo mientras se copia: con diez mil archivos y unas cuantas carpetas eran
    /// millones de comparaciones por segundo comiéndose el procesador… que es justo el que
    /// hace falta para copiar. Era una de las razones de que la copia fuera a 25 MB/s.
    /// </summary>
    /// <summary>Cuándo se repasaron por última vez los totales de las carpetas.</summary>
    private long _lastFolderRefresh;

    private void RefreshFolders() => RefreshFolders(false);

    /// <summary>
    /// <paramref name="forzar"/> salta el freno del reloj: lo usan los repintados completos,
    /// donde los totales de las carpetas tienen que estar al día sí o sí.
    /// </summary>
    private void RefreshFolders(bool forzar)
    {
        // CON FRENO. Esto recorre la lista entera dos veces y ordena las carpetas: con
        // 137.000 archivos son decenas de milisegundos, y se llamaba tres veces por
        // segundo desde el repaso del reloj. Mientras se copia basta con dos repasos por
        // segundo; el resto del tiempo (listas quietas) se nota cero.
        if (!forzar && _items.Count > 2000)
        {
            var ahora = Environment.TickCount64;
            if (ahora - _lastFolderRefresh < 500) return;
            _lastFolderRefresh = ahora;
        }

        var kids = new Dictionary<Guid, List<TransferItem>>();
        foreach (var item in _items)
        {
            if (item.ParentId is not { } parentId) continue;
            if (!kids.TryGetValue(parentId, out var list)) kids[parentId] = list = new List<TransferItem>();
            list.Add(item);
        }

        foreach (var folder in _items.Where(item => item.Kind == ItemKind.Folder).OrderByDescending(item => item.Depth).ToList())
        {
            if (!kids.TryGetValue(folder.Id, out var children) || children.Count == 0) continue;

            long size = 0;
            long done = 0;
            var running = false;
            var paused = false;
            var failed = false;
            var cancelled = false;
            var allDone = true;
            var allPending = true;
            foreach (var child in children)
            {
                size += Math.Max(0, child.SizeBytes);
                done += Math.Clamp(child.TransferredBytes, 0, Math.Max(child.SizeBytes, child.TransferredBytes));
                var state = child.State;
                if (state is ItemState.Running or ItemState.Verifying) running = true;
                else if (state == ItemState.Paused) paused = true;
                else if (state == ItemState.Failed) failed = true;
                else if (state == ItemState.Cancelled) cancelled = true;
                if (state is not (ItemState.Completed or ItemState.Skipped)) allDone = false;
                if (state != ItemState.Pending) allPending = false;
            }
            folder.SizeBytes = size;
            folder.TransferredBytes = done;

            if (folder.Operation == OperationType.Delete && folder.State == ItemState.Completed)
            {
                // Reutiliza el índice de hijos que RefreshFolders acaba de construir (kids): antes
                // cada carpeta borrada reconstruía el índice de TODA la lista.
                foreach (var child in DescendantsWith(kids, folder).Prepend(folder))
                {
                    child.Operation = OperationType.Delete;
                    child.State = ItemState.Completed;
                    child.TransferredBytes = child.SizeBytes;
                }
            }

            if (folder.State == ItemState.Measuring && allPending) continue;

            folder.State = running ? ItemState.Running
                : paused ? ItemState.Paused
                : failed ? ItemState.Failed
                : allDone ? ItemState.Completed
                : cancelled ? ItemState.Cancelled
                : ItemState.Pending;
        }
    }

    /// <summary>
    /// Cabecera de la lista. El total de archivos y el tamaño están en la barra de progreso
    /// del pie, así que aquí solo va lo que NO se repite. (En la captura 18 salían
    /// «6387 archivo(s)» dos veces y «6,2 GB» tres.)
    /// </summary>
    /// <summary>
    /// Texto de la cabecera de la lista. Solo describe LO QUE SE ESTÁ VIENDO en la vista
    /// activa: el total general y el porcentaje viven en el pie y no se repiten aquí.
    /// </summary>
    private void UpdateCountLabel(int shownFiles, long shownBytes)
    {
        if (_countLabel is null) return;
        // Mensajes CORTOS: este hueco es estrecho y el pie ya dice «Arrastra archivos o
        // carpetas a la ventana, o usa Añadir archivos».
        if (_items.Count == 0)
        {
            _countLabel.Text = "Lista vacía";
            return;
        }

        // El recuento y los bytes de la vista activa ya se calculan en UpdateFooter.
        // Volver a filtrar _items aquí creaba dos listas nuevas de hasta 137.000 elementos
        // tres veces por segundo, justo mientras el hilo de la ventana atendía la copia.
        if (shownFiles == 0)
        {
            _countLabel.Text = _queueView switch
            {
                QueueView.Finished => "Nada terminado",
                QueueView.Errors => "Ningún error",
                _ => "Nada pendiente"
            };
            return;
        }
        _countLabel.Text = $"{shownFiles} {(shownFiles == 1 ? "archivo" : "archivos")} · {Format.Bytes(shownBytes)}";
    }

    private string? _currentStatus;

    private void SetStatus(string message)
    {
        _currentStatus = message;
        if (_statusLabel is null) return;
        if (!string.Equals(_statusLabel.Text, message, StringComparison.Ordinal)) _statusLabel.Text = message;
    }

    /// <summary>
    /// Pliega o despliega una carpeta ENTERA: todos sus tramos a la vez. Es lo que hacen
    /// la tecla ←/→, el botón de la barra y el menú.
    /// </summary>
    private void ToggleExpand(TransferItem item)
    {
        if (item.Kind != ItemKind.Folder) return;
        if (ChildCount(item) == 0) return;
        SetFolderExpanded(item, !item.IsExpanded);
        RebuildRowsInPlace();
    }

    /// <summary>
    /// Pone una carpeta entera (todos sus tramos) desplegada o plegada y olvida lo que se
    /// hubiera hecho tramo a tramo: si se pide «plegar la carpeta», se pliega TODA.
    /// </summary>
    private void SetFolderExpanded(TransferItem folder, bool expanded)
    {
        folder.IsExpanded = expanded;
        if (expanded) _userCollapsed.Remove(folder.Id);
        else _userCollapsed.Add(folder.Id);
        var prefix = folder.Id.ToString("N") + "#";
        var mine = _blockState.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        foreach (var key in mine) _blockState.Remove(key);
    }

    /// <summary>
    /// Pliega o despliega UN SOLO TRAMO (el de esa fila), dejando los demás como estén.
    /// Es lo que pasa al pulsar la flechita de «Carpeta (continuación)»: ese bloque se
    /// cierra y el de arriba sigue abierto.
    /// </summary>
    private void ToggleBlock(RowPlan entry)
    {
        if (!entry.Header) return;
        var expanded = !entry.Expanded;
        // Si la carpeta solo tiene un tramo, el cambio es de la carpeta entera: así el
        // botón de la barra, las teclas y la flechita dicen siempre lo mismo.
        if (BlocksOf(entry.Item).Count <= 1) SetFolderExpanded(entry.Item, expanded);
        else _blockState[entry.Key] = expanded;
        entry.Expanded = expanded;
        RebuildRowsInPlace();
    }

    private void ToggleSelectedFolders()
    {
        var folders = SelectedItems().Where(item => item.Kind == ItemKind.Folder).ToList();
        if (folders.Count == 0) { SetStatus("Selecciona una carpeta para expandirla o contraerla."); return; }
        var expand = folders.Any(folder => !folder.IsExpanded);
        foreach (var folder in folders) SetFolderExpanded(folder, expand);
        // 3.1.7: plegar o desplegar NO salta al inicio: se conserva la fila visible (como al pulsar la flecha).
        RebuildRowsPreservingTopItem();
    }

    private void ExpandAll(bool expand)
    {
        foreach (var folder in _items.Where(item => item.Kind == ItemKind.Folder)) SetFolderExpanded(folder, expand);
        // 3.1.7: igual que las flechas: la vista se queda en su sitio. Con «Contraer todo» ya no hay
        // filas que anclar y la lista queda donde estaba, sin saltar al principio por error.
        RebuildRowsPreservingTopItem();
    }

    private void MoveSelected(int delta)
    {
        // Se puede reordenar con la copia en marcha o en pausa: el nuevo orden afecta
        // solo a lo que falta por copiar, nunca al archivo que ya se está escribiendo.
        var selected = SelectedItems();
        if (selected.Count == 0) { SetStatus("Selecciona un elemento para cambiar su orden."); return; }

        // El sitio de cada elemento SE MIRA EN UNA TABLA. Con IndexOf se recorría la lista
        // entera una vez por elemento marcado: con Ctrl+A sobre una carpeta de veinte mil
        // archivos eran cuatrocientos millones de comparaciones y la ventana se colgaba.
        var visual = VisualItems();
        var dondeEsta = new Dictionary<Guid, int>(visual.Count);
        for (var i = 0; i < visual.Count; i++) dondeEsta[visual[i].Id] = i;
        int Sitio(TransferItem item) => dondeEsta.TryGetValue(item.Id, out var at) ? at : int.MaxValue;
        var ordered = delta < 0
            ? selected.OrderBy(Sitio).ToList()
            : selected.OrderByDescending(Sitio).ToList();

        var moved = 0;
        Guid? keepFocused = null;
        foreach (var item in ordered)
        {
            if (!MoveBlock(item, delta)) continue;
            moved++;
            keepFocused ??= item.Id;
        }

        if (moved == 0) { SetStatus("No se puede mover más: ya está en el extremo de la lista."); return; }

        // Se pasa el elemento que sí se movió para que la lista NO salte a otra parte:
        // conserva la selección y el foco, y solo se desplaza si salió de la pantalla.
        // La fila de arriba se apunta ANTES de rehacer la lista (con la lista ya repintada
        // no se puede leer con fiabilidad) y se vuelve a ella después.
        var topAntes = CurrentTopIndex();
        var movido = keepFocused ?? ordered[0].Id;
        // CON EL DIBUJO CONGELADO: si la lista se repinta a mitad, se ve el salto arriba y vuelta
        // (lo que pidió el usuario). Se reconstruye, se pone la vista en su sitio y solo al final
        // se repinta una vez.
        var recolocados = 0;
        FreezeList(true);
        try
        {
            RebuildRows(movido);
            recolocados = ApplyOrderToEngine();
            RestoreViewAfterMove(topAntes, movido);
        }
        finally { FreezeList(false); }
        UpdateFooter();
        UpdateButtons();
        SetStatus("Orden de la cola actualizado."
            + (recolocados > 0 ? " La copia en marcha seguirá este orden." : string.Empty));
    }

    /// <summary>
    /// Tras mover filas con los botones o las teclas: la lista vuelve a la MISMA posición de antes
    /// (no salta al principio ni al final) y solo se desplaza lo justo para que se vea el elemento
    /// movido, si ha salido de la pantalla. Antes el desplazamiento por píxeles dejaba la lista arriba
    /// o abajo del todo, y el archivo seleccionado quedaba fuera de vista.
    /// </summary>
    private void RestoreViewAfterMove(int topBefore, Guid? movedId)
    {
        if (_list is null || !_list.IsHandleCreated || _list.Items.Count == 0) return;
        try
        {
            // Por mensaje (ScrollToRow): con el dibujo congelado, asignar TopItem no movía nada.
            var top = Math.Clamp(topBefore, 0, _list.Items.Count - 1);
            ScrollToRow(top);
            if (movedId is not { } id) return;
            var at = _plan.FindIndex(entry => entry.Item.Id == id);
            if (at < 0) return;
            // Solo se desplaza si el elemento movido ha salido de la pantalla.
            var first = CurrentTopIndex();
            var rowHeight = _list.GetItemRect(0).Height > 0 ? _list.GetItemRect(0).Height : _list.Font.Height + 4;
            var visibles = Math.Max(1, _list.ClientSize.Height / Math.Max(1, rowHeight) - 1);
            if (at < first) ScrollToRow(at);
            else if (at >= first + visibles) ScrollToRow(at - visibles + 1);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Lleva lo seleccionado al principio o al final de la lista de un golpe. Con listas
    /// largas, pulsar ↑ cuarenta veces no es forma de trabajar.
    /// </summary>
    private void MoveSelectedToEdge(bool top)
    {
        var selected = SelectedItems();
        if (selected.Count == 0) { SetStatus("Selecciona un elemento para cambiar su orden."); return; }

        // Un solo índice de hijos para toda la selección (antes se reconstruía por cada elemento).
        var childIndex = ChildIndex(_items);
        var block = new HashSet<Guid>();
        foreach (var item in selected) block.UnionWith(BlockIds(item, childIndex));

        // «Al principio» es AL PRINCIPIO DE TODO, delante del primer elemento del orden de
        // copia —carpetas incluidas—, no delante del primer archivo que se vea. Con las
        // subcarpetas plegadas solo hay archivos sueltos a la vista, así que mirando solo
        // los visibles el archivo se plantaba detrás de las carpetas plegadas en vez de
        // encima del todo. Al final: sin ancla, que es el fondo de la lista.
        Guid? anchor = top
            ? VisualItems().FirstOrDefault(row => !block.Contains(row.Id))?.Id
            : null;
        var order = InVisualOrder(selected);

        var moved = 0;
        Guid? keepFocused = null;
        foreach (var item in order)
        {
            if (!MoveBlockBefore(item, anchor)) continue;
            moved++;
            keepFocused ??= item.Id;
        }

        if (moved == 0) { SetStatus(top ? "Ya está al principio de la lista." : "Ya está al final de la lista."); return; }
        var topAntes = CurrentTopIndex();
        var movido = keepFocused ?? order[0].Id;
        var llevados = 0;
        FreezeList(true);
        try
        {
            RebuildRows(movido);
            llevados = ApplyOrderToEngine();
            RestoreViewAfterMove(topAntes, movido);
        }
        finally { FreezeList(false); }
        UpdateFooter();
        UpdateButtons();
        SetStatus((top ? "Llevado al principio de la lista." : "Llevado al final de la lista.")
            + (llevados > 0 ? " La copia en marcha seguirá este orden." : string.Empty));
    }

    /// <summary>
    /// Sube o baja un elemento UNA FILA de las que se ven, vaya donde vaya. Un archivo
    /// puede cruzar por encima o por debajo de cualquier otro, aunque pertenezca a otra
    /// carpeta; una carpeta se mueve con todo su contenido, que se junta al moverla.
    ///
    /// Lo que NO cambia nunca es la jerarquía: ni ParentId, ni RelativePath, ni la raíz.
    /// Por eso un archivo que se cuela en medio de otra carpeta sigue copiándose a su
    /// destino de siempre, y la lista lo enseña con su propia cabecera de carpeta.
    /// </summary>
    /// <summary>
    /// SUBIR Y BAJAR, UNA FILA DE LAS QUE SE VEN, SEA LO QUE SEA ESA FILA.
    ///
    /// Antes esto solo sabía contar ARCHIVOS visibles, y de ahí salían las dos quejas:
    ///   · un archivo que tenía por encima una carpeta (o una subcarpeta) plegada «dejaba
    ///     de subir»: no había ningún archivo visible más arriba, así que el ↑ no hacía
    ///     nada aunque en pantalla quedaran filas por encima;
    ///   · y una CARPETA no se podía mover: sus archivos estaban plegados, no había fila
    ///     de archivo del bloque y la operación se daba por imposible.
    ///
    /// Ahora se mira el plano de filas tal y como se ve —cabeceras incluidas—:
    ///   · si lo de al lado es un archivo, se cruza ese archivo (un paso, como siempre, y
    ///     por eso se puede dejar un archivo EN MITAD de otra carpeta);
    ///   · si lo de al lado es una carpeta PLEGADA, se salta entera, que es lo que se ve;
    ///   · si es una carpeta DESPLEGADA, su cabecera no ocupa turno: se sigue al archivo
    ///     siguiente, porque la cabecera se vuelve a dibujar sola donde haga falta.
    /// Lo que no cambia nunca es de dónde cuelga cada cosa ni a qué carpeta se copia.
    /// </summary>
    private bool MoveBlock(TransferItem item, int delta)
    {
        if (delta == 0) return false;

        var plan = BuildRowPlan();
        if (plan.Count == 0) return false;
        var index = ChildIndex(_items);
        var block = BlockIds(item, index);

        // ═══ UN TOQUE, UNA FILA ═══
        // Aquí estaba el fallo que el usuario enseñó en la captura: daba UN toque a la
        // flecha de subir y el archivo pegaba un salto de cinco filas, colándose en medio
        // de las carpetas.
        //
        // El motivo: el ancla que se elegía podía ser UNA CARPETA, y una carpeta con
        // contenido NO OCUPA UNA FILA PROPIA. Su cabecera se dibuja delante del primer
        // archivo suyo, esté donde esté la carpeta en el orden de copia. Así que
        // «ponerse justo antes de la carpeta TRACKS» no significa «ponerse justo encima de
        // la fila de TRACKS»: significa caer en el sitio que ocupe ese identificador en el
        // orden de copia, que con carpetas recién añadidas está al principio de todo.
        //
        // Un ancla solo vale, por tanto, si DE VERDAD se dibuja: los archivos y las
        // carpetas vacías (que sí son una fila). Lo demás no es un escalón.
        var byId = new Dictionary<Guid, TransferItem>(_items.Count);
        foreach (var row in _items) byId[row.Id] = row;
        bool EsUnaFila(Guid id) => byId.TryGetValue(id, out var candidate) && ChildCount(candidate) == 0;

        // Dónde está AHORA el bloque que se mueve, en filas y en el orden de copia.
        var first = plan.FindIndex(row => block.Contains(row.Item.Id));
        var last = plan.FindLastIndex(row => block.Contains(row.Item.Id));
        if (first < 0) return false;

        var position = new Dictionary<Guid, int>(_visualOrder.Count);
        for (var i = 0; i < _visualOrder.Count; i++) position[_visualOrder[i]] = i;
        var mine = _visualOrder.Where(block.Contains).Select(id => position[id]).ToList();
        var myFirst = mine.Count > 0 ? mine.Min() : int.MaxValue;
        var myLast = mine.Count > 0 ? mine.Max() : -1;

        if (delta < 0)
        {
            // ── HACIA ARRIBA ──
            for (var probe = first - 1; probe >= 0; probe--)
            {
                var candidate = plan[probe];
                // Cabecera desplegada justo encima = somos lo primero que lleva dentro:
                // esa cabecera no es un escalón, se sigue mirando más arriba.
                if (candidate.Header && candidate.Expanded) continue;

                // CABECERA PLEGADA (carpeta cerrada o tramo «(continuación)» cerrado): su tramo empieza en
                // FirstId. Subir sobre ella es quedarse justo delante de ESE tramo. Antes se anclaba al primer
                // archivo de TODA la carpeta: con «(continuación)» el archivo saltaba por encima de la carpeta original.
                if (candidate.Header)
                {
                    if (candidate.FirstId is { } tramo && !block.Contains(tramo)
                        && position.TryGetValue(tramo, out var tramoAt) && tramoAt < myFirst
                        && MoveBlockBefore(item, tramo)) return true;
                    continue;
                }

                var vecino = BlockIds(candidate.Item, index);
                // La PRIMERA FILA de verdad del vecino: delante de ella es donde hay que
                // ponerse para quedar exactamente una fila más arriba.
                Guid? anchor = null;
                foreach (var id in _visualOrder)
                {
                    if (!vecino.Contains(id) || block.Contains(id) || !EsUnaFila(id)) continue;
                    if (position[id] >= myFirst) break;
                    anchor = id;
                    break;
                }
                if (anchor is null) continue;
                if (MoveBlockBefore(item, anchor)) return true;
            }
            return false;
        }

        // ── HACIA ABAJO ──
        for (var probe = last + 1; probe < plan.Count; probe++)
        {
            var candidate = plan[probe];
            if (candidate.Header && candidate.Expanded) continue;

            // CABECERA PLEGADA: su tramo acaba donde acaban sus archivos seguidos (no toda la carpeta).
            // Bajar sobre ella es quedarse justo detrás de ese tramo.
            if (candidate.Header)
            {
                if (candidate.FirstId is not { } tramoBajo || !position.TryGetValue(tramoBajo, out var inicioTramo)
                    || inicioTramo <= myLast) continue;
                var subarbol = BlockIds(candidate.Item, index);
                var finTramo = -1;
                for (var i = inicioTramo; i < _visualOrder.Count; i++)
                {
                    var id = _visualOrder[i];
                    if (block.Contains(id) || !EsUnaFila(id)) continue;
                    if (!subarbol.Contains(id)) break;
                    finTramo = i;
                }
                if (finTramo < 0) continue;
                Guid? detras = null;
                for (var i = finTramo + 1; i < _visualOrder.Count; i++)
                {
                    if (block.Contains(_visualOrder[i]) || !EsUnaFila(_visualOrder[i])) continue;
                    detras = _visualOrder[i];
                    break;
                }
                if (MoveBlockBefore(item, detras)) return true;
                continue;
            }

            var vecino = BlockIds(candidate.Item, index);
            // La última hoja de ese vecino que esté por DEBAJO de nosotros: el bloque se
            // coloca justo detrás de ella (y por tanto detrás de todo lo que lleve dentro).
            var tras = -1;
            foreach (var id in _visualOrder)
            {
                if (!vecino.Contains(id) || block.Contains(id) || !EsUnaFila(id)) continue;
                if (position[id] <= myLast) continue;
                tras = Math.Max(tras, position[id]);
            }
            if (tras < 0) continue;

            // Y la siguiente fila de verdad detrás de él: igual que arriba, un
            // identificador de carpeta como ancla manda el bloque a cualquier parte.
            Guid? anchor = null;
            for (var i = tras + 1; i < _visualOrder.Count; i++)
            {
                if (block.Contains(_visualOrder[i]) || !EsUnaFila(_visualOrder[i])) continue;
                anchor = _visualOrder[i];
                break;
            }
            if (MoveBlockBefore(item, anchor)) return true;
        }
        return false;
    }

    /// <summary>
    /// Pone una colección en el orden de la lista. Es lo que hace que el motor copie en el
    /// orden que el usuario ha dejado, y no en el que se añadieron los archivos.
    /// </summary>
    private List<TransferItem> InVisualOrder(IEnumerable<TransferItem> items, TransferList? list = null)
    {
        // EL MOTOR COPIA EN EL ORDEN QUE SE VE. La lista admite el orden libre que haya
        // dejado el usuario (un archivo puede estar entre los de otra carpeta), así que
        // el orden de copia es exactamente ese: el de la lista visual.
        // Y SE MIRA EL ORDEN DE *ESA* LISTA: al arrancar una lista que no es la que se
        // está viendo (una que esperaba turno, por ejemplo), antes se usaba el orden de
        // la lista de delante y la copia salía en un orden que nadie había pedido.
        var order = VisualOrderOf(list);
        var rank = new Dictionary<Guid, int>(order.Count);
        for (var index = 0; index < order.Count; index++) rank[order[index]] = index;
        return items
            .OrderBy(item => rank.TryGetValue(item.Id, out var position) ? position : int.MaxValue)
            .ToList();
    }

    /// <summary>
    /// EL ORDEN NUEVO MANDA TAMBIÉN SOBRE LO QUE YA SE ESTÁ COPIANDO. Reordenar la lista
    /// (por tamaño, por nombre, a mano…) con la copia en marcha o en pausa reordena lo que
    /// al motor le queda por empezar. Antes el motor se quedaba con la foto del orden del
    /// arranque: la lista se veía ordenada por tamaño y los archivos seguían saliendo en
    /// el orden de siempre, que es la queja del usuario.
    /// Devuelve cuántos archivos pendientes se han recolocado.
    /// </summary>
    private int ApplyOrderToEngine(TransferList? list = null)
    {
        var target = list ?? _activeList;
        if (target is null) return 0;
        if (!_engines.TryGetValue(target.Id, out var engine) || !engine.IsRunning) return 0;
        var ordered = InVisualOrder(
            target.Items.Where(item => item.Kind is ItemKind.File or ItemKind.DirectoryEntry), target);
        return engine.Reorder(ordered);
    }

    /// <summary>
    /// Coloca el bloque de un elemento (él y todo lo que lleva dentro) justo DELANTE de la
    /// fila indicada. Si el ancla es null, lo lleva al final. Solo toca el orden visual:
    /// ni el padre, ni la ruta relativa, ni el destino de nadie cambian.
    /// </summary>
    private bool MoveBlockBefore(TransferItem item, Guid? anchorId)
    {
        VisualItems();
        var block = BlockIds(item);
        if (anchorId is { } anchor && block.Contains(anchor)) return false;

        var moving = _visualOrder.Where(block.Contains).ToList();
        if (moving.Count == 0) return false;
        // En el orden de copia solo viven los ARCHIVOS: si lo que se mueve es una carpeta,
        // su identificador no pinta nada ahí (colarlo creaba una fila fantasma).
        if (moving.Remove(item.Id)) moving.Insert(0, item.Id);

        var rest = _visualOrder.Where(id => !block.Contains(id)).ToList();
        var at = rest.Count;
        if (anchorId is { } target)
        {
            var found = rest.IndexOf(target);
            if (found >= 0) at = found;
        }
        if (SameOrder(rest, moving, at)) return false;

        rest.InsertRange(at, moving);
        _visualOrder.Clear();
        _visualOrder.AddRange(rest);
        return true;
    }

    /// <summary>¿El bloque ya estaba exactamente ahí? Entonces no se ha movido nada.</summary>
    private bool SameOrder(List<Guid> rest, List<Guid> moving, int at)
    {
        var before = _visualOrder.IndexOf(moving[0]);
        if (before < 0) return false;
        var expected = at < rest.Count ? rest[at] : (Guid?)null;
        var after = before + moving.Count;
        var actual = after < _visualOrder.Count ? _visualOrder[after] : (Guid?)null;
        return expected == actual && _visualOrder.Skip(before).Take(moving.Count).SequenceEqual(moving);
    }

    private void RemoveSelected() => RemoveItems(SelectedItems());

    private void RemoveItems(IReadOnlyCollection<TransferItem> selected)
    {
        // Se puede quitar de la lista con la copia en marcha: el motor trabaja sobre su
        // propia instantánea, así que quitar una fila no cancela ni corrompe la transferencia.
        if (selected.Count == 0) { SetStatus("Selecciona uno o varios elementos."); return; }

        var remove = new HashSet<Guid>();
        foreach (var item in selected)
        {
            remove.Add(item.Id);
            foreach (var child in Descendants(item)) remove.Add(child.Id);
        }

        var count = remove.Count;
        // Lo que ya está en el motor (copiando o en pausa) se saca también de la copia: si solo se
        // quitaba la fila, el motor seguía copiando lo que el usuario había quitado.
        if (_activeList is not null && _engines.TryGetValue(_activeList.Id, out var motor)) motor.ForgetItems(remove);
        _items.RemoveAll(item => remove.Contains(item.Id) || (item.ParentId is Guid parentId && remove.Contains(parentId)));
        RebuildRows();
        UpdateFooter();
        UpdateButtons();
        UpdateJobs();
        SetStatus($"{count} elemento(s) quitados de la lista.");
    }

    private void ClearList()
    {
        // Igual que al quitar filas: vaciar la lista no toca la transferencia en curso.
        ForgetMeasuredWidths();
        // Lo que se está copiando (o en pausa) también se saca de la copia: vaciar la lista no puede
        // dejar archivos copiándose en segundo plano.
        if (_activeList is not null && _engines.TryGetValue(_activeList.Id, out var motor))
            motor.ForgetItems(_items.Select(item => item.Id).ToList());
        _items.Clear();
        _rows.Clear();
        ResetVirtualRows();
        RebuildRows();
        UpdateFooter();
        UpdateButtons();
        UpdateJobs();
        SetStatus("Lista vacía.");
    }

    /// <summary>
    /// Trae de vuelta a la cola los archivos FINALIZADOS que estén seleccionados, para copiarlos
    /// otra vez. Con la lista copiando no se tocan: se pide pausar o esperar al final, para no
    /// alterar la tanda que está en marcha.
    /// </summary>
    private void RequeueSelectedFinished()
    {
        var candidatos = SelectedItems().Where(item => item.Kind != ItemKind.Folder && item.State == ItemState.Completed).ToList();
        if (candidatos.Count == 0)
        {
            SetStatus("Selecciona archivos finalizados para volver a ponerlos en la cola.");
            return;
        }
        if (_activeList is not null && IsListRunning(_activeList))
        {
            SetStatus("La lista está copiando: pausa la copia o espera a que termine para volver a encolar.");
            return;
        }
        var finalizados = ReopenFinished(candidatos);
        SyncRows();
        UpdateJobs();
        UpdateFooter();
        UpdateButtons();
        SetStatus($"{Format.Files(finalizados.Count)} de vuelta en la cola para copiarlos otra vez.");
    }

    /// <summary>
    /// «Volver a la cola» para lo que está en «Sin copiar» (cancelado, saltado o con error): los
    /// archivos seleccionados vuelven a EN COLA para que se intenten otra vez.
    /// </summary>
    private void RequeueSelectedUncopied()
    {
        // AUDITORÍA 3.1.3 (P2 8): una carpeta seleccionada aporta sus descendientes «Sin copiar» (no los
        // Completados, sin duplicados). Se busca en la lista COMPLETA: los hijos de una carpeta plegada no
        // están en las filas visibles.
        var candidatos = UncopiedWithDescendants(SelectedItems(), _items);
        if (candidatos.Count == 0)
        {
            SetStatus("Selecciona archivos de «Sin copiar» para volver a ponerlos en la cola.");
            return;
        }
        // REVISIÓN 3.1.2 (3): una lista EN PAUSA también vale. Solo se bloquea si está copiando de verdad.
        if (_activeList is not null && IsListCopying(_activeList))
        {
            SetStatus("La lista está copiando: pausa la copia o espera a que termine para volver a encolar.");
            return;
        }
        var devueltos = ReopenUncopied(candidatos);
        SyncRows();
        UpdateJobs();
        UpdateFooter();
        UpdateButtons();
        SetStatus($"{Format.Files(devueltos.Count)} de vuelta en la cola.");
    }

    /// <summary>
    /// Elementos «Sin copiar» (cancelados, saltados o con error) de la selección, incluidos los descendientes de
    /// las carpetas seleccionadas. Nunca devuelve un Completado, ni carpetas, ni un mismo elemento dos veces.
    /// Pura, para la prueba de regresión.
    /// </summary>
    internal static List<TransferItem> UncopiedWithDescendants(IEnumerable<TransferItem> selected, IEnumerable<TransferItem> all)
    {
        var todos = all.ToList();
        var hijos = new Dictionary<Guid, List<TransferItem>>();
        foreach (var item in todos)
        {
            if (item.ParentId is not { } padre) continue;
            if (!hijos.TryGetValue(padre, out var lista)) hijos[padre] = lista = new List<TransferItem>();
            lista.Add(item);
        }

        var vistos = new HashSet<Guid>();
        var resultado = new List<TransferItem>();
        var pila = new Stack<TransferItem>(selected.DistinctBy(item => item.Id));
        while (pila.Count > 0)
        {
            var item = pila.Pop();
            if (!vistos.Add(item.Id)) continue;
            if (item.Kind != ItemKind.Folder && item.State is ItemState.Cancelled or ItemState.Skipped or ItemState.Failed)
                resultado.Add(item);
            if (hijos.TryGetValue(item.Id, out var descendientes))
                foreach (var hijo in descendientes) pila.Push(hijo);
        }
        return resultado;
    }

    /// <summary>
    /// Devuelve a PENDIENTE los archivos «Sin copiar» (cancelados, saltados o con error). Lo copiado
    /// no se toca. Pura, para la prueba de regresión.
    /// </summary>
    internal static List<TransferItem> ReopenUncopied(IEnumerable<TransferItem> items)
    {
        var reabiertos = items.Where(item => item.Kind != ItemKind.Folder
            && item.State is ItemState.Cancelled or ItemState.Skipped or ItemState.Failed).ToList();
        foreach (var item in reabiertos)
        {
            item.State = ItemState.Pending;
            item.Error = null;
            item.TransferredBytes = 0;
            item.HashSource = null;
            item.HashTarget = null;
        }
        return reabiertos;
    }

    /// <summary>
    /// Devuelve a PENDIENTE los archivos que estaban COMPLETADOS (carpetas y fallidos no se tocan).
    /// Lo usa «Volver a copiar los finalizados» y lo comprueba la prueba de CI 2850.
    /// </summary>
    internal static List<TransferItem> ReopenFinished(IEnumerable<TransferItem> items)
    {
        var reabiertos = items.Where(item => item.Kind != ItemKind.Folder && item.State == ItemState.Completed).ToList();
        foreach (var item in reabiertos)
        {
            item.State = ItemState.Pending;
            item.Error = null;
            item.TransferredBytes = 0;
            item.HashSource = null;
            item.HashTarget = null;
        }
        return reabiertos;
    }

    private void RetryFailed()
    {
        var failed = _items.Where(item => item.State is ItemState.Failed or ItemState.Cancelled or ItemState.Skipped).ToList();
        if (failed.Count == 0) { SetStatus("No hay elementos fallidos."); return; }

        // Si el origen ya no existe (por ejemplo, tras mover) no se puede reintentar: se
        // explica el motivo en vez de volver a marcarlo como «Error» al 0 %.
        var missing = failed.Where(item => !File.Exists(item.SourcePath) && !Directory.Exists(item.SourcePath)).ToList();
        foreach (var item in missing)
            item.Error = "El archivo de origen ya no existe (se movió o se borró). Añádelo de nuevo.";
        var retry = failed.Except(missing).ToList();
        if (retry.Count == 0)
        {
            SyncRows();
            SetStatus($"{missing.Count} elemento(s) no se pueden reintentar: su origen ya no existe. Añádelos de nuevo.");
            return;
        }

        foreach (var item in retry)
        {
            item.State = ItemState.Pending;
            item.Error = null;
            item.TransferredBytes = 0;
            item.HashSource = null;
            item.HashTarget = null;
        }
        SyncRows();
        SetStatus(missing.Count > 0
            ? $"{retry.Count} listo(s) para reintentar; {missing.Count} sin origen en disco."
            : $"{retry.Count} elemento(s) listos para reintentar. Pulsa Copiar, Mover o Test.");
    }

    private void SelectRows(IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        // Por índice: no hace falta crear las filas para marcarlas.
        for (var i = 0; i < _plan.Count; i++)
            if (set.Contains(_plan[i].Item.Id)) _list.SelectedIndices.Add(i);
    }

    /// <summary>¿Ha pedido el usuario renombrar? Sin esto, la lista abre la cajita sola.</summary>
    private bool _renameRequested;

    /// <summary>Confirma el nombre editado en la lista (el archivo del disco no se toca).</summary>
    private void ListAfterLabelEdit(object? sender, LabelEditEventArgs e)
    {
        // Se apaga la edición en cuanto acaba: solo F2 o el menú vuelven a encenderla.
        _renameRequested = false;
        try { BeginInvoke(new Action(() => { if (!IsDisposed && _list is not null) _list.LabelEdit = false; })); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        // e.Label a nulo = edición cancelada (Esc o clic fuera). No es un renombrado.
        if (e.Label is null || e.Item < 0 || e.Item >= _list.Items.Count) return;
        var name = e.Label.Trim();
        if (name.Length == 0) { e.CancelEdit = true; return; }
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            e.CancelEdit = true;
            SetStatus("Ese nombre tiene caracteres que no se permiten.");
            return;
        }
        if (_list.Items[e.Item].Tag is not TransferItem item) { e.CancelEdit = true; return; }
        // MISMO NOMBRE = no ha pasado nada. Antes esto se apuntaba en el registro como un
        // renombrado y el usuario veía «Elemento renombrado en la lista» sin haber escrito.
        if (string.Equals(item.Name, name, StringComparison.Ordinal)) return;
        var previous = item.Name;
        item.Name = name;
        // El nombre de la fila se repone al repintar (la fila virtual no se actualiza sola).
        try { BeginInvoke(new Action(() => { if (!IsDisposed) RebuildRowsPreservingTopItem(); })); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        FileLog.Write($"Elemento renombrado en la lista: {item.SourcePath} ({previous}) -> {name}");
        SetStatus($"«{previous}» se llamará «{name}» en el destino (el archivo del disco no se ha tocado).");
    }

    /// <summary>
    /// Edición en línea de la lista: renombra el elemento (solo el nombre visible, el archivo
    /// del disco no se toca). F2 o «Renombrar el elemento…» del menú contextual.
    /// </summary>
    private void BeginRenameSelected()
    {
        if (_list is null || _list.SelectedIndices.Count == 0) return;
        // Editable también con la copia en marcha: el nombre visible de la lista no afecta
        // a la transferencia que ya está en curso (el motor trabaja sobre su instantánea).
        _renameRequested = true;
        _list.LabelEdit = true;
        // En modo virtual no hay ListViewItem.BeginEdit (la fila no sabe su índice): se pide la
        // edición al control por el índice real de la fila seleccionada.
        var p = _list.SelectedIndices.Cast<int>().First();
        try { _list.EnsureVisible(p); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        SendMessage(_list.Handle, LVM_EDITLABEL, new IntPtr(p), IntPtr.Zero);
    }

    /// <summary>
    /// Atajos de toda la ventana. F9 oculta y muestra la lista de archivos: existe aparte
    /// del menú porque la barra de menús viene escondida de fábrica y los atajos de un
    /// MenuStrip invisible no siempre llegan. Es la tercera puerta de salida (botón, menú
    /// y teclado) para que ocultar la lista nunca deje al usuario encerrado.
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F9)
        {
            ToggleCompactView();
            return true;
        }
        // Los atajos que anuncia el menú del botón «Añadir». Estaban SOLO en la barra de
        // menús, que viene escondida de fábrica, así que no funcionaban: el menú prometía
        // «Ctrl+O» y no pasaba nada.
        if (keyData == (Keys.Control | Keys.O))
        {
            AddItems();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Shift | Keys.O))
        {
            AddFolder();
            return true;
        }
        // Ctrl+V dentro de XoPy pega lo que haya en el portapapeles… salvo que se esté
        // escribiendo en una caja de texto (ahí Ctrl+V es pegar texto, como siempre).
        if (keyData == (Keys.Control | Keys.V) && ActiveControl is not TextBoxBase)
        {
            _ = PasteFromClipboardAsync(null);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.A && e.Control)
        {
            SelectAllRows();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Delete)
        {
            RemoveSelected();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.F2)
        {
            BeginRenameSelected();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Up && e.Alt)
        {
            MoveSelected(-1);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Down && e.Alt)
        {
            MoveSelected(1);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Home && e.Alt)
        {
            MoveSelectedToEdge(top: true);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.End && e.Alt)
        {
            MoveSelectedToEdge(top: false);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right)
        {
            foreach (var folder in SelectedItems().Where(item => item.Kind == ItemKind.Folder))
            {
                SetFolderExpanded(folder, true);
                var first = Children(folder).FirstOrDefault();
                if (first is not null) SelectRows(new[] { first.Id });
            }
            RebuildRows();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Left)
        {
            foreach (var folder in SelectedItems().Where(item => item.Kind == ItemKind.Folder))
                SetFolderExpanded(folder, false);
            RebuildRows();
            e.Handled = true;
        }
    }

    private void ListMouseDown(object? sender, MouseEventArgs e)
    {
        var info = _list.HitTest(e.Location);
        if (e.Button == MouseButtons.Right && info.Item is not null && !IsRowSelected(info.Item))
        {
            _list.SelectedIndices.Clear();
            SelectRow(info.Item);
        }
        // Clic en la flecha de una carpeta: se pliega o despliega ESE TRAMO, no todos. La
        // zona sensible tiene en cuenta la sangría del nivel, igual que la pinta
        // ListDrawSubItem.
        if (e.Button == MouseButtons.Left && info.Item is not null
            && _planOf.TryGetValue(info.Item, out var entry) && entry.Header)
        {
            var indent = Math.Clamp(entry.Depth, 0, 12) * 18;
            var left = _list.GetItemRect(RowPos(info.Item)).Left + 8 + indent;
            if (e.X >= left - 2 && e.X <= left + 16)
            {
                ToggleBlock(entry);
                return;
            }
        }
    }

    private void ListDoubleClick(object? sender, EventArgs e)
    {
        if (_list.SelectedIndices.Count != 1) return;
        if (SelectedRows()[0].Tag is not TransferItem item) return;
        OpenItem(item);
    }

    private void OpenSelected()
    {
        if (_list.SelectedIndices.Count != 1) return;
        if (SelectedRows()[0].Tag is TransferItem item) OpenItem(item);
    }

    private void OpenItem(TransferItem item)
    {
        try
        {
            if (File.Exists(item.SourcePath))
                ProcesoSeguro.Lanzar(new ProcessStartInfo(item.SourcePath) { UseShellExecute = true });
            else if (Directory.Exists(item.SourcePath))
                OpenFolder(item.SourcePath);
        }
        catch (Exception ex)
        {
            SetStatus("No se pudo abrir: " + ex.Message);
        }
    }

    private static void OpenFolder(string path)
    {
        try
        {
            if (Directory.Exists(path))
                ProcesoSeguro.Lanzar(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void OpenSelectedFolder()
    {
        if (_list.SelectedIndices.Count != 1) return;
        if (SelectedRows()[0].Tag is not TransferItem item) return;
        var folder = Directory.Exists(item.SourcePath) ? item.SourcePath : Path.GetDirectoryName(item.SourcePath);
        if (!string.IsNullOrEmpty(folder)) OpenFolder(folder);
    }

    // ---------------------------------------------------------------- transferencias

    private async void StartTransfer(OperationType operation, bool automatica = false)
    {
        try
        {
            await StartTransferAsync(operation, automatica);
        }
        catch (Exception ex)
        {
            FileLog.Write("Error iniciando transferencia: " + ex);
            ShowError("No se pudo iniciar la transferencia: " + CopyEngine.Describe(ex));
        }
    }

    /// <summary>Deja la lista esperando turno; se lanzará sola al terminar la que va delante.</summary>
    private void QueueListForLater(OperationType operation)
    {
        if (_activeList is null) { SetStatus("Ya hay una transferencia en curso."); return; }
        _activeList.Queued = true;
        _activeList.QueuedOperation = operation;
        UpdateJobs();
        // Si la de delante está parada, se avisa: si no, el usuario se queda mirando una
        // lista «esperando turno» que no arranca nunca y parece que XoPy no hace nada.
        SetStatus(EngineOf(FirstRunningList()).IsPaused
            ? $"«{_activeList.DisplayName}» esperará turno. Ojo: la copia de delante está EN PAUSA y no arrancará nada hasta que la reanudes."
            : $"«{_activeList.DisplayName}» esperará turno: arrancará al terminar la copia actual.");
    }

    /// <summary>
    /// COPIAR A LA VEZ, SIN ABRIR OTRA VENTANA. La lista que se está viendo arranca con el
    /// segundo motor y las dos copias avanzan en paralelo dentro de esta ventana; en el
    /// panel TRABAJOS se ve cuál es cuál y se pasa de una a otra con un clic. Antes esto
    /// abría otro XoPy y, además, la ventana nueva recibía la petición por el camino de
    /// las instancias repetidas: acababa copiando lo que ya estaba copiando la primera.
    /// </summary>
    private void StartSideBySide(OperationType operation)
    {
        if (_activeList is null)
        {
            SetStatus("Crea una lista de copia (botón + del panel TRABAJOS) para copiar a la vez.");
            return;
        }
        if (IsListRunning(_activeList))
        {
            SetStatus($"«{_activeList.DisplayName}» ya se está copiando. Cambia a otra lista para lanzarla a la vez.");
            return;
        }
        if (!_activeList.Items.Any(item => item.Kind != ItemKind.Folder))
        {
            SetStatus("Esta lista no tiene archivos que copiar.");
            return;
        }
        // Con un motor por lista, «copiar a la vez» es sencillamente copiar: la lista que
        // estás viendo arranca con el suyo y las demás siguen con lo que estaban.
        _activeList.Queued = false;
        StartTransfer(operation);
    }

    /// <summary>
    /// Entrecomilla una ruta para la línea de órdenes de Windows. LA BARRA FINAL IMPORTA:
    /// en «E:\» la barra anula la comilla de cierre y todo lo que viene detrás acaba
    /// metido dentro del destino (era el fallo de la extensión del Explorador). La regla
    /// de Windows es duplicar las barras que preceden a la comilla.
    /// </summary>
    private static string Quote(string value)
    {
        var text = value ?? string.Empty;
        var tail = 0;
        while (tail < text.Length && text[text.Length - 1 - tail] == '\\') tail++;
        return '"' + text + new string('\\', tail) + '"';
    }

    /// <summary>
    /// REINICIA EL EXPLORADOR PARA REFRESCAR SU MENÚ. El menú del botón derecho lo dibuja
    /// una DLL que el Explorador se guarda EN MEMORIA: cuando XoPy se actualiza, el archivo
    /// nuevo está en el disco pero el Explorador sigue enseñando el texto antiguo (por
    /// ejemplo «Pegar  (XoPy)» en vez de «Pegar») hasta cerrar la sesión. Reiniciar el
    /// Explorador tarda un segundo y no cierra ningún programa.
    /// </summary>
    private void RepairExplorerMenu()
    {
        var choice = PromptDialog.Ask(this, _palette, "Refrescar el menú del Explorador",
            "Se reiniciará el Explorador de Windows para que cargue la versión actual del menú de XoPy.",
            "Qué pasa al hacerlo:\n" +
            "· La barra de tareas y el escritorio parpadean un instante.\n" +
            "· NO se cierra ningún programa ni se pierde nada; las ventanas de carpetas abiertas sí se cierran.\n" +
            "· Hace falta cuando el menú del botón derecho sigue enseñando el texto de una versión anterior.",
            new[] { "Reiniciar el Explorador", "Cancelar" });
        if (choice != 0) return;

        try
        {
            // Antes de reiniciar: asegurarse de que las claves apuntan a la DLL de ESTA
            // instalación (si se movió la carpeta, el Explorador cargaba la de antes).
            try { ShellIntegration.EnsurePasteExtension(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            // Espera REAL a que el Explorador se cierre (antes, 900 ms fijos: en un equipo lento no bastaban y
            // se lanzaba otro Explorador encima del que aún se cerraba).
            foreach (var process in Process.GetProcessesByName("explorer"))
            {
                try { process.Kill(); process.WaitForExit(5000); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            // Windows suele levantarlo solo; si no, se lanza a mano.
            if (Process.GetProcessesByName("explorer").Length == 0)
            {
                var shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                ProcesoSeguro.Lanzar(new ProcessStartInfo(shell) { UseShellExecute = true });
            }
            SetStatus("Explorador reiniciado: el menú del botón derecho ya es el de esta versión de XoPy.");
        }
        catch (Exception ex)
        {
            ShowError("No se pudo reiniciar el Explorador: " + CopyEngine.Describe(ex) +
                      "\n\nPuedes hacerlo a mano desde el Administrador de tareas (Explorador de Windows → Reiniciar).");
        }
    }

    /// <summary>
    /// Mete a XoPy en la lista blanca de la protección contra ransomware de Windows. Es
    /// LA causa del «Acceso denegado (error 5)» al copiar al Escritorio, a Documentos o a
    /// Imágenes en los equipos que la tienen activada: los permisos de la carpeta están
    /// bien, pero Windows corta la escritura de todo programa que no esté en esa lista.
    /// </summary>
    private void AllowControlledFolderAccess()
    {
        var active = CopyEngine.ControlledFolderAccessEnabled();
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var estado = active
            ? "El «Acceso controlado a carpetas» está ACTIVADO en este equipo."
            : "El «Acceso controlado a carpetas» parece APAGADO. Si aun así XoPy no puede escribir en " +
              "tus carpetas, prueba igualmente: no cuesta nada y deja a XoPy permitido para siempre.";
        var prueba = CopyEngine.CanWriteInFolder(desktop)
            ? "Ahora mismo XoPy SÍ puede escribir en tu Escritorio."
            : "Ahora mismo XoPy NO puede escribir en tu Escritorio.";

        var choice = PromptDialog.Ask(this, _palette, "Permitir XoPy en Seguridad de Windows",
            "Se añadirá XoPy.exe a la lista de programas permitidos del «Acceso controlado a carpetas». " +
            "Windows pedirá confirmación de administrador.",
            estado + "\n" + prueba + "\n\nEquivale a hacerlo a mano en: Seguridad de Windows → " +
            "Protección contra virus y amenazas → Protección contra ransomware → " +
            "Permitir una aplicación a través del Acceso controlado a carpetas.",
            new[] { "Permitir XoPy", "Cancelar" });
        if (choice != 0) return;

        if (CopyEngine.TryAllowInControlledFolderAccess(out var message))
        {
            var ahora = CopyEngine.CanWriteInFolder(desktop)
                ? " Comprobado: XoPy ya puede escribir en el Escritorio."
                : " Aviso: el Escritorio sigue sin admitir escritura; puede que la causa sea otra (antivirus o permisos de la carpeta).";
            SetStatus(message + ahora);
        }
        else
        {
            ShowError(message);
        }
    }

    /// <summary>
    /// Pregunta, una vez por lista, si se acepta el reemplazo sin espacio para los dos (ver StartTransfer).
    /// </summary>
    private bool ConfirmarReemplazoSinEspacio(TransferList? list, long neto, long bruto)
    {
        if (list is null) return true;
        var clave = neto + "|" + bruto;
        if (clave == list.ReplaceSpaceConfirmedKey) return true;
        var answer = XoMessage.Show(this,
            "No caben los archivos nuevos junto a los que van a sustituir. XoPy quitará cada archivo antiguo\n" +
            "justo antes de copiar su sustituto.\n\n" +
            "Si la copia se cancela, se interrumpe o falla a mitad de un archivo, ese archivo antiguo se pierde\n" +
            "(el nuevo no llega a estar completo).\n\n¿Continuar?",
            "XoPy: reemplazo sin espacio", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
        {
            SetStatus("Copia cancelada: no se confirmó el reemplazo sin espacio para los dos.");
            return false;
        }
        list.ReplaceSpaceConfirmedKey = clave;
        return true;
    }

    /// <summary>
    /// Carpetas de destino (de todos los destinos de la lista) que NO están dentro de la raíz elegida:
    /// uniones o enlaces de una subcarpeta a otro sitio. Vacía si todo está bien.
    /// </summary>
    private List<string> DestinosQueSalenDeLaRaiz(OperationType operation, TransferList list)
    {
        var motivos = new List<string>();
        if (operation is not (OperationType.Copy or OperationType.Move)) return motivos;
        var destino = ReferenceEquals(list, _activeList) ? _destination.Text.Trim() : (list.Destination ?? string.Empty).Trim();
        var raices = new List<string>();
        if (destino.Length > 0) raices.Add(destino);
        raices.AddRange(ExtraDestinations(operation));
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in list.Items)
        {
            if (string.IsNullOrEmpty(item.RelativePath)) continue;
            var destinos = string.IsNullOrWhiteSpace(item.DestinationRoot)
                ? raices
                : new List<string> { item.DestinationRoot! };
            foreach (var raiz in destinos)
            {
                var ruta = Path.Combine(raiz, item.RelativePath);
                var carpeta = item.Kind == ItemKind.DirectoryEntry ? ruta : (Path.GetDirectoryName(ruta) ?? raiz);
                if (!vistos.Add(raiz + "\n" + carpeta)) continue;
                if (RutasProtegidas.EstaDentroDeRaiz(carpeta, raiz)) continue;
                motivos.Add(carpeta + "  (sale de " + raiz + ")");
                if (motivos.Count >= 5) return motivos;
            }
        }
        return motivos;
    }

    /// <summary>
    /// Pide UNA confirmación al mandar una copia o un movimiento a una carpeta que un usuario normal no
    /// puede escribir (Windows, Archivos de programa, ProgramData, inicio común, otros perfiles), o si se
    /// va a COPIAR o MOVER archivos que están en una de ellas (al mover se borrarían con permisos de
    /// administrador; al copiar se leerían con ellos).
    /// </summary>
    private bool ConfirmarDestinoProtegido(OperationType operation, TransferList? list)
    {
        if (operation == OperationType.Delete || list is null) return true;
        var destino = ReferenceEquals(list, _activeList)
            ? _destination.Text.Trim()
            : (list.Destination ?? string.Empty).Trim();
        var motivos = new List<string>();
        // TODOS los destinos que de verdad reciben archivos: el principal, los adicionales (--to2 y los de
        // Opciones; antes solo se miraba el principal) y los destinos fijados a un elemento de la lista.
        if (destino.Length > 0 && RutasProtegidas.EsProtegida(destino))
            motivos.Add("Destino: " + destino);
        foreach (var extra in ExtraDestinations(operation))
            if (RutasProtegidas.EsProtegida(extra)) motivos.Add("Destino adicional: " + extra);
        foreach (var propio in list.Items.Select(item => item.DestinationRoot)
                     .Where(ruta => !string.IsNullOrWhiteSpace(ruta)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!string.Equals(propio, destino, StringComparison.OrdinalIgnoreCase) && RutasProtegidas.EsProtegida(propio!))
                motivos.Add("Destino de un elemento: " + propio);
        {
            // Los ORÍGENES también: al copiar se LEEN con permisos de administrador, y al mover además se BORRAN.
            // Cuentan los que estén en una carpeta protegida o se alcancen por una unión. Los archivos se miran por su carpeta (una vez por carpeta, con caché) para que una lista
            // de miles de archivos no haga miles de consultas al sistema de archivos.
            var carpetas = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in list.Items)
            {
                if (item.ParentId is not null || string.IsNullOrEmpty(item.SourcePath)) continue;
                bool protegido;
                if (item.Kind == ItemKind.File)
                {
                    var carpeta = Path.GetDirectoryName(item.SourcePath) ?? item.SourcePath;
                    if (!carpetas.TryGetValue(carpeta, out protegido))
                        carpetas[carpeta] = protegido = RutasProtegidas.EsProtegida(carpeta);
                }
                else
                {
                    protegido = RutasProtegidas.EsProtegida(item.SourcePath);
                }
                if (!protegido) continue;
                motivos.Add((operation == OperationType.Move ? "Origen (se borrará al mover): " : "Origen (se leerá con permisos de administrador): ") + item.SourcePath);
                break;
            }
        }
        motivos = motivos.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (motivos.Count == 0) return true;
        // La clave cubre la operación, el destino, los motivos y TODOS los orígenes de la lista.
        // Cada origen lleva tamaño y fecha de modificación: si el archivo cambia, la confirmación caduca.
        var origenes = list.Items.Where(item => !string.IsNullOrWhiteSpace(item.SourcePath))
            .Select(item => item.SourcePath + HuellaDeOrigen(item.SourcePath))
            .OrderBy(ruta => ruta, StringComparer.OrdinalIgnoreCase);
        var clave = operation + "\n" + destino + "\n" + string.Join("\n", motivos) + "\n" + string.Join("\n", origenes);
        var ahora = DateTime.UtcNow;
        foreach (var caducada in _protectedConfirmedSession.Where(par => par.Value <= ahora).Select(par => par.Key).ToList())
            _protectedConfirmedSession.Remove(caducada);
        if (_protectedConfirmedSession.TryGetValue(clave, out var hasta) && hasta > ahora)
        {
            list.ProtectedConfirmedKey = clave;
            return true;
        }

        var answer = XoMessage.Show(this,
            "Esta operación usa una carpeta del sistema o de otro usuario. XoPy se ejecuta con\n" +
            "permisos de administrador, así que puede leer o modificar archivos que un usuario normal no puede tocar.\n\n" +
            string.Join("\n", motivos) + "\n\n" +
            "¿Continuar? Durante 5 minutos no volverá a preguntarse, mientras no cambien el destino ni los orígenes.",
            "XoPy: carpeta protegida", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
        {
            SetStatus("Copia cancelada: no se confirmó la carpeta protegida.");
            return false;
        }
        list.ProtectedConfirmedKey = clave;
        _protectedConfirmedSession[clave] = ahora + ProtectedConfirmTtl;
        return true;
    }

    /// <summary>Tamaño y fecha de modificación de un origen, para detectar cambios entre confirmación y copia.</summary>
    private static string HuellaDeOrigen(string ruta)
    {
        try
        {
            if (File.Exists(ruta))
            {
                var info = new FileInfo(ruta);
                return $"|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            }
            if (Directory.Exists(ruta)) return $"|dir|{new DirectoryInfo(ruta).LastWriteTimeUtc.Ticks}";
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return "|?";
    }

    private async Task StartTransferAsync(OperationType operation, bool automatica = false)
    {
        // Reservar la preparación ANTES del primer await evita que dos clics durante el
        // análisis de una carpeta preparen y arranquen dos veces la misma lista.
        var list = _activeList;
        // CARPETA PROTEGIDA: XoPy escribe con permisos de administrador. Se pregunta UNA vez al
        // mandar la copia (también si llega por tubería, línea de comandos o Ctrl+V); si se pone
        // en cola, la tanda automática siguiente ya viene confirmada.
        if (list is not null && DestinosQueSalenDeLaRaiz(operation, list) is { Count: > 0 } fuera)
        {
            // Una subcarpeta del destino es una unión o un enlace a otro sitio: no se copia NADA (la comprobación
            // se repite al escribir, por si algo cambia después de confirmar).
            XoMessage.Show(this,
                "XoPy no copia nada: estas carpetas del destino no están dentro de la carpeta elegida\n" +
                "(son uniones o enlaces a otra carpeta):\n\n" + string.Join("\n", fuera) +
                "\n\nElige la carpeta real o quita el enlace.",
                "XoPy: destino fuera de la carpeta elegida", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            SetStatus("Copia cancelada: una subcarpeta del destino es un enlace a otra carpeta.");
            return;
        }
        if (!ConfirmarDestinoProtegido(operation, list))
        {
            // 3.2.5: en arranque automático, cancelar la confirmación dejaba la lista sin estar en cola ni parada:
            // no copiaba y no aparecía «Reanudar». Ahora queda parada, reanudable, y se dice por qué.
            if (automatica && list is not null)
            {
                list.Detenida = true;
                SetStatus($"«{list.DisplayName}» no arrancó: no se confirmó la copia a una carpeta protegida. Pulsa Reanudar para volver a intentarlo.");
                UpdateJobs();
            }
            UpdateButtons();
            return;
        }
        if (list is not null)
        {
            if (!automatica) _spaceCancelledLists.Remove(list.Id);
            else if (_spaceCancelledLists.Contains(list.Id))
            {
                // Antes salía en silencio: la lista en espera no arrancaba y nadie sabía por qué.
                list.Detenida = true;
                SetStatus($"«{list.DisplayName}» no arrancó por falta de espacio que le dijiste que no. Pulsa Reanudar cuando tengas sitio.");
                UpdateJobs();
                UpdateButtons();
                return;
            }
        }
        // 3.2.6 (pedido): MaxActiveJobs limita TODAS las copias, no solo el arranque automático. Si ya hay
        // el máximo de copias activas, la lista espera turno (como «Copiar cuando terminen las demás») y
        // arranca sola al terminar una. Va DESPUÉS de la confirmación de carpeta protegida: así no se pregunta
        // otra vez cuando le toque. Una lista que ya copia no cuenta como nueva.
        if (list is not null && !IsListRunning(list))
        {
            var copiando = CopiasQueOcupanPlaza();
            if (!LimiteDeCopias.HayHueco(copiando, _settings.MaxActiveJobs))
            {
                list.Queued = true;
                list.QueuedOperation = operation;
                UpdateJobs();
                UpdateButtons();
                SetStatus($"«{list.DisplayName}» espera turno: ya copian {copiando} de {LimiteDeCopias.Efectivo(_settings.MaxActiveJobs)} listas (máximo en Preferencias). Arrancará al terminar una.");
                return;
            }
        }
        var preparationId = list?.Id ?? Guid.Empty;
        if (_transferPreparations.ContainsKey(preparationId))
        {
            SetStatus("La lista ya se está preparando. Pulsa Detener si quieres cancelar antes de empezar.");
            return;
        }

        var preparation = new CancellationTokenSource();
        _transferPreparations[preparationId] = preparation;
        try
        {
            UpdateButtons();
            await StartTransferForListAsync(operation, list, preparation.Token, automatica);
        }
        catch (OperationCanceledException) when (preparation.IsCancellationRequested)
        {
            SetStatus("Preparación detenida. La transferencia no llegó a empezar.");
        }
        finally
        {
            if (_transferPreparations.TryGetValue(preparationId, out var active)
                && ReferenceEquals(active, preparation))
                _transferPreparations.Remove(preparationId);
            preparation.Dispose();
            ForgetFreeSpaceAnswers();
            UpdateButtons();
        }
    }

    /// <param name="automatica">
    /// true si la tanda la arranca XoPy sola (la siguiente de una lista que copia, o una lista que esperaba turno).
    /// Entonces va TODA la lista pendiente: lo seleccionado no decide qué se copia.
    /// </param>
    private async Task StartTransferForListAsync(OperationType operation, TransferList? list, CancellationToken preparationToken, bool automatica = false)
    {
        // CADA LISTA, LO SUYO. Pulsar Copiar arranca LA LISTA QUE ESTÁS MIRANDO, esté
        // como esté el resto: si otra lista va copiando (o está en pausa), esta empieza a
        // la vez en su propio motor. Antes se preguntaba «¿dónde pongo esto?» o se dejaba
        // en espera y parecía que el botón no hacía nada.
        // LA LISTA QUE SE PULSÓ, no «la que esté activa dentro de un rato». Entre este
        // punto y el arranque del motor puede haber esperas (el análisis de carpetas), y
        // si mientras tanto el usuario se pasa a otra lista, antes se acababa copiando la
        // equivocada o no se copiaba nada.
        preparationToken.ThrowIfCancellationRequested();
        var mine = EngineOf(list);
        if (mine.IsRunning)
        {
            // Lo único que de verdad no se puede: copiar dos veces la misma lista.
            SetStatus(mine.IsPaused
                ? $"«{list?.DisplayName ?? "Esta lista"}» está EN PAUSA: pulsa Reanudar para seguir."
                : $"«{list?.DisplayName ?? "Esta lista"}» ya se está copiando.");
            return;
        }
        var others = RunningLists().Count;
        // Con muchas copias a la vez el disco va peor que de una en una: a partir de
        // cuatro se avisa, pero la decisión es del usuario y la copia arranca igual.
        if (others >= 4)
            SetStatus($"Atención: ya hay {others} copias a la vez. El disco puede ir más lento.");

        if (!_uiReady)
        {
            // Nunca arrancar una transferencia con controles a medio crear: es la causa del
            // NullReferenceException que mostraba «No se pudo iniciar la transferencia».
            SetStatus(_arranqueFallido
                ? "XoPy no pudo preparar la ventana. Ciérrala y ábrela de nuevo."
                : "La ventana aún se está preparando. Espera un momento e inténtalo de nuevo.");
            return;
        }

        if (_pendingScans.Count > 0)
        {
            SetStatus("Terminando de analizar las carpetas…");
            try { await Task.WhenAll(_pendingScans.ToArray()).WaitAsync(preparationToken); }
            catch (OperationCanceledException) when (preparationToken.IsCancellationRequested) { throw; }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        preparationToken.ThrowIfCancellationRequested();

        // Si mientras se analizaban las carpetas el usuario se ha ido a otra lista, se
        // sigue copiando LA QUE PULSÓ: sus elementos raíz, no lo que haya ahora delante.
        var basis = ReferenceEquals(list, _activeList) && !automatica
            ? BasisItems()
            : list?.Items.Where(item => item.ParentId is null).ToList() ?? new List<TransferItem>();
        // Lo que se copia pertenece a ESTA lista. La selección de la vista puede venir de otra
        // lista; se descarta lo ajeno y se dice, en vez de copiar archivos que no son de la lista.
        if (list is not null)
        {
            var propios = new HashSet<Guid>(list.Items.Select(item => item.Id));
            var ajenos = basis.Count(item => !propios.Contains(item.Id));
            if (ajenos > 0)
            {
                FileLog.Write($"Copia de «{list.DisplayName}»: {ajenos} elemento(s) ajenos a la lista descartados.");
                basis = basis.Where(item => propios.Contains(item.Id)).ToList();
            }
        }
        if (basis.Count == 0)
        {
            SetStatus("Añade archivos o carpetas para empezar. Puedes arrastrarlos a esta ventana.");
            return;
        }

        var deleteTargets = new List<TransferItem>();
        var leaves = new List<TransferItem>();

        if (operation == OperationType.Delete)
        {
            deleteTargets = basis;
            if (_settings.ConfirmDelete)
            {
                var totalDelete = deleteTargets.Sum(item => Math.Max(0, item.SizeBytes));
                var message = $"¿Eliminar {deleteTargets.Count} elemento(s) del disco ({Format.Bytes(totalDelete)})?\n\n" +
                              (_settings.UseRecycleBin
                                  ? "Se enviarán a la Papelera de reciclaje.\n\nSi solo quieres quitarlos de la lista, pulsa Supr o el botón — de la barra de la lista."
                                  : "Se eliminarán de forma permanente.\n\nSi solo quieres quitarlos de la lista, pulsa Supr o el botón — de la barra de la lista.");
                if (XoMessage.Show(this, message, "XoPy", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
        }
        else
        {
            // Solo se transfiere lo seleccionado (o todo si no hay selección). Antes además se
            // añadían los hijos de TODAS las carpetas de la lista: al volver a pulsar Copiar
            // entraban archivos que el usuario no había elegido y se remarcaban como Error.
            // SE MIRAN LOS ELEMENTOS DE *ESTA* LISTA. Si la lista que arranca no es la que
            // se está viendo (una que esperaba turno, o la de al lado mientras se trastea
            // con otra), buscar sus hijos en la lista de delante devolvía cero y la copia
            // salía vacía: «le doy a copiar y no hace nada».
            var ownItems = ReferenceEquals(list, _activeList) || list is null ? _items : list.Items;
            // LAS DOS TABLAS SE HACEN UNA VEZ, NO UNA POR CARPETA. Con una carpeta de
            // decenas de miles de archivos, montarlas dentro del bucle era lo que dejaba
            // la ventana en «(No responde)» al pulsar Copiar.
            var childIndex = ChildIndex(ownItems);
            var itemsById = new Dictionary<Guid, TransferItem>(ownItems.Count);
            foreach (var candidate in ownItems) itemsById[candidate.Id] = candidate;

            var bases = new HashSet<Guid>(basis.Select(item => item.Id));
            foreach (var item in basis)
            {
                if (item.Kind == ItemKind.Folder)
                {
                    leaves.AddRange(DescendantsWith(childIndex, item));
                    for (var folder = item.ParentId; folder is { } pid;)
                    {
                        if (!itemsById.TryGetValue(pid, out var parent)) break;
                        bases.Add(parent.Id);
                        folder = parent.ParentId;
                    }
                }
                else
                {
                    leaves.Add(item);
                }
            }
            leaves = leaves
                .Where(item => item.Kind == ItemKind.File || (item.Kind == ItemKind.DirectoryEntry && operation != OperationType.Test))
                .Distinct()
                .ToList();

            // Se copia EN EL ORDEN DE LA LISTA. Antes se usaba el orden en que se añadieron
            // los archivos, así que reordenar cambiaba lo que se veía pero no lo que hacía
            // el motor; ahora subir un archivo lo adelanta de verdad.
            leaves = InVisualOrder(leaves, list);

            // EN ESPERA (3.1.8): lo que quedó sin destino cuando la lista recibió el suyo no se copia hasta
            // que se le elija carpeta. Lo que se elija para lo nuevo no influye en ello.
            var esperando = leaves.Count(item => item.EsperaDestino);
            if (esperando > 0)
            {
                FileLog.Write($"Copia de «{list?.DisplayName}»: {esperando} elemento(s) en espera (sin destino elegido) no se copian.");
                leaves = leaves.Where(item => !item.EsperaDestino).ToList();
            }
            if (leaves.Count == 0)
            {
                SetStatus(esperando > 0
                    ? $"{Format.Files(esperando)} en espera: elige su carpeta (Enviar a → Elegir destino) y pulsa Copiar."
                    : "La carpeta está vacía o no se pudo leer. Revisa los permisos.");
                return;
            }
        }

        var destination = ReferenceEquals(list, _activeList)
            ? _destination.Text.Trim()
            : (list?.Destination ?? string.Empty).Trim();
        if (operation != OperationType.Delete)
        {
            if (destination.Length == 0)
            {
                PromptDestinationAndStart(operation);
                return;
            }

            // ═══ YA ESTÁN AHÍ ═══
            // Lo que se va a copiar o mover VIVE YA en la carpeta de destino.
            //   · MOVER algo a la carpeta en la que ya está NO ES NADA: es lo que pasa al
            //     cortar en una carpeta y pegar en esa misma carpeta. Windows no dice ni
            //     mu, y XoPy tampoco: se quita de la faena lo que ya está ahí, se mueve lo
            //     demás (si hay algo) y se cuenta en la barra de estado. El cuadro «Eso ya
            //     está en esa carpeta» era un estorbo, no un aviso útil.
            //   · Copiar UNOS POCOS (hasta tres) es duplicarlos a propósito, igual que
            //     hace Windows con «archivo - copia»: eso se sigue haciendo sin molestar.
            //   · Copiar MUCHOS sí se pregunta: es el desastre del informe (miles de
            //     «nombre (1)» por copiar el Escritorio sobre el propio Escritorio).
            var yaEstan = basis.Where(item => LivesIn(item, destination)).ToList();
            if (yaEstan.Count > 0 && operation == OperationType.Move)
            {
                _sameFolderBlocked++;
                var sobran = new HashSet<Guid>(yaEstan.Select(item => item.Id));
                var dentroIndex = ChildIndex(ReferenceEquals(list, _activeList) || list is null ? _items : list.Items);
                foreach (var quieto in yaEstan)
                    foreach (var dentro in DescendantsWith(dentroIndex, quieto)) sobran.Add(dentro.Id);

                var quedan = basis.Where(item => !sobran.Contains(item.Id)).ToList();
                if (quedan.Count == 0)
                {
                    // CORTAR Y PEGAR EN LA MISMA CARPETA: no hay nada que hacer y no se
                    // molesta a nadie con un cuadro de error.
                    foreach (var quieto in yaEstan)
                    {
                        quieto.State = ItemState.Skipped;
                        quieto.Error = "Omitido: ya está en esa carpeta; no hay nada que copiar ni mover.";
                    }
                    SyncRows();
                    UpdateFooter();
                    UpdateButtons();
                    SetStatus(yaEstan.Count == 1
                        ? $"«{yaEstan[0].Name}» ya está en esa carpeta: no hay nada que mover."
                        : $"{Format.Files(yaEstan.Count)} ya están en esa carpeta: no hay nada que mover.");
                    return;
                }

                // Parte dentro y parte fuera: se mueve lo que de verdad viene de otro sitio.
                basis = quedan;
                leaves = leaves.Where(item => !sobran.Contains(item.Id)).ToList();
                foreach (var quieto in yaEstan)
                {
                    quieto.State = ItemState.Skipped;
                    quieto.Error = "Omitido: ya estaba en esa carpeta; no se mueve.";
                }
                SetStatus($"{Format.Files(yaEstan.Count)} ya estaban en esa carpeta; se mueve el resto.");
                yaEstan.Clear();
            }
            if (yaEstan.Count > 0)
            {
                var mover = operation == OperationType.Move;
                var duplicadoAdrede = !mover && yaEstan.Count <= 3;
                if (!duplicadoAdrede)
                {
                    _sameFolderBlocked++;
                    // Sin nadie delante (XoPy abierto solo para copiar y cerrarse, o para
                    // la captura del CI) no se puede preguntar: mover se cancela —nunca se
                    // borra un original por las buenas— y copiar sigue adelante.
                    var sinNadie = _sameFolderAnswer < 0
                        && (_startupRequest.ExitWhenDone || _startupRequest.Screenshot);
                    if (sinNadie)
                    {
                        if (mover)
                        {
                            SetStatus("No se ha movido nada: los archivos ya están en esa carpeta.");
                            return;
                        }
                    }
                    else
                    {
                        var nombres = string.Join(", ", yaEstan.Take(3).Select(item => item.Name));
                        if (yaEstan.Count > 3) nombres += $" y {yaEstan.Count - 3} más";
                        var opciones = mover
                            ? new[] { "Elegir otra carpeta…", "Cancelar" }
                            : new[] { "Elegir otra carpeta…", "Duplicar ahí mismo", "Cancelar" };
                        // Se cuenta SIEMPRE que se llega aquí, se conteste a mano o
                        // automáticamente: así las autopruebas pueden exigir que cortar y
                        // pegar en la misma carpeta no llegue nunca a este punto.
                        _sameFolderAsked++;
                        var queHago = _sameFolderAnswer >= 0
                            ? Math.Min(_sameFolderAnswer, opciones.Length - 1)
                            : PromptDialog.Ask(this, _palette,
                                mover ? "Eso ya está en esa carpeta" : "Ya están en esa carpeta",
                                $"{nombres}\n\nya está en:\n{destination}",
                                mover
                                    ? "Mover algo a la carpeta donde ya está no hace nada: XoPy tendría " +
                                      "que duplicarlo como «nombre (1)» y borrar el original. Elige otra carpeta."
                                    : $"Si duplicas, XoPy dejará «nombre (1)» al lado de cada original " +
                                      $"({Format.Files(yaEstan.Count)}). Normalmente lo que quieres es elegir otra carpeta.",
                                opciones);

                        var duplicar = !mover && queHago == 1;
                        if (queHago == 0)
                        {
                            if (_sameFolderAnswer >= 0) return;   // en las pruebas no se abren selectores
                            _pickDestination.Description = mover
                                ? "Elige la carpeta a la que mover"
                                : "Elige la carpeta a la que copiar";
                            if (_pickDestination.ShowDialog(this) != DialogResult.OK) return;
                            var elegida = _pickDestination.SelectedPath?.Trim() ?? string.Empty;
                            if (elegida.Length == 0) return;
                            destination = elegida;
                            if (ReferenceEquals(list, _activeList)) _destination.Text = destination;
                            if (list is not null) list.Destination = destination;
                            UpdateTargetTab();
                        }
                        else if (!duplicar)
                        {
                            SetStatus(mover
                                ? "No se ha movido nada: elige una carpeta distinta de donde ya están."
                                : "No se ha copiado nada.");
                            return;
                        }
                    }
                }
            }

            // Si el destino no es válido se ofrece qué hacer, en lugar de mostrar solo un error.
            var overlapConfirmed = false;
            while (true)
            {
                try
                {
                    // LIMPIEZA PRIMERO, JUICIO DESPUÉS. El aviso «Carpeta de destino no
                    // válida» saltaba con rutas perfectamente buenas: bastaba con que
                    // trajeran comillas («Copiar como ruta de acceso» del Explorador), un
                    // espacio o un punto al final, barras repetidas o un %VARIABLE% sin
                    // resolver para que Path.GetFullPath contestara «parámetro no válido».
                    var cleaned = PathTools.CleanFolder(destination ?? string.Empty);
                    if (cleaned.Length > 0) destination = cleaned;
                    destination = Path.GetFullPath(destination ?? string.Empty);
                    if (operation is OperationType.Copy or OperationType.Move &&
                        FindNestedSourceOverlap(destination, basis) is { } overlappingSource && !overlapConfirmed)
                    {
                        var choice = PromptDialog.Ask(this, _palette, "Origen y destino coinciden",
                            $"El destino es la carpeta de origen o está dentro de ella:\n{overlappingSource}\n\n" +
                            "Si continúas, XoPy creará una copia dentro de esa carpeta. ¿Qué quieres hacer?",
                            null, new[] { "Continuar", "Elegir otro destino…", "Cancelar" });
                        if (choice == 2) return;
                        if (choice == 1)
                        {
                            _pickDestination.Description = "Elige otra carpeta de destino";
                            if (_pickDestination.ShowDialog(this) != DialogResult.OK) return;
                            destination = _pickDestination.SelectedPath ?? string.Empty;
                            overlapConfirmed = false;
                            continue;
                        }
                        overlapConfirmed = true;
                    }
                    // Si la carpeta YA EXISTE no se vuelve a crear: Directory.CreateDirectory
                    // sobre una carpeta protegida (acceso controlado a carpetas, carpeta de
                    // red con permisos justos) puede fallar y disparaba el aviso «Carpeta de
                    // destino no válida» aunque el destino fuese correcto.
                    if (!Directory.Exists(destination))
                    {
                        if (operation != OperationType.Test) Directory.CreateDirectory(destination);
                        if (!Directory.Exists(destination)) throw new DirectoryNotFoundException("La carpeta de destino no existe: " + destination);
                    }
                    break;
                }
                catch (Exception ex)
                {
                    // El aviso dice la RUTA EXACTA y, si hay un carácter prohibido, cuál es:
                    // «no es válida» a secas no dejaba ni saber qué mirar.
                    var culprit = PathTools.FirstForbiddenChar(destination ?? string.Empty);
                    var reason = culprit is null
                        ? CopyEngine.Describe(ex, null, destination)
                        : $"El nombre lleva el carácter «{culprit}», que Windows no admite en rutas.";
                    var choice = PromptDialog.Ask(this, _palette,
                        "Carpeta de destino no válida",
                        "No se pudo usar esta carpeta de destino:\n" + destination,
                        reason + "\n\n¿Qué quieres hacer?",
                        // Sin «usar carpeta predeterminada»: Descargas nunca se propone sola.
                        new[] { "Elegir otra carpeta…", "Crear la carpeta", "Cancelar" });
                    if (choice == 2) return;
                    if (choice == 1)
                    {
                        try { Directory.CreateDirectory(destination ?? string.Empty); }
                        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); /* se vuelve a preguntar */ }
                        continue;
                    }

                    try
                    {
                        if (Directory.Exists(destination)) _pickDestination.SelectedPath = destination;
                    }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    _pickDestination.Description = "Elige otra carpeta de destino";
                    if (_pickDestination.ShowDialog(this) != DialogResult.OK) return;
                    destination = _pickDestination.SelectedPath ?? string.Empty;
                    overlapConfirmed = false;
                }
            }

            // LA CAJA DEL DESTINO ES LA DE LA LISTA QUE SE ESTÁ VIENDO. Si la que arranca
            // es OTRA lista (una en espera, o la de al lado mientras se prepara esta),
            // escribir aquí su carpeta cambiaba el destino que el usuario tiene delante…
            // y la siguiente copia se iba a la carpeta equivocada.
            if (ReferenceEquals(list, _activeList)) _destination.Text = destination;
            if (list is not null) list.Destination = destination;
            _settings.Destination = destination;
            SaveSettingsFile();

            // COMPROBACIÓN DE ESCRITURA ANTES DE EMPEZAR. Si Windows no deja escribir en el
            // destino (acceso controlado a carpetas, carpeta del sistema, unidad en solo
            // lectura), antes se descubría archivo por archivo: doscientos «Acceso denegado
            // (error 5)» seguidos. Ahora se avisa UNA vez, se explica la causa y se ofrece
            // arreglarlo o elegir otra carpeta.
            if (operation != OperationType.Test && !CopyEngine.CanWriteInFolder(destination))
            {
                var hint = CopyEngine.ProtectedFolderHint(destination) ??
                           "Comprueba que la unidad no esté llena ni en solo lectura y que tengas permiso de escritura.";
                var guarded = CopyEngine.ControlledFolderAccessEnabled();
                var buttons = guarded
                    ? new[] { "Permitir XoPy y reintentar", "Elegir otra carpeta…", "Copiar de todas formas", "Cancelar" }
                    : new[] { "Elegir otra carpeta…", "Copiar de todas formas", "Cancelar" };
                var answer = PromptDialog.Ask(this, _palette, "Windows no deja escribir en el destino",
                    "No se puede crear ningún archivo en:\n" + destination, hint, buttons);
                var pick = guarded ? answer : answer + 1;   // misma numeración con o sin el primer botón
                if (pick == 3) return;
                if (pick == 0)
                {
                    if (CopyEngine.TryAllowInControlledFolderAccess(out var message)) SetStatus(message);
                    else { ShowError(message); return; }
                    if (!CopyEngine.CanWriteInFolder(destination))
                    {
                        ShowError("Sigue sin poder escribirse en " + destination + ". Elige otra carpeta de destino.");
                        return;
                    }
                }
                else if (pick == 1)
                {
                    _pickDestination.Description = "Elige otra carpeta de destino";
                    if (_pickDestination.ShowDialog(this) != DialogResult.OK) return;
                    destination = PathTools.CleanFolder(_pickDestination.SelectedPath ?? string.Empty);
                    try { Directory.CreateDirectory(destination); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    if (ReferenceEquals(list, _activeList)) _destination.Text = destination;
                    if (list is not null) list.Destination = destination;
                    _settings.Destination = destination;
                    SaveSettingsFile();
                }
            }
        }

        var additionalDestinations = ExtraDestinations(operation);
        if (operation is OperationType.Copy or OperationType.Move)
        {
            foreach (var extraDestination in additionalDestinations)
            {
                var overlappingSource = FindNestedSourceOverlap(extraDestination, basis);
                if (overlappingSource is null) continue;
                var choice = PromptDialog.Ask(this, _palette, "Origen y destino coinciden",
                    $"El destino adicional es la carpeta de origen o está dentro de ella:\n{overlappingSource}\n\n" +
                    "Si continúas, XoPy creará una copia dentro de esa carpeta. ¿Qué quieres hacer?",
                    null, new[] { "Continuar", "Cancelar" });
                if (choice != 0) return;
            }
        }

        // «Mover» archivos a la misma ruta no es una transferencia: no debe abrir el
        // diálogo de conflicto, crear «(1)» ni contarse como espacio necesario. Se conserva
        // el resto de la selección y se omiten solo los destinos que coinciden en todas las
        // ubicaciones configuradas.
        var skippedSamePath = 0;
        if (operation == OperationType.Move)
        {
            var moveDestinations = new[] { destination }
                .Concat(additionalDestinations)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var noOp = leaves.Where(item => moveDestinations.All(target => TargetIsSource(item, target))).ToList();
            foreach (var item in noOp)
            {
                item.State = ItemState.Skipped;
                item.Error = "Omitido: el origen ya es el destino.";
                item.TransferredBytes = 0;
            }
            skippedSamePath = noOp.Count;
            if (skippedSamePath > 0)
            {
                var noOpIds = noOp.Select(item => item.Id).ToHashSet();
                leaves = leaves.Where(item => !noOpIds.Contains(item.Id)).ToList();
            }
            if (leaves.Count == 0)
            {
                SetStatus(skippedSamePath == 1
                    ? "El origen ya está en ese destino: no hay nada que mover."
                    : $"{Format.Files(skippedSamePath)} ya están en su destino: no hay nada que mover.");
                SyncRows();
                UpdateFooter();
                UpdateButtons();
                return;
            }
        }

        // Se apartan antes los ya completados (o los que perdieron el origen): el cálculo
        // de espacio debe contar solo lo que realmente va a escribirse.
        // Lo que hay que mirar en el DISCO (¿existe el origen?, ¿ya está en el destino?) se mira en UN HILO DE
        // TRABAJO, en lote, solo para los archivos ya copiados. Antes eran dos llamadas al disco por archivo en el
        // hilo de la ventana: volver a copiar una carpeta de 60.000 archivos la dejaba «No responde» al preparar.
        var skippedAlreadyThere = 0;
        var effective = new List<TransferItem>(leaves.Count);
        var yaCopiados = leaves.Where(leaf => leaf.State == ItemState.Completed).ToList();
        // Listas pequeñas: en línea (la preparación sigue siendo síncrona, como siempre). Solo las grandes
        // pasan al hilo de trabajo, para no congelar la ventana.
        static Dictionary<TransferItem, (bool origen, bool enDestino)> ComprobarCopiados(List<TransferItem> items, string destino)
        {
            var resultado = new Dictionary<TransferItem, (bool origen, bool enDestino)>(items.Count);
            foreach (var leaf in items)
            {
                var origen = File.Exists(leaf.SourcePath) || Directory.Exists(leaf.SourcePath);
                var esperado = Path.Combine(string.IsNullOrWhiteSpace(leaf.DestinationRoot) ? destino : leaf.DestinationRoot, leaf.RelativePath);
                // Una pieza devuelta desde el Historial llega sin DestinationPath (se rellena más abajo):
                // si el archivo ya está donde debe, cuenta como copiado y no se vuelve a copiar, para que
                // no salga de Finalizados al pulsar Copiar o Reanudar.
                var mismoDestino = string.IsNullOrEmpty(leaf.DestinationPath)
                                   || string.Equals(leaf.DestinationPath, esperado, StringComparison.OrdinalIgnoreCase);
                var enDestino = origen && mismoDestino && File.Exists(esperado);
                resultado[leaf] = (origen, enDestino);
            }
            return resultado;
        }
        var comprobados = yaCopiados.Count == 0
            ? new Dictionary<TransferItem, (bool origen, bool enDestino)>()
            : yaCopiados.Count < 2000
                ? ComprobarCopiados(yaCopiados, destination)
                : await Task.Run(() => ComprobarCopiados(yaCopiados, destination));
        foreach (var leaf in leaves)
        {
            if (leaf.State == ItemState.Completed)
            {
                var (origen, enDestino) = comprobados.TryGetValue(leaf, out var comprobado) ? comprobado : (true, false);
                if (!origen)
                {
                    leaf.Error = "El archivo de origen ya no existe (se movió o se borró). Añádelo de nuevo.";
                    continue;
                }
                if (enDestino)
                {
                    skippedAlreadyThere++;
                    continue;
                }
            }
            effective.Add(leaf);
        }
        leaves = effective;
        if (leaves.Count == 0)
        {
            SetStatus(skippedAlreadyThere > 0
                ? $"{Format.Files(skippedAlreadyThere)} ya están en el destino. Bórralos del destino para volver a copiarlos."
                : "No hay archivos que se puedan copiar: su origen ya no existe. Añádelos de nuevo.");
            SyncRows();
            return;
        }
        if (skippedAlreadyThere > 0)
            SetStatus($"{Format.Files(skippedAlreadyThere)} ya estaban en el destino; se copian los demás.");

        // Cada elemento usa SU operación si la eligió al añadirlo (cortado = mover, copiado = copiar);
        // el resto sigue la operación de la tanda. Así una lista puede copiar y mover a la vez.
        var anyMove = leaves.Any(leaf => (leaf.RequestedOperation ?? operation) == OperationType.Move);
        // Un MOVER dentro del mismo disco es un renombrado: no necesita espacio libre (ni cuenta para el reemplazo).
        var unSoloDestino = additionalDestinations.Count == 0;
        var required = NetRequiredBytes(leaves, destination, operation, unSoloDestino, SpaceNeeded(leaves, operation, destination, unSoloDestino));
        var freeSpaceMode = FreeSpaceMode.Ignore;
        var availableFreeBytes = 0L;
        // La comprobación de espacio se puede desactivar en Preferencias.
        if (_settings.CheckFreeSpace && operation is OperationType.Copy or OperationType.Move
            && required > 0
            && !ConfirmFreeSpace(destination, required, list, out freeSpaceMode, out availableFreeBytes)) return;

        // REEMPLAZO SIN ESPACIO PARA LOS DOS: si lo neto cabe pero lo bruto no, XoPy quita cada antiguo justo antes
        // de copiar su sustituto. Si la copia se cancela o falla a mitad, ese antiguo se pierde: se pregunta antes.
        var brutoReemplazo = SpaceNeeded(leaves, operation, destination, unSoloDestino);
        if (operation is OperationType.Copy or OperationType.Move
            && _settings.Conflict == ConflictPolicy.Overwrite
            && required > 0 && required < brutoReemplazo
            && !ConfirmarReemplazoSinEspacio(list, required, brutoReemplazo)) return;

        // «Copiar solo lo que quepa»: cero bytes libres también significa cero presupuesto.
        // La selección conserva el orden y no vuelve a iniciar los archivos descartados.
        if (freeSpaceMode == FreeSpaceMode.FitOnly)
        {
            var (kept, dropped) = SelectItemsThatFit(leaves, availableFreeBytes,
                item => CopyEngine.SeRenombraEnMismoVolumen(item, operation, destination, unSoloDestino));
            foreach (var item in dropped)
            {
                item.State = ItemState.Skipped;
                item.Error = "Omitido: no cabe en el espacio libre del destino.";
                item.TransferredBytes = 0;
            }
            leaves = kept;
            SetStatus($"No caben {Format.Files(dropped.Count)}: se copian solo los que entran."
                + (skippedSamePath > 0 ? $" {Format.Files(skippedSamePath)} ya estaban en su destino." : string.Empty));
            if (leaves.Count == 0)
            {
                SyncRows();
                UpdateFooter();
                UpdateButtons();
                ForgetFreeSpaceAnswers();
                return;
            }
        }
        // Los cuadros modales anteriores bombean eventos: «Detener» pudo cancelar mientras
        // se elegía destino, se resolvía el solapamiento o se respondía al aviso de espacio.
        preparationToken.ThrowIfCancellationRequested();

        // En MOVER se guarda el origen antes de tocar el disco: si algo va mal y el usuario
        // necesita recuperar algo, queda una lista con las rutas exactas en
        // %LOCALAPPDATA%\XoPy\mover-*.txt (ubicación de los archivos que se van a mover).
        if (anyMove)
        {
            try
            {
                Directory.CreateDirectory(_store.DataFolder);
                var listPath = Path.Combine(_store.DataFolder, $"mover-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                var lines = leaves
                    .Where(item => (item.RequestedOperation ?? operation) == OperationType.Move)
                    .Where(item => item.Kind is ItemKind.File or ItemKind.DirectoryEntry)
                    .Select(item => item.SourcePath + " -> " + Path.Combine(destination, item.RelativePath))
                    .ToList();
                lines.Insert(0, "# XoPy: archivos que se van a mover. Guárdalo para poder recuperarlos.");
                File.WriteAllLines(listPath, lines);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // La carpeta propia se copia a cada elemento ANTES de arrancar: el motor no conoce a los
        // padres en una tanda siguiente (ver MaterializeOwnRoots).
        MaterializeOwnRoots(list is null ? _items : list.Items);
        var ownIndex = BuildItemIndex(_items);

        foreach (var leaf in leaves)
        {
            leaf.Operation = leaf.RequestedOperation ?? operation;
            leaf.State = ItemState.Pending;
            leaf.TransferredBytes = 0;
            leaf.Error = null;
            leaf.CurrentFile = null;
            leaf.HashSource = null;
            leaf.HashTarget = null;
            leaf.DestinationPath = Path.Combine(OwnRootWith(leaf, ownIndex) ?? destination, leaf.RelativePath);
        }

        // Las carpetas quedan como contenedor; su estado lo decide el resultado de sus hijos.
        foreach (var folder in _items.Where(item => item.Kind == ItemKind.Folder && item.State != ItemState.Completed))
        {
            folder.Operation = folder.RequestedOperation ?? operation;
            folder.TransferredBytes = 0;
            folder.DestinationPath = string.Empty;
        }

        foreach (var target in deleteTargets)
        {
            target.Operation = operation;
            target.State = ItemState.Pending;
            target.TransferredBytes = 0;
            target.Error = null;
        }

        var targets = operation == OperationType.Delete ? InVisualOrder(deleteTargets, list) : leaves;
        if (targets.Count == 0) { SetStatus("No hay elementos que transferir."); return; }

        // Si esta lista recibió ajustes de una sola ejecución que no llegaron a usarse, se aplican ahora.
        if (list is not null && _overridesPorLista.Remove(list.Id, out var pedidoPendiente))
        {
            BeginRunOverrides(pedidoPendiente, fromPipe: true);
            AplicarAjustesPendientes(pedidoPendiente);
        }
        var options = new EngineOptions
        {
            Destination = destination,
            Conflict = _settings.Conflict,
            OnError = _settings.OnError,
            Verify = _settings.WriteChecksumFile && _settings.Verify == VerifyAlgorithm.None ? VerifyAlgorithm.Sha256 : _settings.Verify,
            VerifyAfterCopy = _settings.VerifyAfterCopy,
            ComputeHashes = _settings.WriteChecksumFile,
            RetryCount = _settings.RetryCount,
            Parallelism = Math.Max(1, _settings.Parallelism),
            MultiThreadOn = _settings.MultiThreadCopy,
            MultiThreadAuto = _settings.MultiThreadAuto,
            BufferSize = _settings.BufferKiB * 1024,
            // SIN LÍMITE DE VELOCIDAD: la copia va a la máxima velocidad del disco con cualquier motor.
            // Solo las autopruebas (que necesitan copias lentas para pausar, cancelar o medir) pueden fijarlo.
            // EnAutopruebas cubre todas sus banderas (lo fija la prueba FrenoDeAutopruebas). El ajuste se fuerza a 0
            // al cargar (SettingsStore) y ya no tiene control en la interfaz: un usuario normal nunca llega aquí con límite.
#if XOPY_AUTOPRUEBAS
            SpeedLimitBytesPerSecond = _startupRequest.EnAutopruebas
                ? _settings.SpeedLimitMiB * 1024L * 1024L : 0,
#else
            SpeedLimitBytesPerSecond = 0,
#endif
            PreserveTimestamps = _settings.PreserveTimestamps,
            UseRecycleBin = _settings.UseRecycleBin,
            CopyLockedFiles = _settings.CopyLockedFiles,
            Engine = _engineOverride ?? _settings.Engine,
            ResumePartials = _settings.ResumePartials,
            SecureDeletePasses = _settings.SecureDeletePasses,
            ReplaceSpaceAuthorized = list?.ReplaceSpaceConfirmedKey is not null,
            Destinations = additionalDestinations
        };

        EndRunOverrides();
        // 3.2.5: LA VENTANA SE REDUCE ANTES DE TOCAR LA INTERFAZ. Antes se hacía después de engine.Start y de
        // refrescar filas, barra y pie: con la ventana todavía MAXIMIZADA se pintaba un instante a pantalla
        // completa y luego encogía (lo que se veía al copiar o mover desde la vista grande). Ahora sale
        // directamente en la banda mínima, como si nunca hubiera estado grande.
        if (!_startupRequest.Screenshot)
        {
            _windowFollowsCopies = true;
            try { ShrinkToCopyMinimum(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        _lastOperation = operation;
        _lastDestination = destination;
        // Y APUNTADO TAMBIÉN POR LISTA: con dos o tres copias a la vez, «lo último» no
        // dice nada. Al terminar cada una se mira lo SUYO para el historial, para abrir
        // su carpeta y para saber si hay que limpiar los restos de un movimiento.
        if (list is not null) _lastRunOfList[list.Id] = (operation, destination);
        SaveQueueFile(_store.LastQueueFile, silent: true);
        _footerGraph.Reset();
        _completedAt = DateTime.MinValue;
        _trayPercent = -1;
        _trayError = false;
        _trayPaused = false;

        SyncRows();
        UpdateHashColumns();
        UpdateFooter();
        UpdateButtons();

        // El motor de ESTA lista. Quién está copiando y quién no se sabe preguntándole a
        // cada lista por el suyo (IsListRunning), así que no hay nada que apuntar aparte.
        var engine = EngineOf(list);
        if (list is not null) list.Queued = false;

        // Última barrera: la preparación se puede cancelar durante un modal o al bombear
        // eventos de WinForms, y «Detener» jamás debe iniciar el motor después.
        preparationToken.ThrowIfCancellationRequested();
        // Foto de TODOS los orígenes de la lista (también los que se terminen antes de acabar):
        // el historial la usa para devolver la lista ENTERA si se detiene.
        _runSources[list?.Id ?? Guid.Empty] = (list is null ? _items : list.Items)
            .Where(item => item.ParentId is null && !string.IsNullOrWhiteSpace(item.SourcePath))
            .Select(item => item.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // 3.1.5: MOVER DENTRO DEL MISMO DISCO LO HACE WINDOWS, NO XOPY. Los archivos del mismo volumen se
        // entregan al sistema (SHFileOperation, el copiador del Explorador) y XoPy no los mueve ni los cuenta.
        // Solo con un destino. Lo que no encaja (otro disco, nombres ocupados, rutas largas) sigue por el motor.
        // 3.2.0: también con listas MIXTAS (copiar y mover a la vez): basta con un elemento que sea de mover.
        var hayMovimientos = operation == OperationType.Move
                             || basis.Any(item => (item.RequestedOperation ?? operation) == OperationType.Move);
        if (hayMovimientos && additionalDestinations.Count == 0)
        {
            // Las carpetas raíz se expanden en sus hijos antes (ver arriba), así que aquí se añaden aparte: si
            // Windows puede mover la carpeta entera, sus hijos salen de la cola de una vez.
            var raicesMovibles = basis
                .Where(item => item.Kind == ItemKind.Folder && (item.RequestedOperation ?? operation) == OperationType.Move
                               && item.State == ItemState.Pending && MoverConWindows.EsCandidato(item, out _))
                .ToList();
            var conRaices = targets.Concat(raicesMovibles).ToList();
            var sinTratar = MoverConWindows.MoverEnElMismoDisco(conRaices, Handle, out var renombrados);
            // 3.2.0: los que Windows no movió quedan PENDIENTES en la lista (en espera), no fuera de ella.
            var enEspera = conRaices.Count(item => item.Kind != ItemKind.Folder && item.State == ItemState.Pending
                                                   && !sinTratar.Contains(item));
            targets = sinTratar.Where(item => item.Kind != ItemKind.Folder).ToList();
            if (renombrados > 0)
            {
                FileLog.Write($"Mover: {renombrados} archivo(s) movidos en el mismo disco por Windows (sin motor de XoPy).");
                SyncRows();
                UpdateJobs();
                UpdateFooter();
                UpdateButtons();
            }
            // 3.1.5: si Windows lo ha movido TODO, el motor no arranca y nadie limpiaría las carpetas de origen.
            if (targets.Count == 0 && renombrados > 0)
                MoverConWindows.LimpiarCarpetasOrigen(list is null ? _items : list.Items);
            if (targets.Count == 0)
            {
                SetStatus(enEspera > 0
                    ? $"{Format.Files(enEspera)} en espera en la lista: Windows no los movió. Pulsa Mover de nuevo para intentarlo."
                    : renombrados == 1
                        ? "Movido al instante dentro del mismo disco."
                        : $"{Format.Files(renombrados)} movidos al instante dentro del mismo disco.");
                if (list is not null) OnEngineFinished(engine);
                return;
            }
        }
        // 3.1.5: el progreso inicial cuenta TODA la lista (también lo ya copiado en Finalizados).
        options.ContextoDelProgreso = (list is null ? _items : list.Items).Where(item => item.Kind == ItemKind.File).ToList();
        if (!engine.Start(targets, options))
        {
            var missing = targets.Count(item => item.State == ItemState.Failed && item.Error?.Contains("ya no existe") == true);
            SetStatus(missing > 0
                ? $"No se pudo transferir: {Format.Files(missing)} de origen ya no existen (se movieron antes). Añádelos de nuevo."
                : "No hay archivos pendientes que transferir.");
            ForgetFreeSpaceAnswers();
            UpdateButtons();
            return;
        }

        // ═══ LA VENTANA QUE YA ESTÁ ABIERTA NO SE TOCA ═══
        // Regla nueva, en palabras del usuario: «si voy a hacer una copia y la ventana del
        // copiador está abierta, no necesitas cambiar el tamaño, mantenlo como está; pero
        // si no está abierta, ábrela en el tamaño más pequeño posible».
        // Tiene todo el sentido: si la tenía delante es porque estaba mirando la lista, y
        // encogérsela de golpe era quitarle de la vista justo lo que acababa de preparar.
        // Si estaba escondida (bandeja o minimizada), aparece en la ventana de trabajo:
        // progreso, velocidad y botones, sin el muro de nombres.
        var estabaALaVista = Visible && WindowState != FormWindowState.Minimized;
        // La ventana de copia SIEMPRE arranca en su tamaño mínimo (el que deja ver todos los
        // botones), también si ya estaba delante: antes conservaba el ancho que tuviera.
        // NO se guarda en Preferencias (persist: false): es cómo arranca la copia, no un gusto.
        // Cada copia nueva vuelve a seguir la ventana: arranca en el mínimo aunque antes el
        // usuario hubiera estirado la ventana (el seguimiento se apagaba con esas acciones).
        // ORDEN (3.1.4): primero se reduce y DESPUÉS se muestra. Antes se mostraba con el tamaño
        // de la última vez que se cerró y luego saltaba al mínimo: el parpadeo que reportó el usuario.
        if (!estabaALaVista)
        {
            try { RestoreWindow(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // LA COPIA EMPIEZA CON LA LISTA CONTRAÍDA. Con una carpeta de tres mil archivos
        // abierta, la lista era un muro de nombres imposible de seguir; plegada se ven las
        // carpetas y su avance, y quien quiera el detalle abre la que le interese (o pulsa
        // Ver → Expandir todo).
        ExpandAll(false);

        UpdateButtons();
        if (_trayPauseItem is not null) _trayPauseItem.Text = "Pausar";
        SetStatus(operation switch
        {
            OperationType.Move => "Moviendo archivos…",
            OperationType.Delete => "Eliminando archivos…",
            OperationType.Test => "Verificando archivos…",
            _ => "Copiando archivos…"
        });
        UpdateJobs();
        UpdateButtons();
    }

    private static string? FindNestedSourceOverlap(string destination, IReadOnlyCollection<TransferItem> basis)
    {
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        var normalizedDestination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        foreach (var sourceFolder in basis.Where(item => item.Kind == ItemKind.Folder))
        {
            var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceFolder.SourcePath));
            var childPrefix = source.EndsWith(Path.DirectorySeparatorChar) || source.EndsWith(Path.AltDirectorySeparatorChar)
                ? source
                : source + Path.DirectorySeparatorChar;
            if (normalizedDestination.Equals(source, comparison) || normalizedDestination.StartsWith(childPrefix, comparison))
                return source;
        }
        return null;
    }

    private List<string> ExtraDestinations(OperationType operation)
    {
        var list = new List<string>();
        if (operation == OperationType.Delete) return list;
        foreach (var candidate in _settings.ExtraDestinations)
        {
            try
            {
                if (!Directory.Exists(candidate)) continue;
                var full = Path.GetFullPath(candidate);
                if (!list.Contains(full, StringComparer.OrdinalIgnoreCase)) list.Add(full);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        return list;
    }

    /// <summary>
    /// Refleja el estado del multihilo en el botón: activado se ve con fondo de acento y el
    /// icono en blanco; desactivado queda apagado. Solo cambiar el color del texto no se
    /// distinguía a simple vista y el usuario no sabía si estaba activado.
    /// </summary>
    private void UpdateMultiThreadButton()
    {
        if (_multiThreadButton is null) return;
        var on = _settings.MultiThreadCopy;
        var estado = MultiThreadStateNow(on);
        _multiThreadButton.Text = estado.Text;
        _multiThreadButton.Enabled = estado.Enabled;
        var tooltip = MultiThreadTooltip();
        _multiThreadButton.ToolTipText = tooltip;
        _multiThreadButton.AccessibleName = tooltip;
        // El estado se nota de TRES formas a la vez, que es lo que pedía el usuario:
        //   · el texto           «4»              frente a  «no»
        //   · el fondo           azul de acento   frente a  apagado
        //   · el rayo            blanco encendido frente a  gris
        var lit = estado.Lit;
        _multiThreadButton.BackColor = lit ? _palette.Accent : _palette.Surface;
        _multiThreadButton.ForeColor = lit ? Color.White : _palette.Muted;
        _multiThreadButton.Image = Icons.Glyph(Icons.Lightning, lit ? Color.White : _palette.Muted, 18);
        _multiThreadButton.Font = lit ? _barFontBold : _barFont;
        var fittedWidth = MultiThreadButtonWidthFor(_multiThreadButton.Font, "A88", "16", "NO");
        if (_multiThreadButton.Width != fittedWidth) _multiThreadButton.Width = fittedWidth;
    }

    /// <summary>
    /// Estado del rayo AHORA (3.1.9). AUTOMÁTICO: azul con «A» y, en superíndice, los archivos que se copian
    /// a la vez en este momento. MANUAL ENCENDIDO: azul con el número exacto de Preferencias. APAGADO: «NO».
    /// </summary>
    private (bool Enabled, bool Lit, string Text, string Motivo) MultiThreadStateNow(bool _)
    {
        if (_settings.MultiThreadAuto)
            return (true, true, "A" + Superindice(FilesCopyingNow()), "Automático: XoPy decide cuántos archivos copiar a la vez.");
        if (_settings.MultiThreadCopy)
        {
            var configurado = Math.Max(1, _settings.Parallelism);
            return (true, true, configurado.ToString(), $"Elegido por ti: {configurado} archivos a la vez.");
        }
        return (true, false, "NO", "Apagado: un archivo cada vez.");
    }

    /// <summary>Números en superíndice (¹²³…): el contador en vivo se ve pequeño junto a la «A».</summary>
    internal static string Superindice(int numero)
    {
        if (numero <= 0) return string.Empty;
        const string digitos = "⁰¹²³⁴⁵⁶⁷⁸⁹";
        var texto = new System.Text.StringBuilder();
        foreach (var caracter in numero.ToString())
            texto.Append(digitos[caracter - '0']);
        return texto.ToString();
    }

    /// <summary>Texto del rayo (lo mismo que MultiThreadStateNow).</summary>
    private string MultiThreadLabel() => MultiThreadStateNow(true).Text;

    /// <summary>Hilos ocupados ahora mismo en todos los motores en marcha.</summary>
    private int FilesCopyingNow()
    {
        var total = 0;
        foreach (var engine in _engines.Values)
            if (engine.IsRunning) total += engine.FilesInFlight;
        return total;
    }

    private string MultiThreadTooltip()
    {
        var activos = FilesCopyingNow();
        // 3.2.0: texto único. Número exacto: «N trabajadores como máximo · M activos». Automático: sin máximo
        // (lo decide XoPy), así que solo se dice cuántos activos hay.
        var texto = _settings.MultiThreadAuto
            ? $"Automático · {activos} activos (sin máximo: lo decide XoPy según discos, tamaños y tipos)"
            : _settings.MultiThreadCopy
                ? $"{Math.Max(1, _settings.Parallelism)} trabajadores como máximo · {activos} activos"
                : "Apagado: un archivo cada vez";
        return texto + "\nClic izquierdo: encender o apagar · Clic derecho: automático";
    }

    /// <summary>
    /// CLIC IZQUIERDO (3.1.9): automático o encendido → apagado; apagado → encendido con el número exacto
    /// de Preferencias. Se aplica EN CALIENTE a las copias en marcha.
    /// </summary>
    private void ToggleMultiThread()
    {
        var encender = !_settings.MultiThreadAuto && !_settings.MultiThreadCopy;
        SetMultiThreadMode(false, encender);
    }

    private void ToggleSelectedFilePause()
    {
        if (!ViewEngine.IsRunning) { SetStatus("No hay una transferencia en curso."); return; }
        var childIndex = ChildIndex(_items);
        var files = SelectedItems()
            .SelectMany(item => item.Kind == ItemKind.Folder ? DescendantsWith(childIndex, item) : new[] { item })
            .Where(item => item.Kind == ItemKind.File)
            .DistinctBy(item => item.Id)
            .ToList();
        if (files.Count == 0) { SetStatus("Selecciona uno o varios archivos en la lista."); return; }

        var pause = files.Any(item => !ViewEngine.IsItemPaused(item) && item.State is not (ItemState.Completed or ItemState.Failed or ItemState.Skipped or ItemState.Cancelled));
        foreach (var item in files)
        {
            if (pause) ViewEngine.PauseItem(item);
            else ViewEngine.ResumeItem(item);
        }
        SetStatus(pause ? $"Pausando {Format.Files(files.Count)}…" : $"Reanudando {Format.Files(files.Count)}…");
        SyncRows();
        UpdateFooter();
    }

    private void UpdateListMenuState()
    {
        if (_listMenu is null) return;
        var pauseItem = _listMenu.Items.Find("pause-single-file", false).FirstOrDefault();
        if (pauseItem is null) return;
        var childIndex = ChildIndex(_items);
        var files = SelectedItems().SelectMany(item => item.Kind == ItemKind.Folder ? DescendantsWith(childIndex, item) : new[] { item })
            .Where(item => item.Kind == ItemKind.File).DistinctBy(item => item.Id).ToList();
        var canPause = ViewEngine.IsRunning && files.Any(item => item.State is not (ItemState.Completed or ItemState.Failed or ItemState.Skipped or ItemState.Cancelled));
        pauseItem.Enabled = canPause;
        pauseItem.Text = files.Count > 0 && files.All(ViewEngine.IsItemPaused)
            ? "Reanudar lo seleccionado"
            : "Pausar lo seleccionado";
    }

    private void ListItemDrag(object? sender, ItemDragEventArgs e)
    {
        if (e.Item is not ListViewItem row || row.Tag is not TransferItem item) return;

        // Si se arrastra una fila que forma parte de la selección, se mueven TODAS: antes
        // se seleccionaban cinco archivos, se arrastraban y solo viajaba uno.
        var dragging = SelectedItems();
        if (!dragging.Any(selected => selected.Id == item.Id)) dragging = new List<TransferItem> { item };

        var payload = new DataObject();
        payload.SetData("XoPy.QueueItem", string.Join(";", InVisualOrder(dragging).Select(entry => entry.Id.ToString("D"))));
        // 3.1.5 (c): la lista solo es destino OLE durante su propio arrastre interno.
        _list.AllowDrop = true;
        try { _list.DoDragDrop(payload, DragDropEffects.Move); }
        finally { _list.AllowDrop = false; }
    }

    private void ListDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent("XoPy.QueueItem") == true)
            e.Effect = DragDropEffects.Move;
        else if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            FileDragEnter(sender, e);   // archivos de fuera: mismo criterio que en el resto de la ventana (Mayús = mover)
        else
            e.Effect = DragDropEffects.None;
    }

    /// <summary>
    /// Movimiento sobre la lista: decide el efecto sin escribir en el registro (el de entrada lo escribe ListDragEnter,
    /// una vez por entrada). Antes ListDragEnter se usaba también en DragOver y registraba en cada movimiento.
    /// </summary>
    private void ListDragOver(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent("XoPy.QueueItem") == true)
            e.Effect = DragDropEffects.Move;
        else if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            DecidirEfecto(e, true);
        else
            e.Effect = DragDropEffects.None;
    }

    private void ListDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent("XoPy.QueueItem") == true)
        {
            if (e.Data.GetData("XoPy.QueueItem") is string idText)
            {
                var ids = idText.Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(part => Guid.TryParse(part, out var parsed) ? parsed : Guid.Empty)
                    .Where(parsed => parsed != Guid.Empty)
                    .ToList();
                if (ids.Count > 0) ReorderByDrop(ids, _list.PointToClient(new Point(e.X, e.Y)));
            }
            return;
        }
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) DropPaths(e);
    }

    /// <summary>
    /// Suelta el elemento arrastrado DELANTE de la fila donde se soltó (o detrás, si se
    /// soltó en su mitad de abajo). No hay límites: un archivo puede cruzarse con los de
    /// cualquier otra carpeta.
    ///
    /// Lo único que cambia es el ORDEN. La carpeta de origen, la ruta relativa y la carpeta
    /// de destino se quedan como estaban: arrastrar una fila nunca cambia dónde se copia un
    /// archivo, solo cuándo. La lista lo enseña con la cabecera de su propia carpeta, así
    /// que siempre se ve de dónde sale y a dónde va.
    /// </summary>
    private void ReorderByDrop(List<Guid> draggedIds, Point point)
    {
        var sources = InVisualOrder(_items.Where(item => draggedIds.Contains(item.Id)));
        if (sources.Count == 0) return;

        var childIndex = ChildIndex(_items);
        var block = new HashSet<Guid>();
        foreach (var source in sources) block.UnionWith(BlockIds(source, childIndex));

        var targetRow = _list.HitTest(point).Item;
        if (targetRow?.Tag is TransferItem target)
        {
            if (sources.Any(source => source.Id == target.Id)) return;
            if (block.Contains(target.Id))
            {
                SetStatus("Una carpeta no se puede meter dentro de sí misma.");
                return;
            }
        }

        // Se busca el ancla: la primera fila de archivo (o de carpeta plegada o vacía) que
        // hay a partir del punto donde se soltó. Las cabeceras de carpeta no valen como
        // ancla porque no ocupan sitio propio: se dibujan delante de sus archivos.
        var rows = _plan.Select(entry => entry.Item).ToList();
        int dropIndex;
        if (targetRow is not null)
        {
            dropIndex = RowPos(targetRow);
            var targetBox = _list.GetItemRect(RowPos(targetRow));
            if (point.Y >= targetBox.Top + targetBox.Height / 2) dropIndex++;
        }
        else
        {
            // Soltado en el hueco: arriba del todo o, lo normal, debajo de la última fila
            // para mandarlo al final. Antes no pasaba nada y parecía que el arrastre
            // estuviera roto.
            var last = _list.Items.Count > 0 ? _list.Items[^1] : null;
            dropIndex = last is not null && point.Y > _list.GetItemRect(_list.Items.Count - 1).Bottom ? rows.Count : 0;
        }

        // La fila sobre la que se suelta marca el sitio. Ahora la lista es un árbol de
        // verdad: cada fila ocupa su propio sitio (también las carpetas), así que vale
        // cualquiera que no forme parte de lo que se está arrastrando.
        Guid? anchor = null;
        for (var index = dropIndex; index < rows.Count; index++)
        {
            var candidate = rows[index];
            if (block.Contains(candidate.Id)) continue;
            anchor = candidate.Id;
            break;
        }

        var moved = 0;
        foreach (var source in sources)
            if (MoveBlockBefore(source, anchor)) moved++;

        if (moved == 0)
        {
            SetStatus("La fila ya estaba en ese sitio.");
            return;
        }

        RebuildRows(sources[0].Id);
        foreach (var (source, index) in sources.Select((item, index) => (item, index)))
        {
            if (!TryRowFor(source.Id, out var row)) continue;
            SelectRow(row);
            if (index == 0) FocusRow(row);
        }
        try { _list.Focus(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        ApplyOrderToEngine();
        UpdateFooter();
        var first = sources[0];
        SetStatus(sources.Count > 1
            ? $"{Format.Files(sources.Count)} movidos en la lista. Cada uno sigue copiándose a donde iba."
            : first.Kind == ItemKind.Folder
                ? $"«{first.Name}» movida con todo su contenido. Se copia al mismo sitio de antes."
                : $"«{first.Name}» movido en la lista. Se sigue copiando a {FolderOf(first)}.");
    }

    /// <summary>Carpeta de destino de un archivo, en corto, para contarlo en el pie.</summary>
    private string FolderOf(TransferItem item)
    {
        var relative = item.RelativePath ?? string.Empty;
        var folder = Path.GetDirectoryName(relative);
        return string.IsNullOrWhiteSpace(folder) ? "la carpeta de destino" : $"«{folder}»";
    }

    private void TogglePause()
    {
        var engine = ViewEngine;
        if (!engine.IsRunning) return;
        var paused = !engine.IsPaused;
        engine.SetPaused(paused);
        // El texto, el icono y el color del botón los pone UpdateButtons mirando la lista
        // que se está VIENDO: así nunca dice «Reanudar» sobre una lista que está copiando.
        UpdateButtons();
        SetStatus(paused ? "Transferencia en pausa." : "Transferencia en curso…");
        UpdateFooter();
        // Y LA TARJETA TAMBIÉN. La tarjeta de TRABAJOS seguía diciendo «Copiando ahora»
        // con la copia en pausa y el título de la ventana diciendo «en pausa»: el repaso
        // del reloj solo refrescaba las tarjetas de OTRAS listas, nunca la de la que se
        // está mirando, que es justo la que se acaba de pausar.
        UpdateJobs();
    }

    /// <summary>
    /// EL ARCHIVO QUE LA CABECERA ENSEÑA COMO «EN CURSO». Lo usan la cabecera y «Saltar», así que el botón
    /// salta exactamente el que se ve: primero el que se está copiando o verificando, luego el que el motor
    /// tiene abierto y, por último, el primero en pausa.
    /// </summary>
    /// <summary>
    /// El archivo que muestra la cabecera y el que salta «Saltar». Sale SIEMPRE del motor: el que está abierto, y
    /// si no hay ninguno (entre dos archivos o en pausa), el siguiente en el orden de la cola reordenada.
    /// Antes la cabecera leía la lista en orden original y «Saltar» usaba la cola: no coincidían.
    /// </summary>
    private TransferItem? ArchivoEnCurso()
    {
        if (ViewEngine.IsRunning)
        {
            var enMotor = ViewEngine.ItemInProgress();
            if (enMotor is not null && enMotor.Kind != ItemKind.Folder) return enMotor;
            var siguiente = ViewEngine.NextPending();
            if (siguiente is not null) return siguiente;
        }
        return _items.FirstOrDefault(i => i.Kind != ItemKind.Folder && i.State == ItemState.Paused);
    }

    private void SkipCurrent()
    {
        var engine = ViewEngine;
        if (!engine.IsRunning) { SetStatus("No hay ninguna transferencia en curso."); return; }
        // Saltar funciona TAMBIÉN EN PAUSA: el archivo se abandona donde esté y la copia
        // sigue por el siguiente (si estaba en pausa, al reanudar ya no vuelve a él).
        // EL MISMO ARCHIVO QUE SE VE: la cabecera muestra el primer archivo activo de la lista; el botón
        // salta ese, por su identificador, y ningún otro (antes se marcaban todos los que estaban abiertos).
        var mostrado = ArchivoEnCurso();
        if (!engine.SkipCurrent(mostrado?.Id))
        {
            SetStatus("Ahora mismo no hay ningún archivo abierto que saltar.");
            return;
        }
        // La cabecera pasa al siguiente de inmediato, sin esperar al siguiente refresco. Los contadores
        // («En cola», «Sin copiar») se recalculan en el mismo paso: el archivo saltado ya no cuenta como en cola.
        try { UpdateFooter(); UpdateQueueViewButtons(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        SetStatus(engine.IsPaused
            ? "Archivo saltado. La copia sigue en pausa: pulsa Reanudar para continuar con el siguiente."
            : "Saltando el archivo actual…");
        // REVISIÓN 3.1.2 (3): en pausa, «Saltar» se VE en la lista al momento y la lista se alinea con el
        // siguiente archivo pendiente, para ver cuáles se van saltando.
        if (engine.IsPaused) AlignToNextPending();
    }

    /// <summary>
    /// Fila a la que se desplaza la lista tras «Saltar» en pausa. El archivo que estaba abierto (Pausado,
    /// Verificando o En curso) sigue siendo el que el usuario mira: si existe, se queda a la vista. Solo si
    /// no hay ninguno, se va al siguiente pendiente. Antes se saltaba siempre al pendiente y el archivo en
    /// curso dejaba de verse. Devuelve -1 si no hay fila que mostrar.
    /// </summary>
    internal static int PrimeraFilaAVer((ItemKind Kind, ItemState State)?[] filas)
    {
        for (var i = 0; i < filas.Length; i++)
        {
            if (!filas[i].HasValue) continue;
            var fila = filas[i]!.Value;
            if (fila.Kind == ItemKind.File && (fila.State == ItemState.Paused || fila.State == ItemState.Verifying || fila.State == ItemState.Running))
                return i;
        }
        for (var i = 0; i < filas.Length; i++)
        {
            if (!filas[i].HasValue) continue;
            var fila = filas[i]!.Value;
            if (fila.Kind == ItemKind.File && fila.State == ItemState.Pending)
                return i;
        }
        return -1;
    }

    /// <summary>Refresca la lista y la desplaza hasta el primer archivo pendiente (el siguiente en copiarse).</summary>
    private void AlignToNextPending()
    {
        try
        {
            SyncRows();
            UpdateJobs();
            UpdateFooter();
            var estados = new (ItemKind Kind, ItemState State)?[_list.Items.Count];
            for (var i = 0; i < _list.Items.Count; i++)
            {
                if (_list.Items[i].Tag is TransferItem row) estados[i] = (row.Kind, row.State);
            }
            var indice = PrimeraFilaAVer(estados);
            if (indice >= 0) _list.EnsureVisible(indice);
        }
        catch (Exception ex) { FileLog.Write("Alinear tras Saltar: " + ex.Message); }
    }

    /// <summary>
    /// Listas que ha parado EL USUARIO con «Detener». Se apuntan aquí para que, al llegar
    /// el aviso de fin, la entrada del historial diga «Detenida» y la lista salga de
    /// TRABAJOS en vez de quedarse ahí a medias.
    /// </summary>
    private readonly HashSet<Guid> _stoppedByUser = new();

    private void StopTransfer()
    {
        var preparationId = _activeList?.Id ?? Guid.Empty;
        if (_transferPreparations.TryGetValue(preparationId, out var preparation))
        {
            preparation.Cancel();
            SetStatus("Deteniendo la preparación. No se iniciarán las transferencias pendientes.");
            UpdateButtons();
            return;
        }

        // Lista ya detenida: el mismo botón (que ahora dice Reanudar) la vuelve a poner en marcha.
        if (_activeList?.Detenida == true && !ViewEngine.IsRunning)
        {
            ResumeStoppedList();
            return;
        }

        var engine = ViewEngine;
        if (!engine.IsRunning) return;
        // DETENER DEJA LA LISTA EN TRABAJOS, PARADA. Antes se archivaba al Historial y ya no se
        // podía reanudar desde la lista. Ahora la lista se queda apagada en Trabajos y el botón
        // pasa a «Reanudar». 3.1.6: DETENER NO CAMBIA NI EL TAMAÑO NI LA VISTA DE LA VENTANA. Antes
        // llamaba a ShrinkToCopyMinimum y la ventana se encogía al detener (reportado de nuevo).
        if (_activeList is not null)
        {
            _stoppedByUser.Add(_activeList.Id);
            _activeList.Detenida = true;
        }
        engine.Cancel();
        SetStatus("Copia detenida. La lista queda parada en Trabajos: «Reanudar» sigue donde se quedó (lo copiado no se repite).");
        UpdateJobs();
        UpdateButtons();
    }

    /// <summary>Reanuda una lista detenida a mano. Lo ya copiado no se repite.</summary>
    private void ResumeStoppedList()
    {
        var list = _activeList;
        if (list is null) return;
        list.Detenida = false;
        // Lo que la parada dejó «cancelado» (no llegó a copiarse) vuelve a estar pendiente. Lo ya
        // copiado está en Completed y no se toca, así que no se repite.
        // REVISIÓN 3.1.2 (3): lo que la parada dejó a medias VUELVE A PENDIENTE CONSERVANDO SUS BYTES: el
        // archivo sigue desde su porcentaje (el motor usa el parcial). Los «Sin copiar» (fallidos, saltados)
        // no se tocan: no pasan a la cola ni desaparecen al reanudar.
        foreach (var item in list.Items.Where(item => item.State == ItemState.Cancelled))
        {
            item.State = ItemState.Pending;
            item.Error = null;
        }
        SetStatus($"Reanudando «{list.DisplayName}»…");
        // Reanudar copia TODA la lista pendiente, no lo que esté seleccionado en la vista (sin
        // automatica, la copia usa la selección: un archivo recién vuelto a la cola se quedaba fuera).
        // Quitar la marca de «espacio insuficiente» es parte de pedir la reanudación a mano.
        _spaceCancelledLists.Remove(list.Id);
        StartTransfer(BatchOperationOf(list), automatica: true);
    }

    /// <summary>
    /// DEVUELVE UNA ENTRADA DEL HISTORIAL A TRABAJOS. Se crea una lista nueva con los
    /// mismos orígenes y el mismo destino que tenía, y —si se pide— arranca al momento.
    /// Lo que ya estuviera copiado en el destino se salta solo, así que reanudar una copia
    /// detenida sigue por donde iba en vez de empezar de cero.
    /// </summary>
    /// <summary>SOLO PARA LAS PRUEBAS DE CI: responde al cuadro «Tal como quedó / La lista inicial» (0, 1 o 2 = cancelar).</summary>
#if XOPY_AUTOPRUEBAS
    internal Func<HistoryEntry, int>? _restoreChoiceForTest;
#endif

    /// <summary>Cuadro «Tal como quedó / La lista inicial / Cancelar» para devolver una lista del historial.</summary>
    private int PreguntarRestaurar(HistoryEntry entry, string estado) =>
        PromptDialog.Ask(this, _palette, "Devolver a Trabajos",
            $"«{(string.IsNullOrWhiteSpace(entry.Name) ? "Lista de copia" : entry.Name)}» " +
            $"{estado}.",
            $"Finalizados: {entry.Finished.Count} de {entry.Sources.Count} origen(es)\n" +
            $"Sin copiar: {entry.Pending}   ·   Con error: {entry.Errors}" +
            (entry.Failed.Count > 0 ? $"\nCon error: {string.Join(", ", entry.Failed.Take(5).Select(ruta => Path.GetFileName(ruta)))}{(entry.Failed.Count > 5 ? "…" : string.Empty)}" : string.Empty) + "\n\n" +
            "· Tal como quedó: lo copiado va a Finalizados y lo que faltaba, a Pendientes.\n" +
            "· La lista inicial: todo el origen otra vez en la cola.",
            new[] { "Tal como quedó", "La lista inicial", "Cancelar" });

    private async Task RestoreFromHistoryAsync(HistoryEntry entry, bool start)
    {
        var existentes = entry.Sources.Where(path => File.Exists(path) || Directory.Exists(path)).ToList();
        // 3.1.9: NO se bloquea la lista entera por tener todos sus ORIGENES ausentes. «Tal como quedó» valida
        // cada ELEMENTO (RestoreItemsExactly): lo ya copiado se conserva aunque su origen ya no exista. Solo se
        // corta aquí si no hay ni elementos guardados ni origen que añadir.
        if (existentes.Count == 0 && entry.Items.Count == 0)
        {
            ShowError("No queda nada de aquella lista: sus archivos ya no están donde estaban.");
            return;
        }

        // UNA COPIA PARADA O A MEDIAS: ¿la lista de cuando empezó, o la lista tal como quedó?
        // «Tal como quedó» trae lo copiado a Finalizados y lo que faltaba (y lo que dio error)
        // a Pendientes. «La inicial» vuelve a poner todo el origen en la cola.
        // SIEMPRE se pregunta (2.8.5): también una copia que terminó bien, porque «tal como
        // quedó» y «la inicial» son cosas distintas (la inicial vuelve a copiarlo todo).
        var finalizados = entry.Finished;
        var talComoQuedo = true;
        if (entry.Sources.Count > 0)
        {
            var estado = entry.Stopped ? "se detuvo"
                : entry.Pending > 0 || entry.Errors > 0 ? "quedó a medias"
                : "terminó";
#if XOPY_AUTOPRUEBAS
            var eleccion = _restoreChoiceForTest is { } respuesta ? respuesta(entry) : PreguntarRestaurar(entry, estado);
#else
            var eleccion = PreguntarRestaurar(entry, estado);
#endif
            if (eleccion is not (0 or 1)) return;
            if (eleccion == 1) { finalizados = new List<string>(); talComoQuedo = false; }
        }

        var lista = NewSideList(entry.Destination);
        lista.Name = string.IsNullOrWhiteSpace(entry.Name) ? lista.Name : entry.Name;
        SwitchToList(lista);
        // «TAL COMO QUEDÓ» CON EL DETALLE GUARDADO: cada elemento vuelve tal cual (mismo número de archivos,
        // mismo estado, su destino y su operación). Antes se volvían a añadir las carpetas desde el disco y
        // luego se reconstruía todo por nombres: dos carpetas con el mismo nombre se fundían y faltaban archivos.
        var exacta = talComoQuedo && entry.Items.Count > 0;
        if (exacta)
        {
            HistoryRestore.RestoreItemsExactly(lista.Items, entry.Items);
        }
        else
        {
            if (existentes.Count == 0)
            {
                ShowError("No queda nada de aquella lista: sus archivos ya no están donde estaban.");
                return;
            }
            await AddPathsAsync(existentes, lista, askDestination: false);
            // Cada origen vuelve a SU carpeta si la tuvo (se añadió con «otra carpeta»).
            if (entry.DestinationsBySource.Count > 0)
                foreach (var nuevo in lista.Items.Where(x => x.ParentId is null).ToList())
                    if (entry.DestinationsBySource.TryGetValue(nuevo.SourcePath, out var propia)) nuevo.DestinationRoot = propia;
            MarkRestoredAsFinished(lista, finalizados, talComoQuedo ? entry.FinishedFiles : null);
            if (talComoQuedo)
            {
                MarkRestoredAsFailed(lista, entry.Failed);
                // Los cancelados y saltados vuelven con su estado («Sin copiar»), no como pendientes.
                MarkRestoredAsState(lista, entry.CancelledFiles, ItemState.Cancelled, "Cancelado antes de devolver la lista a Trabajos.");
                MarkRestoredAsState(lista, entry.SkippedFiles, ItemState.Skipped, "Saltado antes: ya estaba en el destino.");
            }
        }
        // «TAL COMO QUEDÓ» CON ALGO YA COPIADO: la lista vuelve PARADA a mano, como si le hubieran dado a
        // Detener. El botón dice «Reanudar» y reanudar sigue donde se quedó: lo copiado no se repite ni
        // sale de Finalizados. Sin nada copiado (o «La lista inicial») queda lista para Copiar.
        var yaCopiado = finalizados.Count > 0 || (talComoQuedo && entry.FinishedFiles.Count > 0)
            || (exacta && entry.Items.Any(r => r.Kind == ItemKind.File && r.State == ItemState.Completed));
        if (!start && yaCopiado && !string.IsNullOrWhiteSpace(lista.Destination)
            && lista.Items.Any(item => item.Kind == ItemKind.File && !IsFinished(item)))
            lista.Detenida = true;
        // La lista de relleno vacía (la de arranque) ya no hace falta: sin esto quedaba una lista
        // «Preparada · 0 archivos» al lado de la restaurada (dos listas en el desplegable, una
        // fantasma). Solo después de montar la restaurada (si no, se quitaría la propia lista, que
        // aún está vacía), y solo se quitan las vacías que no copian ni esperan turno.
        if (lista.Items.Count > 0) DropEmptyLists();
        UpdateJobs();
        UpdateFooter();
        UpdateButtons();

        var perdidos = entry.Sources.Count - existentes.Count;
        var aviso = perdidos > 0 ? $" ({perdidos} ya no existen y se han dejado fuera)" : string.Empty;
        var verbo = lista.Detenida ? "Reanudar" : "Copiar";
        if (!start || string.IsNullOrWhiteSpace(lista.Destination))
        {
            SetStatus(string.IsNullOrWhiteSpace(lista.Destination)
                ? $"«{lista.DisplayName}» de vuelta en Trabajos{aviso}. Elige el destino y pulsa Copiar."
                : $"«{lista.DisplayName}» de vuelta en Trabajos{aviso}. Pulsa {verbo} para seguir.");
            return;
        }
        SetStatus($"Reanudando «{lista.DisplayName}» → {lista.Destination}{aviso}");
        StartTransfer(entry.Operation == OperationType.Move ? OperationType.Move : OperationType.Copy);
    }

    /// <summary>
    /// ¿Esta lista ya ha terminado su trabajo? (tiene archivos, no hay motor copiándola y
    /// todos están copiados, saltados, cancelados o con error). Lo que se pegue a partir de
    /// ahora NO debe caer aquí: empieza una lista nueva.
    /// </summary>
    private bool ListFinished(TransferList? list)
        => list is not null
           && list.Items.Count > 0
           && !IsListRunning(list)
           && list.Items.All(item => item.Kind == ItemKind.Folder || IsFinished(item));

    /// <summary>Cuántas veces se ha frenado una copia por «eso ya está ahí» (autoprueba).</summary>
    private int _sameFolderBlocked;

    /// <summary>
    /// Cuántas veces se ha ENSEÑADO DE VERDAD el cuadro «ya están en esa carpeta». Cortar
    /// y pegar en la misma carpeta ya no lo enseña (no hay nada que avisar), y esto es lo
    /// que lo comprueba en las autopruebas.
    /// </summary>
    private int _sameFolderAsked;

    /// <summary>
    /// Respuesta automática al aviso «ya están ahí», SOLO para las autopruebas (-1 = preguntar
    /// al usuario, que es lo que pasa siempre en el programa de verdad).
    /// </summary>
    private int _sameFolderAnswer = -1;

    /// <summary>
    /// ¿Este elemento (archivo o carpeta) está YA dentro de esa carpeta, es decir, su
    /// carpeta padre es exactamente el destino? Entonces copiarlo ahí solo haría copias
    /// «(1)» y moverlo ahí no haría nada en absoluto.
    /// </summary>
    private static bool LivesIn(TransferItem item, string destination)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(destination) || string.IsNullOrWhiteSpace(item.SourcePath)) return false;
            var parent = Path.GetDirectoryName(Path.GetFullPath(item.SourcePath));
            if (parent is null) return false;
            return string.Equals(parent.TrimEnd('\\'), Path.GetFullPath(destination).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static bool PathsEqual(string first, string second)
    {
        try
        {
            var a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(first));
            var b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(second));
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static bool TargetIsSource(TransferItem item, string destination)
    {
        if (string.IsNullOrWhiteSpace(item.SourcePath) || string.IsNullOrWhiteSpace(destination)) return false;
        try { return PathsEqual(item.SourcePath, Path.Combine(destination, item.RelativePath)); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static (List<TransferItem> Kept, List<TransferItem> Dropped) SelectItemsThatFit(
        IReadOnlyList<TransferItem> items, long freeBytes, Func<TransferItem, bool>? sinEspacio = null)
    {
        var kept = new List<TransferItem>(items.Count);
        var dropped = new List<TransferItem>();
        var budget = Math.Max(0, freeBytes);
        foreach (var item in items)
        {
            // Un renombrado en el mismo disco no ocupa nada: siempre cabe.
            if (sinEspacio is not null && sinEspacio(item)) { kept.Add(item); continue; }
            var size = Math.Max(0, item.SizeBytes);
            if (size > budget)
            {
                dropped.Add(item);
                continue;
            }
            budget -= size;
            kept.Add(item);
        }
        return (kept, dropped);
    }

    /// <summary>Bytes que de verdad se escriben: los movimientos dentro del mismo disco no cuentan.</summary>
    private static long SpaceNeeded(IEnumerable<TransferItem> items, OperationType operation, string destination, bool unSoloDestino)
        => RequiredBytes(items.Where(item => !CopyEngine.SeRenombraEnMismoVolumen(item, operation, destination, unSoloDestino)));

    /// <summary>
    /// Lo que de verdad hace falta en el destino. Si la copia SUSTITUYE archivos (opción «Sobrescribir»), el
    /// antiguo se quita antes de escribir el nuevo (ver CopyCoreAsync), así que su tamaño cuenta a favor.
    /// Solo se mira el disco si, sin contarlo, ya no cabe: en el caso normal no cuesta nada.
    /// </summary>
    private long NetRequiredBytes(List<TransferItem> leaves, string destination, OperationType operation, bool unSoloDestino, long required)
    {
        if (_settings.Conflict != ConflictPolicy.Overwrite || required <= 0) return required;
        var libre = CopyEngine.FreeBytesFor(destination);
        if (libre < 0 || libre >= required) return required;
        long reemplazo = 0;
        foreach (var leaf in leaves)
        {
            if (leaf.Kind != ItemKind.File || string.IsNullOrEmpty(leaf.DestinationPath)) continue;
            if (CopyEngine.SeRenombraEnMismoVolumen(leaf, operation, destination, unSoloDestino)) continue;
            try
            {
                var existente = new FileInfo(leaf.DestinationPath);
                if (existente.Exists) reemplazo += existente.Length;
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        return Math.Max(0, required - reemplazo);
    }

    private static long RequiredBytes(IEnumerable<TransferItem> items)
    {
        long total = 0;
        foreach (var item in items)
        {
            var size = Math.Max(0, item.SizeBytes);
            if (long.MaxValue - total < size) return long.MaxValue;
            total += size;
        }
        return total;
    }

    /// <summary>
    /// Lo que se contestó al cartel de «no cabe», por unidad de destino. Vale mientras
    /// haya copias en marcha o esperando turno; después se olvida (lo limpia
    /// <see cref="ForgetFreeSpaceAnswers"/>).
    /// </summary>
    private readonly Dictionary<string, FreeSpaceMode> _freeSpaceAnswers = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Evita diálogos anidados si Windows bombea otro clic mientras el aviso está abierto.</summary>
    private readonly HashSet<string> _freeSpacePromptsInProgress = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>La unidad de una carpeta («E:\»), o vacío si no se puede saber.</summary>
    private static string UnidadDe(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            return Path.GetPathRoot(Path.GetFullPath(path)) ?? string.Empty;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return string.Empty; }
    }

    /// <summary>
    /// Olvida las respuestas del cartel de espacio. Se llama cuando ya no queda ninguna
    /// copia en marcha ni esperando: la próxima vez que falte sitio se vuelve a preguntar.
    /// </summary>
    private void ForgetFreeSpaceAnswers()
    {
        if (AnyEngineRunning || _lists.Any(list => list.Queued)) return;
        _freeSpaceAnswers.Clear();
    }

    /// <summary>Respuestas simuladas del aviso de espacio (solo pruebas): (raíz, necesario, libre) → 0 seguir, 1 solo lo que quepa, 2 cancelar.</summary>
#if XOPY_AUTOPRUEBAS
    internal Func<string, long, long, int>? _freeSpaceDecisionForTest;
    /// <summary>Espacio libre simulado (solo pruebas).</summary>
    internal long? _freeSpaceAvailableForTest;
#endif
    /// <summary>Cuántas veces se ha preguntado por falta de espacio (lo usan las pruebas).</summary>
    internal int _freeSpacePromptCount;
    /// <summary>
    /// Listas que el usuario CANCELÓ por falta de espacio. Mientras no pulse Copiar a mano, ningún arranque
    /// automático (cola, seguimiento, reintentos al añadir) vuelve a preguntar ni a copiar esa lista.
    /// </summary>
    private readonly HashSet<Guid> _spaceCancelledLists = new();

    private static FreeSpaceMode FreeSpaceModeOf(int choice) => choice switch
    {
        0 => FreeSpaceMode.Ignore,
        1 => FreeSpaceMode.FitOnly,
        _ => FreeSpaceMode.Cancel
    };

    private bool ConfirmFreeSpace(string destination, long requiredBytes, TransferList? targetList,
        out FreeSpaceMode mode, out long availableBytes)
    {
        mode = FreeSpaceMode.Ignore;
        availableBytes = 0;

        // Solo leer la unidad puede no hacerse (ruta rara, unidad que no responde): entonces no hay nada
        // que comprobar y se copia como antes.
        string root;
        try
        {
            root = Path.GetPathRoot(Path.GetFullPath(destination)) ?? string.Empty;
            if (string.IsNullOrEmpty(root)) return true;
            if (requiredBytes <= 0) return true;
            // Espacio de la CARPETA (su volumen), no de la raíz de la unidad padre.
            var libre = CopyEngine.FreeBytesFor(destination);
            if (libre < 0) return true;
            availableBytes = libre;
#if XOPY_AUTOPRUEBAS
            availableBytes = _freeSpaceAvailableForTest ?? libre;
#endif
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return true;
        }
        if (availableBytes >= requiredBytes) return true;

        // La respuesta se comparte por unidad durante la tanda, y el presupuesto de «solo lo que quepa»
        // es la cifra leída ahora.
        if (_freeSpaceAnswers.TryGetValue(root, out mode)) return mode != FreeSpaceMode.Cancel;

        // ShowDialog bombea mensajes: si llega otro clic durante la pregunta, no se anida un segundo aviso.
        if (!_freeSpacePromptsInProgress.Add(root))
        {
            mode = FreeSpaceMode.Cancel;
            SetStatus("Ya hay una decisión de espacio pendiente para este disco. Responde primero al aviso abierto.");
            return false;
        }

        try
        {
            _freeSpacePromptCount++;
#if XOPY_AUTOPRUEBAS
            if (_freeSpaceDecisionForTest is { } decidir)
            {
                mode = FreeSpaceModeOf(decidir(root, requiredBytes, availableBytes));
            }
            else
#endif
            {
                var message = $"En el destino quedan {Format.Bytes(availableBytes)} libres y necesitas {Format.Bytes(requiredBytes)}.\n\n" +
                              "Elige cómo continuar:";
                var detalle =
                    $"Faltan {Format.Bytes(requiredBytes - availableBytes)}.\n\n" +
                    "CONTINUAR DE TODOS MODOS\n" +
                    "Se copia en el orden de la lista hasta que la unidad se llene. Si un archivo ya no\n" +
                    "cabe, XoPy aplicará tu política de errores; no lo reintentará a ciegas.\n\n" +
                    "COPIAR SOLO LO QUE QUEPA\n" +
                    "XoPy aparta ahora los archivos que no caben y copia el resto. Los apartados se\n" +
                    "quedan en «Sin copiar» para enviarlos luego a otro disco.\n\n" +
                    "La respuesta vale para las listas que vayan a esta unidad durante la tanda.";
                var choice = PromptDialog.Ask(this, _palette, "Espacio insuficiente", message, detalle,
                    new[] { "Continuar de todos modos", "Copiar solo lo que quepa", "Cancelar" });
                mode = FreeSpaceModeOf(choice);
            }
        }
        catch (Exception ex)
        {
            // Si el aviso falla, NO se copia sin comprobar: un fallo al preguntar cuenta como «Cancelar».
            FileLog.Write("Aviso de espacio: " + ex.Message);
            mode = FreeSpaceMode.Cancel;
        }
        finally
        {
            _freeSpacePromptsInProgress.Remove(root);
        }

        if (mode == FreeSpaceMode.Cancel)
        {
            CancelForLackOfSpace(targetList, root);
            return false;
        }
        _freeSpaceAnswers[root] = mode;
        return true;
    }

    /// <summary>«Cancelar»: quita la lista en curso y las esperas de esa unidad, y las deja marcadas como canceladas.</summary>
    private void CancelForLackOfSpace(TransferList? targetList, string root)
    {
        var afectadas = new List<TransferList>();
        if (targetList is not null) afectadas.Add(targetList);
        afectadas.AddRange(_lists.Where(list => list.Queued
            && string.Equals(UnidadDe(list.Destination), root, StringComparison.OrdinalIgnoreCase)));
        foreach (var list in afectadas.Distinct())
        {
            list.Queued = false;
            _followUps.Remove(list.Id);
            _spaceCancelledLists.Add(list.Id);
        }
        try { UpdateJobs(); UpdateButtons(); }
        catch (Exception ex) { FileLog.Write("Cancelar por espacio: " + ex.Message); }
        SetStatus("Cancelado: no hay sitio en el destino. Libera espacio o elige otra carpeta.");
    }

    /// <summary>
    /// Pide permiso (desde el hilo del motor) para quitar un archivo antiguo cuando no caben los dos.
    /// Sin permiso no se borra nada: el antiguo queda intacto y el archivo nuevo se omite.
    /// </summary>
    private bool ResolveReplaceSpace(long antiguo, long falta)
    {
        if (!IsHandleCreated || IsDisposed) return false;
        try
        {
            return (bool)Invoke(new Func<bool>(() =>
            {
                var answer = XoMessage.Show(this,
                    "No caben los dos archivos a la vez en el destino.\n\n" +
                    $"XoPy puede quitar el archivo antiguo ({Format.Bytes(antiguo)}) justo antes de copiar el nuevo " +
                    $"(faltan {Format.Bytes(falta)}).\n\n" +
                    "Si la copia se cancela o falla a mitad, ese archivo antiguo se pierde.\n\n¿Quitarlo y continuar?",
                    "XoPy: no cabe en el destino", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                return answer == DialogResult.Yes;
            }));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return false;
        }
    }

    private ConflictChoice ResolveConflict(ConflictPrompt prompt)
    {
        if (!IsHandleCreated || IsDisposed) return ConflictChoice.Rename;

        // Si el usuario (o un script) fijó una política explícita —«--rename», «--overwrite»,
        // «--skip»— se aplica sin preguntar. Antes, al pegar en la misma carpeta salía un
        // diálogo modal aunque se hubiera pedido «renombrar»: en modo desatendido se quedaba
        // esperando para siempre y en el Explorador parecía que no hacía nada.
        var samePath = string.Equals(Path.GetFullPath(prompt.SourcePath), Path.GetFullPath(prompt.TargetPath),
            StringComparison.OrdinalIgnoreCase);
        if (samePath && _settings.Conflict != ConflictPolicy.Ask)
        {
            return _settings.Conflict switch
            {
                ConflictPolicy.Rename => ConflictChoice.Rename,
                ConflictPolicy.Skip => ConflictChoice.Skip,
                ConflictPolicy.Overwrite => ConflictChoice.Rename, // nunca sobrescribir el origen
                _ => ConflictChoice.Rename
            };
        }
        try
        {
            return (ConflictChoice)Invoke(new Func<ConflictChoice>(() => AskConflict(prompt)));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return ConflictChoice.Rename;
        }
    }

    private ConflictChoice AskConflict(ConflictPrompt prompt)
    {
        // Como el Explorador de Windows: pegar donde ya está el archivo crea una copia con otro
        // nombre, sin preguntar y sin tocar el original. Antes salía un diálogo por cada archivo.
        var samePath = string.Equals(Path.GetFullPath(prompt.SourcePath), Path.GetFullPath(prompt.TargetPath),
            StringComparison.OrdinalIgnoreCase);
        if (samePath) return ConflictChoice.Rename;

        // Ventana propia: compara los dos archivos lado a lado (tamaño y fecha, con el más
        // nuevo y el más grande señalados) en vez del muro de texto con dos rutas largas.
        BringUpForPrompt($"conflicto con {Path.GetFileName(prompt.TargetPath)}");
        using var dialog = new ConflictDialog(_palette, prompt);
        var result = dialog.ShowDialog(this);
        FileLog.Write("La copia continúa: el usuario ya ha contestado al conflicto.");
        var choice = result == DialogResult.OK ? dialog.Choice : 3;
        var applyAll = dialog.ApplyToAll;

        return choice switch
        {
            0 => applyAll ? ConflictChoice.OverwriteAll : ConflictChoice.Overwrite,
            1 => applyAll ? ConflictChoice.SkipAll : ConflictChoice.Skip,
            2 => applyAll ? ConflictChoice.RenameAll : ConflictChoice.Rename,
            _ => ConflictChoice.Cancel
        };
    }

    private ErrorChoice ResolveError(ErrorPrompt prompt)
    {
        if (!IsHandleCreated || IsDisposed) return ErrorChoice.Skip;
        try
        {
            return (ErrorChoice)Invoke(new Func<ErrorChoice>(() => AskError(prompt)));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            return ErrorChoice.Skip;
        }
    }

    /// <summary>
    /// Saca la ventana al frente ANTES de preguntar. La copia se queda esperando la
    /// respuesta, así que un cuadro escondido detrás de otras ventanas (o en la bandeja)
    /// parecía una copia colgada: minutos sin avanzar y sin saber por qué. También queda
    /// anotado en el registro, para que luego se vea dónde se estuvo esperando.
    /// </summary>
    private void BringUpForPrompt(string reason)
    {
        FileLog.Write($"La copia se detiene a preguntar ({reason}); esperando respuesta del usuario.");
        try
        {
            SetStatus($"Esperando tu respuesta: {reason}. La copia sigue parada hasta que contestes.");
            if (!Visible || WindowState == FormWindowState.Minimized) RestoreWindow();
            Activate();
            // Un parpadeo en la barra de tareas por si la ventana está detrás de otra cosa.
            try { FlashWindow(Handle, true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindow(IntPtr hwnd, bool invert);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam);

    private const int WM_SETREDRAW = 0x000B;

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint message, uint action, IntPtr changeInfo);

    /// <summary>
    /// Con XoPy elevado, Windows (UIPI) bloquea los mensajes de arrastre y copia que llegan de procesos sin
    /// elevar, como el Explorador. Se permiten solo estos tres mensajes en la ventana indicada.
    /// </summary>
    private static void PermitDropsFromLowerIntegrity(IntPtr hwnd)
    {
        const uint MSGFLT_ALLOW = 1;
        try
        {
            foreach (var mensaje in new uint[] { 0x0233 /* WM_DROPFILES */, 0x004A /* WM_COPYDATA */, 0x0049 /* WM_COPYGLOBALDATA */ })
            {
                if (!ChangeWindowMessageFilterEx(hwnd, mensaje, MSGFLT_ALLOW, IntPtr.Zero))
                    FileLog.Write($"Arrastre UIPI: no se aplicó el filtro 0x{mensaje:X4} a la ventana {hwnd} (error {Marshal.GetLastWin32Error()}).");
            }
        }
        catch (Exception ex) { FileLog.Anotar("filtro UIPI de la ventana de la interfaz", ex); }
    }
    // Desplazamiento de la lista POR MENSAJE. Con el dibujo congelado (WM_SETREDRAW),
    // asignar TopItem no mueve nada: el ListView se guarda el encargo «para luego» y la
    // lista se queda arriba del todo hasta que algún repaso posterior la devuelve a su
    // sitio. Eso es el salto que señala el usuario al mover un archivo. LVM_SCROLL sí
    // mueve el contenido aunque no se esté pintando.
    private const int LVM_FIRST = 0x1000;
    private const int LVM_SCROLL = LVM_FIRST + 20;
    private const int LVM_GETTOPINDEX = LVM_FIRST + 39;
    private const int LVM_SETITEMSTATE = LVM_FIRST + 43;
    private const int LVM_EDITLABEL = LVM_FIRST + 118;
    private const int LVIS_FOCUSED = 0x0001;
    private const int LVIS_SELECTED = 0x0002;
    private int _listFrozen;

    /// <summary>
    /// Bloquea el repintado de la lista con el contador anidable propio de WinForms. Así un
    /// AddRange/EndUpdate interno no puede reactivar el dibujo antes de que se restaure el
    /// scroll y termine el cambio completo.
    /// </summary>
    private void FreezeList(bool frozen)
    {
        if (_list is null) return;
        try
        {
            if (frozen)
            {
                if (_listFrozen++ > 0) return;
                _list.BeginUpdate();
                return;
            }
            if (_listFrozen == 0) return;
            if (--_listFrozen > 0) return;
            _list.EndUpdate();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); _listFrozen = 0; }
    }

    /// <summary>Controles a los que se les ha quitado el repintado (para devolvérselo).</summary>
    private readonly List<Control> _frozenControls = new();
    private int _contentFrozen;

    /// <summary>
    /// CONGELA TODA LA VENTANA, no solo la lista. Cambiar de lista de copia toca MUCHAS
    /// cosas a la vez (las filas, la caja del destino, las pestañas, los botones, el panel
    /// TRABAJOS, el pie): cada control es una ventana de Windows y se pintaba por su
    /// cuenta, así que el salto de una lista a otra se veía como una ráfaga de parpadeos.
    /// Con esto no se pinta NADA mientras dura el cambio y al soltarlo se pinta una sola
    /// vez, ya terminado.
    /// </summary>
    private void FreezeContent(bool frozen)
    {
        try
        {
            if (frozen)
            {
                if (_contentFrozen++ > 0) return;
                _frozenControls.Clear();
                foreach (var control in PaintableControls(_rootLayout))
                {
                    try
                    {
                        // En un ListView se usa el contador anidable de WinForms, nunca un
                        // WM_SETREDRAW ajeno a su BeginUpdate: AddRange puede llamar a
                        // EndUpdate y reactivar el dibujo si los contadores no coinciden.
                        if (ReferenceEquals(control, _list) && control is ListView list)
                            list.BeginUpdate();
                        else
                            SendMessage(control.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                        _frozenControls.Add(control);
                    }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                }
                return;
            }
            if (_contentFrozen == 0) return;
            if (--_contentFrozen > 0) return;
            foreach (var control in _frozenControls)
            {
                try
                {
                    if (control.IsDisposed) continue;
                    if (ReferenceEquals(control, _list) && control is ListView list)
                        list.EndUpdate();
                    else if (control.IsHandleCreated)
                        SendMessage(control.Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            _frozenControls.Clear();
            try
            {
                _rootLayout?.Invalidate(true);
                Update();
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            _contentFrozen = 0;
            _frozenControls.Clear();
        }
    }

    /// <summary>Todos los controles con ventana propia que cuelgan de este (él incluido).</summary>
    private static IEnumerable<Control> PaintableControls(Control? root)
    {
        if (root is null || root.IsDisposed || !root.IsHandleCreated || !root.Visible) yield break;
        yield return root;
        foreach (Control child in root.Controls)
        {
            foreach (var nested in PaintableControls(child)) yield return nested;
        }
    }

    /// <summary>
    /// EL AVISO DE «YA ESTÁ». Suena al terminar una copia. De fábrica es el sonido de
    /// aviso de Windows (y el de error si algo falló), pero se puede poner cualquier .wav
    /// desde Preferencias: «agrega la opción de que salga un sonido al terminar de copiar
    /// y también la opción de cambiar el sonido que tenga».
    /// </summary>
    private void PlayFinishSound(bool conErrores)
    {
        try
        {
            var propio = _settings.FinishSoundFile;
            if (!string.IsNullOrWhiteSpace(propio) && File.Exists(propio))
            {
                // En segundo plano: Play() ya no bloquea, pero cargar un wav grande desde
                // un disco dormido sí, y esto corre en el hilo de la ventana.
                var ruta = propio;
                _ = Task.Run(() =>
                {
                    try
                    {
                        using var player = new System.Media.SoundPlayer(ruta);
                        player.PlaySync();
                    }
                    catch (Exception ex) { FileLog.Write("No se pudo reproducir el sonido elegido: " + ex.Message); }
                });
                return;
            }
            if (conErrores) SystemSounds.Hand.Play();
            else SystemSounds.Asterisk.Play();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private ErrorChoice AskError(ErrorPrompt prompt)
    {
        BringUpForPrompt($"error con {Path.GetFileName(prompt.FilePath)}");
        // «Hacer lo mismo con el resto»: cuando falla una carpeta entera por la misma causa
        // (doscientos archivos con el mismo «acceso denegado»), contestar doscientas veces
        // no es una opción. Marcando la casilla, la respuesta vale para todos los que
        // fallen después.
        // Si el fallo es la protección contra ransomware de Windows, el cuadro ofrece
        // ARREGLARLO ahí mismo: permitir XoPy y reintentar. Antes solo quedaba omitir
        // archivo por archivo sin saber por qué fallaban todos.
        // El botón de arreglarlo sale siempre que el fallo huela a protección de Windows:
        // antes solo aparecía si el texto decía «Acceso controlado», y cuando la detección
        // por registro fallaba (es habitual sin permisos de administrador) el usuario se
        // quedaba sin la única opción que resolvía el problema.
        var guarded = prompt.Message.Contains("Acceso controlado", StringComparison.OrdinalIgnoreCase)
                      || prompt.Message.Contains("ransomware", StringComparison.OrdinalIgnoreCase)
                      || prompt.Message.Contains("carpetas personales", StringComparison.OrdinalIgnoreCase);
        var buttons = guarded
            ? new[] { "Permitir XoPy y reintentar", "Reintentar", "Omitir", "Omitir todos", "Detener" }
            : new[] { "Reintentar", "Omitir", "Omitir todos", "Detener" };
        var answer = PromptDialog.Ask(this, _palette, "Error de transferencia",
            "No se pudo transferir \"" + Path.GetFileName(prompt.FilePath) + "\".",
            prompt.Message + $"\n\nIntento {prompt.Attempt}. Archivo: {prompt.FilePath}",
            buttons,
            "Hacer lo mismo con el resto de archivos que fallen", out var applyToAll);
        var choice = guarded ? answer : answer + 1;
        if (choice == 0)
        {
            if (CopyEngine.TryAllowInControlledFolderAccess(out var message)) SetStatus(message);
            else ShowError(message);
            return ErrorChoice.Retry;
        }
        if (applyToAll && choice == 2) return ErrorChoice.SkipAll;
        return choice switch
        {
            1 => ErrorChoice.Retry,
            2 => ErrorChoice.Skip,
            3 => ErrorChoice.SkipAll,
            _ => ErrorChoice.Abort
        };
    }

    /// <summary>
    /// Fin de un motor, con red de seguridad (3.2.5): si algo falla a mitad del tratamiento, se registra
    /// y AUN ASÍ se intenta arrancar la lista que esperaba turno. Antes, una excepción aquí dejaba las
    /// listas en espera para siempre, sin aviso: «no copia» hasta reiniciar.
    /// </summary>
    private void AlTerminarMotor(CopyEngine engine)
    {
        try
        {
            OnEngineFinished(engine);
        }
        catch (Exception ex)
        {
            FileLog.Write("Error al terminar una copia: " + ex);
            try { StartNextQueuedList(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            UpdateButtons();
        }
    }

    private void OnEngineFinished(CopyEngine engine)
    {
        // Con varias copias a la vez, que termine una NO significa que haya terminado
        // todo: las demás siguen y la ventana no puede comportarse como si estuviera
        // parada. La lista que acaba de terminar puede NO ser la que se está viendo, así
        // que los recuentos y el historial se hacen sobre la que ha copiado de verdad.
        var finishedList = ListOf(engine);
        // Si el motor ya no pertenece a ninguna lista (se archivó o se cerró mientras copiaba), NO se
        // cuentan los elementos de la lista ACTIVA: eran de otra. Se avisa y se sigue con las que esperan.
        if (finishedList is null)
        {
            FileLog.Write("Un motor terminó sin lista asociada (ya archivada o cerrada): se omite su recuento.");
            StartNextQueuedList();
            UpdateButtons();
            return;
        }
        var finishedItems = finishedList.Items;
        // ¿Queda alguna OTRA copia en marcha? Mientras la haya, ni el título, ni la barra
        // de tareas, ni «apagar al terminar» pueden darse por terminados.
        var other = AnyEngineRunning;
        UpdateButtons();

        _sessionBytes = engine.DoneBytes;
        _sessionElapsed = engine.Elapsed;

        var failed = finishedItems.Count(item => item.State == ItemState.Failed);
        var cancelled = finishedItems.Count(item => item.State == ItemState.Cancelled);
        var skipped = finishedItems.Count(item => item.State == ItemState.Skipped);
        var completed = finishedItems.Count(item => item.State == ItemState.Completed && item.Kind != ItemKind.Folder);

        // Lo que hizo ESTA lista (no «lo último que se pulsó en la ventana»).
        var ranOperation = _lastOperation;
        var ranDestination = _lastDestination;
        if (finishedList is not null && _lastRunOfList.TryGetValue(finishedList.Id, out var apuntado))
        {
            ranOperation = apuntado.Operation;
            ranDestination = apuntado.Destination;
        }

        // Una lista puede copiar y mover a la vez (lo cortado se mueve mientras lo demás se copia).
        var movedAny = finishedItems.Any(item => item.Kind != ItemKind.Folder && item.Operation == OperationType.Move);
        var copiedAny = finishedItems.Any(item => item.Kind != ItemKind.Folder && item.Operation == OperationType.Copy);
        var ownItems = finishedList?.Items ?? _items;
        var sinCopiar = ownItems.Count(item => item.Kind != ItemKind.Folder && ViewOf(item) != QueueView.Finished);
        // Orígenes de la lista: los que quedan en ella y los de la foto de la tanda.
        var childIndexDeLaLista = ChildIndex(ownItems);
        var tops = ownItems.Where(item => item.ParentId is null && !string.IsNullOrWhiteSpace(item.SourcePath)).ToList();
        var sourcesDeLaTanda = tops.Select(item => item.SourcePath)
            .Concat(_runSources.TryGetValue(finishedList?.Id ?? Guid.Empty, out var foto) ? foto : Enumerable.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Lo terminado de verdad: un archivo suelto con Completed, o una carpeta cuyos
        // archivos están todos Completed.
        var terminados = tops.Where(item =>
        {
            if (item.Kind != ItemKind.Folder) return item.State == ItemState.Completed;
            var hijos = DescendantsWith(childIndexDeLaLista, item).Where(hijo => hijo.Kind == ItemKind.File).ToList();
            return hijos.Count > 0 && hijos.All(hijo => hijo.State == ItemState.Completed);
        }).Select(item => item.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _runSources.Remove(finishedList?.Id ?? Guid.Empty);
        // Archivos ya copiados dentro de carpetas que NO se terminaron: sin esto, al devolver la copia
        // «tal como quedó» esos archivos volvían a la cola (o no aparecían en Finalizados).
        var terminadosSet = new HashSet<string>(terminados, StringComparer.OrdinalIgnoreCase);
        var finishedFiles = new List<string>();
        foreach (var top in tops.Where(t => t.Kind == ItemKind.Folder && !terminadosSet.Contains(t.SourcePath)))
            foreach (var hijo in DescendantsWith(childIndexDeLaLista, top).ToList())
                if (hijo.Kind == ItemKind.File && hijo.State == ItemState.Completed)
                    finishedFiles.Add(hijo.SourcePath);
        // Orígenes con algún archivo en ERROR: el historial los guarda para que al devolver la
        // copia se sepa cuáles fallaron (vuelven a Pendientes, no a Finalizados).
        // Ahora se guardan los ARCHIVOS con error (no solo el origen de la carpeta): al devolverla,
        // cada uno vuelve como error con su motivo y no como pendiente.
        var conError = ownItems.Where(item => item.Kind == ItemKind.File && item.State == ItemState.Failed)
            .Select(item => item.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // ¿ESTA LISTA LA PARÓ EL USUARIO? Se mira (y se tacha de la lista de paradas) UNA
        // sola vez: hace falta dos veces más abajo —para apuntarlo en el Historial y para
        // decidir si la lista se archiva— y si se consultara otra vez ya no estaría.
        var laParoElUsuario = _stoppedByUser.Remove(finishedList?.Id ?? Guid.Empty);

        // Destino propio de cada origen de primer nivel (si no es el de la lista): al devolver la copia
        // a Trabajos, cada uno vuelve a su carpeta. Sin esto, todo iba a la carpeta de la lista.
        var destinosPropios = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var top in tops)
            if (!string.IsNullOrWhiteSpace(top.DestinationRoot) && !string.IsNullOrWhiteSpace(top.SourcePath))
                destinosPropios[top.SourcePath] = top.DestinationRoot;
        _store.AppendHistory(new HistoryEntry
        {
            Items = ownItems.Select(HistoryRestore.ToHistoryItem).ToList(),
            FinishedAt = DateTime.Now,
            DestinationsBySource = destinosPropios,
            Operation = ranOperation,
            Mixed = movedAny && copiedAny,
            Destination = string.IsNullOrWhiteSpace(ranDestination) ? _destination.Text.Trim() : ranDestination,
            FileCount = completed,
            Bytes = _sessionBytes,
            Seconds = _sessionElapsed.TotalSeconds,
            Errors = failed,
            // De dónde salía y cuánto quedó sin hacer: con esto la entrada del historial se
            // puede DEVOLVER A TRABAJOS y seguir donde se dejó.
            Sources = sourcesDeLaTanda,
            Finished = terminados,
            FinishedFiles = finishedFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Failed = conError,
            // Lo que quedó «Sin copiar» por parada o salto: al devolver la copia vuelve con el mismo estado.
            CancelledFiles = ownItems.Where(item => item.Kind == ItemKind.File && item.State == ItemState.Cancelled)
                .Select(item => item.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            SkippedFiles = ownItems.Where(item => item.Kind == ItemKind.File && item.State == ItemState.Skipped)
                .Select(item => item.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Name = finishedList?.DisplayName ?? string.Empty,
            Pending = sinCopiar,
            Stopped = laParoElUsuario,
            Skipped = skipped
        });
        _history = _store.LoadHistory();

        // ═══ AL TERMINAR, LA CUENTA CLARA: QUÉ SE COPIÓ Y QUÉ NO ═══
        // El usuario lo pidió así de claro: «que al final diga qué fue lo que se copió y
        // qué fue lo que no». Antes la barra ponía «Terminado con 3 errores» y había que
        // ir a buscar cuáles. Ahora se dicen las cuatro cifras de un tirón.
        var resumen = new StringBuilder();
        resumen.Append(ranOperation switch
        {
            _ when movedAny && copiedAny => "Copiados y movidos ",
            OperationType.Move => "Movidos ",
            OperationType.Test => "Verificados ",
            _ => "Copiados "
        });
        resumen.Append(Format.Files(completed));
        if (_sessionBytes > 0) resumen.Append(" · ").Append(Format.Bytes(_sessionBytes));
        if (skipped > 0) resumen.Append("  ·  sin copiar ").Append(Format.Files(skipped)).Append(" (ya estaban o se omitieron)");
        if (failed > 0) resumen.Append("  ·  CON ERROR ").Append(Format.Files(failed));
        if (cancelled > 0) resumen.Append("  ·  cancelados ").Append(Format.Files(cancelled));
        if (failed > 0 || cancelled > 0 || skipped > 0) resumen.Append(".  Están en la pestaña «Sin copiar».");
        else if (skipped > 0) resumen.Append('.');
        _lastSummary = resumen.ToString();
        SetStatus(_lastSummary);

        // Y lo mismo, con nombres y uno por línea, en el registro: ahí queda por escrito
        // cuál es cada archivo que no llegó a su destino.
        if (failed > 0 || cancelled > 0 || skipped > 0)
        {
            var sinHacer = ownItems
                .Where(row => row.Kind != ItemKind.Folder
                              && row.State is ItemState.Failed or ItemState.Cancelled or ItemState.Skipped)
                .ToList();
            FileLog.Write($"Resumen: {resumen}");
            foreach (var row in sinHacer.Take(500))
                FileLog.Write($"  · {row.StateText}: {row.SourcePath}"
                              + (string.IsNullOrWhiteSpace(row.Error) ? string.Empty : "  —  " + row.Error));
            if (sinHacer.Count > 500) FileLog.Write($"  · …y {sinHacer.Count - 500} más.");
        }

        // Si quedan copias esperando turno, el icono NO vuelve al de XoPy todavía: enseña
        // el 100 % de la que acaba de terminar con la chapa de las que siguen. El icono
        // normal vuelve cuando termina la última (TimerTick → RestoreBaseTrayIcon).
        // La copia que acaba de terminar RETIRA SU ICONO; las que siguen se quedan con el
        // suyo y su porcentaje. Cuando no queda ninguna, TimerTick devuelve el icono
        // normal de XoPy (RestoreBaseTrayIcon).
        if (finishedList is not null) RemoveJobTray(finishedList.Id);
        var pending = ActiveJobs();
        if (pending.Count == 0)
        {
            ReplaceTrayIcon(Icons.ProgressIcon(100, _settings.DarkTheme, false, failed > 0, failed == 0));
            SetTrayText(failed > 0 ? $"XoPy — {Format.Plural(failed, "error", "errores")}" : "XoPy — terminado (100 %)");
        }
        _trayPercent = -1;
        _trayJobs = 0;
        _traySignature = string.Empty;
        _completedAt = DateTime.Now;
        if (!other) Text = failed > 0 ? "XoPy — completado con errores" : "XoPy — completado";

        // Si ya no queda nada pendiente EN LA LISTA QUE SE VE, la vista «En cola» se quedaría
        // vacía: se pasa sola a «Finalizados» para enseñar el resultado en vez de una lista
        // en blanco. Si se está mirando otra lista con cosas pendientes, no se toca nada.
        var viendoLaQueTermino = finishedList is null || ReferenceEquals(finishedList, _activeList);
        var quedaPendiente = _items.Any(item => item.Kind != ItemKind.Folder && !IsFinished(item));
        // Al terminar, la lista salta sola a la pestaña que cuenta algo: si hubo fallos,
        // a «Errores» (que es lo que hay que mirar); si no, a «Finalizados».
        if (viendoLaQueTermino && !quedaPendiente && _items.Count > 0 && _queueView == QueueView.Queued)
            _queueView = _items.Any(item => item.Kind != ItemKind.Folder && ViewOf(item) == QueueView.Errors)
                ? QueueView.Errors
                : QueueView.Finished;
        UpdateQueueViewButtons();

        _finishedCount = -1;
        SyncRows();
        UpdateFooter();
        UpdateButtons();
        UpdateJobs();
        RefreshLog();
        ForgetFreeSpaceAnswers();
        if (IsHandleCreated && !other) Taskbar.Clear(Handle);

        if (_settings.PlaySoundWhenDone) PlayFinishSound(failed > 0);

        if (failed == 0 && cancelled == 0) RunCompletionTask();

        if ((ranOperation == OperationType.Move || movedAny) && failed == 0)
        {
            CleanupMovedSourceFolders();
            // Tras un «cortar y pegar» el portapapeles se queda con los archivos ya movidos:
            // el Explorador los seguía mostrando como pendientes de pegar. Se vacía, como
            // hace Windows al terminar el movimiento.
            try
            {
                if (ShellPasteHook.ClipboardIsCut()) Clipboard.Clear();
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // ¿ESTA lista tenía algo apuntado para después? (añadido mientras copiaba). El
        // apunte es de la lista que ha terminado, no de la que se esté mirando: con
        // varias copias a la vez, relanzar «la de delante» arrancaba la equivocada.
        var followUpLaunched = false;
        // 3.1.7: si la parada la pidió EL USUARIO, nunca se relanza la lista. Antes solo se miraban
        // «failed» y «cancelled»: una parada que no dejó ningún archivo como cancelado (p. ej. la
        // copia paró entre dos archivos) arrancaba otra tanda sola, y la copia detenida volvía a
        // ponerse en marcha. Lo que quedó pendiente sigue en la lista y se copia con «Reanudar».
        if (TakeFollowUp(finishedList) is { } followUp)
        {
            if (!laParoElUsuario && failed == 0 && cancelled == 0 && finishedItems.Any(item => item.Kind != ItemKind.Folder && item.State != ItemState.Completed))
            {
                followUpLaunched = true;
                var relanzar = finishedList;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        // Se arranca SOBRE SU LISTA: si el usuario se ha ido a otra, se
                        // vuelve un momento a esta para lanzarla y ya está.
                        if (relanzar is not null && !ReferenceEquals(relanzar, _activeList) && _lists.Contains(relanzar))
                            SwitchToList(relanzar);
                        StartTransfer(followUp, automatica: true);
                    }));
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
        }

        // ═══ LA COPIA TERMINADA SE GUARDA EN EL HISTORIAL Y SE EMPIEZA UNA LISTA NUEVA ═══
        // Era el fallo gordo: la lista se quedaba con todo lo ya copiado y, al pegar otra
        // cosa, XoPy volvía a copiar lo de antes (de ahí los «archivo (1)» por miles) o
        // decía «ya están en el destino» y no hacía nada. Ahora, si ha ido bien, la lista
        // pasa al Historial y en su sitio queda una lista limpia para lo siguiente.
        // NO se archiva si ha habido errores o cancelaciones (se deja a la vista para
        // reintentar), si queda algo pendiente, o si va a arrancar sola otra tanda con
        // esa misma lista.
        var todoHecho = finishedItems.All(item => item.Kind == ItemKind.Folder
            || item.State is ItemState.Completed or ItemState.Skipped);
        // …Y LO MISMO SI LA DETIENE EL USUARIO. Pulsar «Detener» deja la copia a medias y
        // la lista se quedaba ahí ocupando sitio en TRABAJOS con medio trabajo hecho. Lo
        // que el usuario pidió: que salga de los trabajos activos y pase al Historial,
        // de donde se devuelve (y se reanuda) cuando le venga bien. Por eso una parada a
        // mano se archiva aunque haya cancelados y aunque quede cosa pendiente: es justo
        // lo que la hace recuperable.
        if (finishedList is not null && !followUpLaunched && !_startupRequest.Screenshot
            && (laParoElUsuario || (failed == 0 && cancelled == 0 && todoHecho)))
            ArchiveFinishedList(finishedList, force: laParoElUsuario);

        if (_settings.OpenDestinationWhenDone && failed == 0 && cancelled == 0 && ranOperation is OperationType.Copy or OperationType.Move)
            OpenFolder(string.IsNullOrWhiteSpace(ranDestination) ? _destination.Text.Trim() : ranDestination);

        if (failed == 0 && cancelled == 0 && !other && _settings.ShutdownWhenDone)
        {
            // Ruta completa: sin ella, un «shutdown» de otra carpeta del PATH se ejecutaría con privilegios.
            try { ProcesoSeguro.Lanzar(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /t 30") { CreateNoWindow = true, UseShellExecute = false }); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // En modo captura el cierre lo controla CaptureScreenshot, justo después del PNG.
        if (_startupRequest.Screenshot) return;

        // ¿Hay alguna lista ESPERANDO TURNO? Arranca sola, que es lo que el usuario espera al
        // haber elegido «Esperar turno» mientras había otra copia en marcha. Si ya se ha
        // relanzado lo que quedaba de esta misma lista, la de espera va después de esa.
        if (!followUpLaunched && StartNextQueuedList()) return;

        // ---exit: proceso de un solo uso (automatizaciones e integraciones).
        // Se espera a que TODOS los destinos estén escritos: salir en cuanto acaba la copia
        // principal dejaba el segundo destino a medias.
        if (_startupRequest.ExitWhenDone)
        {
            _ = Task.Run(async () =>
            {
                for (var waited = 0; waited < 120000 && AnyEngineRunning; waited += 200)
                    await Task.Delay(200);
                await Task.Delay(800);
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        try { _exitRequested = true; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                        try { Application.Exit(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                        Environment.Exit(0);
                    }));
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); Environment.Exit(0); }
            });
            return;
        }

        // «Cerrar al terminar» solo cierra la VENTANA de la copia; el proceso, el icono de la
        // bandeja y el interceptor de Ctrl+V siguen activos para las próximas copias. Antes se
        // hacía Application.Exit(), que mataba la aplicación entera y dejaba de funcionar.
        if (failed == 0 && cancelled == 0 && !other && _settings.CloseWhenDone && ranOperation is OperationType.Copy or OperationType.Move)
        {
            BeginInvoke(new Action(() => HideAfterTransfer()));
        }
    }

    /// <summary>
    /// Cierra una lista que ya ha terminado: su resumen queda en el Historial (ya se ha
    /// escrito al acabar la copia) y la lista desaparece de la columna TRABAJOS. Si era la
    /// que se estaba viendo, en su sitio aparece una LISTA NUEVA Y VACÍA, lista para la
    /// siguiente copia. Así nunca se vuelve a copiar lo que ya estaba copiado.
    /// </summary>
    private void ArchiveFinishedList(TransferList list, bool force = false)
    {
        if (!_archiveWhenFinished && !force) return;
        if (!_lists.Contains(list)) return;

        // Nada que archivar si la lista está vacía (p. ej. se canceló antes de empezar).
        if (list.Items.Count == 0) return;

        var wasActive = ReferenceEquals(list, _activeList);
        _lists.Remove(list);
        _engines.Remove(list.Id);
        // Ojo: NO se vacía list.Items aquí. Mientras se atiende el final de la copia esa
        // misma colección se sigue consultando (limpieza del movimiento, reintentos…).

        if (wasActive || _activeList is null || !_lists.Contains(_activeList))
        {
            // ¿A DÓNDE SE MIRA AHORA? Por orden:
            //   1. a otra lista que esté COPIANDO (es lo que el usuario quiere ver),
            //   2. a otra lista que tenga archivos esperando,
            //   3. a una lista vacía que ya hubiera (se aprovecha, no se amontonan),
            //   4. y solo si no queda ninguna, se crea una nueva y limpia.
            // Los pasos 1 y 2 son el arreglo: antes se saltaba directamente a crear (o a
            // rescatar) una lista VACÍA, así que con dos o tres copias a la vez, cada vez
            // que terminaba una aparecía una lista en blanco que nadie había pedido. Una
            // lista nueva se crea CUANDO HACE FALTA, no por gusto.
            var siguiente = _lists.FirstOrDefault(IsListRunning)
                            ?? _lists.FirstOrDefault(other => other.Items.Count > 0)
                            ?? _lists.FirstOrDefault(other => other.Items.Count == 0 && !IsListRunning(other))
                            ?? _lists.FirstOrDefault();
            if (siguiente is null)
            {
                // Se deja una lista preparada, pero oculta mientras esté vacía: en la columna
                // Trabajos no debe aparecer «Lista de copia 1 · Sin archivos añadidos».
                siguiente = NewSideList(list.Destination);
                siguiente.Placeholder = true;
            }
            else if (string.IsNullOrWhiteSpace(siguiente.Destination) && siguiente.Items.Count == 0)
            {
                siguiente.Destination = list.Destination;
            }
            SwitchToList(siguiente);
            _queueView = QueueView.Queued;
            UpdateQueueViewButtons();
        }

        // Y DE PASO, LIMPIEZA. Si de tantas idas y venidas quedaron listas vacías sueltas
        // (sin archivos, sin copiar y sin ser la que se está mirando), se cierran: son las
        // «listas de copia vacías» que el usuario ve aparecer solas.
        DropEmptyLists();

        ForgetMeasuredWidths();
        UpdateJobs();
        UpdateFooter();
        UpdateButtons();
        SetStatus("Copia terminada y guardada en el Historial. La lista está lista para la siguiente.");
        // 3.1.7: también al DETENER la ventana se va a la bandeja, junto al reloj, como antes.
        // Va SIN reducir el tamaño antes (ParkWindowAfterCopy solo esconde la ventana).
        ParkWindowAfterCopy();
    }

    /// <summary>
    /// QUÉ HACE LA VENTANA CUANDO UNA COPIA SE ACABA (termine sola o la pare el usuario).
    ///
    /// Lo que pidió el usuario, con sus palabras: «si hay una sola copia, que se cierre la
    /// ventana y se vaya al lado del reloj; si hay varias y termina la que está, que pase
    /// a la ventana de la otra». Y con una condición suya: solo si la ventana estaba a la
    /// vista — si ya la tenía escondida en la bandeja, aquí no se toca nada.
    /// </summary>
    private void ParkWindowAfterCopy()
    {
        if (!_windowFollowsCopies || _exitRequested || _startupRequest.Screenshot) return;
        // Escondida ya, o minimizada: el usuario no está mirando. Se deja como está.
        if (!Visible || WindowState == FormWindowState.Minimized) return;

        // ¿Queda alguna copia en marcha? Entonces la ventana se queda, enseñando ESA.
        var siguen = _lists.Where(IsListRunning).ToList();
        if (siguen.Count > 0)
        {
            var otra = siguen.FirstOrDefault(list => !ReferenceEquals(list, _activeList));
            if (otra is not null)
            {
                SwitchToList(otra);
                SetStatus($"Copia terminada. Ahora se ve «{otra.DisplayName}», que sigue copiando.");
            }
            return;
        }

        // No queda ninguna: la ventana se va al lado del reloj. Si no hay icono en la
        // bandeja, MinimizeToTray deja la ventana donde está (no se pierde XoPy de vista).
        MinimizeToTray(silent: true);
    }

    /// <summary>
    /// CIERRA LAS LISTAS VACÍAS QUE SOBRAN. Una lista sin un solo archivo, que no está
    /// copiando, que no es la que se está mirando y que no espera turno no pinta nada en
    /// TRABAJOS: solo ensucia la columna. Siempre se deja al menos una lista viva.
    /// Devuelve cuántas se han quitado.
    /// </summary>
    private int DropEmptyLists()
    {
        if (_lists.Count <= 1) return 0;
        // ═══ LA LISTA VACÍA TAMBIÉN SE VA AUNQUE SEA LA QUE ESTÁS MIRANDO ═══
        // Lo que veía el usuario: terminaba una copia, soltaba otra carpeta, XoPy le
        // montaba una lista nueva… y la vacía de antes se quedaba ahí para siempre,
        // porque era «la activa» y estaba a salvo. Ahora solo se salva si no hay ninguna
        // otra lista con archivos a la que pasarse.
        var conArchivos = _lists.Any(list => list.Items.Count > 0);
        var sobran = _lists
            .Where(list => list.Items.Count == 0
                           && !IsListRunning(list)
                           && !list.Queued
                           && (conArchivos || !ReferenceEquals(list, _activeList)))
            .ToList();
        // Nunca se quita la última: si todo está vacío, una tiene que quedar.
        while (sobran.Count > 0 && _lists.Count - sobran.Count < 1) sobran.RemoveAt(sobran.Count - 1);
        if (sobran.Count == 0) return 0;
        var tocabaLaActiva = sobran.Any(list => ReferenceEquals(list, _activeList));
        foreach (var list in sobran)
        {
            _lists.Remove(list);
            _engines.Remove(list.Id);
            _followUps.Remove(list.Id);
        }
        // Si la que se ha ido era la lista abierta, hay que abrir otra: lo primero, una
        // que tenga archivos; si no, la que quede.
        if (tocabaLaActiva)
        {
            var siguiente = _lists.FirstOrDefault(list => list.Items.Count > 0) ?? _lists.FirstOrDefault();
            if (siguiente is not null) SwitchToListCore(siguiente);
        }
        UpdateJobs();
        return sobran.Count;
    }

    /// <summary>
    /// Lanza la siguiente lista que estaba esperando turno. Devuelve true si ha arrancado una.
    /// </summary>
    /// <summary>
    /// Copias que ocupan una plaza de MaxActiveJobs: las listas que COPIAN de verdad. Una lista en pausa
    /// no cuenta (no avanza), para que una pausa olvidada no impida arrancar las que esperan.
    /// </summary>
    private int CopiasQueOcupanPlaza() => RunningLists().Count(list => !EngineOf(list).IsPaused);

    private bool StartNextQueuedList()
    {
        var next = _lists.FirstOrDefault(list => list.Queued && list.Items.Count > 0);
        if (next is null) return false;
        // MÁXIMO DE LISTAS ACTIVAS (Preferencias): si ya hay tantas copias en marcha, la lista espera.
        // Se comprueba al terminar cada copia, así que la siguiente arranca en cuanto se libera un hueco.
        if (!LimiteDeCopias.HayHueco(CopiasQueOcupanPlaza(), _settings.MaxActiveJobs)) return false;
        next.Queued = false;
        var operation = next.QueuedOperation;
        // Cada lista tiene su motor, así que la que estaba esperando turno arranca sin
        // más: no hay «motor libre» que buscar ni preguntas que repetir.
        BeginInvoke(new Action(() =>
        {
            try
            {
                SwitchToList(next);
                SetStatus($"Empieza «{next.DisplayName}», que estaba esperando turno.");
                StartTransfer(operation, automatica: true);
            }
            catch (Exception ex)
            {
                // 3.2.5: antes solo se registraba en el log y la lista quedaba muerta (sin cola, sin parada, sin aviso).
                FileLog.Write("No se pudo arrancar la lista en espera: " + ex.Message);
                next.Detenida = true;
                SetStatus($"«{next.DisplayName}» no arrancó tras esperar turno. Pulsa Reanudar.");
                try { UpdateJobs(); UpdateButtons(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
        }));
        return true;
    }

    /// <summary>
    /// Oculta la ventana al terminar una copia dejando XoPy en marcha: el icono de la bandeja,
    /// el interceptor de Ctrl+V y la escucha IPC siguen activos para las próximas copias.
    /// Antes esto llamaba a Application.Exit() y la aplicación dejaba de responder.
    /// </summary>
    private void HideAfterTransfer()
    {
        try
        {
            SaveWindowGeometry();
            // Si el usuario no quiere bandeja, la ventana se minimiza al terminar: ocultarla
            // sin icono la dejaba inaccesible y parecía que se «reabría» sola.
            if (_settings.MinimizeToTray)
            {
                EnsureTrayIcon();
                // Sin tocar ShowInTaskbar: cambiarlo recrea la ventana y, maximizada, la
                // devolvía a la pantalla ella sola.
                Hide();
            }
            else
            {
                WindowState = FormWindowState.Minimized;
                ShowInTaskbar = true;
            }
            SetStatus("Copia terminada. XoPy sigue en marcha para las próximas copias.");
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo ocultar la ventana: " + ex.Message);
        }
    }

    /// <summary>
    /// Tras mover, elimina las carpetas de origen que se hayan quedado TOTALMENTE vacías.
    /// Solo se hace cuando no hubo ningún error y la carpeta no contiene nada: con un
    /// destino equivocado o un fallo a medias, borrar la carpeta dejaba al usuario sin el
    /// original y sin copia donde esperaba. Ante la duda, no se borra nada.
    /// </summary>
    private void CleanupMovedSourceFolders()
    {
        if (_items.Any(item => item.State == ItemState.Failed)) return;
        var carpetas = RootItems().Where(item => item.Kind == ItemKind.Folder).ToList();
        if (carpetas.Count == 0) return;
        // EL RECORRIDO DE DISCO VA EN SEGUNDO PLANO. Recorrer el árbol entero de una carpeta movida (con
        // millones de subcarpetas) en el hilo de la ventana la dejaba «No responde». Solo el cambio de
        // estado vuelve a la ventana.
        _ = Task.Run(() =>
        {
            var vaciadas = new List<TransferItem>();
            foreach (var folder in carpetas)
            {
                try
                {
                    if (!Directory.Exists(folder.SourcePath)) continue;
                    // Si la carpeta aún tiene CUALQUIER archivo (aunque sea de otra lista), se deja.
                    if (Directory.EnumerateFiles(folder.SourcePath, "*", SearchOption.AllDirectories).Any()) continue;
                    foreach (var directory in Directory.GetDirectories(folder.SourcePath, "*", SearchOption.AllDirectories)
                                 .OrderByDescending(path => path.Length))
                    {
                        try
                        {
                            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
                        }
                        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    }
                    if (!Directory.EnumerateFileSystemEntries(folder.SourcePath).Any())
                    {
                        Directory.Delete(folder.SourcePath);
                        vaciadas.Add(folder);
                        FileLog.Write("Carpeta de origen vacía eliminada tras mover: " + folder.SourcePath);
                    }
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            if (vaciadas.Count == 0 || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    foreach (var folder in vaciadas)
                    {
                        folder.State = ItemState.Completed;
                        folder.Error = null;
                    }
                    UpdateJobs();
                    UpdateFooter();
                }));
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        });
        SyncRows();
    }

    // ---------------------------------------------------------------- temporizador

    private void ToggleJobsPanel() => SetJobsVisible(_jobsCollapsed, persist: true);

    /// <summary>
    /// Muestra u oculta el historial de listas de copia. El estado se guarda en los ajustes
    /// y también hay un botón en la cabecera del panel (y en el menú Ver).
    /// </summary>
    private void SetJobsVisible(bool visible, bool persist)
    {
        _jobsVisible = visible;
        _jobsCollapsed = !visible;
        try
        {
            ApplyJobsLayout();
            // « y » son caracteres de texto, no del set de iconos: se cambia el TEXTO del
            // botón en lugar de generar la imagen con la fuente de iconos (que no los tiene).
            if (_jobsToggleButton is not null)
            {
                _jobsToggleButton.Text = visible ? "\u00AB" : "\u00BB";
                // Button no tiene ToolTipText (eso es de ToolStripButton): se usa el nombre
                // accesible, que es lo que lee el lector de pantalla y lo que cambia de sentido.
                _jobsToggleButton.AccessibleName = visible
                    ? "Ocultar el historial de listas de copia"
                    : "Mostrar el historial de listas de copia";
            }
            // Cuando la columna desaparece, su botón de dentro se va con ella: el de la cabecera
            // de la lista es el único camino de vuelta, así que deja de ser un chevrón suelto y
            // pasa a decir qué hace. Al volver a verse la columna recupera el tamaño de icono.
            if (_collapseButton is not null)
            {
                _collapseButton.Text = visible ? "\u00AB" : "\u00BB  Listas";
                _collapseButton.AutoSize = false;
                _collapseButton.Width = visible ? 26 : 86;
                _collapseButton.AccessibleName = visible
                    ? "Ocultar la columna de listas (F8)"
                    : "Mostrar la columna de listas (F8)";
                _collapseButton.ForeColor = visible ? _palette.Text : _palette.Accent;
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        if (persist)
        {
            _settings.ShowJobs = visible;
            _settings.CollapseJobs = !visible;
            SaveSettingsFile();
            SetStatus(visible ? "Historial de listas visible." : "Historial de listas oculto.");
        }
    }

    /// <summary>
    /// Coloca el panel TRABAJOS según el ajuste guardado y la vista actual. Es el ÚNICO
    /// sitio que toca el ancho de esa columna: la vista reducida y el botón de ocultar
    /// escribían los dos sobre ella y se pisaban entre sí.
    /// </summary>
    private void ApplyJobsLayout()
    {
        var show = _jobsVisible && !_compactView;
        if (_contentGrid is not null && _contentGrid.ColumnStyles.Count > 0)
            _contentGrid.ColumnStyles[0].Width = show ? 290 : 0;
        if (_jobsPanel is not null) _jobsPanel.Visible = show;
        // Al plegar la columna de listas, la lista de archivos se ensancha 228 px de golpe.
        // Si no se reparten otra vez las columnas, esos 228 px quedan a la derecha de la
        // última columna y la cabecera los pinta con el color del sistema: ES EL CUADRADO
        // BLANCO de la esquina derecha.
        ScheduleColumnUpdate();
    }

    /// <summary>
    /// Porcentaje de la copia en marcha. Se calcula con los datos del motor, no con la lista
    /// que se está mirando: si el usuario se pasa a otra lista, el icono de la bandeja y la
    /// barra de tareas tienen que seguir contando la copia de verdad.
    /// </summary>
    private double EnginePercent()
    {
        var engine = ViewEngine;
        var total = engine.TotalBytes;
        return total > 0 ? Math.Clamp(engine.DoneBytes * 100d / total, 0, 100) : 0;
    }

    /// <summary>Elementos de la lista que el motor está copiando (para el icono y el título).</summary>
    private List<TransferItem> RunningItems()
    {
        if (_activeList is not null && IsListRunning(_activeList)) return _activeList.Items;
        var running = FirstRunningList();
        return running?.Items ?? _items;
    }

    private void TimerTick()
    {
        // El rayo muestra los hilos ocupados AHORA: se refresca con cada repaso.
        UpdateMultiThreadButton();
        if (AnyEngineRunning)
        {
            // Con la lista escondida (vista reducida) no hay ninguna fila que mirar: dar
            // tres repasos por segundo a tres mil filas invisibles era trabajo tirado que
            // además frenaba la copia.
            if (!_compactView) SyncRows();
            UpdateTrayState();
            UpdateTitle();
            // Las tarjetas de TRABAJOS, SIEMPRE. Antes solo se refrescaban si la copia era
            // de OTRA lista, así que la tarjeta de la lista que estabas mirando se quedaba
            // congelada con el estado de hace un rato. UpdateJobs se sale solo si no ha
            // cambiado nada, así que no cuesta nada llamarlo en cada repaso.
            UpdateJobs();
        }

        UpdateFooter();
        UpdateButtons();
        // Un icono y no dos: el de la bandeja solo mientras la ventana está escondida.
        UpdateTrayPresence();

        // Barra de progreso y porcentaje de la barra de tareas de Windows.
        try
        {
            if (IsHandleCreated && !IsDisposed)
            {
                if (ViewEngine.IsRunning)
                {
                    var percent = (int)Math.Clamp(Math.Round(EnginePercent()), 0, 100);
                    var paused = ViewEngine.IsPaused;
                    var error = RunningItems().Any(item => item.State == ItemState.Failed);
                    Taskbar.SetProgress(Handle, percent, paused, error, true);
                    Taskbar.SetOverlay(Handle, percent, paused, error, _settings.DarkTheme);
                }
                else
                {
                    Taskbar.Clear(Handle);
                }
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        if (!AnyEngineRunning && _completedAt != DateTime.MinValue && (DateTime.Now - _completedAt).TotalSeconds > 6)
        {
            _completedAt = DateTime.MinValue;
            RestoreBaseTrayIcon();
        }
    }

    private void UpdateTitle()
    {
        var engine = ViewEngine;
        if (!engine.IsRunning)
        {
            // Puede estar copiando la OTRA lista mientras se mira esta: el título lo dice
            // en vez de fingir que no pasa nada.
            Text = AnyEngineRunning
                ? "XoPy — copiando otra lista"
                : "XoPy";
            return;
        }
        var percent = EnginePercent();
        var speed = Format.Speed(engine.SpeedBytesPerSecond);
        var copias = RunningLists().Count;
        var both = copias > 1 ? $" · {copias} copias" : string.Empty;
        Text = engine.IsPaused
            ? $"XoPy — en pausa · {percent:0.0} %{both}"
            : $"XoPy — {percent:0.0} % ({speed}){both}";
    }

    /// <summary>
    /// EL ICONO DE LA BANDEJA ES EL PORCENTAJE. Mientras se copia, junto al reloj se ve el
    /// número de la copia en marcha; si hay más copias esperando turno, el icono lleva una
    /// chapita con cuántas son y el texto al pasar el ratón las enseña TODAS con su
    /// porcentaje. Según van terminando desaparecen de la lista, y cuando acaba la última
    /// vuelve el icono normal de XoPy (lo hace TimerTick con RestoreBaseTrayIcon).
    /// </summary>
    private void UpdateTrayState()
    {
        // Sin icono en la bandeja (ventana a la vista) no hay nada que repintar: el avance
        // se ve en el botón de la barra de tareas y en la propia ventana.
        if (!_tray.Visible) { ClearJobTrays(); return; }

        var jobs = ActiveJobs();
        if (jobs.Count == 0) { _jobNumbers.Clear(); ClearJobTrays(); return; }
        // Las copias que ya no existen dejan libre su número.
        var vivas = jobs.Select(job => job.List?.Id ?? Guid.Empty).ToHashSet();
        foreach (var clave in _jobNumbers.Keys.ToList())
            if (!vivas.Contains(clave)) _jobNumbers.Remove(clave);

        // EL PRIMERO VA EN EL ICONO DE SIEMPRE y los demás ponen el suyo al lado: una
        // copia, un icono. Según van terminando se retiran, hasta que queda uno solo; y
        // cuando termina ese, TimerTick devuelve el icono normal de XoPy.
        // Ordenadas por número: el icono principal es SIEMPRE la copia 1 (o la que quede en primer lugar).
        jobs = jobs.OrderBy(job => JobNumberOf(job.List)).ToList();
        var first = jobs[0];
        var signature = string.Join("|", jobs.Select(job => $"{JobNumberOf(job.List)}:{job.Percent}:{job.Paused}:{job.Error}"));
        if (!string.Equals(signature, _traySignature, StringComparison.Ordinal))
        {
            _traySignature = signature;
            _trayPercent = first.Percent;
            _trayPaused = first.Paused;
            _trayError = first.Error;
            _trayJobs = jobs.Count;
            // El icono principal es el de la primera copia; con varias, lleva SU número (el que tuvo
            // antes de pausarse, no el de su posición en la lista).
            ReplaceTrayIcon(Icons.ProgressIcon(first.Percent, _settings.DarkTheme, first.Paused, first.Error,
                first.Percent >= 100, jobs.Count > 1 ? JobNumberOf(first.List) : 0));
            // Cada icono dice SOLO lo suyo: este es el de la primera copia. El de cada una de las
            // demás lo pone ShowJobTray con su propio número. Mismo formato en todos (TextosBandeja).
            SetTrayText(TextosBandeja.Copia(JobNumberOf(first.List), first.Percent, first.Paused));
        }

        // Un icono propio por cada copia a partir de la segunda.
        var alive = new HashSet<Guid>();
        for (var index = 1; index < jobs.Count; index++)
        {
            var job = jobs[index];
            if (job.List is null) continue;
            alive.Add(job.List.Id);
            ShowJobTray(job.List, JobNumberOf(job.List), jobs.Count, job.Percent, job.Paused, job.Error);
        }
        foreach (var id in _jobTrays.Keys.ToList())
        {
            if (alive.Contains(id)) continue;
            RemoveJobTray(id);
        }
    }

    /// <summary>Firma de lo que hay pintado ahora en la bandeja (para no repintar en balde).</summary>
    private string _traySignature = string.Empty;

    /// <summary>
    /// Número de cada copia en la bandeja. Se asigna al empezar la copia y se conserva mientras
    /// viva: pausarla o que otra termine no cambia el número que se ve en su icono.
    /// </summary>
    private readonly Dictionary<Guid, int> _jobNumbers = new();

    private int JobNumberOf(TransferList? list)
    {
        var clave = list?.Id ?? Guid.Empty;
        if (_jobNumbers.TryGetValue(clave, out var numero)) return numero;
        var libre = 1;
        while (_jobNumbers.ContainsValue(libre)) libre++;
        _jobNumbers[clave] = libre;
        return libre;
    }

    /// <summary>Un icono junto al reloj por cada copia a partir de la segunda.</summary>
    private readonly Dictionary<Guid, NotifyIcon> _jobTrays = new();
    private readonly Dictionary<Guid, string> _jobTrayState = new();

    /// <summary>
    /// TODAS las copias que están en marcha o en pausa, con su porcentaje. La que se está
    /// viendo va la primera. Las listas que esperan turno también cuentan: el usuario
    /// quiere ver de un vistazo cuánto le queda a cada una.
    /// </summary>
    private List<(TransferList? List, int Percent, bool Paused, bool Error)> ActiveJobs()
    {
        var jobs = new List<(TransferList? List, int Percent, bool Paused, bool Error)>();

        void Add(TransferList? list)
        {
            var engine = EngineOf(list);
            var items = list?.Items ?? _items;
            var files = items.Where(item => item.Kind != ItemKind.Folder).ToList();
            if (files.Count == 0) return;
            int percent;
            if (engine.IsRunning && engine.TotalBytes > 0)
                percent = (int)Math.Clamp(Math.Round(engine.DoneBytes * 100d / engine.TotalBytes), 0, 100);
            else
            {
                var total = files.Sum(item => Math.Max(0, item.SizeBytes));
                var done = files.Sum(item => Math.Max(0, Math.Min(item.TransferredBytes, item.SizeBytes)));
                percent = total > 0 ? (int)Math.Clamp(Math.Round(done * 100d / total), 0, 100) : 0;
            }
            jobs.Add((list, percent, engine.IsPaused, files.Any(item => item.State == ItemState.Failed)));
        }

        // La lista que se está viendo va delante si está copiando (es «la de ahora»).
        if (IsListRunning(_activeList)) Add(_activeList);
        foreach (var list in _lists)
        {
            if (ReferenceEquals(list, _activeList) && IsListRunning(_activeList)) continue;
            if (!IsListRunning(list) && !list.Queued) continue;
            Add(list);
        }
        if (jobs.Count == 0 && _activeList is null && ViewEngine.IsRunning) Add(null);
        return jobs;
    }

    /// <summary>Crea (o pone al día) el icono de una copia concreta.</summary>
    private void ShowJobTray(TransferList list, int number, int total, int percent, bool paused, bool error)
    {
        try
        {
            if (!_jobTrays.TryGetValue(list.Id, out var icon))
            {
                icon = new NotifyIcon { ContextMenuStrip = _trayMenu };
                var target = list;
                icon.MouseClick += (_, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    RestoreWindow(expandirSinCopias: true);
                    if (_lists.Contains(target)) SwitchToList(target);
                };
                icon.DoubleClick += (_, _) =>
                {
                    RestoreWindow(expandirSinCopias: true);
                    if (_lists.Contains(target)) SwitchToList(target);
                };
                _jobTrays[list.Id] = icon;
            }
            // Con el copiador desactivado, el icono de cada copia también va apagado (y se repinta
            // al volver a activarlo: el estado de «activo» forma parte de la clave).
            var activo = _settings.ReplaceWindowsCopier;
            var state = $"{percent}:{paused}:{error}:{number}/{total}:{activo}";
            if (_jobTrayState.TryGetValue(list.Id, out var before) && string.Equals(before, state, StringComparison.Ordinal))
            {
                icon.Visible = true;
                return;
            }
            _jobTrayState[list.Id] = state;
            var previous = icon.Icon;
            var progreso = Icons.ProgressIcon(percent, _settings.DarkTheme, paused, error, percent >= 100,
                total > 1 ? number : 0);
            if (activo)
            {
                icon.Icon = progreso;
            }
            else
            {
                icon.Icon = TrayIcons.Disabled(progreso);
                try { progreso.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            icon.Text = TextosBandeja.Copia(number, percent, paused);
            icon.Visible = true;
            try { previous?.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void RemoveJobTray(Guid id)
    {
        if (!_jobTrays.TryGetValue(id, out var icon)) return;
        _jobTrays.Remove(id);
        _jobTrayState.Remove(id);
        try
        {
            icon.Visible = false;
            var previous = icon.Icon;
            icon.Icon = null;
            icon.Dispose();
            try { previous?.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Retira todos los iconos de copia (al terminar o al esconder la bandeja).</summary>
    private void ClearJobTrays()
    {
        if (_jobTrays.Count == 0) return;
        foreach (var id in _jobTrays.Keys.ToList()) RemoveJobTray(id);
    }


    /// <summary>
    /// El texto del icono de la bandeja no admite más de 63 caracteres: pasarse de ahí
    /// tumba el programa con una excepción. Se recorta siempre antes de asignarlo.
    /// </summary>
    private void SetTrayText(string text)
    {
        try
        {
            _tray.Text = TextosBandeja.Recortar(text);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void ReplaceTrayIcon(Icon icon)
    {
        var previous = _percentIcon;
        try
        {
            _percentIcon = icon;
            ApplyTrayCopierIcon();
            if (previous is not null && !ReferenceEquals(previous, icon)) previous.Dispose();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Vuelve el icono NORMAL de XoPy y se van los iconos de las copias: es lo que se ve
    /// cuando termina la última, tal y como pidió el usuario.
    /// </summary>
    private void RestoreBaseTrayIcon()
    {
        ClearJobTrays();
        try
        {
            // El icono de progreso de la copia que acaba de terminar ya no es «lo normal»: se
            // suelta para que el icono de reposo sea el de XoPy (antes quedaba el último porcentaje).
            var progreso = _percentIcon;
            _percentIcon = null;
            ApplyTrayCopierIcon();
            try { progreso?.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            _tray.Text = TrayBaseText;
            _trayPercent = -1;
            _trayJobs = 0;
            _traySignature = string.Empty;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void UpdateButtons()
    {
        if (_copyButton is null) return;
        // Los botones son los de la lista que se VE: con dos copias a la vez, Pausar y
        // Detener actúan sobre la copia que se está mirando, no sobre «la primera».
        var running = AnyEngineRunning;
        var preparationId = _activeList?.Id ?? Guid.Empty;
        var viewingPreparing = _transferPreparations.ContainsKey(preparationId);
        var viewingRunning = IsListRunning(_activeList) || (ViewEngine.IsRunning && _activeList is null);
        var hasItems = _items.Count > 0;

        // Añadir está SIEMPRE permitido: se puede ir preparando la siguiente lista mientras
        // la de delante copia. El botón de las listas también, claro.
        _addButton.Enabled = true;
        _listsButton.Enabled = true;
        var listCount = _lists.Count;
        var listsLabel = listCount > 1 ? listCount.ToString() : string.Empty;
        if (!string.Equals(_listsButton.Text, listsLabel, StringComparison.Ordinal))
        {
            _listsButton.Text = listsLabel;
            _listsButton.DisplayStyle = listsLabel.Length > 0
                ? ToolStripItemDisplayStyle.ImageAndText
                : ToolStripItemDisplayStyle.Image;
            _listsButton.Width = listsLabel.Length > 0 ? 64 : 50;
        }
        var activas = RunningLists().Count;
        _listsButton.ToolTipText = activas > 0
            ? $"Listas de copia ({listCount}); copiando ahora: {activas}. Pulsa para cambiar de lista."
            : $"Listas de copia ({listCount}). Pulsa para cambiar de lista.";
        // Copiar/Mover/Verificar siguen activos con otra copia en marcha: arrancan ESTA
        // lista a la vez que las demás. Solo se apagan si es ESTA la que ya está copiando.
        _copyButton.Enabled = hasItems && !viewingRunning && !viewingPreparing;
        _moveButton.Enabled = hasItems && !viewingRunning && !viewingPreparing;
        _testButton.Enabled = hasItems && !viewingRunning && !viewingPreparing;
        // Pausar y Saltar solo actúan cuando el motor ya arrancó. Detener también cancela
        // la preparación (por ejemplo, mientras termina el análisis de una carpeta enorme).
        _pauseButton.Enabled = viewingRunning;
        _skipButton.Enabled = viewingRunning;
        // Lista parada a mano: el botón deja de decir «Detener» y pasa a «Reanudar».
        var viewingStopped = !viewingRunning && !viewingPreparing && _activeList?.Detenida == true;
        _stopButton.Enabled = viewingRunning || viewingPreparing || viewingStopped;
        var stopText = viewingStopped ? "Reanudar" : "Detener";
        if (!string.Equals(_stopButton.Text, stopText, StringComparison.Ordinal))
        {
            _stopButton.Text = stopText;
            _stopButton.Image = Icons.Glyph(viewingStopped ? Icons.Play : Icons.Stop, _palette.Text, 18);
        }
        // EL BOTÓN DICE LO QUE PASA EN LA LISTA QUE SE VE. Con varias copias a la vez, el
        // texto se quedaba con el de la última que se tocó y acababa diciendo «Reanudar»
        // sobre una lista que estaba copiando (y al revés). Ahora se recalcula en cada
        // repaso a partir del motor de ESTA lista.
        var listPaused = viewingRunning && ViewEngine.IsPaused;
        var pauseText = listPaused ? "Reanudar" : "Pausar";
        if (!string.Equals(_pauseButton.Text, pauseText, StringComparison.Ordinal))
        {
            _pauseButton.Text = pauseText;
            _pauseButton.Image = Icons.Glyph(listPaused ? Icons.Play : Icons.Pause, _palette.Text, 18);
        }
        var pauseBack = listPaused ? _palette.Accent : _palette.Raised;
        if (_pauseButton.BackColor != pauseBack)
        {
            _pauseButton.BackColor = pauseBack;
            _pauseButton.ForeColor = listPaused ? Color.White : _palette.Text;
        }
        _pauseButton.ToolTipText = listPaused
            ? "Reanudar esta lista"
            : viewingRunning ? "Pausar esta lista" : "Pausar (no hay copia en esta lista)";
        if (_trayPauseItem is not null)
        {
            var anyPaused = RunningLists().Any(other => EngineOf(other).IsPaused);
            _trayPauseItem.Text = (listPaused || (!viewingRunning && anyPaused)) ? "Reanudar" : "Pausar";
        }
        _verifyCheck.Enabled = !viewingRunning && !viewingPreparing;
        // Reordenar y quitar de la LISTA se permite siempre: el motor trabaja con su propia
        // instantánea, así que no cancela ni corrompe la copia. Antes se deshabilitaban con
        // cualquier transferencia en curso y parecía que los botones «no funcionaban».
        _removeButton.Enabled = hasItems;
        _clearButton.Enabled = hasItems;
        _upButton.Enabled = hasItems;
        _downButton.Enabled = hasItems;
        _topButton.Enabled = hasItems;
        _bottomButton.Enabled = hasItems;
        // El destino solo se bloquea en la lista que se está copiando; en las demás se puede
        // elegir destino mientras tanto.
        _destination.ReadOnly = viewingRunning || viewingPreparing;
        if (_trayPauseItem is not null) _trayPauseItem.Enabled = running;
        RefreshTrayTransferItems();
    }

    /// <summary>
    /// Pie de la ventana: barra de progreso, estado, avance en bytes y velocidad. Cada dato
    /// aparece aquí una sola vez; el archivo en curso y el destino van en la cabecera.
    /// </summary>
    private void UpdateFooter()
    {
        if (_progress is null) return;

        // ═══ UNA SOLA PASADA POR LA LISTA ═══
        // Esto se hace tres veces por segundo. Antes empezaba sacando una copia de los
        // archivos (una lista nueva de 137.000 elementos) y luego la recorría cinco veces
        // más para contar, sumar y buscar. Ahora se cuenta todo de una vez y no se copia
        // nada: es la otra mitad del «se queda No responde con carpetas grandes».
        var leafCount = 0;
        var doneFiles = 0;
        long leafBytes = 0;
        long leafDone = 0;
        var anyFailed = false;
        var allDone = true;
        var pending = 0;
        long pendingBytes = 0;
        var shownFiles = 0;
        long shownBytes = 0;
        TransferItem? runningLeaf = null;
        foreach (var item in _items)
        {
            if (item.State == ItemState.Failed) anyFailed = true;
            if (item.Kind == ItemKind.Folder) continue;
            leafCount++;
            leafBytes += Math.Max(0, item.SizeBytes);
            leafDone += Math.Clamp(item.TransferredBytes, 0, Math.Max(item.SizeBytes, item.TransferredBytes));
            if (ViewOf(item) == _queueView)
            {
                shownFiles++;
                shownBytes += Math.Max(0, item.SizeBytes);
            }
            if (item.State is ItemState.Completed or ItemState.Skipped) doneFiles++;
            else allDone = false;
            if (!IsFinished(item) && item.State != ItemState.Failed)
            {
                pending++;
                pendingBytes += Math.Max(0, item.SizeBytes - Math.Max(0, item.TransferredBytes));
            }
            if (runningLeaf is null && item.State is ItemState.Running or ItemState.Verifying) runningLeaf = item;
        }

        // LA CABECERA SIGUE AL MOTOR. Si ninguna fila visible está «en curso» pero la copia avanza,
        // se toma el archivo que el motor tiene abierto. Antes se quedaba en «Preparando la transferencia…».
        if (runningLeaf is null && ViewEngine.IsRunning) runningLeaf = ViewEngine.ItemInProgress();
        // Entre dos archivos (o en pausa): el siguiente en el orden del MOTOR, el mismo que salta «Saltar».
        if (runningLeaf is null && ViewEngine.IsRunning) runningLeaf = ViewEngine.NextPending();

        long total;
        long done;
        double percent;

        // Se puede estar MIRANDO una lista distinta de la que el motor está copiando. En ese
        // caso los totales son los de la lista que se ve, no los del motor.
        if (ViewEngine.IsRunning && (IsListRunning(_activeList) || _activeList is null))
        {
            total = ViewEngine.TotalBytes;
            done = ViewEngine.DoneBytes;
            percent = total > 0 ? Math.Clamp(done * 100d / total, 0, 100) : 0;
        }
        else
        {
            total = leafBytes;
            done = leafDone;
            percent = total > 0 ? Math.Clamp(done * 100d / total, 0, 100) : 0;
            if (leafCount > 0 && allDone) percent = 100;
        }

        _lastPercent = percent;
        UpdateCountLabel(shownFiles, shownBytes);
        _progress.Value = percent;
        _progress.FillColor = anyFailed && !ViewEngine.IsRunning
            ? _palette.Warning
            : _palette.Accent;
        // Sin esto, en reposo la barra se quedaba en blanco aunque hubiera porcentaje.
        _progress.Invalidate();

        // El número de archivos de la vista está en la cabecera de la lista: aquí solo el
        // avance en bytes, que es lo único que no se dice en ninguna otra parte.
        _summaryLabel.Text = leafCount == 0
            ? "Sin archivos en la lista"
            : $"{Format.Bytes(done)} de {Format.Bytes(total)} · {percent:0.0} %";

        if (ViewEngine.IsRunning && ViewEngine.IsWaitingForUser)
        {
            // CON UN AVISO ABIERTO NO SE COPIA NADA. Aquí salía «0 B/s · quedan 08:01» y
            // el número cambiaba en cada repaso: parecía que la copia seguía (y parpadeaba)
            // cuando en realidad estaba esperando a que el usuario contestara al cuadro.
            _speedLabel.Text = "Esperando tu respuesta";
        }
        else if (ViewEngine.IsRunning && ViewEngine.IsPaused)
        {
            _speedLabel.Text = "En pausa · 0 B/s";
        }
        else if (ViewEngine.IsRunning)
        {
            var speed = ViewEngine.SpeedBytesPerSecond;
            var remaining = ViewEngine.Remaining;
            // Sin velocidad todavía no hay nada que estimar: «0 B/s · quedan 08:01» era un
            // número inventado. Mejor decir que se está calculando.
            _speedLabel.Text = speed > 0 && remaining > TimeSpan.Zero
                ? $"{Format.Speed(speed)}  ·  quedan {Format.Duration(remaining)}"
                : "calculando…";
        }
        else
        {
            // Parado: el tamaño total ya sale en el resumen de la barra de progreso («… de
            // 22,0 KB») y el gráfico de al lado ya dice «Velocidad · Sin actividad».
            // Esta etiqueta se queda vacía para no decir lo mismo por tercera vez.
            _speedLabel.Text = string.Empty;
        }

        if (ViewEngine.IsRunning)
        {
            // El archivo en curso YA está en la primera línea de la cabecera. Aquí se dice
            // lo que queda, que es el dato que faltaba y no se repite en ninguna otra parte.
            _currentLabel.Text = ViewEngine.IsPaused
                ? $"En pausa · quedan {Format.Files(pending)} · {Format.Bytes(pendingBytes)}"
                : $"Quedan {Format.Files(pending)} · {Format.Bytes(pendingBytes)}";
        }
        else if (_items.Count > 0)
        {
            // Parado y con lista: esta línea se queda EN BLANCO. La barra de estado de abajo
            // ya dice «Lista preparada: N archivos listos para transferir», y antes aquí
            // ponía «Listo para transferir. Elige Copiar, Mover, Test o Eliminar.» (lo mismo,
            // y encima con nombres de botones que ya no existen).
            _currentLabel.Text = string.Empty;
        }
        else
        {
            _currentLabel.Text = "Arrastra archivos o carpetas a la ventana, o usa Añadir archivos.";
        }

        if (_statusLabel is not null && ViewEngine.IsRunning && !string.IsNullOrWhiteSpace(_currentStatus))
            _statusLabel.Text = _currentStatus;

        UpdateTransferHeader(leafCount, doneFiles, runningLeaf, done, total, percent);
        // Contadores de las pestañas («En cola (N)», «Sin copiar (N)») en cada cambio de estado, no solo al cambiar de pestaña.
        try { UpdateQueueViewButtons(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        if (ViewEngine.IsRunning) _footerGraph?.Add(ViewEngine.SpeedBytesPerSecond);
        UpdateStatusTab(percent, done, total, runningLeaf?.RelativePath ?? string.Empty);
    }

    // ---------------------------------------------------------------- cuadros de diálogo

    /// <summary>
    /// Pregunta la carpeta de destino de una lista concreta. Nunca propone una ruta
    /// guardada antes: el usuario elige. Devuelve true si quedó un destino válido.
    /// </summary>
    private bool PromptDestinationForList(TransferList list, bool sayNothingIfCancelled = false, HashSet<Guid>? nuevos = null)
    {
        var path = ElegirCarpetaParaLista(list, sayNothingIfCancelled);
        if (path is null) return false;

        // Con «nuevos» (elementos recién añadidos), la carpeta elegida no pasa a lo que ya estaba
        // en la lista sin carpeta propia (ver FijarDestinoTrasAnadir).
        var fijada = true;
        if (nuevos is null) list.Destination = path;
        else fijada = FijarDestinoTrasAnadir(list, path, nuevos, IsListRunning(list));
        if (fijada && list == _activeList) _destination.Text = path;
        _settings.Destination = path;
        SaveSettingsFile();
        UpdateTargetTab();
        SetStatus(fijada
            ? "Destino: " + path
            : "Lo añadido va a " + path + ". Lo que ya estaba en la lista sin carpeta propia pedirá su destino al copiar.");
        return true;
    }

    /// <summary>
    /// Solo ELIGE una carpeta (con el diálogo). No cambia la lista, ni los ajustes, ni guarda nada.
    /// Así una decisión que luego se cancela no deja cambios (AUDITORÍA 3.1.3, punto 3).
    /// </summary>
    private string? ElegirCarpetaParaLista(TransferList list, bool sayNothingIfCancelled)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = $"¿A qué carpeta quieres copiar los elementos de «{list.DisplayName}»?",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = string.Empty
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            if (!sayNothingIfCancelled)
                SetStatus("Sin destino: elige una carpeta para poder copiar.");
            return null;
        }

        var path = dialog.SelectedPath?.Trim() ?? string.Empty;
        if (path.Length == 0) return null;
        try { Directory.CreateDirectory(path); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return path;
    }

    /// <summary>
    /// Rellena «Enviar a» con las carpetas favoritas y los destinos adicionales de las
    /// preferencias, para cambiar el destino de lo seleccionado sin salir de la lista.
    /// </summary>
    private void RefreshSendToMenu()
    {
        var sendTo = _listMenu.Items.Find("send-to", false).FirstOrDefault() as ToolStripMenuItem;
        if (sendTo is null) return;

        // Se reconstruye cada vez que se abre el menú para reflejar los favoritos actuales.
        while (sendTo.DropDownItems.Count > 2) sendTo.DropDownItems.RemoveAt(2);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in _settings.Favorites.Concat(_settings.ExtraDestinations))
        {
            if (string.IsNullOrWhiteSpace(folder) || !seen.Add(folder)) continue;
            var target = folder;
            sendTo.DropDownItems.Add(new ToolStripMenuItem(ShortPath(target), null,
                (_, _) => SendSelectionTo(target)) { ToolTipText = target });
        }

        // Destinos recientes del historial: así «Enviar a» funciona aunque el usuario no haya
        // guardado ningún favorito (era el caso en el que el menú salía vacío y parecía roto).
        var recent = _history
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Destination) && Directory.Exists(entry.Destination))
            .Select(entry => entry.Destination)
            .Where(folder => seen.Add(folder))
            .Take(5)
            .ToList();
        if (recent.Count > 0)
        {
            sendTo.DropDownItems.Add(new ToolStripSeparator());
            foreach (var folder in recent)
            {
                var target = folder;
                sendTo.DropDownItems.Add(new ToolStripMenuItem("Reciente: " + ShortPath(target), null,
                    (_, _) => SendSelectionTo(target)) { ToolTipText = target });
            }
        }

        if (sendTo.DropDownItems.Count == 2)
        {
            var empty = new ToolStripMenuItem("(No hay carpetas favoritas: usa «Elegir destino…»)") { Enabled = false };
            sendTo.DropDownItems.Add(empty);
        }
    }

    /// <summary>Cambia el destino de los elementos seleccionados a <paramref name="folder"/>.</summary>
    private void SendSelectionTo(string? folder)
    {
        var selected = SelectedItems().ToList();
        if (selected.Count == 0)
        {
            SetStatus("Selecciona primero los elementos que quieres enviar.");
            return;
        }

        if (string.IsNullOrWhiteSpace(folder))
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "¿A qué carpeta quieres enviar los elementos seleccionados?",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = string.Empty
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            folder = dialog.SelectedPath?.Trim();
            if (string.IsNullOrWhiteSpace(folder)) return;
        }

        var destination = folder!;
        try { Directory.CreateDirectory(destination); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        // Con la copia en marcha la carpeta de la lista NO cambia: lo que ya se copia o se copió
        // se queda donde estaba, y lo pendiente sale a la nueva carpeta con su propia carpeta.
        var enMarcha = IsListRunning(_activeList);
        var yaEnCurso = 0;

        // Se recogen TODOS los archivos afectados: los seleccionados y, si se seleccionó una
        // carpeta, todo su contenido. Antes, al seleccionar archivos sueltos de una subcarpeta
        // se les aplanaba la ruta («CARS\CHE\x.dds» pasaba a «x.dds») y el envío acababa
        // dejando los archivos sueltos en la raíz del destino o, con la lista plegada, sin
        // mover nada: eso era el «Enviar a no funciona» con el historial oculto.
        var roots = selected.Where(item => item.ParentId is null || !selected.Any(other => other.Id == item.ParentId)).ToList();
        // HashSet para no procesar dos veces el mismo archivo (si se seleccionó una carpeta y
        // además un archivo suelto dentro de ella, antes se recalculaba dos veces su destino).
        var seenLeaves = new HashSet<Guid>();
        var ownIndex = BuildItemIndex(_items);
        var childIndex = ChildIndex(_items);
        foreach (var root in roots)
        {
            foreach (var leaf in root.Kind == ItemKind.Folder ? DescendantsWith(childIndex, root).Append(root) : new[] { root })
            {
                if (leaf.Kind != ItemKind.File) continue;
                if (!seenLeaves.Add(leaf.Id)) continue;
                if (enMarcha && !NoEmpezado(leaf)) { yaEnCurso++; continue; }
                // La ruta relativa se CONSERVA tal cual (incluye sus subcarpetas). Solo se
                // rellena con el nombre si viniera vacía.
                if (string.IsNullOrWhiteSpace(leaf.RelativePath)) leaf.RelativePath = leaf.Name;
                if (enMarcha) leaf.DestinationRoot = destination;
                leaf.DestinationPath = Path.Combine(OwnRootWith(leaf, ownIndex) ?? destination, leaf.RelativePath);
            }
        }

        // Todo lo afectado por el envío: lo seleccionado y, si era una carpeta, todo lo que cuelga de ella.
        var afectados = new HashSet<Guid>(seenLeaves);
        foreach (var root in roots)
        {
            afectados.Add(root.Id);
            if (root.Kind == ItemKind.Folder)
                foreach (var hijo in DescendantsWith(childIndex, root)) afectados.Add(hijo.Id);
        }
        // Lo elegido aquí SÍ es su destino: deja de estar en espera.
        foreach (var item in _items)
            if (afectados.Contains(item.Id)) item.EsperaDestino = false;
        var listaCambiada = true;
        if (!enMarcha && _activeList is not null)
        {
            // Lo que NO se seleccionó y no tenía carpeta propia conserva la de antes (o la pedirá al copiar).
            listaCambiada = FijarDestinoTrasAnadir(_activeList, destination, afectados, enMarcha: false);
            if (listaCambiada && _destination is not null) _destination.Text = destination;
        }
        _settings.Destination = destination;
        SaveSettingsFile();
        RebuildRows();
        UpdateTargetTab();
        UpdateFooter();
        SetStatus(enMarcha
            ? $"Pendientes enviados a {destination}. {Format.Files(yaEnCurso)} ya se copiaban o se copiaron: siguen en su carpeta."
            : listaCambiada
                ? $"Destino cambiado: {destination}"
                : $"Enviados a {destination}. Lo demás de la lista, sin carpeta propia, pedirá su destino al copiar.");
    }

    private static string ShortPath(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(name)) name = trimmed;
        var parent = Path.GetFileName(Path.GetDirectoryName(trimmed) ?? string.Empty);
        return string.IsNullOrEmpty(parent) ? name : parent + "\\" + name;
    }

    private void BrowseDestination()
    {
        if (PromptDestinationForList(_activeList ?? new TransferList { Name = "Lista de copia" }))
            SetStatus("Destino: " + _destination.Text.Trim());
    }

    private void ShowOptions()
    {
        using var dialog = new OptionsDialog(_settings, _palette);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var themeChanged = dialog.Result.DarkTheme != _settings.DarkTheme;
        dialog.ApplyTo(_settings);
        SaveSettingsFile();
        RefreshExtraDestinations();

        try
        {
            ShellIntegration.Apply(_settings.ExplorerIntegration);
            // Si Windows no deja crear el arranque, se dice en la barra de estado (sin cuadro modal).
            var arranque = ShellIntegration.ArranqueSolicitado(_settings);
            if (!ShellIntegration.SetAutoStart(arranque) && arranque)
                SetStatus("No se pudo activar «Iniciar XoPy al encender el equipo». Vuelve a guardar las opciones con XoPy abierto desde el menú Inicio.");
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        LoadSettingsIntoUi();
        ApplyMenuBarSetting();
        ApplyCopierReplacement();
        SetJobsVisible(_settings.ShowJobs, persist: false);
        UpdateHashColumns();
        UpdateMultiThreadButton();
        // La ruta completa puede haber cambiado en Preferencias: cabecera y filas al día.
        if (_list is not null)
        {
            _list.Columns[0].Text = _settings.ShowFullPath ? "Archivo (ruta completa)" : "Nombre";
            _list.Invalidate();
        }
        if (_fullPathMenuItem is not null) _fullPathMenuItem.Checked = _settings.ShowFullPath;
        UpdateButtons();
        UpdateFooter();
        UpdateTargetTab();
        SetStatus("Preferencias guardadas.");

        if (themeChanged)
        {
            XoMessage.Show(this, "El tema se aplicará la próxima vez que abras XoPy.", "XoPy",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void ShowExplorerIntegration()
    {
        var legacy = ShellIntegration.HasLegacyEntries();
        var message = "XoPy no añade acciones con su nombre al menú contextual. Sí añade «Enviar a → XoPy» (copia instalada).\n\n" +
                      "La extensión de Windows añade una opción llamada «Pegar» que abre XoPy; además,\n" +
                      "Ctrl+V se intercepta cuando el portapapeles contiene archivos. Si venías de «Cortar»,\n" +
                      "se mueve y se borra el origen. En Windows 11 la opción de la extensión puede estar\n" +
                      "en «Mostrar más opciones». La opción de pegado incorporada por Windows no se\n" +
                      "modifica ni se elimina.\n\n" +
                      "Las entradas antiguas («Copiar con XoPy», «Mover con XoPy», «Pegar con XoPy»,\n" +
                      "«Verificar con XoPy», etc.) se borran automáticamente al abrir XoPy.\n\n" +
                      (legacy
                          ? "Todavía quedan entradas antiguas en el menú contextual.\n¿Quieres quitarlas ahora?"
                          : "No quedan entradas antiguas en el menú contextual.");

        var choice = PromptDialog.Ask(this, _palette,
            "Integración con el Explorador",
            message,
            null,
            legacy ? new[] { "Quitar entradas antiguas", "Cerrar" } : new[] { "Cerrar" });
        if (choice != 0 || !legacy) return;

        try
        {
            ShellIntegration.Cleanup();
            SetStatus("Entradas antiguas del menú contextual eliminadas.");
        }
        catch (Exception ex)
        {
            ShowError("No se pudieron quitar las entradas antiguas: " + ex.Message);
        }
    }

#if XOPY_AUTOPRUEBAS
    /// <summary>Prueba automática de reordenar, ordenar y quitar de la lista sin tocar el disco.</summary>
    public string QueueSelfTest()
    {
        var report = new StringBuilder();
        _items.Clear();
        _rows.Clear();
        ResetVirtualRows();

        TransferItem Make(string name, long size, Guid? parent = null, int depth = 0) => new()
        {
            Kind = ItemKind.File,
            SourcePath = @"X:\inexistente\" + name,
            RelativePath = name,
            SizeBytes = size,
            SizeKnown = true,
            ParentId = parent,
            Depth = depth,
            State = ItemState.Pending
        };

        var folder = new TransferItem
        {
            Kind = ItemKind.Folder,
            SourcePath = @"X:\inexistente\Carpeta",
            RelativePath = "Carpeta",
            SizeBytes = 200,
            SizeKnown = true,
            State = ItemState.Pending
        };
        var child1 = Make("foto1.jpg", 120, folder.Id, 1);
        child1.RelativePath = Path.Combine("Carpeta", "foto1.jpg");
        var child2 = Make("foto2.jpg", 80, folder.Id, 1);
        child2.RelativePath = Path.Combine("Carpeta", "foto2.jpg");
        var otherFolder = new TransferItem
        {
            Kind = ItemKind.Folder,
            SourcePath = @"X:\inexistente\Otra",
            RelativePath = "Otra",
            SizeBytes = 40,
            SizeKnown = true,
            State = ItemState.Pending
        };
        var otherChild = Make("documento.txt", 40, otherFolder.Id, 1);
        otherChild.RelativePath = Path.Combine("Otra", "documento.txt");
        var a = Make("a.txt", 300);
        var b = Make("b.txt", 100);

        _items.AddRange(new[] { folder, child1, child2, otherFolder, otherChild, a, b });
        RebuildRows();

        // Reordenar NUNCA cambia la jerarquía: solo el orden en que se copia.
        if (!MoveBlock(a, -1) || RootItems().IndexOf(a) != RootItems().IndexOf(b) - 1)
            report.AppendLine("FALLO: no se pudo reordenar un archivo dentro de su mismo nivel.");
        if (!Children(folder).SequenceEqual(new[] { child1, child2 }) || a.ParentId is not null || a.RelativePath != "a.txt" ||
            b.RelativePath != "b.txt")
            report.AppendLine("FALLO: el orden visual cambió la jerarquía o las rutas de transferencia.");
        if (child2.Depth != 1 || child2.ParentId != folder.Id || child2.RelativePath != Path.Combine("Carpeta", "foto2.jpg") ||
            otherChild.Depth != 1 || otherChild.ParentId != otherFolder.Id || otherChild.RelativePath != Path.Combine("Otra", "documento.txt"))
            report.AppendLine("FALLO: el orden visual cambió la jerarquía o rutas de transferencia.");

        SortQueue(QueueSortField.Size);
        var roots = RootItems();
        if (!roots.SequenceEqual(new[] { otherFolder, b, folder, a }))
            report.AppendLine("FALLO: ordenar por tamaño no conservó los grupos raíz.");
        // El tamaño de una carpeta debe ser el total de su contenido (120+80=200 y 40).
        if (!Children(folder).SequenceEqual(new[] { child2, child1 }))
            report.AppendLine("FALLO: ordenar por tamaño no ordenó el contenido interno de la carpeta.");

        SortQueue(QueueSortField.Name);
        if (!RootItems().SequenceEqual(new[] { a, b, folder, otherFolder }))
            report.AppendLine("FALLO: el orden por nombre no conservó los grupos raíz.");

        SortQueue(QueueSortField.Source);
        if (RootItems().Count != 4)
            report.AppendLine("FALLO: ordenar por carpeta de origen perdió elementos.");

        SortQueue(QueueSortField.Destination);
        if (RootItems().Count != 4)
            report.AppendLine("FALLO: ordenar por carpeta de destino perdió elementos.");

        // ---- Vista «En cola» / «Finalizados» -------------------------------------------
        // Lo que ya está copiado tiene que SALIR de la lista por defecto y aparecer en la
        // otra pestaña. Es la petición directa del usuario.
        SortQueue(QueueSortField.Name);
        child1.State = ItemState.Completed;
        _queueView = QueueView.Queued;
        RebuildRows();
        if (_vrows.Any(row => ReferenceEquals(row.Tag, child1)))
            report.AppendLine("FALLO: un archivo ya copiado sigue en la lista «En cola».");
        if (!_vrows.Any(row => ReferenceEquals(row.Tag, child2)))
            report.AppendLine("FALLO: un archivo pendiente no aparece en la lista «En cola».");

        _queueView = QueueView.Finished;
        RebuildRows();
        if (!_vrows.Any(row => ReferenceEquals(row.Tag, child1)))
            report.AppendLine("FALLO: el archivo copiado no aparece en «Finalizados».");
        if (_vrows.Any(row => ReferenceEquals(row.Tag, child2)))
            report.AppendLine("FALLO: un archivo pendiente aparece en «Finalizados».");

        // Lo que NO se copió (fallo o saltado) va a «Errores», nunca a «Finalizados».
        child2.State = ItemState.Failed;
        RebuildRows();
        if (_vrows.Any(row => ReferenceEquals(row.Tag, child2)))
            report.AppendLine("FALLO: un archivo con error aparece en «Finalizados».");
        _queueView = QueueView.Errors;
        RebuildRows();
        if (!_vrows.Any(row => ReferenceEquals(row.Tag, child2)))
            report.AppendLine("FALLO: un archivo con error no aparece en «Errores».");
        if (_vrows.Any(row => ReferenceEquals(row.Tag, child1)))
            report.AppendLine("FALLO: un archivo copiado aparece en «Errores».");

        child1.State = ItemState.Pending;
        child2.State = ItemState.Pending;
        _queueView = QueueView.Queued;
        RebuildRows();

        // ---- Jerarquía carpeta → subcarpeta → archivo -----------------------------------
        var tree = OrderedTree();
        if (tree.IndexOf(child1) <= tree.IndexOf(folder) || tree.IndexOf(child2) <= tree.IndexOf(folder))
            report.AppendLine("FALLO: los archivos no se colocan debajo de su carpeta.");
        if (child1.Depth != 1 || folder.Depth != 0)
            report.AppendLine("FALLO: la sangría del árbol no corresponde con la jerarquía.");

        // Reordenar dentro de la carpeta no puede cambiar ni el padre ni la ruta de destino.
        var rutaAntes = child2.RelativePath;
        var padreAntes = child2.ParentId;
        MoveBlock(child2, -1);
        if (child2.ParentId != padreAntes || child2.RelativePath != rutaAntes)
            report.AppendLine("FALLO: reordenar dentro de la carpeta cambió la raíz o el destino.");
        var hermanos = OrderedTree().Where(item => item.ParentId == folder.Id).ToList();
        if (hermanos.Count != 2)
            report.AppendLine("FALLO: reordenar sacó un archivo de su carpeta.");

        // Mover un archivo suelto no lo mete dentro de ninguna carpeta.
        var antesPadreA = a.ParentId;
        MoveBlock(a, 1);
        MoveBlock(a, -1);
        if (a.ParentId != antesPadreA)
            report.AppendLine("FALLO: mover un archivo suelto lo metió dentro de una carpeta.");

        // ---- UN ÁRBOL DE VERDAD: cada fila, su sitio -----------------------------------
        // Cada elemento sale UNA sola vez y sus hijos van justo debajo, en el orden que
        // haya dejado el usuario. (Antes las carpetas se repetían «por tramos», y ese
        // invento era el que descolocaba la lista al plegar y desplegar.)
        SortQueue(QueueSortField.Name);
        var rutaOtro = otherChild.RelativePath;
        var padreOtro = otherChild.ParentId;
        MoveBlockBefore(otherChild, child2.Id);
        RebuildRows();
        var filas = _vrows
            .Select(row => (row.Tag as TransferItem)?.Name ?? "?").ToList();
        if (otherChild.ParentId != padreOtro || otherChild.RelativePath != rutaOtro)
            report.AppendLine("FALLO: mover un archivo de otra carpeta le cambió la raíz o el destino.");
        // Las CABECERAS de carpeta se repiten a propósito (un tramo, una cabecera); los
        // ARCHIVOS no pueden salir dos veces.
        var archivos = _vrows
            .Select(row => row.Tag as TransferItem)
            .Where(dato => dato is not null && ChildCount(dato) == 0)
            .Select(dato => dato!.Name).ToList();
        if (archivos.Count != archivos.Distinct().Count())
            report.AppendLine("FALLO: hay archivos repetidos en la lista: " + string.Join(" · ", archivos));
        // Orden LIBRE: el archivo de «Otra» se queda justo donde lo han puesto, entre los
        // de «Carpeta», sin que cambie de carpeta ni de destino. Se mira entre ARCHIVOS:
        // en medio aparece la cabecera de «Otra», que es justo la agrupación por tramos.
        var dondeDocumento = archivos.IndexOf("documento.txt");
        var dondeFoto1 = archivos.IndexOf("foto1.jpg");
        if (dondeDocumento < 0 || dondeFoto1 < 0 || dondeDocumento != dondeFoto1 + 1)
            report.AppendLine("FALLO: el archivo movido no se quedó donde se puso: "
                + string.Join(" · ", filas));

        // Y LA CARPETA SE PARTE EN TRAMOS: «Carpeta», luego «Otra» con el archivo que se
        // ha colado y luego «Carpeta (continuación)» con lo que quedaba. El rótulo se mira
        // en el TEXTO de la fila (el nombre del elemento sigue siendo «Carpeta» a secas).
        var rotulos = _vrows.Select(row => row.Text).ToList();
        var cabeceras = filas.Count(name => name.StartsWith("Carpeta", StringComparison.Ordinal));
        if (cabeceras < 2 || !rotulos.Any(text => text.Contains("(continuación)", StringComparison.Ordinal)))
            report.AppendLine("FALLO: la carpeta no se partió en tramos con «(continuación)»: "
                + string.Join(" · ", rotulos));

        // Y EL MOTOR COPIA EN EL ORDEN QUE SE VE, exactamente.
        var copiaria = InVisualOrder(_items.Where(item => item.Kind == ItemKind.File))
            .Select(item => item.Name).ToList();
        var seVen = _vrows
            .Select(row => row.Tag as TransferItem)
            .Where(dato => dato is { Kind: ItemKind.File })
            .Select(dato => dato!.Name)
            .ToList();
        if (!copiaria.SequenceEqual(seVen))
            report.AppendLine("FALLO: el motor no copiaría en el orden que se ve: "
                + string.Join(" · ", copiaria) + "  ≠  " + string.Join(" · ", seVen));

        // PLEGAR Y DESPLEGAR NO MUEVE NADA. Es la prueba que de verdad importa: la lista
        // tiene que quedar EXACTAMENTE igual después de diez vueltas.
        List<string> ArchivosVisibles() => _vrows
            .Select(row => row.Tag as TransferItem)
            .Where(dato => dato is not null && ChildCount(dato) == 0)
            .Select(dato => dato!.Name).ToList();

        var antesDePlegar = ArchivosVisibles();
        for (var vuelta = 0; vuelta < 10; vuelta++)
        {
            folder.IsExpanded = false;
            RebuildRows();
            var plegada = _vrows
                .Select(row => (row.Tag as TransferItem)?.Name ?? "?").ToList();
            // Plegada se queda su cabecera (una por tramo) y NINGUNO de sus archivos.
            if (!plegada.Any(name => name.StartsWith("Carpeta", StringComparison.Ordinal))
                || plegada.Contains("foto2.jpg"))
            {
                report.AppendLine("FALLO: la carpeta plegada sigue enseñando sus archivos: "
                    + string.Join(" · ", plegada));
                break;
            }
            folder.IsExpanded = true;
            RebuildRows();
            var vuelve = ArchivosVisibles();
            if (!vuelve.SequenceEqual(antesDePlegar))
            {
                report.AppendLine($"FALLO: plegar y desplegar cambió el orden (vuelta {vuelta + 1}): "
                    + string.Join(" · ", vuelve));
                break;
            }
        }

        var before = _items.Count;
        RemoveItems(new[] { child1 });
        if (_items.Any(item => item.Id == child1.Id) || _items.Count != before - 1)
            report.AppendLine("FALLO: quitar de la lista no eliminó solo el elemento seleccionado.");
        if (_items.Count(item => item.Kind == ItemKind.File) != 4)
            report.AppendLine("FALLO: el recuento de archivos tras quitar es incorrecto.");
        if (_items.Any(item => File.Exists(item.SourcePath)))
            report.AppendLine("FALLO: la prueba tocó archivos reales.");

        _items.Clear();
        _rows.Clear();
        ResetVirtualRows();
        return report.Length == 0
            ? "OK: reordenar, ordenar y quitar de la lista funcionan y no borran archivos."
            : report.ToString();
    }
#endif

    private void ShowHistory()
    {
        _history = _store.LoadHistory();
        using var dialog = new HistoryDialog(_history, _palette);
        dialog.ShowDialog(this);
        if (dialog.Modified)
        {
            _store.SaveHistory(dialog.Entries);
            _history = _store.LoadHistory();
            SetStatus($"Historial actualizado: {_history.Count} entrada(s).");
        }
        UpdateJobs();
        UpdateTargetTab();
        // Si se ha pedido recuperar una copia del historial, se hace DESPUÉS de cerrar el
        // cuadro: montar la lista y arrancarla con el diálogo todavía abierto dejaba la
        // ventana a medias.
        if (dialog.RestoreRequest is { } entry)
        {
            var reanudar = dialog.RestoreAndStart;     // el cuadro se desecha al salir
            BeginInvoke(new Action(async () => await RestoreFromHistoryAsync(entry, reanudar)));
        }
    }

    private void ShowAbout()
    {
        var version = typeof(MainForm).Assembly.GetName().Version?.ToString(3) ?? "2.1.0";
        XoMessage.Show(this,
            $"XoPy {version}\n\n" +
            "Gestor de copias gratuito para Windows, con una interfaz compacta.\n\n" +
            "· Copia, mueve, elimina y verifica archivos o carpetas completas\n" +
            "· Cola jerárquica: expande carpetas, reordena y quita elementos\n" +
            "· Verificación CRC32, MD5, SHA-1, SHA-256 y SHA-512\n" +
            "· Pausa, saltar, detener, límite de velocidad y transferencias paralelas\n" +
            "· Icono de porcentaje en la bandeja del sistema\n" +
            "· Historial, favoritos e integración con el Explorador\n\n" +
            "Hecho por Quevedo-crack.",
            "Acerca de XoPy", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>
    /// Enseña un error. CON UNA COPIA EN MARCHA NO SE ABRE NINGÚN CUADRO: se escribe en la
    /// barra de estado y en el registro. Abrir cuadros mientras se copia es lo que llenaba
    /// la pantalla de avisos apilados sobre una transferencia en curso y dejaba la ventana
    /// sin responder hasta cerrarlos uno a uno.
    /// </summary>
    private void ShowError(string message)
    {
        FileLog.Write("Error mostrado al usuario: " + message);
        SetStatus(message);
        if (AnyEngineRunning)
        {
            FileLog.Write("Aviso mostrado solo en la barra de estado: hay una copia en marcha.");
            return;
        }
        try { XoMessage.Show(this, message, "XoPy", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void SaveQueueFile() => SaveQueueFile(null);

    private void SaveQueueFile(string? path, bool silent = false)
    {
        string file;
        if (path is null)
        {
            if (_saveQueue.ShowDialog(this) != DialogResult.OK) return;
            file = _saveQueue.FileName;
        }
        else file = path;

        try
        {
            var snapshot = new QueueSnapshot
            {
                Esquema = QueueSnapshot.EsquemaActual,
                Conflict = _settings.Conflict,
                OnError = _settings.OnError,
                ResumePartials = _settings.ResumePartials,
                Destination = _destination.Text.Trim(),
                Operation = OperationType.Copy,
                Name = _activeList?.DisplayName ?? string.Empty,
                // EN EL ORDEN EN QUE ESTÁ LA LISTA, no en el que se añadieron. Guardar una
                // lista colocada a mano y recuperarla descolocada no servía de nada.
                Sources = VisualItems().Where(item => item.ParentId is null)
                    .Select(item => item.SourcePath).ToList(),
                // REVISIÓN 3.1.2 (5): además de las rutas, el estado exacto de cada elemento.
                Elementos = VisualItems().Select(HistoryRestore.ToHistoryItem).ToList(),
                SourceDestinations = VisualItems().Where(item => item.ParentId is null)
                    .Select(item => item.DestinationRoot ?? string.Empty).ToList(),
                ExtraDestinations = _settings.ExtraDestinations.ToList(),
                VerifyAfterCopy = _settings.VerifyAfterCopy,
                Verify = _settings.Verify,
                SavedAt = DateTime.Now
            };
            var directory = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            // ESCRITURA ATÓMICA: si se corta a mitad, la lista anterior queda intacta (temporal + sustitución).
            SettingsStore.WriteAtomic(file, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
            if (!silent) SetStatus("Cola guardada en " + file);
        }
        catch (Exception ex)
        {
            if (!silent) ShowError("No se pudo guardar la cola: " + ex.Message);
        }
    }

    /// <summary>
    /// Abre una lista guardada EN UNA LISTA NUEVA, sin tocar la que hubiera delante. Antes
    /// vaciaba la lista de ahora para meter la del archivo: si se te olvidaba, perdías lo
    /// que llevabas preparado. Y ya no hace falta detener nada: la lista abierta se queda
    /// en Trabajos esperando a que pulses Copiar.
    /// </summary>
    private async Task LoadListFileAsync()
    {
        if (_loadQueue.ShowDialog(this) != DialogResult.OK) return;
        var file = _loadQueue.FileName;
        QueueSnapshot? snapshot;
        try
        {
            if (!File.Exists(file)) { ShowError("No existe la lista guardada: " + file); return; }
            snapshot = JsonSerializer.Deserialize<QueueSnapshot>(File.ReadAllText(file));
            // Una lista de una versión MÁS NUEVA no se interpreta: sería adivinar campos desconocidos.
            if (snapshot is not null && snapshot.Esquema > QueueSnapshot.EsquemaActual)
            {
                ShowError($"Esta lista se guardó con una versión más nueva de XoPy (formato {snapshot.Esquema}). Actualiza XoPy para abrirla.");
                return;
            }
        }
        catch (Exception ex)
        {
            ShowError("No se pudo abrir la lista: " + ex.Message);
            return;
        }
        if (snapshot is null) { ShowError("El archivo no contiene una lista de copia válida."); return; }

        var existentes = snapshot.Sources.Where(path => File.Exists(path) || Directory.Exists(path)).ToList();
        if (existentes.Count == 0)
        {
            ShowError("Nada de esa lista sigue en su sitio: los archivos que guardaba ya no existen.");
            return;
        }

        var lista = NewSideList(snapshot.Destination);
        if (!string.IsNullOrWhiteSpace(snapshot.Name)) lista.Name = snapshot.Name;
        SwitchToList(lista);
        if (snapshot.ExtraDestinations is { Count: > 0 })
        {
            _settings.ExtraDestinations = snapshot.ExtraDestinations;
            RefreshExtraDestinations();
        }
        _verifyCheck.Checked = snapshot.VerifyAfterCopy;
        // Esquema 2: la política de conflicto, de error, la reanudación y el algoritmo viajan CON la lista
        // (se aplican solo a esta lista, no cambian las preferencias globales).
        if (snapshot.Esquema >= 2)
        {
            _overridesPorLista[lista.Id] = new StartupRequest
            {
                Conflict = snapshot.Conflict,
                ResumePartials = snapshot.ResumePartials,
                VerifyAfterCopy = snapshot.VerifyAfterCopy,
                VerifyAlgorithm = snapshot.Verify,
            };
        }
        // REVISIÓN 3.1.2 (5): si la lista trae su estado exacto, se monta tal cual (sin copiar sigue sin copiar).
        if (!RestoreExactFromSnapshot(snapshot))
            await AddPathsAsync(existentes, lista, askDestination: false);
        UpdateJobs();
        UpdateFooter();
        UpdateButtons();

        var perdidos = snapshot.Sources.Count - existentes.Count;
        SetStatus($"«{lista.DisplayName}» abierta con {Format.Files(existentes.Count)}"
                  + (perdidos > 0 ? $" ({perdidos} ya no existen)" : string.Empty)
                  + (string.IsNullOrWhiteSpace(lista.Destination)
                      ? ". Elige el destino y pulsa Copiar."
                      : $" → {lista.Destination}. Pulsa Copiar cuando quieras."));
    }

    /// <summary>
    /// REVISIÓN 3.1.2 (5): monta en la lista ACTIVA los elementos guardados con su estado exacto (copiado,
    /// sin copiar, carpeta, destino propio). Solo entran los que siguen existiendo en disco. Devuelve false si
    /// la lista no trae estado exacto (listas antiguas): entonces se usa la carga por rutas.
    /// </summary>
    private bool RestoreExactFromSnapshot(QueueSnapshot snapshot)
    {
        if (snapshot.Elementos is not { Count: > 0 }) return false;
        // 3.1.3 (P2 9): no se filtra por existencia aquí. Cada elemento se valida dentro de RestoreItemsExactly:
        // lo finalizado conserva su estado y un pendiente sin origen queda como «no disponible».
        var todos = snapshot.Elementos;
        var montados = new List<TransferItem>(todos.Count);
        HistoryRestore.RestoreItemsExactly(montados, todos);
        _items.AddRange(montados);
        SyncRows();
        FileLog.Write($"Lista guardada: {montados.Count} elemento(s) montados con su estado exacto.");
        return true;
    }

    private bool LoadQueueSnapshot(string file, bool startAfterLoad = false)
    {
        try
        {
            if (!File.Exists(file)) { ShowError("No existe la cola guardada: " + file); return false; }
            var snapshot = JsonSerializer.Deserialize<QueueSnapshot>(File.ReadAllText(file));
            if (snapshot is null) { ShowError("El archivo no contiene una cola válida."); return false; }
            if (snapshot.Esquema > QueueSnapshot.EsquemaActual)
            {
                ShowError($"Esta cola se guardó con una versión más nueva de XoPy (formato {snapshot.Esquema}). Actualiza XoPy para abrirla.");
                return false;
            }

            // La cola entra en una lista de verdad (no en la suelta): así puede quedar PARADA y el
            // botón dice «Reanudar». Antes se cargaba en _looseItems, sin lista, y nunca aparecía.
            if (_activeList is null) AddNewList(snapshot.Destination);
            _items.Clear();
            _rows.Clear();
            ResetVirtualRows();

            if (!string.IsNullOrWhiteSpace(snapshot.Destination))
                _destination.Text = snapshot.Destination;
            if (snapshot.ExtraDestinations is not null)
            {
                _settings.ExtraDestinations = snapshot.ExtraDestinations;
                RefreshExtraDestinations();
            }
            _verifyCheck.Checked = snapshot.VerifyAfterCopy;
            if (startAfterLoad) _settings.Verify = snapshot.Verify;

            if (!RestoreExactFromSnapshot(snapshot))
                _ = AddSnapshotSourcesAsync(snapshot.Sources, snapshot.SourceDestinations);
            else if (!startAfterLoad)
                MarcarParadaSiQuedaTrabajo(snapshot.Destination);
            if (startAfterLoad)
            {
                SetStatus("Reanudando la cola guardada…");
                _ = StartAfterScan(OperationType.Copy);
            }
            return true;
        }
        catch (Exception ex)
        {
            ShowError("No se pudo abrir la cola: " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Una cola cargada con archivos ya copiados Y otros pendientes se deja PARADA en Trabajos, como
    /// tras «Detener»: el botón dice «Reanudar» y sigue donde se quedó (lo copiado no se repite).
    /// Sin nada copiado, o sin nada pendiente, queda lista para «Copiar».
    /// </summary>
    private void MarcarParadaSiQuedaTrabajo(string? destino)
    {
        var lista = _activeList;
        if (lista is null || IsListRunning(lista)) return;
        if (string.IsNullOrWhiteSpace(lista.Destination)) lista.Destination = destino ?? string.Empty;
        var estados = lista.Items.Where(item => item.Kind == ItemKind.File).Select(item => item.State);
        if (!ParadaDeCola.DebeQuedarParada(estados, lista.Destination)) return;
        lista.Detenida = true;
        UpdateJobs();
        UpdateButtons();
        SetStatus($"«{lista.DisplayName}» cargada a medias: pulsa Reanudar para seguir donde se quedó (lo copiado no se repite).");
    }

    private async Task StartAfterScan(OperationType operation)
    {
        if (_pendingScans.Count > 0)
        {
            try { await Task.WhenAll(_pendingScans.ToArray()); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        await StartTransferAsync(operation);
    }

    private void ResumeLastQueue()
    {
        if (AnyEngineRunning) { SetStatus("Detén la transferencia antes de reanudar la cola."); return; }
        if (!File.Exists(_store.LastQueueFile))
        {
            SetStatus("Todavía no hay ninguna cola guardada.");
            return;
        }
        LoadQueueSnapshot(_store.LastQueueFile, startAfterLoad: true);
    }

    private enum QueueSortField { Name, Size, FolderSize, Type, Destination, Source, State, AllSize, Modified, Arrival }

    /// <summary>
    /// Fecha de modificación del origen, en caché. Se lee del disco una vez por elemento:
    /// preguntarle al sistema de archivos en cada comparación convertía una ordenación de
    /// 3.000 filas en miles de accesos a disco.
    /// </summary>
    private readonly Dictionary<string, DateTime> _modifiedCache = new(StringComparer.OrdinalIgnoreCase);

    private DateTime ModifiedOf(TransferItem item)
    {
        var path = item.SourcePath;
        if (string.IsNullOrEmpty(path)) return DateTime.MinValue;
        if (_modifiedCache.TryGetValue(path, out var cached)) return cached;
        var stamp = DateTime.MinValue;
        try
        {
            if (File.Exists(path)) stamp = File.GetLastWriteTimeUtc(path);
            else if (Directory.Exists(path)) stamp = Directory.GetLastWriteTimeUtc(path);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        _modifiedCache[path] = stamp;
        return stamp;
    }

    private void SortQueue(QueueSortField field, bool invert = false)
    {
        if (_items.Count < 2) { SetStatus("La lista está vacía."); return; }
        // Ordenar durante la copia o en pausa es válido: afecta a los pendientes.

        // ═══ EL TAMAÑO DE UNA CARPETA ES EL DE TODO LO QUE LLEVA DENTRO ═══
        // Esto tenía dos fallos, y los dos los notó el usuario como «ordenar por tamaño a
        // veces no hace nada»:
        //
        //   1. Se calculaba a lo bruto: por cada elemento se recorría la lista entera
        //      buscando sus hijos, y por cada hijo otra vez, y así hacia dentro. Con una
        //      carpeta de veinte mil archivos eran miles de millones de comparaciones y la
        //      ventana se quedaba colgada. Ahora se hace UNA pasada de abajo arriba: cada
        //      hijo le suma su tamaño al padre y listo.
        //
        //   2. Una carpeta que todavía no se había abierto (sin hijos en la lista) valía
        //      CERO, así que todas esas carpetas empataban a cero y la lista parecía no
        //      moverse. Ahora, si no hay hijos que sumar, vale lo que diga su propio
        //      tamaño medido.
        // 3.2.0: el orden lo calcula OrdenCola (la misma lógica que comprueban las pruebas).
        var rebuilt = OrdenCola.Ordenar(_items, CampoDe(field), invert, ModifiedOf);

        _items.Clear();
        _items.AddRange(rebuilt);
        // EL ORDEN NUEVO SE ESCRIBE, NO SE BORRA. Antes aquí se vaciaba el orden visual y
        // se confiaba en que se volviera a llenar al repintar: bastaba con que algo
        // mirase el orden antes de ese repintado (arrancar la copia, por ejemplo) para
        // que el motor recibiera el orden viejo.
        _visualOrder.Clear();
        _visualOrder.AddRange(rebuilt.Select(item => item.Id));
        // Se recuerda SIEMPRE, también cuando se ordena desde el menú: así la flechita de la
        // cabecera dice por dónde está ordenada la lista y el siguiente clic invierte.
        _lastSortField = field;
        _lastSortInverted = invert;
        RebuildRows();
        // Si esta lista se está copiando, lo que queda por copiar se recoloca igual.
        var recolocados = ApplyOrderToEngine();
        UpdateFooter();
        var label = field switch
        {
            QueueSortField.Size => "tamaño (las carpetas por el total de su contenido)",
            QueueSortField.FolderSize => "tamaño de carpeta",
            QueueSortField.AllSize => "tamaño de todos los archivos",
            QueueSortField.Type => "tipo",
            QueueSortField.Destination => "carpeta de destino",
            QueueSortField.Source => "carpeta de origen",
            QueueSortField.State => "estado",
            QueueSortField.Modified => "fecha de modificación",
            QueueSortField.Arrival => "orden inicial de la lista",
            _ => "nombre"
        };
        SetStatus($"Cola ordenada por {label}{(invert ? " (descendente)" : string.Empty)}. Las carpetas conservan sus archivos."
            + (recolocados > 0 ? $" La copia en marcha seguirá este orden ({Format.Files(recolocados)} por copiar)." : string.Empty));
    }

    /// <summary>
    /// Ordena TODOS los archivos de la lista por tamaño, sin importar de qué carpeta
    /// vengan, para que la copia vaya del más pequeño al más grande (o al revés).
    /// La jerarquía no se toca: cada archivo conserva su carpeta de destino real.
    /// </summary>
    private void SortAllFilesBySize(bool invert = false)
    {
        if (_items.Count < 2) { SetStatus("La lista está vacía."); return; }

        // Se ordena TODO el conjunto de archivos; no hay un tope de filas o de elementos.
        // El límite de 1.500 más abajo solo decide si abrimos carpetas visualmente, nunca
        // cuántos archivos entran en la ordenación. List.Sort usa O(n log n) y ordena en el
        // mismo búfer; el límite práctico es la memoria disponible (la propia cola también
        // reside en memoria), no una cifra codificada como 137.399.
        // Se añade la posición original como desempate para mantener un orden estable tanto
        // en ascendente como en descendente.
        var currentOrder = VisualItems();
        var files = new List<(TransferItem Item, long Size, long Llegada)>(currentOrder.Count);
        foreach (var item in currentOrder)
        {
            if (item.Kind is ItemKind.File or ItemKind.DirectoryEntry)
                files.Add((item, Math.Max(0, item.SizeBytes), item.Llegada));
        }
        files.Sort((left, right) =>
        {
            var bySize = invert ? right.Size.CompareTo(left.Size) : left.Size.CompareTo(right.Size);
            if (bySize != 0) return bySize;
            var porLlegada = left.Llegada.CompareTo(right.Llegada);
            return porLlegada != 0 ? porLlegada : left.Item.Id.CompareTo(right.Item.Id); // 3.1.5: desempate final
        });
        if (files.Count == 0) { SetStatus("No hay archivos que ordenar."); return; }

        // Clic en «Tamaño» otra vez invierte; se recuerda para alternar como en el Explorador.
        _lastSortField = QueueSortField.AllSize;
        _lastSortInverted = invert;

        // En una lista pequeña se abren las carpetas para que el usuario vea el resultado.
        // Con más de 1.500 archivos no se despliegan miles de filas de golpe: eso congelaba
        // la ventana al ordenar 137.399 archivos. El orden completo sí queda aplicado a la
        // cola de copia; el usuario puede abrir solo las carpetas que necesite consultar.
        var largeList = files.Count > AutoExpandFolderRowLimit;
        if (!largeList)
            foreach (var folder in _items.Where(item => item.Kind == ItemKind.Folder)) SetFolderExpanded(folder, true);

        // El orden lo mandan los ARCHIVOS: las cabeceras de carpeta se dibujan solas
        // delante de cada tramo, así que aquí basta con dejar los archivos en su sitio.
        // (Las carpetas se quedan en la lista por detrás, sin estorbar.)
        _visualOrder.Clear();
        _visualOrder.AddRange(files.Select(entry => entry.Item.Id));
        _visualOrder.AddRange(_items.Where(item => item.Kind == ItemKind.Folder).Select(item => item.Id));

        RebuildRows();
        // Con la copia en marcha, lo que queda por copiar se recoloca con el orden nuevo.
        var recolocados = ApplyOrderToEngine();
        UpdateFooter();
        var mayor = Format.Bytes(files[0].Item.SizeBytes);
        var seguira = recolocados > 0
            ? $" La copia en marcha seguirá este orden ({Format.Files(recolocados)} por copiar)."
            : string.Empty;
        SetStatus((invert
            ? $"Primero los archivos más grandes (el mayor ocupa {mayor}). Se copiarán en ese orden, vengan de la carpeta que vengan."
            : "Primero los archivos más pequeños. Se copiarán en ese orden, vengan de la carpeta que vengan.")
            + seguira
            + (largeList ? " La cola completa quedó ordenada; las carpetas no se despliegan automáticamente para mantener la ventana ágil." : string.Empty));
    }

    /// <summary>
    /// Le da la vuelta al orden que haya puesto ahora mismo. Evita tener que repetir cada
    /// criterio dos veces en el menú («A → Z» y «Z → A», «mayor → menor» y al revés…),
    /// que era la mitad de las opciones repetidas que molestaban al usuario.
    /// </summary>
    private void InvertCurrentSort()
    {
        if (_items.Count < 2) { SetStatus("La lista está vacía."); return; }
        if (_lastSortField is null)
        {
            // Sin orden previo (lista colocada a mano): se le da la vuelta tal cual.
            var reversed = VisualItems();
            reversed.Reverse();
            _visualOrder.Clear();
            _visualOrder.AddRange(reversed.Select(item => item.Id));
            RebuildRows();
            var vueltos = ApplyOrderToEngine();
            UpdateFooter();
            SetStatus("Lista del revés."
                + (vueltos > 0 ? $" La copia en marcha seguirá este orden ({Format.Files(vueltos)} por copiar)." : string.Empty));
            return;
        }
        if (_lastSortField == QueueSortField.AllSize) SortAllFilesBySize(!_lastSortInverted);
        else SortQueue(_lastSortField.Value, !_lastSortInverted);
    }

    private QueueSortField? _lastSortField;
    private bool _lastSortInverted;

    /// <summary>
    /// Columna que lleva la flechita de orden, o -1 si la lista está ordenada por algo que
    /// no es una columna (el orden libre a mano, por ejemplo).
    /// </summary>
    private int SortedColumn() => _lastSortField switch
    {
        QueueSortField.Name => 0,
        QueueSortField.Destination => 1,
        QueueSortField.Size or QueueSortField.FolderSize or QueueSortField.AllSize => 2,
        QueueSortField.State => 3,
        _ => -1
    };

    /// <summary>
    /// Clic en una cabecera: ordena por esa columna y alterna ascendente/descendente.
    /// Nombre → nombre · Destino → carpeta de destino · Tamaño → tamaño (carpetas por
    /// el total de su contenido) · Estado → estado · Progreso → tamaño también.
    /// </summary>
    private void ListColumnClick(object? sender, ColumnClickEventArgs e)
    {
        if (e.Column is 5 or 6)
        {
            SetStatus("Las columnas de hash se muestran al verificar; no se ordena por ellas.");
            return;
        }

        var field = e.Column switch
        {
            0 => QueueSortField.Name,
            1 => QueueSortField.Destination,
            2 => QueueSortField.AllSize,
            3 => QueueSortField.State,
            4 => QueueSortField.AllSize,
            _ => QueueSortField.Name
        };

        // TRES ESTADOS POR CABECERA (3.1.5): ascendente → descendente → orden inicial (el de llegada).
        // El tercer clic devuelve la lista al orden en que se añadieron los archivos.
        if (_lastSortField == field && _lastSortInverted)
        {
            SortQueue(QueueSortField.Arrival);
            return;
        }
        var invert = _lastSortField == field;

        // POR TAMAÑO SE ORDENAN LOS ARCHIVOS, TODOS. Es lo que espera cualquiera al pulsar
        // «Tamaño»: los más grandes (o los más pequeños) primero, vengan de la carpeta que
        // vengan. Antes se ordenaba dentro de cada carpeta por separado y las carpetas
        // entre sí, así que el primer archivo de la lista no era el mayor y parecía que el
        // orden por tamaño no hiciera nada.
        if (field == QueueSortField.AllSize)
        {
            SortAllFilesBySize(invert);
            return;
        }
        SortQueue(field, invert);
    }

    private static string TypeKey(TransferItem item) => OrdenCola.ClaveTipo(item);

    private static string SourceKey(TransferItem item) => OrdenCola.ClaveOrigen(item);

    private static string DestinationKey(TransferItem item) => OrdenCola.ClaveDestino(item);

    private static CampoOrden CampoDe(QueueSortField field) => field switch
    {
        QueueSortField.Name => CampoOrden.Nombre,
        QueueSortField.Size => CampoOrden.Tamano,
        QueueSortField.FolderSize => CampoOrden.TamanoCarpeta,
        QueueSortField.Type => CampoOrden.Tipo,
        QueueSortField.Destination => CampoOrden.Destino,
        QueueSortField.Source => CampoOrden.Origen,
        QueueSortField.State => CampoOrden.Estado,
        QueueSortField.AllSize => CampoOrden.TamanoTotal,
        QueueSortField.Modified => CampoOrden.Modificado,
        QueueSortField.Arrival => CampoOrden.Llegada,
        _ => CampoOrden.Nombre,
    };

    // ---------------------------------------------------------------- informes y tareas finales

    private void ExportReportHtml()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Exportar informe",
            Filter = "Página HTML (*.html)|*.html",
            FileName = $"xopy-informe-{DateTime.Now:yyyyMMdd-HHmm}.html"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dialog.FileName, BuildHtmlReport());
            SetStatus("Informe guardado en " + dialog.FileName);
        }
        catch (Exception ex)
        {
            ShowError("No se pudo guardar el informe: " + ex.Message);
        }
    }

    private void ExportReportCsv()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Exportar informe",
            Filter = "Hoja de cálculo CSV (*.csv)|*.csv",
            FileName = $"xopy-informe-{DateTime.Now:yyyyMMdd-HHmm}.csv"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var builder = new StringBuilder();
            builder.AppendLine("Nombre;Origen;Destino;Operacion;Tamano_bytes;Estado;Error;Hash_origen;Hash_destino");
            foreach (var item in _items.Where(item => item.Kind != ItemKind.Folder))
            {
                builder.Append(Csv(item.Name)).Append(';')
                    .Append(Csv(item.SourcePath)).Append(';')
                    .Append(Csv(item.DestinationPath)).Append(';')
                    .Append(item.Operation).Append(';')
                    .Append(item.SizeBytes).Append(';')
                    .Append(Csv(item.StateText)).Append(';')
                    .Append(Csv(item.Error ?? string.Empty)).Append(';')
                    .Append(Csv(item.HashSource ?? string.Empty)).Append(';')
                    .Append(Csv(item.HashTarget ?? string.Empty)).AppendLine();
            }
            File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(true));
            SetStatus("Informe CSV guardado en " + dialog.FileName);
        }
        catch (Exception ex)
        {
            ShowError("No se pudo guardar el informe: " + ex.Message);
        }
    }

    private static string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private string BuildHtmlReport()
    {
        var builder = new StringBuilder();
        var failed = _items.Count(item => item.State == ItemState.Failed);
        builder.AppendLine("<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\">")
            .AppendLine("<title>Informe de XoPy</title><style>")
            .AppendLine("body{font-family:'Segoe UI',sans-serif;background:#16181d;color:#e6e8ee;margin:32px}")
            .AppendLine("h1{font-size:22px;margin:0 0 4px}h2{font-size:15px;margin:24px 0 8px;color:#9aa3b2}")
            .AppendLine("table{border-collapse:collapse;width:100%;font-size:13px}")
            .AppendLine("th,td{border-bottom:1px solid #2b2f38;padding:6px 8px;text-align:left}")
            .AppendLine("th{color:#9aa3b2;font-weight:600}.ok{color:#57d38c}.bad{color:#ff7a7a}.muted{color:#9aa3b2}")
            .AppendLine("</style></head><body>")
            .AppendLine($"<h1>Informe de transferencia</h1><div class=\"muted\">{DateTime.Now:yyyy-MM-dd HH:mm} · {_lastOperation} → {_lastDestination}</div>")
            .AppendLine($"<p>{Format.Files(_items.Count(item => item.State == ItemState.Completed && item.Kind == ItemKind.File))} copiados · {Format.Bytes(_sessionBytes)} · {Format.Duration(_sessionElapsed)} · {Format.Plural(failed, "error", "errores")}</p>")
            .AppendLine("<table><tr><th>Nombre</th><th>Tamaño</th><th>Estado</th><th>Origen</th><th>Destino</th></tr>");
        foreach (var item in _items.Where(item => item.Kind != ItemKind.Folder))
        {
            var css = item.State == ItemState.Failed ? "bad" : item.State == ItemState.Completed ? "ok" : "muted";
            builder.AppendLine($"<tr><td>{Html(item.Name)}</td><td>{Format.Bytes(item.SizeBytes)}</td><td class=\"{css}\">{Html(item.StateText)}</td><td>{Html(item.SourcePath)}</td><td>{Html(item.DestinationPath)}</td></tr>");
        }
        builder.AppendLine("</table></body></html>");
        return builder.ToString();
    }

    private static string Html(string value) => System.Net.WebUtility.HtmlEncode(value);

    private void RunCompletionTask()
    {
        WriteChecksumManifest();
        // Lo fijado para esta copia (ver MainForm.RunOverrides) ya no hace falta.
        _runChecksums = null;
        _runChecksumAlgorithm = null;
    }

    private void WriteChecksumManifest()
    {
        if (!(_runChecksums ?? _settings.WriteChecksumFile)) return;
        try
        {
            var verify = _runChecksumAlgorithm ?? _settings.Verify;
            var algorithm = verify == VerifyAlgorithm.None ? VerifyAlgorithm.Sha256 : verify;
            var rows = _items
                .Where(item => item.Kind == ItemKind.File && item.State == ItemState.Completed && !string.IsNullOrWhiteSpace(item.HashSource))
                .ToList();
            if (rows.Count == 0)
            {
                SetStatus("No hay hashes disponibles todavía para crear el archivo de checksums.");
                return;
            }

            var extension = algorithm switch
            {
                VerifyAlgorithm.Crc32 => "sfv",
                VerifyAlgorithm.Md5 => "md5",
                VerifyAlgorithm.Sha1 => "sha1",
                VerifyAlgorithm.Sha512 => "sha512",
                _ => "sha256"
            };
            var directory = string.IsNullOrWhiteSpace(_lastDestination) ? _destination.Text.Trim() : _lastDestination;
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, $"XoPy-checksums-{DateTime.Now:yyyyMMdd-HHmmss}.{extension}");
            var builder = new StringBuilder();
            foreach (var item in rows)
            {
                var relative = string.IsNullOrWhiteSpace(item.RelativePath) ? item.Name : item.RelativePath;
                builder.Append(item.HashSource).Append(" *").AppendLine(relative);
            }
            var temp = file + ".tmp";
            File.WriteAllText(temp, builder.ToString());
            File.Move(temp, file, true);
            FileLog.Write("Archivo de checksums creado: " + file);
            SetStatus("Archivo de checksums creado: " + file);
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo crear el archivo de checksums: " + ex.Message);
        }
    }

    private void RefreshExtraDestinations()
    {
        if (_extraDestinations is null) return;
        _extraDestinations.BeginUpdate();
        _extraDestinations.Items.Clear();
        foreach (var path in _settings.ExtraDestinations) _extraDestinations.Items.Add(path);
        _extraDestinations.EndUpdate();
    }

    // ---------------------------------------------------------------- ventana y bandeja

    /// <param name="expandirSinCopias">
    /// Solo true cuando el usuario pide la ventana desde la bandeja («Abrir XoPy», icono de un trabajo):
    /// entonces, sin copias en marcha, vuelve la vista completa. En cualquier otro caso (arrancar una copia,
    /// pedir el destino, pegar, un cuadro) la ventana SE QUEDA COMPACTA. Antes, cualquier llamada hacía la
    /// expansión: StartTransfer reducía la ventana y después RestoreWindow la volvía a la vista completa
    /// (el salto al tamaño de la última copia que reportó el usuario, 3.1.4).
    /// </param>
    private void RestoreWindow(bool expandirSinCopias = false)
    {
        try
        {
            // Orden importante: primero devolver la entrada en la barra de tareas y
            // estado Normal, después mostrar. Al revés, la ventana quedaba «visible»
            // pero sin foco y parecía que XoPy no abría.
            EnsureTrayIcon();
            // El usuario ha pedido ver la ventana: el «arranque oculto» ya no aplica.
            _startHidden = false;
            // LA VENTANA PEQUEÑA ES COSA DE LAS COPIAS. Mientras se copia, XoPy la encoge
            // solo; cuando ya no queda ninguna copia, al volver a abrirla se recupera la
            // vista que el usuario tenía elegida (que es la que está guardada).
            if (expandirSinCopias && _windowFollowsCopies && !AnyEngineRunning && _compactView && _settings.ShowList)
            {
                try { ApplyCompactView(false, persist: false); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            // Con la ventana delante sobra el icono junto al reloj: se retira en cuanto
            // la ventana termina de aparecer (un icono por programa, no dos).
            try { BeginInvoke(new Action(UpdateTrayPresence)); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            // Solo se toca si de verdad hace falta: asignarla recrea la ventana y da un
            // parpadeo (y con la ventana maximizada, saltos raros).
            if (!ShowInTaskbar) ShowInTaskbar = true;
            // Restaurar SIEMPRE al frente: antes, con el proceso ya minimizado, la ventana
            // volvía en estado minimizado en la barra de tareas. Pero si estaba maximizada,
            // se devuelve maximizada: al pasar por Normal se perdía el maximizado y la
            // ventana volvía más pequeña de lo que el usuario la tenía.
            // EN VISTA REDUCIDA NO SE MAXIMIZA NUNCA. Al pegar con Ctrl+V, XoPy traía la
            // ventana al frente y, si el ajuste guardado decía «maximizada», maximizaba la
            // banda: la lista aparecía desplegada de golpe (con su parpadeo) en vez de
            // salir la ventanita pequeña de siempre.
            var wasMaximized = !_compactView
                && (WindowState == FormWindowState.Maximized || _settings.WindowMaximized);
            // ¿ESTABA YA A LA VISTA? Si la ventana se ve y no está minimizada, basta con
            // traerla al frente. El repertorio completo (Show dos veces, TopMost encendido
            // y apagado, ForceForeground) sobre una ventana que YA se estaba viendo es lo
            // que producía el parpadeo al pegar con Ctrl+V.
            var yaVisible = Visible && WindowState != FormWindowState.Minimized;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (!Visible) Show();
            // 3.2.6: con una copia en marcha la ventana NO vuelve a maximizarse (vista compacta de copias).
            if (wasMaximized && !(_windowFollowsCopies && AnyEngineRunning) && WindowState != FormWindowState.Maximized)
                WindowState = FormWindowState.Maximized;
            Activate();
            BringToFront();
            if (!yaVisible)
            {
                // Windows solo concede SetForegroundWindow a procesos con permiso del usuario.
                // TopMost temporal ayuda a sacar la ventana cuando está minimizada u ocultada en bandeja.
                TopMost = true;
                TopMost = false;
                // El clic se ha producido en el área de notificación (de Explorer), así que este
                // proceso NO tiene el foco y SetForegroundWindow se ignora. ForceForeground usa
                // AttachThreadInput, que sí funciona en ese caso.
                ForceForeground();
            }
            RescueOffScreen();
            UpdateFooter();
            UpdateButtons();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// UN SOLO ICONO DE XoPy A LA VISTA. Con la ventana abierta, XoPy ya tiene su botón en
    /// la barra de tareas (con su barra de progreso y su chapa de porcentaje): el icono de
    /// al lado del reloj sobra, y eran los DOS iconos que el usuario no quería para un
    /// solo programa. Ahora el de la bandeja aparece solo cuando la ventana está
    /// escondida —que es cuando hace falta para recuperarla— y desaparece al volver.
    /// Quien prefiera tenerlo siempre lo marca en Preferencias.
    /// </summary>
    private void UpdateTrayPresence()
    {
        try
        {
            if (!_trayBuilt && !Visible) { EnsureTrayIcon(); return; }
            if (_settings.AlwaysShowTrayIcon || !Visible || _startHidden)
            {
                EnsureTrayIcon();
                return;
            }
            if (_tray.Visible)
            {
                ClearJobTrays();
                _tray.Visible = false;
                _trayPercent = -1;
                _trayJobs = 0;
                _traySignature = string.Empty;
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Crea el icono de la bandeja si aún no existe. Sin él, ocultar la ventana dejaba
    /// XoPy inaccesible: parecía que la aplicación se había cerrado y no volvía al pulsarla.
    /// </summary>
    private void EnsureTrayIcon()
    {
        try
        {
            if (_tray.Visible) return;
            if (_trayPauseItem is null) BuildTray();
            _baseIcon ??= Icons.AppIcon();
            if (_tray.Icon is null) ApplyTrayCopierIcon();
            if (string.IsNullOrEmpty(_tray.Text)) _tray.Text = TrayBaseText;
            _tray.Visible = true;
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo mostrar el icono de la bandeja: " + ex.Message);
        }
    }

    /// <summary>
    /// Garantiza que la ventana se ve. Es la última red de seguridad contra el peor fallo
    /// posible: que XoPy esté en ejecución y el usuario no vea nada por ninguna parte.
    /// </summary>
    private void EnsureWindowVisible(string motivo = "")
    {
        try
        {
            Program.Log("EnsureWindowVisible " + motivo);
            _startHidden = false;
            if (!ShowInTaskbar) ShowInTaskbar = true;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (!Visible) Show();
            Activate();
            BringToFront();
            RescueOffScreen();
        }
        catch (Exception ex)
        {
            FileLog.Write("No se pudo mostrar la ventana: " + ex.Message);
        }
    }

    /// <summary>
    /// RED DE SEGURIDAD CONTRA LA VENTANA PERDIDA. Si la ventana se ha quedado fuera del
    /// escritorio —pasaba al esconder la lista estando maximizada: se recolocaba con unas
    /// coordenadas guardadas que podían ser de otra pantalla— XoPy seguía funcionando sin
    /// que hubiera forma humana de volver a verlo. Aquí se comprueba que quede un trozo
    /// visible de verdad y, si no, se trae de vuelta a la pantalla principal.
    /// </summary>
    private void RescueOffScreen()
    {
        try
        {
            if (WindowState != FormWindowState.Normal) return;
            foreach (var screen in Screen.AllScreens)
            {
                var seen = Rectangle.Intersect(screen.WorkingArea, Bounds);
                // Con menos de esto no hay ni barra de título que agarrar con el ratón.
                if (seen.Width >= 160 && seen.Height >= 32) return;
            }
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            var width = Math.Min(Math.Max(Width, MinimumSize.Width), area.Width);
            var height = Math.Min(Math.Max(Height, MinimumSize.Height), area.Height);
            Bounds = new Rectangle(area.X + Math.Max(0, (area.Width - width) / 2),
                area.Y + Math.Max(0, (area.Height - height) / 3), width, height);
            FileLog.Write("La ventana estaba fuera de la pantalla: se ha traído de vuelta.");
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Oculta la ventana en el área de notificación. Con <paramref name="silent"/> no muestra
    /// globo. Si el icono de la bandeja NO llega a aparecer, la ventana se queda visible:
    /// sin icono y sin ventana, XoPy estaría en marcha sin forma humana de abrirlo.
    /// </summary>
    private void MinimizeToTray(bool silent = false)
    {
        EnsureTrayIcon();
        Program.Log($"MinimizeToTray icono_visible={_tray.Visible}");
        if (!_tray.Visible)
        {
            FileLog.Write("No hay icono en la bandeja: la ventana se deja visible para no perder XoPy de vista.");
            EnsureWindowVisible();
            return;
        }
        // OJO: aquí NO se toca ShowInTaskbar. Cambiar esa propiedad obliga a Windows a
        // volver a crear la ventana, y con la ventana maximizada eso la devolvía a la
        // pantalla justo después de cerrarla («se cierra y se vuelve a abrir sola»). Una
        // ventana oculta ya no tiene botón en la barra de tareas, así que no hacía falta.
        Hide();
        if (silent) return;
        try
        {
            _tray.ShowBalloonTip(1500, "XoPy", "XoPy sigue abierto en el área de notificación. " +
                "Haz clic en el icono para volver.", ToolTipIcon.Info);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Reinicia la instancia en segundo plano (por si se ha quedado bloqueada): cierra esta y, tras una
    /// pausa breve, la vuelve a arrancar con su tarea programada, sin UAC.
    /// </summary>
    private void RestartBackground()
    {
        try
        {
            ProcesoSeguro.Lanzar(new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/c ping -n 3 127.0.0.1 >nul & schtasks /Run /TN " + Ipc.TaskName)
            { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        ExitApplication();
    }

    private void ExitApplication()
    {
        _exitRequested = true;
        Close();
    }

    /// <summary>Evita que al pasar de la vista reducida a la completa en maximizado se vuelva a entrar.</summary>
    private bool _leavingCompactView;
    /// <summary>Último estado de ventana visto en OnResize (para repintar al cambiarlo).</summary>
    private FormWindowState _ventanaAnterior = FormWindowState.Normal;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // El reparto de franjas (barra, cabecera, pestañas, lista y pie) se recalcula aquí
        // mismo: esperar al temporizador dejaba el pie fuera de sitio durante el arrastre.
        try { LayoutRootRows(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        // Al maximizar o restaurar, todo el contenido cambia de sitio: sin repintado completo quedaban
        // restos de la posición anterior (un «Historial» fantasma bajo la lista).
        if (WindowState != _ventanaAnterior)
        {
            _ventanaAnterior = WindowState;
            try { Invalidate(true); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // MAXIMIZAR CON LA LISTA ESCONDIDA ENSEÑA LA LISTA. Si no, la pantalla se llena de
        // un rectángulo vacío con una cabecera arriba: la vista reducida es una banda, y
        // quien maximiza está pidiendo ver el contenido.
        if (_uiReady && _compactView && WindowState == FormWindowState.Maximized && !_leavingCompactView)
        {
            // Se pasa a la vista completa EN ESTE MISMO PASO y luego se recoloca todo. Antes se
            // hacía con BeginInvoke: un instante con la banda reducida dentro de la ventana maximizada,
            // y el contenido se quedaba sin llegar al borde inferior.
            _leavingCompactView = true;
            try
            {
                ApplyCompactView(false, persist: true);
                LayoutRootRows();
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            finally { _leavingCompactView = false; }
            return;
        }
        if (WindowState != FormWindowState.Minimized || !_settings.MinimizeToTray || _exitRequested) return;
        // Hide() dentro de OnResize deja el estado de la ventana a medias (Visible=false con
        // WindowState=Minimized) y luego no vuelve al pulsar el icono. Se aplaza al bucle
        // de mensajes para que el minimizado termine antes de ocultar.
        try { BeginInvoke(new Action(() => { if (!_exitRequested && WindowState == FormWindowState.Minimized) MinimizeToTray(); })); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveWindowGeometry();
        if (_items.Count > 0) SaveQueueFile(_store.LastQueueFile, silent: true);

        // Cerrar con la X NO termina el proceso: XoPy se queda junto al reloj esperando, como
        // y basta con pulsar su icono para volver a abrirlo. Es lo que
        // pidió el usuario. Para salir de verdad: clic derecho en el icono → Salir (o el menú
        // Archivo → Salir), que es lo que pone _exitRequested a true.
        // Mientras hay una transferencia en marcha SIEMPRE se va a la bandeja, aunque el
        // ajuste esté desactivado: cerrar la ventana no puede abortar una copia a medias.
        var keepAlive = _settings.MinimizeToTray || AnyEngineRunning;
        FileLog.Write($"Cierre de la ventana: motivo={e.CloseReason}, salir_pedido={_exitRequested}, " +
                      $"bandeja={_settings.MinimizeToTray}, copiando={AnyEngineRunning}");
        if (!_exitRequested && keepAlive && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            MinimizeToTray();
            if (!_settings.TrayHintShown)
            {
                _settings.TrayHintShown = true;
                SaveSettingsFile();
                try
                {
                    _tray.ShowBalloonTip(5000, "XoPy sigue aquí",
                        "No se ha cerrado: está junto al reloj. Pulsa su icono para volver a abrirlo. " +
                        "Para salir del todo: clic derecho en el icono → Salir.", ToolTipIcon.Info);
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            return;
        }

        if (AnyEngineRunning)
        {
            var answer = XoMessage.Show(this, "Hay una transferencia en curso. ¿Detenerla y salir?", "XoPy",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) { e.Cancel = true; return; }
            foreach (var engine in _engines.Values) engine.Cancel();
        }

        // Cierre limpio: se retira la marca del gancho de teclado. Si XoPy se cuelga o lo
        // matan, la marca se queda y el próximo arranque sabe que algo fue mal.
        ClearHookGuard();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            _resizeDebounce.Stop();
            _resizeDebounce.Dispose();
            if (_wheelRouter is not null)
            {
                try { Application.RemoveMessageFilter(_wheelRouter); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                _wheelRouter = null;
            }
            if (_dropFilter is not null)
            {
                try { Application.RemoveMessageFilter(_dropFilter); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                _dropFilter = null;
            }
            _jobsBoldFont?.Dispose();
            _jobsSmallFont?.Dispose();
            _tabFontActive?.Dispose();
            _tabFontIdle?.Dispose();
            foreach (var engine in _engines.Values) engine.Cancel();
            ClearJobTrays();
            _tray.Visible = false;
            _tray.Dispose();
            _trayPauseItem?.Dispose();
            _trayMenu.Dispose();
            if (_listMenu is not null) _listMenu.Dispose();
            _percentIcon?.Dispose();
            _baseIcon?.Dispose();
            _greyTrayIcon?.Dispose();
            _pasteHook?.Dispose();
            _pasteHook = null;
            _destination?.Dispose();
            _barFont.Dispose();
            _barFontBold.Dispose();
        }
        base.Dispose(disposing);
    }
}
