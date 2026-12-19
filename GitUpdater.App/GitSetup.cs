using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Descarga e instala git cuando no está en el equipo, con permiso del usuario.</summary>
public static class GitSetup
{
    /// <summary>Devuelve true si git ha quedado instalado y localizado.</summary>
    public static Task<bool> OfferInstallAsync(IWin32Window owner, AppController controller) => RunAsync(owner, controller, "Falta git",
        "GitUpdater necesita git y no lo encuentra en este equipo.");

    public static Task<bool> OfferUpdateAsync(IWin32Window owner, AppController controller, ProductVersion p) => RunAsync(owner, controller, "Actualizar git",
        $"Hay Git {p.Latest} (tienes {p.Installed}). Cierra antes las terminales y editores que estén usando git.");

    private static async Task<bool> RunAsync(IWin32Window owner, AppController controller, string title, string why)
    {
        var ask = MessageBox.Show(owner,
            why + "\n\n" +
            $"Puedo descargar el instalador oficial de Git for Windows ({GitInstaller.SourceName}, unos 60 MB), " +
            "comprobar su firma digital e instalarlo. Windows te pedirá permiso de administrador.\n\n" +
            "¿Quieres descargarlo e instalarlo ahora?",
            title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ask != DialogResult.Yes) return false;

        string installer, signer;
        using (var progress = new ProgressDialog("Buscando la última versión de git…"))
        {
            progress.Show(owner);
            try
            {
                var release = await GitInstaller.FindLatestAsync(progress.Token);
                progress.SetTitle($"Descargando Git {release.Version}…");
                (installer, signer) = await GitInstaller.DownloadAndVerifyAsync(release, progress.Progress, progress.Token);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                progress.Hide();
                MessageBox.Show(owner, "No se pudo descargar git:\n\n" + ex.Message + "\n\nPuedes instalarlo a mano desde https://git-scm.com/download/win",
                    title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        var busy = controller.Git is { } current ? GitInstaller.RunningFromGit(current.Executable) : Array.Empty<string>();
        var warning = busy.Count == 0 ? "" : $"\n\nAhora mismo hay programas usando git ({string.Join(", ", busy)}). " +
            "Cierra antes las terminales, editores y asistentes que lo usen, o la instalación puede fallar.";
        var go = MessageBox.Show(owner,
            $"Descarga completada y verificada.\n\nFirmado por: {signer}{warning}\n\n¿Instalar ahora? Windows te pedirá permiso de administrador.",
            "Instalar git", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (go != DialogResult.Yes) { TryDelete(installer); return false; }

        ActionOutcome outcome;
        using (var wait = new ProgressDialog("Instalando git… (puede tardar un minuto)"))
        {
            wait.Show(owner);
            outcome = await GitInstaller.InstallAsync(installer, CancellationToken.None);
        }
        TryDelete(installer);

        controller.RefreshGit();
        if (!outcome.Ok || controller.Git is null)
        {
            MessageBox.Show(owner, outcome.Ok ? "git se ha instalado, pero GitUpdater aún no lo encuentra. Cierra y vuelve a abrir GitUpdater." : outcome.Message,
                "Instalar git", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        MessageBox.Show(owner, $"git está instalado ({controller.Git.Executable}). Ya puedes actualizar tus repositorios.",
            "Instalar git", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return true;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            Directory.Delete(Path.GetDirectoryName(path)!);
        }
        catch { /* queda en la carpeta temporal */ }
    }
}
