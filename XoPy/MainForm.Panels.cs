using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace XoPy;

public sealed partial class MainForm
{
    private readonly Font _headerFont = new("Segoe UI", 8.5f, FontStyle.Bold);
    private readonly Font _glyphFont = new(Icons.IconFamily, 11f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _chevronFont = new(Icons.IconFamily, 9f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _percentFont = new("Segoe UI", 8f, FontStyle.Bold);
    // Las dos fuentes del botón de multihilo, creadas UNA vez: generarlas en cada cambio de
    // estado era una fuga de recursos GDI (el mismo fallo que ya costó dos rondas).
    private readonly Font _barFont = new("Segoe UI", 8.75f, FontStyle.Regular);
    private readonly Font _barFontBold = new("Segoe UI", 8.75f, FontStyle.Bold);
    private readonly Font _smallFont = new("Segoe UI", 8.25f);
    private readonly Font _monoFont = new("Consolas", 8.25f);

    private Label _targetPathLabel = null!;
    private Panel _optionsScroll = null!;
    private Panel _statusScroll = null!;
    private bool _syncingOptions;
    private List<HistoryEntry> _history = new();

    // ---------------------------------------------------------------- pestaña: lista

    private Control BuildFilesPage()
    {
        // Pestaña «Lista de archivos»: SOLO la lista. Todo lo que antes iba encima (origen,
        // destino, archivo en curso, totales) ya está una única vez en la cabecera o en el pie.
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = _palette.Surface,
            Padding = new Padding(0),
            Margin = new Padding(0)
        };
        // FUERA el bloque «Origen / Destino» que iba encima de la lista: la cabecera de la
        // ventana ya muestra el archivo en curso y la carpeta de destino, y tenerlo dos veces
        // era justo lo que el usuario señalaba («destino sigue apareciendo dos veces»).
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(BuildListShell(), 0, 1);
        return page;
    }

    // ---------------------------------------------------------------- pestaña: destino

    private Control BuildTargetPage()
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = _palette.Surface,
            Padding = new Padding(16, 12, 16, 12)
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));

        var title = Ui.Label("Carpeta de destino", _palette, 11f, true);
        title.Anchor = AnchorStyles.Left;

        _targetPathLabel = new Label
        {
            Text = string.Empty,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = _palette.Text,
            BackColor = _palette.SurfaceAlt,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            Padding = new Padding(10, 0, 10, 0),
            AutoEllipsis = true,
            Margin = new Padding(0, 2, 0, 4)
        };

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Surface,
            Margin = new Padding(0)
        };
        var change = Ui.ToolButton("Cambiar…", Icons.Folder, _palette);
        Ui.Fit(change, 112, 30);
        change.Click += (_, _) => BrowseDestination();
        var open = Ui.ToolButton("Abrir", Icons.Open, _palette);
        Ui.Fit(open, 96, 30);
        open.Click += (_, _) => OpenFolder(_destination.Text.Trim());
        var save = Ui.ToolButton("Añadir a favoritos", Icons.Star, _palette);
        Ui.Fit(save, 148, 30);
        save.Click += (_, _) => AddFavorite();
        actions.Controls.AddRange(new Control[] { change, open, save });

        _targetFreeLabel = Ui.Label("", _palette, 8.75f, false, _palette.Muted);
        _targetFreeLabel.Anchor = AnchorStyles.Left;

        var listTitle = Ui.Label("Favoritos y destinos recientes", _palette, 9f, true, _palette.Muted);
        listTitle.Anchor = AnchorStyles.Left;

        _targetList = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = _palette.SurfaceAlt,
            ForeColor = _palette.Text,
            Font = new Font("Segoe UI", 9f),
            IntegralHeight = false,
            Margin = new Padding(0)
        };
        _targetList.DoubleClick += (_, _) =>
        {
            if (_targetList.SelectedItem is not string path) return;
            if (!Directory.Exists(path)) return;
            _destination.Text = path;
            SetStatus("Destino: " + path);
        };

        var hint = Ui.Label("Consejo: doble clic en un favorito para usarlo como destino. También puedes arrastrar una carpeta sobre la ventana.",
            _palette, 8.5f, false, _palette.Muted);
        hint.Dock = DockStyle.Fill;
        hint.AutoSize = false;
        hint.TextAlign = ContentAlignment.MiddleLeft;
        hint.Margin = new Padding(0, 4, 0, 0);

        page.Controls.Add(title, 0, 0);
        page.Controls.Add(_targetPathLabel, 0, 1);
        page.Controls.Add(actions, 0, 2);
        page.Controls.Add(_targetFreeLabel, 0, 3);
        page.Controls.Add(_targetList, 0, 4);
        page.Controls.Add(hint, 0, 5);
        return page;
    }

    private void UpdateTargetTab()
    {
        if (_targetPathLabel is null) return;
        var destination = _destination.Text.Trim();
        _targetPathLabel.Text = destination.Length == 0 ? "(sin destino)" : destination;

        var free = string.Empty;
        try
        {
            if (destination.Length > 0)
            {
                var root = Path.GetPathRoot(Path.GetFullPath(destination));
                if (!string.IsNullOrEmpty(root))
                {
                    var drive = new DriveInfo(root);
                    if (drive.IsReady)
                        free = $"{drive.Name}  ·  {Format.Bytes(drive.AvailableFreeSpace)} libres de {Format.Bytes(drive.TotalSize)}";
                }
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        _targetFreeLabel.Text = free;

        if (_targetList is null) return;
        var recent = _history.Where(entry => entry.Destination.Length > 0 && Directory.Exists(entry.Destination))
            .Select(entry => entry.Destination)
            .Where(path => !string.Equals(path, destination, StringComparison.OrdinalIgnoreCase));
        var paths = _settings.Favorites.Where(Directory.Exists)
            .Concat(recent)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(60)
            .ToList();

        if (_targetList.Items.Count == paths.Count && paths.Select((path, index) => _targetList.Items[index] as string == path).All(equal => equal))
            return;

        _targetList.BeginUpdate();
        _targetList.Items.Clear();
        foreach (var path in paths) _targetList.Items.Add(path);
        _targetList.EndUpdate();
    }

    // ---------------------------------------------------------------- pestaña: opciones

    private Control BuildOptionsPage()
    {
        _optionsScroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = _palette.Surface,
            Padding = new Padding(16, 12, 16, 12)
        };
        var scroll = _optionsScroll;

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = _palette.Surface,
            Padding = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var title = Ui.Label("Opciones de la transferencia", _palette, 11f, true);
        AddWideRow(grid, title, 30);

        // Las opciones dicen lo MISMO que los botones de la ventana de conflicto: antes aquí
        // ponía «Sobrescribir / Omitir / Cambiar el nombre» y allí «Reemplazar / No copiar
        // este / Quedarme con los dos», y parecían cosas distintas.
        _optConflict = new ChoiceButton(_palette, new[]
        {
            "Preguntar siempre",
            "Reemplazar siempre",
            "No copiar los repetidos",
            "Quedarme con los dos",
            "Reemplazar si el que copio es más nuevo",
            "Reemplazar si el que copio es más pequeño"
        }, (int)_settings.Conflict);
        AddRow(grid, "Si el destino ya existe:", _optConflict, 36, "«Preguntar» abre la ventana de conflicto, que compara los dos archivos.");

        _optError = new ChoiceButton(_palette, new[]
        {
            "Preguntar siempre",
            "Reintentar automáticamente",
            "Omitir y continuar",
            "Detener la transferencia"
        }, (int)_settings.OnError);
        AddRow(grid, "Si se produce un error:", _optError, 36, "Reintentar vuelve a probar cada archivo antes de darlo por fallido.");

        _optVerify = new ChoiceButton(_palette, new[]
        {
            "Sin verificación",
            "CRC32 (rápido)",
            "MD5",
            "SHA-1",
            "SHA-256 (recomendado)",
            "SHA-512"
        }, (int)_settings.Verify);
        AddRow(grid, "Algoritmo de verificación:", _optVerify, 36, "El hash se calcula al copiar y se compara con el original.");

        _optParallel = new NumericUpDown
        {
            Minimum = 1, Maximum = 16, Value = Math.Clamp(_settings.Parallelism, 1, 16),
            Width = 90, Font = new Font("Segoe UI", 9f)
        };
        Ui.StyleNumeric(_optParallel, _palette);
        AddRow(grid, "Archivos a la vez:", _optParallel, 32, "Pensado para un Ryzen 7 y NVMe: 4 va muy bien; súbelo si copias a varios discos.");

        _optBuffer = new NumericUpDown
        {
            Minimum = 64, Maximum = 8192, Increment = 256, Value = Math.Clamp(_settings.BufferKiB, 64, 8192),
            Width = 110, Font = new Font("Segoe UI", 9f)
        };
        Ui.StyleNumeric(_optBuffer, _palette);
        AddRow(grid, "Búfer por archivo (KB):", _optBuffer, 32, "4096 KB (4 MB) es lo recomendado; 1024 KB para equipos modestos.");

        _optRetries = new NumericUpDown
        {
            Minimum = 0, Maximum = 20, Value = Math.Clamp(_settings.RetryCount, 0, 20),
            Width = 90, Font = new Font("Segoe UI", 9f)
        };
        Ui.StyleNumeric(_optRetries, _palette);
        AddRow(grid, "Reintentos por archivo:", _optRetries, 32, null);

        var toggles = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = _palette.Surface,
            Margin = new Padding(0, 6, 0, 0)
        };
        _optVerifyAfterCopy = OptionCheck("Verificar cada archivo después de copiarlo", _settings.VerifyAfterCopy);
        _optPreserveTimestamps = OptionCheck("Conservar las fechas de modificación", _settings.PreserveTimestamps);
        _optRecycleBin = OptionCheck("Enviar a la Papelera de reciclaje al eliminar", _settings.UseRecycleBin);
        _optShowHashes = OptionCheck("Mostrar los hashes en la lista", _settings.ShowHashes);
        _optLocked = OptionCheck("Saltar permisos (archivos bloqueados o sin acceso)", _settings.CopyLockedFiles);
        _optResume = OptionCheck("Reanudar copias parciales al reintentar", _settings.ResumePartials);
        _optChecksums = OptionCheck("Crear un archivo de checksums al terminar", _settings.WriteChecksumFile);
        toggles.Controls.AddRange(new Control[]
        {
            _optVerifyAfterCopy, _optPreserveTimestamps, _optRecycleBin, _optShowHashes,
            _optLocked, _optResume, _optChecksums
        });
        AddWideRow(grid, toggles, 160);

        _optEngine = new ChoiceButton(_palette, new[] { "Nativo (recomendado)", "Robocopy", "Administrado" },
            (int)_settings.Engine);
        _optEngine.SelectedIndexChanged += (_, _) => SaveQuickOptions();
        AddRow(grid, "Motor de copia:", _optEngine, 36,
            "Nativo usa CopyFileEx. Robocopy va mejor con miles de archivos y redes. Administrado es el más compatible.");

        _optSecurePasses = new NumericUpDown
        {
            Minimum = 0, Maximum = 7, Value = Math.Clamp(_settings.SecureDeletePasses, 0, 7),
            Width = 90, Font = new Font("Segoe UI", 9f)
        };
        Ui.StyleNumeric(_optSecurePasses, _palette);
        AddRow(grid, "Pasadas de borrado seguro:", _optSecurePasses, 32,
            "0 borra de forma normal. Con 1 o 3 se sobrescribe el contenido antes de borrarlo (no vale en red).");

        var extraPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = _palette.Surface,
            Margin = new Padding(0)
        };
        extraPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        extraPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        _extraDestinations = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = _palette.SurfaceAlt,
            ForeColor = _palette.Text,
            Font = new Font("Segoe UI", 9f),
            IntegralHeight = false
        };
        var extraButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Surface,
            Margin = new Padding(0, 4, 0, 0)
        };
        var addExtra = Ui.ToolButton("Añadir destino…", Icons.FolderAdd, _palette);
        Ui.Fit(addExtra, 144, 26);
        addExtra.Click += (_, _) => AddExtraDestination();
        var removeExtra = Ui.ToolButton("Quitar", Icons.Remove, _palette);
        Ui.Fit(removeExtra, 84, 26);
        removeExtra.Click += (_, _) => RemoveExtraDestination();
        extraButtons.Controls.AddRange(new Control[] { addExtra, removeExtra });
        extraPanel.Controls.Add(_extraDestinations, 0, 0);
        extraPanel.Controls.Add(extraButtons, 0, 1);
        AddWideRow(grid, extraPanel, 116);
        var extraHint = Ui.Label("Cada archivo se copia también en estos destinos (copia a varios discos a la vez). Los destinos adicionales deben existir.",
            _palette, 8f, false, _palette.Muted);
        extraHint.AutoSize = false;
        extraHint.Dock = DockStyle.Fill;
        extraHint.Margin = new Padding(0, 0, 0, 6);
        AddWideRow(grid, extraHint, 26);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Surface,
            Margin = new Padding(0, 8, 0, 0)
        };
        var all = Ui.ToolButton("Todas las preferencias…", Icons.Settings, _palette, _palette.Accent);
        Ui.Fit(all, 196, 34);
        all.Click += (_, _) => ShowOptions();
        var save = Ui.ToolButton("Guardar", Icons.Save, _palette);
        Ui.Fit(save, 104, 34);
        save.Click += (_, _) => SaveQuickOptions();
        buttons.Controls.AddRange(new Control[] { all, save });
        AddWideRow(grid, buttons, 46);

        scroll.Controls.Add(grid);

        _optConflict.SelectedIndexChanged += (_, _) => SaveQuickOptions();
        _optError.SelectedIndexChanged += (_, _) => SaveQuickOptions();
        _optVerify.SelectedIndexChanged += (_, _) => SaveQuickOptions();
        _optParallel.ValueChanged += (_, _) => SaveQuickOptions();
        _optBuffer.ValueChanged += (_, _) => SaveQuickOptions();
        _optRetries.ValueChanged += (_, _) => SaveQuickOptions();
        _optVerifyAfterCopy.CheckedChanged += (_, _) => SaveQuickOptions();
        _optPreserveTimestamps.CheckedChanged += (_, _) => SaveQuickOptions();
        _optRecycleBin.CheckedChanged += (_, _) => SaveQuickOptions();
        _optLocked.CheckedChanged += (_, _) => SaveQuickOptions();
        _optResume.CheckedChanged += (_, _) => SaveQuickOptions();
        _optChecksums.CheckedChanged += (_, _) => SaveQuickOptions();
        _optSecurePasses.ValueChanged += (_, _) => SaveQuickOptions();
        _optShowHashes.CheckedChanged += (_, _) =>
        {
            _settings.ShowHashes = _optShowHashes.Checked;
            SaveSettingsFile();
            UpdateHashColumns();
        };

        RefreshExtraDestinations();
        return scroll;
    }

    private void AddExtraDestination()
    {
        using var dialog = new FolderBrowserDialog { Description = "Carpeta de destino adicional" };
        var current = _destination.Text.Trim();
        try { if (Directory.Exists(current)) dialog.SelectedPath = current; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var path = dialog.SelectedPath;
        if (string.IsNullOrWhiteSpace(path)) return;
        var primary = _destination.Text.Trim();
        if (string.Equals(path, primary, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("Esa carpeta ya es el destino principal.");
            return;
        }
        if (!_settings.ExtraDestinations.Contains(path, StringComparer.OrdinalIgnoreCase))
            _settings.ExtraDestinations.Add(path);
        SaveSettingsFile();
        RefreshExtraDestinations();
        SetStatus($"Destinos: {1 + _settings.ExtraDestinations.Count}. Cada archivo se copiará en todos.");
    }

    private void RemoveExtraDestination()
    {
        if (_extraDestinations.SelectedItem is not string path) return;
        _settings.ExtraDestinations.RemoveAll(candidate => string.Equals(candidate, path, StringComparison.OrdinalIgnoreCase));
        SaveSettingsFile();
        RefreshExtraDestinations();
    }

    private CheckBox OptionCheck(string text, bool value) => new()
    {
        Text = text,
        Checked = value,
        AutoSize = true,
        ForeColor = _palette.Text,
        BackColor = Color.Transparent,
        Font = new Font("Segoe UI", 9f),
        Margin = new Padding(0, 2, 0, 2)
    };

    private static void AddWideRow(TableLayoutPanel grid, Control control, int height)
    {
        var index = grid.RowStyles.Count;
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        grid.RowCount = index + 1;
        grid.Controls.Add(control, 0, index);
        grid.SetColumnSpan(control, 2);
    }

    private void AddRow(TableLayoutPanel grid, string label, Control control, int height, string? hint)
    {
        var index = grid.RowStyles.Count;
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        grid.RowCount = index + 1;

        var text = Ui.Label(label, _palette, 9f);
        text.Anchor = AnchorStyles.Left;
        grid.Controls.Add(text, 0, index);
        grid.Controls.Add(control, 1, index);

        if (string.IsNullOrEmpty(hint)) return;
        var hintRow = grid.RowStyles.Count;
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        grid.RowCount = hintRow + 1;
        // Una sola línea: la fila mide 20 px y un Label normal parte el texto en dos
        // renglones, así que la segunda mitad de la frase se quedaba fuera.
        var hintLabel = new Ui.OneLineLabel
        {
            Text = hint,
            Dock = DockStyle.Fill,
            ForeColor = _palette.Muted,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 8f),
            TextAlign = ContentAlignment.TopLeft,
            Margin = new Padding(0, 0, 0, 4)
        };
        grid.Controls.Add(hintLabel, 0, hintRow);
        grid.SetColumnSpan(hintLabel, 2);
    }

    private void SyncQuickOptions()
    {
        if (_optConflict is null) return;
        _syncingOptions = true;
        try
        {
            _optConflict.SelectedIndex = (int)_settings.Conflict;
            _optError.SelectedIndex = (int)_settings.OnError;
            _optVerify.SelectedIndex = (int)_settings.Verify;
            _optParallel.Value = Math.Clamp(_settings.Parallelism, 1, 16);
            _optBuffer.Value = Math.Clamp(_settings.BufferKiB, 64, 8192);
            _optRetries.Value = Math.Clamp(_settings.RetryCount, 0, 20);
            _optVerifyAfterCopy.Checked = _settings.VerifyAfterCopy;
            _optPreserveTimestamps.Checked = _settings.PreserveTimestamps;
            _optRecycleBin.Checked = _settings.UseRecycleBin;
            _optShowHashes.Checked = _settings.ShowHashes;
            if (_optEngine is not null) _optEngine.SelectedIndex = (int)_settings.Engine;
        }
        finally
        {
            _syncingOptions = false;
        }
    }

    private void SaveQuickOptions()
    {
        if (_syncingOptions || _optConflict is null) return;
        _settings.Conflict = (ConflictPolicy)_optConflict.SelectedIndex;
        _settings.OnError = (ErrorPolicy)_optError.SelectedIndex;
        _settings.Verify = VerifyFromIndex(_optVerify.SelectedIndex);
        _settings.Parallelism = (int)_optParallel.Value;
        _settings.BufferKiB = (int)_optBuffer.Value;
        _settings.RetryCount = (int)_optRetries.Value;
        _settings.VerifyAfterCopy = _optVerifyAfterCopy.Checked;
        _settings.PreserveTimestamps = _optPreserveTimestamps.Checked;
        _settings.UseRecycleBin = _optRecycleBin.Checked;
        _settings.ShowHashes = _optShowHashes.Checked;
        _settings.CopyLockedFiles = _optLocked.Checked;
        _settings.Engine = (CopyEngineKind)Math.Clamp(_optEngine.SelectedIndex, 0, 2);
        _settings.ResumePartials = _optResume.Checked;
        _settings.WriteChecksumFile = _optChecksums.Checked;
        _settings.SecureDeletePasses = (int)_optSecurePasses.Value;
        SaveSettingsFile();

        _verifyCheck.Checked = _settings.VerifyAfterCopy;
        _verifyCheck.Text = _settings.VerifyAfterCopy
            ? $"Verificar ({Format.Algorithm(_settings.Verify)})"
            : "Verificar";
        UpdateHashColumns();
    }

    private static VerifyAlgorithm VerifyFromIndex(int index) => index switch
    {
        1 => VerifyAlgorithm.Crc32,
        2 => VerifyAlgorithm.Md5,
        3 => VerifyAlgorithm.Sha1,
        4 => VerifyAlgorithm.Sha256,
        5 => VerifyAlgorithm.Sha512,
        _ => VerifyAlgorithm.None
    };

    // ---------------------------------------------------------------- pestaña: estado

    private Control BuildStatusPage()
    {
        // Igual que la pestaña Opciones: el contenido tiene su alto natural y, si la ventana
        // es pequeña, la pestaña se desplaza. Repartir el hueco a porcentajes dejaba las
        // filas de la tabla en 14 px y los rótulos se montaban unos encima de otros.
        _statusScroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = _palette.Surface,
            Padding = new Padding(16, 10, 16, 8)
        };
        var scroll = _statusScroll;

        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = _palette.Surface,
            Padding = new Padding(0)
        };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 109));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

        var title = Ui.Label("Estado de la transferencia", _palette, 11f, true);
        title.Anchor = AnchorStyles.Left;

        _stOperation = StatusLine();

        var progressRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            BackColor = _palette.Surface,
            RowCount = 1
        };
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
        _stProgress = new ProgressStrip(_palette) { Dock = DockStyle.Fill, Height = 12, Margin = new Padding(0, 6, 8, 4) };
        _stPercent = new Label
        {
            Text = "0 %",
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = _palette.Text,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        };
        progressRow.Controls.Add(_stProgress, 0, 0);
        progressRow.Controls.Add(_stPercent, 1, 0);

        _stSpeed = StatusLine();
        _stEta = StatusLine();

        var speedRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = _palette.Surface,
            Margin = new Padding(0)
        };
        speedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        speedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        _stEta.TextAlign = ContentAlignment.MiddleRight;
        speedRow.Controls.Add(_stSpeed, 0, 0);
        speedRow.Controls.Add(_stEta, 1, 0);

        var categories = BuildCategoryGrid();

        var hint = Ui.OneLine("Los hashes están en la pestaña Lista de archivos; el registro, en %LOCALAPPDATA%\\XoPy\\transfer.log.",
            _palette, 8.5f, false, _palette.Muted);
        hint.Dock = DockStyle.Fill;
        hint.TextAlign = ContentAlignment.MiddleLeft;
        hint.Margin = new Padding(0, 4, 0, 0);

        // «Origen» y «Destino» NO están en esta pestaña: salen ya en la cabecera de la
        // ventana, que está siempre a la vista. Eran dos de los datos repetidos.
        page.Controls.Add(title, 0, 0);
        page.Controls.Add(_stOperation, 0, 1);
        page.Controls.Add(progressRow, 0, 2);
        page.Controls.Add(speedRow, 0, 3);
        page.Controls.Add(categories, 0, 4);
        page.Controls.Add(hint, 0, 5);
        scroll.Controls.Add(page);
        return scroll;
    }

    private Control BuildCategoryGrid()
    {
        var names = new[] { "Correctos", "Verificados", "Fallidos", "Total" };
        var colors = new[]
        {
            Color.FromArgb(87, 211, 140),
            _palette.Accent,
            _palette.Warning,
            _palette.Text
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 5,
            BackColor = _palette.Surface,
            Margin = new Padding(0, 4, 0, 0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16));
        for (var row = 0; row < 5; row++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 21));

        var headers = new[] { "Categoría", "Archivos", "Bytes", "Tiempo" };
        for (var column = 0; column < 4; column++)
        {
            var header = Ui.Label(headers[column], _palette, 8.5f, true, _palette.Muted);
            header.AutoSize = false;
            header.Dock = DockStyle.Fill;
            header.TextAlign = column == 0 ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleRight;
            grid.Controls.Add(header, column, 0);
        }

        for (var row = 0; row < 4; row++)
        {
            var name = Ui.Label(names[row], _palette, 9f, row == 3, colors[row]);
            name.AutoSize = false;
            name.Dock = DockStyle.Fill;
            name.TextAlign = ContentAlignment.MiddleLeft;
            grid.Controls.Add(name, 0, row + 1);

            for (var column = 0; column < 3; column++)
            {
                var value = Ui.Label(row == 3 ? "0" : "—", _palette, 9f, row == 3, colors[row]);
                value.AutoSize = false;
                value.Dock = DockStyle.Fill;
                value.TextAlign = ContentAlignment.MiddleRight;
                if (row == 3) value.Text = "—";
                _categoryValues[row, column] = value;
                grid.Controls.Add(value, column + 1, row + 1);
            }
        }

        return grid;
    }

    /// <summary>
    /// <paramref name="leafCount"/> y <paramref name="doneFiles"/> vienen ya contados: antes
    /// se le pasaba la lista entera de archivos y volvía a recorrerla para sacar esas dos
    /// cifras, tres veces por segundo.
    /// </summary>
    private void UpdateTransferHeader(int leafCount, int doneFiles, TransferItem? runningLeaf, long done, long total, double percent)
    {
        if (_hdrCopyState is null) return;

        // El motor de la lista que se está VIENDO: con dos copias a la vez en la misma
        // ventana, la cabecera enseña la de la lista abierta.
        var engine = ViewEngine;
        var running = engine.IsRunning;
        // LA COPIA PARADA ESPERANDO UNA RESPUESTA SE DICE. Mientras hay un cuadro abierto
        // (un conflicto o un error) el motor no toca el disco: el archivo en curso se
        // quedaba clavado con «0 B/s» y «quedan 00:00» y parecía que XoPy se hubiera
        // colgado. Ahora la píldora lo dice y el renglón explica qué hacer.
        var waiting = running && engine.IsWaitingForUser;
        var stateText = waiting
            ? "Esperando"
            : running
            ? RunningMixed() ? "Copiando y moviendo" : _lastOperation switch
            {
                OperationType.Move => "Moviendo",
                OperationType.Delete => "Eliminando",
                OperationType.Test => "Verificando",
                _ => "Copiando"
            }
            : _items.Count == 0 ? "Inactivo"
            : _items.Any(item => item.State == ItemState.Failed) ? "Con errores" : "Preparado";

        // ORIGEN ARRIBA, DESTINO ABAJO. La línea de arriba lleva la píldora del estado y la
        // RUTA COMPLETA DEL ARCHIVO DE ORIGEN («C:\Users\…\Movies\peli.mkv»); la de abajo,
        // la ruta completa a donde se está escribiendo («E:\Need for Speed\peli.mkv»).
        // Antes arriba salía la carpeta de destino y debajo el origen: estaba del revés.
        _hdrTargetState.Text = stateText;
        if (_hdrTargetState is PillLabel pillTop)
            pillTop.Accent = _items.Any(item => item.State == ItemState.Failed) ? _palette.Danger
                : running ? _palette.AccentSoft
                : _palette.Raised;
        var current = runningLeaf?.SourcePath;
        if (string.IsNullOrWhiteSpace(current) && !string.IsNullOrWhiteSpace(runningLeaf?.CurrentFile))
            current = runningLeaf!.CurrentFile;
        _hdrTargetPath.Text = string.IsNullOrWhiteSpace(current)
            // Entre un archivo y otro no hay ninguno «en curso»: se muestra el siguiente pendiente
            // (lo que se copia ahora mismo). «Preparando» solo si de verdad no queda nada que mostrar.
            // Con la copia en marcha NUNCA se dice «Preparando» mientras haya algo que nombrar: primero
            // el archivo que se está moviendo (leyendo, escribiendo, verificando o en pausa), luego el
            // siguiente pendiente y por último el último terminado. «Preparando» solo al empezar de cero.
            ? (running ? (_items.FirstOrDefault(item => item.Kind != ItemKind.Folder
                              && item.State is ItemState.Running or ItemState.Verifying or ItemState.Paused)?.SourcePath
                          ?? ViewEngine.NextPending()?.SourcePath
                          ?? _items.LastOrDefault(item => item.Kind != ItemKind.Folder && item.State == ItemState.Completed)?.SourcePath
                          ?? "Preparando la transferencia…")
                : _items.FirstOrDefault()?.SourcePath is { Length: > 0 } first ? first : "—")
            : current;
        if (leafCount == 0)
        {
            _hdrCopyInfo.Text = string.Empty;
        }
        // En la cabecera «Copiando» solo va el AVANCE (archivos terminados y tiempo que
        // queda). El total de archivos, el tamaño y el porcentaje ya están en el pie y en la
        // barra: repetirlos aquí era el duplicado de la captura 18.
        else if (waiting)
        {
            _hdrCopyInfo.Text = "Contesta al aviso";
        }
        else if (running && engine.IsPaused)
        {
            _hdrCopyInfo.Text = "En pausa";
        }
        else if (running)
        {
            var remaining = engine.Remaining;
            _hdrCopyInfo.Text = remaining > TimeSpan.Zero
                ? $"Quedan {Format.Duration(remaining)}"
                : "Terminando…";
        }
        else
        {
            _hdrCopyInfo.Text = string.Empty;
        }
        // PRIMERA LÍNEA = EL ARCHIVO EN CURSO. Su número y su barra son los del archivo que
        // se está copiando ahora mismo, no los del total (el total va en la línea de abajo).
        var fileNow = runningLeaf is { SizeBytes: > 0 }
            ? Math.Clamp(runningLeaf.TransferredBytes * 100d / runningLeaf.SizeBytes, 0, 100)
            : runningLeaf is not null ? 0 : 0;
        _hdrFileBar.Value = running ? fileNow : 0;
        // AZUL DE VERDAD, PERO MÁS APAGADO QUE EL DEL TOTAL. Con el azul casi negro de
        // antes (#1F3D5C) el avance del archivo no se veía sobre la pista gris: parecía
        // que XoPy no lo enseñaba. Ahora es un azul intermedio: se distingue de un
        // vistazo y sigue sin competir con la barra grande de la copia entera.
        _hdrFileBar.FillColor = Blend(_palette.Accent, _palette.AccentSoft, 0.35);
        _hdrCopyPercent.Text = running && runningLeaf is not null ? $"{fileNow:0.0} %" : "—";
        if (running && runningLeaf is { SizeBytes: > 0 })
            _hdrCopyInfo.Text = $"{Format.Bytes(runningLeaf.TransferredBytes)} de {Format.Bytes(runningLeaf.SizeBytes)}"
                                + (engine.IsPaused ? "  ·  en pausa"
                                    : waiting ? "  ·  esperando tu respuesta" : string.Empty);

        _hdrCopyState.Text = "Destino";
        if (_hdrCopyState is PillLabel pillBottom)
            pillBottom.Accent = running && !string.IsNullOrWhiteSpace(_destination.Text) ? _palette.AccentSoft : _palette.Raised;
        // RUTA COMPLETA HASTA EL ARCHIVO, no la carpeta: el usuario quiere leer de un
        // vistazo el archivo que se está escribiendo, igual que arriba lee el de origen.
        var destination = DestinationFileOf(runningLeaf);
        var extras = _settings.ExtraDestinations.Count;
        _hdrCopyPath.Text = extras > 0 ? $"{destination}  (+{extras})" : destination;

        // CUÁNTOS ARCHIVOS VAN. Va en la línea «Total», que se ve en los dos modos: en la
        // ventana reducida la lista está escondida y el pie no existe, así que este era el
        // único sitio donde mirar cuánto queda por copiar.
        var leftFiles = Math.Max(0, leafCount - doneFiles);
        var leftBytes = Math.Max(0, total - done);
        // CUÁNTOS VAN Y CUÁNTOS FALTAN, EN ARCHIVOS Y EN TAMAÑO, MÁS LA VELOCIDAD Y EL
        // TIEMPO QUE QUEDA. Todo eso en una sola línea no cabe en la ventana reducida, así
        // que se preparan tres versiones del mismo dato —larga, media y corta— y se usa la
        // más completa que QUEPA de verdad en el hueco que hay (ver AjustarAlAncho).
        string largo, medio, corto;
        if (leafCount == 0 && total == 0)
        {
            largo = medio = corto = string.Empty;
        }
        else
        {
            var files = leafCount > 0;
            largo = (files ? $"{doneFiles} de {Format.Files(leafCount)} · faltan {leftFiles}" : string.Empty)
                    + (files && total > 0 ? "  ·  " : string.Empty)
                    + (total > 0 ? $"{Format.Bytes(done)} de {Format.Bytes(total)} · faltan {Format.Bytes(leftBytes)}" : string.Empty);
            medio = (files ? $"{doneFiles}/{leafCount} · faltan {leftFiles}" : string.Empty)
                    + (files && total > 0 ? "  ·  " : string.Empty)
                    + (total > 0 ? $"{Format.Bytes(done)}/{Format.Bytes(total)} · faltan {Format.Bytes(leftBytes)}" : string.Empty);
            corto = (files ? $"{doneFiles}/{leafCount}" : string.Empty)
                    + (files && total > 0 ? " · " : string.Empty)
                    + (total > 0 ? $"{Format.Bytes(done)}/{Format.Bytes(total)}" : string.Empty);
        }

        string cola, colaCorta;
        if (waiting)
        {
            // Ni velocidad ni tiempo restante: los dos serían mentira mientras el motor
            // está parado esperando a que alguien conteste.
            cola = "parada: hay un aviso esperando respuesta";
            colaCorta = "esperando";
        }
        else if (running && engine.IsPaused)
        {
            cola = colaCorta = "en pausa";
        }
        else if (running)
        {
            var speed = engine.SpeedBytesPerSecond;
            var remaining = engine.Remaining;
            cola = speed > 0 ? $"{Format.Speed(speed)}  ·  quedan {Format.Duration(remaining)}" : "calculando…";
            colaCorta = speed > 0 ? $"{Format.Speed(speed)} · {Format.Duration(remaining)}" : "…";
        }
        else
        {
            cola = colaCorta = string.Empty;
        }

        _hdrTargetInfo.Text = AjustarAlAncho(_hdrTargetInfo,
            Unir(largo, cola, "  ·  "),
            Unir(medio, cola, "  ·  "),
            Unir(medio, colaCorta, " · "),
            Unir(corto, colaCorta, " · "));

        // SEGUNDA LÍNEA = EL TOTAL de la copia, con su barra justo debajo.
        _hdrCopyBar.Value = percent;
        _hdrCopyBar.FillColor = _items.Any(item => item.State == ItemState.Failed) && !running ? _palette.Warning : _palette.Accent;
        _hdrTargetPercent.Text = leafCount == 0 ? "—" : $"{percent:0.0} %";
    }

    /// <summary>
    /// Ruta completa del archivo de destino TAL COMO LA MUESTRA LA LISTA: la misma carpeta que
    /// <see cref="DestinationText"/> (el destino real de la copia en marcha) más el nombre del archivo.
    /// Antes la barra usaba la caja de destino, que puede no ser la carpeta que se está escribiendo.
    /// </summary>
    private string DestinationFileOf(TransferItem? leaf)
    {
        if (leaf is null) return DestinationPathOf(null);
        var carpeta = DestinationText(leaf);
        if (string.IsNullOrWhiteSpace(carpeta)) return DestinationPathOf(leaf);
        try
        {
            var nombre = !string.IsNullOrWhiteSpace(leaf.DestinationPath) ? Path.GetFileName(leaf.DestinationPath)
                : !string.IsNullOrWhiteSpace(leaf.RelativePath) ? Path.GetFileName(leaf.RelativePath)
                : Path.GetFileName(leaf.SourcePath);
            if (leaf.Kind != ItemKind.File || string.IsNullOrWhiteSpace(nombre)) return carpeta;
            return Path.Combine(carpeta, nombre);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return carpeta; }
    }

    /// <summary>
    /// Ruta COMPLETA (carpeta + nombre) a la que va ese archivo. Si el motor aún no la ha
    /// fijado, se arma con el destino de la lista y la subcarpeta que le toque; si no hay
    /// archivo en curso, se enseña el destino de la lista para no dejar la línea vacía.
    /// </summary>
    private string DestinationPathOf(TransferItem? leaf)
    {
        var root = _destination.Text.Trim();
        if (leaf is not null && leaf.EsperaDestino) return "En espera: elige su carpeta (Enviar a → Elegir destino)";
        if (leaf is not null && !string.IsNullOrWhiteSpace(leaf.DestinationPath)) return leaf.DestinationPath;
        if (string.IsNullOrWhiteSpace(root)) return "Sin destino — se preguntará al copiar";
        if (leaf is null) return root;
        try
        {
            var relative = leaf.RelativePath;
            if (string.IsNullOrWhiteSpace(relative))
                relative = string.IsNullOrWhiteSpace(leaf.SourcePath) ? leaf.Name : Path.GetFileName(leaf.SourcePath);
            if (string.IsNullOrWhiteSpace(relative)) return root;
            return Path.Combine(root, relative);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return root; }
    }

    private static string Unir(string head, string tail, string separator) =>
        head.Length > 0 && tail.Length > 0 ? head + separator + tail
        : head.Length > 0 ? head : tail;

    /// <summary>
    /// Elige la versión MÁS COMPLETA del texto que de verdad cabe en el hueco del rótulo.
    /// La línea «Total» tiene que enseñar archivos, megas, velocidad y tiempo restante, y
    /// en la ventana reducida eso no cabe entero: en vez de cortarlo con puntos suspensivos
    /// (que es como se perdía justo el final, el tiempo que queda) se acorta la redacción.
    /// </summary>
    private static string AjustarAlAncho(Label label, params string[] options)
    {
        if (options.Length == 0) return string.Empty;
        try
        {
            // Hueco real: el ancho de la fila menos la píldora, el porcentaje y un trozo
            // para la ruta de destino, que también tiene derecho a verse.
            var row = label.Parent;
            var available = (row?.ClientSize.Width ?? 0) - 84 - 56 - 24 - 150;
            if (available <= 80) available = Math.Max(120, (row?.ClientSize.Width ?? 400) - 160);
            var font = label.Font ?? SystemFonts.DefaultFont;
            foreach (var option in options)
            {
                if (option.Length == 0) continue;
                var size = TextRenderer.MeasureText(option, font, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                if (size.Width <= available) return option;
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return options[^1];
    }

    private void UpdateCategories()
    {
        if (_categoryValues[0, 0] is null) return;

        var files = _items.Where(item => item.Kind == ItemKind.File).ToList();
        var verified = files.Count(item => item.State == ItemState.Completed && !string.IsNullOrWhiteSpace(item.HashTarget));
        var failed = files.Count(item => item.State == ItemState.Failed);
        var ok = files.Count(item => item.State == ItemState.Completed) - verified;
        var completed = files.Where(item => item.State == ItemState.Completed).ToList();
        var elapsed = ViewEngine.IsRunning ? ViewEngine.Elapsed : _sessionElapsed;
        var bytes = completed.Sum(item => Math.Max(0, item.SizeBytes));
        var time = elapsed > TimeSpan.Zero ? Format.Duration(elapsed) : "—";

        void Set(int row, int count, string size, string seconds)
        {
            _categoryValues[row, 0].Text = count.ToString();
            _categoryValues[row, 1].Text = size;
            _categoryValues[row, 2].Text = seconds;
        }

        Set(0, ok, Format.Bytes(completed.Where(item => string.IsNullOrWhiteSpace(item.HashTarget)).Sum(item => item.SizeBytes)), time);
        Set(1, verified, Format.Bytes(completed.Where(item => !string.IsNullOrWhiteSpace(item.HashTarget)).Sum(item => item.SizeBytes)), time);
        Set(2, failed, Format.Bytes(files.Where(item => item.State == ItemState.Failed).Sum(item => Math.Max(0, item.SizeBytes))), "—");
        Set(3, files.Count, Format.Bytes(files.Sum(item => Math.Max(0, item.SizeBytes))), elapsed > TimeSpan.Zero ? Format.Duration(elapsed) : "—");
        _ = bytes;
    }

    private Label StatusLine() => new()
    {
        Text = string.Empty,
        AutoSize = false,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = _palette.Muted,
        BackColor = Color.Transparent,
        Font = new Font("Segoe UI", 9f),
        AutoEllipsis = true,
        Margin = new Padding(0)
    };

    /// <summary>
    /// ¿La lista que se ve está copiando Y moviendo a la vez? Pasa cuando se pega algo cortado
    /// en una lista que ya copia: cada elemento lleva su operación y el texto general lo dice.
    /// </summary>
    private bool RunningMixed()
    {
        var active = _items.Where(item => item.Kind != ItemKind.Folder
            && item.State is ItemState.Running or ItemState.Paused or ItemState.Verifying).ToList();
        return active.Any(item => item.Operation == OperationType.Move)
            && active.Any(item => item.Operation == OperationType.Copy);
    }

    private void UpdateStatusTab(double percent, long done, long total, string current)
    {
        if (_stOperation is null) return;
        var engine = ViewEngine;
        var running = engine.IsRunning;
        var operationText = RunningMixed() ? "copiar y mover" : _lastOperation switch
        {
            OperationType.Move => "mover",
            OperationType.Delete => "eliminar",
            OperationType.Test => "test / verificar",
            _ => "copiar"
        };
        _stOperation.Text = "Operación: " + operationText;

        _stProgress.Value = percent;
        _stPercent.Text = $"{percent:0.0} %";
        _stProgress.FillColor = _items.Any(item => item.State == ItemState.Failed) && !running ? _palette.Warning : _palette.Accent;
        UpdateCategories();

        if (running)
        {
            var speed = engine.SpeedBytesPerSecond;
            var remaining = speed > 1 && total > done ? TimeSpan.FromSeconds((total - done) / speed) : TimeSpan.Zero;
            _stSpeed.Text = $"Velocidad: {(speed > 0 ? Format.Speed(speed) : "calculando…")}"
                + (engine.IsPaused ? "  ·  en pausa" : string.Empty);
            _stEta.Text = "Tiempo restante: " + (remaining > TimeSpan.Zero ? Format.Duration(remaining) : "—");
        }
        else
        {
            _stSpeed.Text = _sessionElapsed.TotalSeconds > 0.2
                ? $"Última transferencia: {Format.Speed(_sessionBytes / Math.Max(0.1, _sessionElapsed.TotalSeconds))}  ·  {Format.Duration(_sessionElapsed)}"
                : "Velocidad: —";
            _stEta.Text = "Tiempo restante: —";
        }
    }

    // ---------------------------------------------------------------- pestaña: registro

    private Control BuildLogPage()
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = _palette.Surface,
            Padding = new Padding(16, 12, 16, 12)
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

        var title = Ui.Label("Registro de transferencias", _palette, 11f, true);
        title.Anchor = AnchorStyles.Left;

        _logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = _palette.SurfaceAlt,
            ForeColor = _palette.Text,
            Font = _monoFont,
            Margin = new Padding(0)
        };

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = _palette.Surface
        };
        var refresh = Ui.ToolButton("Actualizar", Icons.Refresh, _palette);
        Ui.Fit(refresh, 112, 32);
        refresh.Click += (_, _) => RefreshLog();
        var open = Ui.ToolButton("Abrir el archivo de registro", Icons.Open, _palette);
        Ui.Fit(open, 196, 32);
        open.Click += (_, _) => OpenLogFile();
        // INFORME PARA MANDAR. Un solo archivo de texto con TODO lo que hace falta para
        // diagnosticar un fallo sin estar delante del ordenador: versión, Windows, discos,
        // ajustes, últimas transferencias, errores y el registro técnico completo.
        var export = Ui.ToolButton("Guardar informe para enviar…", Icons.Save, _palette);
        Ui.Fit(export, 226, 32);
        export.Click += (_, _) => ExportDiagnosticReport();
        actions.Controls.AddRange(new Control[] { refresh, open, export });

        page.Controls.Add(title, 0, 0);
        page.Controls.Add(_logBox, 0, 1);
        page.Controls.Add(actions, 0, 2);
        return page;
    }

    private void RefreshLog()
    {
        if (_logBox is null) return;
        try { SetWindowTheme(_logBox.Handle, "DarkMode_Explorer", null); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        var builder = new StringBuilder();
        builder.AppendLine("=== Historial de transferencias ===");
        if (_history.Count == 0) builder.AppendLine("(todavía no hay transferencias)");
        foreach (var entry in _history.Take(40)) builder.AppendLine(entry.Summary);
        builder.AppendLine();
        builder.AppendLine("=== Registro técnico (transfer.log) ===");
        builder.AppendLine(ReadLogTail());
        _logBox.Text = builder.ToString();
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.ScrollToCaret();
    }

    private static string ReadLogTail()
    {
        // El registro se escribe con búfer: hay que volcarlo antes de leerlo o faltarían
        // justo las últimas líneas, que son las interesantes.
        FileLog.Flush();
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XoPy", "transfer.log");
            if (!File.Exists(path)) return "(el registro todavía está vacío)";
            var info = new FileInfo(path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, info.Length - 160 * 1024);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var text = reader.ReadToEnd();
            if (start > 0)
            {
                var newline = text.IndexOf('\n');
                if (newline >= 0) text = text[(newline + 1)..];
            }
            return text;
        }
        catch (Exception ex)
        {
            return "(no se pudo leer el registro: " + ex.Message + ")";
        }
    }

    /// <summary>
    /// Guarda un informe completo en un archivo de texto y abre la carpeta donde queda.
    /// Es el archivo que el usuario puede adjuntar cuando algo falla: lleva el estado del
    /// programa y el registro, sin tener que buscar nada en %LOCALAPPDATA%.
    /// </summary>
    private void ExportDiagnosticReport()
    {
        try
        {
            // El registro se escribe con búfer: se vuelca para que el informe lleve también
            // las últimas líneas (las del fallo que se quiere contar).
            FileLog.Flush();
            // EL INFORME SE ESCRIBE ANTES DE PREGUNTAR DÓNDE. Así, pase lo que pase con la
            // carpeta elegida, el texto ya existe y nunca se guarda un archivo de 0 bytes
            // (al usuario le salió uno vacío porque la escritura se cortó a medias).
            var contents = BuildDiagnosticReport();

            // La carpeta inicial es la PRIMERA en la que de verdad se puede escribir. Si se
            // le ofrece el Escritorio y Windows lo tiene protegido (acceso controlado a
            // carpetas, carpeta de empresa, OneDrive sin permiso), el cuadro de guardar del
            // sistema suelta su propio aviso «No tiene permisos para guardar en esta
            // ubicación. ¿Desea guardar en Documents?», que es el que veía el usuario.
            var folder = FirstWritableFolder(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                _store.DataFolder,
                Path.GetTempPath());
            var name = $"XoPy-informe-{DateTime.Now:yyyyMMdd-HHmm}.txt";
            var target = Path.Combine(folder, name);

            using (var save = new SaveFileDialog
                   {
                       Title = "Guardar el informe de XoPy (elige la carpeta que quieras)",
                       Filter = "Informe de texto (*.txt)|*.txt|Todos los archivos (*.*)|*.*",
                       FileName = name,
                       InitialDirectory = folder,
                       OverwritePrompt = true,
                       // Sin comprobaciones del cuadro del sistema: la carpeta la elige el
                       // usuario y los permisos los comprobamos nosotros al escribir, con un
                       // mensaje que explica qué pasa y ofrece otra carpeta.
                       CheckPathExists = true,
                       RestoreDirectory = true,
                       AddExtension = true,
                       DefaultExt = "txt"
                   })
            {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                target = save.FileName;
            }

            while (true)
            {
                if (TryWriteReport(target, contents, out var error))
                {
                    FileLog.Write("Informe guardado en " + target);
                    SetStatus("Informe guardado: " + target);
                    try { ProcesoSeguro.Lanzar(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + target + "\"") { UseShellExecute = true }); }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    return;
                }

                // No se pudo escribir ahí: se explica POR QUÉ y se ofrece una salida, en vez
                // del aviso seco de Windows. La copia de seguridad siempre funciona porque
                // va a la carpeta de datos del propio programa.
                var fallbackFolder = Path.Combine(_store.DataFolder, "informes");
                var fallback = Path.Combine(fallbackFolder, Path.GetFileName(target));
                var choice = PromptDialog.Ask(this, _palette, "No se pudo guardar ahí",
                    "Windows no deja escribir en esa carpeta:\n" + target,
                    error + "\n\n" + AccessHint(Path.GetDirectoryName(target) ?? string.Empty) +
                    "\n\nPuedes elegir otra carpeta o guardarlo en la carpeta de XoPy:\n" + fallbackFolder,
                    new[] { "Elegir otra carpeta…", "Guardar en la carpeta de XoPy", "Cancelar" });
                if (choice == 2) return;
                if (choice == 1)
                {
                    Directory.CreateDirectory(fallbackFolder);
                    target = fallback;
                    continue;
                }

                using var again = new SaveFileDialog
                {
                    Title = "Guardar el informe de XoPy",
                    Filter = "Informe de texto (*.txt)|*.txt|Todos los archivos (*.*)|*.*",
                    FileName = Path.GetFileName(target),
                    OverwritePrompt = true,
                    RestoreDirectory = true,
                    AddExtension = true,
                    DefaultExt = "txt"
                };
                if (again.ShowDialog(this) != DialogResult.OK) return;
                target = again.FileName;
            }
        }
        catch (Exception ex)
        {
            ShowError("No se pudo guardar el informe: " + ex.Message);
        }
    }

    /// <summary>
    /// Escribe el informe COMPLETO o no deja nada: primero se vuelca en un archivo
    /// temporal de la misma carpeta y después se renombra. Si la escritura se corta a
    /// medias (permisos, disco lleno, antivirus), el usuario no se queda con un archivo
    /// de 0 bytes creyendo que tiene el informe.
    /// </summary>
    private static bool TryWriteReport(string target, string contents, out string error)
    {
        error = string.Empty;
        var temp = target + ".tmp";
        try
        {
            var folder = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(temp, contents, new UTF8Encoding(true));
            if (new FileInfo(temp).Length <= 0) throw new IOException("El archivo se quedó vacío.");
            if (File.Exists(target)) File.Delete(target);
            File.Move(temp, target);
            return true;
        }
        catch (Exception ex)
        {
            error = CopyEngine.Describe(ex);
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            return false;
        }
    }

    /// <summary>Primera carpeta de la lista en la que este usuario puede escribir de verdad.</summary>
    private static string FirstWritableFolder(params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (CopyEngine.CanWriteInFolder(candidate)) return candidate;
        }
        return Path.GetTempPath();
    }

    /// <summary>Pista concreta cuando Windows no deja escribir en una carpeta.</summary>
    private static string AccessHint(string folder)
        => CopyEngine.ProtectedFolderHint(folder) ??
           "Comprueba que la carpeta exista, que la unidad no esté llena ni en solo lectura y que tengas permiso de escritura.";

    private string BuildDiagnosticReport()
    {
        var text = new StringBuilder();
        void Line(string label, object? value) => text.AppendLine($"{label,-26}{value}");

        text.AppendLine("================ INFORME DE XoPy ================");
        Line("Fecha", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        Line("Versión de XoPy", typeof(MainForm).Assembly.GetName().Version?.ToString() ?? "?");
        Line("Programa", Application.ExecutablePath);
        Line("Windows", Environment.OSVersion.VersionString);
        Line("64 bits", Environment.Is64BitOperatingSystem);
        Line("Equipo / usuario", Environment.MachineName + " / " + Environment.UserName);
        Line("Procesadores", Environment.ProcessorCount);
        Line("Idioma", System.Globalization.CultureInfo.CurrentUICulture.Name);
        Line("Administrador", IsRunningAsAdmin());
        text.AppendLine();

        text.AppendLine("---------------- AJUSTES ----------------");
        Line("Motor", _settings.Engine);
        Line("Verificación", _settings.Verify);
        Line("Varios archivos a la vez", _settings.MultiThreadAuto ? "automático" : _settings.MultiThreadCopy ? "sí" : "no");
        Line("Cuántos a la vez", _settings.Parallelism);
        Line("Búfer (KiB)", _settings.BufferKiB);
        Line("Reintentos", _settings.RetryCount);
        Line("Si el archivo existe", _settings.Conflict);
        Line("Si hay un error", _settings.OnError);
        Line("Vista reducida", _settings.CompactView);
        Line("Sustituye al copiador", _settings.ReplaceWindowsCopier);
        Line("Cerrar al terminar", _settings.CloseWhenDone);
        Line("Minimizar a la bandeja", _settings.MinimizeToTray);
        text.AppendLine();

        text.AppendLine("---------------- PERMISOS DE ESCRITURA ----------------");
        Line("Acceso controlado", CopyEngine.ControlledFolderAccessEnabled() ? "ACTIVADO (protección contra ransomware)" : "apagado");
        foreach (var special in new[]
                 {
                     Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments,
                     Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.UserProfile
                 })
        {
            try
            {
                var path = Environment.GetFolderPath(special);
                text.AppendLine($"  {(CopyEngine.CanWriteInFolder(path) ? "escribe  " : "DENEGADO ")}{path}");
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        try
        {
            var current = _destination?.Text?.Trim() ?? string.Empty;
            if (current.Length > 0)
                text.AppendLine($"  {(CopyEngine.CanWriteInFolder(current) ? "escribe  " : "DENEGADO ")}{current}  (destino actual)");
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        text.AppendLine();

        text.AppendLine("---------------- DISCOS ----------------");
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady) { text.AppendLine($"{drive.Name}  (no disponible)"); continue; }
                text.AppendLine($"{drive.Name}  {drive.DriveType}  {drive.DriveFormat}  " +
                                $"libre {Format.Bytes(drive.AvailableFreeSpace)} de {Format.Bytes(drive.TotalSize)}");
            }
        }
        catch (Exception ex) { text.AppendLine("(no se pudieron leer los discos: " + ex.Message + ")"); }
        text.AppendLine();

        text.AppendLine("---------------- LISTA ACTUAL ----------------");
        Line("Elementos", _items.Count);
        Line("Destino", _destination?.Text ?? "—");
        var failed = _items.Where(item => item.State == ItemState.Failed).ToList();
        Line("Con error", failed.Count);
        foreach (var item in failed.Take(200))
            text.AppendLine($"  ERROR  {item.SourcePath}  ->  {item.DestinationPath}  :  {item.Error}");
        if (failed.Count > 200) text.AppendLine($"  (… y {failed.Count - 200} más)");
        text.AppendLine();

        text.AppendLine("---------------- ÚLTIMAS TRANSFERENCIAS ----------------");
        if (_history.Count == 0) text.AppendLine("(todavía no hay transferencias)");
        foreach (var entry in _history.Take(60)) text.AppendLine(entry.Summary);
        text.AppendLine();

        text.AppendLine("---------------- REGISTRO TÉCNICO ----------------");
        text.AppendLine(ReadLogTail());
        return text.ToString();
    }

    private static bool IsRunningAsAdmin()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private void OpenLogFile()
    {
        FileLog.Flush();
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XoPy", "transfer.log");
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, string.Empty);
            }
            ProcesoSeguro.Lanzar(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError("No se pudo abrir el registro: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- pestañas

    // Las dos fuentes de las pestañas se crean UNA vez: antes se creaba una por pestaña en
    // cada cambio y no se liberaba ninguna (el mismo agotamiento de recursos de GDI que ya
    // se corrigió en el panel de trabajos).
    private Font? _tabFontActive;
    private Font? _tabFontIdle;

    private void SelectTab(int index)
    {
        if (_pages.Length == 0) return;
        _tabIndex = Math.Clamp(index, 0, _pages.Length - 1);
        for (var i = 0; i < _pages.Length; i++) _pages[i].Visible = i == _tabIndex;

        _tabFontActive ??= new Font("Segoe UI", 9f, FontStyle.Bold);
        _tabFontIdle ??= new Font("Segoe UI", 9f, FontStyle.Regular);
        var buttons = new[] { _tabFiles, _tabTarget, _tabOptions, _tabStatus, _tabLog };
        for (var i = 0; i < buttons.Length; i++)
        {
            var active = i == _tabIndex;
            buttons[i].ForeColor = active ? _palette.Text : _palette.Muted;
            buttons[i].BackColor = active ? _palette.Surface : _palette.Canvas;
            buttons[i].Font = active ? _tabFontActive : _tabFontIdle;
        }
        _tabFiles.Parent?.Invalidate();
        if (IsHandleCreated) BeginInvoke(new Action(ApplyDarkScrollbars));

        if (_tabIndex == 1) UpdateTargetTab();
        if (_tabIndex == 3) UpdateFooter();
        if (_tabIndex == 4) RefreshLog();
    }

    // ---------------------------------------------------------------- hashes y columnas

    private bool _updatingColumns;
    private bool _hadHorizontalBar;
    private bool _hadVerticalBar;
    private bool _anchoAutomatico;
    private bool _columnUpdatePending;
    private readonly System.Windows.Forms.Timer _resizeDebounce = new() { Interval = 90 };
    private Size _lastSizedClient = Size.Empty;

    /// <summary>
    /// Recalcula columnas y alto de la lista. Se agrupa con un temporizador corto porque
    /// Windows lanza OnResize por CADA píxel mientras se arrastra el borde y recalcular las
    /// siete columnas en cada uno bloqueaba la ventana («a veces se vuelve loco»). Ahora se
    /// recalcula una sola vez, 90 ms después de la última variación de tamaño.
    /// </summary>
    private void ScheduleColumnUpdate()
    {
        if (!IsHandleCreated || IsDisposed) return;
        // El primer tamaño (al mostrarse la ventana) se aplica YA: si esperase al
        // temporizador, las columnas se verían con el ancho de la ventana anterior.
        if (_lastSizedClient.IsEmpty && _list is not null && _list.ClientSize.Width > 0)
        {
            ResizeDebounceTick(this, EventArgs.Empty);
            return;
        }
        _resizeDebounce.Stop();
        _resizeDebounce.Tick -= ResizeDebounceTick;
        _resizeDebounce.Tick += ResizeDebounceTick;
        _resizeDebounce.Start();
    }

    /// <summary>Estado de la lista en el último reparto: tamaño y si estaba vacía.</summary>
    private bool _lastSizedEmpty = true;

    private void ResizeDebounceTick(object? sender, EventArgs e)
    {
        _resizeDebounce.Stop();
        if (IsDisposed || _list is null) return;
        // Primero el reparto de franjas de la ventana (barra, cabecera, pestañas, lista y
        // pie) y después el de columnas: si no, las columnas se calculan con el alto viejo.
        LayoutRootRows();
        if (_columnUpdatePending) return;
        // NADA CAMBIÓ = NO SE TOCA NADA. Este era el parpadeo de «Mostrar lista»: repartir
        // columnas movía anchos, mover anchos pedía otro reparto y la lista se quedaba
        // repintándose sola varias veces por segundo. Ahora solo se recalcula cuando el
        // hueco de la lista cambia de tamaño o pasa de vacía a con filas (y al revés).
        var empty = _list.Items.Count == 0;
        if (_list.ClientSize == _lastSizedClient && empty == _lastSizedEmpty) return;
        _lastSizedClient = _list.ClientSize;
        _lastSizedEmpty = empty;
        _columnUpdatePending = true;
        BeginInvoke(new Action(() =>
        {
            _columnUpdatePending = false;
            if (IsDisposed) return;
            UpdateHashColumns();
            // La lista también recupera SU alto aquí: al pasar de vacía a con filas había que
            // repartir columnas otra vez (ResizeColumns devuelve la fila a Percent), y antes
            // solo se hacía al redimensionar la ventana. Sin esto la lista se quedaba con la
            // altura de la cabecera y las filas no se veían.
            ResizeColumns();
        }));
    }

    private void UpdateHashColumns()
    {
        if (_list is null || _list.Columns.Count < 7 || _updatingColumns) return;
        _updatingColumns = true;
        try
        {
            UpdateHashColumnsCore();
        }
        finally
        {
            _updatingColumns = false;
        }
        ResizeColumns();
    }

    /// <summary>
    /// COLUMNAS A MEDIDA. XoPy reparte los anchos solo mientras el usuario no los toque:
    /// en cuanto arrastra el borde de una columna, ese ancho queda fijado (se guarda en los
    /// ajustes) y ni el reparto automático ni redimensionar la ventana se lo vuelven a
    /// cambiar. Antes cada reparto pisaba el arrastre y parecía que no se podían mover.
    /// Un ancho 0 es «columna oculta» (los hashes) y eso sí manda siempre.
    /// </summary>
    private void SetWidth(ColumnHeader column, int width)
    {
        if (width > 0 && ManualWidth(column.Index) is { } manual) width = manual;
        if (column.Width == width) return;
        _anchoAutomatico = true;
        try { column.Width = width; }
        finally { _anchoAutomatico = false; }
    }

    /// <summary>Ancho que el usuario fijó a mano para esa columna, o null si no tocó nada.</summary>
    private int? ManualWidth(int index)
    {
        var widths = _settings.ColumnWidths;
        if (widths is null || index < 0 || index >= widths.Count) return null;
        return widths[index] > 0 ? widths[index] : null;
    }

    /// <summary>Anchos actuales de las 7 columnas (0 = oculta), para el reparto de 3.2.4.</summary>
    private List<int> ColumnWidthsActuales()
    {
        var anchos = new List<int>(7);
        for (var index = 0; index < 7; index++)
            anchos.Add(_list is not null && _list.Columns.Count > index ? _list.Columns[index].Width : 0);
        return anchos;
    }

    /// <summary>¿Queda alguna columna con ancho puesto a mano?</summary>
    private bool HasManualWidths()
        => _settings.ColumnWidths is { } widths && widths.Any(width => width > 0);

    /// <summary>
    /// El usuario acaba de soltar el borde de una columna: se guarda ese ancho y no se
    /// vuelve a repartir nada en ese momento (repartir aquí era justo lo que deshacía el
    /// arrastre). La columna del nombre se recalcula sola en el próximo cambio de tamaño.
    /// </summary>
    private void ColumnWidthDragged(int index)
    {
        if (_list is null || _updatingColumns || _anchoAutomatico) return;
        if (index < 0 || index >= _list.Columns.Count) return;
        var width = _list.Columns[index].Width;
        // Las columnas de hash ocultas tienen ancho 0: eso no es un arrastre del usuario.
        if (width <= 0) return;
        var widths = _settings.ColumnWidths ??= new List<int>();
        while (widths.Count < 7) widths.Add(0);
        if (widths[index] == width) return;
        widths[index] = width;
        // ColumnWidthChanged salta UNA vez, al soltar el ratón: se puede guardar aquí mismo
        // sin castigar el disco, y así el ancho sigue puesto en el próximo arranque.
        try { SaveSettingsFile(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        SetStatus($"Ancho de «{_list.Columns[index].Text}» fijado en {width} px. "
                  + "Para volver al reparto automático: menú de la lista → Restablecer anchos.");
        UpdateScrollCover();
        _headerTail?.Repaint();
        _list.Invalidate();
    }

    /// <summary>
    /// Devuelve las columnas al reparto automático de XoPy (menú de la cabecera y F8).
    /// </summary>
    private void ResetColumnWidths()
    {
        ForgetMeasuredWidths();
        _settings.ColumnWidths = new List<int> { 0, 0, 0, 0, 0, 0, 0 };
        SaveSettingsFile();
        _lastSizedClient = Size.Empty;
        UpdateHashColumns();
        SetStatus("Anchos de columna restablecidos: XoPy vuelve a repartirlos según la ventana.");
    }

    private void UpdateHashColumnsCore()
    {
        if (_list.Columns.Count < 7) return;
        var wideEnough = _list.ClientSize.Width >= 900;
        var show = wideEnough && _settings.ShowHashes && (_settings.VerifyAfterCopy || _lastOperation == OperationType.Test);
        // 0 = Nombre · 1 = Destino · 2 = Tamaño · 3 = Estado · 4 = Progreso · 5/6 = hashes
        // La subcarpeta es corta (normalmente «—»): el espacio que antes se llevaba repetir
        // la ruta de destino se lo queda la columna del nombre, donde está el árbol.
        // Con la ruta completa a la vista, el resto de columnas ceden ancho: lo que importa
        // es ver de dónde sale cada archivo, y la ruta es lo que más sitio necesita.
        var path = _settings.ShowFullPath;
        SetWidth(_list.Columns[1], path ? 100 : 150);
        SetWidth(_list.Columns[2], show ? 84 : path ? 88 : 92);
        SetWidth(_list.Columns[3], show ? 108 : path ? 112 : 128);
        SetWidth(_list.Columns[4], show ? 126 : path ? 150 : 190);
        SetWidth(_list.Columns[5], show ? 138 : 0);
        SetWidth(_list.Columns[6], show ? 138 : 0);
    }

    private void ToggleHashes()
    {
        _settings.ShowHashes = !_settings.ShowHashes;
        if (_optShowHashes is not null) _optShowHashes.Checked = _settings.ShowHashes;
        SaveSettingsFile();
        UpdateHashColumns();
        SetStatus(_settings.ShowHashes ? "Hashes visibles en la lista." : "Hashes ocultos.");
    }

    // ---------------------------------------------------------------- trabajos

    /// <summary>
    /// Panel «TRABAJOS»: una línea por lista de copia, con un distintivo que diferencia las
    /// ACTIVAS, las que están EN PAUSA, las que ESPERAN TURNO y las ANTIGUAS ya terminadas.
    /// Pulsando una línea se cambia a esa lista.
    /// </summary>
    private void UpdateJobs()
    {
        if (_jobsList is null) return;

        var entries = new List<JobLine>();
        foreach (var list in _lists)
        {
            var running = IsListRunning(list);
            // Una lista de relleno vacía no se enseña: nadie la ha pedido.
            if (list.Placeholder && list.Items.Count == 0 && !running) continue;
            var engine = EngineOf(list);
            var paused = running && engine.IsPaused;
            var stage = list.Stage(running, paused);
            // UNA SOLA PASADA. Esto se llama en cada repaso del reloj (tres por segundo) y
            // antes recorría los archivos de cada lista CUATRO veces —contar, contar
            // hechos, sumar bytes y, más abajo, reunir los orígenes—. Con 137.000 archivos
            // era medio millón de vueltas por segundo para enseñar dos cifras.
            var files = 0;
            var done = 0;
            long bytes = 0;
            // Carpeta de origen SIN tocar el disco: se decide por el tipo del elemento (carpeta o archivo).
            // Antes se llamaba a Directory.Exists por cada origen en cada repaso (3 veces por segundo):
            // en un disco lento, de red o con antivirus, eso congelaba la ventana.
            var sources = new List<string>();
            foreach (var item in list.Items)
            {
                if (item.ParentId is null && !string.IsNullOrWhiteSpace(item.SourcePath))
                    sources.Add(item.Kind == ItemKind.Folder ? item.SourcePath : Path.GetDirectoryName(item.SourcePath) ?? item.SourcePath);
                if (item.Kind == ItemKind.Folder) continue;
                files++;
                if (item.State is ItemState.Completed or ItemState.Skipped) done++;
                bytes += Math.Max(0, item.SizeBytes);
            }

            // Porcentaje: el del motor mientras copia, y el de archivos terminados cuando no.
            var percent = running && engine.TotalBytes > 0
                ? Math.Clamp(engine.DoneBytes * 100d / engine.TotalBytes, 0, 100)
                : files > 0 ? Math.Clamp(done * 100d / files, 0, 100) : 0;

            // De dónde sale: la carpeta común si todo viene del mismo sitio.
            string source;
            if (sources.Count == 0) source = "Sin archivos añadidos";
            else if (sources.Count == 1)
                source = sources[0];
            else
            {
                var folders = sources.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                source = folders.Count == 1 ? folders[0] : $"{folders.Count} carpetas de origen";
            }

            var right1 = files == 0 ? "—" : files.ToString("N0") + (files == 1 ? " archivo" : " archivos");
            var right2 = bytes > 0 ? Format.Bytes(bytes) : "—";
            // Mientras copia, la segunda cifra es la velocidad y el tiempo que queda: es lo
            // que se quiere saber de un vistazo cuando hay varias copias en marcha.
            if (running && !paused)
            {
                var remaining = engine.Remaining;
                right2 = Format.Speed(engine.SpeedBytesPerSecond)
                         + (remaining > TimeSpan.Zero ? "  ·  " + Format.Duration(remaining) : string.Empty);
            }

            entries.Add(new JobLine(list, list.DisplayName, source,
                string.IsNullOrWhiteSpace(list.Destination) ? "Sin destino" : list.Destination,
                right1, right2, percent, stage, running, paused));
        }
        // Sin listas, el panel queda vacío: nada de una «lista en espera» que nadie ha creado.

        var signature = string.Join("\n", entries.Select(entry =>
                $"{entry.Title}|{entry.Source}|{entry.Destination}|{entry.Right1}|{entry.Right2}|{entry.Percent:0.0}|{entry.Stage}"))
            + "|" + (_activeList?.Id.ToString() ?? string.Empty);
        if (string.Equals(signature, _jobsSignature, StringComparison.Ordinal)) return;
        _jobsSignature = signature;

        // Mientras se copia, el panel se rehace cada poco: hay que devolver la selección a
        // su sitio o la tarjeta marcada «salta» sola. Y se respetan TODAS las marcadas,
        // no solo la primera: cerrar varias listas de golpe se hace marcándolas.
        var selectedLists = SelectedJobLists();
        if (selectedLists.Count == 0 && _activeList is not null) selectedLists.Add(_activeList);

        // ═══ NI UN PARPADEO DE MÁS ═══
        // Si las listas son LAS MISMAS y en el mismo orden (lo normal: solo cambian el
        // porcentaje y la velocidad), las tarjetas se sustituyen una a una y Windows solo
        // repinta las que cambian. Vaciar el panel y volver a llenarlo en cada repaso
        // —que es lo que se hacía— daba un fogonazo en la columna varias veces por
        // segundo y, al cambiar de lista, el salto que señala el usuario.
        var mismasListas = _jobsList.Items.Count == entries.Count;
        if (mismasListas)
        {
            for (var index = 0; index < entries.Count; index++)
            {
                if (_jobsList.Items[index] is JobLine previous
                    && ReferenceEquals(previous.List, entries[index].List)) continue;
                mismasListas = false;
                break;
            }
        }

        _jobsList.BeginUpdate();
        try
        {
            if (mismasListas)
            {
                // Solo se reemplaza la tarjeta que ha cambiado: asignar un elemento repinta su fila,
                // y reasignarlas todas en cada cambio (tres veces por segundo) era el parpadeo.
                for (var index = 0; index < entries.Count; index++)
                {
                    if (_jobsList.Items[index] is JobLine previous && previous.SameLook(entries[index])) continue;
                    _jobsList.Items[index] = entries[index];
                }
            }
            else
            {
                _jobsList.Items.Clear();
                foreach (var entry in entries) _jobsList.Items.Add(entry);
            }

            // La selección se rehace por LISTA, no por posición: si una lista se cierra o
            // se archiva, las demás siguen marcadas donde estaban.
            for (var index = 0; index < entries.Count; index++)
            {
                var wanted = entries[index].List is not null && selectedLists.Contains(entries[index].List!);
                if (_jobsList.GetSelected(index) != wanted) _jobsList.SetSelected(index, wanted);
            }
        }
        finally
        {
            _jobsList.EndUpdate();
        }
    }

    /// <summary>
    /// Una tarjeta del panel de trabajos: nombre de la lista, estado, barra de avance, de
    /// dónde sale y a dónde va, con las cifras a la derecha. Es la forma de FlashCopy Pro,
    /// que es la que el usuario quiere: de un vistazo se ve qué hace cada copia.
    /// </summary>
    private sealed class JobLine
    {
        public JobLine(TransferList? list, string title, string source, string destination,
            string right1, string right2, double percent, ListStage stage, bool running, bool paused)
        {
            List = list;
            Title = title;
            Source = source;
            Destination = destination;
            Right1 = right1;
            Right2 = right2;
            Percent = percent;
            Stage = stage;
            Running = running;
            Paused = paused;
        }

        public TransferList? List { get; }
        public string Title { get; }
        public string Source { get; }
        public string Destination { get; }
        public string Right1 { get; }
        public string Right2 { get; }
        public double Percent { get; }
        public ListStage Stage { get; }
        public bool Running { get; }
        public bool Paused { get; }

        /// <summary>Si la tarjeta se pinta igual que la otra (para no repintar las que no cambian).</summary>
        public bool SameLook(JobLine other) =>
            ReferenceEquals(List, other.List) && Title == other.Title && Source == other.Source
            && Destination == other.Destination && Right1 == other.Right1 && Right2 == other.Right2
            && Math.Abs(Percent - other.Percent) < 0.05 && Stage == other.Stage
            && Running == other.Running && Paused == other.Paused;

        public override string ToString() => Title;
    }

    /// <summary>Color con el que se pinta cada estado en el panel de trabajos.</summary>
    private Color StageColor(ListStage stage) => stage switch
    {
        ListStage.Activa => _palette.Accent,
        ListStage.Pausada => _palette.Warning,
        ListStage.AMedias => _palette.Warning,
        ListStage.EnEspera => _palette.Muted,
        ListStage.Detenida => _palette.Muted,
        ListStage.Terminada => _palette.Success,
        ListStage.ConErrores => _palette.Danger,
        _ => _palette.Text
    };

    private string _jobsSignature = string.Empty;

    /// <summary>
    /// Elementos cuya línea de puntos va resaltada: el archivo marcado y TODAS sus carpetas
    /// hasta la raíz. Es lo que permite seguir con la vista de dónde sale un archivo cuando
    /// la lista se ha reordenado a mano.
    /// </summary>
    private readonly HashSet<Guid> _highlightChain = new();

    private void UpdateHighlightChain()
    {
        var before = _highlightChain.Count;
        var hadRoute = false;
        foreach (var entry in _plan)
        {
            if (entry.RouteMask != 0 || entry.OnRoute || entry.SameBlock) hadRoute = true;
            entry.RouteMask = 0;
            entry.RouteStart = 0;
            entry.RouteEnd = 0;
            entry.OnRoute = false;
            entry.SameBlock = false;
        }
        _highlightChain.Clear();

        // SOLO CON UNA FILA MARCADA. Resaltar la rama sirve para contestar a «¿de dónde
        // sale este archivo?»; con media lista seleccionada no contesta nada. Con cero o
        // con varias filas marcadas, no se resalta ninguna rama.
        if (_list is null || _list.SelectedIndices.Count != 1)
        {
            if (before > 0 || hadRoute) _list?.Invalidate();
            return;
        }
        var marcada = SelectedRows();
        if (marcada.Count != 1 || !_planOf.TryGetValue(marcada[0], out var target) || target.Index < 0)
        {
            if (before > 0 || hadRoute) _list.Invalidate();
            return;
        }

        // LA RUTA, EN ESCALERA. Se sube desde la fila marcada por las cabeceras que la
        // contienen y cada nivel pinta su línea vertical SOLO hasta la fila de su hijo,
        // donde está el codo. Antes todos los niveles bajaban hasta el archivo y quedaban
        // tres o cuatro rayas azules en paralelo a la izquierda: el usuario pidió quitar
        // esas y dejar únicamente el trazo que va siguiendo la ruta.
        _highlightChain.Add(target.Item.Id);
        target.OnRoute = true;

        var child = target;
        var owner = target.Owner;
        var guard = 0;
        while (owner is not null && guard++ < 64 && owner.Index >= 0 && owner.Index <= child.Index)
        {
            _highlightChain.Add(owner.Item.Id);
            owner.OnRoute = true;
            var bit = 1 << Math.Clamp(owner.Depth + 1, 0, 30);
            for (var index = owner.Index; index <= child.Index && index < _plan.Count; index++)
                _plan[index].RouteMask |= bit;
            // En la cabecera la línea arranca en la mitad de la fila (justo debajo de su
            // nombre), no desde arriba; y muere en la mitad de la fila del hijo, que es
            // donde el codo se mete hacia dentro.
            owner.RouteStart |= bit;
            if (child.Index >= 0 && child.Index < _plan.Count) _plan[child.Index].RouteEnd |= bit;
            child = owner;
            owner = owner.Owner;
        }

        // Si la fila elegida pertenece a una «(continuación)», también se ilumina el
        // primer tramo de cada carpeta de su ruta. Así se puede seguir la cadena hasta la
        // carpeta inicial aunque el archivo esté varias filas más abajo.
        foreach (var routeFolder in _plan.Where(row => row.Header && row.OnRoute)
                     .Select(row => row.Item.Id).Distinct().ToList())
        {
            var initial = _plan.FirstOrDefault(row => row.Header && row.Item.Id == routeFolder && !row.Continuation);
            if (initial is null) continue;
            initial.OnRoute = true;
            _highlightChain.Add(initial.Item.Id);
        }
        if (target.Header)
        {
            var initial = _plan.FirstOrDefault(row => row.Header && row.Item.Id == target.Item.Id && !row.Continuation);
            if (initial is not null)
            {
                initial.OnRoute = true;
                _highlightChain.Add(initial.Item.Id);
            }
        }

        // Si lo marcado es una CARPETA, su propio tronco baja por todo su tramo: así se
        // ve de un vistazo hasta dónde llega ese bloque.
        if (target.Header && target.Expanded)
        {
            var bit = 1 << Math.Clamp(target.Depth + 1, 0, 30);
            var last = target.Index;
            for (var index = target.Index + 1; index < _plan.Count; index++)
            {
                if (_plan[index].Depth <= target.Depth) break;
                last = index;
            }
            for (var index = target.Index; index <= last; index++) _plan[index].RouteMask |= bit;
            target.RouteStart |= bit;
            if (last >= 0 && last < _plan.Count) _plan[last].RouteEnd |= bit;
        }

        // ═══ LOS TRAMOS HERMANOS TAMBIÉN SE SEÑALAN ═══
        // Una carpeta reordenada a mano sale partida en varios tramos («Carpeta» y
        // «Carpeta (continuación)»). Si la fila marcada ES una continuación, o TIENE
        // continuaciones más abajo, esos otros tramos se señalan también —más flojito que
        // la ruta— para ver de un golpe que es la misma carpeta repartida. Vale tanto si
        // se marca la cabecera como si se marca un archivo de dentro: lo que se señala
        // son los otros tramos de sus carpetas.
        var deLaRuta = _plan.Where(row => row.Header && row.OnRoute).Select(row => row.Item.Id).ToHashSet();
        if (target.Header) deLaRuta.Add(target.Item.Id);
        if (deLaRuta.Count > 0)
        {
            foreach (var row in _plan)
            {
                if (!row.Header || row.OnRoute) continue;
                if (!deLaRuta.Contains(row.Item.Id)) continue;
                row.SameBlock = true;
                // Y lo que cuelga de ese tramo se marca igual, para que el bloque entero
                // se distinga: si no, se veía la cabecera señalada y sus archivos no.
                for (var index = row.Index + 1; index < _plan.Count; index++)
                {
                    if (_plan[index].Depth <= row.Depth) break;
                    if (_plan[index].OnRoute) continue;
                    _plan[index].SameBlock = true;
                }
            }
        }

        _list.Invalidate();
    }

    /// <summary>Cuántas filas se han señalado como «otro tramo de lo mismo» (autopruebas).</summary>
    private int SameBlockRowCount() => _plan.Count(row => row.SameBlock);

    /// <summary>Cuántas cabeceras de tramo hermano hay señaladas (autopruebas).</summary>
    private int SameBlockHeaderCount() => _plan.Count(row => row.SameBlock && row.Header);

    /// <summary>Cuántas filas forman la ruta marcada (para las autopruebas).</summary>
    private int RouteRowCount() => _plan.Count(row => row.OnRoute);

    /// <summary>Cuántas filas hay ahora mismo en la lista (para las autopruebas).</summary>
    private int RouteRowTotal() => _plan.Count;

    /// <summary>En qué fila está ese elemento (la primera suya), o -1.</summary>
    private int RouteRowAt(Guid id) => _plan.FindIndex(row => row.Item.Id == id && !row.Header);

    /// <summary>La fila de la cabecera que contiene a esa fila, o -1.</summary>
    private int RouteOwnerRow(int row)
        => row >= 0 && row < _plan.Count && _plan[row].Owner is { } owner ? owner.Index : -1;

    private int RouteDepthAt(int row) => row >= 0 && row < _plan.Count ? _plan[row].Depth : 0;

    /// <summary>¿La línea vertical de ese nivel va marcada en esa fila?</summary>
    private bool RouteLevelMarked(int row, int level)
        => row >= 0 && row < _plan.Count
           && (_plan[row].RouteMask & (1 << Math.Clamp(level, 0, 30))) != 0;

    /// <summary>¿En cuántos tramos está partida esa carpeta ahora mismo? (autopruebas)</summary>
    private int BlockCount(Guid folderId) => _plan.Count(row => row.Header && row.Item.Id == folderId);

    /// <summary>El tramo número <paramref name="ordinal"/> de esa carpeta (0 = el primero).</summary>
    private RowPlan? BlockAt(Guid folderId, int ordinal)
        => _plan.Where(row => row.Header && row.Item.Id == folderId).Skip(ordinal).FirstOrDefault();

    /// <summary>Los archivos que hay dentro de ese tramo, por nombre (autopruebas).</summary>
    private List<string> BlockFiles(Guid folderId, int ordinal)
    {
        var result = new List<string>();
        var header = BlockAt(folderId, ordinal);
        if (header is null || header.Index < 0) return result;
        for (var index = header.Index + 1; index < _plan.Count; index++)
        {
            if (_plan[index].Depth <= header.Depth) break;
            if (!_plan[index].Header) result.Add(_plan[index].Item.Name);
        }
        return result;
    }

    /// <summary>
    /// Vuelve a calcular el resaltado de la ruta después de rehacer las filas. HACE FALTA:
    /// el resaltado se apoya en la POSICIÓN de cada fila, y al reconstruir la lista (mover
    /// un archivo, plegar una carpeta, terminar una copia…) todas las posiciones cambian.
    /// Sin esto, el trazo azul se quedaba pintado por filas que ya no eran de la rama y la
    /// ruta del archivo marcado aparecía partida o directamente en el sitio equivocado.
    /// </summary>
    private void RefreshHighlightAfterRebuild()
    {
        if (_list is null || _list.IsDisposed) return;
        try { UpdateHighlightChain(); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    // ---------------------------------------------------------------- dibujado de la lista

    private void ListDrawColumnHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using var background = new SolidBrush(_palette.SurfaceAlt);
        e.Graphics.FillRectangle(background, e.Bounds);
        using var line = new Pen(_palette.Border);
        e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        var headerText = e.Header?.Text ?? string.Empty;
        // Flechita en la columna por la que está ordenada la lista: así se ve de un vistazo
        // qué manda el orden y hacia dónde, igual que en el Explorador de Windows.
        var sorted = e.ColumnIndex == SortedColumn();
        if (sorted) headerText += _lastSortInverted ? "  \u25BC" : "  \u25B2";
        var alignment = e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left;
        TextRenderer.DrawText(e.Graphics, headerText, _headerFont,
            Rectangle.Inflate(e.Bounds, -10, 0), sorted ? _palette.Text : _palette.Muted,
            alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>Mezcla dos colores: 0 = todo <paramref name="a"/>, 1 = todo <paramref name="b"/>.</summary>
    private static Color Blend(Color a, Color b, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(
            (int)Math.Round(a.R + (b.R - a.R) * amount),
            (int)Math.Round(a.G + (b.G - a.G) * amount),
            (int)Math.Round(a.B + (b.B - a.B) * amount));
    }

    private void ListDrawSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Item is null) return;
        var selected = IsRowSelected(e.Item);
        // RUTA COMPLETA DEL ARCHIVO MARCADO. Las carpetas de las que cuelga el archivo
        // seleccionado se pintan con un fondo a medio camino entre la fila normal y la fila
        // marcada, y con su propia banda (más estrecha) a la izquierda. Así la vista sube
        // sola desde el archivo hasta la raíz, que es lo que pedía el usuario.
        var plan = _planOf.TryGetValue(e.Item, out var found) ? found : null;
        var onChain = !selected && plan is { OnRoute: true };
        // OTRO TRAMO DE LA MISMA CARPETA (la continuación de la fila marcada, o aquella de
        // la que esta es continuación): se señala con el mismo color, pero más flojo.
        var sameBlock = !selected && !onChain && plan is { SameBlock: true };
        var stripes = e.ItemIndex % 2 == 0 ? _palette.Surface : _palette.SurfaceAlt;
        var background = selected
            ? _palette.Selection
            : onChain ? Blend(stripes, _palette.Selection, 0.45)
            : sameBlock ? Blend(stripes, _palette.Selection, 0.20)
            : stripes;
        using (var brush = new SolidBrush(background))
            e.Graphics.FillRectangle(brush, e.Bounds);
        // La fila marcada lleva además una banda de acento a la izquierda del todo: con la
        // lista llena, el cambio de fondo solo no se distinguía bien.
        if (e.ColumnIndex == 0 && (selected || onChain || sameBlock))
        {
            using var stripe = new SolidBrush(selected
                ? _palette.Accent
                : onChain ? Blend(_palette.Accent, stripes, 0.45)
                : Blend(_palette.Accent, stripes, 0.72));
            e.Graphics.FillRectangle(stripe, e.Bounds.Left, e.Bounds.Top, selected ? 3 : 2, e.Bounds.Height);
        }

        if (e.Item.Tag is not TransferItem item) return;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        var top = e.Bounds.Y;
        var height = e.Bounds.Height;

        switch (e.ColumnIndex)
        {
            case 0:
            {
                // ÁRBOL: carpeta → subcarpeta → archivo. Cada nivel se sangra 18 px y las
                // carpetas llevan su flecha para plegarse. Así se ve de un vistazo a qué
                // carpeta pertenece cada archivo, sin repetir la ruta completa en cada fila.
                var depth = plan?.Depth ?? item.Depth;
                var indent = Math.Clamp(depth, 0, 12) * 18;
                var x = e.Bounds.Left + 8 + indent;

                // LÍNEAS DE PUNTOS QUE LLEVAN A LA RAÍZ. Cada nivel de carpeta deja su línea
                // vertical discontinua, y del último nivel sale un codo hasta el icono del
                // archivo: se sigue con el dedo de dónde cuelga cada fila aunque la lista
                // esté reordenada a mano. Cuando la fila seleccionada pertenece a esa rama,
                // TODA la línea se pinta en el color de acento (lo que pidió el usuario:
                // ver de un vistazo la ruta completa del archivo marcado).
                {
                    using var plain = new Pen(_palette.Border) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
                    // LA RUTA MARCADA SE PINTA CONTINUA Y MÁS GRUESA. Con la misma línea de
                    // puntos que las demás, el resaltado apenas se notaba entre tantas filas:
                    // ahora el trazo de la rama del archivo seleccionado es una línea sólida
                    // de 2 px en azul, y sobre la propia fila marcada en azul claro para que
                    // no se pierda contra el fondo de la selección.
                    using var marked = new Pen(selected ? Blend(_palette.Accent, Color.White, 0.65)
                        : _palette.Accent, 2f)
                    { DashStyle = System.Drawing.Drawing2D.DashStyle.Solid };

                    // CADA NIVEL ELIGE SU PLUMA POR SEPARADO. La ruta del archivo marcado se
                    // apunta fila a fila (RouteMask), así que la línea vertical que une la
                    // carpeta con su archivo va en azul TAMBIÉN en las filas de en medio
                    // —que es justo lo que faltaba—, pero esas filas no se iluminan ni se
                    // les pinta el codo: por ellas solo pasa el trazo.
                    var mask = plan?.RouteMask ?? 0;
                    var endMask = plan?.RouteEnd ?? 0;
                    bool Marked(int level) => (mask & (1 << Math.Clamp(level, 0, 30))) != 0;
                    bool EndsHere(int level) => (endMask & (1 << Math.Clamp(level, 0, 30))) != 0;
                    Pen GuideFor(int level) => Marked(level) ? marked : plain;

                    for (var level = 1; level <= depth; level++)
                    {
                        var gx = e.Bounds.Left + 8 + (level - 1) * 18 + 8;
                        if (Marked(level) && EndsHere(level))
                        {
                            // Aquí se acaba la ruta de este nivel: el azul llega hasta el
                            // codo y de ahí para abajo vuelve la línea gris de siempre (si
                            // es que la carpeta sigue teniendo más cosas debajo).
                            e.Graphics.DrawLine(marked, gx, top, gx, top + height / 2);
                            e.Graphics.DrawLine(plain, gx, top + height / 2, gx, top + height);
                        }
                        else e.Graphics.DrawLine(GuideFor(level), gx, top, gx, top + height);
                    }
                    if (depth > 0)
                    {
                        // Codo: del último nivel al icono de esta fila. Va en azul SOLO si la
                        // fila es de la ruta; en las de paso, el codo se queda gris.
                        var elbowX = e.Bounds.Left + 8 + (depth - 1) * 18 + 8;
                        var middle = top + height / 2;
                        var mine = plan is { OnRoute: true } ? marked : plain;
                        e.Graphics.DrawLine(mine, elbowX, middle, elbowX + 12, middle);
                    }

                    // LA LÍNEA NO SE CORTA EN LA CARPETA. Una carpeta con contenido abre su
                    // propio nivel: desde la mitad de su fila baja el tramo que enlaza con
                    // sus archivos. Sin esto, la línea de puntos empezaba por debajo de la
                    // carpeta y la ruta del archivo marcado quedaba partida justo donde
                    // hacía falta seguirla.
                    if (plan is { Header: true, Expanded: true })
                    {
                        var ownX = e.Bounds.Left + 8 + depth * 18 + 8;
                        e.Graphics.DrawLine(GuideFor(depth + 1), ownX, top + height / 2, ownX, top + height);
                    }
                }

                var hasChildren = plan?.Header ?? (item.Kind == ItemKind.Folder && ChildCount(item) > 0);
                if (hasChildren)
                {
                    // La flechita dice cómo está ESTE tramo, no la carpeta entera: un
                    // bloque puede estar abierto y el de «(continuación)» cerrado.
                    TextRenderer.DrawText(e.Graphics, (plan?.Expanded ?? item.IsExpanded) ? Icons.ChevronDown : Icons.ChevronRight,
                        _chevronFont, new Rectangle(x, top, 14, height), _palette.Muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                x += 16;

                var glyph = item.Kind is ItemKind.Folder or ItemKind.DirectoryEntry ? Icons.Folder : Icons.File;
                var glyphColor = item.Kind is ItemKind.Folder or ItemKind.DirectoryEntry
                    ? _palette.Warning
                    : (item.State == ItemState.Failed ? _palette.Danger : _palette.Muted);
                TextRenderer.DrawText(e.Graphics, glyph, _glyphFont,
                    new Rectangle(x, top, 18, height), glyphColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                x += 22;

                var nameColor = item.State switch
                {
                    ItemState.Failed => _palette.Danger,
                    ItemState.Completed => _palette.Success,
                    ItemState.Skipped => _palette.Muted,
                    _ => _palette.Text
                };
                if (item.Kind == ItemKind.DirectoryEntry) nameColor = _palette.Muted;
                var nameFont = item.Kind == ItemKind.Folder ? _headerFont : _list.Font;
                var baseName = item.Kind == ItemKind.DirectoryEntry ? e.Item.Text + "  (carpeta vacía)" : e.Item.Text;

                // RUTA COMPLETA de cada elemento de primer nivel, como en FlashCopyPro: la
                // fila dice «C:\Users\...\Fotos\» delante del nombre. Los elementos de dentro
                // de una carpeta no la repiten: su sitio en el árbol ya lo cuenta.
                // Cuando no cabe entera, lo que se recorta es la RUTA (con «…» en medio), no
                // el nombre: antes la ruta simplemente desaparecía si faltaban 60 px.
                var cell = Math.Max(0, e.Bounds.Right - x - 8);
                if (item.ParentId is null && _settings.ShowFullPath)
                {
                    var folderPath = string.Empty;
                    try
                    {
                        var full = Path.GetFullPath(item.SourcePath);
                        folderPath = Path.GetDirectoryName(full) ?? string.Empty;
                    }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                    if (folderPath.Length > 0)
                    {
                        if (!folderPath.EndsWith(Path.DirectorySeparatorChar)) folderPath += Path.DirectorySeparatorChar;
                        var folderWidth = TextRenderer.MeasureText(e.Graphics, folderPath, _list.Font, Size.Empty,
                            TextFormatFlags.NoPrefix).Width;
                        var nameWidth = TextRenderer.MeasureText(e.Graphics, baseName, nameFont, Size.Empty,
                            TextFormatFlags.NoPrefix).Width;

                        if (folderWidth + nameWidth + 6 <= cell)
                        {
                            // Caben los dos: la carpeta en gris y el nombre en su color.
                            TextRenderer.DrawText(e.Graphics, folderPath, _list.Font,
                                new Rectangle(x, top, folderWidth + 2, height), _palette.Muted, flags);
                            x += folderWidth + 2;
                        }
                        else
                        {
                            // NO caben: se pinta la ruta ENTERA en una sola pieza y Windows
                            // recorta por el medio («C:\Users\…\foto.jpg»), que es como lo
                            // hace FlashCopyPro. Así la ruta no desaparece por falta de sitio
                            // y el nombre del archivo, que va al final, siempre se lee.
                            TextRenderer.DrawText(e.Graphics, folderPath + baseName, nameFont,
                                new Rectangle(x, top, cell, height), nameColor,
                                TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                                | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);
                            break;
                        }
                    }
                }

                TextRenderer.DrawText(e.Graphics, baseName, nameFont,
                    new Rectangle(x, top, Math.Max(0, e.Bounds.Right - x - 8), height),
                    nameColor, flags);
                break;
            }
            case 1:
            {
                // DESTINO de este elemento (su carpeta propia o la de la lista), con puntos suspensivos
                // por la izquierda si es larga. La ruta completa sale en el globo de ayuda de la fila.
                var relative = DestinationText(item);
                var color = item.State == ItemState.Failed ? _palette.Danger
                    : string.IsNullOrEmpty(relative) ? _palette.Muted
                    : _palette.Text;
                TextRenderer.DrawText(e.Graphics, relative, _list.Font,
                    new Rectangle(e.Bounds.Left + 4, top, Math.Max(0, e.Bounds.Width - 10), height),
                    color, TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                           | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);
                break;
            }
            case 2:
                // EL TAMAÑO DE LAS CARPETAS, EN DORADO. Una carpeta no pesa: lo que se ve
                // ahí es la suma de todo lo que lleva dentro, y mezclarlo con el tamaño de
                // cada archivo en el mismo gris obligaba a leer la sangría para saber qué
                // era cada cifra.
                TextRenderer.DrawText(e.Graphics, item.SizeText, _list.Font,
                    new Rectangle(e.Bounds.Left, top, Math.Max(0, e.Bounds.Width - 12), height),
                    IsGroupRow(item) ? _palette.Folder : _palette.Muted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                break;
            case 3:
            {
                var color = GroupAwareColor(item);
                var glyph = item.State switch
                {
                    ItemState.Completed => Icons.Check,
                    ItemState.Failed => Icons.Warning,
                    ItemState.Skipped => Icons.Blocked,
                    ItemState.Cancelled => Icons.Stop,
                    ItemState.Pending or ItemState.Measuring => Icons.Clock,
                    _ => string.Empty
                };
                var x = e.Bounds.Left + 6;
                if (glyph.Length > 0)
                {
                    TextRenderer.DrawText(e.Graphics, glyph, _glyphFont,
                        new Rectangle(x, top, 16, height), color,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    x += 20;
                }
                var state = item.StateText;
                if (item.Kind == ItemKind.Folder && item.State is ItemState.Pending or ItemState.Measuring)
                {
                    var count = ChildCount(item);
                    if (count > 0) state += $" · {count}";
                }
                TextRenderer.DrawText(e.Graphics, state, _list.Font,
                    new Rectangle(x, top, Math.Max(0, e.Bounds.Right - x - 6), height), color,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                break;
            }
            case 4:
            {
                var percent = RowPercent(item);
                var text = $"{percent:0} %";
                // EL NÚMERO MANDA: se mide el ancho que necesita «100 %» con la fuente real y
                // ese hueco se le reserva entero. Con la caja fija de 54 px y la barra en
                // Ancho-68, al estrechar la columna el porcentaje salía cortado («10…»).
                var reserved = Math.Min(e.Bounds.Width - 18,
                    TextRenderer.MeasureText(e.Graphics, "100 %", _percentFont,
                        new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width + 8);
                reserved = Math.Max(reserved, 0);
                var barWidth = e.Bounds.Width - 12 - reserved - 6;
                var textLeft = e.Bounds.Left + 6;
                if (barWidth >= 12)
                {
                    var bar = new Rectangle(e.Bounds.Left + 6, top + (height - 10) / 2, barWidth, 10);
                    // La barra de una carpeta va en dorado: es el avance DEL CONJUNTO, no
                    // el de un archivo. Así se sigue de un vistazo por dónde va cada
                    // carpeta sin tener que sumar sus archivos con la vista.
                    Ui.DrawProgress(e.Graphics, bar, percent, _palette, GroupAwareColor(item));
                    textLeft = bar.Right + 6;
                }
                // Si la columna es tan estrecha que no caben barra y número, se queda el
                // número: es el dato, la barra es solo el adorno.
                TextRenderer.DrawText(e.Graphics, text, _percentFont,
                    new Rectangle(textLeft, top, Math.Max(0, e.Bounds.Right - textLeft - 6), height),
                    IsGroupRow(item) ? _palette.Folder : _palette.Muted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                break;
            }
            case 5:
                TextRenderer.DrawText(e.Graphics, item.HashSource ?? string.Empty, _monoFont,
                    Rectangle.Inflate(e.Bounds, -6, 0), _palette.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                break;
            case 6:
                TextRenderer.DrawText(e.Graphics, item.HashTarget ?? string.Empty, _monoFont,
                    Rectangle.Inflate(e.Bounds, -6, 0),
                    string.Equals(item.HashSource, item.HashTarget, StringComparison.OrdinalIgnoreCase) ? _palette.Success : _palette.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                break;
        }
    }

    /// <summary>
    /// ¿Esta fila es una CARPETA (o subcarpeta)? Lo que enseña no es un archivo sino el
    /// resumen de lo que lleva dentro, y por eso se pinta en dorado.
    /// </summary>
    private static bool IsGroupRow(TransferItem item) => item.Kind is ItemKind.Folder or ItemKind.DirectoryEntry;

    /// <summary>
    /// Color del estado y del progreso teniendo en cuenta si la fila es una carpeta. El
    /// rojo de los errores manda SIEMPRE: una carpeta con un fallo dentro tiene que
    /// seguir viéndose en rojo, el dorado es para lo demás.
    /// </summary>
    private Color GroupAwareColor(TransferItem item)
    {
        if (item.State is ItemState.Failed) return _palette.Danger;
        return IsGroupRow(item) ? _palette.Folder : StateColor(item);
    }

    private Color StateColor(TransferItem item) => item.State switch
    {
        ItemState.Completed => _palette.Success,
        ItemState.Failed => _palette.Danger,
        ItemState.Cancelled => _palette.Warning,
        ItemState.Skipped => _palette.Muted,
        ItemState.Running or ItemState.Verifying => _palette.Accent,
        ItemState.Measuring => _palette.Warning,
        _ => _palette.Muted
    };

    private static double RowPercent(TransferItem item)
    {
        if (item.State == ItemState.Completed) return 100;
        if (item.SizeBytes <= 0) return 0;
        return Math.Clamp(item.TransferredBytes * 100d / item.SizeBytes, 0, 100);
    }

    /// <summary>
    /// Coloca el panel que tapa la barra de desplazamiento vertical nativa de la lista, que
    /// en el tema oscuro se dibuja en blanco. Solo se muestra si la barra va a ser visible.
    /// </summary>
    private void UpdateScrollCover()
    {
        if (_scrollCover is null || _list is null || !_list.IsHandleCreated) return;
        var width = SystemInformation.VerticalScrollBarWidth;
        try
        {
            var origin = _list.PointToScreen(Point.Empty);
            var local = PointToClient(origin);
            // ResizeColumns deja libre el ancho de la barra vertical para que nunca aparezca
            // desplazamiento horizontal. Esa franja no pertenece a ninguna columna y el
            // ListView la pinta con el color del sistema: es el RECUADRO BLANCO de la esquina
            // de la cabecera. Se tapa siempre con el color del panel.
            // Con filas solo se cubre el alto de la cabecera (debajo está el fondo de la lista
            // y, si hace falta, la barra de verdad, que no se debe ocultar). Con la lista
            // vacía se cubre entera, porque el control sigue dibujando el canal del pulgar.
            // El ancho que se tapa es TODO lo que sobra a la derecha de la última columna,
            // no solo el de la barra: si la lista se ensancha de golpe (al plegar la columna
            // de listas, por ejemplo) ese hueco puede ser de cientos de píxeles y es justo
            // el cuadrado blanco que salía en la esquina de la cabecera.
            var columns = 0;
            for (var index = 0; index < _list.Columns.Count; index++) columns += _list.Columns[index].Width;
            var cover = Math.Max(width + 4, _list.ClientSize.Width - columns);
            var headerHeight = _list.Items.Count > 0
                ? Math.Max(1, _list.GetItemRect(0).Top)
                : _list.ClientSize.Height;
            var bounds = new Rectangle(local.X + _list.ClientSize.Width - cover,
                local.Y, cover, headerHeight);
            // SOLO SI CAMBIA. Mover el panel y traerlo al frente en cada repaso cambiaba el
            // orden de dibujo de la ventana y hacía parpadear la zona de la lista.
            if (_scrollCover.Bounds != bounds) _scrollCover.Bounds = bounds;
            if (!_scrollCover.Visible)
            {
                _scrollCover.Visible = true;
                _scrollCover.BringToFront();
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado);
            _scrollCover.Visible = false;
        }
    }

    /// <summary>
    /// Ancho que necesita cada columna para que NO se recorte nada: el texto más largo de
    /// las filas y, como mínimo, el título de la cabecera. Se mide una sola vez por
    /// reconstrucción y solo sobre las filas que hay (hasta 400, que es de sobra para
    /// saber cuál es la más larga sin que el repintado se note).
    /// </summary>
    private int[]? MeasureColumnContent()
    {
        if (_list is null || _list.Columns.Count < 7) return null;
        var widths = new int[7];
        using var graphics = _list.CreateGraphics();

        int Measure(string text, Font font)
            => text.Length == 0 ? 0
                : TextRenderer.MeasureText(graphics, text, font, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;

        // Las cabeceras también cuentan: «Progreso» salía como «Pro…».
        for (var index = 0; index < 7; index++)
            widths[index] = _list.Columns[index].Width > 0
                ? Measure(_list.Columns[index].Text, _headerFont) + 26
                : 0;

        // SE MIRAN TODAS LAS FILAS, no las 400 primeras. El bucle solo compara longitudes
        // de texto (medir de verdad se hace una sola vez al final), así que recorrerlas
        // todas no cuesta nada; con el tope de 400, en una lista larga la ruta más larga
        // quedaba fuera de la cuenta y la columna se quedaba corta justo donde hacía
        // falta. «Que se vea entera siempre que sea posible» era esto.
        // Se recorre el PLAN, no las filas del ListView: en modo virtual leer una fila la crea,
        // y con 137.000 archivos eso eran 137.000 objetos solo para medir el texto más largo.
        var nombreLargo = string.Empty;
        var sangriaLarga = 0;
        var subLarga = string.Empty;
        var tamanoLargo = string.Empty;
        var estadoLargo = string.Empty;
        foreach (var planRow in _plan)
        {
            var item = planRow.Item;

            var nombre = item.Name;
            if (item.ParentId is null && _settings.ShowFullPath)
            {
                try { nombre = Path.GetFullPath(item.SourcePath); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); nombre = item.SourcePath ?? nombre; }
            }
            var sangria = Math.Clamp(item.Depth, 0, 12) * 18;
            if (nombre.Length + sangria / 8 > nombreLargo.Length + sangriaLarga / 8)
            {
                nombreLargo = nombre;
                sangriaLarga = sangria;
            }

            var sub = DestinationText(item);
            if (sub.Length > subLarga.Length) subLarga = sub;
            var tamano = item.SizeText;
            if (tamano.Length > tamanoLargo.Length) tamanoLargo = tamano;
            var estado = item.StateText;
            if (item.Kind == ItemKind.Folder && ChildCount(item) > 0) estado += " · 0000";
            if (estado.Length > estadoLargo.Length) estadoLargo = estado;
        }

        // 8 (margen) + 16 (flecha) + 22 (icono) + 8 (margen derecho) = 54 px de adornos.
        widths[0] = Math.Max(widths[0], Measure(nombreLargo, _list.Font) + sangriaLarga + 54);
        // Destino: tope de 320 px (la ruta completa sale en el globo de ayuda y se recorta con «…»).
        if (_list.Columns[1].Width > 0) widths[1] = Math.Min(Math.Max(widths[1], Measure(subLarga, _list.Font) + 18), 320);
        if (_list.Columns[2].Width > 0) widths[2] = Math.Max(widths[2], Measure(tamanoLargo, _list.Font) + 20);
        if (_list.Columns[3].Width > 0) widths[3] = Math.Max(widths[3], Measure(estadoLargo, _list.Font) + 34);
        // Progreso: barra (mínimo 90) + hueco + «100 %».
        if (_list.Columns[4].Width > 0)
            widths[4] = Math.Max(widths[4], Measure("100 %", _percentFont) + 112);

        // Tope por columna. El de la PRIMERA es mucho más alto que el resto: ahí va la
        // ruta completa («E:\0000000\Need for Speed Most Wanted\MOVIES\…»), y con 1400 px
        // para todas se recortaba con puntos suspensivos aunque hubiera sitio de sobra
        // para desplazar la lista a lo ancho.
        widths[0] = Math.Min(widths[0], 2600);
        for (var index = 1; index < 7; index++) widths[index] = Math.Min(widths[index], 1400);

        // LAS COLUMNAS NO BAILAN. Mientras se copia, las filas entran y salen de la vista
        // («En cola» se vacía archivo a archivo) y, si el ancho se recalculase a la baja
        // en cada repaso, las columnas se moverían solas: eso era el parpadeo. El ancho
        // medido solo CRECE; se vuelve a cero al vaciar la lista o con F8.
        _autoWidths ??= new int[7];
        for (var index = 0; index < 7; index++)
        {
            if (_list.Columns[index].Width <= 0) { _autoWidths[index] = 0; continue; }
            widths[index] = _autoWidths[index] = Math.Max(_autoWidths[index], widths[index]);
        }
        return widths;
    }

    /// <summary>Anchos medidos hasta ahora (solo crecen; se olvidan al vaciar la lista).</summary>
    private int[]? _autoWidths;

    private void ForgetMeasuredWidths() => _autoWidths = null;

    /// <summary>Ancho mínimo de «Archivo y ruta»: el hueco de las demás columnas deja siempre este espacio.</summary>
    internal const int MinimoColumnaNombre = 150;

    /// <summary>
    /// Ancho que tiene una columna tras su ajuste: crece hasta «necesario» solo con el «hueco» disponible
    /// y nunca encoge por debajo de lo que ya tenía. Lo que no cabe se corta con «…» (C-05).
    /// </summary>
    internal static int AnchoDeColumna(int actual, int necesario, int hueco)
    {
        if (necesario <= actual) return actual;
        return actual + Math.Clamp(necesario - actual, 0, Math.Max(0, hueco));
    }

    /// <summary>Espacio libre para crecer las columnas 1–6, reservando el mínimo del nombre.</summary>
    private int HuecoParaColumnas(int scrollbar)
    {
        var ocupado = 0;
        for (var k = 1; k <= 6; k++) ocupado += _list.Columns[k].Width;
        return _list.ClientSize.Width - ocupado - 4 - scrollbar - MinimoColumnaNombre;
    }

    private void ResizeColumns()
    {
        if (_list is null || _list.Columns.Count < 7 || _updatingColumns) return;
        _updatingColumns = true;
        try
        {
            // Se reserva el ancho de la barra vertical SOLO SI LA HAY. Reservarlo siempre
            // dejaba a la derecha de la cabecera un hueco del ancho de la barra que Windows
            // pinta de blanco: ese es el cuadrado blanco de la esquina que salía en las
            // capturas, tanto con la lista llena como con dos filas.
            var scrollbar = NativeTheme.HasVerticalScrollBar(_list) ? SystemInformation.VerticalScrollBarWidth : 0;
            var used = _list.Columns[1].Width + _list.Columns[2].Width + _list.Columns[3].Width
                       + _list.Columns[4].Width + _list.Columns[5].Width + _list.Columns[6].Width;
            var available = _list.ClientSize.Width - used - 4 - scrollbar;
            if (available < 300 && !HasManualWidths())
            {
                // En ventanas pequeñas se reduce el resto para que quepa el nombre. Con la
                // La columna «Destino» NUNCA se oculta (antes, con la ruta completa, desaparecía en
                // ventanas estrechas y no se veía a dónde iba cada archivo). Se reduce hasta 110 px.
                SetWidth(_list.Columns[1], 110);
                SetWidth(_list.Columns[2], 74);
                SetWidth(_list.Columns[3], _settings.ShowFullPath ? 104 : 112);
                SetWidth(_list.Columns[4], _settings.ShowFullPath ? 116 : 124);
                used = _list.Columns[1].Width + _list.Columns[2].Width + _list.Columns[3].Width
                       + _list.Columns[4].Width + _list.Columns[5].Width + _list.Columns[6].Width;
                available = _list.ClientSize.Width - used - 4 - scrollbar;
            }
            // Cada columna crece hasta su contenido más largo, pero SOLO con el hueco que queda en la
            // ventana (C-05, decisión del usuario): al reducir la ventana, lo que no cabe se corta con «…»
            // y las columnas siguen dentro de la ventana, sin empujarla ni dejar la vista compacta descuadrada.
            var needed = MeasureColumnContent();
            if (needed is not null)
            {
                for (var index = 1; index <= 4; index++)
                {
                    if (ManualWidth(index) is not null) continue;
                    var hueco = HuecoParaColumnas(scrollbar);
                    SetWidth(_list.Columns[index], AnchoDeColumna(_list.Columns[index].Width, needed[index], hueco));
                }
                used = _list.Columns[1].Width + _list.Columns[2].Width + _list.Columns[3].Width
                       + _list.Columns[4].Width + _list.Columns[5].Width + _list.Columns[6].Width;
                available = _list.ClientSize.Width - used - 4 - scrollbar;
            }

            // La columna del nombre se queda con lo que sobra… salvo que el usuario le haya
            // dado un ancho a mano: entonces manda el suyo y lo que sobre se deja en blanco
            // (la cabecera sobrante la pinta ListHeaderTail, así que no hay franja clara).
            // ═══ LA RUTA, ENTERA ═══
            // La columna del nombre se queda con lo que sobra y, si su dato más largo pide
            // más, con lo que pida: «Archivo y ruta» se lee completa, que es justo lo que
            // pidió el usuario. Si por eso hace falta desplazarse en horizontal, la barra
            // de abajo sale en oscuro como el resto (ApplyDarkScrollbars se lo dice a
            // Windows en cuanto se crea), así que ya no es la franja blanca de antes.
            if (ManualWidth(0) is { } manualFirst) SetWidth(_list.Columns[0], manualFirst);
            else SetWidth(_list.Columns[0], Math.Max(MinimoColumnaNombre, available));

            // Si sobra espacio a la derecha de la última columna, el ListView pinta esa
            // franja con el color del sistema (blanco). Se la come la última columna
            // visible para que el fondo oscuro llegue hasta el borde.
            var total = 0;
            for (var index = 0; index < 7; index++) total += _list.Columns[index].Width;
            var spare = _list.ClientSize.Width - total - 4 - scrollbar;
            var last = _list.Columns[6].Width > 0 ? 6 : _list.Columns[5].Width > 0 ? 5 : 4;
            // 3.2.4: el sobrante lo absorbe la última columna que el usuario NO ha fijado a mano, en cada cambio
            // de tamaño. Antes, con cualquier ancho fijado no se repartía nada y al maximizar quedaba un hueco
            // en blanco a la derecha (captura 172). Las columnas fijadas no se tocan.
            var libre = ReparteColumnas.UltimaLibre(last, ColumnWidthsActuales(), _settings.ColumnWidths);
            if (libre >= 0)
            {
                last = libre;
                if (spare > 0) SetWidth(_list.Columns[last], _list.Columns[last].Width + spare);
                else if (spare < -12)
                {
                    // Se encoge la última columna para cuadrar la fila, PERO NUNCA POR
                    // DEBAJO DE LO QUE NECESITA SU DATO. Antes bajaba hasta 60 px y la
                    // cabecera salía como «Pro…»: si no cabe todo, que se desplace la
                    // lista; esconder el texto no es una solución.
                    var floor = Math.Max(60, needed?[last] ?? 60);
                    SetWidth(_list.Columns[last], Math.Max(floor, _list.Columns[last].Width + spare));
                }
            }

            // Con la lista vacía, el ListView nativo seguía mostrando el pulgar de la barra
            // vertical y el tema oscuro de Windows no lo colorea (rectángulo blanco). Si no hay
            // filas, la lista se queda con el alto justo de la cabecera y sobra espacio abajo:
            // sin nada que desplazar, no hay barra. Al añadir archivos recupera todo el alto.
            var host = _list.Parent as TableLayoutPanel;
            if (host is not null && host.RowStyles.Count >= 2)
            {
                var empty = _list.Items.Count == 0;
                var style = host.RowStyles[1];
                var wantedType = empty ? SizeType.Absolute : SizeType.Percent;
                var wantedHeight = empty ? 24f : 100f;
                if (style.SizeType != wantedType || Math.Abs(style.Height - wantedHeight) > 0.5f)
                {
                    host.SuspendLayout();
                    style.SizeType = wantedType;
                    style.Height = wantedHeight;
                    host.ResumeLayout(true);
                }
                _list.Scrollable = !empty;
            }

            // Si al cuadrar los anchos ha APARECIDO la barra de abajo, hay que decirle a
            // Windows que la pinte con el tema oscuro: recién creada nace con los colores
            // del sistema, y esa es la franja blanca al pie de la lista. Solo cuando
            // cambia: repintar el marco en cada pasada haría parpadear la lista entera.
            // La barra VERTICAL también nace con los colores del sistema (la franja blanca de la captura):
            // se tematiza igual que la horizontal, cada vez que aparece o desaparece.
            var hBar = NativeTheme.HasHorizontalScrollBar(_list);
            var vBar = NativeTheme.HasVerticalScrollBar(_list);
            if (hBar != _hadHorizontalBar || vBar != _hadVerticalBar)
            {
                _hadHorizontalBar = hBar;
                _hadVerticalBar = vBar;
                if (hBar || vBar) ApplyDarkScrollbars();
            }

            UpdateScrollCover();
        }
        finally
        {
            _updatingColumns = false;
        }
    }
}
