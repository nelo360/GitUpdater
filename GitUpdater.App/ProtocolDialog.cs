using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Cambia entre HTTPS y SSH los remotos de los repositorios elegidos, probando antes la dirección nueva.</summary>
public sealed class ProtocolDialog : ThemedForm
{
    private readonly RepoSetup _setup;
    private readonly bool _ssh;
    private readonly IReadOnlyList<string> _repos;
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true };
    private readonly Label _status = new() { Dock = DockStyle.Top, Height = 44, Padding = new Padding(8, 8, 8, 0), Text = "Leyendo los remotos…" };
    private readonly Button _apply = DialogKit.Btn("Cambiar los marcados");

    /// <summary>Termina cuando la lista está cargada.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public ProtocolDialog(GitRunner git, IReadOnlyList<string> repos, bool ssh)
    {
        _setup = new RepoSetup(git);
        _ssh = ssh;
        _repos = repos;
        DialogKit.Setup(this, "Cambiar los remotos a " + (ssh ? "SSH" : "HTTPS"), new Size(900, 420));
        _list.Columns.Add("Repositorio", 250);
        _list.Columns.Add("Dirección nueva", 330);
        _list.Columns.Add("Resultado", 290);
        var close = DialogKit.Btn("Cerrar", DialogResult.Cancel);
        CancelButton = close;
        _apply.Enabled = false;
        _apply.Click += async (_, _) => await ApplyAsync();
        Controls.Add(_list);
        Controls.Add(_status);
        Controls.Add(DialogKit.Buttons(close, _apply));
        Menus.Attach(_list, menu =>
        {
            if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not Change c) return;
            menu.AddFolder(c.Repo);
            menu.Copy("Copiar la dirección nueva", c.Url);
        });
        Shown += (_, _) => Loading = LoadAsync();
    }

    private sealed record Change(string Repo, string Remote, string Url);

    private async Task LoadAsync()
    {
        foreach (var repo in _repos.Where(Directory.Exists))
        {
            if (await _setup.GetRemoteAsync(repo) is not { } remote || RemoteUrl.ChangeProtocol(remote.Url, _ssh) is not { } url) continue;
            if (IsDisposed) return;
            var row = new ListViewItem(new[] { Shell.Name(repo), url, "" }) { ToolTipText = repo, Checked = true, Tag = new Change(repo, remote.Name, url) };
            _list.Items.Add(row);
        }
        if (IsDisposed) return;
        _apply.Enabled = _list.Items.Count > 0;
        _status.Text = _list.Items.Count == 0
            ? "Ningún repositorio de la lista necesita cambiarse."
            : "Cada dirección nueva se prueba antes: si no se puede acceder, ese repositorio se queda como está." +
              (_ssh ? "\nPara SSH necesitas tu clave dada de alta en el servidor." : "");
    }

    private async Task ApplyAsync()
    {
        var rows = _list.CheckedItems.Cast<ListViewItem>().ToList();
        _apply.Enabled = false;
        foreach (var row in rows)
        {
            var c = (Change)row.Tag!;
            row.SubItems[2].Text = "Probando…";
            var outcome = await _setup.ChangeRemoteAsync(c.Repo, c.Remote, c.Url);
            if (IsDisposed) return;
            row.SubItems[2].Text = outcome.Message.Replace('\n', ' ');
            row.ToolTipText = outcome.Message;
            row.Checked = !outcome.Ok;
        }
        _list.ShowItemToolTips = true;
        _apply.Enabled = _list.CheckedItems.Count > 0;
    }
}
