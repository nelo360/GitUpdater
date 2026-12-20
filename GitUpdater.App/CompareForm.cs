using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Qué commits tiene cada rama y no la otra; desde aquí se puede traer uno suelto a la actual.</summary>
public sealed class CompareForm : ThemedForm
{
    private readonly RefManager _refs;
    private readonly string _current, _other;
    private readonly ListView _incoming = NewList();
    private readonly ListView _mine = NewList();
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly TabPage _incomingPage = new();
    private readonly TabPage _minePage = new();
    private readonly Button _view = DialogKit.Btn("Abrir el commit");
    private readonly Button _pick = DialogKit.Btn("Traer este commit a la actual…");
    private bool _busy;

    /// <summary>Se ha traído algún commit.</summary>
    public bool Changed { get; private set; }

    /// <summary>Termina cuando se han cargado las dos listas.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public CompareForm(RefManager refs, string current, string other)
    {
        _refs = refs;
        _current = current;
        _other = other;
        Text = $"Comparar '{other}' con '{current}'";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(900, 500);
        MinimumSize = new Size(600, 320);

        _incomingPage.Controls.Add(_incoming);
        _minePage.Controls.Add(_mine);
        _tabs.TabPages.Add(_incomingPage);
        _tabs.TabPages.Add(_minePage);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 4) };
        bar.Controls.AddRange(new Control[] { _view, _pick });
        Controls.Add(_tabs);
        Controls.Add(bar);

        _tabs.SelectedIndexChanged += (_, _) => UpdateButtons();
        _incoming.SelectedIndexChanged += (_, _) => UpdateButtons();
        _mine.SelectedIndexChanged += (_, _) => UpdateButtons();
        Menus.Attach(_incoming, menu => { if (_incoming.SelectedItems.Count > 0) menu.Add(_pick); });
        foreach (var list in new[] { _incoming, _mine })
            CommitLinks.Attach(list, refs.Runner, i => new CommitRef(refs.Repo, ((CommitInfo)i.Tag!).Hash));
        _view.Click += (_, _) => { if (Selected is { } c) CommitLinks.Open(this, _refs.Runner, new CommitRef(_refs.Repo, c.Hash), CommitLinks.Around(_tabs.SelectedIndex == 1 ? _mine : _incoming, i => new CommitRef(_refs.Repo, ((CommitInfo)i.Tag!).Hash))); };
        _pick.Click += async (_, _) => await PickAsync();
        Shown += (_, _) => Loading = LoadAsync();
        FormClosing += (_, e) => { if (_busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        UpdateButtons();
    }

    private CommitInfo? Selected =>
        (_tabs.SelectedIndex == 1 ? _mine : _incoming).SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.Tag as CommitInfo;

    private static ListView NewList()
    {
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
        list.Columns.Add("Fecha", 130);
        list.Columns.Add("Autor", 150);
        list.Columns.Add("Mensaje", 490);
        list.Columns.Add("Hash", 80);
        return list;
    }

    private void UpdateButtons()
    {
        _view.Enabled = !_busy && Selected is not null;
        _pick.Enabled = !_busy && _tabs.SelectedIndex == 0 && Selected is { IsMerge: false };
    }

    private async Task LoadAsync()
    {
        try
        {
            Fill(_incoming, _incomingPage, $"Solo en {_other}", await _refs.OnlyInAsync(_other, _current));
            Fill(_mine, _minePage, $"Solo en {_current}", await _refs.OnlyInAsync(_current, _other));
        }
        catch (Exception ex) { if (!IsDisposed) DialogKit.Warn(this, ex.Message); }
        if (!IsDisposed) UpdateButtons();
    }

    private void Fill(ListView list, TabPage page, string title, List<CommitInfo> commits)
    {
        if (IsDisposed) return;
        page.Text = $"{title} ({commits.Count})";
        list.Items.Clear();
        foreach (var c in commits)
        {
            var item = new ListViewItem(c.Date.LocalDateTime.ToString("dd/MM/yyyy HH:mm")) { Tag = c };
            item.SubItems.AddRange(new[] { c.Author, c.Subject, c.ShortHash });
            list.Items.Add(item);
        }
    }

    private async Task PickAsync()
    {
        if (Selected is not { } c) return;
        var sure = MessageBox.Show(this, $"Se copiará este commit a '{_current}':\n\n{c.ShortHash} {c.Subject}\n\n¿Continuar?",
            "GitUpdater", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        if (!sure) return;

        _busy = true;
        UpdateButtons();
        var outcome = await _refs.CherryPickAsync(c.Hash);
        _busy = false;
        Changed |= outcome.Ok;
        MessageBox.Show(this, outcome.Message, "GitUpdater", MessageBoxButtons.OK, outcome.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        await LoadAsync();
    }
}
