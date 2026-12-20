#if FULL
using GitUpdater.Core;
using TreeView = System.Windows.Forms.TreeView;

namespace GitUpdater.App;

/// <summary>Un archivo abierto: el editor y, si se pide, su comparación con el último commit.</summary>
public sealed class DocumentPage : TabPage
{
    public string Relative { get; private set; }
    public string FullPath { get; private set; }
    public TextFile File { get; private set; }
    public CodeEditor Editor { get; } = CodeEditor.Create();
    public SideBySideView Compare { get; } = new() { Dock = DockStyle.Fill, Visible = false };

    /// <summary>Se está enseñando la comparación en lugar del editor.</summary>
    public bool Comparing { get; private set; }
    public bool Modified => Editor.Modified;

    /// <summary>El archivo del último commit, mientras se compara y se puede recuperar de él.</summary>
    public TextFile? Head;

    public DocumentPage(string repo, string relative)
    {
        Relative = relative;
        FullPath = Path.Combine(repo, relative);
        File = TextFile.Load(FullPath);
        Controls.Add(Editor);
        Controls.Add(Compare);
        Editor.Open(File, FullPath);
        Editor.SavePointLeft += (_, _) => UpdateTitle();
        Editor.SavePointReached += (_, _) => UpdateTitle();
        UpdateTitle();
    }

    public void ShowCompare(bool compare)
    {
        Comparing = compare;
        Editor.Visible = !compare;
        Compare.Visible = compare;
        if (compare) Compare.BringToFront();
    }

    public void UpdateTitle() => Text = Path.GetFileName(Relative) + (Modified ? " ●" : "") + "   ";

    public void Save()
    {
        if (!Modified) return;
        File = File.Save(FullPath, Editor.Text);
        Editor.SetSavePoint();
    }

    public void Reload()
    {
        var line = Editor.CurrentLine;
        File = TextFile.Load(FullPath);
        Editor.Open(File, FullPath);
        Editor.GoToLine(line + 1);
        Editor.SelectionEnd = Editor.SelectionStart;
        UpdateTitle();
    }

    public void Rename(string repo, string relative)
    {
        Relative = relative;
        FullPath = Path.Combine(repo, relative);
        UpdateTitle();
    }
}

/// <summary>Explorador de un repositorio: árbol, editor, comparación, cambios, commit y búsqueda.</summary>
public sealed class WorkspaceForm : ThemedForm
{
    private static readonly Dictionary<string, WorkspaceForm> Windows = new(StringComparer.OrdinalIgnoreCase);

    private readonly AppController? _controller;
    private readonly GitRunner _git;
    private readonly Workspace _work;
    private readonly string _repo;

    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
    private readonly TabControl _side = new() { Dock = DockStyle.Fill };
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false, BorderStyle = System.Windows.Forms.BorderStyle.None };
    private readonly ListView _changes = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, ShowItemToolTips = true };
    private readonly TextBox _message = new() { Multiline = true, AcceptsReturn = true, Dock = DockStyle.Bottom, Height = 80, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Mensaje del commit" };
    private readonly Button _commit = new() { Text = "Commit", AutoSize = true };
    private readonly Button _commitPush = new() { Text = "Commit y subir", AutoSize = true };
    private readonly Button _blocks = new() { Text = "Bloques…", AutoSize = true };
    private readonly Button _discard = new() { Text = "Descartar…", AutoSize = true };
    private readonly TextBox _query = new() { Dock = DockStyle.Top, PlaceholderText = "Buscar en el repositorio (Intro)" };
    private readonly ListView _hits = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, ShowItemToolTips = true };
    private readonly TabControl _documents = new() { Dock = DockStyle.Fill, ShowToolTips = true };
    private readonly ToolStrip _tools = new() { GripStyle = ToolStripGripStyle.Hidden };
    private readonly ToolStripButton _save = new("Guardar") { ToolTipText = "Ctrl+S" };
    private readonly ToolStripButton _compare = new("Comparar con el último commit") { ToolTipText = "Ctrl+D" };
    private readonly ToolStripButton _prev = new("▲") { ToolTipText = "Diferencia anterior (Mayús+F8)" };
    private readonly ToolStripButton _next = new("▼") { ToolTipText = "Diferencia siguiente (F8)" };
    private readonly ToolStripButton _close = new("Cerrar archivo") { ToolTipText = "Ctrl+W" };
    private readonly FlowLayoutPanel _findBar = new() { Dock = DockStyle.Top, AutoSize = true, Visible = false, Padding = new Padding(4) };
    private readonly TextBox _find = new() { Width = 200, PlaceholderText = "Buscar" };
    private readonly TextBox _replace = new() { Width = 200, PlaceholderText = "Reemplazar por" };
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };

    private List<FileChange> _files = new();
    private readonly Dictionary<string, (FilePatch Patch, HashSet<int> Selected)> _partial = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unchecked = new(StringComparer.Ordinal);
    private bool _filling, _busy, _checking;

    /// <summary>La pestaña de vista previa: la que abre un solo clic y sustituye el siguiente.</summary>
    private DocumentPage? _preview;

    /// <summary>Termina cuando se ha leído el estado del repositorio.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>Una sola ventana por repositorio.</summary>
    public static void Show(AppController controller, string repo)
    {
        if (controller.Git is not { } git) return;
        if (!Windows.TryGetValue(repo, out var form) || form.IsDisposed) Windows[repo] = form = new WorkspaceForm(git, repo, controller);
        form.Show();
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        form.Activate();
    }

    public WorkspaceForm(GitRunner git, string repo, AppController? controller = null)
    {
        _git = git;
        _repo = repo;
        _controller = controller;
        _work = new Workspace(git, repo);
        Text = $"{RepoName} — Explorador";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1150, 720);
        MinimumSize = new Size(760, 480);

        var files = new TabPage("Archivos");
        files.Controls.Add(_tree);

        var changes = new TabPage("Cambios");
        _changes.Columns.Add("Archivo", 240);
        _changes.Columns.Add("Estado", 100);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 4, 0, 4) };
        buttons.Controls.AddRange(new Control[] { _commit, _commitPush, _blocks, _discard });
        changes.Controls.Add(_changes);
        changes.Controls.Add(_message);
        changes.Controls.Add(buttons);

        var search = new TabPage("Buscar");
        _hits.Columns.Add("Archivo", 140);
        _hits.Columns.Add("Línea", 45);
        _hits.Columns.Add("Texto", 300);
        search.Controls.Add(_hits);
        search.Controls.Add(_query);
        _side.TabPages.AddRange(new[] { files, changes, search });

        var newFile = new ToolStripButton("Nuevo archivo…");
        var refresh = new ToolStripButton("Actualizar") { ToolTipText = "F5" };
        var two = new ToolStripButton("Comparar otros…") { ToolTipText = "Comparar dos archivos o carpetas cualesquiera" };
        _tools.Items.AddRange(new ToolStripItem[] { newFile, _save, new ToolStripSeparator(), _compare, _prev, _next, two, new ToolStripSeparator(), refresh, _close });

        var findNext = new Button { Text = "Siguiente", AutoSize = true };
        var replaceOne = new Button { Text = "Reemplazar", AutoSize = true };
        var replaceAll = new Button { Text = "Todos", AutoSize = true };
        var hideFind = new Button { Text = "✕", AutoSize = true };
        _findBar.Controls.AddRange(new Control[] { _find, findNext, _replace, replaceOne, replaceAll, hideFind });

        _split.Panel1.Controls.Add(_side);
        _split.Panel2.Controls.Add(_documents);
        _split.Panel2.Controls.Add(_findBar);
        Controls.Add(_split);
        Controls.Add(_tools);
        Controls.Add(_status);

        _tree.BeforeExpand += (_, e) => Fill(e.Node!);
        _tree.NodeMouseDoubleClick += (_, e) => { if (e.Node!.Tag is Entry { Folder: false } f) OpenFile(f.Relative); };
        _tree.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && _tree.SelectedNode?.Tag is Entry { Folder: false } f) { e.SuppressKeyPress = true; OpenFile(f.Relative); } };
        _tree.NodeMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) _tree.SelectedNode = e.Node;
            else if (e.Button == MouseButtons.Left && e.Node!.Tag is Entry { Folder: false } f) OpenFile(f.Relative, preview: true);
        };
        _tree.ContextMenuStrip = TreeMenu();
        Menus.Attach(_changes, menu =>
        {
            if (_changes.SelectedItems.Count != 1 || _changes.SelectedItems[0] is not { Tag: FileChange f } item) return;
            menu.Add("Comparar", async () => await OpenSelectedChangeAsync());
            menu.Add(item.Checked ? "Desmarcar" : "Marcar", () => item.Checked = !item.Checked);
            menu.Add(_blocks.Text!, _blocks.PerformClick, _blocks.Enabled);
            menu.Add(_discard.Text!, _discard.PerformClick, _discard.Enabled);
            menu.AddFile(_repo, f.Path);
        });
        Menus.Attach(_hits, menu =>
        {
            if (_hits.SelectedItems.Count != 1 || _hits.SelectedItems[0].Tag is not SearchHit hit) return;
            menu.Add("Abrir", () => OpenHit(preview: false));
            menu.Copy("Copiar la línea", hit.Text);
            menu.AddFile(_repo, hit.Path);
        });
        Menus.Attach(_documents, menu =>
        {
            // Solo sobre las pestañas: el clic en el contenido también llega hasta aquí.
            var at = _documents.PointToClient(Cursor.Position);
            var index = Enumerable.Range(0, _documents.TabCount).FirstOrDefault(i => _documents.GetTabRect(i).Contains(at), -1);
            if (index < 0) return;
            var page = (DocumentPage)_documents.TabPages[index];
            menu.Add("Cerrar", () => CloseDocument(page));
            menu.Add("Cerrar las demás", () => { foreach (var other in _documents.TabPages.Cast<DocumentPage>().Where(p => p != page).ToList()) CloseDocument(other); }, _documents.TabCount > 1);
        });

        // La lista de Windows cambia la casilla con el doble clic; aquí el doble clic solo abre.
        var doubleClick = false;
        _changes.MouseDown += (_, e) => doubleClick = e.Clicks > 1 && e.X > LogicalToDeviceUnits(24);
        _changes.MouseUp += (_, _) => doubleClick = false;
        _changes.ItemCheck += (_, e) => { if (doubleClick) e.NewValue = e.CurrentValue; };
        _changes.ItemChecked += (_, e) => OnChecked(e.Item);
        _changes.SelectedIndexChanged += (_, _) => UpdateButtons();
        _changes.DoubleClick += async (_, _) => await OpenSelectedChangeAsync();
        _changes.MouseClick += async (_, e) =>
        {
            // Sobre la casilla solo se marca.
            if (e.Button == MouseButtons.Left && e.X > LogicalToDeviceUnits(24) && _changes.GetItemAt(e.X, e.Y)?.Tag is FileChange f)
                await ShowChangeAsync(f, preview: true);
        };
        _message.TextChanged += (_, _) => UpdateButtons();
        _commit.Click += async (_, _) => await CommitAsync(push: false);
        _commitPush.Click += async (_, _) => await CommitAsync(push: true);
        _blocks.Click += async (_, _) => await ChooseBlocksAsync();
        _discard.Click += async (_, _) => await DiscardAsync();

        _query.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await SearchAsync(); } };
        _hits.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenHit(preview: true); };
        _hits.DoubleClick += (_, _) => OpenHit(preview: false);

        newFile.Click += (_, _) => NewItem(folder: false);
        _save.Click += (_, _) => Save(Current);
        _compare.Click += async (_, _) => await ToggleCompareAsync();
        _prev.Click += (_, _) => Current?.Compare.Jump(-1);
        _next.Click += (_, _) => Current?.Compare.Jump(1);
        two.Click += (_, _) => CompareOthers(_tree.SelectedNode?.Tag is Entry e ? Path.Combine(_repo, e.Relative) : null);
        refresh.Click += async (_, _) => await RefreshAsync();
        _close.Click += (_, _) => CloseDocument(Current);
        _documents.SelectedIndexChanged += (_, _) => UpdateButtons();
        _documents.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Middle) return;
            for (var i = 0; i < _documents.TabCount; i++)
                if (_documents.GetTabRect(i).Contains(e.Location)) { CloseDocument((DocumentPage)_documents.TabPages[i]); return; }
        };

        findNext.Click += (_, _) => FindNext();
        replaceOne.Click += (_, _) => { Current?.Editor.ReplaceSelectionIf(_find.Text, _replace.Text); FindNext(); };
        replaceAll.Click += (_, _) => { if (Current is { } d) _status.Text = $"{d.Editor.ReplaceAll(_find.Text, _replace.Text)} sustitución(es)."; };
        hideFind.Click += (_, _) => { _findBar.Visible = false; Current?.Editor.Focus(); };
        _find.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FindNext(e.Shift); } };

        Activated += async (_, _) => await CheckDiskAsync();
        FormClosing += (_, e) => e.Cancel = !ConfirmClose(_documents.TabPages.Cast<DocumentPage>().ToList());
        FormClosed += (_, _) => { if (Windows.TryGetValue(_repo, out var f) && f == this) Windows.Remove(_repo); };
        Shown += (_, _) => _split.SplitterDistance = LogicalToDeviceUnits(360);

        var root = new TreeNode(RepoName) { Tag = new Entry("", true) };
        _tree.Nodes.Add(root);
        Fill(root);
        root.Expand();
        UpdateButtons();
        Loading = RefreshAsync();
    }

    private string RepoName => Path.GetFileName(_repo.TrimEnd('\\', '/'));

    private DocumentPage? Current => _documents.SelectedTab as DocumentPage;

    private IEnumerable<DocumentPage> Documents => _documents.TabPages.Cast<DocumentPage>().ToList();

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.S: Save(Current); return true;
            case Keys.Control | Keys.W: CloseDocument(Current); return true;
            case Keys.Control | Keys.D: _compare.PerformClick(); return true;
            case Keys.Control | Keys.Z when Current is { Comparing: true, Head: not null } d:
                if (d.Editor.CanUndo) { d.Editor.Undo(); _ = RecompareAsync(d); }
                return true;
            case Keys.Control | Keys.F or Keys.Control | Keys.H when Current is { Comparing: false } d:
                _findBar.Visible = true;
                if (d.Editor.SelectedText is { Length: > 0 and < 200 } selected && !selected.Contains('\n')) _find.Text = selected;
                _find.Focus();
                _find.SelectAll();
                return true;
            case Keys.Control | Keys.Shift | Keys.F: _side.SelectedIndex = 2; _query.Focus(); return true;
            case Keys.F3: FindNext(); return true;
            case Keys.Shift | Keys.F3: FindNext(true); return true;
            case Keys.F8: Current?.Compare.Jump(1); return true;
            case Keys.Shift | Keys.F8: Current?.Compare.Jump(-1); return true;
            case Keys.F5: _ = RefreshAsync(); return true;
            case Keys.Escape when _findBar.Visible: _findBar.Visible = false; Current?.Editor.Focus(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OpenHit(bool preview)
    {
        if (_hits.SelectedItems.Count != 1 || _hits.SelectedItems[0].Tag is not SearchHit hit || OpenFile(hit.Path, preview) is not { } page) return;
        page.ShowCompare(false);
        page.Editor.GoToLine(hit.Line);
        // Con un clic el foco sigue en los resultados, para recorrerlos.
        if (!preview) page.Editor.Focus();
        UpdateButtons();
    }

    private void FindNext(bool backwards = false)
    {
        if (Current is not { } d) return;
        _status.Text = d.Editor.Find(_find.Text, backwards) || _find.Text.Length == 0 ? "" : "No se encuentra.";
    }

    // ── Árbol ────────────────────────────────────────────────────────────────────

    private sealed record Entry(string Relative, bool Folder);

    private void Fill(TreeNode node)
    {
        if (node.Tag is not Entry entry || !entry.Folder) return;
        if (node.Nodes.Count > 0 && node.Nodes[0].Tag is not null) return; // ya cargado
        node.Nodes.Clear();
        try
        {
            var folder = new DirectoryInfo(Path.Combine(_repo, entry.Relative));
            foreach (var d in folder.EnumerateDirectories().Where(d => d.Name != ".git").OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var child = new TreeNode(d.Name) { Tag = new Entry(Combine(entry.Relative, d.Name), true) };
                if (!d.Attributes.HasFlag(FileAttributes.ReparsePoint)) child.Nodes.Add(new TreeNode("…"));
                node.Nodes.Add(child);
            }
            foreach (var f in folder.EnumerateFiles().OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
                node.Nodes.Add(new TreeNode(f.Name) { Tag = new Entry(Combine(entry.Relative, f.Name), false) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
        foreach (TreeNode child in node.Nodes) Mark(child);
    }

    // git escribe las rutas con «/».
    private static string Combine(string folder, string name) => folder.Length == 0 ? name : folder + "/" + name;

    private static string ParentOf(string relative) => (Path.GetDirectoryName(relative) ?? "").Replace('\\', '/');

    private void Mark(TreeNode node)
    {
        if (node.Tag is not Entry entry) return;
        var name = entry.Relative.Length == 0 ? RepoName : Path.GetFileName(entry.Relative);
        var change = entry.Folder ? null : _files.FirstOrDefault(f => f.Path == entry.Relative);
        var inside = entry.Folder && entry.Relative.Length > 0 && _files.Any(f => f.Path.StartsWith(entry.Relative + "/", StringComparison.Ordinal));
        var mark = change is null ? (inside ? "●" : "") : Letter(change);
        node.Text = mark.Length == 0 ? name : $"{name}   {mark}";
        node.ForeColor = change is null && !inside ? Color.Empty : ColorOf(change);
    }

    private static string Letter(FileChange f) =>
        Workspace.IsConflict(f) ? "!" : f.Untracked ? "N" : f.Code.Contains('D') ? "D" : f.Code.Contains('A') ? "A" : f.Code.Contains('R') ? "R" : "M";

    private static string Word(FileChange f) => Letter(f) switch
    {
        "!" => "conflicto", "N" => "nuevo", "D" => "borrado", "A" => "añadido", "R" => "renombrado", _ => "modificado",
    };

    private static Color ColorOf(FileChange? f)
    {
        var dark = Theming.Current.Dark;
        var amber = dark ? Color.FromArgb(220, 180, 100) : Color.FromArgb(150, 100, 0);
        if (f is null) return amber;
        if (Workspace.IsConflict(f) || f.Code.Contains('D')) return dark ? Color.FromArgb(240, 120, 120) : Color.FromArgb(180, 30, 30);
        if (f.Untracked || f.Code.Contains('A')) return dark ? Color.FromArgb(130, 200, 130) : Color.FromArgb(0, 120, 0);
        return amber;
    }

    private void MarkTree(TreeNodeCollection nodes)
    {
        foreach (TreeNode node in nodes) { Mark(node); MarkTree(node.Nodes); }
    }

    /// <summary>Vuelve a leer las carpetas abiertas, sin cerrar ninguna.</summary>
    private void ReloadTree()
    {
        var expanded = new HashSet<string>(StringComparer.Ordinal);
        void Remember(TreeNode n) { if (n.IsExpanded && n.Tag is Entry e) expanded.Add(e.Relative); foreach (TreeNode c in n.Nodes) Remember(c); }
        void Restore(TreeNode n)
        {
            if (n.Tag is not Entry e || !expanded.Contains(e.Relative)) return;
            Fill(n);
            n.Expand();
            foreach (TreeNode c in n.Nodes) Restore(c);
        }
        var selected = (_tree.SelectedNode?.Tag as Entry)?.Relative;
        var root = _tree.Nodes[0];
        Remember(root);
        _tree.BeginUpdate();
        root.Nodes.Clear();
        Fill(root);
        Restore(root);
        Mark(root);
        TreeNode? Find(TreeNode n) => n.Tag is Entry e && e.Relative == selected ? n : n.Nodes.Cast<TreeNode>().Select(Find).FirstOrDefault(x => x is not null);
        if (selected is not null) _tree.SelectedNode = Find(root);
        _tree.EndUpdate();
    }

    private ContextMenuStrip TreeMenu()
    {
        var menu = new ContextMenuStrip();
        var open = menu.Items.Add("Abrir", null, (_, _) => { if (_tree.SelectedNode?.Tag is Entry { Folder: false } f) OpenFile(f.Relative); });
        menu.Items.Add("Nuevo archivo…", null, (_, _) => NewItem(folder: false));
        menu.Items.Add("Nueva carpeta…", null, (_, _) => NewItem(folder: true));
        var rename = menu.Items.Add("Cambiar el nombre…", null, (_, _) => RenameItem());
        var delete = menu.Items.Add("Mover a la papelera…", null, (_, _) => DeleteItem());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Comparar con…", null, (_, _) => CompareOthers(_tree.SelectedNode?.Tag is Entry e ? Path.Combine(_repo, e.Relative) : null));
        menu.Items.Add("Copiar ruta", null, (_, _) => { if (_tree.SelectedNode?.Tag is Entry e) Clipboard.SetText(Path.GetFullPath(Path.Combine(_repo, e.Relative))); });
        menu.Items.Add("Abrir la carpeta en Windows", null, (_, _) =>
        {
            if (_tree.SelectedNode?.Tag is Entry e) Shell.OpenFolder(Path.GetFullPath(Path.Combine(_repo, e.Folder ? e.Relative : ParentOf(e.Relative))));
        });
        menu.Opening += (_, _) =>
        {
            var entry = _tree.SelectedNode?.Tag as Entry;
            open.Visible = entry is { Folder: false };
            rename.Enabled = delete.Enabled = entry is { Relative.Length: > 0 };
        };
        return menu;
    }

    private string SelectedFolder() => _tree.SelectedNode?.Tag is not Entry e ? "" : e.Folder ? e.Relative : ParentOf(e.Relative);

    private static bool ValidName(string name) => name.Length > 0 && name is not ("." or ".." or ".git") && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private void NewItem(bool folder)
    {
        var parent = SelectedFolder();
        var name = NameDialog.Ask(this, folder ? "Nueva carpeta" : "Nuevo archivo", $"Nombre ({(parent.Length == 0 ? "en la raíz" : "dentro de " + parent)}):", "");
        if (name is null) return;
        if (!ValidName(name)) { Warn("Ese nombre no vale."); return; }
        var relative = Combine(parent, name);
        var full = Path.Combine(_repo, relative);
        if (System.IO.File.Exists(full) || Directory.Exists(full)) { Warn("Ya existe."); return; }
        if (!Try(() => { if (folder) Directory.CreateDirectory(full); else System.IO.File.WriteAllBytes(full, Array.Empty<byte>()); })) return;
        ReloadTree();
        if (!folder) OpenFile(relative);
        _ = RefreshAsync();
    }

    private void RenameItem()
    {
        if (_tree.SelectedNode?.Tag is not Entry { Relative.Length: > 0 } entry) return;
        var old = Path.GetFileName(entry.Relative);
        var name = NameDialog.Ask(this, "Cambiar el nombre", "Nombre nuevo:", old);
        if (name is null || name == old) return;
        if (!ValidName(name)) { Warn("Ese nombre no vale."); return; }
        var relative = Combine(ParentOf(entry.Relative), name);
        var (from, to) = (Path.Combine(_repo, entry.Relative), Path.Combine(_repo, relative));
        if (!Try(() => { if (entry.Folder) Directory.Move(from, to); else System.IO.File.Move(from, to); })) return;
        foreach (var page in Documents)
            if (page.Relative == entry.Relative) page.Rename(_repo, relative);
            else if (entry.Folder && page.Relative.StartsWith(entry.Relative + "/", StringComparison.Ordinal)) page.Rename(_repo, relative + page.Relative[entry.Relative.Length..]);
        ReloadTree();
        _ = RefreshAsync();
    }

    private void DeleteItem()
    {
        if (_tree.SelectedNode?.Tag is not Entry { Relative.Length: > 0 } entry) return;
        if (MessageBox.Show(this, $"«{entry.Relative}» se moverá a la papelera de Windows.\n\n¿Continuar?", Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        var full = Path.GetFullPath(Path.Combine(_repo, entry.Relative));
        const Microsoft.VisualBasic.FileIO.UIOption ui = Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs;
        const Microsoft.VisualBasic.FileIO.RecycleOption bin = Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin;
        if (!Try(() =>
            {
                if (entry.Folder) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(full, ui, bin);
                else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(full, ui, bin);
            })) return;
        foreach (var page in Documents)
            if (page.Relative == entry.Relative || page.Relative.StartsWith(entry.Relative + "/", StringComparison.Ordinal)) Drop(page);
        ReloadTree();
        _ = RefreshAsync();
    }

    private void CompareOthers(string? left)
    {
        using var pick = new CompareOpenDialog(left is null ? null : Path.GetFullPath(left));
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        Form view = pick.Folders ? new CompareFoldersForm(_git, pick.LeftPath, pick.RightPath) : new CompareFilesForm(_git, pick.LeftPath, pick.RightPath);
        view.Show();
    }

    // ── Archivos abiertos ────────────────────────────────────────────────────────

    /// <param name="preview">Solo verlo: la pestaña se reutiliza en el siguiente clic mientras no se cambie nada.</param>
    public DocumentPage? OpenFile(string relative, bool preview = false)
    {
        var page = Documents.FirstOrDefault(p => p.Relative.Equals(relative, StringComparison.OrdinalIgnoreCase));
        if (page is null)
        {
            if (!System.IO.File.Exists(Path.Combine(_repo, relative))) { _status.Text = $"«{relative}» no está en disco."; return null; }
            try { page = new DocumentPage(_repo, relative); }
            catch (Exception ex) { Warn("No se pudo abrir:\n" + ex.Message); return null; }
            page.ToolTipText = relative;
            var opened = page;
            opened.Compare.CopyRequested += async (first, last, _) => await RestoreBlockAsync(opened, first, last);
            _documents.TabPages.Add(page);
            // En cuanto se escribe algo, deja de ser una vista previa.
            var added = page;
            added.Editor.SavePointLeft += (_, _) => { if (_preview == added) _preview = null; };
            _documents.SelectedTab = page;
            if (preview)
            {
                var old = _preview;
                _preview = page;
                if (old is { Modified: false }) Drop(old);
            }
        }
        else if (!preview && page == _preview) _preview = null;
        _documents.SelectedTab = page;
        UpdateButtons();
        _status.Text = page.File.ReadOnlyReason ?? $"{relative}   ·   {page.File.EncodingName}   ·   {(page.File.Crlf ? "CRLF" : "LF")}";
        return page;
    }

    private void Drop(DocumentPage page)
    {
        if (page == _preview) _preview = null;
        _documents.TabPages.Remove(page);
        page.Dispose();
        UpdateButtons();
    }

    private bool Save(DocumentPage? page)
    {
        if (page is null || !page.Modified) return true;
        if (page.File.ChangedOnDisk(page.FullPath) && MessageBox.Show(this,
                $"«{page.Relative}» ha cambiado en disco desde que lo abriste. ¿Sobrescribirlo con lo que tienes en el editor?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
        if (!Try(page.Save)) return false;
        _status.Text = $"Guardado {page.Relative}.";
        _ = RefreshAsync();
        return true;
    }

    private bool ConfirmClose(IReadOnlyList<DocumentPage> pages)
    {
        var dirty = pages.Where(p => p.Modified).ToList();
        if (dirty.Count == 0) return true;
        var answer = MessageBox.Show(this, "Hay cambios sin guardar en:\n\n" + string.Join("\n", dirty.Select(p => p.Relative)) + "\n\n¿Guardarlos?",
            Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        return answer == DialogResult.No || (answer == DialogResult.Yes && dirty.All(Save));
    }

    private void CloseDocument(DocumentPage? page)
    {
        if (page is not null && ConfirmClose(new[] { page })) Drop(page);
    }

    /// <summary>Al volver a la ventana: lo que otro programa haya cambiado se recarga (preguntando si hay cambios propios).</summary>
    private async Task CheckDiskAsync()
    {
        if (_checking || _busy || !Loading.IsCompleted) return;
        _checking = true;
        try
        {
            foreach (var page in Documents)
            {
                if (!System.IO.File.Exists(page.FullPath) || !page.File.ChangedOnDisk(page.FullPath)) continue;
                if (!page.Modified || MessageBox.Show(this, $"«{page.Relative}» ha cambiado en disco. ¿Recargarlo y perder lo que has escrito?",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    if (Try(page.Reload) && page.Comparing) await ShowDiffAsync(page); // las filas de antes ya no valen
            }
            await RefreshAsync();
        }
        finally { _checking = false; }
    }

    private async Task ToggleCompareAsync()
    {
        if (Current is not { } page) return;
        if (page.Comparing)
        {
            page.ShowCompare(false);
            page.Editor.Focus();
        }
        else if (Save(page)) await ShowDiffAsync(page);
        UpdateButtons();
    }

    private async Task ShowDiffAsync(DocumentPage page)
    {
        try
        {
            var result = await _work.CompareWithHeadAsync(_files.FirstOrDefault(f => f.Path == page.Relative), page.Relative);
            if (page.IsDisposed) return;
            page.ShowCompare(true);
            // Para recuperar bloques del último commit hacen falta los dos textos enteros.
            var head = await _work.HeadFileAsync(_files.FirstOrDefault(f => f.Path == page.Relative), page.Relative);
            page.Head = head is { ReadOnlyReason: null } && page.File.ReadOnlyReason is null && result.Rows.Count > 0 ? head : null;
            if (page.Head is not null) result = await TextMerge.DiffAsync(_git, page.Head.Text, page.Editor.Text);
            if (page.IsDisposed) return;
            page.Compare.AllowCopy(page.Head is not null, false);
            page.Compare.SetRows(result.Rows);
            _findBar.Visible = false;
            _status.Text = result.Note.Length > 0 ? result.Note
                : page.Head is null ? "Izquierda: último commit. Derecha: tu archivo."
                : "Izquierda: último commit. Derecha: tu archivo. ▶ (o Alt+→) recupera un bloque del commit; Ctrl+Z deshace y Ctrl+S guarda.";
        }
        catch (Exception ex) { Warn("No se pudo comparar:\n" + ex.Message); }
        UpdateButtons();
    }

    /// <summary>Deja un bloque como estaba en el último commit. Se hace en el editor: se puede deshacer y falta guardar.</summary>
    private async Task RestoreBlockAsync(DocumentPage page, int first, int last)
    {
        if (page.Head is null) return;
        page.Editor.Text = TextMerge.CopyBlock(page.Head.Text, page.Editor.Text, page.Compare.Rows, first, last, toRight: true);
        await RecompareAsync(page);
    }

    private async Task RecompareAsync(DocumentPage page)
    {
        if (page.Head is null) return;
        page.Compare.AllowCopy(false, false); // hasta que las filas correspondan a lo que hay
        try
        {
            var result = await TextMerge.DiffAsync(_git, page.Head.Text, page.Editor.Text);
            if (page.IsDisposed) return;
            page.Compare.SetRows(result.Rows, keepPlace: true);
            page.Compare.AllowCopy(true, false);
            _status.Text = page.Modified ? "Sin guardar: Ctrl+S guarda y Ctrl+Z deshace." : result.Note;
        }
        catch (Exception ex) { Warn("No se pudo comparar:\n" + ex.Message); }
    }

    // ── Cambios y commit ─────────────────────────────────────────────────────────

    private async Task RefreshAsync()
    {
        try
        {
            var files = await _work.ChangesAsync();
            var branch = await _work.BranchAsync();
            if (IsDisposed) return;
            _files = files;
            Text = $"{RepoName} — {(branch.Length > 0 ? branch : "HEAD suelto")} — Explorador";
            FillChanges();
            ReloadTree();
        }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "No se pudo leer el estado: " + ex.Message; }
    }

    private void FillChanges()
    {
        var selected = _changes.SelectedItems.Count > 0 ? ((FileChange)_changes.SelectedItems[0].Tag!).Path : null;
        _filling = true;
        _changes.BeginUpdate();
        _changes.Items.Clear();
        foreach (var gone in _partial.Keys.Where(k => _files.All(f => f.Path != k)).ToList()) _partial.Remove(gone);
        foreach (var f in _files)
        {
            var item = new ListViewItem(new[] { f.OldPath is null ? f.Path : $"{f.OldPath} → {f.Path}", Word(f) })
            {
                Tag = f, ForeColor = ColorOf(f), ToolTipText = f.Path,
            };
            if (_partial.TryGetValue(f.Path, out var p)) item.SubItems[1].Text = $"{p.Selected.Count} de {p.Patch.Hunks.Count} bloques";
            _changes.Items.Add(item);
            item.Checked = !_unchecked.Contains(f.Path);
            if (f.Path == selected) item.Selected = true;
        }
        _changes.EndUpdate();
        _filling = false;
        _side.TabPages[1].Text = _files.Count > 0 ? $"Cambios ({_files.Count})" : "Cambios";
        UpdateButtons();
    }

    private void OnChecked(ListViewItem item)
    {
        if (_filling || item.Tag is not FileChange f) return;
        if (item.Checked) _unchecked.Remove(f.Path); else _unchecked.Add(f.Path);
        // Marcar o desmarcar el archivo entero olvida la elección de bloques.
        if (_partial.Remove(f.Path)) item.SubItems[1].Text = Word(f);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var page = Current;
        _save.Enabled = _close.Enabled = _compare.Enabled = page is not null;
        _compare.Checked = page?.Comparing == true;
        _prev.Enabled = _next.Enabled = page?.Comparing == true;
        var marked = _files.Count(f => !_unchecked.Contains(f.Path));
        _commit.Enabled = _commitPush.Enabled = !_busy && marked > 0 && _message.Text.Trim().Length > 0;
        _commitPush.Enabled &= _controller is not null;
        _blocks.Enabled = !_busy && _changes.SelectedItems.Count == 1 && _changes.SelectedItems[0].Tag is FileChange { Untracked: false, OldPath: null };
        _discard.Enabled = !_busy && _changes.SelectedItems.Count > 0;
    }

    private async Task OpenSelectedChangeAsync()
    {
        if (_changes.SelectedItems.Count != 1 || _changes.SelectedItems[0].Tag is not FileChange f) return;
        await ShowChangeAsync(f, preview: false);
    }

    private async Task ShowChangeAsync(FileChange f, bool preview)
    {
        if (!System.IO.File.Exists(Path.Combine(_repo, f.Path)))
        {
            if (preview) { _status.Text = "Borrado: doble clic para ver lo que había."; return; }
            // Borrado: solo queda la comparación con lo que había.
            try { new CompareDeletedForm(f.Path, await _work.CompareWithHeadAsync(f, f.Path)).Show(this); }
            catch (Exception ex) { Warn(ex.Message); }
            return;
        }
        if (OpenFile(f.Path, preview) is { Comparing: false, Modified: false } page) await ShowDiffAsync(page);
    }

    private async Task ChooseBlocksAsync()
    {
        if (_changes.SelectedItems.Count != 1 || _changes.SelectedItems[0].Tag is not FileChange f) return;
        if (Documents.FirstOrDefault(p => p.Relative == f.Path) is { } open && !Save(open)) return;
        FilePatch? patch;
        try { patch = await _work.PatchAsync(f); }
        catch (Exception ex) { Warn(ex.Message); return; }
        if (patch is null) { Warn("Este archivo solo se puede incluir entero (es nuevo, borrado, binario o está en conflicto)."); return; }

        var before = _partial.TryGetValue(f.Path, out var p) ? p.Selected : Enumerable.Range(0, patch.Hunks.Count).ToHashSet();
        using var dlg = new HunkDialog(patch, before);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var chosen = dlg.Selected;
        if (chosen.Count == 0) _unchecked.Add(f.Path); else _unchecked.Remove(f.Path);
        if (chosen.Count > 0 && chosen.Count < patch.Hunks.Count) _partial[f.Path] = (patch, chosen);
        else _partial.Remove(f.Path);
        FillChanges();
    }

    private async Task CommitAsync(bool push)
    {
        var dirty = Documents.Where(p => p.Modified).ToList();
        if (dirty.Count > 0)
        {
            if (MessageBox.Show(this, "Hay archivos sin guardar. Se guardarán antes del commit.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK
                || !dirty.All(Save)) return;
            // Lo guardado puede haber cambiado los bloques elegidos.
            foreach (var page in dirty)
                if (_partial.Remove(page.Relative)) { Warn($"Has guardado cambios en «{page.Relative}»: vuelve a elegir sus bloques."); await RefreshAsync(); return; }
            await RefreshAsync();
        }

        var marked = _files.Where(f => !_unchecked.Contains(f.Path)).ToList();
        var whole = marked.Where(f => !_partial.ContainsKey(f.Path)).ToList();
        var partial = marked.Where(f => _partial.ContainsKey(f.Path))
            .Select(f => (_partial[f.Path].Patch, (IReadOnlyList<int>)_partial[f.Path].Selected.ToList())).ToList();

        _busy = true;
        UpdateButtons();
        _status.Text = "Haciendo el commit…";
        try
        {
            var outcome = await _work.CommitAsync(whole, partial, _message.Text);
            if (!outcome.Ok) { _status.Text = ""; Warn(outcome.Message); return; }
            _message.Clear();
            _partial.Clear();
            _status.Text = outcome.Message;
            ActivityLog.Success(RepoName, "✓ " + outcome.Message);
            if (push) await PushAsync(outcome.Message);
            else if (_controller is not null) await _controller.CheckRepoAsync(_repo);
        }
        catch (Exception ex) { Warn(ex.Message); }
        finally
        {
            _busy = false;
            await RefreshAsync();
            foreach (var page in Documents.Where(p => p.Comparing)) await ShowDiffAsync(page);
        }
    }

    private async Task PushAsync(string done)
    {
        if (_controller is null) return;
        _status.Text = "Subiendo…";
        await _controller.CheckRepoAsync(_repo);
        var result = _controller.Results.FirstOrDefault(r => r.Path.Equals(_repo, StringComparison.OrdinalIgnoreCase));
        var outcome = result is { Remotes.Count: > 1 }
            ? await _controller.PushToAsync(_repo, result.Remotes.Where(x => x.Included && x.Behind == 0).Select(x => x.Name).ToList())
            : await _controller.PushAsync(_repo);
        _status.Text = outcome.Ok ? $"{done}   {outcome.Message.Replace('\n', ' ')}" : done;
        if (!outcome.Ok) Warn("El commit está hecho, pero no se ha podido subir:\n\n" + outcome.Message);
    }

    private async Task DiscardAsync()
    {
        var files = _changes.SelectedItems.Cast<ListViewItem>().Select(i => (FileChange)i.Tag!).ToList();
        if (files.Count == 0) return;
        if (MessageBox.Show(this, $"Se quitarán los cambios de:\n\n{string.Join("\n", files.Take(15).Select(f => f.Path))}\n\nQuedan guardados en el stash, de donde se pueden recuperar. ¿Continuar?",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        foreach (var page in Documents.Where(p => files.Any(f => f.Path == p.Relative)))
            if (!Save(page)) return; // así lo escrito también queda en el stash
        var outcome = await new WorkingTree(_git, _repo).DiscardAsync(files);
        _status.Text = outcome.Message;
        if (!outcome.Ok) Warn(outcome.Message);
        foreach (var page in Documents)
            if (!System.IO.File.Exists(page.FullPath)) Drop(page);
            else if (page.File.ChangedOnDisk(page.FullPath)) { page.ShowCompare(false); Try(page.Reload); }
        await RefreshAsync();
        if (_controller is not null) await _controller.CheckRepoAsync(_repo);
    }

    // ── Buscar en el repositorio ─────────────────────────────────────────────────

    public async Task SearchAsync(string? text = null)
    {
        if (text is not null) _query.Text = text;
        if (_query.Text.Length == 0) return;
        _status.Text = "Buscando…";
        try
        {
            var hits = await _work.SearchAsync(_query.Text);
            _hits.BeginUpdate();
            _hits.Items.Clear();
            foreach (var hit in hits)
                _hits.Items.Add(new ListViewItem(new[] { hit.Path, hit.Line.ToString(), hit.Text.Length > 300 ? hit.Text[..300] : hit.Text }) { Tag = hit, ToolTipText = hit.Path });
            _hits.EndUpdate();
            _status.Text = hits.Count == 0 ? "No se ha encontrado nada." : hits.Count == 500 ? "Se enseñan las primeras 500 coincidencias." : $"{hits.Count} coincidencia(s).";
        }
        catch (Exception ex) { _status.Text = "No se pudo buscar: " + ex.Message; }
    }

    public void ShowTab(int index) => _side.SelectedIndex = index;

    public async Task CompareCurrentAsync()
    {
        if (Current is { } d) await ShowDiffAsync(d);
    }

    private void Warn(string text) => MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
        {
            Warn(ex.Message);
            return false;
        }
    }
}

/// <summary>Elegir qué bloques de un archivo entran en el commit.</summary>
public sealed class HunkDialog : ThemedForm
{
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly SideBySideView _view = new() { Dock = DockStyle.Fill };

    public HashSet<int> Selected => _list.CheckedIndices.Cast<int>().ToHashSet();

    public HunkDialog(FilePatch patch, IReadOnlySet<int> selected)
    {
        Text = "Bloques del commit — " + patch.Path;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1000, 600);
        MinimumSize = new Size(700, 400);
        ShowInTaskbar = false;

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_view);
        var ok = DialogKit.Btn("Aceptar", DialogResult.OK);
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(split);
        Controls.Add(new Label { Text = "Marca los bloques que entran en el commit. Lo demás sigue en el archivo, pendiente.", Dock = DockStyle.Top, Height = 28, Padding = new Padding(8, 6, 0, 0) });
        Controls.Add(DialogKit.Buttons(cancel, ok));

        Menus.Attach(_list, menu => menu.AddChecks(_list));
        for (var i = 0; i < patch.Hunks.Count; i++)
            _list.Items.Add($"Bloque {i + 1}:  {patch.Hunks[i].Header}", selected.Contains(i));
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_list.SelectedIndex >= 0) _view.SetRows(TextDiff.FromUnified(patch.Header + patch.Hunks[_list.SelectedIndex].Preview + "\n", titles: false));
        };
        Shown += (_, _) => { split.SplitterDistance = LogicalToDeviceUnits(260); if (_list.Items.Count > 0) _list.SelectedIndex = 0; };
    }
}

/// <summary>Lo que había en un archivo borrado.</summary>
public sealed class CompareDeletedForm : ThemedForm
{
    public CompareDeletedForm(string path, FileComparison comparison)
    {
        Text = "Borrado — " + path;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 560);
        var view = new SideBySideView { Dock = DockStyle.Fill };
        Controls.Add(view);
        Shown += (_, _) => view.SetRows(comparison.Rows);
    }
}

/// <summary>Pide un nombre.</summary>
internal static class NameDialog
{
    public static string? Ask(IWin32Window owner, string title, string label, string value)
    {
        using var form = new NameForm();
        DialogKit.Setup(form, title, new Size(440, 130));
        var box = new TextBox { Text = value, Left = 12, Top = 36, Width = 416 };
        var ok = DialogKit.Btn("Aceptar", DialogResult.OK);
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        form.Controls.Add(new Label { Text = label, Left = 12, Top = 12, AutoSize = true });
        form.Controls.Add(box);
        form.Controls.Add(DialogKit.Buttons(cancel, ok));
        return form.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }

    private sealed class NameForm : ThemedForm { }
}
#endif
