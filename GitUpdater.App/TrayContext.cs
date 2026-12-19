using GitUpdater.Core;
using Microsoft.Win32;

namespace GitUpdater.App;

/// <summary>Icono de la bandeja del sistema: mantiene viva la aplicación y programa las ejecuciones.</summary>
public sealed class TrayContext : ApplicationContext
{
    private readonly AppController _c = new();
    private readonly NotifyIcon _icon;
    private readonly System.Windows.Forms.Timer _interval = new();
    private readonly System.Windows.Forms.Timer _startTimer = new();
    private readonly TrayMenu _menu;
    private readonly ShutdownGuard _guard;
    private MainForm? _form;
    private bool _exiting;
    private readonly UserPreferenceChangedEventHandler _themeWatch;

    public TrayContext(bool background, bool restarted = false)
    {
        _icon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath),
            Text = "GitUpdater",
            Visible = true,
            ContextMenuStrip = _menu = BuildMenu(),
        };
        _icon.DoubleClick += (_, _) => ShowWindow();
        _icon.BalloonTipClicked += (_, _) => ShowWindow();

        _interval.Tick += async (_, _) => { if (!_menu.Paused) await _c.RunAsync("automática"); };
        var ui = SynchronizationContext.Current!;
        _c.SettingsChanged += (_, _) => { ApplySchedule(firstTime: false); ui.Post(_ => RestartIfThemeChanged(), null); };
        // Con el tema automático, se sigue a Windows.
        _themeWatch = (_, e) => { if (e.Category == UserPreferenceCategory.General) ui.Post(_ => RestartIfThemeChanged(), null); };
        SystemEvents.UserPreferenceChanged += _themeWatch;
        _c.RunFinished += (_, _) => ui.Post(_ => RestartIfThemeChanged(), null);
        _c.RunStarted += (_, _) => _icon.Text = "GitUpdater — actualizando…";
        _c.RunFinished += (_, r) => OnFinished(r.Record);
        _c.RunCancelled += (_, _) => SetTooltip();
        _c.GitMissing += (_, _) =>
        {
            _icon.ShowBalloonTip(10000, "GitUpdater: falta git",
                "No se encuentra git en este equipo. Abre GitUpdater para descargarlo e instalarlo.", ToolTipIcon.Warning);
        };
        _c.Failed += (_, msg) =>
        {
            SetTooltip();
            _icon.ShowBalloonTip(8000, "GitUpdater", msg, ToolTipIcon.Warning);
        };

        _guard = new ShutdownGuard(_c, ShowWindow);
        ApplySchedule(firstTime: !restarted, background);
        SetTooltip();
        if (!background) ShowWindow();
    }

    private TrayMenu BuildMenu() => new(_c, new TrayActions(
        Open: ShowWindow,
        Update: async () => await _c.RunAsync("manual"),
        Check: async () => await _c.RunAsync("comprobación", RunMode.Check),
        Push: async () => { ShowWindow(); await _form!.CheckAndPushAsync(); },
        Cancel: () => { _c.Cancel(); _form?.CancelAction(); },
        Explore: async () => { ShowWindow(); await _form!.ExploreAsync(); },
        Settings: () => { ShowWindow(); _form!.OpenSettings(); },
        Help: () => { ShowWindow(); _form!.OpenHelp(); },
        PauseChanged: SetTooltip,
        Exit: ExitApp))
    {
        WindowBusy = () => _form?.IsBusy == true,
    };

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

    /// <summary>El tema se aplica al arrancar. Si ahora toca otro, se reinicia, pero nunca con algo a medias.</summary>
    private void RestartIfThemeChanged()
    {
        if (_exiting || Themes.Resolve(_c.Settings.Theme, Theming.SystemIsDark()).Key == Theming.Current.Key) return;
        if (_c.IsRunning || _form?.IsBusy == true || Application.OpenForms.Cast<Form>().Any(f => f.Modal)) return;
        var args = _form is { IsDisposed: false, Visible: true } ? "--restart" : "--restart --background";
        _exiting = true;
        _form?.Close(); // guarda tamaño y columnas
        System.Diagnostics.Process.Start(Application.ExecutablePath, args);
        ExitApp();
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
                if (!_menu.Paused) await _c.RunAsync("al iniciar");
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
        if (_menu.Paused) text = "En pausa · " + text;
        _icon.Text = text.Length > 63 ? text[..63] : text; // límite de NotifyIcon.Text
    }

    /// <summary>Igual que «Salir» en el menú; lo pide el instalador.</summary>
    public void RequestExit() => ExitApp();

    private void ExitApp()
    {
        _exiting = true;
        SystemEvents.UserPreferenceChanged -= _themeWatch;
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
            _guard.Dispose();
            _interval.Dispose();
            _startTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
