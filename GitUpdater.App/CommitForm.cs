using System.Diagnostics;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>A qué commit apunta una fila. <paramref name="Explored"/> = dirección que se está explorando, no un repositorio propio.</summary>
public sealed record CommitRef(string Repo, string Hash, string? ExploredUrl = null, string? TagName = null);

/// <summary>Lo que se puede hacer con una lista de commits, igual en toda la aplicación.</summary>
public static class CommitLinks
{
    /// <summary>Cuántos commits se cargan a cada lado del que se abre, para moverse por ellos.</summary>
    private const int Reach = 150;

    /// <summary>Doble clic o Enter abre el commit de la fila; mantener pulsado o Espacio lo previsualiza.</summary>
    /// <param name="changed">Se llama si desde la ventana se creó una rama o un tag.</param>
    /// <param name="around">
    /// Por qué commits se puede navegar al abrir una fila. Sin él, los de las demás filas de la lista.
    /// </param>
    public static void Attach(ListView list, GitRunner git, Func<ListViewItem, CommitRef?> of, Action? changed = null,
        Func<ListViewItem, Task<IReadOnlyList<CommitRef>>>? around = null)
    {
        async Task OpenRow()
        {
            if (ItemOf(list) is not { } item || of(item) is not { } commit) return;
            var others = around is null || commit.TagName is not null ? Around(list, of) : await around(item);
            if (!list.IsDisposed && Open(list.FindForm()!, git, commit, others)) changed?.Invoke();
        }
        CommitPeek.Attach(list, git, of);
        list.ItemActivate += async (_, _) => await OpenRow();
        Menus.Attach(list, menu => Fill(menu, list, git, of, changed, OpenRow));
    }

    /// <summary>Los commits de las filas cercanas a la seleccionada, en el orden de la lista.</summary>
    public static IReadOnlyList<CommitRef> Around(ListView list, Func<ListViewItem, CommitRef?> of)
    {
        if (list.SelectedIndices.Count == 0) return Array.Empty<CommitRef>();
        var at = list.SelectedIndices[0];
        var count = list.VirtualMode ? list.VirtualListSize : list.Items.Count;
        var first = Math.Max(0, at - Reach);
        return Enumerable.Range(first, Math.Min(count, at + Reach + 1) - first)
            .Select(i => of(list.Items[i])).OfType<CommitRef>().Where(c => c.TagName is null).ToList();
    }

    private static void Fill(ContextMenuStrip menu, ListView list, GitRunner git, Func<ListViewItem, CommitRef?> of, Action? changed, Func<Task> open)
    {
        var chosen = list.SelectedIndices.Cast<int>().Select(i => of(list.Items[i])).OfType<CommitRef>().ToList();
        if (chosen.Count == 0) return;
        var commit = chosen[0];
        var form = list.FindForm()!;
        var tag = commit.TagName is not null;

        if (chosen.Count == 1) menu.Add(tag ? "Abrir el tag" : "Abrir el commit", open);
        menu.Add(chosen.Count == 1 ? "Copiar hash" : $"Copiar los {chosen.Count} hashes", async () =>
        {
            var hashes = new List<string>();
            foreach (var c in chosen)
            {
                var full = await git.RunAsync(c.Repo, new[] { "rev-parse", c.Hash + "^{commit}" });
                hashes.Add(full.Ok ? full.Text : c.Hash);
            }
            Menus.Put(string.Join(Environment.NewLine, hashes));
        });
        if (chosen.Count > 1) return;
        menu.Add("Copiar mensaje", async () => Menus.Put((await git.RunAsync(commit.Repo, new[] { "log", "-1", "--format=%B", commit.Hash, "--" })).Text));
        menu.Add("Abrir en la web", async () =>
        {
            var url = commit.ExploredUrl ?? (await new RepoSetup(git).GetRemoteAsync(commit.Repo))?.Url;
            var full = (await git.RunAsync(commit.Repo, new[] { "rev-parse", commit.Hash + "^{commit}" })).Text;
            if (url is null || RemoteUrl.ToWebUrl(url) is not { } web) { DialogKit.Warn(form, "El remoto de este repositorio no tiene página web."); return; }
            Process.Start(new ProcessStartInfo(RemoteUrl.CommitPage(web, full)) { UseShellExecute = true });
        });

        if (commit.ExploredUrl is not null) return;
        menu.Add("Crear rama desde aquí…", async () => { if (await CreateAsync(form, git, commit, tag: false)) changed?.Invoke(); });
        if (!tag) menu.Add("Crear tag aquí…", async () => { if (await CreateAsync(form, git, commit, tag: true)) changed?.Invoke(); });
    }

    private static async Task<bool> CreateAsync(Form owner, GitRunner git, CommitRef commit, bool tag)
    {
        var refs = new RefManager(git, commit.Repo);
        var remotes = await refs.RemotesAsync();
        var remote = remotes.Contains("origin") ? "origin" : remotes.FirstOrDefault();
        using var dlg = new NewRefDialog(tag, false, "", commit.Hash, new[] { commit.Hash }, remote);
        if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
        var outcome = tag
            ? await refs.CreateTagAsync(dlg.RefName, dlg.From, dlg.Message, dlg.Extra ? remote : null)
            : await refs.CreateBranchAsync(dlg.RefName, dlg.From, dlg.Extra);
        DialogKit.Warn(owner, outcome.Message);
        return outcome.Ok;
    }

    private static ListViewItem? ItemOf(ListView list) =>
        list.SelectedIndices.Count > 0 ? list.Items[list.SelectedIndices[0]] : null;

    /// <summary>Abre la ventana del commit (o del tag, si la fila es un tag). Devuelve true si desde ella se cambió algo.</summary>
    public static bool Open(IWin32Window owner, GitRunner git, CommitRef commit, IReadOnlyList<CommitRef>? around = null)
    {
        if (commit.TagName is not null)
        {
            using var tag = new TagForm(git, commit);
            tag.ShowDialog(owner);
            return tag.Changed;
        }
        using var form = new CommitForm(git, commit, around);
        form.ShowDialog(owner);
        return form.Changed;
    }
}

/// <summary>Lista en la que Enter abre la fila en lugar de pulsar el botón por defecto del cuadro.</summary>
public sealed class CommitList : ListView
{
    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);
}

/// <summary>Un commit: quién, cuándo, el mensaje completo, dónde está y los cambios archivo por archivo.</summary>
public sealed class CommitForm : ThemedForm
{
    private readonly GitRunner _git;
    private CommitRef _commit;
    private readonly List<CommitRef> _around;
    private int _at;
    private readonly Button _newer = DialogKit.Btn("▲ Más nuevo");
    private readonly Button _older = DialogKit.Btn("▼ Más antiguo");
    private readonly ComboBox _jump = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(8, 5, 8, 0), MaxDropDownItems = 20 };
    private readonly Label _position = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
    private readonly Label _subject = new() { Dock = DockStyle.Top, Height = 26, AutoEllipsis = true, UseMnemonic = false, Padding = new Padding(8, 6, 8, 0) };
    private readonly Label _meta = new() { Dock = DockStyle.Top, Height = 22, AutoEllipsis = true, UseMnemonic = false, Padding = new Padding(8, 2, 8, 0), ForeColor = SystemColors.GrayText };
    private readonly LinkLabel _refs = new() { Dock = DockStyle.Top, Height = 22, AutoEllipsis = true, UseMnemonic = false, Padding = new Padding(8, 2, 8, 0) };
    private readonly TextBox _message = new() { Dock = DockStyle.Top, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 72, BackColor = SystemColors.Window };
    private readonly ListView _files = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    private readonly RichTextBox _diff = new() { Dock = DockStyle.Fill, ReadOnly = true, WordWrap = false, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, DetectUrls = false };
    private readonly Button _copy = DialogKit.Btn("Copiar hash");
    private readonly Button _web = DialogKit.Btn("Abrir en la web");
    private readonly Button _branch = DialogKit.Btn("Crear rama aquí…");
    private readonly Button _tag = DialogKit.Btn("Crear tag aquí…");
    private readonly Button _compare = DialogKit.Btn("Comparar con la actual…");

    private readonly Splitter _grip = new() { Dock = DockStyle.Top, Height = 6, MinSize = 40, MinExtra = 160, Cursor = Cursors.HSplit };

    /// <summary>El alto que el usuario dejó la última vez (0 = según el mensaje).</summary>
    public static int PreferredMessageHeight { get; set; }
    public static Action<int>? MessageHeightChosen { get; set; }

#if FULL
    private readonly SideBySideSwitch _side;
#endif
    private CommitDetails? _details;
    private string? _webUrl;

    /// <summary>Se ha creado una rama o un tag, o se ha traído un commit.</summary>
    public bool Changed { get; private set; }

    /// <summary>Termina cuando se ha cargado el commit.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <param name="around">Los commits entre los que se puede navegar, del más nuevo al más antiguo.</param>
    public CommitForm(GitRunner git, CommitRef commit, IReadOnlyList<CommitRef>? around = null)
    {
        _git = git;
        _commit = commit;
        _around = around?.ToList() ?? new();
        _at = _around.FindIndex(c => c.Repo == commit.Repo && (c.Hash.StartsWith(commit.Hash) || commit.Hash.StartsWith(c.Hash)));
        if (_at < 0) _around.Clear();
        Text = "Commit";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(1080, 680);
        MinimumSize = new Size(720, 440);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Alt && e.KeyCode is Keys.Up or Keys.Down)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = GoAsync(_at + (e.KeyCode == Keys.Up ? -1 : 1));
            }
        };
        _subject.Font = new Font(Font, FontStyle.Bold);
        _subject.Text = "Leyendo…";

        _files.Columns.Add("Archivo", 230);
        _files.Columns.Add("+", 45, HorizontalAlignment.Right);
        _files.Columns.Add("−", 45, HorizontalAlignment.Right);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
        split.Panel1.Controls.Add(_files);
        split.Panel2.Controls.Add(_diff);
#if FULL
        _side = new SideBySideSwitch(_diff);
#endif
        HandleCreated += (_, _) => split.SplitterDistance = 345;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
        bar.Controls.AddRange(new Control[] { _copy, _web, _branch, _tag, _compare });
        _branch.Visible = _tag.Visible = _compare.Visible = commit.ExploredUrl is null;
        foreach (Button b in bar.Controls) b.Enabled = false;
#if FULL
        bar.Controls.Add(_side.Box);
#endif

        Controls.Add(split);
        Controls.Add(_grip);
        Controls.Add(_message);
        Controls.Add(_refs);
        Controls.Add(_meta);
        Controls.Add(_subject);
        Controls.Add(bar);
        if (_around.Count > 1) Controls.Add(Navigation());

        _grip.SplitterMoved += (_, _) =>
        {
            PreferredMessageHeight = _message.Height;
            MessageHeightChosen?.Invoke(_message.Height);
        };
        Menus.Attach(_files, menu =>
        {
            if (_files.SelectedItems.Count == 0 || _files.SelectedItems[0].Tag is not CommitFile file) return;
            if (_commit.ExploredUrl is null) menu.AddFile(_commit.Repo, file.Path);
            else menu.Copy("Copiar ruta dentro del repositorio", file.Path);
        });
        _files.SelectedIndexChanged += (_, _) => ShowFile();
        _refs.LinkClicked += (_, e) => Changed |= CommitLinks.Open(this, _git, _commit with { TagName = (string)e.Link!.LinkData! });
        _copy.Click += (_, _) => Clipboard.SetText(_details!.Hash);
        _web.Click += (_, _) => Process.Start(new ProcessStartInfo(RemoteUrl.CommitPage(_webUrl!, _details!.Hash)) { UseShellExecute = true });
        _branch.Click += async (_, _) => await CreateAsync(tag: false);
        _tag.Click += async (_, _) => await CreateAsync(tag: true);
        _compare.Click += async (_, _) => await CompareAsync();
        Shown += async (_, _) =>
        {
            Loading = LoadAsync();
            await NameOthersAsync();
        };
    }

    private Control Navigation()
    {
        var nav = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(8, 6, 8, 0) };
        nav.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        nav.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        nav.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        nav.Controls.Add(_newer, 0, 0);
        nav.Controls.Add(_older, 1, 0);
        nav.Controls.Add(_jump, 2, 0);
        nav.Controls.Add(_position, 3, 0);
        new ToolTip().SetToolTip(_newer, "Alt + ↑");
        new ToolTip().SetToolTip(_older, "Alt + ↓");
        foreach (var c in _around) _jump.Items.Add(c.Hash);
        _newer.Click += async (_, _) => await GoAsync(_at - 1);
        _older.Click += async (_, _) => await GoAsync(_at + 1);
        _jump.SelectionChangeCommitted += async (_, _) => await GoAsync(_jump.SelectedIndex);
        ShowPosition();
        return nav;
    }

    private void ShowPosition()
    {
        _newer.Enabled = _at > 0;
        _older.Enabled = _at < _around.Count - 1;
        _jump.SelectedIndex = _at;
        _position.Text = $"{_at + 1} de {_around.Count}";
    }

    /// <summary>Pone el mensaje junto a cada hash en el desplegable.</summary>
    private async Task NameOthersAsync()
    {
        if (_around.Count < 2) return;
        var many = _around.Select(c => c.Repo).Distinct().Count() > 1;
        foreach (var group in _around.Select((c, i) => (Commit: c, Index: i)).GroupBy(x => x.Commit.Repo))
        {
            var log = await _git.RunAsync(group.Key, new[] { "log", "--no-walk=unsorted", "--format=%H%x1f%s" }.Concat(group.Select(x => x.Commit.Hash)).Append("--"));
            if (IsDisposed) return;
            var subjects = log.Lines.Select(l => l.Split('\u001f', 2)).Where(p => p.Length == 2).ToList();
            foreach (var (commit, index) in group)
            {
                if (subjects.FirstOrDefault(p => p[0].StartsWith(commit.Hash)) is not { } found) continue;
                _jump.Items[index] = $"{found[0][..7]}  {(many ? Shell.Name(commit.Repo) + ": " : "")}{found[1]}";
            }
        }
        if (!IsDisposed) _jump.SelectedIndex = _at; // cambiar un elemento quita la selección
    }

    /// <summary>Pasa a otro commit de la lista en la misma ventana.</summary>
    public async Task GoAsync(int index)
    {
        if (index < 0 || index >= _around.Count || index == _at) return;
        _at = index;
        _commit = _around[index];
        ShowPosition();
        _details = null;
        foreach (var b in new[] { _copy, _web, _branch, _tag, _compare }) b.Enabled = false;
        _subject.Text = "Leyendo…";
        _meta.Text = _message.Text = "";
        _refs.Text = "";
        _refs.Links.Clear();
        _files.Items.Clear();
        _diff.Clear();
#if FULL
        _side.Show("");
#endif
        await (Loading = LoadAsync());
    }

    private async Task LoadAsync()
    {
        var commit = _commit;
        try
        {
            var d = await new CommitInspector(_git, commit.Repo).ReadAsync(commit.Hash);
            var url = commit.ExploredUrl;
            if (url is null && await new RepoSetup(_git).GetRemoteAsync(commit.Repo) is { } remote) url = remote.Url;
            if (IsDisposed || commit != _commit) return; // entretanto se ha pasado a otro

            _details = d;
            _webUrl = url is null ? null : RemoteUrl.ToWebUrl(url);
            Text = $"Commit {d.ShortHash} — {_commit.ExploredUrl ?? Shell.Name(_commit.Repo)}";
            _subject.Text = d.Subject;
            _meta.Text = $"{d.Author} <{d.Email}>  ·  {d.Date.LocalDateTime:dd/MM/yyyy HH:mm}  ·  {d.ShortHash}" + (d.IsMerge ? "  ·  fusión" : "");
            ShowWhere(d);
            _message.Text = d.Message.ReplaceLineEndings(Environment.NewLine);
            _message.Select(0, 0);
            FitMessage();

            foreach (var file in d.Files)
                _files.Items.Add(new ListViewItem(new[] { file.Path, "+" + file.Added, "−" + file.Removed }) { Tag = file });
            if (_files.Items.Count > 0) _files.Items[0].Selected = true;
            else _diff.Text = "Este commit no cambia ningún archivo.";
            ShowFile();

            _copy.Enabled = true;
            _web.Enabled = _webUrl is not null && (d.Pushed != false || _commit.ExploredUrl is not null);
            _branch.Enabled = _tag.Enabled = _compare.Enabled = true;
        }
        catch (Exception ex) { if (!IsDisposed && commit == _commit) { _subject.Text = "No se pudo leer el commit."; _diff.Text = ex.Message; } }
    }

    /// <summary>Alto elegido por el usuario o, si no ha elegido, el que pide el mensaje sin comerse los cambios.</summary>
    private void FitMessage()
    {
        var wanted = PreferredMessageHeight;
        if (wanted == 0)
        {
            var width = Math.Max(100, _message.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
            var text = TextRenderer.MeasureText(_message.Text, _message.Font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            wanted = Math.Clamp(text.Height + 12, 72, ClientSize.Height * 2 / 5);
        }
        _message.Height = Math.Clamp(wanted, 40, Math.Max(40, ClientSize.Height - 260));
    }

    private string Where(CommitDetails d)
    {
        static string Few(IReadOnlyList<string> names) =>
            names.Count == 0 ? "ninguno" : string.Join(", ", names.Take(6)) + (names.Count > 6 ? $" y {names.Count - 6} más" : "");

        var state = _commit.ExploredUrl is not null ? "" : d.Pushed switch { true => "✓ Subido  ·  ", false => "↑ Sin subir  ·  ", _ => "Sin remoto  ·  " };
        return $"{state}Ramas: {Few(d.Branches)}  ·  Tags: {Few(d.Tags)}";
    }

    /// <summary>La línea de ramas y tags; cada tag se puede pulsar.</summary>
    private void ShowWhere(CommitDetails d)
    {
        _refs.Text = Where(d);
        _refs.Links.Clear();
        var at = _refs.Text.IndexOf("Tags: ", StringComparison.Ordinal) + "Tags: ".Length;
        foreach (var tag in d.Tags.Take(6))
        {
            _refs.Links.Add(at, tag.Length, tag);
            at += tag.Length + 2;
        }
        // Sin ningún enlace, LinkLabel pintaría todo el texto como uno.
        if (d.Tags.Count == 0) _refs.LinkArea = new LinkArea(0, 0);
    }

    private void ShowFile()
    {
        if (_files.SelectedItems.Count == 0 || _files.SelectedItems[0].Tag is not CommitFile file) return;
        _diff.Rtf = DiffReader.ToRtf(file.Patch, Theming.Current);
        _diff.Select(0, 0);
#if FULL
        _side.Show(file.Patch);
#endif
    }

    private async Task CreateAsync(bool tag)
    {
        var refs = new RefManager(_git, _commit.Repo);
        var remotes = await refs.RemotesAsync();
        var remote = remotes.Contains("origin") ? "origin" : remotes.FirstOrDefault();
        using var dlg = new NewRefDialog(tag, false, "", _details!.ShortHash, new[] { _details.ShortHash }, remote);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var outcome = tag
            ? await refs.CreateTagAsync(dlg.RefName, dlg.From, dlg.Message, dlg.Extra ? remote : null)
            : await refs.CreateBranchAsync(dlg.RefName, dlg.From, dlg.Extra);
        Changed = true;
        MessageBox.Show(this, outcome.Message, "GitUpdater", MessageBoxButtons.OK, outcome.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        if (IsDisposed) return;
        _files.Items.Clear();
        await LoadAsync();
    }

    private async Task CompareAsync()
    {
        var refs = new RefManager(_git, _commit.Repo);
        var current = (await refs.BranchesAsync()).FirstOrDefault(b => b.Current)?.Full ?? "HEAD";
        using var dlg = new CompareForm(refs, current, _details!.ShortHash);
        dlg.ShowDialog(this);
        Changed |= dlg.Changed;
    }
}
