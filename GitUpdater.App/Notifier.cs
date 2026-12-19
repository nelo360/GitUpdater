#if FULL
using System.Runtime.InteropServices;
using System.Security;
using GitUpdater.Core;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace GitUpdater.App;

/// <summary>Enseña los avisos como notificación de Windows o como mini barra. Solo en la versión completa.</summary>
public sealed class Notifier : IDisposable
{
    private const string AppId = "GitUpdater.App";

    private readonly SynchronizationContext _ui;
    private readonly Action<string> _clicked;
    private readonly List<ToastNotification> _toasts = new(); // hay que conservarlos para recibir las pulsaciones
    private MiniBar? _bar;

    public Notifier(SynchronizationContext ui, Action<string> clicked)
    {
        _ui = ui;
        _clicked = clicked;
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    // 2: aplicación a pantalla completa; 3: juego; 4: presentación.
    private static bool Fullscreen() => SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;

    public void Show(Notice notice, AppSettings s)
    {
        if (s.NotifyQuietFullscreen && Fullscreen()) return;
        _bar?.Close();
        if (s.NotifyStyle == NotifyOptions.WindowsStyle)
        {
            try { ShowToast(notice, s.NotifySound); return; }
            catch (Exception ex) { ActivityLog.Warning("aviso", $"Windows no ha admitido la notificación (0x{ex.HResult:X8}): {ex.Message}"); }
        }
        _bar = new MiniBar(notice, s.NotifySeconds, _clicked);
        _bar.Show();
        if (s.NotifySound) System.Media.SystemSounds.Asterisk.Play();
    }

    public static string ToastXml(Notice notice, bool sound)
    {
        static string E(string text) => SecurityElement.Escape(text);
        var actions = string.Concat(notice.Buttons.Select(b =>
            $"<action content=\"{E(NotifyOptions.ButtonText(b, notice.Pushable))}\" arguments=\"{b}\" activationType=\"foreground\"/>"));
        return $"<toast launch=\"{NotifyOptions.Details}\"><visual><binding template=\"ToastGeneric\"><text>{E(notice.Title)}</text><text>{E(notice.Body)}</text></binding></visual>" +
               (actions.Length > 0 ? $"<actions>{actions}</actions>" : "") + (sound ? "" : "<audio silent=\"true\"/>") + "</toast>";
    }

    private void ShowToast(Notice notice, bool sound)
    {
        Register();
        var xml = new XmlDocument();
        xml.LoadXml(ToastXml(notice, sound));
        var toast = new ToastNotification(xml);
        toast.Activated += (_, args) =>
        {
            var what = args is ToastActivatedEventArgs a ? a.Arguments : NotifyOptions.Details;
            _ui.Post(_ => _clicked(what), null);
        };
        var notifier = ToastNotificationManager.CreateToastNotifier(AppId);
        if (Disabled(notifier)) throw new InvalidOperationException("las notificaciones están desactivadas en Windows.");
        notifier.Show(toast);
        _toasts.Add(toast);
        if (_toasts.Count > 10) _toasts.RemoveAt(0);
    }

    /// <summary>Hasta que la aplicación no ha enviado su primera notificación, Windows no sabe responder («elemento no encontrado»): se envía igualmente.</summary>
    private static bool Disabled(ToastNotifier notifier)
    {
        try { return notifier.Setting != NotificationSetting.Enabled; }
        catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490)) { return false; }
    }

    /// <summary>Windows necesita saber el nombre y el icono de quien notifica (solo para este usuario).</summary>
    private static void Register()
    {
        var icon = Path.Combine(AppPaths.DataDir, "icon.png");
        if (!File.Exists(icon))
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            using var bitmap = Icon.ExtractAssociatedIcon(Application.ExecutablePath)!.ToBitmap();
            bitmap.Save(icon, System.Drawing.Imaging.ImageFormat.Png);
        }
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId);
        key.SetValue("DisplayName", "GitUpdater");
        key.SetValue("IconUri", icon);
    }

    public void Dispose() => _bar?.Close();
}

/// <summary>Barra pequeña junto al reloj. No quita el foco y espera mientras el ratón está encima.</summary>
public sealed class MiniBar : ThemedForm
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 200 };
    private int _left;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return p;
        }
    }

    public MiniBar(Notice notice, int seconds, Action<string> clicked)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _left = seconds * 1000;

        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Padding = new Padding(10, 8, 6, 8), BorderStyle = BorderStyle.FixedSingle };
        row.Controls.Add(new PictureBox { Image = Icon.ExtractAssociatedIcon(Application.ExecutablePath)!.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(22, 22), Margin = new Padding(0, 6, 8, 0) });
        row.Controls.Add(new Label { Text = notice.Title + "\n" + notice.Body.Split('\n')[0], AutoSize = true, MaximumSize = new Size(360, 0), UseMnemonic = false, Margin = new Padding(0, 0, 12, 0) });
        foreach (var button in notice.Buttons)
        {
            var b = DialogKit.Btn(NotifyOptions.ButtonText(button, notice.Pushable));
            b.Click += (_, _) => { Close(); clicked(button); };
            row.Controls.Add(b);
        }
        var close = new Button { Text = "×", Width = 32, Height = 27 };
        close.Click += (_, _) => Close();
        row.Controls.Add(close);
        Controls.Add(row);

        _timer.Tick += (_, _) =>
        {
            if (!Bounds.Contains(Cursor.Position) && (_left -= _timer.Interval) <= 0) Close();
        };
        if (seconds > 0) _timer.Start();
        SizeChanged += (_, _) => Place();
    }

    private void Place()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        Location = new Point(area.Right - Width - 12, area.Bottom - Height - 12);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Place();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        base.OnFormClosed(e);
    }
}
#endif
