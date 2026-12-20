using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Guardar cambios a medias y recuperarlos.</summary>
public sealed class StashForm : ThemedForm
{
    private readonly StashManager _stash;
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Button _save = DialogKit.Btn("Guardar mis cambios");
    private readonly TextBox _message = new() { Width = 220, PlaceholderText = "descripción (opcional)", Margin = new Padding(3, 6, 12, 3) };
    private readonly Button _apply = DialogKit.Btn("Recuperar");
    private readonly Button _pop = DialogKit.Btn("Recuperar y quitar");
    private readonly Button _view = DialogKit.Btn("Ver cambios…");
    private readonly Button _drop = DialogKit.Btn("Borrar…");
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(6, 4, 0, 0), AutoEllipsis = true };
    private bool _busy;

    public bool Changed { get; private set; }
    public Task Loading { get; private set; } = Task.CompletedTask;

    public StashForm(StashManager stash, string repo)
    {
        _stash = stash;
        Text = $"{Shell.Name(repo)} — Stash";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(760, 420);
        MinimumSize = new Size(640, 300);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 0) };
        top.Controls.AddRange(new Control[] { _message, _save });
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8, 4, 8, 4) };
        bottom.Controls.AddRange(new Control[] { _apply, _pop, _view, _drop });
        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        host.Controls.Add(_list);
        Controls.Add(host);
        Controls.Add(top);
        Controls.Add(bottom);
        Controls.Add(_status);

        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += async (_, _) => await ViewAsync();
        _view.Click += async (_, _) => await ViewAsync();
        _save.Click += async (_, _) => { await RunAsync(() => _stash.SaveAsync(_message.Text)); _message.Clear(); };
        _apply.Click += async (_, _) => { if (Selected is { } e) await RunAsync(() => _stash.RestoreAsync(e, remove: false)); };
        _pop.Click += async (_, _) => { if (Selected is { } e) await RunAsync(() => _stash.RestoreAsync(e, remove: true)); };
        _drop.Click += async (_, _) =>
        {
            if (Selected is not { } e) return;
            var sure = MessageBox.Show(this, $"Se van a borrar del stash:\n\n{e}\n\nNo se podrán recuperar desde aquí.\n\n¿Borrar?",
                "GitUpdater", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            if (sure) await RunAsync(() => _stash.DropAsync(e));
        };
        Menus.Attach(_list, menu =>
        {
            if (Selected is not { } e) return;
            menu.Add(_view);
            menu.Add(_apply);
            menu.Add(_pop);
            menu.Add(_drop);
            menu.Copy("Copiar descripción", e.Message);
        });
        Shown += (_, _) => Loading = LoadAsync();
        FormClosing += (_, e) => { if (_busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        UpdateButtons();
    }

    private StashEntry? Selected => _list.SelectedItem as StashEntry;

    private void UpdateButtons()
    {
        _save.Enabled = !_busy;
        _apply.Enabled = _pop.Enabled = _view.Enabled = _drop.Enabled = !_busy && Selected is not null;
    }

    private async Task LoadAsync()
    {
        var entries = await _stash.ListAsync();
        if (IsDisposed) return;
        _list.Items.Clear();
        foreach (var e in entries) _list.Items.Add(e);
        if (entries.Count > 0) _list.SelectedIndex = 0;
        if (_status.Text.Length == 0) _status.Text = entries.Count == 0 ? "No hay nada guardado." : $"{entries.Count} guardado(s).";
        UpdateButtons();
    }

    private async Task ViewAsync()
    {
        if (Selected is { } e) await DiffForm.ShowAsync(this, e.Message, () => _stash.DiffAsync(e));
    }

    private async Task RunAsync(Func<Task<ActionOutcome>> work)
    {
        _busy = true;
        UpdateButtons();
        var outcome = await work();
        _busy = false;
        Changed = true;
        if (IsDisposed) return;
        _status.Text = (outcome.Ok ? "✓ " : "✗ ") + outcome.Message.Split('\n')[0];
        if (!outcome.Ok) MessageBox.Show(this, outcome.Message, "GitUpdater", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        await LoadAsync();
    }
}
