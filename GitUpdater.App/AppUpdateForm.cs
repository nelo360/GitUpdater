#if FULL
using System.Diagnostics;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Busca, enseña las novedades y, si el usuario quiere, instala la versión nueva. Solo en la versión completa.</summary>
public sealed class AppUpdateForm : ThemedForm
{
    private readonly AppController _c;
    private readonly Label _status = new() { Dock = DockStyle.Top, Height = 48, Padding = new Padding(8, 8, 8, 0), UseMnemonic = false };
    private readonly TextBox _notes = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly ThemedProgress _progress = new() { Dock = DockStyle.Bottom, Height = 8, Visible = false };
    private readonly Button _install = DialogKit.Btn("Actualizar ahora");
    private readonly CancellationTokenSource _cancel = new();
    private AppRelease? _release;

    public static string CurrentVersion => typeof(AppUpdateForm).Assembly.GetName().Version!.ToString(3);
    public static bool IsNewer(AppRelease release) => UpdateCheck.Compare(release.Version, CurrentVersion) > 0;

    /// <summary>La instalada tiene desinstalador al lado; la portable, no.</summary>
    private static bool Installed => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>Compilada para desarrollo (con su .dll al lado) no se sustituye a sí misma.</summary>
    private static bool Published => !File.Exists(Path.Combine(AppContext.BaseDirectory, "GitUpdater.dll"));

    public AppUpdateForm(AppController controller, AppRelease? known = null)
    {
        _c = controller;
        DialogKit.Setup(this, "Actualizar GitUpdater", new Size(600, 360));
        var web = DialogKit.Btn("Abrir la web");
        var close = DialogKit.Btn("Más tarde", DialogResult.Cancel);
        CancelButton = close;
        _install.Enabled = false;
        Controls.Add(_notes);
        Controls.Add(_progress);
        Controls.Add(_status);
        Controls.Add(DialogKit.Buttons(close, _install, web));
        web.Click += (_, _) => Process.Start(new ProcessStartInfo(AppUpdate.ProjectPage + "/-/releases") { UseShellExecute = true });
        _install.Click += async (_, _) => await InstallAsync();
        FormClosed += (_, _) => _cancel.Cancel();
        Shown += async (_, _) => { if (known is null) await LoadAsync(); else Fill(known); };
    }

    private async Task LoadAsync()
    {
        _status.Text = "Consultando…";
        try
        {
            var release = await AppUpdate.LatestAsync(_cancel.Token);
            if (!IsDisposed) Fill(release);
        }
        catch (Exception ex) { if (!IsDisposed) _status.Text = "No se pudo comprobar: " + ex.Message; }
    }

    public void Fill(AppRelease? release)
    {
        _release = release;
        if (release is null) { _status.Text = $"Tienes la {CurrentVersion}. Todavía no hay versiones publicadas."; return; }
        var newer = IsNewer(release);
        _status.Text = newer ? $"Hay una versión nueva: {release.Version} (tienes la {CurrentVersion})." : $"Tienes la última versión ({CurrentVersion}).";
        _notes.Text = release.Notes.ReplaceLineEndings(Environment.NewLine);
        _notes.Select(0, 0);
        _install.Enabled = newer;
    }

    private async Task InstallAsync()
    {
        if (_release is not { } release) return;
        if (!Published) { _status.Text = "Esta es una compilación de desarrollo: no se actualiza sola."; return; }
        if (_c.IsRunning) { _status.Text = "Hay una actualización de repositorios en marcha: espera a que termine."; return; }

        _install.Enabled = false;
        _progress.Visible = true;
        _status.Text = $"Descargando la {release.Version}…";
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "gitupdater-" + Guid.NewGuid().ToString("N")[..8]);
            var installed = Installed;
            var progress = new Progress<int>(p => { if (!IsDisposed) _progress.Value = Math.Clamp(p, 0, 100); });
            var file = await AppUpdate.DownloadAsync(release, installed ? release.SetupName : AppUpdate.ExeName, folder, progress, _cancel.Token);
            if (_c.IsRunning) { _status.Text = "Ha empezado una actualización de repositorios: vuelve a intentarlo al terminar."; _install.Enabled = true; return; }

            if (installed)
            {
                // El instalador pide a la aplicación que salga y la vuelve a abrir.
                _status.Text = "Instalando…";
                using var setup = Process.Start(new ProcessStartInfo(file, "/SILENT /SP- /SUPPRESSMSGBOXES /RELAUNCH=1") { UseShellExecute = true });
            }
            else
            {
                AppUpdate.Swap(Environment.ProcessPath!, file);
                using var next = Process.Start(Environment.ProcessPath!, "--restart");
                _c.RequestExit();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _status.Text = "No se pudo actualizar: " + ex.Message;
            _progress.Visible = false;
            _install.Enabled = true;
        }
    }
}
#endif
