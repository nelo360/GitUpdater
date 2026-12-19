using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Ramas y tags de un repositorio: crear, copiar, borrar, subir y cambiar de rama.</summary>
public sealed class RefsForm : ThemedForm
{
    private readonly RefManager _refs;

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly ListView _branches = NewList();
    private readonly ListView _tags = NewList();
    private readonly Button _new = DialogKit.Btn("Nueva rama…");
    private readonly Button _copy = DialogKit.Btn("Clonar…");
    private readonly Button _switch = DialogKit.Btn("Cambiar a esta rama");
    private readonly Button _compare = DialogKit.Btn("Comparar…");
    private readonly Button _push = DialogKit.Btn("Subir…");
    private readonly Button _merge = DialogKit.Btn("Fusionar en la actual…");
    private readonly Button _delete = DialogKit.Btn("Borrar…");
    private readonly Button _cleanup = DialogKit.Btn("Limpiar fusionadas…");
    private readonly Button _fetch = DialogKit.Btn("Consultar el servidor");
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0), AutoEllipsis = true };

    private readonly CancellationTokenSource _closing = new();
    private List<string> _remotes = new();
    private HashSet<string>? _serverTags;
    private bool _busy, _writing;

    /// <summary>Se ha cambiado algo: conviene volver a comprobar el repositorio.</summary>
    public bool Changed { get; private set; }

    /// <summary>Termina cuando se ha cargado lo que se pidió al abrir la ventana.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public RefsForm(RefManager refs)
    {
        _refs = refs;
        Text = $"{Shell.Shorten(refs.Repo)} — Ramas y tags";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(1120, 520);
        MinimumSize = new Size(720, 360);

        Columns(_branches, ("Rama", 240), ("Dónde", 90), ("Sigue a", 160), ("Fecha", 120), ("Último commit", 300));
        Columns(_tags, ("Tag", 200), ("En el servidor", 110), ("Commit", 80), ("Fecha", 120), ("Mensaje", 390));
        var branchPage = new TabPage("Ramas");
        branchPage.Controls.Add(_branches);
        var tagPage = new TabPage("Tags");
        tagPage.Controls.Add(_tags);
        _tabs.TabPages.Add(branchPage);
        _tabs.TabPages.Add(tagPage);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 4) };
        bar.Controls.AddRange(new Control[] { _new, _copy, _switch, _merge, _compare, _push, _delete, _cleanup, _fetch });
        Controls.Add(_tabs);
        Controls.Add(_status);
        Controls.Add(bar);

        _tabs.SelectedIndexChanged += (_, _) => UpdateButtons();
        _branches.SelectedIndexChanged += (_, _) => UpdateButtons();
        _tags.SelectedIndexChanged += (_, _) => UpdateButtons();
        _new.Click += async (_, _) => await CreateAsync(null);
        _copy.Click += async (_, _) => await CreateAsync(Selected);
        _switch.Click += async (_, _) => await SwitchAsync();
        _merge.Click += async (_, _) => await MergeAsync();
        _compare.Click += async (_, _) => await CompareAsync();
        _push.Click += async (_, _) => await PushAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _cleanup.Click += async (_, _) => await CleanupAsync();
        _fetch.Click += (_, _) => Loading = LoadAsync(fetch: true);
        foreach (var list in new[] { _branches, _tags })
            CommitLinks.Attach(list, refs.Runner, i => new CommitRef(refs.Repo, ((GitRef)i.Tag!).Hash, TagName: list == _tags ? ((GitRef)i.Tag!).Name : null), () => { Changed = true; Loading = LoadAsync(fetch: false); });
        Shown += (_, _) => Loading = LoadAsync(fetch: true);
        FormClosing += (_, e) =>
        {
            // Cerrar a medias de un borrado o un push lo cortaría sin saber cómo ha quedado.
            if (_writing && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        };
        FormClosed += (_, _) => _closing.Cancel();
        UpdateButtons();
    }

    private bool OnTags => _tabs.SelectedIndex == 1;
    private GitRef? Selected => (OnTags ? _tags : _branches).SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.Tag as GitRef;
    private string? DefaultRemote => _remotes.Contains("origin") ? "origin" : _remotes.FirstOrDefault();
    private static IEnumerable<GitRef> RefsOf(ListView list) => list.Items.Cast<ListViewItem>().Select(i => (GitRef)i.Tag!);

    private static ListView NewList() => new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };

    private static void Columns(ListView list, params (string Name, int Width)[] columns)
    {
        foreach (var (name, width) in columns) list.Columns.Add(name, width);
    }

    private void UpdateButtons()
    {
        var r = Selected;
        var local = r is { Remote: null };
        _new.Text = OnTags ? "Nuevo tag…" : "Nueva rama…";
        _new.Enabled = _fetch.Enabled = _cleanup.Enabled = !_busy;
        _cleanup.Visible = !OnTags;
        _copy.Enabled = !_busy && r is not null;
        _switch.Visible = _merge.Visible = _compare.Visible = !OnTags;
        _merge.Enabled = _compare.Enabled = !_busy && r is { Current: false };
        _switch.Enabled = !_busy && local && r is { Current: false };
        _push.Enabled = !_busy && local && DefaultRemote is not null;
        _delete.Enabled = !_busy && r is { Current: false };
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _busy = busy;
        UseWaitCursor = busy;
        if (status is not null) _status.Text = status;
        UpdateButtons();
    }

    private async Task LoadAsync(bool fetch)
    {
        SetBusy(true, fetch ? "Consultando el servidor…" : "Leyendo…");
        try
        {
            var note = "";
            _remotes = await _refs.RemotesAsync(_closing.Token);
            await ReadAsync();
            if (fetch && DefaultRemote is { } remote)
            {
                var fetched = await _refs.FetchAsync(_closing.Token);
                if (!fetched.Ok) note = "⚠ No se pudo consultar el servidor: se muestra lo último que se descargó.";
                _serverTags = await _refs.RemoteTagsAsync(remote, _closing.Token);
                await ReadAsync();
            }
            if (IsDisposed) return;
            _status.Text = note.Length > 0 ? note : $"{_branches.Items.Count} ramas, {_tags.Items.Count} tags.";
        }
        catch (OperationCanceledException) { /* se cerró la ventana */ }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "✗ " + ex.Message.Replace('\n', ' '); }
        finally { if (!IsDisposed) SetBusy(false); }
    }

    private async Task ReadAsync()
    {
        var branches = await _refs.BranchesAsync(_closing.Token);
        var tags = await _refs.TagsAsync(_closing.Token);
        if (IsDisposed) return;
        Fill(_branches, branches.OrderBy(b => b.Remote is not null).ThenBy(b => b.Full, StringComparer.OrdinalIgnoreCase), b =>
            new[] { (b.Current ? "● " : "") + b.Full, b.Remote is null ? "local" : "servidor", b.Upstream, Date(b), b.Subject });
        Fill(_tags, tags, t =>
            new[] { t.Name, _serverTags is null ? "?" : _serverTags.Contains(t.Name) ? "sí" : "no", t.Hash, Date(t), t.Subject });
    }

    private static string Date(GitRef r) => r.Date?.ToString("dd/MM/yyyy HH:mm") ?? "";

    private static void Fill(ListView list, IEnumerable<GitRef> refs, Func<GitRef, string[]> cells)
    {
        var selected = (list.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.Tag as GitRef)?.Full;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var r in refs)
        {
            var item = new ListViewItem(cells(r)) { Tag = r };
            if (r.Current) item.Font = new Font(list.Font, FontStyle.Bold);
            list.Items.Add(item);
            if (r.Full == selected) item.Selected = true;
        }
        list.EndUpdate();
    }

    private async Task CreateAsync(GitRef? source)
    {
        var tag = OnTags;
        var sources = RefsOf(_branches).Concat(RefsOf(_tags)).Select(r => r.Full).ToList();
        var from = source?.Full ?? RefsOf(_branches).FirstOrDefault(b => b.Current)?.Full ?? "HEAD";

        // Al traer una rama del servidor se propone su mismo nombre, si no existe ya en local.
        var suggested = "";
        if (source is { Remote: not null } && !sources.Contains(source.Name)) suggested = source.Name;
        else if (source is not null) suggested = source.Name + "-copia";

        using var dlg = new NewRefDialog(tag, source is not null, suggested, from, sources, DefaultRemote);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        await RunAsync(ct => tag
            ? _refs.CreateTagAsync(dlg.RefName, dlg.From, dlg.Message, dlg.Extra ? DefaultRemote : null, ct)
            : _refs.CreateBranchAsync(dlg.RefName, dlg.From, dlg.Extra, ct));
    }

    private async Task SwitchAsync()
    {
        if (Selected is { Remote: null } b) await RunAsync(ct => _refs.SwitchAsync(b.Name, ct));
    }

    private async Task MergeAsync()
    {
        if (Selected is not { Current: false } r) return;
        SetBusy(true, "Comprobando si se pueden fusionar…");
        MergePreview p;
        try { p = await _refs.PreviewMergeAsync(r.Full, _closing.Token); }
        catch (OperationCanceledException) { return; }
        finally { if (!IsDisposed) SetBusy(false); }

        var stop = p.Problem
                   ?? (p.Commits == 0 ? $"'{p.Current}' ya tiene todo lo de '{r.Full}'."
                   : p.Conflicts.Count > 0 ? "No se puede fusionar sin resolver conflictos. Chocarían:\n\n" + string.Join("\n", p.Conflicts.Take(30)) +
                                             "\n\nNo se ha tocado nada." : null);
        if (stop is not null)
        {
            _status.Text = stop.Split('\n')[0];
            MessageBox.Show(this, stop, "GitUpdater", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var how = p.FastForward ? "La rama actual solo avanzará (sin commit de fusión)." : "Se creará un commit de fusión. No hay conflictos.";
        if (!Confirm($"Fusionar '{r.Full}' en '{p.Current}'\n\n{p.Commits} commit(s). {how}\n\n¿Continuar?", MessageBoxIcon.Question)) return;
        await RunAsync(ct => _refs.MergeAsync(r.Full, ct));
    }

    private async Task CompareAsync()
    {
        if (Selected is not { Current: false } r) return;
        var current = RefsOf(_branches).FirstOrDefault(b => b.Current)?.Full ?? "HEAD";
        using var dlg = new CompareForm(_refs, current, r.Full);
        dlg.ShowDialog(this);
        if (!dlg.Changed) return;
        Changed = true;
        await LoadAsync(fetch: false);
    }

    private async Task CleanupAsync()
    {
        var merged = await _refs.MergedBranchesAsync(_closing.Token);
        if (IsDisposed) return;
        if (merged.Count == 0)
        {
            MessageBox.Show(this, "No hay ramas locales ya fusionadas en la actual.", "GitUpdater", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var current = RefsOf(_branches).FirstOrDefault(b => b.Current)?.Full ?? "HEAD";
        using var dlg = new CleanupDialog(current, merged);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Chosen.Count == 0) return;
        var names = dlg.Chosen.Select(b => b.Name).ToList();
        await RunAsync(async ct =>
        {
            var failed = new List<string>();
            foreach (var name in names)
                if (await _refs.DeleteBranchAsync(name, force: false, ct) is { Ok: false } no) failed.Add(no.Message);
            var done = names.Count - failed.Count;
            return new(failed.Count == 0, $"Borradas {done} rama(s)." + (failed.Count > 0 ? "\n" + string.Join("\n", failed) : ""));
        });
    }

    private async Task PushAsync()
    {
        if (Selected is not { Remote: null } r || DefaultRemote is not { } remote) return;
        var tag = OnTags;
        if (!Confirm($"Se va a subir {(tag ? "el tag" : "la rama")} '{r.Name}' a {remote}.\n\n¿Continuar?", MessageBoxIcon.Question)) return;
        await RunAsync(ct => tag ? _refs.PushTagAsync(r.Name, remote, ct) : _refs.PushBranchAsync(r.Name, remote, ct));
    }

    private async Task DeleteAsync()
    {
        if (Selected is not { Current: false } r) return;

        if (OnTags)
        {
            var onServer = DefaultRemote is { } rem && _serverTags?.Contains(r.Name) == true ? rem : null;
            using var dlg = new DeleteTagDialog(r.Name, onServer);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            await RunAsync(async ct =>
            {
                // Primero el servidor: si falla, el tag sigue aquí y se puede reintentar.
                if (dlg.AlsoServer && await _refs.DeleteRemoteTagAsync(onServer!, r.Name, ct) is { Ok: false } failed) return failed;
                return await _refs.DeleteTagAsync(r.Name, ct);
            });
            return;
        }

        if (r.Remote is { } remote)
        {
            if (!Confirm($"Se va a borrar la rama '{r.Name}' DEL SERVIDOR ({remote}).\n\nDesaparece para todos los que usen ese repositorio.\n" +
                         $"Último commit: {r.Hash} {r.Subject}\n\n¿Borrarla?", MessageBoxIcon.Warning)) return;
            await RunAsync(ct => _refs.DeleteRemoteBranchAsync(remote, r.Name, ct));
            return;
        }

        if (!Confirm($"Se va a borrar la rama local '{r.Name}'.\nÚltimo commit: {r.Hash} {r.Subject}\n\n¿Borrarla?", MessageBoxIcon.Question)) return;
        var outcome = await RunAsync(ct => _refs.DeleteBranchAsync(r.Name, force: false, ct));
        if (outcome?.NotMerged != true) return;
        if (!Confirm($"La rama '{r.Name}' tiene commits que no están fusionados: si la borras, pueden perderse.\n" +
                     $"(Para recuperarla: git branch {r.Name} {r.Hash}, mientras git no limpie esos commits.)\n\n¿Borrarla de todas formas?", MessageBoxIcon.Warning)) return;
        await RunAsync(ct => _refs.DeleteBranchAsync(r.Name, force: true, ct));
    }

    /// <summary>Pregunta con «No» marcado por defecto.</summary>
    private bool Confirm(string text, MessageBoxIcon icon) =>
        MessageBox.Show(this, text, "GitUpdater", MessageBoxButtons.YesNo, icon, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private async Task<RefOutcome?> RunAsync(Func<CancellationToken, Task<RefOutcome>> work)
    {
        SetBusy(true, "Trabajando…");
        Changed = _writing = true;
        RefOutcome outcome;
        try
        {
            outcome = await work(_closing.Token);
            if (DefaultRemote is { } remote && OnTags) _serverTags = await _refs.RemoteTagsAsync(remote, _closing.Token);
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) { outcome = new(false, ex.Message); }
        finally { _writing = false; }
        if (IsDisposed) return outcome;

        await LoadAsync(fetch: false);
        _status.Text = (outcome.Ok ? "✓ " : "✗ ") + outcome.Message.Split('\n')[0];
        if (!outcome.Ok && !outcome.NotMerged) MessageBox.Show(this, outcome.Message, "GitUpdater", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return outcome;
    }
}

/// <summary>Nombre y origen de una rama o un tag nuevos.</summary>
public sealed class NewRefDialog : ThemedForm
{
    private readonly TextBox _name = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _from = new() { Dock = DockStyle.Fill };
    private readonly TextBox _message = new() { Dock = DockStyle.Fill, PlaceholderText = "opcional: con mensaje el tag queda anotado" };
    private readonly CheckBox _extra = new() { AutoSize = true };

    public string RefName => _name.Text.Trim();
    public string From => _from.Text.Trim();
    public string Message => _message.Text.Trim();

    /// <summary>En una rama, cambiar a ella; en un tag, subirlo.</summary>
    public bool Extra => _extra.Checked;

    public NewRefDialog(bool tag, bool copy, string name, string from, IEnumerable<string> sources, string? remote)
    {
        var what = tag ? "tag" : "rama";
        DialogKit.Setup(this, copy ? $"Clonar {what}" : tag ? "Nuevo tag" : "Nueva rama", new Size(520, tag ? 220 : 180));
        _name.Text = name;
        _from.Items.AddRange(sources.Cast<object>().ToArray());
        _from.Text = from;
        _extra.Text = !tag ? "Cambiar a la nueva rama" : remote is null ? "Subirlo también (no hay remoto)" : $"Subirlo también a {remote}";
        _extra.Enabled = !tag || remote is not null;

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 4 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.Controls.Add(DialogKit.Lbl("Nombre:"), 0, 0); t.Controls.Add(_name, 1, 0);
        t.Controls.Add(DialogKit.Lbl("A partir de:"), 0, 1); t.Controls.Add(_from, 1, 1);
        if (tag) { t.Controls.Add(DialogKit.Lbl("Mensaje:"), 0, 2); t.Controls.Add(_message, 1, 2); }
        t.Controls.Add(_extra, 1, 3);

        var ok = DialogKit.Btn(copy ? "Clonar" : "Crear", DialogResult.OK);
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(t);
        Controls.Add(DialogKit.Buttons(cancel, ok));
    }
}

/// <summary>Elegir qué ramas ya fusionadas se borran.</summary>
public sealed class CleanupDialog : ThemedForm
{
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly List<GitRef> _branches;

    public IReadOnlyList<GitRef> Chosen => _list.CheckedIndices.Cast<int>().Select(i => _branches[i]).ToList();

    public CleanupDialog(string current, List<GitRef> branches)
    {
        _branches = branches;
        DialogKit.Setup(this, "Limpiar ramas fusionadas", new Size(560, 360));
        foreach (var b in branches) _list.Items.Add($"{b.Name}   ({b.Hash} {b.Subject})", true);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        body.Controls.Add(_list);
        body.Controls.Add(new Label
        {
            Text = $"Todos los commits de estas ramas ya están en '{current}'.\nSe borrarán las marcadas, solo en este equipo.",
            Dock = DockStyle.Top, Height = 44,
        });
        var ok = DialogKit.Btn("Borrar las marcadas", DialogResult.OK);
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        AcceptButton = cancel;
        CancelButton = cancel;
        Controls.Add(body);
        Controls.Add(DialogKit.Buttons(cancel, ok));
    }
}

/// <summary>Confirma el borrado de un tag, aquí y opcionalmente en el servidor.</summary>
public sealed class DeleteTagDialog : ThemedForm
{
    private readonly CheckBox _server = new() { AutoSize = true, Dock = DockStyle.Bottom };

    public bool AlsoServer => _server.Checked;

    public DeleteTagDialog(string name, string? remote)
    {
        DialogKit.Setup(this, "Borrar tag", new Size(480, 160));
        _server.Text = $"Borrarlo también del servidor ({remote})";
        _server.Visible = remote is not null;
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        body.Controls.Add(new Label { Text = $"Se va a borrar el tag '{name}' de este equipo.", Dock = DockStyle.Fill });
        body.Controls.Add(_server);

        var ok = DialogKit.Btn("Borrar", DialogResult.OK);
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        AcceptButton = cancel;
        CancelButton = cancel;
        Controls.Add(body);
        Controls.Add(DialogKit.Buttons(cancel, ok));
    }
}
