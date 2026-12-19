using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Muestra los cambios línea a línea.</summary>
public sealed class DiffForm : ThemedForm
{
    private readonly RichTextBox _box = new() { Dock = DockStyle.Fill, ReadOnly = true, WordWrap = false, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, DetectUrls = false };

    public DiffForm(string title, string diff)
    {
        Text = title;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(940, 620);
        MinimumSize = new Size(500, 300);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        _box.Rtf = DiffReader.ToRtf(diff, Theming.Current);
        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = SystemColors.Window };
        host.Controls.Add(_box);
        Controls.Add(host);
#if FULL
        var side = new SideBySideSwitch(_box);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        bar.Controls.Add(side.Box);
        Controls.Add(bar);
        side.Show(diff);
#endif
        Shown += (_, _) => { _box.Select(0, 0); _box.ScrollToCaret(); };
    }

    /// <summary>Lee el diff y lo enseña.</summary>
    public static async Task ShowAsync(IWin32Window owner, string title, Func<Task<string>> load)
    {
        var text = await load();
        if (owner is Control { IsDisposed: true }) return;
        using var dlg = new DiffForm(title, text);
        dlg.ShowDialog(owner);
    }
}
