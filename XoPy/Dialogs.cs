using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace XoPy;

internal sealed class PromptDialog : Form
{
    /// <summary>
    /// Último repaso antes de que la ventana se vea: la barra de título se pinta de oscuro
    /// (Windows la hace blanca por su cuenta) y cualquier control que se haya quedado con
    /// los colores del sistema recibe los de la paleta. Es lo que quita las barras blancas.
    /// </summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkFrame(this, _palette!);
        Ui.PaintAll(this, _palette!);
    }

    /// <summary>
    /// Ya con la ventana en pantalla: a estas alturas TODOS los controles tienen su
    /// identificador de Windows, así que es cuando se pueden oscurecer sus barras de
    /// desplazamiento nativas (en Preferencias salían blancas).
    /// </summary>
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Ui.PaintAll(this, _palette!);
        Ui.DarkScrollbars(this, _palette!);
        // Este cuadro sale por encima de lo que esté delante (el Explorador, sobre todo al pegar):
        // un TopMost breve lo saca aunque XoPy no tenga el foco, y luego vuelve a ser normal.
        TopMost = true;
        TopMost = false;
        Activate();
    }

    private readonly CheckBox? _checkBox;
    private readonly Palette _palette;
    public int SelectedIndex { get; private set; }
    public bool CheckboxChecked => _checkBox?.Checked ?? false;

    public PromptDialog(Palette palette, string title, string message, string? detail, string[] buttons, string? checkboxText,
        int defaultIndex = 0, MessageBoxIcon icon = MessageBoxIcon.None)
    {
        defaultIndex = buttons.Length == 0 ? 0 : Math.Clamp(defaultIndex, 0, buttons.Length - 1);
        _palette = palette;
        Text = title;
        BackColor = palette.Canvas;
        ForeColor = palette.Text;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        // EL CUADRO SE HACE TAN ANCHO COMO PIDAN SUS BOTONES. Con 640 px fijos, cuatro
        // botones con texto largo («Elegir otra carpeta…», «Guardar en la carpeta de
        // XoPy») no cabían y se veían cortados; con el tamaño de letra de Windows al
        // 125 % se cortaban hasta los de dos palabras.
        var buttonsWidth = 0;
        try
        {
            using var probe = new Font("Segoe UI", 9f);
            foreach (var caption in buttons)
                buttonsWidth += Math.Max(112, TextRenderer.MeasureText(caption, probe).Width + 32) + 8;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); buttonsWidth = 480; }
        var width = Math.Clamp(buttonsWidth + 56, 640, 1100);
        var inner = width - 80;
        MinimumSize = new Size(width, 0);
        MaximumSize = new Size(width, 1400);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 1,
            BackColor = palette.Canvas,
            Padding = new Padding(20, 18, 20, 14),
            Width = width - 20,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            RowCount = 5
        };
        for (var row = 0; row < 5; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heading = new Label
        {
            Text = title,
            AutoSize = true,
            ForeColor = palette.Text,
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 8)
        };

        var body = new Label
        {
            Text = message,
            AutoSize = true,
            MaximumSize = new Size(inner, 0),
            ForeColor = palette.Text,
            Margin = new Padding(0, 0, 0, 8)
        };

        var detailText = (detail ?? string.Empty).Replace("\r\n", "\n").Replace("\n", "\r\n");
        var detailFont = new Font("Segoe UI", 8.25f);
        // EL TEXTO SE PARTE POR LAS PALABRAS, NO POR LA MITAD DE UNA. El ajuste del
        // TextBox dejaba renglones como «…no se ha podido abrir. Cié» / «rralo y vuelve a
        // intentarlo» (está en la captura del usuario). Se parte aquí, a mano y midiendo
        // con la letra de verdad, y al control le llega ya repartido.
        detailText = WrapWords(detailText, detailFont, inner - 24);
        // El alto se MIDE con el texto real. Antes eran 76 px fijos: el mensaje salía
        // recortado y, encima, con la barra de desplazamiento bajada, así que se leía por la
        // mitad («…bloqueado, activa Saltar permisos en Opciones»).
        var detailHeight = 76;
        try
        {
            var measured = TextRenderer.MeasureText(detailText, detailFont, new Size(inner - 12, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            detailHeight = Math.Clamp(measured.Height + 16, 48, 300);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var detailBox = new TextBox
        {
            Text = detailText,
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.None,
            Size = new Size(inner, detailHeight),
            TabStop = false,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = palette.SurfaceAlt,
            ForeColor = palette.Muted,
            Font = detailFont,
            Margin = new Padding(0, 0, 0, 10)
        };
        if (string.IsNullOrEmpty(detail)) detailBox.Visible = false;

        if (!string.IsNullOrEmpty(checkboxText))
        {
            _checkBox = new CheckBox
            {
                Text = checkboxText,
                AutoSize = true,
                ForeColor = palette.Text,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, 10)
            };
        }

        var buttonRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = palette.Canvas,
            WrapContents = false
        };
        // EL BOTÓN PREDETERMINADO es el que indica quien llama (defaultIndex), no siempre el primero:
        // con «Sí / No» y Intro, en una confirmación de borrado, Intro tiene que dar «No».
        Button? predeterminado = null;
        for (var i = buttons.Length - 1; i >= 0; i--)
        {
            var index = i;
            var button = Ui.DialogButton(buttons[i], palette, i == defaultIndex);
            if (i == defaultIndex) predeterminado = button;
            button.Click += (_, _) =>
            {
                SelectedIndex = index;
                DialogResult = DialogResult.OK;
                Close();
            };
            buttonRow.Controls.Add(button);
        }

        // Icono del tipo de aviso (advertencia, error, pregunta, información), dibujado con el icono del sistema.
        Control headingControl = heading;
        var sysIcon = SystemIconFor(icon);
        if (sysIcon is not null)
        {
            var header = new TableLayoutPanel
            {
                AutoSize = true,
                ColumnCount = 2,
                BackColor = palette.Canvas,
                Dock = DockStyle.Top,
                Margin = new Padding(0, 0, 0, 8)
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.Controls.Add(new PictureBox
            {
                Image = sysIcon.ToBitmap(),
                SizeMode = PictureBoxSizeMode.AutoSize,
                BackColor = palette.Canvas,
                Margin = new Padding(0, 2, 12, 0)
            }, 0, 0);
            header.Controls.Add(heading, 1, 0);
            headingControl = header;
        }

        Control checkControl = _checkBox is null
            ? new Panel { Height = 0, BackColor = Color.Transparent }
            : _checkBox;

        layout.Controls.Add(headingControl, 0, 0);
        layout.Controls.Add(body, 0, 1);
        layout.Controls.Add(detailBox, 0, 2);
        layout.Controls.Add(checkControl, 0, 3);
        layout.Controls.Add(buttonRow, 0, 4);
        Controls.Add(layout);

        // Siempre empezando por la PRIMERA línea del detalle.
        Shown += (_, _) =>
        {
            try
            {
                detailBox.SelectionStart = 0;
                detailBox.SelectionLength = 0;
                NativeTheme.ScrollToTop(detailBox);
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            ActiveControl = null;
        };
        // Intro pulsa el botón PREDETERMINADO; Esc, el último (la opción que no hace nada: «No» o «Cancelar»).
        AcceptButton = predeterminado;
        CancelButton = buttonRow.Controls.Count > 0 ? buttonRow.Controls[0] as Button : null;
    }

    /// <summary>
    /// Reparte el texto en renglones que quepan en <paramref name="width"/> píxeles
    /// cortando SIEMPRE por un hueco entre palabras. Si una sola palabra no cabe (una ruta
    /// larga, por ejemplo), se parte por la última barra de carpeta y, si tampoco la hay,
    /// por donde toque: más vale una ruta partida por una barra que una palabra partida.
    /// </summary>
    private static string WrapWords(string text, Font font, int width)
    {
        if (string.IsNullOrEmpty(text) || width < 60) return text;

        int Ancho(string value) => TextRenderer.MeasureText(value, font,
            new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;

        var salida = new StringBuilder();
        foreach (var parrafo in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (salida.Length > 0) salida.Append("\r\n");
            if (parrafo.Length == 0) continue;

            var linea = new StringBuilder();
            foreach (var palabra in parrafo.Split(' '))
            {
                var candidata = linea.Length == 0 ? palabra : linea + " " + palabra;
                if (Ancho(candidata) <= width) { linea.Clear().Append(candidata); continue; }

                if (linea.Length > 0) { salida.Append(linea).Append("\r\n"); linea.Clear(); }

                // La palabra sola tampoco cabe: se parte por barras de carpeta si las tiene.
                var resto = palabra;
                while (Ancho(resto) > width && resto.Length > 1)
                {
                    var corte = resto.Length;
                    while (corte > 1 && Ancho(resto[..corte]) > width) corte--;
                    var barra = resto.LastIndexOfAny(new[] { '\\', '/' }, Math.Min(corte, resto.Length - 1));
                    if (barra > 0) corte = barra + 1;
                    salida.Append(resto[..corte]).Append("\r\n");
                    resto = resto[corte..];
                }
                linea.Append(resto);
            }
            salida.Append(linea);
        }
        return salida.ToString();
    }

    public static int Ask(IWin32Window owner, Palette palette, string title, string message, string? detail, string[] buttons)
        => Ask(owner, palette, title, message, detail, buttons, null, out _);

    /// <summary>Pregunta con botón predeterminado (Intro) e icono de aviso.</summary>
    public static int Ask(IWin32Window owner, Palette palette, string title, string message, string? detail, string[] buttons,
        int defaultIndex, MessageBoxIcon icon)
    {
        using var dialog = new PromptDialog(palette, title, message, detail, buttons, null, defaultIndex, icon);
        var result = dialog.ShowDialog(owner);
        return result == DialogResult.OK ? dialog.SelectedIndex : Math.Max(0, buttons.Length - 1);
    }

    /// <summary>Icono del sistema para cada tipo de aviso; null si no lleva icono.</summary>
    internal static Icon? SystemIconFor(MessageBoxIcon icon) => icon switch
    {
        MessageBoxIcon.Warning => SystemIcons.Warning,
        MessageBoxIcon.Error => SystemIcons.Error,
        MessageBoxIcon.Question => SystemIcons.Question,
        MessageBoxIcon.Information => SystemIcons.Information,
        _ => null
    };

    public static int Ask(IWin32Window owner, Palette palette, string title, string message, string? detail, string[] buttons,
        string? checkboxText, out bool checkedState)
    {
        using var dialog = new PromptDialog(palette, title, message, detail, buttons, checkboxText);
        var result = dialog.ShowDialog(owner);
        checkedState = dialog.CheckboxChecked;
        return result == DialogResult.OK ? dialog.SelectedIndex : Math.Max(0, buttons.Length - 1);
    }
}

internal sealed class OptionsDialog : Form
{
    /// <summary>
    /// Último repaso antes de que la ventana se vea: la barra de título se pinta de oscuro
    /// (Windows la hace blanca por su cuenta) y cualquier control que se haya quedado con
    /// los colores del sistema recibe los de la paleta. Es lo que quita las barras blancas.
    /// </summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkFrame(this, _palette!);
        Ui.PaintAll(this, _palette!);
    }

    /// <summary>
    /// Ya con la ventana en pantalla: a estas alturas TODOS los controles tienen su
    /// identificador de Windows, así que es cuando se pueden oscurecer sus barras de
    /// desplazamiento nativas (en Preferencias salían blancas).
    /// </summary>
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Ui.PaintAll(this, _palette!);
        Ui.DarkScrollbars(this, _palette!);
    }

    private readonly Palette _palette;
    private readonly TabControl _tabs;
    private Button? _advancedBack;
    private bool _advancedShown;
    private readonly TextBox _destination;
    private readonly ChoiceButton _theme;
    private readonly CheckBox _confirmDelete;
    private readonly CheckBox _minimizeToTray;
    private readonly CheckBox _alwaysTrayIcon;
    private readonly CheckBox _startWithWindows;
    private readonly CheckBox _startMinimized;
    private readonly CheckBox _multiThread;
    private readonly CheckBox _multiThreadAuto;
    private readonly CheckBox _showMenuBar;
    private readonly CheckBox _showJobs;
    private readonly NumericUpDown _parallel;
    private readonly NumericUpDown _buffer;
    private readonly CheckBox _preserveTimestamps;
    private readonly CheckBox _recycleBin;
    private readonly ChoiceButton _verifyAlgorithm;
    private readonly CheckBox _verifyAfterCopy;
    private readonly ChoiceButton _conflict;
    private readonly ChoiceButton _onError;
    private readonly NumericUpDown _retries;
    private readonly CheckBox _replaceCopier;
    private readonly CheckBox _askWhenBusy;
    private readonly CheckBox _askWhenPasting;
    private readonly CheckBox _showFullPath;
    private readonly CheckBox _sound;
    /// <summary>Ruta del .wav elegido para el aviso de fin (vacío = el del sistema).</summary>
    private string _finishSound = string.Empty;
    private readonly Label _soundLabel = new();
    private readonly CheckBox _openDestination;
    private readonly CheckBox _closeWhenDone;
    private readonly CheckBox _shutdown;
    private readonly ListBox _favorites;
    private readonly CheckBox _copyLocked;
    private readonly ChoiceButton _engine;
    private readonly CheckBox _resumePartials;
    private readonly CheckBox _writeChecksums;
    private readonly NumericUpDown _securePasses;
    private readonly ListBox _extraDestinations;
    // Opciones en una sola pantalla, todo en español.
    private readonly CheckBox _registerCopyManager;
    private readonly CheckBox _confirmDragDrop;
    private readonly CheckBox _defaultCopyManager;
    private readonly CheckBox _onlyWhenDropOff;
    private readonly CheckBox _addExplorerMenu;
    private readonly CheckBox _verifyWithChecksum;
    private readonly CheckBox _alwaysOnTop;
    private readonly CheckBox _checkFreeSpace;
    private readonly CheckBox _systemWriteCache;
    private readonly CheckBox _notifyDone;
    private readonly CheckBox _showHashes;
    private readonly NumericUpDown _maxJobs;
    private readonly TextBox _fastDevices;
    private readonly TextBox _slowDevices;
    private readonly ChoiceButton _language;
    private readonly ChoiceButton _windowMode;

    public AppSettings Result { get; }

    public OptionsDialog(AppSettings settings, Palette palette)
    {
        _palette = palette;
        Result = CloneSettings(settings);
        _favorites = new ListBox();
        _extraDestinations = new ListBox();

        Text = "Preferencias";
        BackColor = palette.Canvas;
        ForeColor = palette.Text;
        Font = new Font("Segoe UI", 9f);
        // Ventana redimensionable.
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = true;
        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        // Más ancha que antes (1000): con 1000 las frases largas de la columna derecha se cortaban.
        // 3.2.0: tamaño ajustado al contenido (captura del usuario: la ventana salía muy grande y vacía).
        // Se reparte el espacio de la ventana por las pestañas y cada página se desplaza si no cabe.
        ClientSize = new Size(Math.Min(900, Math.Max(760, workArea.Width - 120)),
            Math.Min(640, Math.Max(540, workArea.Height - 60)));
        // 3.1.3 (P2 13): el mínimo nunca supera el área de trabajo (pantallas pequeñas y escalas altas).
        MinimumSize = EscalaDialogos.MinimoEnArea(new Size(720, 520), workArea, 24);


        // DarkTabs y no TabControl: el de serie se enmarca solo en blanco (ver Theme.cs).
        _tabs = new DarkTabs(palette)
        {
            Dock = DockStyle.Fill,
            // FRANJA BLANCA DE LAS PESTAÑAS: el trozo de renglón que sobraba a la derecha lo
            // pintaba Windows de blanco. «FillToRight» no sirve (solo estira cuando hay
            // varios renglones y, además, ignora el ancho que se le pide), así que se usa
            // ancho fijo y en FitTabWidths se reparte el ancho ENTERO entre las pestañas.
            SizeMode = TabSizeMode.Fixed,
            ItemSize = new Size(96, 24),
            Padding = new Point(12, 6),
            // El dibujo entero lo hace DarkTabs (ver Theme.cs); se deja en owner-draw para
            // que, si Windows llegara a pintar por su cuenta, no escriba las pestañas con
            // los colores del tema claro.
            DrawMode = TabDrawMode.OwnerDrawFixed,
            // EN VARIAS FILAS por si el ancho no basta: ahora son tres pestañas, así que
            // normalmente caben en una sola fila y se ven todas a la vez.
            // 3.2.0: UNA sola fila. Con Multiline, si el ancho se calculaba antes de tiempo, Windows partía las
            // tres pestañas en dos renglones (captura del usuario: «Sistema» sola en la segunda fila).
            Multiline = false,
            Font = new Font("Segoe UI", 9f)
        };
        _tabs.HandleCreated += (_, _) => FitTabWidths();
        // Al cambiar el tamaño del cuadro hay que repartir otra vez: si no, vuelve a
        // asomar el hueco sin pintar al ensanchar la ventana.
        _tabs.SizeChanged += (_, _) => FitTabWidths();
        // Cada página crea su barra de desplazamiento la PRIMERA vez que se muestra, y
        // Windows la pinta blanca mientras no se le pida el tema oscuro para ese control.
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            try { BeginInvoke(new Action(() => Ui.DarkScrollbars(this, _palette))); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        };
        // La vista principal es de una sola pantalla; las pestañas siguen
        // existiendo solo para las opciones avanzadas, que se abren desde un botón.
        _tabs.Visible = false;

        _destination = TextBox(settings.Destination);
        _theme = new ChoiceButton(palette, new[] { "Oscuro", "Claro" }, settings.DarkTheme ? 0 : 1);
        _confirmDelete = Check("Pedir confirmación antes de eliminar", settings.ConfirmDelete);
        _minimizeToTray = Check("Minimizar en el área de notificación al cerrar la ventana", settings.MinimizeToTray);
        _alwaysTrayIcon = Check("Mantener también el icono junto al reloj con la ventana abierta (dos iconos)",
            settings.AlwaysShowTrayIcon);
        // Copia instalada: su propia opción (tarea de inicio de sesión). Copia portable: otra, desactivada de fábrica.
        var instalada = ShellIntegration.EsCopiaInstalada();
        var textoArranque = instalada
            ? "Iniciar XoPy al encender el equipo (al iniciar sesión, en segundo plano)"
            : ShellIntegration.HayCopiaInstalada()
                ? "Iniciar XoPy al encender el equipo (ya hay una copia instalada que se encarga de esto)"
                : "Iniciar XoPy al encender el equipo (solo esta copia portable; desactivado de fábrica)";
        _startWithWindows = Check(textoArranque, ShellIntegration.ArranqueSolicitado(settings));
        // Se aclara el alcance: abrir XoPy a mano SIEMPRE muestra la ventana. Esta casilla
        // solo afecta al arranque automático con Windows.
        _startMinimized = Check("Al iniciar con Windows, arrancar en el área de notificación", settings.StartMinimized);

        _multiThreadAuto = Check("Decidir solo: XoPy elige cuántos archivos copiar a la vez (según discos, tamaños y tipos)", settings.MultiThreadAuto);
        _multiThread = Check("Copiar varios archivos a la vez (si no decide solo, lo que marques aquí)", settings.MultiThreadCopy);
        _showMenuBar = Check("Mostrar la barra de menús superior", settings.ShowMenuBar);
        _showJobs = Check("Mostrar el historial de listas de copia (se puede ocultar con el botón « de la lista)",
            settings.ShowJobs);
        _parallel = Numeric(settings.Parallelism, 1, 16, 1);
        _buffer = Numeric(settings.BufferKiB, 64, 8192, 64);
        _preserveTimestamps = Check("Conservar las fechas de modificación", settings.PreserveTimestamps);
        _recycleBin = Check("Enviar a la Papelera de reciclaje al eliminar", settings.UseRecycleBin);
        _copyLocked = Check("Saltar permisos (archivos bloqueados o sin acceso)", settings.CopyLockedFiles);
        _engine = new ChoiceButton(palette, new[] { "Nativo — CopyFileEx (recomendado)", "Robocopy — muchos archivos y redes", "Administrado — máxima compatibilidad" }, (int)settings.Engine);
        _engine.SelectedIndexChanged += (_, _) => { };
        _resumePartials = Check("Reanudar copias parciales al reintentar", settings.ResumePartials);
        _writeChecksums = Check("Crear un archivo de checksums al terminar", settings.WriteChecksumFile);
        _securePasses = Numeric(settings.SecureDeletePasses, 0, 7, 1);
        _extraDestinations.Items.AddRange(settings.ExtraDestinations.Cast<object>().ToArray());

        _verifyAlgorithm = new ChoiceButton(palette, new[]
        {
            "Sin verificación", "CRC32", "MD5", "SHA-1", "SHA-256", "SHA-512"
        }, (int)settings.Verify);
        _verifyAfterCopy = Check("Verificar cada archivo después de copiarlo", settings.VerifyAfterCopy);

        _conflict = new ChoiceButton(palette, new[]
        {
            "Preguntar", "Sobrescribir siempre", "Omitir", "Cambiar nombre",
            "Sobrescribir si es más antiguo", "Sobrescribir si es más pequeño"
        }, (int)settings.Conflict);
        _onError = new ChoiceButton(palette,
            new[] { "Preguntar", "Reintentar automáticamente", "Omitir el archivo", "Detener la transferencia" },
            (int)settings.OnError);
        _retries = Numeric(settings.RetryCount, 0, 20, 1);

        _replaceCopier = Check("Sustituir el copiador de Windows: Ctrl+V y Mayús+Insert en el Explorador abren XoPy",
            settings.ReplaceWindowsCopier);
        _askWhenBusy = Check("Al soltar o añadir archivos con una lista abierta, preguntar a qué lista van", settings.AskWhenBusy);
        // Solo pregunta cuando ya hay una copia activa; en una XoPy inactiva el pegado
        // sigue siendo inmediato. De fábrica se activa para evitar mezclar transferencias.
        _askWhenPasting = Check("Al pegar si hay otra copia activa, preguntar a qué lista añadir", settings.AskWhenPasting);
        _showFullPath = Check("Mostrar la ruta completa de cada archivo en la lista", settings.ShowFullPath);

        _sound = Check("Reproducir un sonido al terminar", settings.PlaySoundWhenDone);
        _finishSound = settings.FinishSoundFile ?? string.Empty;
        _openDestination = Check("Abrir la carpeta de destino al terminar", settings.OpenDestinationWhenDone);
        _closeWhenDone = Check("Cerrar XoPy al terminar", settings.CloseWhenDone);
        _shutdown = Check("Apagar el equipo al terminar", settings.ShutdownWhenDone);

        _favorites.Items.AddRange(settings.Favorites.Cast<object>().ToArray());

        // --- Opciones de la pantalla principal (en español) ---
        _registerCopyManager = Check("Registrar XoPy como gestor de copia", settings.ReplaceWindowsCopier);
        _confirmDragDrop = Check("Confirmar al arrastrar y soltar", settings.ConfirmDragDrop);
        _defaultCopyManager = Check("Usar XoPy como gestor de copias predeterminado", settings.ReplaceWindowsCopier);
        _onlyWhenDropOff = Check("Solo cuando BLOQ DESPL está apagado", settings.OnlyWhenScrollLockOff);
        _addExplorerMenu = Check("Añadir al menú contextual del Explorador", settings.ExplorerIntegration);
        _verifyWithChecksum = Check("Verificar cada archivo contra una suma de comprobación", settings.VerifyAfterCopy);
        _alwaysOnTop = Check("Siempre visible", settings.AlwaysOnTop);
        _checkFreeSpace = Check("Comprobar el espacio libre", settings.CheckFreeSpace);
        _systemWriteCache = Check("Usar caché de escritura del sistema", settings.UseSystemWriteCache);
        _notifyDone = Check("Notificar al terminar", settings.PlaySoundWhenDone || settings.OpenDestinationWhenDone);
        _showHashes = Check("Mostrar las columnas de suma de comprobación", settings.ShowHashes);
        _maxJobs = Numeric(settings.MaxActiveJobs, 1, 32, 1);
        _maxJobs.Width = 62;
        _fastDevices = TextBox(settings.FastDevices);
        _fastDevices.PlaceholderText = @"Ejemplo: C:, C:\Ruta, \\Servidor\recurso";
        _slowDevices = TextBox(settings.SlowDevices);
        _slowDevices.PlaceholderText = @"Ejemplo: D:, \\PC-lento\datos";
        _language = new ChoiceButton(palette, new[] { "Español", "English" }, settings.Language == "en" ? 1 : 0);
        _language.Width = 170;
        // Modo de ventana al abrir. «Solo el progreso» esconde la lista de archivos y las
        // pestañas (quedan la barra de botones, el progreso y el pie), «Completa» enseña la
        // ventana entera y «Automático» usa la reducida solo al abrirse para copiar algo.
        // Se vuelve a la vista completa con el botón «Mostrar lista» o con F9.
        _windowMode = new ChoiceButton(palette, new[] { "Solo el progreso", "Completa", "Automático" },
            Math.Clamp(settings.WindowMode, 0, 2));
        _windowMode.Width = 170;

        // COPIA PORTABLE: las opciones del Explorador solo las gestiona la copia instalada (ver
        // ShellIntegration.Apply). Aquí se muestran desactivadas y con el motivo, en vez de parecer que hacen algo.
        if (!instalada)
        {
            const string soloInstalada = " (solo en la copia instalada)";
            _registerCopyManager.Text += soloInstalada;
            _defaultCopyManager.Text += soloInstalada;
            _addExplorerMenu.Text += soloInstalada;
            _replaceCopier.Text += soloInstalada;
            _registerCopyManager.Enabled = false;
            _defaultCopyManager.Enabled = false;
            _addExplorerMenu.Enabled = false;
            _replaceCopier.Enabled = false;
        }

        BuildPages();
        _tabs.SelectedIndex = 0;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = palette.Surface,
            Padding = new Padding(14, 11, 14, 11)
        };
        var cancel = Ui.DialogButton("Cancelar", palette);
        cancel.DialogResult = DialogResult.Cancel;
        var ok = Ui.DialogButton("Guardar", palette, true);
        ok.Click += (_, _) =>
        {
            CaptureValues();
            DialogResult = DialogResult.OK;
            Close();
        };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        // 3.2.2: «← Volver a las opciones» se crea UNA vez y va en la fila de Guardar/Cancelar. Antes vivía dentro
        // de la pantalla principal: al ocultarla para ver las opciones avanzadas, el propio botón de volver se
        // ocultaba y no había forma de regresar.
        _advancedBack = Ui.DialogButton("← Volver a las opciones", palette);
        Ui.Fit(_advancedBack, 210, 30);
        _advancedBack.Margin = new Padding(0, 0, 8, 0);
        _advancedBack.Visible = false;
        _advancedBack.Click += (_, _) => CloseAdvanced();
        buttons.Controls.Add(_advancedBack);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = palette.Canvas,
            RowCount = 3
        };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));   // pestañas: solo avanzadas
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.Controls.Add(BuildMainSettings(), 0, 0);
        root.Controls.Add(_tabs, 0, 1);
        root.Controls.Add(buttons, 0, 2);
        Controls.Add(root);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    /// <summary>
    /// Con el escalado DPI del sistema, el tamaño fijado en el constructor se multiplica y
    /// el diálogo acababa más alto que la pantalla (los botones quedaban bajo la barra de
    /// tareas). Ya cargado, se recorta al área de trabajo real.
    /// </summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(this).WorkingArea;
        var maxWidth = area.Width - 24;
        var maxHeight = area.Height - 24;
        if (Width > maxWidth || Height > maxHeight)
        {
            Width = Math.Min(Width, maxWidth);
            Height = Math.Min(Height, maxHeight);
        }
        Location = new Point(
            area.X + Math.Max(0, (area.Width - Width) / 2),
            area.Y + Math.Max(0, (area.Height - Height) / 2));
    }

    /// <summary>
    /// Pantalla principal de Preferencias, en dos columnas
    /// (Integración con Shell · Ventana · Al finalizar · Cola · Idioma · Dispositivos)
    /// pero con todos los textos en español.
    /// </summary>
    private Control BuildMainSettings()
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = _palette.Canvas,
            Padding = new Padding(16, 14, 16, 8)
        };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // ---------------- columna izquierda ----------------
        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = _palette.Canvas,
            Margin = new Padding(0, 0, 14, 0)
        };
        left.Controls.Add(SectionTitle("Integración con el Explorador"));
        left.Controls.Add(Stack(_registerCopyManager, Indent(_defaultCopyManager)));
        left.Controls.Add(Hint("Añade XoPy a los comandos de copiar y pegar del Explorador. " +
                               "Con el gestor predeterminado, Ctrl+V abre XoPy en lugar de la copia de Windows."));
        left.Controls.Add(Stack(_confirmDragDrop, _onlyWhenDropOff));
        left.Controls.Add(Stack(_addExplorerMenu));
        left.Controls.Add(Stack(_verifyWithChecksum));
        left.Controls.Add(Spacer(14));
        left.Controls.Add(SectionTitle("Cola"));
        left.Controls.Add(Stack(Inline("Trabajos activos como máximo:", _maxJobs)));
        left.Controls.Add(Spacer(10));
        left.Controls.Add(SectionTitle("Dispositivos rápidos"));
        left.Controls.Add(_fastDevices);
        left.Controls.Add(Hint("Ejemplo: C:, C:\\Ruta, \\\\Servidor\\recurso. Varios, separados por punto y coma."));
        left.Controls.Add(Spacer(10));
        left.Controls.Add(SectionTitle("Dispositivos lentos"));
        left.Controls.Add(_slowDevices);
        left.Controls.Add(Hint("Ejemplo: D:, \\\\PC-lento\\datos. Se procesan después que los rápidos."));

        // ---------------- columna derecha ----------------
        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = _palette.Canvas,
            Margin = new Padding(0)
        };
        right.Controls.Add(SectionTitle("Ventana"));
        right.Controls.Add(Inline("Al abrir:", _windowMode));
        right.Controls.Add(Stack(_alwaysOnTop));
        right.Controls.Add(Inline("Idioma:", _language));
        right.Controls.Add(Inline("Tema:", _theme));
        right.Controls.Add(Spacer(12));
        right.Controls.Add(SectionTitle("Al finalizar"));
        right.Controls.Add(Stack(_notifyDone));
        right.Controls.Add(Stack(_sound));
        // ═══ Y SE PUEDE CAMBIAR EL SONIDO ═══
        // Pedido del usuario: avisar al terminar y poder poner el sonido que él quiera.
        _soundLabel.AutoSize = true;
        _soundLabel.ForeColor = _palette.Muted;
        _soundLabel.BackColor = Color.Transparent;
        _soundLabel.Margin = new Padding(22, 6, 0, 0);
        _soundLabel.Text = SoundCaption();
        var elegirSonido = Ui.DialogButton("Elegir sonido…", _palette);
        elegirSonido.Width = 130;
        elegirSonido.Click += (_, _) =>
        {
            using var dialogo = new OpenFileDialog
            {
                Title = "Elige el sonido que sonará al terminar la copia",
                Filter = "Sonidos de Windows (*.wav)|*.wav|Todos los archivos (*.*)|*.*",
                InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media")
            };
            if (dialogo.ShowDialog(this) != DialogResult.OK) return;
            _finishSound = dialogo.FileName;
            _soundLabel.Text = SoundCaption();
            _sound.Checked = true;
            ProbarSonido();
        };
        var sonidoSistema = Ui.DialogButton("El del sistema", _palette);
        sonidoSistema.Width = 120;
        sonidoSistema.Click += (_, _) =>
        {
            _finishSound = string.Empty;
            _soundLabel.Text = SoundCaption();
        };
        var probar = Ui.DialogButton("Probar", _palette);
        probar.Width = 90;
        probar.Click += (_, _) => ProbarSonido();
        var fila = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(22, 2, 0, 6)
        };
        fila.Controls.Add(elegirSonido);
        fila.Controls.Add(sonidoSistema);
        fila.Controls.Add(probar);
        right.Controls.Add(_soundLabel);
        right.Controls.Add(fila);
        right.Controls.Add(Stack(_openDestination));
        right.Controls.Add(Spacer(12));
        right.Controls.Add(SectionTitle("Comportamiento"));
        right.Controls.Add(Stack(_checkFreeSpace));
        right.Controls.Add(Stack(_systemWriteCache));
        right.Controls.Add(Stack(_showHashes));
        right.Controls.Add(Stack(_showFullPath));
        right.Controls.Add(Stack(_askWhenPasting));
        right.Controls.Add(Stack(_askWhenBusy));
        right.Controls.Add(Stack(_minimizeToTray, _startWithWindows));
        right.Controls.Add(Stack(_alwaysTrayIcon));

        // Cada columna pide al menos el ancho de su texto más largo: si la ventana es estrecha aparece
        // la barra horizontal de su panel en vez de cortar las frases («preguntar a qu…»).
        left.MinimumSize = new Size(AnchoNatural(left) + 16, 0);
        right.MinimumSize = new Size(AnchoNatural(right) + 16, 0);

        var columns = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = _palette.Canvas
        };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));

        // Cada columna en un panel con scroll: en pantallas bajas (como la del CI, 577 px)
        // todo el contenido sigue siendo accesible sin tapar los botones inferiores.
        var leftScroll = new Panel { Dock = DockStyle.Fill, BackColor = _palette.Canvas, AutoScroll = true };
        left.AutoScroll = false;
        left.Dock = DockStyle.Top;
        left.AutoSize = true;
        left.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        // Un dedo de aire por debajo: sin él, la ÚLTIMA opción quedaba pegada al borde y,
        // con la letra del sistema un poco más grande, se cortaba por la mitad y parecía
        // que no estaba (queja del usuario: «la última opción marcada no se ve»).
        left.Padding = new Padding(0, 0, 0, 18);
        leftScroll.Controls.Add(left);

        var rightScroll = new Panel { Dock = DockStyle.Fill, BackColor = _palette.Canvas, AutoScroll = true };
        right.AutoScroll = false;
        right.Dock = DockStyle.Top;
        right.AutoSize = true;
        right.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        right.Padding = new Padding(0, 0, 0, 18);
        rightScroll.Controls.Add(right);

        columns.Controls.Add(leftScroll, 0, 0);
        columns.Controls.Add(rightScroll, 1, 0);

        var advanced = Ui.DialogButton("Opciones avanzadas…", _palette);
        Ui.Fit(advanced, 180, 30);
        advanced.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        advanced.Margin = new Padding(0, 8, 0, 0);
        advanced.Click += (_, _) => ShowAdvanced();

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Canvas,
            Margin = new Padding(0)
        };
        bottom.Controls.Add(advanced);

        page.RowStyles.Clear();
        page.RowCount = 2;
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        page.Controls.Add(columns, 0, 0);
        page.SetColumnSpan(columns, 2);
        page.Controls.Add(bottom, 0, 1);
        page.SetColumnSpan(bottom, 2);
        return page;
    }

    /// <summary>Ancho que necesita un bloque con todo su texto (su control más ancho, con márgenes).</summary>
    private static int AnchoNatural(Control control)
    {
        var ancho = control.PreferredSize.Width + control.Margin.Horizontal;
        foreach (Control hijo in control.Controls) ancho = Math.Max(ancho, AnchoNatural(hijo));
        return ancho;
    }

    /// <summary>Muestra las pestañas de opciones avanzadas (destino, motor, verificación…).</summary>
    private void ShowAdvanced()
    {
        if (_advancedShown) return;
        _advancedShown = true;

        var host = _tabs.Parent as TableLayoutPanel;
        // 3.2.2: el cambio de pantalla se hace con el diseño suspendido y se reanuda una sola vez (sin parpadeos).
        host?.SuspendLayout();
        _tabs.SuspendLayout();
        if (host is not null)
        {
            // Se oculta la pantalla principal y se muestra la de pestañas avanzadas.
            host.RowStyles[0].SizeType = SizeType.Absolute;
            host.RowStyles[0].Height = 0;
            host.RowStyles[1].SizeType = SizeType.Percent;
            host.RowStyles[1].Height = 100;
            var main = host.GetControlFromPosition(0, 0);
            if (main is not null) main.Visible = false;
        }
        _tabs.Visible = true;
        _tabs.BringToFront();
        FitTabWidths();

        if (_advancedBack is not null) _advancedBack.Visible = true;
        _tabs.ResumeLayout(true);
        host?.ResumeLayout(true);

        // Las pestañas avanzadas NACEN aquí: cuando se abrió la ventana todavía no tenían
        // identificador de Windows, así que el oscurecido de barras de desplazamiento que
        // se hace en OnShown no llegó a tocarlas y salía la franja blanca de la derecha.
        // Se repite ahora, y otra vez cada vez que se cambia de pestaña (cada página crea
        // su barra la primera vez que se muestra).
        try { BeginInvoke(new Action(() => Ui.DarkScrollbars(this, _palette))); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void CloseAdvanced()
    {
        var host = _tabs.Parent as TableLayoutPanel;
        host?.SuspendLayout();
        _tabs.SuspendLayout();
        _tabs.Visible = false;
        if (host is not null)
        {
            host.RowStyles[0].SizeType = SizeType.Percent;
            host.RowStyles[0].Height = 100;
            host.RowStyles[1].SizeType = SizeType.Absolute;
            host.RowStyles[1].Height = 0;
            var main = host.GetControlFromPosition(0, 0);
            if (main is not null) main.Visible = true;
        }
        if (_advancedBack is not null) _advancedBack.Visible = false;
        _tabs.ResumeLayout(true);
        host?.ResumeLayout(true);
        _advancedShown = false;
    }

    private Label SectionTitle(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = _palette.Text,
        Font = new Font("Segoe UI", 9.25f, FontStyle.Bold),
        BackColor = Color.Transparent,
        Margin = new Padding(0, 2, 0, 6)
    };

    /// <summary>Texto explicativo pequeño y apagado (el mismo estilo que las notas de cada pestaña).</summary>
    private Label Nota(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = _palette.Muted,
        Font = new Font("Segoe UI", 8.5f),
        BackColor = Color.Transparent
    };

    /// <summary>Texto de presentación de una pestaña: dice para qué sirve lo que hay debajo.</summary>
    private Label Intro(string text) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        ForeColor = _palette.Muted,
        Font = new Font("Segoe UI", 8.75f),
        BackColor = Color.Transparent,
        Margin = new Padding(0, 0, 0, 10)
    };

    private Label Hint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(430, 0),
        ForeColor = _palette.Muted,
        Font = new Font("Segoe UI", 8.25f),
        BackColor = Color.Transparent,
        Margin = new Padding(0, 1, 0, 8)
    };

    private static Control Spacer(int height) => new Panel
    {
        Height = height,
        Width = 1,
        BackColor = Color.Transparent,
        Margin = new Padding(0)
    };

    private Control Indent(Control control)
    {
        control.Margin = new Padding(22, 2, 0, 4);
        return control;
    }

    /// <summary>Qué sonido está elegido, en una línea.</summary>
    private string SoundCaption() => string.IsNullOrWhiteSpace(_finishSound)
        ? "Sonido: el aviso de Windows"
        : "Sonido: " + Path.GetFileName(_finishSound);

    private void ProbarSonido()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_finishSound) && File.Exists(_finishSound))
            {
                using var player = new System.Media.SoundPlayer(_finishSound);
                player.Play();
                return;
            }
            System.Media.SystemSounds.Asterisk.Play();
        }
        catch (Exception ex)
        {
            XoMessage.Show(this, "No se pudo reproducir ese sonido:\n" + ex.Message,
                "XoPy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static FlowLayoutPanel Stack(params Control[] controls)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4)
        };
        foreach (var control in controls)
        {
            control.Margin = new Padding(0, 2, 0, 2);
            panel.Controls.Add(control);
        }
        return panel;
    }

    private FlowLayoutPanel Inline(string labelText, Control control)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 4, 0, 6)
        };
        var label = new Label
        {
            Text = labelText,
            AutoSize = true,
            ForeColor = _palette.Text,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 10, 0)
        };
        control.Margin = new Padding(0, 2, 0, 2);
        panel.Controls.Add(label);
        panel.Controls.Add(control);
        return panel;
    }

    private void BuildPages()
    {
        // La pestaña «General» ya no existe: sus opciones están en la pantalla principal.
        // Un control de WinForms solo puede tener UN padre: los que ya están en la vista
        // principal (tema, sonido al terminar y abrir el destino) no se pueden repetir aquí
        // porque al añadirlos otra vez desaparecen de una de las dos pantallas. Es lo que
        // dejaba «Tema de la interfaz» como un rótulo suelto sin su desplegable.
        // La caja del destino con su botón «Examinar…»: escribir una ruta a mano era la
        // única forma de rellenarla y la pestaña se veía medio vacía.
        var destinationRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = _palette.Canvas,
            Margin = new Padding(0)
        };
        destinationRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var browseDestination = Ui.DialogButton("Examinar…", _palette);
        // LA COLUMNA LA MANDA EL BOTÓN, no un número fijo. Con 124 px clavados, en cuanto
        // Windows usaba letra más grande (125 %) el texto «Examinar…» se salía y se veía
        // «Examina…»: el botón se estira con Dock y el ancho de la columna no crecía con él.
        destinationRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,
            Math.Max(124, browseDestination.Width + 8)));
        _destination.Dock = DockStyle.Fill;
        _destination.Margin = new Padding(0, 2, 8, 2);
        browseDestination.Dock = DockStyle.Fill;
        browseDestination.Margin = new Padding(0, 2, 0, 2);
        browseDestination.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "Carpeta de destino predeterminada" };
            if (!string.IsNullOrWhiteSpace(_destination.Text) && Directory.Exists(_destination.Text.Trim()))
                dialog.SelectedPath = _destination.Text.Trim();
            if (dialog.ShowDialog(this) == DialogResult.OK) _destination.Text = dialog.SelectedPath;
        };
        destinationRow.Controls.Add(_destination, 0, 0);
        destinationRow.Controls.Add(browseDestination, 1, 0);

        // Rótulo corto a propósito: con ocho pestañas repartiéndose el ancho, «Destino
        // predeterminado» obligaba a dos renglones y dejaba medio renglón en blanco.
        // PESTAÑAS REDUCIDAS A TRES (antes eran ocho, casi vacías): Carpetas, Copia y Sistema.
        var filasCarpetas = new List<(string Label, Control Control, int Height)>
        {
            ("", Intro("La carpeta que XoPy propone al copiar cuando todavía no se ha elegido ninguna. " +
                       "Si se deja vacía, XoPy pregunta a dónde copiar cada vez."), 0),
            ("Carpeta de destino predeterminada", destinationRow, 48),
            ("", _confirmDelete, 40),
            ("", _startMinimized, 40),
        };

        var extraPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = _palette.Canvas
        };
        extraPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        extraPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        _extraDestinations.Dock = DockStyle.Fill;
        _extraDestinations.BorderStyle = BorderStyle.FixedSingle;
        _extraDestinations.BackColor = _palette.Surface;
        _extraDestinations.ForeColor = _palette.Text;
        _extraDestinations.IntegralHeight = false;
        var extraButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Canvas
        };
        var addExtra = Ui.DialogButton("Añadir destino…", _palette);
        Ui.Fit(addExtra, 140, 28);
        addExtra.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "Destino adicional" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var path = dialog.SelectedPath;
            if (string.Equals(path, _destination.Text.Trim(), StringComparison.OrdinalIgnoreCase)) return;
            if (!_extraDestinations.Items.Cast<object>().Any(entry => string.Equals(entry.ToString(), path, StringComparison.OrdinalIgnoreCase)))
                _extraDestinations.Items.Add(path);
        };
        var removeExtra = Ui.DialogButton("Quitar", _palette);
        Ui.Fit(removeExtra, 90, 28);
        removeExtra.Click += (_, _) =>
        {
            if (_extraDestinations.SelectedIndex >= 0) _extraDestinations.Items.RemoveAt(_extraDestinations.SelectedIndex);
        };
        extraButtons.Controls.AddRange(new Control[] { addExtra, removeExtra });
        extraPanel.Controls.Add(_extraDestinations, 0, 0);
        extraPanel.Controls.Add(extraButtons, 0, 1);

        // Copias extra: recuperada la fila y su nota (se había perdido al reagrupar las pestañas).
        filasCarpetas.Add(("Carpetas que reciben una copia de todo", extraPanel, 230));
        filasCarpetas.Add(("", Nota("Cada destino adicional recibe una copia completa de lo que se copie o mueva."), 40));
        // Favoritos entran en «Carpetas» (primera pestaña, como antes «Destino»).
        filasCarpetas.Add(("Favoritos", BuildFavoritesPanel(), 230));
        _tabs.TabPages.Add(Page("Carpetas", 0, filasCarpetas.ToArray()));

        var filasCopia = new List<(string Label, Control Control, int Height)>
        {
            ("", Intro("Cómo copia XoPy: cuántos archivos a la vez, qué motor usa y qué hace con las fechas, " +
                       "la papelera y los archivos en uso. Los valores por defecto sirven en la mayoría de casos."), 0),
            ("", _multiThreadAuto, 32),
            ("", _multiThread, 32),
            ("Archivos a la vez con multihilo", _parallel, 44),
            ("Búfer por archivo (KiB)", _buffer, 44),
            ("", _preserveTimestamps, 36),
            ("", _recycleBin, 36),
            ("", _copyLocked, 32),
            ("Motor de copia", _engine, 40),
            ("", _resumePartials, 32),
            ("", _writeChecksums, 32),
            ("Pasadas de borrado seguro (0 = normal)", _securePasses, 40),
            // Verificación
            ("Verificación: algoritmo", _verifyAlgorithm, 48),
            ("", _verifyAfterCopy, 40),
            ("", Nota("La verificación compara cada copia con su original al terminar. Si la desactivas, " +
                      "la copia es más rápida, pero no se comprueba que el archivo quedó igual."), 60),
            // Conflictos
            ("", Intro("Qué hacer cuando el archivo ya está en el destino o cuando algo falla. " +
                       "Con «Preguntar», XoPy enseña los dos archivos y decides tú."), 0),
            ("Si el archivo ya existe", _conflict, 48),
            ("Si aparece un error", _onError, 48),
            ("Reintentos por archivo", _retries, 48),
        };
        _tabs.TabPages.Add(Page("Copia", 0, filasCopia.ToArray()));

        // Integración con Windows y qué pasa al terminar (antes dos pestañas casi vacías).
        var filasSistema = new List<(string Label, Control Control, int Height)>
        {
            ("", _replaceCopier, 60),
            ("", Nota("Con «Sustituir el copiador de Windows», Ctrl+V y Mayús+Insert en el Explorador usan XoPy. " +
                      "«Enviar a → XoPy» abre el selector de destino. Estas opciones solo se aplican a la copia " +
                      "instalada: la portable no modifica el Explorador."), 110),
            ("", Intro("Ventana y trabajos:"), 0),
            ("", _showMenuBar, 32),
            ("", _showJobs, 32),
            ("", Intro("Al terminar la copia:"), 0),
            ("", _closeWhenDone, 42),
            ("", _shutdown, 42),
        };
        _tabs.TabPages.Add(Page("Sistema", 0, filasSistema.ToArray()));
    }

    private Control BuildFavoritesPanel()
    {
        _favorites.Dock = DockStyle.Fill;
        _favorites.BorderStyle = BorderStyle.FixedSingle;
        _favorites.BackColor = _palette.Surface;
        _favorites.ForeColor = _palette.Text;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 150,
            FlowDirection = FlowDirection.TopDown,
            BackColor = _palette.Canvas,
            Padding = new Padding(10, 0, 0, 0)
        };
        var add = Ui.DialogButton("Añadir carpeta", _palette);
        Ui.Fit(add, 140, 30);
        add.Margin = new Padding(0, 0, 0, 6);
        add.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "Carpeta favorita" };
            if (dialog.ShowDialog(this) == DialogResult.OK && !_favorites.Items.Contains(dialog.SelectedPath))
                _favorites.Items.Add(dialog.SelectedPath);
        };
        var remove = Ui.DialogButton("Quitar", _palette);
        Ui.Fit(remove, 140, 30);
        remove.Margin = new Padding(0);
        remove.Click += (_, _) =>
        {
            if (_favorites.SelectedIndex >= 0) _favorites.Items.RemoveAt(_favorites.SelectedIndex);
        };
        buttons.Controls.Add(add);
        buttons.Controls.Add(remove);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = _palette.Canvas };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.Controls.Add(_favorites, 0, 0);
        layout.Controls.Add(buttons, 1, 0);
        return layout;
    }

    /// <summary>
    /// Alto de una fila CON LA LETRA QUE TENGA WINDOWS. Los altos fijos (40, 42, 48) se
    /// pensaron con la letra al 100 %; al 125 % las casillas y los botones no caben y se
    /// les recorta la base. Se estira la fila en la misma proporción que la letra.
    /// </summary>
    private int ScaleRow(int height)
    {
        try
        {
            var line = TextRenderer.MeasureText("Ag", Font).Height;
            if (line <= 0) return height;
            var factor = Math.Max(1.0, line / 15.0);
            return (int)Math.Round(height * factor);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return height; }
    }

    private TabPage Page(string title, int rows, params (string Label, Control Control, int Height)[] items)
    {
        var page = new TabPage(title) { BackColor = _palette.Canvas, Padding = new Padding(14, 12, 14, 12), AutoScroll = true };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = _palette.Canvas,
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize,
            Padding = new Padding(0)
        };
        // Columnas: rótulo estrecho + control que aprovecha todo el ancho restante.
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 236));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var descriptions = new List<Label>();
        layout.RowCount = items.Length;
        var row = 0;
        foreach (var (label, control, height) in items)
        {
            // Aviso temprano: si el control ya tiene padre, al añadirlo aquí se lo quita a la
            // otra pantalla y esa fila queda con el rótulo y sin control (el fallo del «Tema
            // de la interfaz»). Queda registrado en el log en vez de pasar inadvertido.
            if (control.Parent is not null)
                FileLog.Write($"Preferencias: «{label}» reutiliza un control que ya está en otra pantalla.");

            // Las descripciones largas crecen solas: fila automática y ajuste de línea real,
            // en lugar de un alto fijo que recortaba el texto a media frase.
            var isDescription = control is Label && string.IsNullOrEmpty(label);
            layout.RowStyles.Add(isDescription
                ? new RowStyle(SizeType.AutoSize)
                : new RowStyle(SizeType.Absolute, ScaleRow(height)));
            var text = new Label
            {
                Text = label,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false,
                ForeColor = _palette.Muted,
                BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 8.75f),
                Margin = new Padding(0, 0, 16, 0)
            };
            if (control is Label description)
            {
                description.AutoSize = true;
                description.Dock = DockStyle.None;
                description.TextAlign = ContentAlignment.TopLeft;
                description.AutoEllipsis = false;
                description.UseMnemonic = false;
                description.MaximumSize = new Size(520, 0);
                description.Margin = new Padding(0, 8, 8, 8);
                descriptions.Add(description);
            }
            else if (control is CheckBox)
            {
                control.Anchor = AnchorStyles.Left;
                control.Margin = new Padding(0, 0, 8, 0);
            }
            else
            {
                // Combos, cajas de texto, numéricos y paneles: ocupan el ancho útil.
                control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                control.Margin = new Padding(0, 2, 8, 2);
            }
            if (isDescription)
            {
                // Los textos explicativos ocupan las DOS columnas: empiezan en el margen
                // izquierdo, como un párrafo, en vez de quedar colgados bajo los controles.
                layout.Controls.Add(control, 0, row);
                layout.SetColumnSpan(control, 2);
            }
            else
            {
                layout.Controls.Add(text, 0, row);
                layout.Controls.Add(control, 1, row);
            }
            row++;
        }

        // El ancho de las descripciones sigue al ancho real de la pestaña para que el
        // texto se reparta en varias líneas sin huecos ni cortes.
        page.Resize += (_, _) =>
        {
            // ColumnStyle.Width es float: sin el cast, WinForms no puede restar int - float.
            var available = Math.Max(280, page.ClientSize.Width - (int)layout.ColumnStyles[0].Width - 40);
            foreach (var description in descriptions) description.MaximumSize = new Size(available, 0);
        };

        page.Controls.Add(layout);
        return page;
    }

    /// <summary>
    /// Ajusta el ancho de TODAS las pestañas al título más largo. Con un ancho fijo de 92 px
    /// se cortaban «Transferencia», «Verificación» e «Integración» y el diálogo parecía roto.
    /// </summary>
    private void FitTabWidths()
    {
        if (_tabs.TabPages.Count == 0) return;
        var widest = 0;
        foreach (TabPage tab in _tabs.TabPages)
        {
            var measured = TextRenderer.MeasureText(tab.Text, _tabs.Font,
                new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix);
            widest = Math.Max(widest, measured.Width);
        }
        var count = Math.Max(1, _tabs.TabPages.Count);
        var available = Math.Max(0, _tabs.ClientSize.Width - 4);
        // 3.1.3 (P2 13): alturas y mínimos escalados con el DPI del monitor (a 150/200 % con 30 px fijos
        // el título de la pestaña quedaba cortado).
        var dpi = DeviceDpi;
        // 3.2.1: pestañas más bajas y con menos margen (antes 30 px de alto); la ventana NO cambia de tamaño.
        var alto = EscalaDialogos.Px(24, dpi);
        var natural = Math.Max(EscalaDialogos.Px(72, dpi), widest + EscalaDialogos.Px(22, dpi));
        // SE REPARTE EL ANCHO ENTERO entre las pestañas siempre que quepan en un renglón con
        // un tamaño decente. Así la fila llega hasta el borde y no queda esa banda blanca
        // que pintaba Windows en el trozo sobrante. Solo si el reparto deja las pestañas
        // demasiado estrechas se vuelve al ancho del texto (y Windows usa dos renglones).
        var share = available / count;
        var width = share >= Math.Min(natural, EscalaDialogos.Px(88, dpi)) ? share : natural;
        // Solo se toca si cambia: asignar ItemSize dispara otra vuelta de layout.
        if (_tabs.ItemSize.Width != width || _tabs.ItemSize.Height != alto)
            _tabs.ItemSize = new Size(width, alto);
    }

    private TextBox TextBox(string value) => new()
    {
        Text = value,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = _palette.Surface,
        ForeColor = _palette.Text,
        Width = 340
    };

    private CheckBox Check(string text, bool value) => new()
    {
        Text = text,
        Checked = value,
        AutoSize = true,
        ForeColor = _palette.Text,
        BackColor = Color.Transparent
    };

    private NumericUpDown Numeric(int value, int min, int max, int step)
    {
        var numeric = new NumericUpDown
        {
            Minimum = min,
            Maximum = max,
            Increment = step,
            Value = Math.Clamp(value, min, max),
            Width = 120
        };
        Ui.StyleNumeric(numeric, _palette);
        return numeric;
    }

    public int TabCount => _tabs.TabCount;

    public void SelectTab(int index)
    {
        if (index >= 0 && index < _tabs.TabCount) _tabs.SelectedIndex = index;
    }

    private void CaptureValues()
    {
        Result.Destination = _destination.Text.Trim();
        Result.DarkTheme = _theme.SelectedIndex == 0;
        Result.ConfirmDelete = _confirmDelete.Checked;
        Result.MinimizeToTray = _minimizeToTray.Checked;
        Result.AlwaysShowTrayIcon = _alwaysTrayIcon.Checked;
        if (ShellIntegration.EsCopiaInstalada()) Result.StartWithWindows = _startWithWindows.Checked;
        else Result.PortableStartWithWindows = _startWithWindows.Checked;
        Result.StartMinimized = _startMinimized.Checked;
        Result.MultiThreadCopy = _multiThread.Checked;
        Result.MultiThreadAuto = _multiThreadAuto.Checked;
        Result.ShowMenuBar = _showMenuBar.Checked;
        Result.ShowJobs = _showJobs.Checked;
        Result.Parallelism = (int)_parallel.Value;
        Result.BufferKiB = (int)_buffer.Value;
        Result.PreserveTimestamps = _preserveTimestamps.Checked;
        Result.UseRecycleBin = _recycleBin.Checked;
        Result.CopyLockedFiles = _copyLocked.Checked;
        Result.Engine = (CopyEngineKind)Math.Clamp(_engine.SelectedIndex, 0, 2);
        Result.ResumePartials = _resumePartials.Checked;
        Result.WriteChecksumFile = _writeChecksums.Checked;
        Result.SecureDeletePasses = (int)_securePasses.Value;
        Result.ExtraDestinations = _extraDestinations.Items.Cast<object>()
            .Select(entry => entry.ToString() ?? string.Empty)
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        Result.Verify = (VerifyAlgorithm)_verifyAlgorithm.SelectedIndex;
        Result.VerifyAfterCopy = _verifyAfterCopy.Checked;
        Result.Conflict = (ConflictPolicy)_conflict.SelectedIndex;
        Result.OnError = (ErrorPolicy)_onError.SelectedIndex;
        Result.RetryCount = (int)_retries.Value;
        Result.ExplorerIntegration = false;
        Result.ReplaceWindowsCopier = _replaceCopier.Checked;
        Result.AskWhenBusy = _askWhenBusy.Checked;
        Result.AskWhenPasting = _askWhenPasting.Checked;
        Result.ShowFullPath = _showFullPath.Checked;
        Result.PlaySoundWhenDone = _sound.Checked;
        Result.FinishSoundFile = _finishSound;
        Result.OpenDestinationWhenDone = _openDestination.Checked;
        Result.CloseWhenDone = _closeWhenDone.Checked;
        Result.ShutdownWhenDone = _shutdown.Checked;
        Result.Favorites = _favorites.Items.Cast<object>().Select(entry => entry.ToString() ?? string.Empty)
            .Where(path => path.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // Pantalla principal.
        Result.ConfirmDragDrop = _confirmDragDrop.Checked;
        Result.OnlyWhenScrollLockOff = _onlyWhenDropOff.Checked;
        Result.ExplorerIntegration = _addExplorerMenu.Checked;
        Result.VerifyAfterCopy = _verifyWithChecksum.Checked;
        Result.AlwaysOnTop = _alwaysOnTop.Checked;
        Result.CheckFreeSpace = _checkFreeSpace.Checked;
        Result.UseSystemWriteCache = _systemWriteCache.Checked;
        Result.MaxActiveJobs = (int)_maxJobs.Value;
        Result.FastDevices = _fastDevices.Text.Trim();
        Result.SlowDevices = _slowDevices.Text.Trim();
        Result.Language = _language.SelectedIndex == 1 ? "en" : "es";
        Result.WindowMode = _windowMode.SelectedIndex;
        // El gestor predeterminado y el registro del gestor de copia son la misma casilla
        // de integración: si cualquiera está marcada, el copiador queda sustituido.
        Result.ReplaceWindowsCopier = _registerCopyManager.Checked || _defaultCopyManager.Checked;
        // «Notificar al terminar» avisa con el sonido; el resto de acciones se eligen aparte.
        if (_notifyDone.Checked) Result.PlaySoundWhenDone = true;
    }

    public void ApplyTo(AppSettings target)
    {
        target.Destination = Result.Destination;
        target.DarkTheme = Result.DarkTheme;
        target.ConfirmDelete = Result.ConfirmDelete;
        target.MinimizeToTray = Result.MinimizeToTray;
        target.AlwaysShowTrayIcon = Result.AlwaysShowTrayIcon;
        target.StartWithWindows = Result.StartWithWindows;
        target.PortableStartWithWindows = Result.PortableStartWithWindows;
        target.StartMinimized = Result.StartMinimized;
        target.Parallelism = Result.Parallelism;
        target.MaxActiveJobs = Result.MaxActiveJobs;
        target.MultiThreadCopy = Result.MultiThreadCopy;
        target.MultiThreadAuto = Result.MultiThreadAuto;
        target.ShowMenuBar = Result.ShowMenuBar;
        target.ShowJobs = Result.ShowJobs;
        target.CollapseJobs = !Result.ShowJobs;
        target.BufferKiB = Result.BufferKiB;
        target.PreserveTimestamps = Result.PreserveTimestamps;
        target.UseRecycleBin = Result.UseRecycleBin;
        target.CopyLockedFiles = Result.CopyLockedFiles;
        target.Engine = Result.Engine;
        target.ResumePartials = Result.ResumePartials;
        target.WriteChecksumFile = Result.WriteChecksumFile;
        target.SecureDeletePasses = Result.SecureDeletePasses;
        target.ExtraDestinations = Result.ExtraDestinations.ToList();
        target.Verify = Result.Verify;
        target.VerifyAfterCopy = Result.VerifyAfterCopy;
        target.Conflict = Result.Conflict;
        target.OnError = Result.OnError;
        target.RetryCount = Result.RetryCount;
        target.ExplorerIntegration = false;
        target.ReplaceWindowsCopier = Result.ReplaceWindowsCopier;
        target.AskWhenBusy = Result.AskWhenBusy;
        target.AskWhenPasting = Result.AskWhenPasting;
        target.ShowFullPath = Result.ShowFullPath;
        target.PlaySoundWhenDone = Result.PlaySoundWhenDone;
        target.FinishSoundFile = Result.FinishSoundFile;
        target.OpenDestinationWhenDone = Result.OpenDestinationWhenDone;
        target.CloseWhenDone = Result.CloseWhenDone;
        target.ShutdownWhenDone = Result.ShutdownWhenDone;
        target.Favorites = Result.Favorites.ToList();
        target.ConfirmDragDrop = Result.ConfirmDragDrop;
        target.OnlyWhenScrollLockOff = Result.OnlyWhenScrollLockOff;
        target.AlwaysOnTop = Result.AlwaysOnTop;
        target.CheckFreeSpace = Result.CheckFreeSpace;
        target.UseSystemWriteCache = Result.UseSystemWriteCache;
        target.FastDevices = Result.FastDevices;
        target.SlowDevices = Result.SlowDevices;
        target.Language = Result.Language;
        target.ShowHashes = Result.ShowHashes;
    }

    public static AppSettings CloneSettings(AppSettings source) => new()
    {
        Destination = source.Destination,
        DarkTheme = source.DarkTheme,
        ConfirmDelete = source.ConfirmDelete,
        MinimizeToTray = source.MinimizeToTray,
        AlwaysShowTrayIcon = source.AlwaysShowTrayIcon,
        StartWithWindows = source.StartWithWindows,
        PortableStartWithWindows = source.PortableStartWithWindows,
        StartMinimized = source.StartMinimized,
        Parallelism = source.Parallelism,
        MaxActiveJobs = source.MaxActiveJobs,
        MultiThreadCopy = source.MultiThreadCopy,
        MultiThreadAuto = source.MultiThreadAuto,
        ShowMenuBar = source.ShowMenuBar,
        ShowJobs = source.ShowJobs,
        BufferKiB = source.BufferKiB,
        PreserveTimestamps = source.PreserveTimestamps,
        UseRecycleBin = source.UseRecycleBin,
        CopyLockedFiles = source.CopyLockedFiles,
        Engine = source.Engine,
        ResumePartials = source.ResumePartials,
        WriteChecksumFile = source.WriteChecksumFile,
        SecureDeletePasses = source.SecureDeletePasses,
        ExtraDestinations = source.ExtraDestinations.ToList(),
        Verify = source.Verify,
        VerifyAfterCopy = source.VerifyAfterCopy,
        Conflict = source.Conflict,
        OnError = source.OnError,
        RetryCount = source.RetryCount,
        ExplorerIntegration = source.ExplorerIntegration,
        ReplaceWindowsCopier = source.ReplaceWindowsCopier,
        AskWhenBusy = source.AskWhenBusy,
        AskWhenPasting = source.AskWhenPasting,
        ShowFullPath = source.ShowFullPath,
        ShowList = source.ShowList,
        PlaySoundWhenDone = source.PlaySoundWhenDone,
        FinishSoundFile = source.FinishSoundFile,
        OpenDestinationWhenDone = source.OpenDestinationWhenDone,
        CloseWhenDone = source.CloseWhenDone,
        ShutdownWhenDone = source.ShutdownWhenDone,
        Favorites = source.Favorites.ToList(),
        ConfirmDragDrop = source.ConfirmDragDrop,
        OnlyWhenScrollLockOff = source.OnlyWhenScrollLockOff,
        AlwaysOnTop = source.AlwaysOnTop,
        CheckFreeSpace = source.CheckFreeSpace,
        UseSystemWriteCache = source.UseSystemWriteCache,
        FastDevices = source.FastDevices,
        SlowDevices = source.SlowDevices,
        Language = source.Language,
        ShowHashes = source.ShowHashes
    };
}

internal sealed class HistoryDialog : Form
{
    /// <summary>
    /// Último repaso antes de que la ventana se vea: la barra de título se pinta de oscuro
    /// (Windows la hace blanca por su cuenta) y cualquier control que se haya quedado con
    /// los colores del sistema recibe los de la paleta. Es lo que quita las barras blancas.
    /// </summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkFrame(this, _palette!);
        Ui.PaintAll(this, _palette!);
    }

    /// <summary>
    /// Ya con la ventana en pantalla: a estas alturas TODOS los controles tienen su
    /// identificador de Windows, así que es cuando se pueden oscurecer sus barras de
    /// desplazamiento nativas (en Preferencias salían blancas).
    /// </summary>
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Ui.PaintAll(this, _palette!);
        Ui.DarkScrollbars(this, _palette!);
        // ═══ LA FRANJA BLANCA DE LA CABECERA ═══
        // A la derecha de la última columna, la cabecera de un ListView la pinta Windows
        // con SUS colores: sobre el fondo oscuro salía el rectángulo blanco de la captura.
        // La lista principal ya lo tapaba desde hace versiones con este mismo ayudante; al
        // historial se le había olvidado ponérselo.
        _headerTail ??= new ListHeaderTail(_list, _palette.SurfaceAlt, _palette.Border);
        _headerTail.Repaint();
    }

    private readonly List<HistoryEntry> _entries;
    private readonly ListView _list;
    private readonly Label _empty;
    private readonly Palette _palette;
    private ListHeaderTail? _headerTail;
    private readonly Font _headerFont = new("Segoe UI", 9f, FontStyle.Bold);

    public bool Modified { get; private set; }
    public IReadOnlyList<HistoryEntry> Entries => _entries;

    /// <summary>
    /// Entrada que el usuario quiere DEVOLVER A TRABAJOS (null si no ha pedido ninguna).
    /// El historial deja así de ser solo un papel: una copia detenida se recupera desde
    /// aquí con sus mismos archivos y su mismo destino.
    /// </summary>
    public HistoryEntry? RestoreRequest { get; private set; }

    /// <summary>true si además de devolverla hay que reanudarla al momento.</summary>
    public bool RestoreAndStart { get; private set; }

    public HistoryDialog(List<HistoryEntry> entries, Palette palette)
    {
        _entries = entries.ToList();
        _palette = palette;

        Text = "Historial de transferencias";
        BackColor = palette.Canvas;
        ForeColor = palette.Text;
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        // La ventana nace con el ancho que piden las columnas de fábrica: el usuario no
        // tiene que estirar nada ni recolocar columnas para leer el historial.
        ClientSize = new Size(1280, 560);
        MinimumSize = new Size(900, 420);
        ShowInTaskbar = false;
        KeyPreview = true;

        _list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = true,
            HideSelection = false,
            BorderStyle = BorderStyle.None,
            BackColor = palette.Surface,
            ForeColor = palette.Text,
            Font = new Font("Segoe UI", 9f),
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _list.OwnerDraw = true;
        _empty = new Label
        {
            Text = "Todavía no hay transferencias en el historial.\r\n\r\n"
                   + "Aquí se irán guardando la fecha, el destino, el tamaño y la velocidad de cada copia.",
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = palette.Muted,
            BackColor = palette.Surface,
            Font = new Font("Segoe UI", 9.5f),
            Visible = false
        };
        // ═══ LAS COLUMNAS DEL HISTORIAL ═══
        // Antes solo decía la fecha, el destino y cuatro números: con tres copias al mismo
        // disco era imposible saber cuál era cuál. Ahora dice QUÉ se copiaba y DE DÓNDE
        // salía, que es lo que identifica una copia, y cuánto duró.
        // La última columna sin título NO es un adorno: es la que se come el hueco que
        // sobra a la derecha. Sin ella, esa franja no pertenece a ninguna columna y
        // Windows la pinta con el color del sistema: la raya blanca de la captura.
        _list.Columns.Add("Fecha", 136);
        _list.Columns.Add("Operación", 94);
        _list.Columns.Add("Qué se copiaba", 160);
        _list.Columns.Add("Origen", 145);
        _list.Columns.Add("Destino", 187);
        _list.Columns.Add("Archivos", 76, HorizontalAlignment.Right);
        _list.Columns.Add("Tamaño", 98, HorizontalAlignment.Right);
        _list.Columns.Add("Velocidad", 108, HorizontalAlignment.Right);
        _list.Columns.Add("Duración", 82, HorizontalAlignment.Right);
        _list.Columns.Add("Resultado", 215);
        _list.Columns.Add(string.Empty, 0);
        _list.DrawColumnHeader += (_, e) =>
        {
            using var background = new SolidBrush(palette.SurfaceAlt);
            e.Graphics.FillRectangle(background, e.Bounds);
            using var line = new Pen(palette.Border);
            e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            var headerText = e.Header?.Text ?? string.Empty;
            var alignment = e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left;
            TextRenderer.DrawText(e.Graphics, headerText, _headerFont,
                Rectangle.Inflate(e.Bounds, -6, 0), palette.Muted,
                alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        // Las filas se pintan a mano: con DrawDefault el ListView usaba los colores del
        // sistema y las filas seleccionadas salían en azul claro sobre fondo oscuro.
        _list.DrawItem += (_, e) =>
        {
            var background = e.Item.Selected
                ? palette.Selection
                : (e.ItemIndex % 2 == 0 ? palette.Surface : palette.SurfaceAlt);
            using var brush = new SolidBrush(background);
            e.Graphics.FillRectangle(brush, e.Bounds);
        };
        _list.DrawSubItem += (_, e) =>
        {
            if (e.Item is null) return;
            var entry = e.Item.Tag as HistoryEntry;
            var color = e.ColumnIndex == 9 && entry is not null
                ? (entry.Stopped ? palette.Warning : entry.Errors > 0 ? palette.Danger : palette.Success)
                : e.ColumnIndex is 0 or 2 ? palette.Text : palette.Muted;
            var align = _list.Columns[e.ColumnIndex].TextAlign == HorizontalAlignment.Right
                ? TextFormatFlags.Right
                : TextFormatFlags.Left;
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? string.Empty, _list.Font,
                Rectangle.Inflate(e.Bounds, -8, 0), color,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        _list.Resize += (_, _) => FitDestinationColumn();
        // LA BARRA BLANCA del historial: el ListView nativo pinta con los colores del sistema
        // tanto la barra de desplazamiento como la franja que queda a la derecha de la última
        // columna. SetWindowTheme oscurece la barra; la franja sobrante la tapa _scrollCover.
        _list.HandleCreated += (_, _) =>
        {
            try { SetWindowTheme(_list.Handle, "DarkMode_Explorer", null); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            foreach (Control child in _list.Controls)
            {
                try { if (child.IsHandleCreated) SetWindowTheme(child.Handle, "DarkMode_Explorer", null); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
        };
        _list.Paint += (_, e) =>
        {
            var width = SystemInformation.VerticalScrollBarWidth + 4;
            var right = _list.ClientSize.Width - width;
            if (right <= 0) return;
            var header = _list.Items.Count > 0 ? Math.Max(1, _list.Items[0].Bounds.Top) : _list.ClientSize.Height;
            using var brush = new SolidBrush(palette.Surface);
            e.Graphics.FillRectangle(brush, new Rectangle(right, 0, width, header));
        };
        try
        {
            typeof(ListView).GetProperty("DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(_list, true);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        FillList();
        // Al aparecer o desaparecer la barra vertical cambia el ancho disponible: se vuelve
        // a repartir para que la última columna siga llegando al borde.
        _list.HandleCreated += (_, _) => BeginInvoke(new Action(FitDestinationColumn));
        _list.ClientSizeChanged += (_, _) => FitDestinationColumn();

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = palette.Surface,
            Padding = new Padding(12, 8, 12, 8)
        };

        var close = Ui.DialogButton("Cerrar", palette, true);
        close.DialogResult = DialogResult.OK;

        var export = Ui.DialogButton("Exportar CSV", palette);
        export.Click += (_, _) => ExportCsv(palette);

        var exportHtml = Ui.DialogButton("Exportar HTML", palette);
        exportHtml.Click += (_, _) => ExportHtml();

        var clear = Ui.DialogButton("Vaciar historial", palette);
        clear.Click += (_, _) =>
        {
            if (_entries.Count == 0) return;
            if (XoMessage.Show(this, $"¿Borrar las {_entries.Count} entradas del historial?\n\nNo se toca ningún archivo: solo el registro.",
                    "XoPy", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _entries.Clear();
            Modified = true;
            FillList();
        };

        var remove = Ui.DialogButton("Borrar entrada", palette);
        remove.Click += (_, _) => RemoveSelected();

        // ═══ DEVOLVER A TRABAJOS ═══
        // Una copia detenida (o terminada) vuelve a la columna de listas con sus mismos
        // archivos y su mismo destino. «Reanudar» además la pone en marcha: lo que ya esté
        // copiado en el destino se salta solo, así que sigue por donde iba.
        var restore = Ui.DialogButton("Devolver a Trabajos", palette);
        var resume = Ui.DialogButton("Devolver y reanudar", palette);
        void Restore(bool start)
        {
            if (Selected() is not { } entry) return;
            if (!entry.CanRestore)
            {
                XoMessage.Show(this, "De esa copia no se guardó de dónde salía, así que no se puede devolver a Trabajos.\n\n"
                                      + "Las copias hechas a partir de ahora sí se podrán recuperar desde aquí.",
                    "XoPy", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            RestoreRequest = entry;
            RestoreAndStart = start;
            DialogResult = DialogResult.OK;
            Close();
        }
        restore.Click += (_, _) => Restore(false);
        resume.Click += (_, _) => Restore(true);
        void RefreshRestoreButtons()
        {
            var entry = Selected();
            restore.Enabled = entry is { CanRestore: true };
            resume.Enabled = entry is { CanRestore: true };
        }
        _list.SelectedIndexChanged += (_, _) => RefreshRestoreButtons();
        _list.DoubleClick += (_, _) => Restore(false);
        RefreshRestoreButtons();

        buttons.Controls.Add(close);
        buttons.Controls.Add(resume);
        buttons.Controls.Add(restore);
        buttons.Controls.Add(exportHtml);
        buttons.Controls.Add(export);
        buttons.Controls.Add(clear);
        buttons.Controls.Add(remove);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = palette.Canvas,
            Padding = new Padding(12),
            RowCount = 2
        };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        // 62 px: los botones miden 32 y la fila llevaba 58 con 10 de relleno arriba y abajo,
        // así que salían cortados por la mitad en la parte de abajo del historial.
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));

        // Panel con la lista y, encima, el aviso de «sin entradas»: una ventana negra y vacía
        // no dice si está cargando, si falló o si simplemente no hay nada.
        var listHost = new Panel { Dock = DockStyle.Fill, BackColor = palette.Surface, Margin = new Padding(0) };
        _empty.Dock = DockStyle.Fill;
        listHost.Controls.Add(_empty);
        listHost.Controls.Add(_list);
        _list.BringToFront();

        root.Controls.Add(listHost, 0, 0);
        root.Controls.Add(buttons, 0, 1);
        Controls.Add(root);
        AcceptButton = close;
        CancelButton = close;
        Shown += (_, _) => FitDestinationColumn();

        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Delete) return;
            RemoveSelected();
            e.Handled = true;
        };
    }

    /// <summary>
    /// Reparte las diez columnas dentro del ancho REAL disponible. En una ventana estrecha
    /// se comprimen también las columnas numéricas; antes las tres de texto conservaban un
    /// mínimo de 150 px y el historial acababa con una barra horizontal que ocultaba media
    /// fila.
    /// </summary>
    private void FitDestinationColumn()
    {
        if (_list.Columns.Count < 11) return;
        var reserve = NativeTheme.HasVerticalScrollBar(_list) ? SystemInformation.VerticalScrollBarWidth + 2 : 0;
        var available = Math.Max(0, _list.ClientSize.Width - reserve);
        var widths = ColumnWidthsFor(available);
        void Set(int column, int width)
        {
            if (_list.Columns[column].Width != width) _list.Columns[column].Width = width;
        }

        for (var column = 0; column < widths.Length; column++) Set(column, widths[column]);
        var used = widths.Sum();
        Set(10, Math.Max(0, available - used));
    }

    /// <summary>Anchuras de las diez columnas de datos; la suma nunca supera el hueco.</summary>
    internal static int[] ColumnWidthsFor(int available)
    {
        var result = new int[10];
        if (available <= 0) return result;

        // Orden de las columnas fijas: Fecha, Operación, Archivos, Tamaño, Velocidad,
        // Duración y Resultado. Se reservan anchos legibles para los encabezados y los
        // valores completos (fecha con hora, tamaño/velocidad y resultado) antes de repartir
        // el resto entre «Qué», Origen y Destino.
        // «Resultado» necesita sitio para «Detenida · faltan 6408» entero: antes se cortaba a
        // «Detenida · falta…» en cuanto la ventana no estaba al máximo.
        int[] preferredFixed = { 136, 94, 76, 98, 108, 82, 250 };
        int[] minimumFixed = { 112, 78, 60, 74, 84, 66, 200 };
        const int minimumTextTotal = 300; // al menos 100 px para cada descripción/ruta
        const int preferredTextTotal = 500; // anchos cómodos para nombres y destinos
        var minimumTotal = minimumFixed.Sum() + minimumTextTotal;
        var preferredTotal = preferredFixed.Sum() + preferredTextTotal;

        int fixedTotal;
        int textTotal;
        if (available < minimumTotal)
        {
            // Pantallas excepcionalmente estrechas: mantener todas las columnas y
            // reducirlas proporcionalmente antes de permitir desplazamiento horizontal.
            for (var i = 0; i < minimumFixed.Length; i++)
                result[new[] { 0, 1, 5, 6, 7, 8, 9 }[i]] =
                    (int)((long)available * minimumFixed[i] / minimumTotal);
            fixedTotal = result.Sum();
            textTotal = available - fixedTotal;
        }
        else
        {
            var blend = available >= preferredTotal
                ? 1d
                : (available - minimumTotal) / (double)(preferredTotal - minimumTotal);
            var fixedColumns = new[] { 0, 1, 5, 6, 7, 8, 9 };
            for (var i = 0; i < fixedColumns.Length; i++)
                result[fixedColumns[i]] = minimumFixed[i]
                    + (int)Math.Round((preferredFixed[i] - minimumFixed[i]) * blend);
            fixedTotal = result.Sum();
            textTotal = available - fixedTotal;
        }

        var textWidths = DistributeHistoryWidth(textTotal, new[] { 34, 30, 36 });
        result[2] = textWidths[0];
        result[3] = textWidths[1];
        result[4] = textWidths[2];
        return result;
    }

    private static int[] DistributeHistoryWidth(int total, int[] weights)
    {
        var result = new int[weights.Length];
        if (total <= 0 || weights.Length == 0) return result;
        var weightTotal = weights.Sum();
        var assigned = 0;
        for (var i = 0; i < weights.Length - 1; i++)
        {
            result[i] = (int)((long)total * weights[i] / weightTotal);
            assigned += result[i];
        }
        result[^1] = total - assigned;
        return result;
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string appName, string? idList);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _headerFont.Dispose();
            _headerTail?.Dispose();
            _headerTail = null;
        }
        base.Dispose(disposing);
    }

    /// <summary>La entrada marcada ahora mismo, o null si no hay ninguna.</summary>
    private HistoryEntry? Selected()
        => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as HistoryEntry : null;

    private void FillList()
    {
        // Con el historial vacío se esconde la lista entera y se enseña el aviso: así no queda
        // un rectángulo negro con una barra de desplazamiento blanca y nada dentro.
        var vacio = _entries.Count == 0;
        _empty.Visible = vacio;
        _list.Visible = !vacio;
        if (vacio) _empty.BringToFront();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var entry in _entries)
        {
            var row = new ListViewItem(new[]
            {
                entry.FinishedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
                entry.OperationText,
                entry.WhatText,
                entry.SourceText,
                entry.Destination,
                entry.FileCount.ToString(),
                Format.Bytes(entry.Bytes),
                Format.Speed(entry.BytesPerSecond),
                Format.Duration(TimeSpan.FromSeconds(entry.Seconds)),
                entry.ResultText,
                string.Empty
            });
            // En el globo va todo lo que no cabe en las columnas: la lista entera de
            // orígenes, el destino completo y qué quedó sin copiar.
            row.ToolTipText = entry.Tooltip;
            row.Tag = entry;
            _list.Items.Add(row);
        }
        _list.EndUpdate();
        // Siempre hay una fila elegida: así «Devolver a Trabajos» y «Devolver y reanudar»
        // están disponibles nada más abrir el historial (antes había que pulsar una fila
        // primero y parecían rotos).
        if (_list.Items.Count > 0 && _list.SelectedItems.Count == 0)
        {
            _list.Items[0].Selected = true;
            _list.Items[0].Focused = true;
        }
    }

    private void RemoveSelected()
    {
        var selected = _list.SelectedItems.Cast<ListViewItem>()
            .Select(row => row.Tag as HistoryEntry)
            .Where(entry => entry is not null)
            .Cast<HistoryEntry>()
            .ToList();
        if (selected.Count == 0)
        {
            XoMessage.Show(this, "Selecciona una o varias entradas del historial para borrarlas.",
                "XoPy", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (XoMessage.Show(this, $"¿Borrar {selected.Count} entrada(s) del historial?\n\nNo se toca ningún archivo: solo el registro.",
                "XoPy", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        foreach (var entry in selected) _entries.Remove(entry);
        Modified = true;
        FillList();
    }

    private void ExportCsv(Palette palette)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Exportar historial",
            Filter = "CSV (*.csv)|*.csv",
            FileName = "xopy-historial.csv"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var builder = new StringBuilder();
            builder.AppendLine("Fecha;Operacion;Destino;Archivos;Bytes;Segundos;Errores");
            foreach (var entry in _entries)
                builder.AppendLine($"{entry.FinishedAt:yyyy-MM-dd HH:mm:ss};{entry.OperationText};{entry.Destination};{entry.FileCount};{entry.Bytes};{entry.Seconds:0.0};{entry.Errors}");
            File.WriteAllText(dialog.FileName, builder.ToString(), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            XoMessage.Show(this, "No se pudo exportar: " + ex.Message, "XoPy", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ExportHtml()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Exportar historial",
            Filter = "Página HTML (*.html)|*.html",
            FileName = $"xopy-historial-{DateTime.Now:yyyyMMdd-HHmm}.html"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var html = new StringBuilder();
            html.AppendLine("<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\"><title>Historial de XoPy</title><style>")
                .AppendLine("body{font-family:'Segoe UI',sans-serif;background:#16181d;color:#e6e8ee;margin:28px}")
                .AppendLine("h1{font-size:20px}table{border-collapse:collapse;width:100%;font-size:13px}")
                .AppendLine("th,td{border-bottom:1px solid #2b2f38;padding:6px 8px;text-align:left}")
                .AppendLine("th{color:#9aa3b2}.bad{color:#ff7a7a}.ok{color:#57d38c}")
                .AppendLine("</style></head><body><h1>Historial de transferencias</h1><table>")
                .AppendLine("<tr><th>Fecha</th><th>Operación</th><th>Destino</th><th>Archivos</th><th>Tamaño</th><th>Velocidad</th><th>Resultado</th></tr>");
            foreach (var entry in _entries)
            {
                var css = entry.Errors > 0 ? "bad" : "ok";
                html.AppendLine($"<tr><td>{entry.FinishedAt:yyyy-MM-dd HH:mm}</td><td>{entry.OperationText}</td><td>{System.Net.WebUtility.HtmlEncode(entry.Destination)}</td><td>{entry.FileCount}</td><td>{Format.Bytes(entry.Bytes)}</td><td>{Format.Speed(entry.BytesPerSecond)}</td><td class=\"{css}\">{entry.ResultText}</td></tr>");
            }
            html.AppendLine("</table></body></html>");
            File.WriteAllText(dialog.FileName, html.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            XoMessage.Show(this, "No se pudo exportar: " + ex.Message, "XoPy", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

/// <summary>
/// Ventana que sale cuando el archivo ya existe en el destino. Antes era un cuadro de texto
/// gris con dos rutas larguísimas pegadas y costaba leerlo. Ahora compara los dos archivos
/// lado a lado —tamaño y fecha— y marca cuál es más nuevo y cuál más grande, para poder
/// decidir de un vistazo sin leer ninguna ruta completa.
/// </summary>
internal sealed class ConflictDialog : Form
{
    /// <summary>
    /// Último repaso antes de que la ventana se vea: la barra de título se pinta de oscuro
    /// (Windows la hace blanca por su cuenta) y cualquier control que se haya quedado con
    /// los colores del sistema recibe los de la paleta. Es lo que quita las barras blancas.
    /// </summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.DarkFrame(this, _palette!);
        Ui.PaintAll(this, _palette!);
    }

    /// <summary>
    /// Ya con la ventana en pantalla: a estas alturas TODOS los controles tienen su
    /// identificador de Windows, así que es cuando se pueden oscurecer sus barras de
    /// desplazamiento nativas (en Preferencias salían blancas).
    /// </summary>
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Ui.PaintAll(this, _palette!);
        Ui.DarkScrollbars(this, _palette!);
    }

    /// <summary>0 Sobrescribir · 1 Omitir · 2 Cambiar nombre · 3 Cancelar.</summary>
    public int Choice { get; private set; } = 3;

    public bool ApplyToAll => _applyAll.Checked;

    private readonly CheckBox _applyAll;
    private readonly Palette _palette;
    // Un solo ToolTip para todo el cuadro: antes se creaba uno por botón y no se liberaba.
    private readonly ToolTip _tips = new();

    public ConflictDialog(Palette palette, ConflictPrompt prompt)
    {
        _palette = palette;
        var name = Path.GetFileName(prompt.TargetPath);

        Text = "Ya existe un archivo con ese nombre";
        BackColor = palette.Canvas;
        ForeColor = palette.Text;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        // Ancho suficiente para las cuatro respuestas en una sola fila.
        ClientSize = new Size(700, 356);
        KeyPreview = true;

        var newer = prompt.SourceModified > prompt.TargetModified ? 1
            : prompt.SourceModified < prompt.TargetModified ? 2 : 0;
        var bigger = prompt.SourceSize > prompt.TargetSize ? 1
            : prompt.SourceSize < prompt.TargetSize ? 2 : 0;
        var identical = prompt.SourceSize == prompt.TargetSize
            && Math.Abs((prompt.SourceModified - prompt.TargetModified).TotalSeconds) < 2;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = palette.Canvas,
            Padding = new Padding(18, 14, 18, 12)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

        // Título: el NOMBRE del archivo, que es lo que de verdad hace falta saber.
        var heading = new Label
        {
            Text = name,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = palette.Text,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            AutoEllipsis = true,
            UseMnemonic = false
        };

        var subtitle = new Label
        {
            Text = identical
                ? "Ya hay un archivo igual en la carpeta de destino (mismo tamaño y misma fecha)."
                : "Ya hay un archivo con ese nombre en la carpeta de destino.",
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = palette.Muted,
            Font = new Font("Segoe UI", 9f),
            AutoEllipsis = true,
            UseMnemonic = false
        };

        // Comparación lado a lado.
        var compare = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = palette.Canvas,
            Margin = new Padding(0, 6, 0, 6)
        };
        compare.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        compare.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        compare.Controls.Add(Card(palette, _tips, "El que vas a copiar", prompt.SourcePath,
            prompt.SourceSize, prompt.SourceModified, newer == 1, bigger == 1), 0, 0);
        compare.Controls.Add(Card(palette, _tips, "El que ya está en el destino", prompt.TargetPath,
            prompt.TargetSize, prompt.TargetModified, newer == 2, bigger == 2), 1, 0);

        _applyAll = new CheckBox
        {
            Text = "Hacer lo mismo con el resto de archivos repetidos de esta copia",
            AutoSize = false,
            Dock = DockStyle.Fill,
            ForeColor = palette.Text,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 9f)
        };

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = palette.Canvas,
            Margin = new Padding(0, 4, 0, 0)
        };

        // Las cuatro respuestas, todas con el mismo aspecto. Lo que las distingue es el
        // TEXTO y el globo de ayuda, no el color: así ninguna parece «la buena» de entrada.
        Button Make(string text, string tip, int choice)
        {
            // Todos los botones con EL MISMO estilo: ninguno resaltado, ninguno de color.
            var button = Ui.DialogButton(text, palette);
            // El ancho se MIDE con la fuente del botón: con 128 fijos, «Quedarme con los
            // dos» se quedaba en «Quedarme con los».
            button.Width = Math.Max(118, TextRenderer.MeasureText(text, button.Font).Width + 26);
            button.Margin = new Padding(8, 0, 0, 0);
            _tips.SetToolTip(button, tip);
            button.Click += (_, _) => { Choice = choice; DialogResult = DialogResult.OK; Close(); };
            return button;
        }

        // Orden de izquierda a derecha en pantalla: Cancelar · Omitir · Copiar las dos ·
        // Reemplazar. El botón resaltado es el que menos daño hace.
        var replace = Make("Reemplazar", "BORRA el archivo del destino y pone el nuevo en su sitio. Lo que había se pierde.", 0);
        var skip = Make("No copiar este", "Deja el destino como está y pasa al siguiente archivo.", 1);
        var both = Make("Quedarme con los dos", "Copia el nuevo con un nombre distinto; no se pierde ninguno.", 2);
        var cancel = Make("Cancelar la copia", "Detiene la transferencia completa.", 3);

        buttons.Controls.Add(replace);
        buttons.Controls.Add(skip);
        buttons.Controls.Add(both);
        buttons.Controls.Add(cancel);

        root.Controls.Add(heading, 0, 0);
        root.Controls.Add(subtitle, 0, 1);
        root.Controls.Add(compare, 0, 2);
        root.Controls.Add(_applyAll, 0, 3);
        root.Controls.Add(buttons, 0, 4);
        Controls.Add(root);

        AcceptButton = both;
        CancelButton = cancel;
        // Nadie empieza con el foco puesto: un botón enfocado se ve distinto de los demás y
        // eso es, otra vez, resaltar una respuesta. Se contesta con el ratón o con Tab.
        Shown += (_, _) => ActiveControl = null;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            Choice = 3;
            DialogResult = DialogResult.Cancel;
            Close();
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Tarjeta con los datos de uno de los dos archivos.</summary>
    private static Control Card(Palette palette, ToolTip tips, string title, string path, long size, DateTime modified,
        bool isNewer, bool isBigger)
    {
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = palette.Surface,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0, 0, 8, 0)
        };
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Label Line(string text, float points, Color color, bool bold = false) => new()
        {
            Text = text,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = color,
            Font = new Font("Segoe UI", points, bold ? FontStyle.Bold : FontStyle.Regular),
            AutoEllipsis = true,
            UseMnemonic = false,
            Margin = new Padding(0)
        };

        var folder = string.Empty;
        try { folder = Path.GetDirectoryName(path) ?? string.Empty; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        var sizeLine = Format.Bytes(size) + (isBigger ? "   ·   el más grande" : string.Empty);
        var dateLine = modified.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
                       + (isNewer ? "   ·   el más nuevo" : string.Empty);

        card.Controls.Add(Line(title.ToUpperInvariant(), 7.5f, palette.Muted, true), 0, 0);
        card.Controls.Add(Line(sizeLine, 12f, isBigger ? palette.Accent : palette.Text, true), 0, 1);
        card.Controls.Add(Line(dateLine, 9f, isNewer ? palette.Accent : palette.Text), 0, 2);
        card.Controls.Add(Line("Carpeta", 7.5f, palette.Muted, true), 0, 3);

        var folderLabel = Line(folder, 8.25f, palette.Muted);
        folderLabel.TextAlign = ContentAlignment.TopLeft;
        // El globo con la ruta se cuelga del cuadro (antes se creaba un ToolTip suelto que
        // nadie liberaba y se quedaba flotando en medio de la ventana).
        tips.SetToolTip(folderLabel, path);
        card.Controls.Add(folderLabel, 0, 4);
        return card;
    }
}

/// <summary>
/// Mensajes de XoPy con SU estética (no el cuadro nativo de Windows). Usa el mismo cuadro que las
/// preguntas con opciones (PromptDialog) y devuelve el mismo DialogResult que MessageBox, así que
/// los llamadores no cambian. Sustituye a MessageBox.Show en toda la aplicación.
/// </summary>
internal static class XoMessage
{
    public static DialogResult Show(IWin32Window? owner, string text, string caption,
        MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
        MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
    {
        string[] labels;
        DialogResult[] results;
        switch (buttons)
        {
            case MessageBoxButtons.AbortRetryIgnore:
                labels = new[] { "Abortar", "Reintentar", "Omitir" };
                results = new[] { DialogResult.Abort, DialogResult.Retry, DialogResult.Ignore }; break;
            case MessageBoxButtons.YesNo:
                labels = new[] { "Sí", "No" }; results = new[] { DialogResult.Yes, DialogResult.No }; break;
            case MessageBoxButtons.YesNoCancel:
                labels = new[] { "Sí", "No", "Cancelar" }; results = new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel }; break;
            case MessageBoxButtons.OKCancel:
                labels = new[] { "Aceptar", "Cancelar" }; results = new[] { DialogResult.OK, DialogResult.Cancel }; break;
            case MessageBoxButtons.RetryCancel:
                labels = new[] { "Reintentar", "Cancelar" }; results = new[] { DialogResult.Retry, DialogResult.Cancel }; break;
            default:
                labels = new[] { "Aceptar" }; results = new[] { DialogResult.OK }; break;
        }
        var defaultIndex = defaultButton switch
        {
            MessageBoxDefaultButton.Button2 => 1,
            MessageBoxDefaultButton.Button3 => 2,
            _ => 0
        };
        var index = PromptDialog.Ask(owner!, Palette.For(DarkNow()), caption, text, null, labels,
            Math.Min(defaultIndex, labels.Length - 1), icon);
        return index >= 0 && index < results.Length ? results[index] : results[^1];
    }

    public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        => Show(null, text, caption, buttons, icon);

    private static bool? _darkCache;

    /// <summary>Tema de la ventana principal. Se llama al arrancar y al cambiar el tema (sin leer settings.json cada vez).</summary>
    public static void SetDarkTheme(bool dark) => _darkCache = dark;

    private static bool DarkNow()
    {
        if (_darkCache is { } cached) return cached;
        var dark = false;
        try { dark = new SettingsStore().Load().DarkTheme; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        _darkCache = dark;
        return dark;
    }
}
