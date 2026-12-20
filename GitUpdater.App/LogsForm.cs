using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Ver y gestionar los registros guardados.</summary>
public sealed class LogsForm : ThemedForm
{
    private readonly ListView _files = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
    // Virtual: un registro puede tener decenas de miles de líneas.
    private readonly ListView _lines = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, VirtualMode = true, ShowItemToolTips = true };
    private readonly ComboBox _level = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly TextBox _search = new() { Width = 220, PlaceholderText = "Buscar…" };
    private readonly Label _status = new() { AutoSize = true, Margin = new Padding(12, 7, 0, 0) };
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
    private readonly string _dir;
    private List<LogLine> _all = new(), _shown = new();

    public LogsForm(string? directory = null)
    {
        _dir = directory ?? AppPaths.LogsDir;
        DialogKit.Setup(this, "Registros", new Size(960, 560));
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimumSize = new Size(640, 360);

        _files.Columns.Add("Archivo", 140);
        _files.Columns.Add("Tamaño", 70, HorizontalAlignment.Right);
        _lines.Columns.Add("Hora", 70);
        _lines.Columns.Add("Tipo", 60);
        _lines.Columns.Add("Mensaje", 1400);
        _lines.RetrieveVirtualItem += (_, e) => e.Item = Item(_shown[e.ItemIndex]);
        _lines.KeyDown += (_, e) =>
        {
            if (!e.Control || e.KeyCode != Keys.C) return;
            Copy(_lines.SelectedIndices.Cast<int>().Select(i => _shown[i]));
            e.Handled = true;
        };

        _level.Items.AddRange(new object[] { "Todo menos el detalle", "Todo", "Avisos y errores", "Solo errores" });
        _level.SelectedIndex = 0;
        _level.SelectedIndexChanged += (_, _) => Filter();
        _search.TextChanged += (_, _) => Filter();
        _files.SelectedIndexChanged += (_, _) => Load_();

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(8, 6, 8, 4) };
        bar.Controls.AddRange(new Control[] { _level, _search, _status });
        _split.Panel1.Controls.Add(_files);
        _split.Panel2.Controls.Add(_lines);

        var close = DialogKit.Btn("Cerrar", DialogResult.Cancel);
        var copy = DialogKit.Btn("Copiar lo que se ve");
        var export = DialogKit.Btn("Exportar (.zip)…");
        var delete = DialogKit.Btn("Borrar…");
        var folder = DialogKit.Btn("Abrir carpeta");
        var refresh = DialogKit.Btn("Actualizar");
        copy.Click += (_, _) => Copy(_shown);
        export.Click += (_, _) => Export();
        delete.Click += (_, _) => Delete();
        folder.Click += (_, _) => Shell.OpenFolder(_dir);
        refresh.Click += (_, _) => Reload();
        Menus.Attach(_files, menu =>
        {
            if (_files.SelectedItems.Count == 0) return;
            menu.Add(export);
            menu.Add(delete);
            menu.Add(folder);
        });
        Menus.Attach(_lines, menu =>
        {
            var chosen = _lines.SelectedIndices.Cast<int>().Select(i => _shown[i]).ToList();
            if (chosen.Count > 0) menu.Add(chosen.Count == 1 ? "Copiar la línea" : $"Copiar las {chosen.Count} líneas", () => Copy(chosen));
            menu.Add("Copiar lo que se ve", () => Copy(_shown), _shown.Count > 0);
        });
        CancelButton = close;

        Controls.Add(_split);
        Controls.Add(bar);
        Controls.Add(DialogKit.Buttons(close, export, delete, folder, copy, refresh));
        Shown += (_, _) => { _split.SplitterDistance = LogicalToDeviceUnits(240); Reload(); };
    }

    private IEnumerable<LogFile> Selected => _files.SelectedItems.Cast<ListViewItem>().Select(i => (LogFile)i.Tag!);

    public void Reload()
    {
        var keep = Selected.Select(f => f.Name).ToHashSet();
        var files = LogFiles.List(_dir);
        _files.BeginUpdate();
        _files.Items.Clear();
        foreach (var f in files)
            _files.Items.Add(new ListViewItem(new[] { f.Name, Size_(f.Size) }) { Tag = f, Selected = keep.Contains(f.Name) });
        if (_files.SelectedItems.Count == 0 && _files.Items.Count > 0) _files.Items[0].Selected = true;
        _files.EndUpdate();
        Text = $"Registros — {files.Count} archivo(s), {Size_(files.Sum(f => f.Size))}";
        Load_();
    }

    private static string Size_(long bytes) => bytes < 1 << 20 ? $"{Math.Max(1, bytes >> 10)} KB" : $"{bytes / 1048576.0:0.0} MB";

    // Con varios seleccionados se enseña el primero; exportar y borrar actúan sobre todos.
    private void Load_()
    {
        try { _all = Selected.FirstOrDefault() is { } f ? LogFiles.Read(f.Path) : new(); }
        catch (IOException ex) { _all = new() { new LogLine("", LogLevel.Error, ex.Message) }; }
        Filter();
    }

    private void Filter()
    {
        var text = _search.Text.Trim();
        _shown = _all.Where(l => _level.SelectedIndex switch
            {
                1 => true,
                2 => l.Level is LogLevel.Warning or LogLevel.Error,
                3 => l.Level == LogLevel.Error,
                _ => l.Level != LogLevel.Detail,
            } && l.Text.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _lines.SelectedIndices.Clear();
        _lines.VirtualListSize = _shown.Count;
        if (_shown.Count > 0) _lines.EnsureVisible(_shown.Count - 1);
        _lines.Invalidate();
        _status.Text = $"{_shown.Count} de {_all.Count} líneas";
    }

    private ListViewItem Item(LogLine l)
    {
        var (name, color) = l.Level switch
        {
            LogLevel.Error => ("Error", Theming.Current.Error),
            LogLevel.Warning => ("Aviso", Theming.Current.Warning),
            LogLevel.Success => ("OK", Theming.Current.Success),
            LogLevel.Command => ("Orden", Theming.Current.Command),
            LogLevel.Detail => ("Detalle", Theming.Current.Muted),
            LogLevel.Output => ("", Theming.Current.Muted),
            _ => ("Info", Theming.Current.Text),
        };
        return new ListViewItem(new[] { l.Time, name, l.Text }) { ForeColor = Theming.Of(color), ToolTipText = l.Text };
    }

    private void Copy(IEnumerable<LogLine> lines)
    {
        var text = string.Join(Environment.NewLine, lines.Select(l => l.Time.Length > 0 ? $"{l.Time} [{Item(l).SubItems[1].Text}] {l.Text}" : l.Text));
        if (text.Length > 0) Clipboard.SetText(text);
    }

    private void Export()
    {
        var files = Selected.ToList();
        if (files.Count == 0) return;
        using var dlg = new SaveFileDialog { Filter = "Archivo zip|*.zip", FileName = $"GitUpdater-registros-{DateTime.Now:yyyy-MM-dd}.zip" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { LogFiles.Export(files, dlg.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DialogKit.Warn(this, "No se pudo exportar: " + ex.Message); }
    }

    private void Delete()
    {
        var files = Selected.ToList();
        if (files.Count == 0) return;
        if (MessageBox.Show(this, $"¿Borrar {files.Count} archivo(s) de registro? No se pueden recuperar.", "Borrar registros",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        foreach (var f in files)
        {
            try { File.Delete(f.Path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DialogKit.Warn(this, $"No se pudo borrar {f.Name}: {ex.Message}"); }
        }
        _files.SelectedItems.Clear();
        Reload();
    }
}
