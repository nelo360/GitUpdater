using System.Diagnostics;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>A qué commit apunta una fila. <paramref name="Explored"/> = dirección que se está explorando, no un repositorio propio.</summary>
public sealed record CommitRef(string Repo, string Hash, string? ExploredUrl = null, string? TagName = null);

/// <summary>Lo que se puede hacer con una lista de commits, igual en toda la aplicación.</summary>
public static class CommitLinks
{
    /// <summary>Doble clic o Enter abre el commit de la fila; mantener pulsado o Espacio lo previsualiza.</summary>
    /// <param name="changed">Se llama si desde la ventana se creó una rama o un tag.</param>
    public static void Attach(ListView list, GitRunner git, Func<ListViewItem, CommitRef?> of, Action? changed = null)
    {
        CommitPeek.Attach(list, git, of);
        list.ItemActivate += (_, _) =>
        {
            if (ItemOf(list) is { } item && of(item) is { } commit && Open(list.FindForm()!, git, commit)) changed?.Invoke();
        };
        Menus.Attach(list, menu => Fill(menu, list, git, of, changed));
    }

    private static void Fill(ContextMenuStrip menu, ListView list, GitRunner git, Func<ListViewItem, CommitRef?> of, Action? changed)
    {
        var chosen = list.SelectedIndices.Cast<int>().Select(i => of(list.Items[i])).OfType<CommitRef>().ToList();
        if (chosen.Count == 0) return;
        var commit = chosen[0];
        var form = list.FindForm()!;
        var tag = commit.TagName is not null;

        if (chosen.Count == 1) menu.Add(tag ? "Abrir el tag" : "Abrir el commit", () => { if (Open(form, git, commit)) changed?.Invoke(); });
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
    public static bool Open(IWin32Window owner, GitRunner git, CommitRef commit)
    {
        if (commit.TagName is not null)
        {
            using var tag = new TagForm(git, commit);
            tag.ShowDialog(owner);
            return tag.Changed;
        }
        using var form = new CommitForm(git, commit);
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
    private readonly CommitRef _commit;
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

    public CommitForm(GitRunner git, CommitRef commit)
    {
        _git = git;
        _commit = commit;
        Text = "Commit";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(1080, 680);
        MinimumSize = new Size(720, 440);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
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
        Shown += (_, _) => Loading = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var d = await new CommitInspector(_git, _commit.Repo).ReadAsync(_commit.Hash);
            var url = _commit.ExploredUrl;
            if (url is null && await new RepoSetup(_git).GetRemoteAsync(_commit.Repo) is { } remote) url = remote.Url;
            if (IsDisposed) return;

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
        catch (Exception ex) { if (!IsDisposed) { _subject.Text = "No se pudo leer el commit."; _diff.Text = ex.Message; } }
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
