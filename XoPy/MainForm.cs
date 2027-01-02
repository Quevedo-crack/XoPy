using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;

namespace XoPy;

public sealed partial class MainForm : Form
{
    /// <summary>
    /// La ventana principal, para que el enganche de fallos de <see cref="Program"/> pueda
    /// avisar sin abrir un cuadro modal (un modal deja la copia esperando).
    /// </summary>
    public static MainForm? Current { get; private set; }

    private readonly AppSettings _settings;
    private readonly SettingsStore _store = new();
    private readonly Palette _palette;
    /// <summary>
    /// Los archivos de la lista que se está viendo.
    ///
    /// ═══ POR QUÉ ESTO ES UN ATAJO Y NO UNA VARIABLE ═══
    /// Antes era una variable suelta a la que se le copiaba «_items = list.Items» cada vez
    /// que se cambiaba de lista. Y había un sitio —RefreshListSelector— donde se cambiaba
    /// la lista activa SIN pasar por ahí: si la lista activa se había quedado fuera de
    /// _lists, se hacía «_activeList = _lists[0]» y punto. A partir de ese instante XoPy
    /// quedaba partido en dos: la rejilla enseñaba los archivos de la lista VIEJA y todo lo
    /// demás (el panel TRABAJOS, los contadores, el destino, el botón Copiar) miraba la
    /// NUEVA.
    ///
    /// Eso es exactamente la captura del usuario: la lista llena de «D:\Programas» con sus
    /// 79 elementos y, al lado, «Lista de copia 1 · Preparada · Sin archivos añadidos», con
    /// la pestaña diciendo «En cola (0)» y el pie «Nada pendiente». Y es la raíz de «sigues
    /// teniendo problemas en gestionar múltiples listas... se va liando».
    ///
    /// Ahora no se puede desincronizar: no hay dos sitios donde apuntarlo, hay uno. Es el
    /// mismo arreglo que ya se le hizo a _visualOrder.
    /// </summary>
    private List<TransferItem> _items => _activeList?.Items ?? _looseItems;

    /// <summary>Red de seguridad para cuando todavía no hay ninguna lista (arranque).</summary>
    private readonly List<TransferItem> _looseItems = new();

    /// <summary>La cuenta de la última copia terminada: cuántos sí y cuántos no.</summary>
    private string _lastSummary = string.Empty;
    private readonly Dictionary<Guid, RowPlan> _rows = new();
    private readonly List<Task> _scanTasks = new();
    // UN MOTOR POR LISTA DE COPIA. Cada lista del panel TRABAJOS tiene el suyo, se crea
    // la primera vez que hace falta y se queda con ella. Esto es lo que hace que TODO lo
    // que pulses actúe sobre LA LISTA QUE ESTÁS MIRANDO: Copiar arranca esa, Pausar pausa
    // esa, Parar para esa y Saltar salta el archivo de esa, vayan dos copias a la vez o
    // vayan cinco. Antes había dos motores fijos y los botones acababan mandando siempre
    // sobre la primera copia, que es lo que el usuario describía como «no hace nada».
    private readonly Dictionary<Guid, CopyEngine> _engines = new();
    /// <summary>Motor de reserva para cuando no hay ninguna lista (nunca llega a arrancar).</summary>
    private readonly CopyEngine _idleEngine = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 300 };
    private readonly NotifyIcon _tray = new();
    private readonly ContextMenuStrip _trayMenu = new();
    private ToolStripMenuItem? _trayPauseItem;
    private readonly StartupRequest _startupRequest;
    private readonly OpenFileDialog _openFiles = new() { Multiselect = true, Title = "Añadir archivos", Filter = "Todos los archivos (*.*)|*.*" };
    private readonly FolderBrowserDialog _pickFolder = new() { Description = "Selecciona la carpeta que quieres añadir" };
    private readonly FolderBrowserDialog _pickDestination = new() { Description = "Selecciona la carpeta de destino" };
    private readonly SaveFileDialog _saveQueue = new() { Title = "Guardar la lista de copia", Filter = "Lista de copia de XoPy (*.xopyq)|*.xopyq|JSON (*.json)|*.json", FileName = "mi-lista.xopyq" };
    private readonly OpenFileDialog _loadQueue = new() { Title = "Abrir una lista de copia guardada", Filter = "Lista de copia de XoPy (*.xopyq)|*.xopyq|JSON (*.json)|*.json" };

    private TextBox _destination = null!;
    private CheckBox _verifyCheck = null!;
    /// <summary>
    /// UN SOLO BOTÓN PARA AÑADIR. Da igual que sean archivos o carpetas: se pueden elegir
    /// las dos cosas desde aquí. El hueco que deja el antiguo «Añadir archivos» lo ocupa
    /// el botón de las LISTAS DE COPIA.
    /// </summary>
    private ToolStripSplitButton _addButton = null!;
    /// <summary>Todas las listas de copia activas, para cambiar de una a otra.</summary>
    private ToolStripSplitButton _listsButton = null!;
    private ToolStripButton _copyButton = null!;
    private ToolStripButton _moveButton = null!;
    private ToolStripButton _testButton = null!;
    private ToolStripButton _pauseButton = null!;
    private ToolStripButton _skipButton = null!;
    private ToolStripButton _stopButton = null!;
    private ToolStripButton _optionsButton = null!;
    private ToolStripButton _multiThreadButton = null!;
    private Button _removeButton = null!;
    private Button _clearButton = null!;
    private Button _upButton = null!;
    private Button _downButton = null!;
    private Button _topButton = null!;
    private Button _bottomButton = null!;
    private ListView _list = null!;
    private Label _countLabel = null!;
    private Button _sortButton = null!;
    // Vista de la lista: «En cola» (lo que falta por copiar) o «Finalizados» (lo ya copiado).
    // Por defecto se ve SOLO lo pendiente, para que ordenar por tamaño no mezcle lo terminado.
    /// <summary>Pestaña de la lista que se está mirando: en cola, finalizados o errores.</summary>
    private QueueView _queueView = QueueView.Queued;
    private Button _viewQueueButton = null!;
    private Button _viewDoneButton = null!;
    private Button _viewErrorButton = null!;
    private PillLabel _hdrCopyState = null!, _hdrTargetState = null!;
    private Label _hdrCopyPath = null!, _hdrCopyInfo = null!, _hdrCopyPercent = null!;
    private Label _hdrTargetPath = null!, _hdrTargetInfo = null!, _hdrTargetPercent = null!;
    private ProgressStrip _hdrCopyBar = null!, _hdrFileBar = null!;
    private SpeedGraph _footerGraph = null!;
    private TableLayoutPanel? _footerLayout;
    private TableLayoutPanel? _statusRow;
    private TableLayoutPanel _rootLayout = null!;
    private TableLayoutPanel _transferHeader = null!;
    private ToolStripButton _compactButton = null!;
    private bool _compactView;
    /// <summary>Arranque en la bandeja: la ventana no debe mostrarse hasta que el usuario la pida.</summary>
    private bool _startHidden;
    private Rectangle _expandedBounds;
    private bool _expandedWasMaximized;
    /// <summary>
    /// Ancho que tenía la ventana justo al esconder la lista. Si al volver a mostrarla el
    /// ancho es otro, es que el usuario la ha estirado o encogido mientras tanto: ese ancho
    /// manda y no se recupera el de antes (ni se vuelve a maximizar).
    /// </summary>
    private int _compactEntryWidth;
    private Label[,] _categoryValues = new Label[4, 3];
    private ListBox _extraDestinations = null!;
    private CheckBox _optLocked = null!, _optResume = null!, _optChecksums = null!;
    private ChoiceButton _optEngine = null!;
    private NumericUpDown _optSecurePasses = null!;
    private Label _statusLabel = null!;
    private Label _summaryLabel = null!;
    private Label _speedLabel = null!;
    private Label _currentLabel = null!;
    private ProgressStrip _progress = null!;
    private ContextMenuStrip _listMenu = null!;
    private MenuStrip _menu = null!;

    private Control? _tabBar;
    private Button _tabFiles = null!;
    private Button _tabTarget = null!;
    private Button _tabOptions = null!;
    private Button _tabStatus = null!;
    private Button _tabLog = null!;
    private Panel _tabsHost = null!;
    /// <summary>Tapa la barra de desplazamiento nativa de la lista (blanca en tema oscuro).</summary>
    private Panel? _scrollCover;
    private ListHeaderTail? _headerTail;
    private Control[] _pages = Array.Empty<Control>();
    private int _tabIndex;

    private ListBox _jobsList = null!;
    private ListBox _targetList = null!;
    private Label _targetFreeLabel = null!;
    private TextBox _logBox = null!;
    private Label _stOperation = null!;
    private Label _stSpeed = null!;
    private Label _stEta = null!;
    private Label _stPercent = null!;
    private ProgressStrip _stProgress = null!;
    private ChoiceButton _optConflict = null!;
    private ChoiceButton _optError = null!;
    private ChoiceButton _optVerify = null!;
    private NumericUpDown _optParallel = null!;
    private NumericUpDown _optBuffer = null!;
    private NumericUpDown _optRetries = null!;
    private CheckBox _optVerifyAfterCopy = null!;
    private CheckBox _optPreserveTimestamps = null!;
    private CheckBox _optRecycleBin = null!;
    private CheckBox _optShowHashes = null!;

    private Icon? _baseIcon;
    private bool _trayBuilt;
    private Icon? _percentIcon;
    private bool _exitRequested;
    private bool _shown;
    /// <summary>La interfaz está construida y los controles existen (fin de OnShown).</summary>
    private volatile bool _uiReady;
    private int _trayPercent = -1;
    private TableLayoutPanel _contentGrid = null!;
    private Control _jobsPanel = null!;
    private Button? _jobsToggleButton;
    private ToolStripMenuItem? _fullPathMenuItem;
    /// <summary>El historial de listas (columna de trabajos) está a la vista.</summary>
    private bool _jobsVisible = true;
    private Button _collapseButton = null!;
    private bool _jobsCollapsed;
    /// <summary>
    /// «AL TERMINAR ESTA LISTA, VUELVE A ARRANCARLA», apuntado POR LISTA. Es lo que hace
    /// que lo añadido a una copia en marcha (o en pausa) se copie solo al acabar la tanda.
    /// Antes había un único apunte para toda la ventana: con dos o tres listas a la vez,
    /// al terminar una se relanzaba LA QUE ESTUVIERA DELANTE, que podía ser otra. De ahí
    /// los «se ha copiado algo que yo no he mandado» al manejar varias listas.
    /// </summary>
    private readonly Dictionary<Guid, OperationType> _followUps = new();

    /// <summary>Deja apuntado que esa lista tiene que volver a arrancar al terminar.</summary>
    private void SetFollowUp(TransferList? list, OperationType operation)
    {
        if (list is null) return;
        _followUps[list.Id] = operation;
    }

    /// <summary>Recoge (y borra) el apunte de esa lista.</summary>
    private OperationType? TakeFollowUp(TransferList? list)
    {
        if (list is null) return null;
        if (!_followUps.TryGetValue(list.Id, out var operation)) return null;
        _followUps.Remove(list.Id);
        return operation;
    }

    /// <summary>El apunte de la lista que se está viendo (lo usan los avisos y las pruebas).</summary>
    private OperationType? _followUpOperation
    {
        get => _activeList is not null && _followUps.TryGetValue(_activeList.Id, out var operation)
            ? operation
            : null;
        set
        {
            if (_activeList is null) return;
            if (value is { } operation) _followUps[_activeList.Id] = operation;
            else _followUps.Remove(_activeList.Id);
        }
    }
    /// <summary>
    /// ¿Al terminar una copia se archiva la lista y se empieza una nueva? Es lo normal.
    /// Solo las autopruebas que necesitan volver a pulsar Copiar sobre la MISMA lista lo
    /// apagan un rato.
    /// </summary>
    private bool _archiveWhenFinished = true;

    /// <summary>
    /// ¿Puede XoPy gobernar la ventana por su cuenta (encogerla al empezar una copia y
    /// esconderla al terminar)? Las autopruebas lo apagan: una ventana que se esconde sola
    /// en mitad de la prueba deja de responder a lo que la prueba le pide.
    /// </summary>
    private bool _windowFollowsCopies = true;
    private ShellPasteHook? _pasteHook;
    private bool _shellHookInstalled;
    private CopyEngineKind? _engineOverride;
    private bool _trayPaused;
    private bool _trayError;
    /// <summary>Cuántas copias había en marcha la última vez que se pintó el icono de la bandeja.</summary>
    private int _trayJobs;
    private DateTime _completedAt = DateTime.MinValue;
    private OperationType _lastOperation = OperationType.Copy;
    private string _lastDestination = string.Empty;

    /// <summary>
    /// Qué hizo cada lista la última vez que arrancó (copiar o mover, y a qué carpeta).
    /// Con varias copias a la vez, «la última operación» de toda la ventana no vale para
    /// nada: cada lista termina cuando le toca y el historial, la carpeta que se abre al
    /// acabar y la limpieza de un movimiento tienen que ser los SUYOS.
    /// </summary>
    private readonly Dictionary<Guid, (OperationType Operation, string Destination)> _lastRunOfList = new();
    private long _sessionBytes;
    private double _lastPercent;
    private TimeSpan _sessionElapsed;

    // ---------------------------------------------------------------- listas de copia múltiples en una misma pestaña

    private readonly List<TransferList> _lists = new();
    private TransferList? _activeList;

    public MainForm(StartupRequest request)
    {
        _startupRequest = request;
        _settings = _store.Load();
        _history = _store.LoadHistory();
        _palette = Palette.For(_settings.DarkTheme);
        XoMessage.SetDarkTheme(_settings.DarkTheme);
        Current = this;
        // Invisible hasta que OnShown ha montado la interfaz y aplicado la geometría (vista
        // reducida incluida). Sin esto, el primer fotograma salía con el tamaño guardado
        // (1200×838) y luego la ventana se encogía: el salto que señala el usuario.
        Opacity = 0;
    }

    /// <summary>
    /// Primera aparición de la ventana (ver SetVisibleCore). NUNCA sale maximizada: ni por el estado que traiga el
    /// proceso (acceso directo o STARTUPINFO) ni por uno anterior. La vista se aplica en OnShown, con la ventana invisible.
    /// </summary>
    private bool _primeraAparicion;

    /// <summary>
    /// Hace visible la ventana tras aplicar su vista y tamaño definitivos (ver SetVisibleCore).</summary>
    internal void RevelarVentana()
    {
        try { if (!IsDisposed && Opacity < 1) Opacity = 1; }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    protected override void SetVisibleCore(bool value)
    {
        var primeraVez = value && !_primeraAparicion;
        if (primeraVez)
        {
            _primeraAparicion = true;
            WindowState = FormWindowState.Normal;
            // 3.1.9: la ventana se crea INVISIBLE hasta que la vista final (compacta o completa) y su tamaño
            // están aplicados. Así el primer frame que ve el usuario ya es el definitivo: nunca aparece
            // maximizada ni a tamaño grande antes de pasar a compacta. RevelarVentana() la vuelve visible.
            try { Opacity = 0; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        base.SetVisibleCore(value);
        if (primeraVez && WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
    }

    /// <summary>
    /// Avisa de un fallo interno SIN abrir un cuadro modal: lo anota en el registro y lo
    /// enseña en la barra de estado. Un modal aquí deja la ventana sin atender y la copia
    /// en curso se queda parada esperando a que alguien pulse «Aceptar».
    /// </summary>
    public void ReportBackgroundError(Exception error)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            void Show()
            {
                try
                {
                    SetStatus("Ha fallado algo dentro de XoPy (" + error.GetType().Name + "). " +
                              "La copia sigue; el detalle está en el registro: Ayuda → Ver registro.");
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            if (InvokeRequired) BeginInvoke(new Action(Show));
            else Show();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    // ---------------------------------------------------------------- interfaz

    private void BuildUi()
    {
        SuspendLayout();
        // El título dice para qué sirve el programa.
        // Solo el nombre: la coletilla «reemplazo del copiador de Windows» la pidió fuera
        // el usuario. Mientras se copia, UpdateTitle pone aquí el porcentaje.
        Text = "XoPy";
        Icon = Icons.AppIcon();
        BackColor = _palette.Canvas;
        ForeColor = _palette.Text;
        Font = new Font("Segoe UI", 9f);
        // Ventana compacta: antes 1024x640 ocupaba media pantalla.
        MinimumSize = new Size(860, 520);
        DoubleBuffered = true;
        KeyPreview = true;
        // 3.1.5 (c): sin destino OLE en el formulario. El canal clásico (WM_DROPFILES) entrega los archivos.
        AllowDrop = false;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = _palette.Canvas,
            RowCount = 6,
            Padding = new Padding(0)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        _rootLayout = root;

        InitializeDestinationState();
        _menu = BuildMenu();
        // Barra de menús oculta por defecto: todo lo que ofrece está en la barra de iconos,
        // en el menú contextual de la lista y en Preferencias. Ocupaba una fila entera.
        _menu.Visible = _settings.ShowMenuBar;
        root.RowStyles[0].Height = _settings.ShowMenuBar ? 24 : 0;
        root.Controls.Add(_menu, 0, 0);
        root.Controls.Add(BuildToolbar(), 0, 1);
        root.Controls.Add(BuildTransferHeader(), 0, 2);
        root.Controls.Add(BuildTabBar(), 0, 3);
        root.Controls.Add(BuildContent(), 0, 4);
        root.Controls.Add(BuildFooter(), 0, 5);

        Controls.Add(root);
        MainMenuStrip = _menu;
        ResumeLayout(true);

        // Arrastrar archivos: COPIAR por defecto. MOVER solo con Mayús pulsada (y si el origen lo
        // permite). Antes el arrastre fijaba la copia siempre, sin opción.
        DragEnter += FileDragEnter;
        DragOver += FileDragOver;
        DragDrop += (_, e) => DropPaths(e);
        // Cualquier parte de la ventana acepta archivos (no solo el fondo del formulario): cada control
        // hijo, también los que aparezcan después (vista compacta, paneles), recibe el mismo arrastre.
        WireFileDropEverywhere(root);
        // Los filtros UIPI del formulario principal se aplican en OnHandleCreated (3.1.4). Aquí, dentro de
        // BuildUi, el identificador ya existía: el evento HandleCreated nunca se disparaba para el formulario.
    }

    /// <summary>
    /// Segunda pasada de la ventana cuando ya está completa (cableado del arrastre, columnas, pintado oscuro).
    /// Se llama al final de OnShown: el evento Shown del PRIMER show se dispara antes de BuildUi, así que
    /// antes esta pasada no llegaba a ejecutarse nunca en la primera aparición.
    /// </summary>
    internal void SegundaPasadaVisible()
    {
        // Segunda pasada cuando la ventana ya está completa: cubre controles creados tarde.
        WireFileDropEverywhere(this);
        LayoutRootRows();
        ResizeColumns();
        SelectTab(0);
        ApplyDarkScrollbars();
        // Último repaso: cualquier control que se haya quedado con los colores de
        // Windows (ese gris casi blanco de fábrica) se pinta con la paleta, y las
        // barras de desplazamiento nativas se oscurecen. Es lo que acaba con las
        // «barras blancas» sueltas que veía el usuario.
        Ui.PaintAll(this, _palette);
        Ui.DarkScrollbars(this, _palette);
    }

    private void ToggleCompactView() => ApplyCompactView(!_compactView, persist: true);

    // Alturas fijas de las franjas de la ventana (en píxeles de cliente).
    private const int RowMenuHeight = 24;
    private const int RowToolbarHeight = 48;
    // Cabecera: línea del archivo (24) + su barra (12) + línea del total (24) + su barra
    // (16) + 8 de relleno. Ni un píxel de más: lo que sobra se ve como franja vacía.
    private const int RowHeaderHeight = 84;
    private const int RowTabsHeight = 34;
    // Pie: línea del archivo en curso (17) + gráfico de velocidad (35) + línea de estado
    // (28) + relleno (16). La barra de progreso ya no está aquí.
    private const int RowFooterNormal = 96;
    // Pie de la vista reducida: NADA. El progreso, la velocidad y el tiempo restante están
    // en la cabecera, que siempre se ve; dejar una franja aquí era hueco desperdiciado.
    private const int RowFooterCompact = 0;
    private const int RowContentMin = 110;

    /// <summary>
    /// Cuánto hay que agrandar las medidas fijas. Todas las alturas de arriba están
    /// escritas en píxeles «al 100 %», pero las letras y los iconos los agranda Windows
    /// cuando el usuario pone el tamaño del texto al 125 % o al 150 %: sin este factor,
    /// la barra de 48 px seguía midiendo 48 con botones de 60 y el texto salía cortado
    /// («Actualiz», «Abrir el archivo de»), y la ventana reducida se quedaba corta.
    /// </summary>
    private float UiScale => DeviceDpi > 0 ? DeviceDpi / 96f : 1f;

    /// <summary>Convierte una medida «al 100 %» en píxeles reales de esta pantalla.</summary>
    private int Px(int logical) => (int)Math.Round(logical * UiScale);

    /// <summary>
    /// Reparte el alto de la ventana a mano. Hacía falta: con la fila del contenido en
    /// «porcentaje», TableLayoutPanel le daba el alto que PEDÍA la pestaña más grande
    /// (la de Estado) y se lo quitaba a las demás franjas — por eso desaparecía la barra de
    /// pestañas y el pie salía cortado por la mitad. Aquí se calcula y se fija.
    /// </summary>
    private void LayoutRootRows()
    {
        if (_rootLayout is null || _rootLayout.RowStyles.Count < 6) return;

        var menu = _settings.ShowMenuBar ? Px(RowMenuHeight) : 0;
        var tabs = _compactView ? 0 : Px(RowTabsHeight);
        var footer = _compactView ? RowFooterCompact : Px(RowFooterNormal);
        var available = _rootLayout.ClientSize.Height;
        if (available <= 0) available = ClientSize.Height;
        var content = available - menu - Px(RowToolbarHeight) - Px(RowHeaderHeight) - tabs - footer;
        if (content < Px(RowContentMin)) content = Px(RowContentMin);
        // LISTA OCULTA: la franja del contenido se va a cero de verdad. Antes la vista
        // reducida seguía reservando sitio para la lista, así que el botón decía «Ocultar»
        // y la lista no se iba a ninguna parte.
        if (_compactView) content = 0;

        var changed = false;
        void Set(int index, float height)
        {
            var style = _rootLayout.RowStyles[index];
            if (style.SizeType == SizeType.Absolute && Math.Abs(style.Height - height) < 0.5f) return;
            style.SizeType = SizeType.Absolute;
            style.Height = height;
            changed = true;
        }

        _rootLayout.SuspendLayout();
        Set(0, menu);
        Set(1, Px(RowToolbarHeight));
        Set(2, Px(RowHeaderHeight));
        Set(3, tabs);
        Set(4, content);
        Set(5, footer);
        // Solo se vuelve a repartir si de verdad ha cambiado algo: esto se llama en cada
        // repaso del temporizador de tamaño y un PerformLayout por tick parpadea.
        _rootLayout.ResumeLayout(changed);
    }

    private const int WmSysCommand = 0x0112;
    private const int ScMaximize = 0xF030;

    /// <summary>
    /// Botón de maximizar de Windows (WM_SYSCOMMAND/SC_MAXIMIZE). En vista completa se quita antes
    /// cualquier tope de tamaño que hubiera quedado de la banda, y si Windows no deja la ventana
    /// maximizada se maximiza aquí. En vista reducida el mensaje se ignora.
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        // 3.1.5 (b): WM_DROPFILES llegado directamente a la ventana (el filtro de mensajes lo intercepta antes si es posteado).
        if (m.Msg == ArrastreClasico.WM_DROPFILES)
        {
            RecibirArrastreClasico(m.WParam);
            return;
        }
        if (m.Msg == WmSysCommand && (m.WParam.ToInt64() & 0xFFF0) == ScMaximize)
        {
            if (_compactView) return;
            if (MaximumSize != Size.Empty) MaximumSize = Size.Empty;
            base.WndProc(ref m);
            if (!_compactView && WindowState != FormWindowState.Maximized)
            {
                try { WindowState = FormWindowState.Maximized; }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>
    /// Hace un cambio de tamaño/vista SIN que el usuario vea el paso intermedio. Si la ventana está a la vista,
    /// se vuelve transparente, se hace el cambio, se repinta del todo y solo entonces se restaura la opacidad.
    /// Sin esto, al empezar una copia desde la vista ampliada se veía un instante el tamaño grande y luego la banda
    /// (captura del usuario: «primero el último tamaño y después el de la copia»).
    /// </summary>
    private void SinParpadeo(Action cambio)
    {
        var opacidadPrevia = Opacity;
        var ocultar = !IsDisposed && IsHandleCreated && Visible && opacidadPrevia > 0.01;
        if (!ocultar) { cambio(); return; }
        try
        {
            Opacity = 0;
            cambio();
            PerformLayout();
            Update();
        }
        finally
        {
            try { Opacity = opacidadPrevia; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
    }

    private void ApplyCompactView(bool compact, bool persist, Rectangle? bandaFinal = null)
    {
        SinParpadeo(() => ApplyCompactViewCore(compact, persist, bandaFinal));
    }

    private void ApplyCompactViewCore(bool compact, bool persist, Rectangle? bandaFinal)
    {
        // 3.2.3: al PASAR de la vista completa a la reducida se guarda SIEMPRE el tamaño que tenía ese
        // momento. Antes solo se guardaba si el valor estaba vacío: con un tamaño viejo, volver a la vista
        // completa devolvía un tamaño que el usuario ya no tenía (captura 167).
        if (compact && !_compactView && _uiReady && WindowState != FormWindowState.Minimized)
        {
            _expandedWasMaximized = WindowState == FormWindowState.Maximized;
            _expandedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        }
        _compactView = compact;
        if (_rootLayout is not null)
        {
            _rootLayout.SuspendLayout();
            // En reducido se ocultan las pestañas (solo la lista y el progreso);
            // la lista SÍ queda a la vista, que es donde va la barra de cada archivo.
            if (_tabBar is not null) _tabBar.Visible = !compact;
            // En reducido el historial de listas se repliega y la lista ocupa todo el ancho.
            // Antes esto peleaba con SetJobsVisible: la vista reducida ponía la columna a 0 y
            // el ajuste guardado la devolvía a 228 justo después, así que al abrir salía media
            // ventana reducida (sin pestañas) y media completa (con el panel TRABAJOS).
            ApplyJobsLayout();
            // VISTA REDUCIDA: el pie se queda SOLO con la barra de progreso y la línea de
            // estado. El gráfico de velocidad y la línea «quedan N archivos» repiten lo que
            // ya dice la cabecera (porcentaje, velocidad y tiempo restante) y era otra de las
            // cosas repetidas que señaló el usuario.
            if (_footerLayout is not null && _footerLayout.RowStyles.Count >= 4)
            {
                _footerLayout.RowStyles[0].Height = compact ? 0 : Px(17);
                _footerLayout.RowStyles[1].Height = compact ? 0 : Px(35);
                _footerLayout.RowStyles[2].Height = 0;
                // En reducido la línea de estado se va del todo: «Transferencia en pausa» ya
                // se ve en el botón (que pasa a decir «Reanudar») y en la cabecera, y esa
                // franja era el hueco desperdiciado de la ventana pequeña.
                _footerLayout.RowStyles[3].Height = compact ? 0 : Px(28);
                if (_footerLayout.Parent is not null) _footerLayout.Visible = !compact;
                if (_currentLabel is not null) _currentLabel.Visible = !compact;
                if (_footerGraph is not null) _footerGraph.Visible = !compact;
                if (_statusRow is not null) _statusRow.Visible = !compact;
                // La velocidad y el tiempo restante salen ya en la segunda línea de la
                // cabecera: en reducido se ocultan aquí para no decirlo dos veces.
                if (_speedLabel is not null) _speedLabel.Visible = !compact;
            }
            if (_transferHeader is not null && _transferHeader.RowStyles.Count >= 4)
            {
                // Las dos líneas con sus dos barras se ven igual en reducido: en ese modo
                // son lo único que queda, así que tienen que estar completas. El orden es
                // el de BuildTransferHeader: Total + su barra, y debajo el archivo con la
                // suya (si estos altos no coinciden con los de allí, una de las dos barras
                // se queda a medio pintar).
                _transferHeader.RowStyles[0].Height = Px(24);
                _transferHeader.RowStyles[1].Height = Px(14);
                _transferHeader.RowStyles[2].Height = Px(24);
                _transferHeader.RowStyles[3].Height = Px(14);
            }
            if (compact && _tabIndex != 0) SelectTab(0);
            // La lista (con sus pestañas y el panel de trabajos) se esconde ENTERA, y con
            // ella la propia lista: la barra de desplazamiento de un ListView es una
            // ventana de Windows que se queda pintada si solo se encoge su contenedor, y
            // eso es la «franja blanca» que quedaba debajo al ocultar la lista.
            if (_contentGrid is not null) _contentGrid.Visible = !compact;
            if (_tabsHost is not null) _tabsHost.Visible = !compact;
            if (_list is not null) _list.Visible = !compact;
            // Mientras la lista está escondida no se repasa (sería trabajo invisible): al
            // volver a enseñarla hay que ponerla al día de una vez.
            if (!compact && _uiReady) { try { SyncRows(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); } }
            if (!compact && _scrollPendiente >= 0 && _list is not null && _list.Items.Count > 0)
            {
                var pendiente = _scrollPendiente;
                _scrollPendiente = -1;
                try { ScrollToRow(pendiente); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            UpdateToolbarForCompact(compact);
            if (_compactButton is not null)
            {
                // CON TEXTO y con el fondo encendido cuando la lista está escondida: este
                // botón es el ÚNICO camino de vuelta y tiene que cantar. Esconder algo sin
                // dejar a la vista cómo recuperarlo ya dejó al usuario atrapado una vez.
                _compactButton.Image = Icons.Glyph(compact ? Icons.ChevronRight : Icons.ChevronDown,
                    compact ? Color.White : _palette.Text, 18);
                _compactButton.Text = compact ? "Mostrar lista" : "Ocultar lista";
                _compactButton.BackColor = compact ? _palette.Accent : _palette.Surface;
                _compactButton.ForeColor = compact ? Color.White : _palette.Text;
                _compactButton.Font = compact ? _barFontBold : _barFont;
                _compactButton.ToolTipText = compact
                    ? "Volver a mostrar la lista de archivos"
                    : "Ocultar la lista de archivos y dejar solo los controles y el progreso";
                _compactButton.AccessibleName = _compactButton.ToolTipText;
            }
            _rootLayout.ResumeLayout(true);
            LayoutRootRows();
        }

        // EL TAMAÑO DE ANTES SE APUNTA SIEMPRE, aunque el cambio no sea definitivo: al
        // pegar con Ctrl+V la ventana se recoge sin «persist», y sin esto, al volver a
        // enseñar la lista, XoPy no sabía a qué tamaño devolverla.

        // La ventana NUNCA se ajusta sola: se recortaba. Es redimensionable
        // a mano en los dos modos y el tamaño mínimo se calcula para que quepa todo lo visible.
        AutoSize = false;
        // Con la lista oculta solo quedan la barra y la cabecera: el mínimo es ese alto
        // exacto, para que no quede ni un dedo de ventana vacía por debajo.
        // El mínimo nunca baja de lo que pide la barra de botones: si no, al cambiar de
        // vista «Detener» volvía a esconderse en el desplegable.
        var barraMinima = Math.Max(compact ? 560 : 820, ToolbarWidthNeeded());
        // En la vista reducida el ancho mínimo es SIEMPRE el que pide la barra de botones
        // (todos visibles). Antes había 560 fijos en varios sitios y la ventana se podía
        // encoger hasta ocultar botones.
        var minCompactWidth = CompactMinimumWidth();

        // ═══ CON LA VENTANA MAXIMIZADA, LO PRIMERO ES DEJAR DE ESTARLO ═══
        // Una ventana maximizada NO HACE CASO a Bounds, ni a MinimumSize, ni a
        // MaximumSize: Windows guarda esos cambios para «cuando se restaure» y la ventana
        // se queda exactamente igual. Por eso «Ocultar lista» parecía no hacer nada con la
        // ventana a pantalla completa. Ahora se sale de maximizado ANTES de poner ningún
        // tope, y después ya se coloca la banda.
        var veniaMaximizada = compact && WindowState == FormWindowState.Maximized;
        Rectangle bandaDesdeMaximizada = Rectangle.Empty;
        if (veniaMaximizada)
        {
            var pantalla = Screen.FromControl(this).WorkingArea;
            var ancho = Math.Clamp(Width, minCompactWidth, Math.Max(minCompactWidth, pantalla.Width));
            bandaDesdeMaximizada = new Rectangle(
                pantalla.X + Math.Max(0, (pantalla.Width - ancho) / 2), pantalla.Y, ancho, CompactWindowHeight());
            // 3.1.7: quien ya conoce la banda final (la copia, con el ancho mínimo) la pasa aquí para que
            // Windows la coloque de una vez, sin pasar por el ancho de la pantalla.
            if (bandaFinal is { } fija) bandaDesdeMaximizada = fija;
            // Sin topes puestos: con un MaximumSize ya aplicado, salir de maximizado deja
            // la ventana en un rectángulo cualquiera y después no hay quien la recoloque.
            if (MaximumSize != Size.Empty) MaximumSize = Size.Empty;
            // El mínimo también baja al ancho compacto: si se queda el de la vista completa (820), Windows
            // no deja colocar la banda con su ancho y la ventana se ve más ancha antes de encoger.
            MinimumSize = new Size(Math.Min(MinimumSize.Width, minCompactWidth), Math.Min(MinimumSize.Height, 200));
            // 3.1.7: estado normal Y rectángulo de la banda en UNA sola llamada. Con WindowState = Normal
            // primero, Windows mostraba un instante el tamaño grande antes de encoger la ventana.
            VentanaNativa.PasarANormalEn(Handle, bandaDesdeMaximizada);
            // WinForms guarda su propio estado: se sincroniza (si ya es normal, no hace nada).
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        }

        MinimumSize = compact ? new Size(barraMinima, CompactWindowHeight()) : new Size(barraMinima, 560);
        // …Y EL MÁXIMO, EL MISMO. La vista reducida es una banda: si se puede estirar hacia
        // abajo, debajo de la cabecera queda un rectángulo negro enorme con nada dentro
        // (lo que el usuario fotografió). Se bloquea el alto —el ancho se sigue pudiendo
        // cambiar—. El botón de maximizar SE QUEDA (2.8.5): quitarlo dejaba sin el botón de
        // siempre; si se maximiza desde la vista reducida, OnResize pasa a la vista completa.
        if (compact)
        {
            MaximumSize = CompactMaximum();
        }
        else if (MaximumSize != Size.Empty)
        {
            // Si venía maximizada con el tope de la banda, Windows guarda el cambio del tope y NO
            // reajusta la ventana: se quedaba con la altura de la banda y no llenaba la pantalla.
            // Por eso se sale de maximizado, se quita el tope y se vuelve a maximizar.
            var estabaMaximizada = WindowState == FormWindowState.Maximized;
            if (estabaMaximizada) WindowState = FormWindowState.Normal;
            MaximumSize = Size.Empty;
            if (estabaMaximizada) WindowState = FormWindowState.Maximized;
        }
        // Botón de maximizar de la ventana: APAGADO en la vista reducida (la banda no se maximiza) y
        // ENCENDIDO en la vista completa.
        MaximizeBox = !compact;

        // Ya en ventana normal y con los topes puestos: la banda se coloca donde estaba la
        // ventana grande. Esto se hace SIEMPRE que se venía de maximizado, se guarde el
        // cambio o no (al pegar con Ctrl+V la vista se recoge sin «persist» y antes se
        // quedaba una ventana a pantalla completa con un hueco negro enorme debajo).
        if (veniaMaximizada)
        {
            try { Bounds = ClampToWorkArea(bandaDesdeMaximizada); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        // 3.2.3: la vista completa recupera su tamaño en cualquier caso (persist o copia), con el ancho que
        // el usuario haya dejado en la banda si lo cambió. Luego se reparten las franjas y las columnas.
        if (!compact) RestoreExpandedGeometry();
        if (persist)
        {
            // LA VENTANA NO SE MUEVE DE SITIO. Solo cambia de alto, y crece o encoge hacia
            // abajo desde la esquina en la que está: antes se recolocaba sola por la
            // pantalla cada vez que se mostraba o se escondía la lista.
            if (compact)
            {
                // De maximizada ya se ha salido arriba (y la banda está colocada): aquí
                // solo queda el caso normal. Si por lo que sea Windows la hubiera dejado
                // maximizada, se insiste.
                if (WindowState == FormWindowState.Maximized)
                {
                    var screen = Screen.FromControl(this).WorkingArea;
                    var wide = Math.Clamp(Width, minCompactWidth, Math.Max(minCompactWidth, screen.Width));
                    var band = new Rectangle(screen.X + Math.Max(0, (screen.Width - wide) / 2),
                        screen.Y, wide, CompactWindowHeight());
                    MaximumSize = Size.Empty;
                    MinimumSize = new Size(minCompactWidth, 200);
                    WindowState = FormWindowState.Normal;
                    MinimumSize = new Size(minCompactWidth, CompactWindowHeight());
                    MaximumSize = CompactMaximum();
                    Bounds = ClampToWorkArea(band);
                }
                else if (WindowState == FormWindowState.Normal)
                {
                    // La altura es EXACTAMENTE la de lo que se sigue viendo (menú, barra y
                    // cabecera de progreso). Ni un píxel más: el alto mínimo de 300 que
                    // había antes dejaba una franja negra vacía debajo de todo, que es el
                    // hueco que el usuario señala una y otra vez en la ventana reducida.
                    var height = CompactWindowHeight();
                    // El mínimo se ajusta ANTES de mover la ventana: si no, Math.Max con el
                    // mínimo anterior volvía a estirarla y reaparecía el hueco.
                    MinimumSize = new Size(minCompactWidth, height);
                    MaximumSize = CompactMaximum();
                    // Una sola asignación de Bounds: cambiar Height y Width por separado
                    // provocaba dos recolocaciones y el típico salto de la ventana.
                    Bounds = ClampToWorkArea(new Rectangle(Left, Top, Math.Max(Width, minCompactWidth), height));
                }
                // Se apunta con qué ancho queda la banda: si el usuario la cambia, al
                // volver a la vista completa mandará el ancho nuevo.
                _compactEntryWidth = Width;
            }
            else
            {
                _settings.ExpandedWidth = Width;
            }
            _settings.CompactView = compact;
            _settings.ShowList = !compact;
            SaveSettingsFile();
            // Último repaso: pase lo que pase, la ventana TIENE que seguir viéndose.
            RescueOffScreen();
            SetStatus(compact
                ? "Lista oculta. Pulsa «Mostrar lista» en la barra para recuperarla."
                : "Lista visible.");
        }

        // 3.2.6: REPINTADO AL FINAL. Antes se repintaba a mitad de camino, con la ventana aún maximizada o con
        // el tamaño viejo; ahora el tamaño, los límites y la posición ya son los definitivos.
        // (Sin Visible no se repinta: no hay nada que pintar y Update() en una ventana oculta no aporta nada.)
        if (Visible && IsHandleCreated)
        {
            try { _rootLayout?.Invalidate(true); Invalidate(true); Update(); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
    }

    /// <summary>
    /// Vuelve al tamaño de la vista completa. La decisión (ancho, alto y si estaba maximizada) está en
    /// GeometriaVentana.VistaCompletaAlVolver, que se prueba en XoPy.Tests.
    /// </summary>
    private void RestoreExpandedGeometry()
    {
        var entrada = _compactEntryWidth;
        _compactEntryWidth = 0;
        if (_expandedWasMaximized && (entrada <= 0 || Math.Abs(Width - entrada) <= 2))
        {
            if (WindowState != FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
        }
        else if (WindowState == FormWindowState.Normal)
        {
            var destino = GeometriaVentana.VistaCompletaAlVolver(
                Width, Height, entrada, _expandedBounds.Width, _expandedBounds.Height,
                MinimumSize.Width, MinimumSize.Height);
            Bounds = ClampToWorkArea(new Rectangle(Left, Top, destino.Width, destino.Height));
        }
        _expandedBounds = Rectangle.Empty;
        _expandedWasMaximized = false;
        // Con el tamaño ya puesto, las franjas y las columnas se recalculan: antes quedaban con las
        // medidas de la banda (captura 167: columnas cortadas y pie fuera de sitio).
        try
        {
            PerformLayout();
            LayoutRootRows();
            if (_uiReady && _list is not null) ResizeColumns();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>
    /// Tamaño MÁXIMO de la vista reducida: alto el de la banda y ancho «el que quieras».
    /// OJO CON EL CERO: en WinForms un MaximumSize con ancho 0 NO significa «sin límite»
    /// —eso solo vale cuando los dos valores son cero—, sino un ancho máximo de cero, y
    /// Windows dejaba la ventana en los 136 px que mide un marco con sus botones. Por eso
    /// aquí se pone un ancho enorme en vez de un cero.
    /// </summary>
    private Size CompactMaximum()
    {
        var wide = 4096;
        try { wide = Math.Max(wide, SystemInformation.VirtualScreen.Width * 2); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return new Size(wide, CompactWindowHeight());
    }

    /// <summary>
    /// Mete un rectángulo DENTRO de la pantalla en la que cae. Es la red de seguridad que
    /// impide que la ventana acabe fuera del escritorio (y, por tanto, imposible de
    /// recuperar): pasaba al esconder la lista con la ventana maximizada.
    /// </summary>
    private static Rectangle ClampToWorkArea(Rectangle bounds)
    {
        try
        {
            var area = Screen.FromRectangle(bounds).WorkingArea;
            var width = Math.Min(bounds.Width, area.Width);
            var height = Math.Min(bounds.Height, area.Height);
            var x = Math.Clamp(bounds.X, area.Left, Math.Max(area.Left, area.Right - width));
            var y = Math.Clamp(bounds.Y, area.Top, Math.Max(area.Top, area.Bottom - height));
            return new Rectangle(x, y, Math.Max(200, width), Math.Max(80, height));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return bounds; }
    }

    /// <summary>
    /// Alto EXACTO de la ventana reducida: lo que miden las franjas que se siguen viendo
    /// más el marco y la barra de título. Sin huecos.
    /// </summary>
    private int CompactWindowHeight()
    {
        var client = (_settings.ShowMenuBar ? Px(RowMenuHeight) : 0) + Px(RowToolbarHeight) + Px(RowHeaderHeight) + 4;
        return client + (Height - ClientSize.Height is var chrome && chrome > 0 && chrome < 120
            ? chrome
            : SystemInformation.FrameBorderSize.Height * 2 + SystemInformation.CaptionHeight);
    }

    /// <summary>Muestra u oculta la barra de menús superior y devuelve el alto a la lista.</summary>
    private void ApplyMenuBarSetting()
    {
        if (_menu is null || _rootLayout is null) return;
        _menu.Visible = _settings.ShowMenuBar;
        LayoutRootRows();
    }

    private void UpdateToolbarForCompact(bool compact)
    {
        // La vista reducida mantiene las acciones principales y los
        // controles de la transferencia (pausar, saltar y detener) siempre visibles.
        foreach (ToolStripItem button in new ToolStripItem[] { _addButton, _listsButton, _copyButton, _moveButton, _testButton })
        {
            if (button is not null) button.Visible = true;
        }
        _pauseButton.Visible = true;
        _skipButton.Visible = true;
        _stopButton.Visible = true;
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(6, 2, 0, 2),
            AutoSize = false,
            Height = 26
        };
        Ui.StyleMenu(menu, _palette);

        var file = new ToolStripMenuItem("Archivo");
        file.DropDownItems.Add(MenuItem("Añadir archivos o carpetas…", (_, _) => AddItems(), Keys.Control | Keys.O));
        file.DropDownItems.Add(MenuItem("Añadir una carpeta (cuadro de Windows)…", (_, _) => AddFolder(), Keys.Control | Keys.Shift | Keys.O));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(MenuItem("Guardar esta lista de copia…", (_, _) => SaveQueueFile(), Keys.Control | Keys.S));
        file.DropDownItems.Add(MenuItem("Abrir una lista guardada…", (_, _) => _ = LoadListFileAsync()));
        file.DropDownItems.Add(MenuItem("Abrir la última cola y reanudar", (_, _) => ResumeLastQueue()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(MenuItem("Exportar informe HTML…", (_, _) => ExportReportHtml()));
        file.DropDownItems.Add(MenuItem("Exportar informe CSV…", (_, _) => ExportReportCsv()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(MenuItem("Salir", (_, _) => ExitApplication()));

        var transfer = new ToolStripMenuItem("Transferencia");
        transfer.DropDownItems.Add(MenuItem("Copiar", (_, _) => StartTransfer(OperationType.Copy), Keys.F5));
        transfer.DropDownItems.Add(MenuItem("Mover", (_, _) => StartTransfer(OperationType.Move), Keys.Control | Keys.F5));
        transfer.DropDownItems.Add(MenuItem("Verificar", (_, _) => StartTransfer(OperationType.Test), Keys.F6));
        // COPIAR A LA VEZ, EN ESTA MISMA VENTANA: la lista que se está viendo arranca en
        // paralelo con la que ya iba. No se abre ninguna ventana más.
        transfer.DropDownItems.Add(MenuItem("Copiar a la vez que la copia en marcha",
            (_, _) => StartSideBySide(OperationType.Copy), Keys.Shift | Keys.F5));
        transfer.DropDownItems.Add(new ToolStripSeparator());
        transfer.DropDownItems.Add(MenuItem("Pausar / reanudar", (_, _) => TogglePause()));
        transfer.DropDownItems.Add(MenuItem("Saltar el archivo actual", (_, _) => SkipCurrent()));
        transfer.DropDownItems.Add(MenuItem("Detener", (_, _) => StopTransfer()));

        var queue = new ToolStripMenuItem("Cola");
        queue.DropDownItems.Add(MenuItem("Subir el elemento  (Alt+↑)", (_, _) => MoveSelected(-1)));
        queue.DropDownItems.Add(MenuItem("Bajar el elemento  (Alt+↓)", (_, _) => MoveSelected(1)));
        queue.DropDownItems.Add(MenuItem("Llevar al principio  (Alt+Inicio)", (_, _) => MoveSelectedToEdge(top: true)));
        queue.DropDownItems.Add(MenuItem("Llevar al final  (Alt+Fin)", (_, _) => MoveSelectedToEdge(top: false)));
        queue.DropDownItems.Add(new ToolStripSeparator());
        // UN SOLO sitio donde se escriben las opciones de ordenar (ver FillSortItems): el
        // menú Cola y el botón «Ordenar» de la lista enseñaban dos listas distintas, con
        // entradas repetidas y casi iguales entre sí.
        var sortMenu = SubMenu("Ordenar");
        FillSortItems(sortMenu.DropDownItems);
        queue.DropDownItems.Add(sortMenu);

        var viewMenu = SubMenu("Ver lista");
        viewMenu.DropDownItems.Add(MenuItem("Expandir todo", (_, _) => ExpandAll(true)));
        viewMenu.DropDownItems.Add(MenuItem("Contraer todo", (_, _) => ExpandAll(false)));
        viewMenu.DropDownItems.Add(new ToolStripSeparator());
        viewMenu.DropDownItems.Add(MenuItem("Ocultar o mostrar la lista de archivos (F9)", (_, _) => ToggleCompactView(), Keys.F9));
        viewMenu.DropDownItems.Add(MenuItem("Mostrar la ruta completa de cada archivo", (_, _) => ToggleFullPath()));
        // Antes había dos entradas («historial de listas» y «columna de trabajos») que
        // llamaban a lo mismo con nombres distintos. Una sola, con atajo.
        viewMenu.DropDownItems.Add(MenuItem("Ocultar o mostrar la columna de listas (F8)", (_, _) => ToggleJobsPanel(), Keys.F8));
        queue.DropDownItems.Add(viewMenu);
        queue.DropDownItems.Add(new ToolStripSeparator());
        queue.DropDownItems.Add(MenuItem("Quitar seleccionados", (_, _) => RemoveSelected()));
        queue.DropDownItems.Add(MenuItem("Limpiar la lista", (_, _) => ClearList()));

        var tools = new ToolStripMenuItem("Herramientas");
        tools.DropDownItems.Add(MenuItem("Preferencias…", (_, _) => ShowOptions()));
        tools.DropDownItems.Add(MenuItem("Integración con el Explorador…", (_, _) => ShowExplorerIntegration()));
        tools.DropDownItems.Add(MenuItem("Abrir el registro de transferencias", (_, _) => OpenLogFile()));
        tools.DropDownItems.Add(MenuItem("Guardar informe para enviar…", (_, _) => ExportDiagnosticReport()));
        // La protección contra ransomware de Windows («Acceso controlado a carpetas») es la
        // causa del «Acceso denegado (error 5)» al copiar al Escritorio o a Documentos.
        tools.DropDownItems.Add(MenuItem("Permitir XoPy en el acceso controlado a carpetas…", (_, _) => AllowControlledFolderAccess()));
        // El Explorador guarda en memoria la DLL del menú: tras actualizar XoPy sigue
        // enseñando el texto de la versión anterior hasta que se reinicia.
        tools.DropDownItems.Add(MenuItem("Refrescar el menú del Explorador…", (_, _) => RepairExplorerMenu()));
        tools.DropDownItems.Add(new ToolStripSeparator());
        tools.DropDownItems.Add(MenuItem("Historial de transferencias…", (_, _) => ShowHistory()));

        var help = new ToolStripMenuItem("Ayuda");
        help.DropDownItems.Add(MenuItem("Acerca de XoPy", (_, _) => ShowAbout()));

        menu.Items.AddRange(new ToolStripItem[] { file, transfer, queue, tools, help });
        return menu;
    }

    private static ToolStripMenuItem SubMenu(string text) => new(text);

    private static ToolStripMenuItem MenuItem(string text, EventHandler handler, Keys shortcut = Keys.None)
    {
        var item = new ToolStripMenuItem(text, null, handler);
        if (shortcut != Keys.None) item.ShortcutKeys = shortcut;
        return item;
    }

    private Control BuildToolbar()
    {
        // Relleno de 6 arriba y abajo: con 8, los botones de 36 px pedían 52 y la franja mide
        // 48, así que Windows les recortaba la base (se veía media fila de iconos).
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            BackColor = _palette.Surface,
            Padding = new Padding(10, 6, 10, 6),
            RowCount = 1
        };
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        // Izquierda: las acciones, que se recogen en el desplegable « » si la ventana se
        // estrecha. Derecha: los botones de ESTADO (multihilo y ocultar lista) en una
        // columna que se mide sola, así que NUNCA se recogen. Esto importa: el botón de
        // «Mostrar lista» es el camino de vuelta y no puede esconderse en un menú.
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // Acciones de la lista con icono (el texto va en el tooltip): así caben todas en una
        // sola fila. Con texto completo no cabían y, sin desplegable, desaparecían.
        // AÑADIR: un botón para las dos cosas. Al pulsarlo se abre el buscador de archivos,
        // que admite TAMBIÉN carpetas (se pueden escribir o pegar en el nombre), y en la
        // flechita están «Carpetas…» y «Pegar lo copiado». Antes eran dos botones y el
        // usuario pidió quitar uno para dejar sitio al de las listas.
        _addButton = BarDropDown("Añadir", Icons.Add,
            "Añadir a esta lista: archivos, carpetas o las dos cosas a la vez (Ctrl+O)");
        _addButton.ButtonClick += (_, _) => AddItems();
        _addButton.DropDownOpening += (_, _) => FillAddMenu(_addButton.DropDownItems);
        // LISTAS DE COPIA: todas las que hay, con su estado, para saltar de una a otra sin
        // buscar el panel de trabajos. Es el botón que ocupa el hueco de «Añadir archivos».
        _listsButton = BarDropDown("Listas", Icons.Lists, "Listas de copia: ver todas y cambiar de una a otra");
        _listsButton.ButtonClick += (_, _) => _listsButton.ShowDropDown();
        _listsButton.DropDownOpening += (_, _) => FillListsMenu(_listsButton.DropDownItems);
        // ═══ LOS TRES BOTONES DE LA TRANSFERENCIA: SOLO EL ICONO ═══
        // En la 2.7.7 se les puso el nombre escrito porque el usuario preguntó para qué
        // servían. Visto el resultado prefiere los iconos de antes, así que vuelven a ser
        // solo icono: lo que hacen se explica en el globo del ratón, con todas las letras.
        _copyButton = BarButton("Copiar", Icons.Copy, (_, _) => StartTransfer(OperationType.Copy), true, iconOnly: true);
        _moveButton = BarButton("Mover", Icons.Move, (_, _) => StartTransfer(OperationType.Move), iconOnly: true);
        _testButton = BarButton("Verificar", Icons.Verify, (_, _) => StartTransfer(OperationType.Test), iconOnly: true);
        _pauseButton = BarButton("Pausar", Icons.Pause, (_, _) => TogglePause());
        _skipButton = BarButton("Saltar", Icons.ChevronRight, (_, _) => SkipCurrent());
        _stopButton = BarButton("Detener", Icons.Stop, (_, _) => StopTransfer());
        // Un solo botón que activa o desactiva el multihilo (el NÚMERO de hilos se ajusta
        // en Preferencias). CON TEXTO: en modo solo icono no había forma de saber si estaba
        // activado sin acertar con el color del rayo, que es justo lo que el usuario pedía
        // ver de un vistazo. El estado se nota tres veces: texto, color de fondo y rayo.
        _multiThreadButton = BarButton(MultiThreadLabel(), Icons.Lightning,
            (_, _) => ToggleMultiThread());
        _multiThreadButton.AutoSize = false;
        // REVISIÓN 3.1.2 (P2-9): clic derecho en el rayo → Automático / Encendido / Apagado. Antes, tras
        // elegir a mano, la única vuelta a «Decidir solo» era Preferencias.
        WireMultiThreadClicks();
        // Lo justo para el rayo y dos cifras, ni un pixel más: el usuario lo ha pedido dos
        // veces. El rayo mide 18 px, los números van a 8,75 pt («16» ocupa 16 px) y el
        // relleno del botón es de 8+8… que es lo que lo hinchaba. Aquí se pinta con el
        // relleno recortado a la mitad y se mide con la letra de verdad.
        _multiThreadButton.Padding = new Padding(2, 0, 2, 0);
        _multiThreadButton.Size = new Size(MultiThreadButtonWidthFor(_barFontBold, "A88", "16", "NO"), 36);
        _multiThreadButton.ToolTipText = MultiThreadTooltip();

        // «Verificar» y el resto de opciones viven en Preferencias: aquí solo lo esencial.
        // El botón de ocultar la lista TAMBIÉN lleva texto: es el único camino de vuelta
        // cuando la lista está escondida y tiene que verse desde el otro lado de la sala.
        _compactButton = BarButton("Ocultar lista", Icons.ChevronDown, (_, _) => ToggleCompactView());
        _compactButton.AutoSize = false;
        _compactButton.Size = new Size(BarLabelWidth(ListToggleButtonWidth, "Ocultar lista", "Mostrar lista"), 36);
        _compactButton.Margin = new Padding(2, 0, 4, 0);
        _compactButton.ToolTipText = "Ocultar la lista de archivos y dejar solo los controles y el progreso";
        // Único acceso a Preferencias (el menú «⋯» tenía la misma opción y sobraba).
        _optionsButton = BarButton("Opciones", Icons.Settings, (_, _) => ShowOptions(), false, true);
        _optionsButton.ToolTipText = "Preferencias…";
        _optionsButton.Margin = new Padding(6, 0, 4, 0);
        // El selector de listas y los botones de «nueva / borrar lista» ya NO viven en esta
        // barra: estaban creados pero nunca se añadían, así que no se veían. Todo lo de las
        // listas de copia está ahora en el panel TRABAJOS, que es donde se distinguen por
        // color el estado de cada una.
        var left = _leftBar = new ToolStrip
        {
            Dock = DockStyle.Fill,
            GripStyle = ToolStripGripStyle.Hidden,
            // Con desplegable como red de seguridad: si un botón no cabe (ventana muy
            // estrecha), se recoge en «» en lugar de desaparecer sin más. Con el reparto
            // actual (izquierda con iconos, transferencia a la derecha) caben todos.
            LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow,
            CanOverflow = true,
            AutoSize = false,
            BackColor = _palette.Surface,
            Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
            Renderer = new DarkMenuRenderer(_palette),
            Padding = new Padding(0)
        };
        left.Items.AddRange(new ToolStripItem[]
        {
            _addButton, _listsButton, _copyButton, _moveButton, _testButton
        });

        // Los controles de la transferencia siguen con las acciones: si no caben, se
        // recogen en el desplegable, pero mientras haya sitio van en su orden natural.
        left.Items.AddRange(new ToolStripItem[]
        {
            new ToolStripSeparator(),
            _pauseButton, _skipButton, _stopButton
        });

        // Barra derecha: siempre visible, nunca se recoge.
        var right = _rightBar = new ToolStrip
        {
            Dock = DockStyle.Fill,
            GripStyle = ToolStripGripStyle.Hidden,
            LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow,
            CanOverflow = false,
            AutoSize = true,
            BackColor = _palette.Surface,
            Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
            Renderer = new DarkMenuRenderer(_palette),
            Padding = new Padding(0)
        };
        right.Items.AddRange(new ToolStripItem[] { _multiThreadButton, _compactButton, _optionsButton });

        bar.Controls.Add(left, 0, 0);
        bar.Controls.Add(right, 1, 0);
        bar.Paint += (_, e) =>
        {
            using var pen = new Pen(_palette.Border);
            e.Graphics.DrawLine(pen, 0, bar.Height - 1, bar.Width, bar.Height - 1);
        };
        return bar;
    }

    /// <summary>Las dos mitades de la barra de herramientas, para poder medirlas.</summary>
    private ToolStrip? _leftBar;
    private ToolStrip? _rightBar;

    /// <summary>
    /// LO QUE MIDE LA BARRA DE VERDAD, con la letra que tenga Windows puesta. Los 860 px
    /// de siempre bastaban al 100 %, pero con el tamaño de letra al 125 % la barra pide
    /// más y «Detener» se escondía en el desplegable nada más abrir el programa: el
    /// usuario tenía que ensanchar la ventana a mano cada vez. Ahora la ventana nace con
    /// el ancho que haga falta para que SE VEA TODO desde el principio.
    /// </summary>
    /// <summary>
    /// Sube el ancho mínimo de la ventana hasta lo que pide la barra y, si hace falta,
    /// ensancha la ventana. Se llama VARIAS VECES: durante el arranque los botones aún no
    /// se han medido (la barra pide de menos) y hay que repetirlo con la ventana ya
    /// montada; también al cambiar de vista, que vuelve a fijar el mínimo.
    /// </summary>
    private int EnsureToolbarFits()
    {
        var barra = ToolbarWidthNeeded();
        if (barra <= 0) return 0;
        try
        {
            var area = Screen.FromControl(this).WorkingArea;
            var tope = Math.Max(640, area.Width - 40);
            var minimo = Math.Min(barra, tope);
            if (minimo > MinimumSize.Width) MinimumSize = new Size(minimo, MinimumSize.Height);
            if (Width < minimo) Width = minimo;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return barra;
    }

    /// <summary>
    /// Ancho mínimo de la vista reducida: lo que pide la barra de botones (con un suelo de
    /// 560). Así ningún botón queda fuera aunque el usuario estreche la ventana.
    /// </summary>
    private int CompactMinimumWidth() => Math.Max(560, ToolbarWidthNeeded());

    private int ToolbarWidthNeeded()
    {
        var needed = 0;
        try
        {
            foreach (var strip in new[] { _leftBar, _rightBar })
            {
                if (strip is null) continue;
                foreach (ToolStripItem item in strip.Items)
                {
                    // Los botones de la transferencia (Pausar, Saltar, Detener) se ocultan cuando no hay copia:
                    // cuentan igual, si no la ventana nace sin sitio para ellos y acaban en el desplegable «»
                    // (lo que hacía desaparecer Reanudar y Detener al reducir la ventana).
                    if (!item.Available && !ReferenceEquals(item, _pauseButton) && !ReferenceEquals(item, _skipButton)
                        && !ReferenceEquals(item, _stopButton)) continue;
                    var width = item.Width;
                    if (width <= 0) width = item.GetPreferredSize(Size.Empty).Width;
                    needed += width + item.Margin.Horizontal;
                }
            }
            // Relleno de la franja (10+10), separación entre las dos mitades y un poco de
            // holgura para que el último botón no quede pegado al borde.
            if (needed > 0) needed += 52;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return 0; }
        return needed;
    }

    /// <summary>
    /// Ancho fijo del botón del rayo (los archivos a la vez): su texto cambia —«NO» o un
    /// número— y el botón no debe bailar. Ya no pone «Multihilo»: el rayo y la cifra lo
    /// dicen todo, que es lo que pidió el usuario.
    /// </summary>
    private const int MultiThreadButtonWidth = 44;

    /// <summary>
    /// Mide el rayo y su cifra con la fuente real de la barra. El icono no cambia; si
    /// Windows usa una escala de texto mayor, solo se ensancha lo imprescindible para que
    /// «16» no quede cortado.
    /// </summary>
    private static int MultiThreadButtonWidthFor(Font font, params string[] labels)
    {
        var width = MultiThreadButtonWidth;
        try
        {
            var textWidth = labels.Length == 0 ? 0 : labels.Max(label =>
                TextRenderer.MeasureText(label, font, Size.Empty,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width);
            // 18 px de rayo + 4 de separación + 4 de relleno real del botón.
            width = Math.Max(width, 18 + 4 + textWidth + 4);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return width;
    }

    /// <summary>Ancho fijo del botón que oculta y muestra la lista.</summary>
    private const int ListToggleButtonWidth = 124;

    /// <summary>
    /// Ancho de un botón de la barra cuyo texto CAMBIA (multihilo, ocultar/mostrar lista):
    /// se mide el más largo de los textos posibles, para que el botón no baile al cambiar
    /// y para que con la letra de Windows al 125 % siga cabiendo entero. Los anchos fijos
    /// de antes cortaban el texto en cuanto se agrandaba la letra del sistema.
    /// </summary>
    private static int BarLabelWidth(int minimum, params string[] labels)
        => BarLabelWidth(minimum, 46, labels);

    private static int BarLabelWidth(int minimum, int padding, params string[] labels)
    {
        var width = minimum;
        try
        {
            using var font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
            foreach (var label in labels)
                width = Math.Max(width, TextRenderer.MeasureText(label, font).Width + padding);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return width;
    }

    /// <summary>
    /// Botón de la barra con flechita: al pulsarlo hace lo suyo y la flechita abre un menú.
    /// Se usa para «Añadir» (archivos o carpetas) y para «Listas» (cambiar de lista).
    /// </summary>
    private ToolStripSplitButton BarDropDown(string text, string glyph, string tooltip)
    {
        var font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
        var button = new ToolStripSplitButton(text)
        {
            Image = Icons.Glyph(glyph, _palette.Text, 18),
            ImageScaling = ToolStripItemImageScaling.None,
            DisplayStyle = ToolStripItemDisplayStyle.Image,
            TextImageRelation = TextImageRelation.ImageBeforeText,
            Font = font,
            ForeColor = _palette.Text,
            BackColor = _palette.Surface,
            AutoSize = false,
            Size = new Size(54, 36),
            Margin = new Padding(0, 0, 3, 0),
            Padding = new Padding(4, 0, 0, 0),
            DropDownButtonWidth = 14,
            ToolTipText = tooltip,
            AccessibleName = tooltip
        };
        if (button.DropDown is ToolStripDropDownMenu dropdown) Ui.StyleMenu(dropdown, _palette);
        return button;
    }

    private ToolStripButton BarButton(string text, string glyph, EventHandler click, bool accent = false, bool iconOnly = false)
    {
        var foreground = accent ? Color.White : _palette.Text;
        var font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
        // Holgura justa: con +58 los tres botones de la transferencia no cabían junto a los
        // de estado y «Detener» acababa escondido en el desplegable « ». Con +46 el texto
        // sigue sin tocar el borde (los iconos miden 18 px y el relleno es de 8).
        var width = iconOnly ? 38 : TextRenderer.MeasureText(text, font).Width + 46;
        var button = new ToolStripButton(text)
        {
            Image = Icons.Glyph(glyph, foreground, 18),
            ImageScaling = ToolStripItemImageScaling.None,
            DisplayStyle = iconOnly ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.ImageAndText,
            TextImageRelation = TextImageRelation.ImageBeforeText,
            Font = font,
            ForeColor = foreground,
            BackColor = accent ? _palette.Accent : _palette.Surface,
            AutoSize = false,
            Size = new Size(width, 36),
            Margin = new Padding(0, 0, 3, 0),
            Padding = new Padding(8, 0, 8, 0),
            TextAlign = ContentAlignment.MiddleCenter,
            AccessibleName = text,
            ToolTipText = TooltipFor(text)
        };
        button.Click += click;
        return button;
    }

    private static string TooltipFor(string text) => text switch
    {
        "Añadir" => "Añadir archivos a la cola (Ctrl+O)",
        "Carpeta" => "Añadir una carpeta completa (Ctrl+Mayús+O)",
        "Copiar" => "Copia al destino y conserva el original. (F5)",
        "Mover" => "Mueve al destino y borra el original al terminar. (Ctrl+F5)",
        "Verificar" => "Compara origen y destino; no copia. (F6)",
        "Eliminar" => "Eliminar los archivos del disco (no es lo mismo que quitarlos de la lista)",
        "Saltar" => "Saltar el archivo que se está copiando",
        _ => text
    };

    private void InitializeDestinationState()
    {
        // Destination is an internal target selected from the active Explorer window
        // or the Destino tab; keep it out of the always-visible toolbar.
        // Arranca vacío: el destino no se prefija nunca al abrir el programa.
        _destination = new TextBox { Text = string.Empty };
        _destination.TextChanged += (_, _) =>
        {
            // MIENTRAS LA LISTA COPIA su destino es el de esa copia: lo que se escribe en el cuadro vale para lo que
            // se añada después («Otro destino») y para la próxima copia, pero no cambia a lo que ya va en la lista.
            // Antes el cambio se aplicaba a la lista entera y lo añadido salía en la carpeta de arranque.
            if (_activeList is not null && !IsListRunning(_activeList)) _activeList.Destination = _destination.Text.Trim();
            UpdateFooter();
            UpdateTargetTab();
        };

        _verifyCheck = new CheckBox
        {
            Text = "Verificar",
            AutoSize = true,
            ForeColor = _palette.Text,
            BackColor = Color.Transparent,
            Margin = new Padding(4, 2, 4, 0),
            Anchor = AnchorStyles.Left
        };
        Ui.SharedTips.SetToolTip(_verifyCheck, "Compara cada archivo copiado con el original");
        _verifyCheck.CheckedChanged += (_, _) =>
        {
            _settings.VerifyAfterCopy = _verifyCheck.Checked;
            _verifyCheck.Text = _settings.VerifyAfterCopy
                ? $"Verificar ({Format.Algorithm(_settings.Verify)})"
                : "Verificar";
            SaveSettingsFile();
            UpdateHashColumns();
        };
    }

    private Control BuildTabBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Canvas,
            Padding = new Padding(6, 0, 0, 0),
            Margin = new Padding(0)
        };
        _tabBar = bar;
        _tabFiles = TabButton("Lista de archivos", 0, 150);
        _tabTarget = TabButton("Destino", 1, 96);
        _tabOptions = TabButton("Opciones", 2, 96);
        _tabStatus = TabButton("Estado", 3, 90);
        _tabLog = TabButton("Registro", 4, 90);
        bar.Controls.AddRange(new Control[] { _tabFiles, _tabTarget, _tabOptions, _tabStatus, _tabLog });
        bar.Paint += (_, e) =>
        {
            using var pen = new Pen(_palette.Border);
            e.Graphics.DrawLine(pen, 0, bar.Height - 1, bar.Width, bar.Height - 1);
            var active = _tabIndex switch
            {
                0 => _tabFiles,
                1 => _tabTarget,
                2 => _tabOptions,
                3 => _tabStatus,
                _ => _tabLog
            };
            if (active is null) return;
            using var accent = new Pen(_palette.Accent, 3);
            e.Graphics.DrawLine(accent, active.Left, bar.Height - 2, active.Right, bar.Height - 2);
        };
        return bar;
    }

    private Button TabButton(string text, int index, int width)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = false,
            Size = new Size(width, 27),
            FlatStyle = FlatStyle.Flat,
            BackColor = _palette.Canvas,
            ForeColor = _palette.Muted,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 6, 2, 0),
            FlatAppearance = { BorderSize = 0, MouseOverBackColor = _palette.SurfaceAlt }
        };
        button.Click += (_, _) => SelectTab(index);
        return button;
    }

    private Control BuildContent()
    {
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            BackColor = _palette.Canvas,
            Padding = new Padding(10, 8, 10, 8),
            RowCount = 1
        };
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        // 290, no 258: con 258 la tarjeta de cada lista no tenía sitio para el nombre y el
        // estado a la vez, y los dos salían cortados en la captura del usuario.
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _tabsHost = new Panel { Dock = DockStyle.Fill, BackColor = _palette.Surface, Padding = new Padding(0) };
        _pages = new Control[]
        {
            BuildFilesPage(),
            BuildTargetPage(),
            BuildOptionsPage(),
            BuildStatusPage(),
            BuildLogPage()
        };
        foreach (var page in _pages)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _tabsHost.Controls.Add(page);
        }

        _contentGrid = content;
        _jobsPanel = BuildJobsPanel();
        content.Controls.Add(_jobsPanel, 0, 0);
        content.Controls.Add(_tabsHost, 1, 0);
        return content;
    }

    private Control BuildJobsPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = _palette.Canvas,
            Padding = new Padding(0, 0, 10, 0),
            RowCount = 3,
            Margin = new Padding(0)
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        // 46, no 36: el botón «Historial» mide 38 de alto (Ui.ToolButton) y con 36 se veía
        // cortado por abajo, como en la captura del informe.
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

        // Cabecera con el título y el botón que oculta/muestra el historial completo de
        // listas de copia. El estado se guarda, así que al reabrir se mantiene.
        var headerRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Canvas,
            Margin = new Padding(0)
        };
        var title = Ui.Label("TRABAJOS", _palette, 8f, true, _palette.Muted);
        title.Anchor = AnchorStyles.Left;
        title.Margin = new Padding(2, 5, 0, 0);

        // Crear y cerrar listas de copia se hace aquí, junto a las listas: antes estos dos
        // botones estaban en la barra de arriba y no llegaban a verse nunca.
        var newListButton = Ui.IconButton(Icons.Add, _palette, "Nueva lista de copia");
        newListButton.Size = new Size(22, 22);
        newListButton.Margin = new Padding(4, 2, 0, 0);
        newListButton.Click += (_, _) =>
        {
            var dest = _destination.Text.Trim();
            if (!Directory.Exists(dest) && _activeList is not null && Directory.Exists(_activeList.Destination))
                dest = _activeList.Destination;
            AddNewList(dest);
        };

        var closeListButton = Ui.IconButton(Icons.ClearList, _palette,
            "Cerrar esta lista de copia (no borra ningún archivo del disco).\n"
            + "Con la tecla Mayús pulsada se cierra directamente, sin preguntar.");
        closeListButton.Size = new Size(22, 22);
        closeListButton.Margin = new Padding(2, 2, 0, 0);
        // Mayús = «ya sé lo que hago»: cierra la lista sin el cuadro de confirmación. Es
        // para limpiar varias listas seguidas sin tener que contestar una y otra vez.
        // 3.1.5: con varias listas marcadas en TRABAJOS se cierran TODAS (antes solo la activa).
        closeListButton.Click += (_, _) =>
        {
            var marcadas = SelectedJobLists();
            if (marcadas.Count > 1) DeleteLists(marcadas, ask: ModifierKeys != Keys.Shift);
            else DeleteList(_activeList, ask: ModifierKeys != Keys.Shift);
        };

        // ═══ GUARDAR Y ABRIR LISTAS, DONDE SE VEN LAS LISTAS ═══
        // Las dos cosas existían desde hace versiones, pero vivían en el menú «Archivo» y
        // el usuario nunca las encontró («no está la opción de guardar la lista de copia
        // como un archivo externo»). Ahora están aquí, al lado de las listas, que es donde
        // se te ocurre que quieres conservar una.
        var saveListButton = Ui.IconButton(Icons.Save, _palette,
            "Guardar esta lista de copia en un archivo (.xopyq)\n"
            + "para volver a abrirla otro día o en otro equipo.  (Ctrl+S)");
        saveListButton.Size = new Size(22, 22);
        saveListButton.Margin = new Padding(2, 2, 0, 0);
        saveListButton.Click += (_, _) => SaveQueueFile();

        var openListButton = Ui.IconButton(Icons.Open, _palette,
            "Abrir una lista de copia guardada (.xopyq).\n"
            + "Se abre en una lista nueva, sin tocar la que tengas delante.");
        openListButton.Size = new Size(22, 22);
        openListButton.Margin = new Padding(2, 2, 0, 0);
        openListButton.Click += (_, _) => _ = LoadListFileAsync();

        _jobsToggleButton = Ui.IconButton("\u00AB", _palette, "Ocultar la columna de listas (F8)");
        _jobsToggleButton.Image = null;
        _jobsToggleButton.Text = "\u00AB";
        _jobsToggleButton.Size = new Size(22, 22);
        _jobsToggleButton.Margin = new Padding(2, 2, 0, 0);
        _jobsToggleButton.Click += (_, _) => SetJobsVisible(!_jobsVisible, persist: true);
        headerRow.Controls.Add(title);
        headerRow.Controls.Add(newListButton);
        headerRow.Controls.Add(closeListButton);
        headerRow.Controls.Add(saveListButton);
        headerRow.Controls.Add(openListButton);
        headerRow.Controls.Add(_jobsToggleButton);

        _jobsList = new JobsListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = _palette.Surface,
            ForeColor = _palette.Text,
            Font = new Font("Segoe UI", 8.75f),
            IntegralHeight = false,
            Margin = new Padding(0),
            DrawMode = DrawMode.OwnerDrawFixed,
            // VARIAS LISTAS A LA VEZ: con Ctrl o Mayús se marcan las que sean, igual que
            // en el Explorador, y se cierran todas de un golpe con Supr.
            SelectionMode = SelectionMode.MultiExtended,
            // TARJETAS, NO RENGLONES. Cada lista de copia ocupa una tarjeta con su nombre,
            // su estado, su barra de avance, de dónde sale y a dónde va: es la forma de
            // FlashCopy Pro, que es la que el usuario quiere ver aquí.
            ItemHeight = 74
        };
        // Cada lista se pinta con el color de su estado: azul la que copia ahora, naranja la
        // que está en pausa, verde las terminadas y gris las que esperan turno.
        _jobsList.DrawItem += JobsDrawItem;
        // Un clic cambia a esa lista de copia; el doble clic abre el historial.
        // CON CTRL O MAYÚS NO SE CAMBIA DE LISTA: ahí lo que se está haciendo es MARCAR
        // varias para cerrarlas de golpe, y saltar de lista en medio de eso era un lío.
        _jobsList.Click += (_, _) =>
        {
            if ((ModifierKeys & (Keys.Control | Keys.Shift)) != 0)
            {
                UpdateJobsSelectionStatus();
                return;
            }
            ActivateSelectedJob();
        };
        _jobsList.DoubleClick += (_, _) => ShowHistory();
        // Supr cierra las listas marcadas (preguntando); Mayús+Supr las cierra sin preguntar.
        // Ctrl+E marca todas, que es lo cómodo para limpiar el panel de una vez.
        _jobsList.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.A && e.Control)
            {
                e.Handled = true;
                for (var index = 0; index < _jobsList.Items.Count; index++) _jobsList.SetSelected(index, true);
                UpdateJobsSelectionStatus();
                return;
            }
            if (e.KeyCode != Keys.Delete) return;
            e.Handled = true;
            CloseMarkedJobLists(ask: !e.Shift);
        };
        // Menú del botón derecho sobre el panel: lo que se puede hacer con una lista, dicho
        // con todas las letras y con el atajo al lado.
        var jobsMenu = new ContextMenuStrip();
        Ui.StyleMenu(jobsMenu, _palette);
        jobsMenu.Items.Add(MenuItem("Abrir esta lista", (_, _) => ActivateSelectedJob()));
        jobsMenu.Items.Add(new ToolStripSeparator());
        jobsMenu.Items.Add(MenuItem("Copiar esta lista ahora  (a la vez que las demás)", (_, _) =>
        {
            ActivateSelectedJob();
            StartTransfer(OperationType.Copy);
        }));
        jobsMenu.Items.Add(MenuItem("Copiar cuando terminen las demás", (_, _) =>
        {
            ActivateSelectedJob();
            QueueListForLater(OperationType.Copy);
        }));
        jobsMenu.Items.Add(new ToolStripSeparator());
        jobsMenu.Items.Add(MenuItem("Nueva lista de copia", (_, _) => AddNewList(_destination.Text.Trim())));
        jobsMenu.Items.Add(MenuItem("Cerrar esta lista…  (Supr)", (_, _) => CloseMarkedJobLists(ask: true)));
        jobsMenu.Items.Add(MenuItem("Cerrar sin preguntar  (Mayús+Supr)", (_, _) => CloseMarkedJobLists(ask: false)));
        jobsMenu.Items.Add(new ToolStripSeparator());
        // CERRAR VARIAS DE GOLPE. El texto dice cuántas hay marcadas y cuántas se pueden
        // cerrar de verdad: las que están copiando no se tocan.
        _jobsCloseMarkedItem = MenuItem("Cerrar las listas marcadas…", (_, _) => DeleteLists(SelectedJobLists(), ask: true));
        jobsMenu.Items.Add(_jobsCloseMarkedItem);
        jobsMenu.Items.Add(MenuItem("Marcar todas las listas  (Ctrl+A)", (_, _) =>
        {
            for (var index = 0; index < _jobsList.Items.Count; index++) _jobsList.SetSelected(index, true);
            UpdateJobsSelectionStatus();
        }));
        jobsMenu.Opening += (_, e) =>
        {
            // El botón derecho no marca la línea en un ListBox: hay que marcarla a mano o el
            // menú actuaría sobre otra lista distinta de la que se ha señalado. Si la línea
            // señalada YA ESTÁ marcada (se está trabajando con varias), la selección se
            // respeta tal cual: era lo que deshacía el marcado múltiple a la primera.
            var point = _jobsList.PointToClient(Cursor.Position);
            var index = _jobsList.IndexFromPoint(point);
            if (index >= 0 && index < _jobsList.Items.Count && !_jobsList.GetSelected(index))
            {
                _jobsList.ClearSelected();
                _jobsList.SetSelected(index, true);
            }
            var marcadas = SelectedJobLists();
            if (_jobsCloseMarkedItem is not null)
            {
                var cerrables = marcadas.Count(list => !IsListRunning(list));
                _jobsCloseMarkedItem.Visible = marcadas.Count > 1;
                _jobsCloseMarkedItem.Enabled = cerrables > 0;
                _jobsCloseMarkedItem.Text = cerrables == marcadas.Count
                    ? $"Cerrar las {marcadas.Count} listas marcadas…"
                    : $"Cerrar las marcadas que están paradas ({cerrables} de {marcadas.Count})…";
            }
            if (SelectedJobList() is null) e.Cancel = true;
        };
        _jobsList.ContextMenuStrip = jobsMenu;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Canvas,
            Padding = new Padding(0, 6, 0, 0)
        };
        var historyButton = Ui.ToolButton("Historial", Icons.History, _palette);
        // El ancho lo pone el texto; el alto es el de la fila menos el hueco de arriba.
        Ui.Fit(historyButton, 120, 36);
        historyButton.Height = 36;
        historyButton.Margin = new Padding(0);
        historyButton.Click += (_, _) => ShowHistory();
        buttons.Controls.Add(historyButton);

        panel.Controls.Add(headerRow, 0, 0);
        panel.Controls.Add(_jobsList, 0, 1);
        panel.Controls.Add(buttons, 0, 2);
        return panel;
    }

    private Font? _jobsBoldFont;

    /// <summary>
    /// SOLO PARA LAS PRUEBAS DE CI: responde al cuadro de lista sin enseñarlo (un cuadro modal
    /// no lo puede contestar nadie en CI). En uso normal es null y el cuadro sale.
    /// </summary>
#if XOPY_AUTOPRUEBAS
    private Func<IReadOnlyList<string>, string?, bool, (TransferList List, bool ChangeDestination)?>? _listDecisionForTest;
#endif
    /// <summary>Cuántas veces se ha ofrecido el cuadro de lista (lo mira la prueba).</summary>
    private int _listDecisionOffered;

    /// <summary>Texto de una opción de «Añadir a una lista»: dice lo que pasa al pulsarla.</summary>
    internal static string ListOptionText(string nombre, string estado, string destinoLista, string detectado)
    {
        var same = destinoLista.Length > 0 && string.Equals(destinoLista, detectado, StringComparison.OrdinalIgnoreCase);
        if (detectado.Length == 0 || same)
        {
            var dest = destinoLista.Length == 0 ? "sin destino" : destinoLista;
            return $"Añadir a «{nombre}»  [{estado}]  ·  " + (same ? $"mismo destino: {dest}" : $"destino actual: {dest}");
        }
        // Con la lista copiando o en pausa, lo añadido va a ese destino y la lista conserva el suyo.
        if (estado is "Copiando ahora" or "En pausa")
            return $"Añadir a «{nombre}»  [{estado}]  ·  los nuevos se copian en: {detectado} (la lista sigue en {destinoLista})";
        return $"Añadir a «{nombre}»  [{estado}]  ·  pasa a copiar en: {detectado}";
    }

    /// <summary>Lista a la que todavía se puede añadir: copiando, en pausa, en espera o con algo sin copiar.</summary>
    private bool IsOfferableList(TransferList list)
    {
        if (IsListRunning(list) || list.Queued) return true;
        return list.Items.Any(item => item.Kind != ItemKind.Folder && !IsFinished(item));
    }

    private void JobsDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (_jobsList is null || e.Index < 0 || e.Index >= _jobsList.Items.Count) return;
        var graphics = e.Graphics;
        var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var card = e.Bounds;

        if (_jobsList.Items[e.Index] is not JobLine line)
        {
            using var plain = new SolidBrush(_palette.Surface);
            graphics.FillRectangle(plain, card);
            return;
        }

        var active = line.List is not null && ReferenceEquals(line.List, _activeList);
        // Fondo: la lista que se está viendo va encendida; la señalada, con el azul de
        // selección; el resto, con el fondo del panel.
        using (var background = new SolidBrush(active ? _palette.Selection : selected ? _palette.Raised : _palette.Surface))
            graphics.FillRectangle(background, card);
        // Barra lateral del color del estado: azul copiando, naranja en pausa, verde
        // terminada, rojo con errores. Se ve aunque el nombre sea largo.
        using (var edge = new SolidBrush(StageColor(line.Stage)))
            graphics.FillRectangle(edge, card.X, card.Y + 1, 3, card.Height - 2);

        var pad = 10;
        var left = card.X + 3 + pad;
        var width = card.Width - 3 - pad * 2;
        var text = _palette.Text;
        var muted = _palette.Muted;
        var small = _jobsSmallFont ??= new Font("Segoe UI", 8f);
        var bold = _jobsBoldFont ??= new Font(_jobsList.Font, FontStyle.Bold);

        // ── línea 1: icono, nombre de la lista y estado ────────────────────────────
        var glyph = line.Running ? (line.Paused ? Icons.Pause : Icons.Play)
            : line.Stage switch
            {
                ListStage.Terminada => Icons.Check,
                ListStage.ConErrores => Icons.Warning,
                ListStage.EnEspera => Icons.Clock,
                ListStage.Detenida => Icons.Stop,
                ListStage.AMedias => Icons.Pause,
                _ => Icons.Copy
            };
        // El icono sale de la caché de Icons: no se libera aquí.
        graphics.DrawImage(Icons.Glyph(glyph, StageColor(line.Stage), 16), left, card.Y + 7, 16, 16);

        // ═══ EL NOMBRE DE LA LISTA, PRIMERO ═══
        // El estado se llevaba todo el ancho que pedía y al nombre le quedaba un pellizco:
        // en la captura del usuario ponía «Lista d…» y no había forma de saber cuál era
        // cuál. Ahora el nombre se queda con al menos el 55 % de la tarjeta y es el estado
        // el que se recorta si no cabe (su color y su icono ya lo dicen de todas formas).
        var stateText = TransferList.StageText(line.Stage);
        var stateWanted = TextRenderer.MeasureText(graphics, stateText, small).Width + 2;
        var titleRoom = Math.Max(10, width - 21);
        // El NOMBRE completo tiene prioridad: si cabe entero junto al estado, el estado va completo;
        // si no, el estado se queda con como mucho el 30 % y el nombre con el resto.
        var titleWanted = TextRenderer.MeasureText(graphics, line.Title, active ? bold : _jobsList.Font).Width + 4;
        var stateWidth = titleWanted + stateWanted <= titleRoom
            ? stateWanted
            : Math.Min(stateWanted, Math.Max(0, titleRoom - (int)(titleRoom * 0.70)));
        TextRenderer.DrawText(graphics, line.Title, active ? bold : _jobsList.Font,
            new Rectangle(left + 21, card.Y + 5, Math.Max(10, titleRoom - stateWidth), 20), text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(graphics, stateText, small,
            new Rectangle(left + width - stateWidth, card.Y + 6, stateWidth, 18), StageColor(line.Stage),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // ── BARRA DE DESTINO: la carpeta de destino va DENTRO de la barra. Su relleno es el avance ──
        var barTop = card.Y + 25;
        const int barHeight = 16;
        using (var track = new SolidBrush(_palette.Raised))
            graphics.FillRectangle(track, left, barTop, width, barHeight);
        var fill = (int)Math.Round(width * Math.Clamp(line.Percent, 0, 100) / 100d);
        if (fill > 0)
            using (var done = new SolidBrush(line.Running
                       ? (line.Paused ? _palette.Warning : _palette.Accent)
                       : line.Stage == ListStage.ConErrores ? _palette.Danger
                       : line.Stage == ListStage.Terminada ? _palette.Success : _palette.Muted))
                graphics.FillRectangle(done, left, barTop, fill, barHeight);
        TextRenderer.DrawText(graphics, "→ " + line.Destination, small,
            new Rectangle(left + 5, barTop, Math.Max(10, width - 10), barHeight), text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);

        // ── líneas 2 y 3: de dónde sale y a dónde va, con las cifras a la derecha ──
        void Row(int y, string path, string number, Color color)
        {
            // La cifra de la derecha (velocidad y tiempo, p. ej. «1,7 MB/s · 1:17:37») necesita hasta la mitad
            // de la tarjeta: con 96 px fijos se cortaba por la izquierda («/B/s · 1:17:37»).
            var numberWidth = Math.Min(Math.Max(96, width / 2), TextRenderer.MeasureText(graphics, number, small).Width + 4);
            TextRenderer.DrawText(graphics, path, small,
                new Rectangle(left, y, Math.Max(10, width - numberWidth - 6), 16), color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(graphics, number, small,
                new Rectangle(left + width - numberWidth, y, numberWidth, 16), color,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        Row(card.Y + 44, line.Source, line.Right1, muted);
        Row(card.Y + 57, string.Empty, line.Right2, line.Running && !line.Paused ? _palette.Accent : muted);

        // Línea de separación entre tarjetas.
        using (var pen = new Pen(_palette.Border))
            graphics.DrawLine(pen, card.X, card.Bottom - 1, card.Right, card.Bottom - 1);
    }

    private Font? _jobsSmallFont;

    /// <summary>La lista de copia señalada en el panel de trabajos, si hay alguna.</summary>
    private TransferList? SelectedJobList()
        => _jobsList?.SelectedItem is JobLine line ? line.List : null;

    /// <summary>
    /// Cierra lo marcado en TRABAJOS: varias listas → todas (DeleteLists); una → esa. Lo usan Supr,
    /// Mayús+Supr y el menú del panel, para que todas las vías hagan lo mismo (3.1.5).
    /// </summary>
    private void CloseMarkedJobLists(bool ask)
    {
        var marcadas = SelectedJobLists();
        if (marcadas.Count > 1) DeleteLists(marcadas, ask);
        else DeleteList(SelectedJobList(), ask);
    }

    /// <summary>
    /// TODAS las listas marcadas en el panel TRABAJOS (una, varias o ninguna). Es lo que
    /// usan «cerrar las marcadas» y la tecla Supr cuando hay más de una señalada.
    /// </summary>
    private List<TransferList> SelectedJobLists()
    {
        var marcadas = new List<TransferList>();
        if (_jobsList is null) return marcadas;
        foreach (var selected in _jobsList.SelectedItems)
            if (selected is JobLine line && line.List is not null && !marcadas.Contains(line.List))
                marcadas.Add(line.List);
        return marcadas;
    }

    /// <summary>Entrada del menú «cerrar las marcadas» (se enciende solo con varias marcadas).</summary>
    private ToolStripMenuItem? _jobsCloseMarkedItem;

    /// <summary>Dice en la barra de estado cuántas listas hay marcadas y qué se puede hacer.</summary>
    private void UpdateJobsSelectionStatus()
    {
        var marcadas = SelectedJobLists();
        if (marcadas.Count < 2) return;
        var paradas = marcadas.Count(list => !IsListRunning(list));
        SetStatus(paradas == marcadas.Count
            ? $"{marcadas.Count} listas marcadas. Pulsa Supr para cerrarlas todas (no se borra ningún archivo)."
            : $"{marcadas.Count} listas marcadas, {paradas} paradas. Supr cierra las paradas; las que copian siguen.");
    }

    /// <summary>Al pulsar una línea del panel de trabajos se pasa a esa lista de copia.</summary>
    private void ActivateSelectedJob()
    {
        if (_jobsList?.SelectedItem is not JobLine line || line.List is null) return;
        if (line.List == _activeList) return;
        SwitchToList(line.List);
        RebuildRows();
        UpdateFooter();
    }

    private Control BuildTransferHeader()
    {
        // Dos bloques (origen y destino) apilados. Cada uno lleva a la
        // izquierda la etiqueta en forma de píldora, después la ruta completa, luego las
        // métricas y el porcentaje a la derecha, y debajo una barra de progreso a lo ancho.
        var host = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = _palette.Surface,
            Padding = new Padding(10, 5, 10, 3),
            Margin = new Padding(0, 0, 0, 0)
        };
        _transferHeader = host;
        // DOS BARRAS, cada una debajo de su línea y sin lugar a dudas:
        //   línea 1 «Total …»     + barra del TOTAL de la copia (la grande, arriba)
        //   línea 2 «Copiando …»  + barra del ARCHIVO que se está copiando ahora
        // El porcentaje de cada línea es el de SU barra. El total va PRIMERO: es el dato
        // que se mira de reojo, y así coincide con el orden de FlashCopy Pro.
        host.RowCount = 4;
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));

        host.Controls.Add(BuildHeaderLine("Total", out _hdrTargetState, out _hdrTargetPath, out _hdrTargetInfo, out _hdrTargetPercent), 0, 0);
        host.Controls.Add(BuildHeaderBar(out _hdrCopyBar, 14), 0, 1);
        host.Controls.Add(BuildHeaderLine("Copiando", out _hdrCopyState, out _hdrCopyPath, out _hdrCopyInfo, out _hdrCopyPercent), 0, 2);
        host.Controls.Add(BuildHeaderBar(out _hdrFileBar, 12), 0, 3);
        return host;
    }

    private Control BuildHeaderBar(out ProgressStrip bar, int height)
    {
        var host = new Panel { Dock = DockStyle.Fill, BackColor = _palette.Surface, Margin = new Padding(0, 1, 0, 2), Padding = new Padding(0) };
        // Las barras de 4 px no se veían y parecían una raya del borde.
        bar = new ProgressStrip(_palette) { Dock = DockStyle.Fill, Height = height, MinimumSize = new Size(0, 8) };
        host.Controls.Add(bar);
        return host;
    }

    private TableLayoutPanel BuildHeaderLine(string title, out PillLabel state, out Label path, out Label info, out Label percent)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = _palette.Surface,
            Margin = new Padding(0)
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // AL TAMAÑO DEL TEXTO, no a un ancho fijo. En la línea «Total» va todo lo que hay
        // que saber —«1.234 de 3.222 archivos · 2,3 GB de 2,9 GB · 88 MB/s · quedan 6 s»— y
        // con 320 px fijos se cortaba por la mitad. Lo que sobra se lo queda la ruta.
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));

        // Píldora redondeada con el estado.
        state = new PillLabel(title, _palette) { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 2) };
        path = new Label
        {
            Text = "—",
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = _palette.Text,
            Font = new Font("Segoe UI", 8.75f),
            AutoEllipsis = true,
            UseMnemonic = false,
            Margin = new Padding(0, 0, 10, 0)
        };
        info = new Label
        {
            Text = string.Empty,
            // AutoSize: la columna se mide por el texto (ver ColumnStyles), así nunca se
            // corta «quedan 6 s» ni los megabytes que faltan.
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = _palette.Muted,
            Font = new Font("Segoe UI", 8.25f),
            UseMnemonic = false,
            Margin = new Padding(0, 4, 8, 0)
        };
        percent = new Label
        {
            Text = "—",
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = _palette.Text,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            UseMnemonic = false,
            Margin = new Padding(0)
        };

        row.Controls.Add(state, 0, 0);
        row.Controls.Add(path, 1, 0);
        row.Controls.Add(info, 2, 0);
        row.Controls.Add(percent, 3, 0);
        return row;
    }


    private void ShowSortMenu(Control anchor)
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        Ui.StyleMenu(menu, _palette);
        FillSortItems(menu.Items);
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    /// <summary>
    /// LAS OPCIONES DE ORDENAR, EN UN SOLO SITIO. Antes había dos listas distintas (el
    /// menú Cola y el botón «Ordenar» de la lista) con entradas repetidas y otras que
    /// hacían casi lo mismo con nombres diferentes: «Tamaño, dentro de cada carpeta»,
    /// «Tamaño de TODOS los archivos», «Tamaño de carpeta por el total de su contenido»…
    /// Ahora son nueve líneas claras y cada una hace algo distinto. La primera es la que
    /// pedía el usuario: los archivos MÁS GRANDES primero, uno a uno, sin importar de qué
    /// carpeta salgan, que es lo que marca el orden real de la copia.
    /// </summary>
    private void FillSortItems(ToolStripItemCollection items)
    {
        void Add(string text, Action action)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += (_, _) => action();
            items.Add(item);
        }
        void Separator() => items.Add(new ToolStripSeparator());

        Add("Archivos más grandes primero", () => SortAllFilesBySize(invert: true));
        Add("Archivos más pequeños primero", () => SortAllFilesBySize(invert: false));
        Add("Tamaño total de cada carpeta (las mayores primero)", () => SortQueue(QueueSortField.FolderSize, invert: true));
        Separator();
        Add("Nombre (A → Z)", () => SortQueue(QueueSortField.Name));
        Add("Fecha de modificación (más nuevos primero)", () => SortQueue(QueueSortField.Modified, invert: true));
        Add("Tipo de archivo", () => SortQueue(QueueSortField.Type));
        Add("Carpeta de destino", () => SortQueue(QueueSortField.Destination));
        Add("Carpeta de origen", () => SortQueue(QueueSortField.Source));
        Add("Estado de la copia", () => SortQueue(QueueSortField.State));
        // Vuelve al orden en que se añadieron los archivos (tras ordenar por destino u origen, por ejemplo).
        Add("Orden inicial", () => SortQueue(QueueSortField.Arrival));
        Separator();
        Add("Invertir el orden actual", InvertCurrentSort);
    }

    private Control BuildFooter()
    {
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = _palette.Surface,
            Padding = new Padding(12, 8, 12, 8),
            RowCount = 4
        };
        // La fila de la barra de progreso se queda en 0: LA BARRA DEL TOTAL ES LA DE LA
        // CABECERA, y solo hay una. Tener otra aquí abajo era la «segunda barra de progreso
        // total» que no había manera de distinguir de la primera.
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 17));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

        _currentLabel = new Label
        {
            Text = "Arrastra archivos o carpetas a la ventana, o usa Añadir archivos.",
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = _palette.Muted,
            Font = new Font("Segoe UI", 8.5f),
            AutoEllipsis = true,
            Margin = new Padding(0)
        };

        _footerGraph = new SpeedGraph(_palette) { Dock = DockStyle.Fill, Height = 32, Margin = new Padding(0, 1, 0, 2) };
        // Sigue existiendo (hay código que le pone el valor), pero no se ve: la única barra
        // de progreso total de la ventana es la de la cabecera.
        _progress = new ProgressStrip(_palette) { Dock = DockStyle.Fill, Height = 10, Margin = new Padding(0, 0, 0, 1), Visible = false };

        _statusLabel = new Label
        {
            Text = "Listo",
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = _palette.Text,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            AutoEllipsis = true,
            Margin = new Padding(0)
        };
        _summaryLabel = new Label
        {
            Text = string.Empty,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = _palette.Muted,
            Font = new Font("Segoe UI", 9f),
            AutoEllipsis = true,
            Margin = new Padding(0)
        };
        _speedLabel = new Label
        {
            Text = string.Empty,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = _palette.Muted,
            Font = new Font("Segoe UI", 9f),
            AutoEllipsis = true,
            Margin = new Padding(0)
        };

        var statusRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = _palette.Surface
        };
        statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        statusRow.Controls.Add(_statusLabel, 0, 0);
        statusRow.Controls.Add(_summaryLabel, 1, 0);
        statusRow.Controls.Add(_speedLabel, 2, 0);
        _statusRow = statusRow;

        footer.Controls.Add(_currentLabel, 0, 0);
        footer.Controls.Add(_footerGraph, 0, 1);
        footer.Controls.Add(_progress, 0, 2);
        footer.Controls.Add(statusRow, 0, 3);
        _footerLayout = footer;
        return footer;
    }

    private Control BuildListShell()
    {
        var shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = _palette.Surface,
            RowCount = 2,
            Padding = new Padding(0),
            Margin = new Padding(0)
        };
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // Tres columnas: las dos pestañitas de la lista (ancho justo), el recuento (lo que
        // sobre, con puntos suspensivos si no cabe) y los botones de la derecha (ancho justo).
        // Con dos columnas, el recuento vivía dentro del FlowLayoutPanel de las pestañitas y
        // se cortaba a media palabra («4 archivo(s) · 22.0» en la captura).
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            BackColor = _palette.SurfaceAlt,
            RowCount = 1
        };
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // TRES vistas. La lista por defecto enseña SOLO lo que falta por copiar; lo que se
        // copió de verdad se va a «Finalizados» y lo que por lo que sea NO se copió —fallos,
        // cancelados y saltados— se va a «Errores», que es donde el usuario quiere buscarlo.
        _viewQueueButton = ViewTab("En cola", () => SetQueueView(QueueView.Queued));
        _viewDoneButton = ViewTab("Finalizados", () => SetQueueView(QueueView.Finished));
        _viewErrorButton = ViewTab("Sin copiar", () => SetQueueView(QueueView.Errors));
        _viewErrorButton.Visible = false;

        // Etiqueta de UNA línea: el Label normal partía «4 archivo(s) · 22.0 KB» en dos
        // renglones dentro de una franja de 36 px.
        _countLabel = Ui.OneLine(string.Empty, _palette, 8.5f, false, _palette.Muted);
        _countLabel.Dock = DockStyle.Fill;
        _countLabel.TextAlign = ContentAlignment.MiddleLeft;
        _countLabel.Margin = new Padding(10, 0, 6, 0);

        var viewRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = _palette.SurfaceAlt,
            Padding = new Padding(6, 4, 0, 0),
            Margin = new Padding(0)
        };
        viewRow.Controls.Add(_viewQueueButton);
        viewRow.Controls.Add(_viewDoneButton);
        viewRow.Controls.Add(_viewErrorButton);

        _upButton = Ui.IconButton(Icons.Up, _palette, "Subir el elemento seleccionado una fila (Alt+↑)");
        _upButton.Click += (_, _) => MoveSelected(-1);
        _downButton = Ui.IconButton(Icons.Down, _palette, "Bajar el elemento seleccionado una fila (Alt+↓)");
        _downButton.Click += (_, _) => MoveSelected(1);
        // ═══ DE UN SALTO AL PRINCIPIO O AL FINAL ═══
        // Con una lista de ochocientos archivos, pulsar ↑ ochocientas veces no es forma de
        // trabajar. La orden ya existía en el menú; ahora está donde se usa, al lado de las
        // flechas de subir y bajar, que es lo que pidió el usuario.
        _topButton = Ui.ImageButton(Icons.EdgeArrow(top: true, _palette.Text),
            _palette, "Llevar lo seleccionado al PRINCIPIO de la lista (Alt+Inicio)");
        _topButton.Click += (_, _) => MoveSelectedToEdge(top: true);
        _bottomButton = Ui.ImageButton(Icons.EdgeArrow(top: false, _palette.Text),
            _palette, "Llevar lo seleccionado al FINAL de la lista (Alt+Fin)");
        _bottomButton.Click += (_, _) => MoveSelectedToEdge(top: false);
        _removeButton = Ui.IconButton(Icons.Remove, _palette, "Quitar los elementos seleccionados de la lista (Supr)\nNo borra nada del disco.");
        _removeButton.Click += (_, _) => RemoveSelected();
        // Icono y texto distintos de «Quitar» y de «Eliminar del disco»: esto solo vacía la lista.
        _clearButton = Ui.IconButton(Icons.ClearList, _palette, "Vaciar la lista completa (no borra archivos del disco)");
        _clearButton.Click += (_, _) => ClearList();

        var tools = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = _palette.SurfaceAlt,
            Padding = new Padding(0, 2, 4, 0)
        };
        // Icono nativo de «Segoe MDL2 Assets»: U+21C5 no existe en esa fuente y salía
        // rasterizado como un amasijo de puntos.
        _sortButton = Ui.IconButton(Icons.SortAsc, _palette,
            "Ordenar la lista por nombre, tamaño, fecha de modificación, destino u origen");
        _sortButton.Click += (_, _) => ShowSortMenu(_sortButton);

        // Único interruptor que queda a la vista cuando la columna de listas se esconde: por eso
        // al ocultarla se le pone texto («Listas») en vez de dejar solo el chevrón.
        _collapseButton = Ui.IconButton("\u00AB", _palette, "Ocultar la columna de listas (F8)");
        // « y » no están en la fuente de iconos: se pintan como TEXTO. Si además se deja la
        // imagen del glifo, WinForms superpone las dos cosas y queda un borrón.
        _collapseButton.Image = null;
        _collapseButton.Text = "\u00AB";
        _collapseButton.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        _collapseButton.Click += (_, _) => ToggleJobsPanel();
        tools.Controls.Add(_collapseButton);
        tools.Controls.Add(_clearButton);
        tools.Controls.Add(_removeButton);
        tools.Controls.Add(_bottomButton);
        tools.Controls.Add(_downButton);
        tools.Controls.Add(_upButton);
        tools.Controls.Add(_topButton);
        tools.Controls.Add(_sortButton);

        header.Controls.Add(viewRow, 0, 0);
        header.Controls.Add(_countLabel, 1, 0);
        header.Controls.Add(tools, 2, 0);

        _list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = true,
            HideSelection = false,
            OwnerDraw = true,
            BorderStyle = BorderStyle.None,
            BackColor = _palette.Surface,
            ForeColor = _palette.Text,
            HeaderStyle = ColumnHeaderStyle.Clickable,
            UseCompatibleStateImageBehavior = false,
            SmallImageList = BuildRowImageList(),
            // 3.1.5 (c): AllowDrop solo durante un arrastre interno (ListItemDrag).
            AllowDrop = false,
            ShowItemToolTips = true,
            Font = new Font("Segoe UI", 8.5f),
            Margin = new Padding(0),
            // RENOMBRAR SOLO CUANDO SE PIDE. Con esto en true, un segundo clic sobre una fila
            // ya marcada abría la cajita de edición él solo: bastaba volver a pulsar un
            // archivo (o empezar a arrastrarlo despacio) para que XoPy diera por renombrado
            // algo que nadie había tocado. Ahora se enciende en F2 / «Renombrar» y se apaga
            // en cuanto se termina.
            LabelEdit = false,
            GridLines = false
        };
        _list.Columns.Add(_settings.ShowFullPath ? "Archivo y ruta" : "Nombre", 380);
        // DESTINO POR ELEMENTO (2.8.5): cada fila enseña la carpeta donde va ESE archivo (la suya si
        // tiene carpeta propia; si no, la de la lista). Antes se llamaba «Subcarpeta» y solo mostraba
        // la parte relativa, así que el destino no se veía en ninguna parte.
        _list.Columns.Add("Destino", 150);
        _list.Columns.Add("Tamaño", 92, HorizontalAlignment.Right);
        _list.Columns.Add("Estado", 128);
        _list.Columns.Add("Progreso", 190);
        _list.Columns.Add("Hash origen", 0);
        _list.Columns.Add("Hash destino", 0);

        // ANCHOS GUARDADOS DE LA VEZ ANTERIOR. Si el usuario arrastró el borde de una
        // columna, ese ancho se guardó en los ajustes: aquí se vuelve a poner nada más
        // crear las columnas, para que al abrir XoPy la lista esté como él la dejó y no
        // con el reparto de fábrica. Las columnas de hash (5 y 6) las maneja
        // UpdateHashColumns, que es quien decide si se enseñan.
        if (_settings.ColumnWidths is { Count: > 0 } savedWidths)
        {
            for (var i = 0; i < _list.Columns.Count && i < savedWidths.Count; i++)
            {
                if (i >= 5) break;
                var saved = savedWidths[i];
                if (saved > 20 && saved < 2000) _list.Columns[i].Width = saved;
            }
        }

        // La esquina entre las dos barras de desplazamiento nativas se pinta con el color del
        // sistema (blanco) y SetWindowTheme no la toca: se repinta con el fondo oscuro.
        _list.Paint += (_, e) =>
        {
            var size = SystemInformation.VerticalScrollBarWidth;
            var right = _list.ClientSize.Width - size;
            if (right <= 0) return;
            using var brush = new SolidBrush(_palette.Surface);
            e.Graphics.FillRectangle(brush, new Rectangle(right, 0, size, _list.ClientSize.Height));
        };

        // El ListView nativo pinta su barra de desplazamiento vertical con el color del sistema
        // y el tema oscuro de Windows no la colorea; SetWindowTheme la ignora. Se cubre con un
        // panel del color del fondo, colocado sobre el borde derecho de la lista.
        _scrollCover = new Panel { BackColor = _palette.Surface, Visible = false };
        Controls.Add(_scrollCover);

        // La franja de cabecera que sobra a la derecha de la última columna la pinta
        // Windows de blanco; este enganche la repinta siempre (defecto de la barra blanca).
        _headerTail = new ListHeaderTail(_list, _palette.SurfaceAlt, _palette.Border);

        _list.DrawColumnHeader += ListDrawColumnHeader;
        _list.DrawItem += (_, e) => { if (_list.View != View.Details) e.DrawDefault = true; };
        _list.DrawSubItem += ListDrawSubItem;
        // Las columnas se ajustan al ancho de la ventana, no al de la lista:
        // así la aparición de la barra de desplazamiento no provoca un bucle de redimensionado.
        Resize += (_, _) => ScheduleColumnUpdate();
        Shown += (_, _) => ScheduleColumnUpdate();
        // Cualquier cambio de ancho de la LISTA (no solo de la ventana) vuelve a repartir
        // las columnas: plegar la columna de listas, mostrar u ocultar la barra de menús o
        // que aparezca la barra de desplazamiento la ensanchan o la estrechan, y el hueco
        // sobrante a la derecha de la última columna se pintaba de blanco.
        _list.ClientSizeChanged += (_, _) => ScheduleColumnUpdate();
        // SI EL USUARIO ARRASTRA EL BORDE DE UNA COLUMNA, MANDA ÉL. Antes aquí se llamaba a
        // ScheduleColumnUpdate(), que volvía a repartir los anchos calculados y deshacía el
        // arrastre al instante: por eso «no dejaba cambiar el ancho» de Tamaño, Subcarpeta,
        // Estado, Archivo ni Ruta. Ahora el ancho soltado se guarda y se respeta siempre.
        _list.ColumnWidthChanged += (_, e) => ColumnWidthDragged(e.ColumnIndex);
        // Mientras se arrastra, Windows manda ColumnWidthChanging por cada píxel: se deja
        // pasar tal cual (sin recalcular nada) para que el borde siga al ratón sin saltos.
        _list.ColumnWidthChanging += (_, e) =>
        {
            if (_updatingColumns) return;
            if (e.NewWidth < 28 && e.ColumnIndex <= 4) e.NewWidth = 28;
        };
        _list.KeyDown += ListKeyDown;
        _list.DoubleClick += ListDoubleClick;
        _list.AfterLabelEdit += ListAfterLabelEdit;
        // MODO VIRTUAL: el ListView pide cada fila por su índice (solo las visibles). Con 137.000
        // archivos ya no se crea ni se inserta un ListViewItem por fila: la ventana no se bloquea.
        _list.VirtualMode = true;
        _list.RetrieveVirtualItem += (_, e) => e.Item = e.ItemIndex >= 0 && e.ItemIndex < _plan.Count
            ? RowOf(_plan[e.ItemIndex])
            : new ListViewItem(string.Empty);
        _list.BeforeLabelEdit += (_, e) => { if (!_renameRequested) e.CancelEdit = true; };
        _list.MouseDown += ListMouseDown;
        _list.ItemDrag += ListItemDrag;
        _list.DragEnter += ListDragEnter;
        _list.DragOver += ListDragOver;
        _list.DragDrop += ListDragDrop;
        _list.HandleCreated += (_, _) => PermitDropsFromLowerIntegrity(_list.Handle);
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_selectionSilence) return;
            UpdateButtons();
            ShowSelectedError();
            UpdateHighlightChain();
        };
        _list.ColumnClick += ListColumnClick;

        // Doble búfer para que la lista no parpadee mientras se actualiza el progreso.
        try
        {
            typeof(ListView).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(_list, true);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        BuildListMenu();
        _list.ContextMenuStrip = _listMenu;

        shell.Controls.Add(header, 0, 0);
        shell.Controls.Add(_list, 0, 1);
        return shell;
    }

    /// <summary>Pestañita plana de la cabecera de la lista («En cola» / «Finalizados»).</summary>
    private Button ViewTab(string text, Action click)
    {
        var font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        // 3.2.3: el ancho sale del texto medido (con 98 px fijos «Finalizados» podía cortarse). El mínimo sigue
        // siendo 98 px, para no mover las pestañas que ya se veían bien; con 116 el recuento salía recortado.
        var ancho = Math.Max(98, TextRenderer.MeasureText(text, font).Width + 24);
        var button = new Button
        {
            Text = text,
            AutoSize = false,
            Size = new Size(ancho, 26),
            FlatStyle = FlatStyle.Flat,
            BackColor = _palette.Raised,
            ForeColor = _palette.Muted,
            Font = font,
            Margin = new Padding(0, 0, 6, 0),
            TabStop = false,
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = _palette.Border;
        button.Click += (_, _) => click();
        return button;
    }

    private static ImageList BuildRowImageList()
    {
        var images = new ImageList { ImageSize = new Size(1, 20) };
        var bitmap = new Bitmap(1, 20);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(Color.Transparent);
        images.Images.Add(bitmap);
        return images;
    }

    private void BuildListMenu()
    {
        _listMenu = new ContextMenuStrip { ShowImageMargin = false };
        Ui.StyleMenu(_listMenu, _palette);
        _listMenu.Items.Add("Abrir", null, (_, _) => OpenSelected());
        _listMenu.Items.Add("Abrir la carpeta contenedora", null, (_, _) => OpenSelectedFolder());
        _listMenu.Items.Add(new ToolStripSeparator());
        _listMenu.Items.Add("Copiar…", null, (_, _) => StartTransfer(OperationType.Copy));
        _listMenu.Items.Add("Mover…", null, (_, _) => StartTransfer(OperationType.Move));
        _listMenu.Items.Add("Verificar", null, (_, _) => StartTransfer(OperationType.Test));
        _listMenu.Items.Add(new ToolStripSeparator());
        _listMenu.Items.Add("Expandir / contraer", null, (_, _) => ToggleSelectedFolders());
        _listMenu.Items.Add("Subir", null, (_, _) => MoveSelected(-1));
        _listMenu.Items.Add("Bajar", null, (_, _) => MoveSelected(1));
        _listMenu.Items.Add("Llevar al principio de la lista", null, (_, _) => MoveSelectedToEdge(top: true));
        _listMenu.Items.Add("Llevar al final de la lista", null, (_, _) => MoveSelectedToEdge(top: false));

        // «Enviar a»: cambio de carpeta de destino de lo seleccionado.
        var sendTo = new ToolStripMenuItem("Enviar a");
        sendTo.Name = "send-to";
        sendTo.DropDownItems.Add("Elegir destino…", null, (_, _) => SendSelectionTo(null));
        sendTo.DropDownItems.Add(new ToolStripSeparator());
        _listMenu.Items.Add(sendTo);
        _listMenu.Items.Add("Renombrar el elemento…", null, (_, _) => BeginRenameSelected());
        _listMenu.Items.Add("Cambiar el destino de la lista…", null, (_, _) => BrowseDestination());
        _listMenu.Items.Add(new ToolStripSeparator());
        var pauseItem = new ToolStripMenuItem("Pausar archivo seleccionado");
        pauseItem.Click += (_, _) => ToggleSelectedFilePause();
        pauseItem.Name = "pause-single-file";
        _listMenu.Items.Add(pauseItem);
        _listMenu.Opening += (_, _) => { RefreshSendToMenu(); UpdateListMenuState(); };
        _listMenu.Items.Add(new ToolStripSeparator());
        _listMenu.Items.Add("Quitar de la lista (Supr)", null, (_, _) => RemoveSelected());
        _listMenu.Items.Add("Reintentar los fallidos", null, (_, _) => RetryFailed());
        _listMenu.Items.Add("Volver a copiar los finalizados seleccionados", null, (_, _) => RequeueSelectedFinished());
        // «Sin copiar» (cancelado, saltado o con error): vuelven a la cola para intentarlos otra vez.
        _listMenu.Items.Add("Volver a la cola los sin copiar seleccionados", null, (_, _) => RequeueSelectedUncopied());
        _listMenu.Items.Add(new ToolStripSeparator());
        // Ordenar desde el propio menú del botón derecho, con LAS MISMAS opciones que el
        // menú Cola y el botón «Ordenar» de la lista (ver FillSortItems).
        var sortItem = new ToolStripMenuItem("Ordenar la lista");
        FillSortItems(sortItem.DropDownItems);
        _listMenu.Items.Add(sortItem);
        _fullPathMenuItem = new ToolStripMenuItem("Mostrar la ruta completa")
        {
            CheckOnClick = true,
            Checked = _settings.ShowFullPath
        };
        _fullPathMenuItem.Click += (_, _) => ToggleFullPath();
        _listMenu.Items.Add(_fullPathMenuItem);
        _listMenu.Items.Add("Mostrar los hashes", null, (_, _) => ToggleHashes());
        // Los anchos de columna se cambian arrastrando el borde en la cabecera y se
        // quedan guardados; esta opción los devuelve al reparto automático de XoPy.
        _listMenu.Items.Add("Restablecer anchos de columna", null, (_, _) => ResetColumnWidths());
    }

    /// <summary>
    /// Enseña u oculta la ruta completa del origen delante del nombre de cada elemento de
    /// primer nivel. Encendido de fábrica: el usuario quería ver de dónde sale cada archivo
    /// sin tener que pasar el ratón por encima.
    /// </summary>
    private void ToggleFullPath()
    {
        _settings.ShowFullPath = !_settings.ShowFullPath;
        SaveSettingsFile();
        if (_fullPathMenuItem is not null) _fullPathMenuItem.Checked = _settings.ShowFullPath;
        if (_list is not null)
        {
            _list.Columns[0].Text = _settings.ShowFullPath ? "Archivo y ruta" : "Nombre";
            _list.Invalidate();
        }
        SetStatus(_settings.ShowFullPath
            ? "La lista muestra la ruta completa de cada origen."
            : "La lista muestra solo el nombre.");
    }

    private ContextMenuStrip BuildMainMenu()
    {
        // Los tres puntos solo abren Preferencias; el resto de opciones vive ya
        // en el menú «Herramientas» de la barra superior.
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        Ui.StyleMenu(menu, _palette);
        menu.Items.Add("Preferencias…", null, (_, _) => ShowOptions());
        return menu;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachFlag);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    /// <summary>
    /// Trae la ventana al frente de verdad. <see cref="SetForegroundWindow"/> solo lo consigue
    /// si el proceso ya tiene el foco, que es justo lo que NO pasa al pulsar el icono de la
    /// bandeja (lo pulsado es el área de notificación, de Explorer). El truco estándar es
    /// adjuntar la entrada del hilo en primer plano, pedir el foco y volver a desadjuntar.
    /// </summary>
    internal void ForceForeground()
    {
        try
        {
            if (!IsHandleCreated) return;
            var handle = Handle;
            if (IsIconic(handle)) ShowWindow(handle, 9 /* SW_RESTORE */);

            var foreground = GetForegroundWindow();
            var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, IntPtr.Zero);
            var thisThread = GetWindowThreadProcessId(handle, IntPtr.Zero);
            var attached = false;
            if (foregroundThread != 0 && thisThread != 0 && foregroundThread != thisThread)
                attached = AttachThreadInput(thisThread, foregroundThread, true);
            try
            {
                BringWindowToTop(handle);
                SetForegroundWindow(handle);
                // Un clic simulado sobre la ventana propia garantiza el foco incluso cuando
                // Windows bloquea la llamada por política de primer plano.
                var popup = GetLastActivePopup(handle);
                if (popup != IntPtr.Zero && popup != handle) SetForegroundWindow(popup);
            }
            finally
            {
                if (attached) AttachThreadInput(thisThread, foregroundThread, false);
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string appName, string? idList);

    private void ApplyDarkScrollbars()
    {
        if (!_settings.DarkTheme) return;
        foreach (var control in new Control?[] { _list, _logBox, _targetList, _jobsList, _optionsScroll, _statusScroll })
        {
            try
            {
                if (control is not null && control.IsHandleCreated)
                {
                    SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
                    NativeTheme.NotifyThemeChanged(control.Handle);
                }
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // La lista y el cuadro de registro son controles nativos: sus barras de desplazamiento
        // no heredan el tema y dejaban una esquina blanca. Se aplica también a cada hijo nativo.
        foreach (var parent in new Control?[] { _list, _logBox })
        {
            if (parent is null || !parent.IsHandleCreated) continue;
            foreach (Control child in parent.Controls)
            {
                try
                {
                    if (child.IsHandleCreated)
                    {
                        SetWindowTheme(child.Handle, "DarkMode_Explorer", null);
                        NativeTheme.NotifyThemeChanged(child.Handle);
                    }
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
        }
    }

    // ═══════════ LA RUEDA DEL RATÓN DESPLAZA LO QUE HAY DEBAJO DEL PUNTERO ═══════════
    // Windows manda la rueda al control QUE TIENE EL FOCO, no al que se está señalando:
    // por eso la rueda sobre el panel TRABAJOS movía la lista de archivos (o nada) y no
    // había forma de ver las listas de copia que quedaban arriba o abajo. Este filtro
    // mira qué hay bajo el puntero y le reenvía la rueda a ese control.
    private sealed class WheelRouter : IMessageFilter
    {
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_MOUSEHWHEEL = 0x020E;
        private readonly MainForm _owner;

        public WheelRouter(MainForm owner) => _owner = owner;

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WM_MOUSEWHEEL && m.Msg != WM_MOUSEHWHEEL) return false;
            try
            {
                var position = Cursor.Position;
                var hovered = WindowFromPoint(new POINT { X = position.X, Y = position.Y });
                if (hovered == IntPtr.Zero || hovered == m.HWnd) return false;
                var target = Control.FromHandle(hovered) ?? Control.FromChildHandle(hovered);
                if (target is null || target.IsDisposed || !target.IsHandleCreated) return false;
                // Solo se reparte dentro de ESTA ventana y solo a lo que de verdad se
                // desplaza: tragarse la rueda sobre una etiqueta sería peor el remedio.
                if (target.FindForm() != _owner) return false;
                if (!_owner.ScrollsWithWheel(target)) return false;
                SendMessage(target.Handle, m.Msg, m.WParam, m.LParam);
                return true;
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    /// <summary>¿Este control se desplaza con la rueda? (los que tienen barra propia).</summary>
    private bool ScrollsWithWheel(Control control)
    {
        for (var candidate = control; candidate is not null; candidate = candidate.Parent)
        {
            if (ReferenceEquals(candidate, _jobsList)) return true;
            if (ReferenceEquals(candidate, _list)) return true;
            if (ReferenceEquals(candidate, _logBox)) return true;
            if (ReferenceEquals(candidate, _targetList)) return true;
            if (ReferenceEquals(candidate, _optionsScroll)) return true;
            if (ReferenceEquals(candidate, _statusScroll)) return true;
        }
        return false;
    }

    private WheelRouter? _wheelRouter;
    private ArrastreClasico.Filtro? _dropFilter;

    /// <summary>Enciende el reparto de la rueda del ratón (una sola vez).</summary>
    private void EnableWheelRouting()
    {
        if (_wheelRouter is not null) return;
        _wheelRouter = new WheelRouter(this);
        try { Application.AddMessageFilter(_wheelRouter); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); _wheelRouter = null; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Program.Log("MF-OnHandleCreated done");
        // ARRASTRE DESDE EL EXPLORADOR HACIA XOPY ELEVADO (3.1.4): el filtro UIPI va en la ventana principal en el
        // momento en que se crea su identificador. Antes se enganchaba en BuildUi, que corre después, y el
        // formulario nunca lo recibía. Va antes del retorno por tema claro.
        PermitDropsFromLowerIntegrity(Handle);
        ArrastreUipi.PermitirEnHiloActual();
        // 3.1.5 (b): la ventana acepta archivos por el canal clásico, cada vez que se crea su handle.
        ArrastreClasico.Aceptar(Handle);
        Program.Log($"Arrastre clásico: ventana aceptando archivos={ArrastreClasico.Acepta(Handle)}");
        if (_dropFilter is null)
        {
            _dropFilter = new ArrastreClasico.Filtro(hwnd => ArrastreClasico.EsDeEsta(Handle, hwnd), RecibirArrastreClasico);
            try { Application.AddMessageFilter(_dropFilter); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); _dropFilter = null; }
        }
        if (!_settings.DarkTheme) return;
        try
        {
            var enabled = 1;
            if (DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        ApplyDarkScrollbars();
    }

    // ---------------------------------------------------------------- listas de copia múltiples en una misma pestaña

    private void EnsureDefaultList()
    {
        try
        {
            if (_lists.Count > 0) return;
            var list = new TransferList
            {
                Name = "Lista de copia",
                Placeholder = true,
                // Nunca se hereda el último destino: cada lista empieza sin destino y se
                // pregunta al añadir elementos. Antes se reutilizaba _settings.Destination y
                // por eso la pantalla de elegir carpeta casi nunca aparecía.
                Destination = string.Empty
            };
            _lists.Add(list);
            _activeList = list;
            RefreshListSelector();
        }
        catch (Exception ex)
        {
            Program.Log("MF6. EnsureDefaultList EXCEPTION: " + ex.GetType().FullName + " - " + ex.Message);
            Program.Log("MF6. EnsureDefaultList Stack: " + ex.StackTrace);
            throw;
        }
    }

    private void AddNewList(string? destination)
    {
        var next = _lists.Count + 1;
        var list = new TransferList
        {
            Name = $"Lista de copia {next}",
            Destination = string.IsNullOrWhiteSpace(destination) ? string.Empty : destination
        };
        _lists.Add(list);
        SwitchToList(list);
    }

    /// <summary>
    /// Borra la lista de copia activa del listado. Nunca toca los archivos del disco:
    /// sólo quita la entrada de la lista y sus referencias en memoria.
    /// </summary>
    /// <summary>
    /// Cierra una lista de copia. Con <paramref name="ask"/> en falso no sale el cuadro de
    /// confirmación: es lo que hace la tecla Mayús para limpiar varias listas seguidas.
    /// Cerrar una lista NUNCA borra archivos del disco.
    /// </summary>
    private void DeleteList(TransferList? list, bool ask = true)
    {
        if (list is null) return;
        // Solo se bloquea si la lista que se quiere cerrar es LA QUE SE ESTÁ COPIANDO: las
        // demás se pueden cerrar aunque el motor esté trabajando en otra.
        if (IsListCopying(list))
        {
            SetStatus("Esta lista se está copiando ahora mismo: detén la copia para cerrarla.");
            return;
        }

        if (ask)
        {
            var answer = XoMessage.Show(this,
                $"¿Cerrar la lista «{list.DisplayName}»?\n\n" +
                (IsListRunning(list)
                    ? "Está en pausa: se detiene su copia y la lista pasa al Historial, de donde se puede devolver a Trabajos.\n\n"
                    : "Esto sólo la quita del panel de la izquierda. No borra ningún archivo del disco.\n\n") +
                "Atajo: con la tecla Mayús pulsada se cierra sin preguntar.",
                "XoPy", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }

        var name = list.DisplayName;
        // Lista en pausa: se detiene como con «Detener». Al terminar la parada, la copia queda en el
        // Historial y la lista sale de Trabajos (lo hace OnEngineFinished).
        if (IsListRunning(list))
        {
            _stoppedByUser.Add(list.Id);
            if (_engines.TryGetValue(list.Id, out var parada)) { try { parada.Cancel(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); } }
            UpdateJobs();
            SetStatus($"«{name}» detenida: pasa al Historial. No se ha borrado ningún archivo.");
            return;
        }
        var wasActive = list == _activeList;
        _lists.Remove(list);
        // Su motor se va con ella: si no, quedaría un motor huérfano en memoria por cada
        // lista cerrada (y AnyEngineRunning podría contar copias que ya no existen).
        if (_engines.TryGetValue(list.Id, out var engineGone))
        {
            try { engineGone.Cancel(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            _engines.Remove(list.Id);
        }
        if (_lists.Count == 0)
        {
            _activeList = null;
            EnsureDefaultList();
            ResetVisualOrder();
            RebuildRows();
            UpdateFooter();
        }
        else if (wasActive)
        {
            SwitchToList(_lists[0]);
        }
        _jobsSignature = string.Empty;
        UpdateJobs();
        SetStatus($"Lista «{name}» cerrada. No se ha borrado ningún archivo del disco.");
    }

    /// <summary>
    /// CIERRA VARIAS LISTAS DE UNA VEZ. Se marcan en el panel TRABAJOS (clic + Ctrl o
    /// Mayús, como en el Explorador) y se cierran todas las que estén PARADAS con una sola
    /// pregunta. Las que estén copiando se quedan como están y se dice cuántas son: parar
    /// una copia a traición por haberla marcado sin querer no entra en los planes.
    /// Cerrar listas NUNCA borra archivos del disco.
    /// </summary>
    private int DeleteLists(IReadOnlyList<TransferList> lists, bool ask = true)
    {
        if (lists.Count == 0) { SetStatus("Marca en el panel TRABAJOS las listas que quieras cerrar."); return 0; }
        if (lists.Count == 1) { DeleteList(lists[0], ask); return _lists.Contains(lists[0]) ? 0 : 1; }

        var copiando = lists.Where(IsListCopying).ToList();
        var cerrables = lists.Where(list => _lists.Contains(list) && !IsListCopying(list)).ToList();
        if (cerrables.Count == 0)
        {
            SetStatus($"Las {copiando.Count} listas marcadas se están copiando: detén la copia para cerrarlas.");
            return 0;
        }

        if (ask)
        {
            var nombres = string.Join("\n· ", cerrables.Take(8).Select(list => list.DisplayName));
            if (cerrables.Count > 8) nombres += $"\n… y {cerrables.Count - 8} más";
            var answer = XoMessage.Show(this,
                $"¿Cerrar {cerrables.Count} listas de copia?\n\n· {nombres}\n\n" +
                (copiando.Count > 0
                    ? $"({copiando.Count} de las marcadas se están copiando y NO se tocan.)\n\n"
                    : string.Empty) +
                (cerrables.Any(IsListRunning)
                    ? "Las que están en pausa se detienen y pasan al Historial.\n\n"
                    : string.Empty) +
                "Esto sólo las quita del panel de la izquierda. No borra ningún archivo del disco.\n\n" +
                "Atajo: con la tecla Mayús pulsada se cierran sin preguntar.",
                "XoPy", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return 0;
        }

        // Se cierran todas y DESPUÉS se repinta una sola vez: cerrar de una en una con el
        // panel repintándose en medio es lo que hacía que la columna pegara saltos.
        var cerradas = 0;
        foreach (var list in cerrables)
        {
            if (!_lists.Contains(list)) continue;
            DeleteList(list, ask: false);
            cerradas++;
        }
        _jobsSignature = string.Empty;
        UpdateJobs();
        SetStatus(copiando.Count > 0
            ? $"{cerradas} listas cerradas. Las {copiando.Count} que están copiando siguen su marcha. No se ha borrado ningún archivo."
            : $"{cerradas} listas cerradas. No se ha borrado ningún archivo del disco.");
        return cerradas;
    }

    /// <summary>
    /// Cambia la lista que se está viendo. Se puede hacer CON LA COPIA EN MARCHA: el motor
    /// sigue trabajando sobre su lista (cada una tiene su motor) y la ventana enseña otra.
    /// Antes se forzaba a volver a la lista activa, así que era imposible preparar una copia
    /// nueva mientras había una en curso.
    /// </summary>
    private void SwitchToList(TransferList? list)
    {
        if (list is null) return;
        // Cambiar de lista cambia TODO lo que se ve: filas, destino, botones, trabajos.
        // Sin congelar la ventana ENTERA, cada control se pintaba por su cuenta y el salto
        // de una lista a otra era una ráfaga de parpadeos (congelar solo la lista no
        // bastaba: el panel TRABAJOS, la caja del destino y el pie seguían pintándose).
        // Ahora se pinta una sola vez, al final y ya terminado.
        FreezeContent(true);
        FreezeList(true);
        try { SwitchToListCore(list); }
        finally { FreezeList(false); FreezeContent(false); }
    }

    private void SwitchToListCore(TransferList list)
    {
        _activeList = list;
        // EL ORDEN NO SE BORRA AL CAMBIAR DE LISTA. Cada lista guarda el suyo
        // (TransferList.VisualOrder): antes esto lo vaciaba, así que ordenar por tamaño,
        // irse a otra lista y volver dejaba la lista en el orden de siempre… y el motor
        // copiaba en ese orden viejo. Era la causa de «reordeno y copia como le da la gana».

        // La caja del destino enseña SIEMPRE el destino de esta lista, aunque esté vacío.
        // Si no, al pasar a una lista sin destino se quedaba a la vista el de la lista
        // anterior y la copia salía hacia esa otra carpeta sin preguntar nada.
        var listDestination = list.Destination ?? string.Empty;
        if (!string.Equals(_destination.Text, listDestination, StringComparison.Ordinal))
            _destination.Text = listDestination;
        list.UpdatedAt = DateTime.Now;
        // ═══ AL ABRIR OTRA LISTA, LA PESTAÑA VUELVE A «EN COLA» ═══
        // Cuando una copia termina, XoPy deja delante «Finalizados» o «Sin copiar». Si
        // después te pasas a otra lista (o abres una nueva) con archivos esperando, esa
        // lista se veía VACÍA: la pestaña de delante no tenía nada suyo que enseñar y
        // parecía que los archivos se habían perdido. Si en la pestaña actual no hay nada
        // de esta lista, se vuelve a «En cola», que es lo que se quiere ver.
        if (_queueView != QueueView.Queued &&
            !list.Items.Any(entry => entry.Kind != ItemKind.Folder && ViewOf(entry) == _queueView))
        {
            _queueView = QueueView.Queued;
            UpdateQueueViewButtons();
        }
        RefreshListSelector();
        UpdateTargetTab();
        UpdateButtons();
        RebuildRows();
        UpdateJobs();

        var running = IsListRunning(list);
        var files = list.Items.Count(item => item.Kind != ItemKind.Folder);
        SetStatus(running
            ? $"Lista «{list.DisplayName}» · copiando ahora ({Format.Files(files)})"
            : AnyEngineRunning
                ? $"Lista «{list.DisplayName}» · la copia en marcha es otra lista"
                : $"Lista «{list.DisplayName}» · {Format.Files(files)}");
    }

    private bool _refreshingSelector;

    /// <summary>
    /// Mantiene al día el panel TRABAJOS, que es donde se eligen las listas de copia.
    /// </summary>
    private void RefreshListSelector()
    {
        if (_refreshingSelector) return; // evita la reentrada SwitchToList → refresco → …
        _refreshingSelector = true;
        try
        {
            // Si la lista activa ya no existe se pasa a la primera. Esto antes dejaba
            // _items apuntando a la lista muerta; ya no puede pasar (_items es un atajo a
            // _activeList.Items), pero además se avisa al registro: llegar aquí significa
            // que alguien cerró una lista sin pasar por SwitchToList.
            if (_activeList is null || !_lists.Contains(_activeList))
            {
                if (_lists.Count > 0)
                {
                    _activeList = _lists[0];
                    FileLog.Write("La lista activa ya no estaba en Trabajos: se pasa a «" + _activeList.DisplayName + "».");
                }
            }
            UpdateJobs();
        }
        catch (Exception ex)
        {
            Program.Log("MF6. RefreshListSelector EXCEPTION: " + ex.GetType().FullName + " - " + ex.Message);
            Program.Log("MF6. RefreshListSelector Stack: " + ex.StackTrace);
        }
        finally
        {
            _refreshingSelector = false;
        }
    }

    /// <summary>
    /// Decide dónde van los archivos que llegan de fuera cuando no se muestra un diálogo de
    /// selección por transferencia ocupada. Una lista vacía se reutiliza; una lista inactiva
    /// con el mismo destino también, mientras que una lista ocupada/terminada o un destino
    /// distinto usa una lista nueva (salvo que los mismos archivos ya estén pendientes en una
    /// lista). Si hay una transferencia activa/en pausa, la preferencia correspondiente puede preguntar.
    /// </summary>
    /// <param name="detectedDestination">Destino explícito detectado por el Explorador.</param>
    /// <param name="paths">Archivos recibidos, para reconocer una lista gemela existente.</param>
    private (TransferList List, bool ChangeDestination)? AutoListDecision(string detectedDestination,
        IReadOnlyList<string>? paths = null)
    {
        EnsureDefaultList();

        // ¿ESTO MISMO YA ESTÁ A MEDIAS EN OTRA LISTA? Entonces se sigue en esa. Esta
        // comprobación estaba solo en el arrastre; pegar o mandar desde el Explorador
        // seguía creando una lista gemela y de ahí venía la mitad del lío con varias
        // listas. A otra carpeta distinta sí se crea otra, claro.
        if (paths is { Count: > 0 } && TwinList(paths, detectedDestination?.Trim() ?? string.Empty) is { } gemela)
            return (gemela, false);

        var active = _activeList;
        if (active is null || active.Items.Count == 0)
        {
            if (active is null) return null;
            return (active, true);
        }

        // SI LA LISTA DE AHORA ESTÁ OCUPADA, LISTA NUEVA. Ocupada es copiando O EN PAUSA:
        // meter lo pegado en una lista en pausa era lo que hacía que no pasara nada de
        // nada (los archivos entraban y se quedaban esperando a una copia que nadie iba a
        // reanudar). Con un motor por lista, la copia nueva arranca a la vez que la otra.
        // Y SI LA LISTA DE AHORA YA TERMINÓ, TAMBIÉN LISTA NUEVA. Era el otro fallo gordo:
        // lo pegado se mezclaba con lo ya copiado, XoPy repasaba la lista entera y acababa
        // dejando «archivo (1)» por todas partes (o diciendo que ya estaba todo copiado y
        // sin hacer nada). Lo nuevo empieza siempre en limpio.
        if (IsListRunning(active) || ListFinished(active))
        {
            var destino = detectedDestination?.Trim() ?? string.Empty;
            var libre = NewSideList(destino.Length > 0 ? destino : active.Destination);
            return (libre, destino.Length > 0);
        }

        var sameDestination = active.Destination.Length > 0
            && string.Equals(active.Destination, detectedDestination, StringComparison.OrdinalIgnoreCase);
        if (sameDestination) return (active, false);

        // SIN DESTINO CONOCIDO (archivos arrastrados a la ventana): van a la lista que se
        // está mirando, que es donde el usuario los ha soltado. Antes se creaba una lista
        // nueva en silencio y los archivos «desaparecían» de la vista.
        if (string.IsNullOrWhiteSpace(detectedDestination)) return (active, false);

        var fresh = new TransferList
        {
            Name = $"Lista de copia {_lists.Count + 1}",
            Destination = detectedDestination
        };
        _lists.Add(fresh);
        return (fresh, true);
    }

    /// <summary>
    /// Crea otra lista de copia (con su destino) y la devuelve. El nombre nunca repite:
    /// se cuenta a partir de las que ya hay, así que salen «Lista de copia 2», 3, 4…
    /// </summary>
    private TransferList NewSideList(string? destination)
    {
        var number = _lists.Count + 1;
        while (_lists.Any(list => string.Equals(list.Name, $"Lista de copia {number}", StringComparison.OrdinalIgnoreCase)))
            number++;
        var fresh = new TransferList
        {
            Name = $"Lista de copia {number}",
            Destination = destination?.Trim() ?? string.Empty
        };
        _lists.Add(fresh);
        return fresh;
    }

    /// <summary>SOLO CI: responde al destino y copiar/cortar del arrastre sin enseñar el cuadro.</summary>
#if XOPY_AUTOPRUEBAS
    private Func<TransferList, bool, (bool Move, string Destination, TransferList Target, bool PerItem)?>? _dropPlanForTest;
#endif

    /// <summary>
    /// ARRASTRE, DESPUÉS DE LA LISTA: destino (el mismo de la lista u otro) y copiar o cortar.
    /// Antes se añadía con el destino de la lista y el «copiar» de siempre, sin preguntar.
    /// Null = cancelado.
    /// </summary>
    private (bool Move, string Destination, TransferList Target, bool PerItem)? AskDropDestinationAndOperation(TransferList target, bool move)
    {
#if XOPY_AUTOPRUEBAS
        if (_dropPlanForTest is not null) return _dropPlanForTest(target, move);
#endif

        // AUDITORÍA 3.1.3 (P1 3): DECISIÓN TRANSACCIONAL. Nada de la lista cambia hasta la confirmación final
        // («¿Copiar o cortar?»). Antes, «Otro destino» fijaba los elementos y cambiaba el destino de la lista
        // ANTES de esa pregunta: cancelar dejaba la lista modificada.
        var actual = target.Destination?.Trim() ?? string.Empty;
        string destino;
        CambioDeDestino? cambio = null;
        var porElemento = false;
        if (actual.Length == 0)
        {
            var elegida = ElegirCarpetaParaLista(target, sayNothingIfCancelled: true);
            if (string.IsNullOrWhiteSpace(elegida)) return null;
            destino = elegida.Trim();
            cambio = new CambioDeDestino(string.Empty, destino, PinearNoPropios: false);
            // Lista sin destino con elementos pendientes sin carpeta: lo elegido es SOLO para lo nuevo.
            // Si cambiara la lista, esos pendientes heredarían la carpeta de lo añadido después.
            porElemento = target.Items.Any(PendienteSinCarpeta);
            if (porElemento) cambio = null;
        }
        else
        {
            var donde = PromptDialog.Ask(this, _palette, "¿A qué destino?",
                $"La lista «{target.DisplayName}» copia en:", actual + "\n\n¿Quieres el mismo destino o otro?",
                new[] { "Mismo destino", "Otro destino…", "Cancelar" });
            if (donde == 2) return null;
            if (donde == 1)
            {
                // Se elige la carpeta en un contenedor temporal: la lista conserva SU destino. Si la
                // lista está copiando, lo elegido va a cada elemento nuevo (ver HandleExternalFiles).
                var elegida = ElegirCarpetaParaLista(target, sayNothingIfCancelled: true);
                if (string.IsNullOrWhiteSpace(elegida)) return null;
                destino = elegida.Trim();
                porElemento = IsListRunning(target);
                // Lista parada o sin empezar: el destino de la lista cambia, y lo que ya estaba en ella
                // conserva su carpeta (se fija al destino ANTERIOR). Solo se anota aquí; se aplica al confirmar.
                if (!porElemento) cambio = new CambioDeDestino(actual, destino, PinearNoPropios: true);
            }
            else
            {
                destino = actual;
            }
        }

        var que = PromptDialog.Ask(this, _palette, move ? "¿Cortar?" : "¿Copiar o cortar?",
            "Los archivos que sueltas van a esta carpeta:",
            $"Destino: {destino}\n\n· Copiar: se quedan también donde estaban.\n· Cortar: se quitan del origen en cuanto estén copiados.",
            new[] { "Copiar", "Cortar", "Cancelar" });
        if (que is not (0 or 1)) return null;

        // CONFIRMADO: ahora sí se aplica el cambio (una sola vez), con lo que antes hacía PromptDestinationForList.
        if (cambio is not null && !porElemento)
        {
            AplicarCambioDeDestino(target, cambio);
            if (target == _activeList) _destination.Text = destino;
            _settings.Destination = destino;
            SaveSettingsFile();
            UpdateTargetTab();
            SetStatus("Destino: " + destino);
        }
        return (que == 1, destino, target, porElemento);
    }

    /// <summary>
    /// Cambio de destino de una lista PARADA, decidido pero no aplicado. Pura: construirla no toca la lista.
    /// </summary>
    internal sealed record CambioDeDestino(string Anterior, string Nuevo, bool PinearNoPropios);

    /// <summary>
    /// Aplica un cambio de destino ya confirmado. Los elementos sin carpeta propia se fijan al destino ANTERIOR
    /// (así no se redirigen en silencio) y después cambia el destino de la lista.
    /// </summary>
    internal static void AplicarCambioDeDestino(TransferList target, CambioDeDestino cambio)
    {
        if (cambio.PinearNoPropios) PinUnpinnedItems(target.Items, cambio.Anterior);
        target.Destination = cambio.Nuevo;
    }

    /// <summary>
    /// Pregunta a qué lista de copia añadir los archivos recibidos mientras hay otra
    /// transferencia activa. Cada opción conserva el destino de esa lista o, explícitamente,
    /// lo cambia al destino detectado. Devuelve null si el usuario cancela.
    /// </summary>
    private (TransferList List, bool ChangeDestination)? AskListDecision(
        IReadOnlyList<string> files, string? detectedDestination, bool move)
    {
        _listDecisionOffered++;
#if XOPY_AUTOPRUEBAS
        if (_listDecisionForTest is not null) return _listDecisionForTest(files, detectedDestination, move);
#endif

        // Si XoPy está en la bandeja o minimizado, el cuadro no tendría dónde colgar: se saca antes.
        if (!Visible || WindowState == FormWindowState.Minimized)
        {
            try { RestoreWindow(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        var dlg = new Form
        {
            Text = _lists.Any(IsListRunning)
                ? "Hay otra copia en curso: ¿dónde añado los archivos?"
                : "¿A qué lista añado los archivos?",
            BackColor = _palette.Canvas,
            ForeColor = _palette.Text,
            StartPosition = FormStartPosition.CenterParent,
            // Redimensionable: las rutas largas se leen enteras ensanchando el cuadro, que es
            // mejor que una barra de desplazamiento horizontal (la que salía blanca abajo).
            FormBorderStyle = FormBorderStyle.Sizable,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            MinimumSize = new Size(520, 210),
            // El tamaño DEFINITIVO se calcula abajo con las opciones que haya: este cuadro
            // enseña dos o tres líneas y antes ocupaba media pantalla.
            ClientSize = new Size(560, 240),
        };

        var verb = move ? "mover" : "copiar";
        var destinoTexto = string.IsNullOrWhiteSpace(detectedDestination)
            ? "sin detectar — se preguntará al empezar"
            : detectedDestination;
        var message = new Label
        {
            Text = $"{Format.Files(files.Count)} {Format.Plural(files.Count, "listo", "listos")} para {verb}.\nDestino detectado: {destinoTexto}",
            AutoSize = false,
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 14, 16, 0),
            ForeColor = _palette.Text,
            BackColor = _palette.Canvas,
            Font = new Font("Segoe UI", 9.5f),
        };

        // Una columna que ocupa TODO el ancho y crece hacia abajo. Antes era un
        // FlowLayoutPanel con desplazamiento en las dos direcciones: las líneas largas
        // sacaban una barra horizontal que el tema oscuro pintaba de blanco (la franja
        // blanca del fondo del cuadro) y además cortaban el texto por la derecha.
        var options = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            AutoScroll = true,
            Padding = new Padding(12, 8, 12, 8),
            BackColor = _palette.Canvas,
            AutoSize = false,
        };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var optionTips = new ToolTip { AutoPopDelay = 20000, InitialDelay = 400 };

        var detected = detectedDestination?.Trim() ?? string.Empty;

        TransferList? chosen = null;
        var chosenChangesDestination = false;
        Action? RefreshAddButton = null;

        // Las casillas se crean SIN marcar y se añaden al cuadro; la marca se pone al final,
        // en una sola de ellas. Marcarlas al construirlas (antes de tener padre) saltaba el
        // «solo una a la vez» de Windows y salían DOS opciones marcadas a la vez.
        var choices = new List<RadioButton>();

        RadioButton AddOption(TransferList? list, string text, bool bold = false, bool changeDestination = false)
        {
            var rb = new RadioButton
            {
                Text = text,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Height = 30,
                Margin = new Padding(4, 3, 4, 3),
                ForeColor = _palette.Text,
                BackColor = _palette.Canvas,
                Font = new Font("Segoe UI", 9f, bold ? FontStyle.Bold : FontStyle.Regular),
                // El texto que no quepa se corta con puntos suspensivos y se lee entero en
                // el globo de ayuda: así el cuadro nunca saca barra de desplazamiento lateral.
                AutoEllipsis = true,
                UseMnemonic = false
            };
            optionTips.SetToolTip(rb, text);
            rb.CheckedChanged += (_, _) =>
            {
                if (!rb.Checked) return;
                chosen = list;
                chosenChangesDestination = changeDestination;
                RefreshAddButton?.Invoke();
            };
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            options.Controls.Add(rb, 0, choices.Count);
            choices.Add(rb);
            return rb;
        }

        // «Lista nueva» conserva el comportamiento anterior y queda seleccionada si no hay
        // una lista activa/en pausa que coincida con el destino detectado.
        var nueva = new TransferList
        {
            Name = $"Lista de copia {_lists.Count + 1}",
            Destination = detected
        };
        var newOption = AddOption(nueva,
            $"Abrir en una lista NUEVA (destino: {destinoTexto})", bold: true,
            changeDestination: detected.Length > 0);
        chosen = nueva;
        chosenChangesDestination = detected.Length > 0;
        RadioButton? preferred = null;

        // Enumerable.Reverse: List<T>.Reverse() invierte la lista EN EL SITIO y devuelve void
        // (reordenaría de verdad las listas del usuario). Solo se ofrecen listas que aún
        // admiten trabajo: las activas/en pausa, las que esperan turno y las preparadas;
        // una lista terminada no se ofrece porque tendría que convertirse en otra nueva.
        foreach (var list in Enumerable.Reverse(_lists))
        {
            if (!IsOfferableList(list)) continue;
            var running = IsListRunning(list);

            var listDestination = list.Destination?.Trim() ?? string.Empty;
            var same = listDestination.Length > 0
                && string.Equals(listDestination, detected, StringComparison.OrdinalIgnoreCase);
            var paused = running && EngineOf(list).IsPaused;
            var estado = TransferList.StageText(list.Stage(running, paused));
            var texto = ListOptionText(list.DisplayName, estado, listDestination, detected);
            // Con otro destino, la opción pasa a esa lista Y le cambia el destino (changeDestination).
            var option = AddOption(list, texto, changeDestination: detected.Length > 0 && !same);
            if (same && (list == _activeList || (preferred is null && running))) preferred = option;
        }

        // UNA SOLA MARCA, y siempre después de que todas tengan padre.
        foreach (var rb in choices) rb.Checked = false;
        (preferred ?? newOption).Checked = true;

        // VENTANA A MEDIDA: alto = texto de arriba + una fila por opción + los botones.
        // Nada de 400 px fijos para enseñar dos líneas.
        var optionsHeight = Math.Min(choices.Count * 36 + 16, 340);
        dlg.ClientSize = new Size(560, 56 + optionsHeight + 52);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 8, 12, 8),
            BackColor = _palette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };

        var cancel = Ui.DialogButton("Cancelar", _palette);
        cancel.Width = 110;
        cancel.DialogResult = DialogResult.Cancel;
        var add = Ui.DialogButton($"Añadir a «{(chosen?.DisplayName ?? "la lista")}»", _palette, primary: true);
        add.Width = 230;
        // El botón dice exactamente lo que va a pasar, para no dejar dudas entre «lista
        // actual» y «lista nueva».
        void SyncAddButton()
        {
            add.Text = chosen == nueva
                ? "Abrir en una lista nueva"
                : $"Añadir a «{chosen?.DisplayName ?? "la lista"}»";
        }
        RefreshAddButton = SyncAddButton;
        SyncAddButton();
        add.Click += (_, _) => dlg.DialogResult = DialogResult.OK;
        cancel.Click += (_, _) => dlg.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange(new Control[] { add, cancel });
        dlg.CancelButton = cancel;
        dlg.AcceptButton = add;

        var host = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = _palette.Canvas, Padding = new Padding(0) };
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        host.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        host.Controls.Add(message, 0, 0);
        host.Controls.Add(options, 0, 1);
        host.Controls.Add(buttons, 0, 2);
        dlg.Controls.Add(host);

        // Si XoPy estaba en la bandeja hay que sacarlo: un cuadro de diálogo colgando de una
        // ventana oculta es justo lo que hace que parezca que el pegado «no hizo nada».
        if (!Visible || WindowState == FormWindowState.Minimized)
        {
            try { RestoreWindow(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // Este cuadro se construye a mano (no hereda de los de Dialogs.cs): hay que pedirle
        // a Windows la barra de título oscura y repasar los colores igual que en los demás.
        dlg.HandleCreated += (_, _) => Ui.DarkFrame(dlg, _palette);
        dlg.Shown += (_, _) =>
        {
            Ui.PaintAll(dlg, _palette);
            Ui.DarkScrollbars(dlg, _palette);
        };
        // Sale al frente (ver PromptDialog): un TopMost breve al mostrarse, y luego vuelve a ser normal.
        dlg.Shown += (_, _) => { dlg.TopMost = true; dlg.TopMost = false; dlg.Activate(); };
        using (dlg)
        using (optionTips)
        {
            // Mientras este cuadro está abierto, las peticiones que lleguen esperan (ver HandleExternalFiles).
            _listDecisionOpen = true;
            DialogResult resultado;
            try { resultado = dlg.ShowDialog(this); }
            finally { _listDecisionOpen = false; }
            if (resultado != DialogResult.OK) return null;
        }
        var target = chosen ?? _activeList;
        if (target is null) return null;
        if (!_lists.Contains(target)) _lists.Add(target);
        // La opción elegida manda: no se cambia en silencio un destino solo porque la lista
        // esté en otra tarjeta o porque el Explorador haya detectado una carpeta distinta.
        return (target, chosenChangesDestination);
    }

    /// <summary>
    /// Ruta común para archivos que llegan de fuera (pegado del Explorador, segunda instancia,
    /// arrastrar archivos a la pestaña). Ofrece añadir a la lista actual, a otra lista activa
    /// o crear una lista nueva, y usa el destino detectado sin mostrar un selector de carpeta.
    /// </summary>
    /// <summary>Gestos ya atendidos (anti-eco por clave de gesto, no por tiempo). Ver ExternalGestureGate.</summary>
    private readonly ExternalGestureGate _gestos = new();
    /// <summary>Última respuesta del cuadro de listas: una misma acción (arrastre o pegado seguidos) no vuelve a preguntar.</summary>
    private bool _listDecisionOpen;

    private readonly List<(List<string> Files, string? Destination, bool Move, bool IsPaste, bool FromDrop)> _peticionesDiferidas = new();

    /// <summary>
    /// Entrada de los archivos que llegan de fuera. Con el cuadro «¿A qué lista?» ABIERTO, las peticiones
    /// nuevas (el bucle de mensajes sigue vivo) no abren otro cuadro encima: se aparcan y, al contestar,
    /// se resuelven con LA MISMA respuesta. Si el usuario cancela, no se añade nada de lo aparcado.
    /// </summary>
    private async Task HandleExternalFiles(
        IReadOnlyList<string> files, string? detectedDestination, bool move, bool isPaste = false, bool fromDrop = false,
        string? gestureKey = null)
    {
        // ANTI-ECO (3.1.3, P2 10): se decide por la clave del GESTO, no por parecido en el tiempo. Un eco del mismo
        // gesto se descarta aquí, también mientras el cuadro de listas está abierto (no llega a aparcarse).
        if (!_gestos.TryClaim(gestureKey))
        {
            FileLog.Write("Eco de un gesto ya atendido: se ignora.");
            return;
        }
        if (_listDecisionOpen)
        {
            if (files is { Count: > 0 }) _peticionesDiferidas.Add((files.ToList(), detectedDestination, move, isPaste, fromDrop));
            return;
        }
        await HandleExternalFilesCore(files, detectedDestination, move, isPaste, fromDrop);
        while (_peticionesDiferidas.Count > 0)
        {
            var pendiente = _peticionesDiferidas[0];
            _peticionesDiferidas.RemoveAt(0);
            // Cada petición aparcada PREGUNTA POR SÍ MISMA (C-07): nunca hereda la respuesta de otra.
            await HandleExternalFilesCore(pendiente.Files, pendiente.Destination, pendiente.Move, pendiente.IsPaste, pendiente.FromDrop);
        }
    }

    private async Task HandleExternalFilesCore(
        IReadOnlyList<string> files, string? detectedDestination, bool move, bool isPaste = false, bool fromDrop = false)
    {
        if (files == null || files.Count == 0) return;
        if (IsDisposed) return;

        EnsureDefaultList();
        var target = _activeList;
        if (target is null)
        {
            FileLog.Write("HandleExternalFiles: no hay lista activa (se aborta el pegado).");
            SetStatus("No se pudo preparar la lista de copia. Abre XoPy e inténtalo de nuevo.");
            return;
        }
        bool changeDestination = false;
        string? resolvedDestination = detectedDestination?.Trim();

        var validDetected = !string.IsNullOrWhiteSpace(resolvedDestination)
            && Directory.Exists(resolvedDestination);

        // Se aplican preferencias distintas según el origen: el pegado usa AskWhenPasting;
        // arrastrar, abrir desde otra instancia y otros añadidos usan AskWhenBusy. En ambos
        // casos solo se pregunta si ya hay una transferencia activa/en pausa. En captura no
        // se abre ningún diálogo ni se desvía la lista.
        var activeListEmpty = _activeList is null || _activeList.Items.Count == 0;
        var hasRunningTransfer = _lists.Any(IsListRunning);
        var askWhenBusy = isPaste ? _settings.AskWhenPasting : _settings.AskWhenBusy;
        // (Antes había aquí una rama «quiet» que añadía en silencio a la lista en marcha. Ninguna
        // llamada la usaba ya, y era justo el «se añade sin cuadro» que pidió quitar el usuario.)
        // ARRASTRAR A LA VENTANA: se pregunta SIEMPRE que haya alguna lista a la que añadir
        // (copiando, en pausa, parada o sin empezar). Pegar sigue preguntando solo con copia en marcha.
        var askBecauseOpenList = fromDrop ? _lists.Any(IsOfferableList) : hasRunningTransfer;
        // Cada petición pregunta por sí misma: no se reutiliza la respuesta de otra (C-07).
        if (askBecauseOpenList && askWhenBusy && !_startupRequest.Screenshot)
        {
            var decision = AskListDecision(files, resolvedDestination, move);
            if (decision is null) return;
            target = decision.Value.List;
            changeDestination = decision.Value.ChangeDestination;
            if (fromDrop)
            {
                // ARRASTRE: tras la lista, destino (mismo u otro) y copiar o cortar. El destino
                // «detectado» del arrastre es el de la lista de ahora, así que sin esto se
                // añadía con el destino de la lista y sin preguntar nada más.
                var plan = AskDropDestinationAndOperation(target, move);
                if (plan is null)
                {
                    SetStatus("Cancelado: no se ha añadido nada.");
                    return;
                }
                move = plan.Value.Move;
                target = plan.Value.Target;
                resolvedDestination = plan.Value.Destination;
                // Con la lista copiando, el destino elegido va a cada elemento nuevo (no a la lista).
                changeDestination = plan.Value.PerItem;
            }
        }
        else if (!activeListEmpty && !_startupRequest.Screenshot)
        {
            var decision = AutoListDecision(resolvedDestination ?? string.Empty, files);
            if (decision is null) return;
            target = decision.Value.List;
            changeDestination = decision.Value.ChangeDestination;
        }
        else if (validDetected
                 && !string.Equals(target.Destination, resolvedDestination, StringComparison.OrdinalIgnoreCase))
        {
            changeDestination = true;
        }

        // Respeta la elección explícita del diálogo: una lista activa admite elementos
        // pendientes para la siguiente tanda, y una lista en pausa los conserva hasta que
        // se reanude. La decisión automática ya abre una lista nueva cuando corresponde.

        SwitchToList(target);
        // DESTINO DISTINTO CON LA LISTA COPIANDO: no se cambia el destino de la lista (la copia en
        // marcha seguiría su carpeta). Lo que se añade lleva su propia carpeta, y el motor la usa.
        // Lista sin destino y con pendientes sin carpeta: lo nuevo lleva SU carpeta y la lista no cambia
        // (lo anterior no la hereda; ver FijarDestinoTrasAnadir).
        var sinDestinoConPendientes = target is not null && string.IsNullOrWhiteSpace(target.Destination)
                                      && target.Items.Any(PendienteSinCarpeta);
        var carpetaPropia = changeDestination && !string.IsNullOrEmpty(resolvedDestination)
                            && target is not null && (IsListRunning(target) || sinDestinoConPendientes)
                            && !string.Equals(target.Destination?.Trim(), resolvedDestination, StringComparison.OrdinalIgnoreCase)
            ? resolvedDestination : null;
        if (changeDestination && carpetaPropia is null && !string.IsNullOrEmpty(resolvedDestination) && target is not null)
        {
            // Lo que ya estaba en la lista conserva SU carpeta: el cambio de destino solo vale para lo nuevo.
            // Lo que ya estaba en la lista sin carpeta: con destino previo se fija a él; sin destino previo
            // queda EN ESPERA (no hereda el destino que llega con lo añadido ahora).
            if (string.IsNullOrWhiteSpace(target.Destination)) EsperarPendientesSinCarpeta(target.Items);
            else PinUnpinnedItems(target.Items, target.Destination);
            target.Destination = resolvedDestination;
            _destination.Text = resolvedDestination;
            UpdateTargetTab();
        }

        // El destino ya lo eligió el Explorer/--to: no se vuelve a preguntar. Pero si los
        // archivos llegan ARRASTRADOS a la ventana no hay destino ninguno, y entonces sí hay
        // que preguntar a dónde van antes de empezar a copiar (defecto: se copiaba a la
        // carpeta de la lista anterior sin decir nada).
        var needsFolder = !validDetected
            && target is not null
            && string.IsNullOrWhiteSpace(target.Destination)
            && carpetaPropia is null
            && !_startupRequest.Screenshot;
        var itemCountBeforeAdd = target?.Items.Count ?? 0;
        var idsAntesDeAnadir = IdsOf(target);
        // Un corte puede entrar aunque el mismo archivo ya se esté copiando en esta lista.
        await AddPathsAsync(files, target, askDestination: false, coexistWithCopies: move);
        if (!string.IsNullOrEmpty(carpetaPropia) && target is not null)
        {
            // Solo lo NUEVO lleva la carpeta elegida; lo que ya estaba en la lista sigue como estaba.
            foreach (var nuevo in target.Items.Where(item => !idsAntesDeAnadir.Contains(item.Id)))
                nuevo.DestinationRoot = carpetaPropia;
        }
        if (needsFolder && target is not null && string.IsNullOrWhiteSpace(target.Destination))
        {
            var carpetaElegida = PromptDestinationForList(target, sayNothingIfCancelled: true, nuevos: NuevosDesde(target, idsAntesDeAnadir));
            if (string.IsNullOrWhiteSpace(target.Destination))
            {
                // Con carpeta elegida (lo nuevo ya lleva la suya) el estado lo dice PromptDestinationForList.
                if (!carpetaElegida) SetStatus("Archivos añadidos. Elige la carpeta de destino y pulsa Copiar.");
                return;
            }
        }

        // En modo captura solo se rellena la lista para la imagen: no se abre el selector de
        // carpeta ni se arranca una copia (eso bloqueaba la captura y salía vacía).
        if (_startupRequest.Screenshot) return;

        var operation = move ? OperationType.Move : OperationType.Copy;
        if (target is null) return;
        TransferList lista = target;   // no nulo a partir de aquí

        // El análisis de carpetas puede haber cedido el hilo de la ventana. Volvemos a la
        // lista que el usuario eligió para que el destino y StartTransfer correspondan a esa
        // lista, no a otra que se haya seleccionado mientras se analizaba.
        SwitchToList(lista);
        var addedItems = lista.Items.Count > itemCountBeforeAdd;
        // Lista detenida: pegar o arrastrar pide copiar. Se reanuda (lo cancelado vuelve a pendiente)
        // y así también cuenta lo que se volvió a poner en cola.
        if (lista.Detenida && !IsListRunning(lista))
        {
            // Lo nuevo lleva SU acción (cortar = mover) antes de que la reanudación lo tome.
            MarkAddedItems(lista, idsAntesDeAnadir, move ? OperationType.Move : OperationType.Copy);
            ResumeStoppedList();
            return;
        }
        // Ya estaba en la lista y la copia sigue: no se vuelve a arrancar la lista (eso reordenaba
        // lo pendiente y el archivo volvía a salir el primero). AddPathsAsync ya avisó de «ya estaba».
        if (!addedItems && IsListRunning(lista)) return;
        if (addedItems && IsListRunning(lista))
        {
            // El motor tiene la instantánea de la tanda actual; lo nuevo queda para la
            // siguiente. Conservar aquí Copiar/Mover evita que un «Cortar y pegar» que se
            // añade a una lista activa pierda la operación al esperar a que termine.
            // Cada elemento conserva SU operación (cortado = mover). La tanda que sigue vuelve a
            // la operación con la que corrió la lista, para no mover también lo que se copiaba.
            var enCola = QueueIntoRunningList(lista, idsAntesDeAnadir, operation);
            var verb = operation == OperationType.Move ? "moverán" : "copiarán";
            SetStatus(EngineOf(lista).IsPaused
                ? $"{Format.Files(files.Count)} en «{lista.DisplayName}» (EN PAUSA): se {verb} al reanudar."
                : enCola
                    ? $"{Format.Files(files.Count)} en «{lista.DisplayName}»: se {verb} en el orden de la lista."
                    : $"{Format.Files(files.Count)} en «{lista.DisplayName}»: se {verb} al terminar la tanda de ahora.");
            return;
        }

        // Lo nuevo lleva SU acción (cortado = mover). La tanda arranca en COPIA, la operación por defecto de lo
        // arrastrado: lo que ya estaba en la lista no se mueve por lo que se acaba de cortar.
        MarkAddedItems(lista, idsAntesDeAnadir, operation);
        lista.Queued = false;
        var otras = RunningLists().Count;
        StartTransfer(OperationType.Copy);
        if (otras > 0)
            SetStatus($"Copiando «{lista.DisplayName}» a la vez que las otras {otras}.");
    }

    private void PromptDestinationAndStart(OperationType operation)
    {
        // Si la ventana está en la bandeja, se saca antes de preguntar la carpeta.
        if (!Visible || WindowState == FormWindowState.Minimized)
        {
            try { RestoreWindow(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }

        // Siempre se abre el selector vacío: nunca se propone una carpeta guardada ni
        // Descargas, que es el «destino prefijado» que el usuario no quiere.
        var verb = operation == OperationType.Move ? "mover" : "copiar";
        using var dialog = new FolderBrowserDialog
        {
            Description = $"¿A qué carpeta quieres {verb} los elementos?",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = string.Empty
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var path = dialog.SelectedPath?.Trim() ?? string.Empty;
        if (path.Length == 0) return;
        try { Directory.CreateDirectory(path); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        _destination.Text = path;
        _settings.Destination = path;
        SaveSettingsFile();
        UpdateTargetTab();
        StartTransfer(operation);
    }

    /// <summary>
    /// Pega lo que haya en el portapapeles usando el motor de XoPy. Es ASÍNCRONO y se espera:
    /// antes se hacía <c>_ = AddPathsAsync(...)</c> y acto seguido <c>StartTransfer</c>, así
    /// que la transferencia arrancaba con la lista todavía vacía (en el caso de «cortar» el
    /// motor no encontraba nada y el pegado parecía no hacer nada).
    /// </summary>
    private async Task PasteFromClipboardAsync(string? destination)
    {
        string[] files;
        try
        {
            if (!Clipboard.ContainsFileDropList()) { SetStatus("El portapapeles no contiene archivos."); return; }
            files = Clipboard.GetFileDropList().Cast<string>().Select(RutasDeRed.ParaElevado).ToArray();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            SetStatus("No se pudo leer el portapapeles.");
            return;
        }
        if (files.Length == 0) { SetStatus("El portapapeles no contiene archivos."); return; }

        var move = ShellPasteHook.ClipboardIsCut();
        // Todos los pegados usan la misma ruta de decisión que la integración del Explorador,
        // pero conservan su preferencia específica (AskWhenPasting, separada de AskWhenBusy).
        // La ruta espera a que se añadan los archivos antes de arrancar.
        // Cada pegado propio es un gesto nuevo (clave propia): dos Ctrl+V seguidos con el mismo contenido son dos pegados.
        await HandleExternalFiles(files, destination, move, isPaste: true, gestureKey: "xopy:" + Guid.NewGuid().ToString("N"));
    }
}
