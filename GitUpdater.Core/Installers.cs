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
        using var http = NewClient();
        using var json = await http.GetStreamAsync(LatestApi, ct);
        using var doc = await JsonDocument.ParseAsync(json, cancellationToken: ct);
        return ParseRelease(doc.RootElement);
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
            await using var fs = File.OpenRead(path);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (!actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                throw new InvalidOperationException("La descarga está dañada o no es la publicada: la suma SHA-256 no coincide.");
            }
        }

        if (!Authenticode.IsValid(path, out var signer))
        {
            File.Delete(path);
            throw new InvalidOperationException("El instalador no tiene una firma digital válida, así que no se ejecutará.");
        }
        return (path, signer);
    }

    /// <summary>Ejecuta el instalador sin ventanas. Windows pide permiso de administrador.</summary>
    public static async Task<ActionOutcome> InstallAsync(string installerPath, CancellationToken ct)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(installerPath, "/VERYSILENT /NORESTART /SUPPRESSMSGBOXES /NOCANCEL /SP-")
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            await p.WaitForExitAsync(ct);
            return p.ExitCode == 0 ? new(true, "git instalado.") : new(false, $"El instalador terminó con el código {p.ExitCode}.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new(false, "Se canceló el permiso de administrador, así que no se ha instalado.");
        }
    }
}

public static class Downloader
{
    public static async Task DownloadAsync(string url, string destination, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GitUpdater", "1.0"));
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? -1;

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
        }
    }
}
