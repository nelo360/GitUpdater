using System.Runtime.InteropServices;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>
/// Al apagar o cerrar sesión, si queda algo pendiente, detiene el apagado y enseña qué es. No sube nada:
/// el usuario decide en la pantalla de Windows si apaga de todos modos o cancela.
/// Permanece oculta hasta entonces (Windows solo permite bloquear a quien tiene una ventana visible).
/// </summary>
public sealed class ShutdownGuard : Form
{
    private const int WmQueryEndSession = 0x0011, WmEndSession = 0x0016;

    private readonly AppController _c;
    private readonly PendingMonitor _monitor;
    private readonly Action _openMain;
    private readonly Label _title = new() { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 10, 12, 0) };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ShutdownBlockReasonCreate(IntPtr hWnd, string reason);

    [DllImport("user32.dll")]
    private static extern bool ShutdownBlockReasonDestroy(IntPtr hWnd);

    public ShutdownGuard(AppController controller, Action openMain)
    {
        _c = controller;
        _openMain = openMain;
        _monitor = new PendingMonitor(() => _c.Git);
        _c.ResultsChanged += OnChanged;
        _c.SettingsChanged += OnChanged;
        _c.RunFinished += OnRunFinished;
        Configure();
        Text = "GitUpdater — pendiente antes de apagar";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 320);
        TopMost = true;

        _list.Columns.Add("Repositorio", 380);
        _list.Columns.Add("Commits sin subir", 120, HorizontalAlignment.Right);
        _list.Columns.Add("Cambios", 100, HorizontalAlignment.Right);
        var open = DialogKit.Btn("Abrir GitUpdater");
        var close = DialogKit.Btn("Cerrar");
        open.Click += (_, _) => { Dismiss(); _openMain(); };
        close.Click += (_, _) => Dismiss();
        Controls.Add(_list);
        Controls.Add(_title);
        Controls.Add(DialogKit.Buttons(close, open));

        _ = Handle; // la ventana tiene que existir, aunque oculta, para recibir el aviso de Windows
    }

    /// <summary>Revisa ahora mismo, sin esperar al siguiente turno.</summary>
    public Task RefreshAsync()
    {
        Configure();
        return _monitor.RefreshAsync();
    }

    private void Configure() =>
        _monitor.Configure(_c.Results.Select(r => r.Path), _c.Settings.WarnOnShutdown, _c.Settings.ShutdownIncludesChanges);

    private void OnChanged(object? sender, EventArgs e) => Configure();
    private void OnRunFinished(object? sender, RunReport e) => Configure();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _c.ResultsChanged -= OnChanged;
            _c.SettingsChanged -= OnChanged;
            _c.RunFinished -= OnRunFinished;
            _monitor.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Dismiss()
    {
        ShutdownBlockReasonDestroy(Handle);
        Hide();
    }

    // Cerrarla solo la oculta: si se destruyera, dejaría de recibir avisos.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Dismiss();
        }
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmQueryEndSession)
        {
            m.Result = HasPending() ? IntPtr.Zero : 1; // 0 = «todavía no»
            return;
        }
        if (m.Msg == WmEndSession && m.WParam == IntPtr.Zero) // se canceló el apagado
        {
            ShutdownBlockReasonDestroy(Handle);
            _monitor.Resume();
        }
        base.WndProc(ref m);
    }

    private bool HasPending()
    {
        try
        {
            // Aquí no se puede lanzar git (Windows ya no deja arrancar programas): se usa lo ya calculado.
            _monitor.Freeze();
            var pending = _monitor.Current;
            if (!_c.Settings.WarnOnShutdown || pending.Count == 0) return false;

            var reason = PendingCheck.Reason(pending);
            _title.Text = reason + "\nPuedes cancelar el apagado para revisarlo.";
            _list.Items.Clear();
            foreach (var p in pending)
                _list.Items.Add(new ListViewItem(new[] { Shell.Shorten(p.Repo), p.Unpushed > 0 ? p.Unpushed.ToString() : "", p.Changes > 0 ? p.Changes.ToString() : "" }));
            Show();
            ShutdownBlockReasonCreate(Handle, reason);
            ActivityLog.Warning("apagado", reason);
            return true;
        }
        catch (Exception ex)
        {
            ActivityLog.Error("apagado", ex.Message); // ante un fallo, no se impide apagar
            return false;
        }
    }
}
