using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Icono de la bandeja del sistema: mantiene viva la aplicación y programa las ejecuciones.</summary>
public sealed class TrayContext : ApplicationContext
{
    private readonly AppController _c = new();
    private readonly NotifyIcon _icon;
    private readonly System.Windows.Forms.Timer _interval = new();
    private readonly System.Windows.Forms.Timer _startTimer = new();
    private readonly ToolStripMenuItem _runItem = new("Actualizar ahora");
    private MainForm? _form;
    private bool _exiting;

    public TrayContext(bool background)
    {
        _icon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath),
            Text = "GitUpdater",
            Visible = true,
            ContextMenuStrip = BuildMenu(),
        };
        _icon.DoubleClick += (_, _) => ShowWindow();
        _icon.BalloonTipClicked += (_, _) => ShowWindow();

        _interval.Tick += async (_, _) => await _c.RunAsync("automática");
        _c.SettingsChanged += (_, _) => ApplySchedule(firstTime: false);
        _c.RunStarted += (_, _) => { _runItem.Enabled = false; _icon.Text = "GitUpdater — actualizando…"; };
        _c.RunFinished += (_, r) => { _runItem.Enabled = true; OnFinished(r.Record); };
        _c.RunCancelled += (_, _) => { _runItem.Enabled = true; SetTooltip(); };
        _c.GitMissing += (_, _) =>
        {
            _runItem.Enabled = true;
            _icon.ShowBalloonTip(10000, "GitUpdater: falta git",
                "No se encuentra git en este equipo. Abre GitUpdater para descargarlo e instalarlo.", ToolTipIcon.Warning);
        };
        _c.Failed += (_, msg) =>
        {
            _runItem.Enabled = true;
            SetTooltip();
            _icon.ShowBalloonTip(8000, "GitUpdater", msg, ToolTipIcon.Warning);
        };

        ApplySchedule(firstTime: true, background);
        SetTooltip();
        if (!background) ShowWindow();
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Abrir GitUpdater");
        open.Font = new Font(open.Font, FontStyle.Bold);
        open.Click += (_, _) => ShowWindow();
        _runItem.Click += async (_, _) => await _c.RunAsync("manual");
        var checkItem = new ToolStripMenuItem("Comprobar (sin actualizar)");
        checkItem.Click += async (_, _) => await _c.RunAsync("comprobación", RunMode.Check);
        var exit = new ToolStripMenuItem("Salir");
        exit.Click += (_, _) => ExitApp();
        menu.Items.AddRange(new ToolStripItem[] { open, _runItem, checkItem, new ToolStripSeparator(), exit });
        return menu;
    }

    public void ShowWindow()
    {
        if (_form is null || _form.IsDisposed)
        {
            _form = new MainForm(_c);
            _form.FormClosing += (_, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing && !_exiting)
                {
                    e.Cancel = true; // al cerrar la ventana, la aplicación sigue en la bandeja
                    _form.Hide();
                }
            };
        }
        if (!_form.Visible) _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
    }

    private void ApplySchedule(bool firstTime, bool background = false)
    {
        var s = _c.Settings;

        // Arranque con Windows: se vuelve a registrar para que apunte siempre al .exe actual.
        try { StartupRegistration.Set(s.StartWithWindows); }
        catch (Exception ex) { _icon.ShowBalloonTip(6000, "GitUpdater", "No se pudo cambiar el inicio con Windows: " + ex.Message, ToolTipIcon.Warning); }

        _interval.Stop();
        if (s.IntervalHours > 0)
        {
            _interval.Interval = (int)TimeSpan.FromHours(s.IntervalHours).TotalMilliseconds;
            _interval.Start();
        }

        if (firstTime && s.RunOnStart)
        {
            // Si se ha arrancado con Windows se espera un poco a que haya red y se asiente el inicio de sesión.
            _startTimer.Interval = background ? 30_000 : 1_000;
            _startTimer.Tick += async (_, _) =>
            {
                _startTimer.Stop();
                await _c.RunAsync("al iniciar");
            };
            _startTimer.Start();
        }
    }

    private void OnFinished(RunRecord rec)
    {
        SetTooltip();
        var notify = _c.Settings.Notify;
        if (notify == NotifyMode.Never) return;
        if (notify == NotifyMode.OnProblems && rec.Problems == 0) return;

        if (rec.Problems > 0)
            _icon.ShowBalloonTip(8000, "GitUpdater: hay repositorios que revisar",
                $"{rec.Problems} con problemas, {rec.Updated} actualizados de {rec.Total}. Pulsa para ver los detalles.", ToolTipIcon.Warning);
        else
            _icon.ShowBalloonTip(5000, "GitUpdater", $"{rec.Updated} actualizados, {rec.UpToDate} al día ({rec.Total} repositorios).", ToolTipIcon.Info);
    }

    private void SetTooltip()
    {
        var rec = _c.LastRecord;
        var text = _c.LastRunTime is { } t && rec is not null
            ? $"GitUpdater — {t:dd/MM HH:mm}: {rec.Problems} problemas, {rec.Updated} actualizados"
            : "GitUpdater";
        _icon.Text = text.Length > 63 ? text[..63] : text; // límite de NotifyIcon.Text
    }

    private void ExitApp()
    {
        _exiting = true;
        _c.Cancel();
        _icon.Visible = false;
        _form?.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon.Dispose();
            _interval.Dispose();
            _startTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
