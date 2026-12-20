using System.Diagnostics;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>El README y el historial de un repositorio. Lo único que cambia es revertir commits, y solo si es del equipo.</summary>
public sealed class BrowseForm : ThemedForm
{
    private readonly RepoBrowser _repo;

    private readonly ComboBox _branch = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Button _refresh = new() { Text = "Consultar el servidor", AutoSize = true, Padding = new Padding(8, 0, 8, 0) };
    private readonly Button _changes = new() { Text = "Abrir el commit", AutoSize = true, Dock = DockStyle.Right, Padding = new Padding(8, 0, 8, 0) };
    private readonly Button _revert = new() { Text = "Revertir…", AutoSize = true, Dock = DockStyle.Right, Padding = new Padding(8, 0, 8, 0) };
    private readonly Button _clone = new() { Text = "Clonar a mi equipo…", AutoSize = true, Padding = new Padding(8, 0, 8, 0), Visible = false };
    private readonly TextBox _search = new() { Width = 260, PlaceholderText = "Buscar en mensaje, autor o hash…" };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly RichTextBox _readme = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, DetectUrls = true };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, VirtualMode = true };
    private readonly TextBox _detail = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, BackColor = SystemColors.Window, Font = new Font("Consolas", 9.5f) };
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0), AutoEllipsis = true };
    private readonly TabPage _historyPage = new("Historial");

    private readonly CancellationTokenSource _closing = new();
    private List<CommitInfo> _all = new();
    private List<CommitInfo> _shown = new();
    private string _detailHash = "";
    private bool _fillingBranches;

    private Func<string, Task>? _cloneTo;

    /// <summary>Qué hacer al pulsar «Clonar a mi equipo» (solo al explorar una dirección).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string, Task>? CloneRequested
    {
        set { _cloneTo = value; _clone.Visible = value is not null && _repo.Url is not null; }
    }

    /// <summary>Se llama después de revertir, para que la lista principal se ponga al día.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<string>? Reverted { get; set; }

    /// <summary>Termina cuando se ha cargado lo que se pidió al abrir la ventana.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public BrowseForm(RepoBrowser repo)
    {
        _repo = repo;
        var name = repo.Url ?? Shell.Name(repo.Folder);
        Text = $"{name} — Historial y README";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1000, 680);
        MinimumSize = new Size(700, 440);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 4), WrapContents = false };
        top.Controls.Add(new Label { Text = "Rama:", AutoSize = true, Margin = new Padding(3, 7, 3, 0) });
        top.Controls.AddRange(new Control[] { _branch, _refresh, _clone });
        _clone.Click += async (_, _) => { if (_cloneTo is not null && _repo.Url is { } url) await _cloneTo(url); };

        var readmePage = new TabPage("README") { BackColor = SystemColors.Window, Padding = new Padding(16, 8, 4, 0) };
        readmePage.Controls.Add(_readme);

        _list.Columns.Add("Fecha", 130);
        _list.Columns.Add("Autor", 160);
        _list.Columns.Add("Mensaje", 560);
        _list.Columns.Add("Hash", 80);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_detail);
        var searchBar = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(4) };
        _search.Dock = DockStyle.Left;
        searchBar.Controls.Add(_search);
        searchBar.Controls.Add(_changes);
        // Explorando una dirección no hay rama propia en la que revertir.
        if (repo.Url is null)
        {
            searchBar.Controls.Add(_revert);
        }
        _revert.Click += async (_, _) => await RevertAsync();
        _historyPage.Controls.Add(split);
        _historyPage.Controls.Add(searchBar);
        _historyPage.HandleCreated += (_, _) => split.SplitterDistance = Math.Max(100, split.Height * 3 / 5);

        _tabs.TabPages.Add(readmePage);
        _tabs.TabPages.Add(_historyPage);

        Controls.Add(_tabs);
        Controls.Add(_status);
        Controls.Add(top);

        _refresh.Click += (_, _) => Loading = LoadAsync(fetch: true);
        _branch.SelectedIndexChanged += (_, _) => { if (!_fillingBranches) Loading = ShowBranchAsync(); };
        _search.TextChanged += (_, _) => Filter();
        _list.RetrieveVirtualItem += (_, e) => e.Item = Row(_shown[e.ItemIndex]);
        _list.SelectedIndexChanged += async (_, _) => { if (_list.SelectedIndices.Count > 0) await ShowCommitAsync(_shown[_list.SelectedIndices[0]].Hash); };
        _changes.Click += (_, _) => { if (SelectedCommit is { } c) CommitLinks.Open(this, _repo.Runner, c, CommitLinks.Around(_list, i => new CommitRef(_repo.Folder, i.SubItems[3].Text, _repo.Url))); };
        CommitLinks.Attach(_list, repo.Runner, _ => SelectedCommit, () => Loading = LoadAsync(fetch: false));
        if (repo.Url is null) Menus.Attach(_list, menu => { if (_list.SelectedIndices.Count > 0) menu.Add("Revertir…", async () => await RevertAsync(), _revert.Enabled); });
        _list.Resize += (_, _) => _list.Columns[2].Width = Math.Max(200, _list.ClientSize.Width - 130 - 160 - 80);
        _readme.LinkClicked += (_, e) => OpenLink(e.LinkText);
        Shown += (_, _) => Loading = LoadAsync(fetch: true);
        FormClosed += (_, _) => _closing.Cancel();
    }

    /// <summary>Consulta el servidor (si se pide) y vuelve a leer las ramas y lo que se está mirando.</summary>
    private async Task LoadAsync(bool fetch)
    {
        SetBusy(true);
        var problem = "";
        try
        {
            if (fetch)
            {
                _status.Text = _repo.Url is null ? "Consultando el servidor…" : "Descargando el historial…";
                var outcome = await _repo.RefreshAsync(_closing.Token);
                if (!outcome.Ok) problem = outcome.Message;
            }

            var previous = _branch.SelectedItem as string;
            var branches = await _repo.BranchesAsync(_closing.Token);
            if (IsDisposed) return;
            _fillingBranches = true;
            _branch.Items.Clear();
            foreach (var b in branches) _branch.Items.Add(b);
            if (_branch.Items.Count > 0)
                _branch.SelectedIndex = previous is not null && branches.Contains(previous) ? branches.IndexOf(previous) : 0;
            _fillingBranches = false;

            await ShowBranchAsync();
            if (IsDisposed || problem.Length == 0) return;

            _status.Text = "⚠ No se pudo consultar el servidor" + (branches.Count > 0 ? ": se muestra lo último que se descargó." : ".");
            MessageBox.Show(this, problem, "GitUpdater", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (OperationCanceledException) { /* se cerró la ventana */ }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "✗ " + ex.Message.Replace('\n', ' '); }
        finally { if (!IsDisposed) SetBusy(false); }
    }

    private void SetBusy(bool busy)
    {
        _refresh.Enabled = _branch.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private async Task ShowBranchAsync()
    {
        if (_branch.SelectedItem is not string branch)
        {
            _all = new();
            Filter();
            _readme.Text = "";
            _status.Text = "No hay ningún commit que mostrar.";
            return;
        }

        try
        {
            var history = await _repo.HistoryAsync(branch, _closing.Token);
            var readme = await _repo.ReadmeAsync(branch, _closing.Token);
            if (IsDisposed || branch != _branch.SelectedItem as string) return; // entretanto se eligió otra rama

            _all = history;
            Filter();

            if (readme is null) _readme.Text = "Esta rama no tiene README.";
            else if (RepoBrowser.IsMarkdown(readme.Name)) _readme.Rtf = MarkdownRtf.Convert(readme.Text, Theming.Current);
            else _readme.Text = readme.Text;
            _readme.Select(0, 0);

            _status.Text = history.Count == 0
                ? $"{branch}: sin commits."
                : $"{branch}: {history.Count} commits, de {history.Min(c => c.Date):dd/MM/yyyy} a {history[0].Date:dd/MM/yyyy}, " +
                  $"{history.Select(c => c.Author).Distinct().Count()} autor(es).";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "✗ " + ex.Message.Replace('\n', ' '); }
    }

    private void Filter()
    {
        var text = _search.Text.Trim();
        _shown = text.Length == 0
            ? _all
            : _all.Where(c => c.Subject.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                              || c.Author.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                              || c.Hash.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList();

        _list.SelectedIndices.Clear();
        _list.VirtualListSize = _shown.Count;
        _list.Invalidate();
        _detail.Clear();
        _detailHash = "";
        _historyPage.Text = text.Length == 0 ? $"Historial ({_all.Count})" : $"Historial ({_shown.Count} de {_all.Count})";
        if (_shown.Count == 0) return;
        _list.SelectedIndices.Add(0);
        _ = ShowCommitAsync(_shown[0].Hash); // con la pestaña aún sin mostrar, la lista no avisa de la selección
    }

    private static ListViewItem Row(CommitInfo c)
    {
        var item = new ListViewItem(c.Date.LocalDateTime.ToString("dd/MM/yyyy HH:mm"));
        item.SubItems.AddRange(new[] { c.Author, c.Subject, c.ShortHash });
        if (c.IsMerge) item.ForeColor = SystemColors.GrayText;
        return item;
    }

    private async Task ShowCommitAsync(string hash)
    {
        if (hash == _detailHash) return;
        _detailHash = hash;
        try
        {
            var text = await _repo.CommitDetailAsync(hash, _closing.Token);
            if (IsDisposed || hash != _detailHash) return;
            _detail.Text = text.ReplaceLineEndings(Environment.NewLine);
        }
        catch (OperationCanceledException) { }
    }

    private async Task RevertAsync()
    {
        if (_list.SelectedIndices.Count == 0 || !_revert.Enabled) return;
        var hashes = _list.SelectedIndices.Cast<int>().Select(i => _shown[i].Hash).ToList();
        var manager = new RefManager(_repo.Runner, _repo.Folder);
        _revert.Enabled = false;
        try
        {
            var preview = await manager.PreviewRevertAsync(hashes, _closing.Token);
            if (IsDisposed) return;
            if (preview.Problem is { } why) { DialogKit.Warn(this, why); return; }

            using var dialog = new RevertDialog(Shell.Name(_repo.Folder), preview);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            // Sin cancelación: cerrar la ventana a media operación dejaría la reversión a medias.
            UseWaitCursor = true;
            var outcome = await manager.RevertAsync(hashes, dialog.Single);
            if (outcome.Ok) ActivityLog.Success("acción", $"✓ Revertir ({Shell.Name(_repo.Folder)}). {outcome.Message}");
            else ActivityLog.Warning("acción", $"✗ Revertir ({Shell.Name(_repo.Folder)}). {outcome.Message}");
            Reverted?.Invoke(_repo.Folder);
            if (IsDisposed) return;
            UseWaitCursor = false;
            DialogKit.Warn(this, outcome.Message);
            if (!outcome.Ok) return;

            // Los commits nuevos están en la rama local, que puede no ser la que se está mirando.
            if (_branch.Items.Contains(preview.Branch) && preview.Branch != _branch.SelectedItem as string)
            {
                _fillingBranches = true;
                _branch.SelectedItem = preview.Branch;
                _fillingBranches = false;
            }
            Loading = LoadAsync(fetch: false);
        }
        catch (OperationCanceledException) { /* se cerró la ventana */ }
        catch (Exception ex) { if (!IsDisposed) DialogKit.Warn(this, ex.Message); }
        finally { if (!IsDisposed) { _revert.Enabled = true; UseWaitCursor = false; } }
    }

    private CommitRef? SelectedCommit =>
        _list.SelectedIndices.Count == 0 ? null : new CommitRef(_repo.Folder, _shown[_list.SelectedIndices[0]].Hash, _repo.Url);

    /// <summary>Solo se abren direcciones web: el README viene de fuera.</summary>
    private void OpenLink(string? link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return;
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }
}

/// <summary>Pide la dirección de un repositorio que se quiere mirar sin clonarlo.</summary>
public sealed class ExploreDialog : ThemedForm
{
    private readonly TextBox _url = new() { Dock = DockStyle.Top, PlaceholderText = "https://github.com/usuario/repo.git  o  git@github.com:usuario/repo.git" };

    public string Url => _url.Text.Trim();

    public ExploreDialog(string suggested = "")
    {
        DialogKit.Setup(this, "Explorar un repositorio remoto", new Size(580, 170));
        _url.Text = suggested;

        var info = new Label
        {
            Text = "Pega la dirección del repositorio para leer su README y su historial.\nNo se clona en tus carpetas ni se descargan sus archivos.",
            Dock = DockStyle.Top, Height = 52,
        };
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        body.Controls.Add(_url);
        body.Controls.Add(info);

        var ok = DialogKit.Btn("Explorar");
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        ok.Click += (_, _) =>
        {
            if (RepoSetup.ValidateRemote("origin", Url) is { } why) { DialogKit.Warn(this, why); return; }
            DialogResult = DialogResult.OK;
        };
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(body);
        Controls.Add(DialogKit.Buttons(cancel, ok));
    }
}
