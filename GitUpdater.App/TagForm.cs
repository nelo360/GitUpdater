using System.Diagnostics;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Un tag: su mensaje, a qué commit apunta y qué entra con él respecto al anterior.</summary>
public sealed class TagForm : ThemedForm
{
    private readonly GitRunner _git;
    private readonly CommitRef _ref;
    private readonly Label _title = new() { Dock = DockStyle.Top, Height = 26, AutoEllipsis = true, UseMnemonic = false, Padding = new Padding(8, 6, 8, 0) };
    private readonly Label _meta = new() { Dock = DockStyle.Top, Height = 22, AutoEllipsis = true, UseMnemonic = false, Padding = new Padding(8, 2, 8, 0), ForeColor = SystemColors.GrayText };
    private readonly Label _state = new() { Dock = DockStyle.Top, Height = 22, AutoEllipsis = true, UseMnemonic = false, Padding = new Padding(8, 2, 8, 0) };
    private readonly TextBox _message = new() { Dock = DockStyle.Top, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 90, BackColor = SystemColors.Window };
    private readonly Label _since = new() { Dock = DockStyle.Top, Height = 24, UseMnemonic = false, Padding = new Padding(8, 6, 8, 0) };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    private readonly Button _copy = DialogKit.Btn("Copiar nombre");
    private readonly Button _web = DialogKit.Btn("Abrir en la web");
    private readonly Button _commit = DialogKit.Btn("Abrir el commit del tag");

    private TagDetails? _details;
    private string? _webUrl;

    /// <summary>Desde un commit abierto aquí se creó una rama o un tag.</summary>
    public bool Changed { get; private set; }

    /// <summary>Termina cuando se ha cargado el tag.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public TagForm(GitRunner git, CommitRef tag)
    {
        _git = git;
        _ref = tag;
        Text = $"Tag {tag.TagName} — {Shell.Shorten(tag.ExploredUrl ?? tag.Repo)}";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(880, 580);
        MinimumSize = new Size(600, 400);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        _title.Font = new Font(Font, FontStyle.Bold);
        _title.Text = tag.TagName;
        _meta.Text = "Leyendo…";

        _list.Columns.Add("Fecha", 130);
        _list.Columns.Add("Autor", 140);
        _list.Columns.Add("Mensaje", 480);
        _list.Columns.Add("Hash", 80);
        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.Add(_list);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
        bar.Controls.AddRange(new Control[] { _copy, _web, _commit });
        _web.Enabled = _commit.Enabled = false;

        Controls.Add(body);
        Controls.Add(_since);
        Controls.Add(_message);
        Controls.Add(_state);
        Controls.Add(_meta);
        Controls.Add(_title);
        Controls.Add(bar);

        CommitLinks.Attach(_list, git, i => new CommitRef(tag.Repo, ((CommitInfo)i.Tag!).Hash, tag.ExploredUrl), () => Changed = true);
        _copy.Click += (_, _) => Clipboard.SetText(tag.TagName!);
        _web.Click += (_, _) => Process.Start(new ProcessStartInfo(RemoteUrl.TagPage(_webUrl!, tag.TagName!)) { UseShellExecute = true });
        _commit.Click += (_, _) => Changed |= CommitLinks.Open(this, _git, new CommitRef(tag.Repo, _details!.Commit, tag.ExploredUrl));
        Shown += (_, _) => Loading = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var inspector = new TagInspector(_git, _ref.Repo);
            var d = await inspector.ReadAsync(_ref.TagName!);
            var url = _ref.ExploredUrl;
            if (url is null && await new RepoSetup(_git).GetRemoteAsync(_ref.Repo) is { } remote) url = remote.Url;
            if (IsDisposed) return;

            _details = d;
            _webUrl = url is null ? null : RemoteUrl.ToWebUrl(url);
            _meta.Text = d.Annotated
                ? $"{d.Tagger}  ·  {d.Date?.LocalDateTime:dd/MM/yyyy HH:mm}  ·  apunta a {d.Commit[..7]}"
                : $"Tag sin anotar (no tiene autor ni mensaje propios)  ·  apunta a {d.Commit[..7]}";
            _message.Text = d.Message.ReplaceLineEndings(Environment.NewLine);
            _message.Visible = d.Message.Length > 0;
            _since.Text = d.Previous is null ? $"Commits incluidos ({d.Commits.Count}):" : $"Commits desde {d.Previous} ({d.Commits.Count}):";
            foreach (var c in d.Commits.Take(500))
                _list.Items.Add(new ListViewItem(new[] { c.Date.LocalDateTime.ToString("dd/MM/yyyy HH:mm"), c.Author, c.Subject, c.ShortHash }) { Tag = c });
            _commit.Enabled = true;

            // Lo último, porque pregunta al servidor y puede tardar.
            var explored = _ref.ExploredUrl is not null;
            _state.Text = explored ? "" : "Consultando el servidor…";
            var pushed = explored ? true : await inspector.IsPushedAsync(d.Name);
            if (IsDisposed) return;
            if (!explored) _state.Text = pushed switch { true => "✓ Está en el servidor", false => "↑ Sin subir", _ => "No se sabe si está subido (sin remoto o sin acceso)" };
            _web.Enabled = _webUrl is not null && pushed != false;
        }
        catch (Exception ex) { if (!IsDisposed) { _meta.Text = "No se pudo leer el tag."; _state.Text = ex.Message.Replace('\n', ' '); } }
    }
}
