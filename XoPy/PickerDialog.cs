using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace XoPy;

/// <summary>
/// UN SOLO CUADRO PARA AÑADIR CUALQUIER COSA. El cuadro de Windows obliga a elegir: o
/// archivos o carpetas, nunca las dos cosas a la vez (es una limitación del propio
/// Windows, no de XoPy). Por eso XoPy trae el suyo: una lista donde salen las carpetas y
/// los archivos juntos, se marcan los que sean —da igual la mezcla— y «Añadir» se los
/// lleva todos a la lista de copia. Es lo que pidió el usuario: un botón, y que valga
/// para lo que sea.
///
/// Atajos: doble clic en una carpeta entra; Retroceso sube; Ctrl+A marca todo; Intro
/// añade lo marcado (o entra, si lo único marcado es una carpeta).
/// </summary>
public sealed class PickerDialog : Form
{
    private readonly Palette _palette;
    private readonly ListView _list;
    private readonly TextBox _path;
    private readonly Label _summary;
    private readonly Button _addButton;
    private readonly ComboBox _places;
    private readonly Font _headerFont = new("Segoe UI", 8.75f, FontStyle.Bold);
    private readonly Font _glyphFont = new(Icons.IconFamily, 12f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly List<string> _back = new();
    private bool _fillingPlaces;

    /// <summary>Carpeta que se está mirando ahora mismo.</summary>
    public string CurrentFolder { get; private set; } = string.Empty;

    /// <summary>Lo elegido: archivos, carpetas o una mezcla de las dos cosas.</summary>
    public List<string> Picked { get; } = new();

    public PickerDialog(Palette palette, string? startFolder)
    {
        _palette = palette;
        Text = "Añadir archivos y carpetas";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = true;
        ShowInTaskbar = false;
        BackColor = palette.Canvas;
        ForeColor = palette.Text;
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(940, 580);
        MinimumSize = new Size(720, 460);
        KeyPreview = true;
        DoubleBuffered = true;

        // ── barra de arriba: atrás · subir · ruta · ir ──────────────────────────────
        var top = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            BackColor = palette.Surface,
            Padding = new Padding(10, 8, 10, 8)
        };
        top.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var back = Ui.DialogButton("◂ Atrás", palette);
        back.Click += (_, _) => GoBack();
        var up = Ui.DialogButton("▴ Subir", palette);
        up.Click += (_, _) => GoUp();

        _path = new TextBox
        {
            Dock = DockStyle.Fill,
            BackColor = palette.Raised,
            ForeColor = palette.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 9.5f),
            Margin = new Padding(8, 3, 8, 3)
        };
        _path.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            OpenTyped();
        };

        _places = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = palette.Raised,
            ForeColor = palette.Text,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
            Margin = new Padding(0, 3, 8, 3)
        };
        _places.SelectedIndexChanged += (_, _) =>
        {
            if (_fillingPlaces) return;
            if (_places.SelectedItem is Place place) Navigate(place.Path);
        };

        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, PlacesWidth()));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var go = Ui.DialogButton("Ir", palette);
        go.Click += (_, _) => OpenTyped();
        top.Controls.Add(back, 0, 0);
        top.Controls.Add(up, 1, 0);
        top.Controls.Add(_places, 2, 0);
        top.Controls.Add(_path, 3, 0);
        top.Controls.Add(go, 4, 0);

        // ── la lista: CARPETAS Y ARCHIVOS JUNTOS, todos marcables ───────────────────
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
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            OwnerDraw = true
        };
        _list.Columns.Add("Nombre", 440);
        _list.Columns.Add("Tamaño", 110, HorizontalAlignment.Right);
        _list.Columns.Add("Modificado", 150);
        _list.Columns.Add("Tipo", 110);
        _list.DrawColumnHeader += (_, e) =>
        {
            using var background = new SolidBrush(palette.SurfaceAlt);
            e.Graphics.FillRectangle(background, e.Bounds);
            using var line = new Pen(palette.Border);
            e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            var align = e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left;
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? string.Empty, _headerFont,
                Rectangle.Inflate(e.Bounds, -10, 0), palette.Muted,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        _list.DrawItem += (_, e) =>
        {
            var background = e.Item.Selected
                ? palette.Selection
                : (e.ItemIndex % 2 == 0 ? palette.Surface : palette.SurfaceAlt);
            using var brush = new SolidBrush(background);
            e.Graphics.FillRectangle(brush, e.Bounds);
        };
        _list.DrawSubItem += DrawRow;
        _list.ItemActivate += (_, _) => OpenRow(_list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : null);
        _list.SelectedIndexChanged += (_, _) => UpdateSummary();
        _list.KeyDown += ListKeys;
        _list.Resize += (_, _) => FitNameColumn();
        _list.HandleCreated += (_, _) =>
        {
            try { SetWindowTheme(_list.Handle, "DarkMode_Explorer", null); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        };
        try
        {
            typeof(ListView).GetProperty("DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(_list, true);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }

        // ── barra de abajo: cuántos van · añadir · cancelar ─────────────────────────
        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = palette.Surface,
            Padding = new Padding(12, 10, 12, 10)
        };
        bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _summary = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = palette.Muted,
            BackColor = Color.Transparent,
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 9f),
            Text = "Marca lo que quieras: archivos, carpetas o las dos cosas."
        };
        var cancel = Ui.DialogButton("Cancelar", palette);
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Margin = new Padding(8, 0, 0, 0);
        _addButton = Ui.DialogButton("Añadir", palette, true);
        _addButton.Margin = new Padding(8, 0, 0, 0);
        _addButton.Click += (_, _) => Accept();
        bottom.Controls.Add(_summary, 0, 0);
        bottom.Controls.Add(_addButton, 1, 0);
        bottom.Controls.Add(cancel, 2, 0);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = palette.Canvas
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, RowHeight(52)));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, RowHeight(56)));
        root.Controls.Add(top, 0, 0);
        root.Controls.Add(_list, 0, 1);
        root.Controls.Add(bottom, 0, 2);
        Controls.Add(root);

        AcceptButton = _addButton;
        CancelButton = cancel;

        FillPlaces();
        Navigate(FirstFolder(startFolder));
    }

    private sealed class Place
    {
        public string Label = string.Empty;
        public string Path = string.Empty;
        public override string ToString() => Label;
    }

    /// <summary>
    /// Alto de una franja con la letra que tenga Windows. Con el tamaño de letra al 125 %
    /// los altos fijos recortaban los botones por abajo.
    /// </summary>
    private int RowHeight(int baseHeight)
    {
        try { return Math.Max(baseHeight, Font.Height * 2 + 18); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return baseHeight; }
    }

    private int PlacesWidth()
    {
        try { return Math.Max(170, TextRenderer.MeasureText("Descargas (C:)", Font).Width + 60); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return 170; }
    }

    private static string FirstFolder(string? wanted)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(wanted) && Directory.Exists(wanted)) return wanted!;
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (Directory.Exists(desktop)) return desktop;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        return Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
    }

    private void FillPlaces()
    {
        _fillingPlaces = true;
        try
        {
            _places.Items.Clear();
            void Add(string label, Environment.SpecialFolder folder)
            {
                try
                {
                    var path = Environment.GetFolderPath(folder);
                    if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                        _places.Items.Add(new Place { Label = label, Path = path });
                }
                catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            }
            Add("Escritorio", Environment.SpecialFolder.DesktopDirectory);
            Add("Documentos", Environment.SpecialFolder.MyDocuments);
            Add("Imágenes", Environment.SpecialFolder.MyPictures);
            Add("Música", Environment.SpecialFolder.MyMusic);
            Add("Vídeos", Environment.SpecialFolder.MyVideos);
            try
            {
                var downloads = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (Directory.Exists(downloads))
                    _places.Items.Add(new Place { Label = "Descargas", Path = downloads });
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!drive.IsReady) continue;
                        var label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                            ? drive.Name
                            : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
                        _places.Items.Add(new Place { Label = label, Path = drive.RootDirectory.FullName });
                    }
                    catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                }
            }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        finally { _fillingPlaces = false; }
    }

    /// <summary>Entra en una carpeta y enseña lo que tiene dentro: carpetas Y archivos.</summary>
    public bool Navigate(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        string full;
        try { full = Path.GetFullPath(folder); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
        if (!Directory.Exists(full))
        {
            _summary.Text = "Esa carpeta no existe.";
            return false;
        }

        if (!string.IsNullOrEmpty(CurrentFolder) &&
            !string.Equals(CurrentFolder, full, StringComparison.OrdinalIgnoreCase))
            _back.Add(CurrentFolder);
        CurrentFolder = full;
        _path.Text = full;

        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            string[] folders;
            string[] files;
            try { folders = Directory.GetDirectories(full); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); folders = Array.Empty<string>(); }
            try { files = Directory.GetFiles(full); }
            catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); files = Array.Empty<string>(); }

            // Carpetas primero y en orden, igual que el Explorador.
            foreach (var entry in folders.OrderBy(ruta => Path.GetFileName(ruta), StringComparer.CurrentCultureIgnoreCase))
            {
                var name = Path.GetFileName(entry);
                if (string.IsNullOrEmpty(name)) continue;
                if (Hidden(entry)) continue;
                var row = new ListViewItem(new[] { name, string.Empty, Modified(entry), "Carpeta" })
                {
                    Tag = entry
                };
                _list.Items.Add(row);
            }
            foreach (var entry in files.OrderBy(ruta => Path.GetFileName(ruta), StringComparer.CurrentCultureIgnoreCase))
            {
                var name = Path.GetFileName(entry);
                if (string.IsNullOrEmpty(name)) continue;
                if (Hidden(entry)) continue;
                long size = 0;
                try { size = new FileInfo(entry).Length; } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
                var kind = Path.GetExtension(entry);
                var row = new ListViewItem(new[]
                {
                    name,
                    Format.Bytes(size),
                    Modified(entry),
                    string.IsNullOrEmpty(kind) ? "Archivo" : kind.TrimStart('.').ToUpperInvariant()
                })
                { Tag = entry };
                _list.Items.Add(row);
            }
        }
        finally { _list.EndUpdate(); }

        FitNameColumn();
        UpdateSummary();
        return true;
    }

    private static bool Hidden(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.Hidden) != 0 || (attributes & FileAttributes.System) != 0;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return false; }
    }

    private static string Modified(string path)
    {
        try { return File.GetLastWriteTime(path).ToString("dd/MM/yyyy HH:mm"); }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); return string.Empty; }
    }

    private bool IsFolderRow(ListViewItem? row)
        => row?.Tag is string path && Directory.Exists(path);

    private void DrawRow(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Item is null) return;
        var path = e.Item.Tag as string ?? string.Empty;
        var folder = Directory.Exists(path);
        if (e.ColumnIndex == 0)
        {
            var glyphColor = folder ? _palette.Warning : _palette.Muted;
            TextRenderer.DrawText(e.Graphics, folder ? Icons.Folder : Icons.File, _glyphFont,
                new Rectangle(e.Bounds.Left + 8, e.Bounds.Top, 20, e.Bounds.Height), glyphColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? string.Empty, _list.Font,
                new Rectangle(e.Bounds.Left + 32, e.Bounds.Top, Math.Max(10, e.Bounds.Width - 38), e.Bounds.Height),
                _palette.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }
        var align = _list.Columns[e.ColumnIndex].TextAlign == HorizontalAlignment.Right
            ? TextFormatFlags.Right
            : TextFormatFlags.Left;
        TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? string.Empty, _list.Font,
            Rectangle.Inflate(e.Bounds, -8, 0), _palette.Muted,
            align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void FitNameColumn()
    {
        try
        {
            if (_list.Columns.Count < 4) return;
            var rest = _list.Columns[1].Width + _list.Columns[2].Width + _list.Columns[3].Width;
            var available = _list.ClientSize.Width - rest - SystemInformation.VerticalScrollBarWidth - 4;
            if (available > 200) _list.Columns[0].Width = available;
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void ListKeys(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Back)
        {
            e.Handled = true;
            GoUp();
        }
        else if (e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            // Intro con UNA carpeta marcada entra en ella; en cualquier otro caso, añade.
            var marcadas = MarkedRows();
            if (marcadas.Count == 1 && IsFolderRow(marcadas[0])) OpenRow(marcadas[0]);
            else Accept();
        }
        else if (e.Control && e.KeyCode == Keys.A)
        {
            e.Handled = true;
            foreach (ListViewItem row in _list.Items) row.Selected = true;
        }
    }

    private void OpenRow(ListViewItem? row)
    {
        if (row?.Tag is not string path) return;
        if (Directory.Exists(path)) Navigate(path);
        else Accept();
    }

    private void GoUp()
    {
        try
        {
            var parent = Directory.GetParent(CurrentFolder);
            if (parent is not null) Navigate(parent.FullName);
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    private void GoBack()
    {
        if (_back.Count == 0) return;
        var previous = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        var keep = CurrentFolder;
        CurrentFolder = string.Empty;   // para no volver a apuntarlo en el historial
        if (!Navigate(previous)) CurrentFolder = keep;
    }

    private void OpenTyped()
    {
        var typed = (_path.Text ?? string.Empty).Trim().Trim('"');
        if (typed.Length == 0) return;
        try
        {
            if (Directory.Exists(typed)) { Navigate(typed); return; }
            // Una RUTA DE ARCHIVO escrita o pegada se añade tal cual: también es «añadir».
            if (File.Exists(typed))
            {
                Picked.Clear();
                Picked.Add(typed);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        _summary.Text = "No se encuentra «" + typed + "».";
    }

    /// <summary>
    /// Lo marcado AHORA MISMO. Se recorren las filas una a una en vez de preguntar por
    /// SelectedItems: mientras el cuadro no se ha enseñado todavía, la lista no tiene
    /// ventana de verdad y esa colección sale vacía (las autopruebas no veían nada).
    /// </summary>
    private List<ListViewItem> MarkedRows()
    {
        var marked = new List<ListViewItem>();
        foreach (ListViewItem row in _list.Items)
            if (row.Selected) marked.Add(row);
        return marked;
    }

    private void UpdateSummary()
    {
        var folders = 0;
        var files = 0;
        foreach (var row in MarkedRows())
        {
            if (IsFolderRow(row)) folders++;
            else files++;
        }
        if (folders == 0 && files == 0)
        {
            _summary.Text = "Marca lo que quieras: archivos, carpetas o las dos cosas. " +
                            "Sin marcar nada se añade la carpeta en la que estás.";
            _addButton.Text = "Añadir esta carpeta";
        }
        else
        {
            var partes = new List<string>();
            if (files > 0) partes.Add(Format.Files(files));
            if (folders > 0) partes.Add(folders + " " + Format.Plural(folders, "carpeta"));
            _summary.Text = "Se añadirá: " + string.Join(" y ", partes) + ".";
            _addButton.Text = "Añadir";
        }
        try { Ui.Fit(_addButton, 112, 32); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    /// <summary>Lo que hace el botón «Añadir». Separado para poder probarlo sin abrir nada.</summary>
    public void Accept()
    {
        Picked.Clear();
        foreach (var row in MarkedRows())
            if (row.Tag is string path) Picked.Add(path);
        // Sin nada marcado vale la carpeta en la que se está: entrar y pulsar «Añadir» es
        // lo que todo el mundo intenta hacer con el cuadro de Windows.
        if (Picked.Count == 0 && Directory.Exists(CurrentFolder)) Picked.Add(CurrentFolder);
        if (Picked.Count == 0) return;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>Marca todas las filas (para las autopruebas y para Ctrl+A).</summary>
    public int SelectAllRows()
    {
        foreach (ListViewItem row in _list.Items) row.Selected = true;
        return MarkedRows().Count;
    }

    /// <summary>Cuántas filas hay a la vista (autopruebas).</summary>
    public int RowCount => _list.Items.Count;

    /// <summary>Cuántas de las filas a la vista son carpetas (autopruebas).</summary>
    public int FolderRows
    {
        get
        {
            var total = 0;
            foreach (ListViewItem row in _list.Items)
                if (IsFolderRow(row)) total++;
            return total;
        }
    }

    /// <summary>Lo que se llevaría «Añadir» ahora mismo, sin cerrar el cuadro (autopruebas).</summary>
    public List<string> PickSelection()
    {
        var chosen = new List<string>();
        foreach (var row in MarkedRows())
            if (row.Tag is string path) chosen.Add(path);
        if (chosen.Count == 0 && Directory.Exists(CurrentFolder)) chosen.Add(CurrentFolder);
        return chosen;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            Ui.PaintAll(this, _palette);
            Ui.DarkFrame(this, _palette);
            _list.Focus();
        }
        catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _headerFont.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
            try { _glyphFont.Dispose(); } catch (Exception errorIgnorado) { Ignorados.Registrar(errorIgnorado); }
        }
        base.Dispose(disposing);
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr handle, string? app, string? id);
}
