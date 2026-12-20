#if FULL
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Dos archivos lado a lado. Los bloques distintos se pueden pasar de un lado a otro y guardar.</summary>
public sealed class CompareFilesForm : ThemedForm
{
    private sealed class Pane
    {
        public string? Path;
        public TextFile? File;
        public string Text = "";
        public readonly Label Name = new() { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false };

        public bool Editable => File is { ReadOnlyReason: null };
        public bool Modified => File is not null && Text != File.Text;

        public void Load()
        {
            try { File = Path is null ? null : TextFile.Load(Path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { File = null; }
            Text = File?.Text ?? "";
        }

        public void Title() => Name.Text = (Modified ? "● " : "") + (Path ?? "(no existe)");
    }

    private readonly GitRunner _git;
    private readonly Pane _left, _right;
    private readonly SideBySideView _view = new();
    private readonly Label _status = new() { AutoSize = true, Margin = new Padding(12, 8, 0, 0), UseMnemonic = false };
    private readonly CheckBox _spaces = new() { Text = "Ignorar espacios", AutoSize = true, Margin = new Padding(12, 7, 0, 0) };
    private readonly Button _toRight = DialogKit.Btn("Pasar ▶");
    private readonly Button _toLeft = DialogKit.Btn("◀ Pasar");
    private readonly Button _undo = DialogKit.Btn("Deshacer");
    private readonly Button _save = DialogKit.Btn("Guardar");
    private readonly Stack<(Pane Side, string Text)> _history = new();

    /// <summary>Termina cuando se ha cargado la comparación.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>Se ha guardado alguno de los dos archivos.</summary>
    public bool Saved { get; private set; }

    public CompareFilesForm(GitRunner git, string? left, string? right)
    {
        _git = git;
        _left = new Pane { Path = left };
        _right = new Pane { Path = right };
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
        _toRight.Click += (_, _) => _view.CopyCurrent(true);
        _toLeft.Click += (_, _) => _view.CopyCurrent(false);
        _undo.Click += (_, _) => Undo();
        _save.Click += (_, _) => Save();
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 6, 8, 4) };
        bar.Controls.AddRange(new Control[] { previous, next, _toRight, _toLeft, _undo, _save, _spaces, _status });

        var names = new TableLayoutPanel { Dock = DockStyle.Top, Height = 22, ColumnCount = 2, Padding = new Padding(4, 0, 4, 0) };
        names.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        names.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        foreach (var pane in new[] { _left, _right })
        {
            names.Controls.Add(pane.Name);
            pane.Title();
        }

        Controls.Add(_view);
        Controls.Add(names);
        Controls.Add(bar);
        _view.CopyRequested += (first, last, toRight) => Loading = CopyAsync(first, last, toRight);
        _spaces.CheckedChanged += (_, _) => Loading = CompareAsync(keepPlace: false);
        Shown += (_, _) => { _view.Focus(); Reload(); };
        FormClosing += (_, e) => e.Cancel = !ConfirmClose();
        UpdateButtons();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.S)) { Save(); return true; }
        if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Reload()
    {
        _left.Load();
        _right.Load();
        _history.Clear();
        Loading = CompareAsync(keepPlace: false);
    }

    private async Task CompareAsync(bool keepPlace)
    {
        _view.AllowCopy(false, false); // hasta que las filas correspondan a lo que hay
        _status.Text = "Comparando…";
        _left.Title();
        _right.Title();
        UpdateButtons();
        try
        {
            // Con cambios sin guardar, o si no son UTF-8, se comparan los textos que hay en memoria.
            var memory = _left.Editable && _right.Editable
                && (_left.Modified || _right.Modified || _left.File!.Encoding.CodePage != 65001 || _right.File!.Encoding.CodePage != 65001);
            var result = memory
                ? await TextMerge.DiffAsync(_git, _left.Text, _right.Text, _spaces.Checked)
                : await TextDiff.FilesAsync(_git, _left.Path, _right.Path, _spaces.Checked);
            if (IsDisposed) return;
            _view.SetRows(result.Rows, keepPlace);
            var changed = result.Rows.Count(r => r.Kind != DiffKind.Same);
            var both = _left.Editable && _right.Editable && changed > 0;
            _view.AllowCopy(both, both);
            _status.Text = result.Note.Length > 0 ? result.Note : $"{changed} línea(s) distintas · F8 salta a la siguiente";
        }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "No se pudieron comparar: " + ex.Message; }
        if (!IsDisposed) UpdateButtons();
    }

    private Task CopyAsync(int first, int last, bool toRight)
    {
        // Si otro programa ha cambiado un archivo, las filas ya no valen.
        if (!_left.Modified && !_right.Modified && (_left.File!.ChangedOnDisk(_left.Path!) || _right.File!.ChangedOnDisk(_right.Path!)))
        {
            Reload();
            return Loading;
        }
        var (from, to) = toRight ? (_left, _right) : (_right, _left);
        _history.Push((to, to.Text));
        to.Text = TextMerge.CopyBlock(from.Text, to.Text, _view.Rows, first, last, toRight);
        return CompareAsync(keepPlace: true);
    }

    private void Undo()
    {
        if (!Loading.IsCompleted || !_history.TryPop(out var last)) return;
        last.Side.Text = last.Text;
        Loading = CompareAsync(keepPlace: true);
    }

    private void UpdateButtons()
    {
        var both = _left.Editable && _right.Editable;
        _toRight.Enabled = _toLeft.Enabled = both && _view.Rows.Any(r => r.Kind != DiffKind.Same);
        _undo.Enabled = _history.Count > 0;
        _save.Enabled = _left.Modified || _right.Modified;
    }

    /// <summary>Guarda los lados modificados, respetando su codificación.</summary>
    private bool Save()
    {
        foreach (var pane in new[] { _left, _right }.Where(p => p.Modified))
        {
            if (pane.File!.ChangedOnDisk(pane.Path!) && MessageBox.Show(this, $"«{pane.Path}» ha cambiado en disco desde que lo abriste. ¿Sobrescribirlo?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            try
            {
                pane.File = pane.File.Save(pane.Path!, pane.Text);
                pane.Text = pane.File.Text;
                Saved = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DialogKit.Warn(this, "No se pudo guardar:\n" + ex.Message); return false; }
        }
        _history.Clear();
        Loading = CompareAsync(keepPlace: true);
        return true;
    }

    private bool ConfirmClose()
    {
        var dirty = new[] { _left, _right }.Where(p => p.Modified).Select(p => p.Path).ToList();
        if (dirty.Count == 0) return true;
        var answer = MessageBox.Show(this, "Hay cambios sin guardar en:\n\n" + string.Join("\n", dirty) + "\n\n¿Guardarlos?",
            Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        return answer == DialogResult.No || (answer == DialogResult.Yes && Save());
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
        Menus.Attach(_tree, menu =>
        {
            if (_tree.SelectedNode is not { } node) return;
            if (node.Tag is not FolderEntry entry) { menu.Add("Expandir todo", node.ExpandAll); menu.Add("Contraer", () => node.Collapse()); return; }
            menu.Add("Comparar", () => Open(node), entry.State != EntryState.Unreadable);
            if (entry.State != EntryState.OnlyRight) menu.Add("Mostrar el de la izquierda en la carpeta", () => Menus.Reveal(Path.Combine(_left, entry.Path)));
            if (entry.State != EntryState.OnlyLeft) menu.Add("Mostrar el de la derecha en la carpeta", () => Menus.Reveal(Path.Combine(_right, entry.Path)));
            menu.Copy("Copiar ruta", entry.Path);
        });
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
        var view = new CompareFilesForm(_git, left, right);
        // Si se ha guardado algo, el árbol ya no vale.
        view.FormClosed += (_, _) => { if (view.Saved && !IsDisposed && Loading.IsCompleted) Loading = LoadAsync(); };
        view.Show(this);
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
