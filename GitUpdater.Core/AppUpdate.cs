using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace GitUpdater.Core;

/// <summary>Una versión publicada de GitUpdater: número, novedades y archivos para descargar.</summary>
public sealed record AppRelease(string Version, string Notes, IReadOnlyDictionary<string, string> Files)
{
    public string SetupName => $"GitUpdater-Setup-{Version}.exe";
}

/// <summary>Actualizador interno: mira las Releases del proyecto en GitLab, descarga y comprueba la huella.</summary>
public static class AppUpdate
{
    public const string ProjectPage = "https://gitlab.com/nelo360/gitupdater";
    private const string Api = "https://gitlab.com/api/v4/projects/nelo360%2Fgitupdater/releases?per_page=1";
    public const string ExeName = "GitUpdater.exe";
    public const string SumsName = "SHA256SUMS.txt";

    /// <summary>La primera de la lista (la más reciente) o null si no hay ninguna con número de versión.</summary>
    public static AppRelease? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) return null;
        var release = doc.RootElement[0];
        var version = (release.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V');
        if (!System.Version.TryParse(version, out _)) return null;

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (release.TryGetProperty("assets", out var assets) && assets.TryGetProperty("links", out var links))
            foreach (var link in links.EnumerateArray())
                if (link.GetProperty("name").GetString() is { } name && link.GetProperty("url").GetString() is { } url && IsTrusted(url))
                    files[name] = url;
        var notes = release.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
        return new AppRelease(version, notes, files);
    }

    /// <summary>Solo se descarga del propio GitLab y por HTTPS.</summary>
    public static bool IsTrusted(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Equals("gitlab.com", StringComparison.OrdinalIgnoreCase);

    private static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GitUpdater/1.0");
        return http;
    }

    public static async Task<AppRelease?> LatestAsync(CancellationToken ct = default)
    {
        using var http = Client();
        using var response = await http.GetAsync(Api, ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new InvalidOperationException("No se puede leer el proyecto de GitLab: tiene que ser público.");
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(ct));
    }

    /// <summary>La huella de <paramref name="file"/> en un SHA256SUMS («huella  nombre» por línea).</summary>
    public static string? HashFor(string sums, string file) => sums.Split('\n')
        .Select(l => l.Trim().Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries))
        .Where(p => p.Length == 2 && p[1].TrimStart(' ', '*').Equals(file, StringComparison.OrdinalIgnoreCase))
        .Select(p => p[0]).FirstOrDefault(h => h.Length == 64);

    public static bool Matches(string path, string sha256)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Descarga un archivo de la versión y solo lo entrega si su huella coincide.</summary>
    public static async Task<string> DownloadAsync(AppRelease release, string file, string folder, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        if (!release.Files.TryGetValue(file, out var url) || !release.Files.TryGetValue(SumsName, out var sumsUrl))
            throw new InvalidOperationException($"La versión {release.Version} no trae «{file}» o sus huellas.");
        using var http = Client();
        var expected = HashFor(await http.GetStringAsync(sumsUrl, ct), file)
            ?? throw new InvalidOperationException($"No hay huella de «{file}».");

        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, file);
        using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using var from = await response.Content.ReadAsStreamAsync(ct);
            await using var to = File.Create(target);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await from.ReadAsync(buffer, ct)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress?.Report((int)(done * 100 / total));
            }
        }
        if (Matches(target, expected)) return target;
        File.Delete(target);
        throw new InvalidOperationException("La descarga no coincide con su huella: se ha descartado.");
    }

    public static string OldCopy(string exe) => exe + ".old";

    /// <summary>Pone el nuevo en el sitio del actual. Windows deja renombrar un .exe en marcha, no sobrescribirlo.</summary>
    public static void Swap(string exe, string replacement)
    {
        var old = OldCopy(exe);
        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);
        try { File.Move(replacement, exe); }
        catch
        {
            File.Move(old, exe); // se deja como estaba
            throw;
        }
    }
}
