using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Versiones de git y .NET: las instaladas, las últimas y la opción de actualizar.</summary>
public sealed class UpdatesForm : ThemedForm
{
    private readonly AppController _c;
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, ShowItemToolTips = true };
    private readonly Label _status = new() { Dock = DockStyle.Top, Height = 30, Padding = new Padding(8, 8, 8, 0), Text = "Consultando…" };
    private readonly Button _update = DialogKit.Btn("Actualizar…");

    public UpdatesForm(AppController controller, IReadOnlyList<ProductVersion>? known = null)
    {
        _c = controller;
        DialogKit.Setup(this, "Actualizaciones de git y .NET", new Size(640, 220));
        _list.Columns.Add("Programa", 220);
        _list.Columns.Add("Instalada", 140);
        _list.Columns.Add("Última", 140);
        _list.Columns.Add("Estado", 130);
        _list.SelectedIndexChanged += (_, _) => _update.Enabled = Selected is { HasUpdate: true };
        _list.ItemActivate += async (_, _) => await UpdateAsync();
        _update.Enabled = false;
        _update.Click += async (_, _) => await UpdateAsync();
        var again = DialogKit.Btn("Volver a comprobar");
        again.Click += async (_, _) => await LoadAsync();
        var close = DialogKit.Btn("Cerrar", DialogResult.Cancel);
        CancelButton = close;
        Controls.Add(_list);
        Controls.Add(_status);
        Controls.Add(DialogKit.Buttons(close, _update, again));
        Menus.Attach(_list, menu =>
        {
            if (Selected is not { } p) return;
            menu.Add(_update);
            menu.Copy("Copiar versiones", $"{p.Name}: instalada {p.Installed ?? "—"}, última {p.Latest ?? "—"}");
        });
        Shown += async (_, _) => { if (known is null) await LoadAsync(); else Fill(known); };
    }

    private ProductVersion? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as ProductVersion : null;

    private async Task LoadAsync()
    {
        _status.Text = "Consultando…";
        var found = await Task.WhenAll(UpdateCheck.GitAsync(_c.Account), UpdateCheck.DotNetAsync());
        if (!IsDisposed) Fill(found);
    }

    public void Fill(IReadOnlyList<ProductVersion> products)
    {
        _list.Items.Clear();
        foreach (var p in products)
        {
            var state = p.HasUpdate ? "Hay una nueva" : p.Latest is null ? "Sin comprobar" : p.Installed is null ? "—" : "Al día";
            _list.Items.Add(new ListViewItem(new[] { p.Name, p.Installed ?? "—", p.Latest ?? "—", state }) { Tag = p, ToolTipText = p.Note });
        }
        var notes = string.Join("  ", products.Where(p => p.Note.Length > 0).Select(p => $"{p.Name}: {p.Note}"));
        _status.Height = notes.Length > 0 ? 52 : 30;
        _status.Text = notes.Length > 0 ? notes
            : products.Any(p => p.HasUpdate) ? "Elige el programa y pulsa «Actualizar…»." : "Todo está al día.";
        if (_list.Items.Cast<ListViewItem>().FirstOrDefault(i => ((ProductVersion)i.Tag!).HasUpdate) is { } first) first.Selected = true;
    }

    private async Task UpdateAsync()
    {
        if (Selected is not { HasUpdate: true } p) return;
        if (_c.IsRunning) { DialogKit.Warn(this, "Hay una ejecución en marcha. Espera a que termine."); return; }
        var isGit = p.Name.StartsWith("Git", StringComparison.Ordinal);
        var changed = isGit ? await GitSetup.OfferUpdateAsync(this, _c, p) : await DotNetSetup.OfferUpdateAsync(this, p);
        if (changed && !IsDisposed) await LoadAsync();
    }
}

/// <summary>Descarga de Microsoft el Desktop Runtime nuevo, comprueba su firma y lo instala, con permiso del usuario.</summary>
internal static class DotNetSetup
{
    public static async Task<bool> OfferUpdateAsync(IWin32Window owner, ProductVersion p)
    {
        const string title = "Actualizar .NET";
        if (MessageBox.Show(owner, $"Hay .NET {p.Latest} (tienes {p.Installed}).\n\nPuedo descargar el instalador oficial de Microsoft (unos 55 MB), " +
                "comprobar su firma digital e instalarlo. Windows te pedirá permiso de administrador.\n\n¿Descargarlo e instalarlo ahora?",
                title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;

        var dir = Path.Combine(Path.GetTempPath(), "GitUpdater-setup", Guid.NewGuid().ToString("N")[..8]);
        var installer = Path.Combine(dir, "windowsdesktop-runtime-win-x64.exe");
        try
        {
            Directory.CreateDirectory(dir);
            using (var progress = new ProgressDialog("Descargando .NET…"))
            {
                progress.Show(owner);
                await Downloader.DownloadAsync(UpdateCheck.DotNetInstallerUrl, installer, progress.Progress, progress.Token);
            }
            if (!Authenticode.IsValid(installer, out var signer) || !signer.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("El archivo descargado no tiene una firma válida de Microsoft, así que no se ejecutará.");

            var psi = new System.Diagnostics.ProcessStartInfo(installer, "/install /passive /norestart") { UseShellExecute = true, Verb = "runas" };
            using var process = System.Diagnostics.Process.Start(psi)!;
            await process.WaitForExitAsync();
            // 3010: instalado, pendiente de reiniciar Windows.
            if (process.ExitCode is not (0 or 3010)) throw new InvalidOperationException($"El instalador terminó con el código {process.ExitCode}.");
            ActivityLog.Success("instalar", "✓ .NET actualizado");
            DialogKit.Warn(owner, process.ExitCode == 3010 ? ".NET está instalado. Reinicia Windows para terminar." : ".NET está actualizado.");
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; } // permiso cancelado
        catch (Exception ex)
        {
            ActivityLog.Error("instalar", "✗ " + ex.Message);
            DialogKit.Warn(owner, "No se pudo actualizar .NET:\n\n" + ex.Message);
            return false;
        }
        finally
        {
            try { File.Delete(installer); Directory.Delete(dir); }
            catch { /* queda en la carpeta temporal */ }
        }
    }
}
