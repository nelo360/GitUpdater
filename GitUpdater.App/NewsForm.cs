using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Lo que ha llegado a todos los repositorios, en una sola lista.</summary>
public sealed class NewsForm : ThemedForm
{
    private readonly NewsReader _news;
    private readonly IReadOnlyList<string> _repos;
    private readonly ComboBox _period = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(6, 4, 0, 0), AutoEllipsis = true };
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _loading;

    public Task Loading { get; private set; } = Task.CompletedTask;

    public NewsForm(NewsReader news, IReadOnlyList<string> repos)
    {
        _news = news;
        _repos = repos;
        Text = "Novedades";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1040, 560);
        MinimumSize = new Size(640, 320);

        _list.Columns.Add("Repositorio", 260);
        _list.Columns.Add("Fecha del commit", 130);
        _list.Columns.Add("Autor", 130);
        _list.Columns.Add("Mensaje", 420);
        _list.Columns.Add("Hash", 75);
        _period.Items.AddRange(new object[] { "Hoy", "Últimos 7 días", "Últimos 30 días" });
        _period.SelectedIndex = 1;
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 4) };
        top.Controls.Add(new Label { Text = "Llegados:", AutoSize = true, Margin = new Padding(3, 7, 3, 0) });
        top.Controls.Add(_period);
        Controls.Add(_list);
        Controls.Add(top);
        _list.ShowItemToolTips = true;
        Controls.Add(_status);

        _period.SelectedIndexChanged += (_, _) => Loading = LoadAsync();
        CommitLinks.Attach(_list, news.Runner, i => i.Tag is NewsItem n ? new CommitRef(n.Repo, n.Commit.Hash) : null);
        Menus.Attach(_list, menu => { if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is NewsItem n) menu.AddFolder(n.Repo); });
        Shown += (_, _) => Loading = LoadAsync();
        FormClosed += (_, _) => _closing.Cancel();
    }

    private async Task LoadAsync()
    {
        _loading?.Cancel(); // si se cambia de periodo a medias, manda el último
        var cts = _loading = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        var since = _period.SelectedIndex switch { 0 => DateTime.Today, 1 => DateTime.Now.AddDays(-7), _ => DateTime.Now.AddDays(-30) };
        _list.Items.Clear();
        _status.Text = "Leyendo los repositorios…";
        try
        {
            var items = await _news.ReadAsync(_repos, since, cts.Token);
            if (IsDisposed || cts != _loading) return;
            _list.BeginUpdate();
            foreach (var i in items)
            {
                var row = new ListViewItem(Shell.Name(i.Repo)) { Tag = i, ToolTipText = i.Repo };
                row.SubItems.AddRange(new[] { i.Commit.Date.LocalDateTime.ToString("dd/MM/yyyy HH:mm"), i.Commit.Author, i.Commit.Subject, i.Commit.ShortHash });
                _list.Items.Add(row);
            }
            _list.EndUpdate();
            _status.Text = items.Count == 0
                ? "No ha llegado nada en ese periodo. Pulsa «Comprobar» en la ventana principal para consultar los servidores."
                : $"{items.Count} commit(s) en {items.Select(i => i.Repo).Distinct().Count()} repositorio(s).";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "✗ " + ex.Message.Replace('\n', ' '); }
    }
}
