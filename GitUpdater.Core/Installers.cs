using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

public sealed record GitRelease(string Version, string FileName, string Url, long Size, string? Sha256);

/// <summary>Descarga e instala Git for Windows cuando no hay git en el equipo.</summary>
public static class GitInstaller
{
    public const string SourceName = "github.com/git-for-windows/git";
    private const string LatestApi = "https://api.github.com/repos/git-for-windows/git/releases/latest";

    private static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GitUpdater", "1.0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    /// <summary>Busca la última versión publicada (instalador de 64 bits).</summary>
    public static async Task<GitRelease> FindLatestAsync(CancellationToken ct = default)
    {
        ActivityLog.Info("descarga", "Buscando la última versión de git en " + SourceName + "…");
        using var http = NewClient();
        using var json = await http.GetStreamAsync(LatestApi, ct);
        using var doc = await JsonDocument.ParseAsync(json, cancellationToken: ct);
        var release = ParseRelease(doc.RootElement);
        ActivityLog.Success("descarga", $"Última versión: Git {release.Version} ({release.Size / 1048576.0:0.0} MB)");
        return release;
    }

    public static GitRelease ParseRelease(JsonElement release)
    {
        var tag = release.GetProperty("tag_name").GetString() ?? "";
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (!Regex.IsMatch(name, @"^Git-\d[\d.]*-64-bit\.exe$")) continue; // no los portables ni MinGit

            var url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !uri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La dirección de descarga no es de github.com.");

            string? sha = null;
            if (asset.TryGetProperty("digest", out var d) && d.GetString() is { } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                sha = digest["sha256:".Length..];
            return new GitRelease(tag.TrimStart('v'), name, url, asset.GetProperty("size").GetInt64(), sha);
        }
        throw new InvalidOperationException("No se encontró el instalador de 64 bits en la última versión.");
    }

    /// <summary>Descarga el instalador a una carpeta nueva y comprueba su suma SHA-256 (si GitHub la publica) y su firma.</summary>
    public static async Task<(string Path, string Signer)> DownloadAndVerifyAsync(GitRelease release, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "GitUpdater-setup", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, release.FileName);

        await Downloader.DownloadAsync(release.Url, path, progress, ct);

        if (release.Sha256 is not null)
        {
            ActivityLog.Info("descarga", "Comprobando la suma SHA-256…");
            await using var fs = File.OpenRead(path);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (!actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                ActivityLog.Error("descarga", "✗ la suma SHA-256 no coincide con la publicada: se descarta el archivo");
                throw new InvalidOperationException("La descarga está dañada o no es la publicada: la suma SHA-256 no coincide.");
            }
            ActivityLog.Success("descarga", "✓ SHA-256 correcta");
        }

        ActivityLog.Info("descarga", "Comprobando la firma digital…");
        if (!Authenticode.IsValid(path, out var signer))
        {
            File.Delete(path);
            ActivityLog.Error("descarga", "✗ firma digital no válida: se descarta el archivo");
            throw new InvalidOperationException("El instalador no tiene una firma digital válida, así que no se ejecutará.");
        }
        ActivityLog.Success("descarga", "✓ firma válida: " + signer);
        return (path, signer);
    }

    /// <summary>Programas abiertos desde la carpeta de git: con ellos en marcha el instalador no puede sustituir sus archivos.</summary>
    public static IReadOnlyList<string> RunningFromGit(string gitExecutable)
    {
        // git.exe está en <instalación>\cmd (o \bin).
        var root = Path.GetDirectoryName(Path.GetDirectoryName(gitExecutable));
        if (string.IsNullOrEmpty(root)) return Array.Empty<string>();
        root += Path.DirectorySeparatorChar;

        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in System.Diagnostics.Process.GetProcesses())
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true) names.Add(process.ProcessName);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { } // de otro usuario o ya cerrado
            }
        return names.ToList();
    }

    /// <summary>Ejecuta el instalador sin ventanas. Windows pide permiso de administrador.</summary>
    public static async Task<ActionOutcome> InstallAsync(string installerPath, CancellationToken ct)
    {
        try
        {
            // El registro del instalador dice por qué falla; el código de salida, casi nada.
            Directory.CreateDirectory(AppPaths.LogsDir);
            var log = Path.Combine(AppPaths.LogsDir, "instalador-git.txt");
            var psi = new System.Diagnostics.ProcessStartInfo(installerPath, $"/VERYSILENT /NORESTART /SUPPRESSMSGBOXES /NOCANCEL /SP- /LOG=\"{log}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            ActivityLog.Info("instalar", "Ejecutando el instalador de git (Windows pide permiso de administrador)…");
            using var p = System.Diagnostics.Process.Start(psi)!;
            await p.WaitForExitAsync(ct);
            if (p.ExitCode == 0) { ActivityLog.Success("instalar", "✓ git instalado"); return new(true, "git instalado."); }
            ActivityLog.Error("instalar", $"✗ el instalador terminó con el código {p.ExitCode}");
            return new(false, $"El instalador terminó con el código {p.ExitCode}." + (File.Exists(log) ? $"\n\nEl detalle está en:\n{log}" : ""));
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            ActivityLog.Warning("instalar", "⊘ se canceló el permiso de administrador");
            return new(false, "Se canceló el permiso de administrador, así que no se ha instalado.");
        }
    }
}

public static class Downloader
{
    public static async Task DownloadAsync(string url, string destination, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        ActivityLog.Info("descarga", "Descargando " + url);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GitUpdater", "1.0"));
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? -1;
        var nextMark = 10; // se anota cada 10 % (o cada 10 MB si no se sabe el tamaño)
        long nextBytes = 10L << 20;

        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(destination);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            progress?.Report((done, total));
            if (total > 0 && done * 100 / total >= nextMark)
            {
                ActivityLog.Info("descarga", $"  {nextMark} %  ({done / 1048576.0:0.0} de {total / 1048576.0:0.0} MB)");
                nextMark = (int)(done * 100 / total / 10 + 1) * 10;
            }
            else if (total <= 0 && done >= nextBytes)
            {
                ActivityLog.Info("descarga", $"  {done / 1048576.0:0} MB");
                nextBytes += 10L << 20;
            }
        }
        ActivityLog.Success("descarga", $"✓ descarga completa ({done / 1048576.0:0.0} MB, {clock.Elapsed.TotalSeconds:0.0} s)");
    }
}
