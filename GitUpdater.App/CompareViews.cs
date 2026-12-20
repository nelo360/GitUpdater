#if FULL
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Dos archivos lado a lado, de solo lectura.</summary>
public sealed class CompareFilesForm : ThemedForm
{
    private readonly GitRunner _git;
    private readonly string? _left, _right;
    private readonly SideBySideView _view = new();
    private readonly Label _status = new() { AutoSize = true, Margin = new Padding(12, 8, 0, 0), UseMnemonic = false };
    private readonly CheckBox _spaces = new() { Text = "Ignorar espacios", AutoSize = true, Margin = new Padding(12, 7, 0, 0) };

    /// <summary>Termina cuando se ha cargado la comparación.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public CompareFilesForm(GitRunner git, string? left, string? right)
    {
        _git = git;
        _left = left;
        _right = right;
        Text = "Comparar archivos — " + Path.GetFileName(right ?? left);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1100, 700);
        MinimumSize = new Size(640, 360);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.F8) { _view.Jump(e.Shift ? -1 : 1); e.Handled = true; }
        };

        var previous = DialogKit.Btn("▲ Anterior");
        var next = DialogKit.Btn("▼ Siguiente");
        previous.Click += (_, _) => _view.Jump(-1);
        next.Click += (_, _) => _view.Jump(1);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 6, 8, 4) };
        bar.Controls.AddRange(new Control[] { previous, next, _spaces, _status });

        var names = new TableLayoutPanel { Dock = DockStyle.Top, Height = 22, ColumnCount = 2, Padding = new Padding(4, 0, 4, 0) };
        names.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        names.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        foreach (var path in new[] { left, right })
            names.Controls.Add(new Label { Text = path ?? "(no existe)", Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false });

        Controls.Add(_view);
        Controls.Add(names);
        Controls.Add(bar);
        _spaces.CheckedChanged += (_, _) => Loading = LoadAsync();
        Shown += (_, _) => { _view.Focus(); Loading = LoadAsync(); };
    }

    private async Task LoadAsync()
    {
        _status.Text = "Comparando…";
        try
        {
            var result = await TextDiff.FilesAsync(_git, _left, _right, _spaces.Checked);
            if (IsDisposed) return;
            _view.SetRows(result.Rows);
            var changed = result.Rows.Count(r => r.Kind != DiffKind.Same);
            _status.Text = result.Note.Length > 0 ? result.Note : $"{changed} línea(s) distintas · F8 salta a la siguiente";
        }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "No se pudieron comparar: " + ex.Message; }
    }
}

/// <summary>El árbol de dos carpetas; doble clic o Enter en un archivo los compara.</summary>
public sealed class CompareFoldersForm : ThemedForm
{
    private readonly GitRunner _git;
    private readonly string _left, _right;
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false, ShowNodeToolTips = true };
    private readonly CheckBox _onlyDifferent = new() { Text = "Solo diferencias", AutoSize = true, Checked = true, Margin = new Padding(8, 7, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, Margin = new Padding(12, 8, 0, 0), UseMnemonic = false };
    private readonly CancellationTokenSource _cancel = new();
    private List<FolderEntry> _entries = new();

    public Task Loading { get; private set; } = Task.CompletedTask;

    public CompareFoldersForm(GitRunner git, string left, string right)
    {
        _git = git;
        _left = left;
        _right = right;
        Text = "Comparar carpetas";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 620);
        MinimumSize = new Size(520, 340);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        var again = DialogKit.Btn("Volver a comparar");
        again.Click += (_, _) => { if (Loading.IsCompleted) Loading = LoadAsync(); };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 6, 8, 4) };
        bar.Controls.AddRange(new Control[] { again, _onlyDifferent, _status });
        var names = new Label { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8, 0, 8, 0), AutoEllipsis = true, UseMnemonic = false, Text = $"Izquierda:  {left}\nDerecha:     {right}" };

        Controls.Add(_tree);
        Controls.Add(names);
        Controls.Add(bar);
        _onlyDifferent.CheckedChanged += (_, _) => Fill();
        _tree.NodeMouseDoubleClick += (_, e) => Open(e.Node!);
        _tree.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && _tree.SelectedNode is { } node) { Open(node); e.SuppressKeyPress = true; } };
        Shown += (_, _) => Loading = LoadAsync();
        FormClosed += (_, _) => _cancel.Cancel();
    }

    private async Task LoadAsync()
    {
        _status.Text = "Comparando…";
        try
        {
            var progress = new Progress<int>(n => { if (!IsDisposed) _status.Text = $"Comparando… {n}"; });
            var entries = await FolderDiff.CompareAsync(_left, _right, progress, _cancel.Token);
            if (IsDisposed) return;
            _entries = entries;
            Fill();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "No se pudo comparar: " + ex.Message; }
    }

    private void Fill()
    {
        var t = Theming.Current;
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        var folders = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
        TreeNodeCollection Folder(string path)
        {
            if (path.Length == 0) return _tree.Nodes;
            if (!folders.TryGetValue(path, out var node))
            {
                folders[path] = node = new TreeNode(Path.GetFileName(path));
                Folder(Path.GetDirectoryName(path) ?? "").Add(node);
            }
            return node.Nodes;
        }

        foreach (var entry in _entries.Where(e => !_onlyDifferent.Checked || e.State != EntryState.Same))
        {
            var (suffix, color) = entry.State switch
            {
                EntryState.Different => ("distinto", t.Warning),
                EntryState.OnlyLeft => ("solo a la izquierda", t.Removed),
                EntryState.OnlyRight => ("solo a la derecha", t.Added),
                EntryState.Unreadable => ("no se puede leer", t.Error),
                _ => ("igual", t.Muted),
            };
            Folder(Path.GetDirectoryName(entry.Path) ?? "").Add(new TreeNode($"{Path.GetFileName(entry.Path)}  —  {suffix}")
            {
                Tag = entry, ForeColor = Theming.Of(color), ToolTipText = entry.Path,
            });
        }
        _tree.ExpandAll();
        if (_tree.Nodes.Count > 0) _tree.Nodes[0].EnsureVisible();
        _tree.EndUpdate();

        int Count(EntryState s) => _entries.Count(e => e.State == s);
        _status.Text = _entries.All(e => e.State == EntryState.Same)
            ? $"Las carpetas son iguales ({_entries.Count} archivos)."
            : $"{Count(EntryState.Different)} distintos · {Count(EntryState.OnlyLeft)} solo a la izquierda · {Count(EntryState.OnlyRight)} solo a la derecha · {Count(EntryState.Same)} iguales";
    }

    private void Open(TreeNode node)
    {
        if (node.Tag is not FolderEntry { State: not EntryState.Unreadable } entry) return;
        var left = entry.State == EntryState.OnlyRight ? null : Path.Combine(_left, entry.Path);
        var right = entry.State == EntryState.OnlyLeft ? null : Path.Combine(_right, entry.Path);
        new CompareFilesForm(_git, left, right).Show(this);
    }
}

/// <summary>Elige dos archivos o dos carpetas.</summary>
public sealed class CompareOpenDialog : ThemedForm
{
    private readonly TextBox _left = new() { Width = 420 };
    private readonly TextBox _right = new() { Width = 420 };

    public string LeftPath => _left.Text.Trim().Trim('"');
    public string RightPath => _right.Text.Trim().Trim('"');
    public bool Folders => Directory.Exists(LeftPath);

    public CompareOpenDialog(string? left = null)
    {
        _left.Text = left ?? "";
        DialogKit.Setup(this, "Comparar archivos o carpetas", new Size(740, 140));
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Padding = new Padding(12, 10, 12, 0) };
        foreach (var (label, box) in new[] { ("Izquierda:", _left), ("Derecha:", _right) })
        {
            var file = DialogKit.Btn("Archivo…");
            var folder = DialogKit.Btn("Carpeta…");
            file.Click += (_, _) =>
            {
                using var pick = new OpenFileDialog { CheckFileExists = true };
                if (pick.ShowDialog(this) == DialogResult.OK) box.Text = pick.FileName;
            };
            folder.Click += (_, _) =>
            {
                using var pick = new FolderBrowserDialog();
                if (pick.ShowDialog(this) == DialogResult.OK) box.Text = pick.SelectedPath;
            };
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            table.Controls.Add(DialogKit.Lbl(label));
            table.Controls.Add(box);
            table.Controls.Add(file);
            table.Controls.Add(folder);
        }

        var ok = DialogKit.Btn("Comparar");
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        ok.Click += (_, _) =>
        {
            var files = File.Exists(LeftPath) && File.Exists(RightPath);
            var folders = Directory.Exists(LeftPath) && Directory.Exists(RightPath);
            if (!files && !folders) { DialogKit.Warn(this, "Elige dos archivos o dos carpetas que existan."); return; }
            DialogResult = DialogResult.OK;
        };
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(table);
        Controls.Add(DialogKit.Buttons(cancel, ok));
    }
}

/// <summary>La casilla «Lado a lado» que acompaña a un diff: alterna el texto de siempre con las dos columnas.</summary>
internal sealed class SideBySideSwitch
{
    private static bool _preferred; // se recuerda mientras la aplicación siga abierta
    private readonly SideBySideView _view = new() { Visible = false };
    private readonly Control _unified;

    public CheckBox Box { get; } = new() { Text = "Lado a lado", AutoSize = true, Margin = new Padding(6, 7, 6, 0), Enabled = false };
    public SideBySideView View => _view;

    /// <param name="unified">El control que enseña el diff de siempre; la vista se pone en su mismo sitio.</param>
    public SideBySideSwitch(Control unified)
    {
        _unified = unified;
        unified.Parent!.Controls.Add(_view);
        Box.CheckedChanged += (_, _) =>
        {
            if (Box.Enabled) _preferred = Box.Checked;
            Apply();
        };
    }

    public void Show(string diff)
    {
        var rows = TextDiff.FromUnified(diff);
        var possible = rows.Any(r => r.Kind != DiffKind.Header);
        _view.SetRows(rows);
        Box.Enabled = false; // para que este cambio no cuente como elección del usuario
        Box.Checked = possible && _preferred;
        Box.Enabled = possible;
        Apply();
    }

    private void Apply()
    {
        _view.Visible = Box.Checked;
        _unified.Visible = !Box.Checked;
    }
}
#endif
