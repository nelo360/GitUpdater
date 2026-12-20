using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

/// <summary>Un remoto, sin las credenciales que pudiera llevar su dirección.</summary>
public sealed record RemoteInfo(string Name, string Url, string Server, string Protocol, string? Web, bool Primary)
{
    /// <summary>«usuario/proyecto», o la dirección entera si no tiene página web.</summary>
    public string Project => Web is { } web && Uri.TryCreate(web, UriKind.Absolute, out var uri) ? uri.AbsolutePath.Trim('/') : Url;
}

/// <summary>Lo que se sabe de un repositorio sin preguntar a ningún servidor.</summary>
public sealed record RepoDetails(List<RemoteInfo> Remotes, string DefaultBranch, int Commits, List<string> Authors,
    DateTimeOffset? First, DateTimeOffset? Last, long SizeBytes, bool Lfs, int Submodules, string UserName, string UserEmail, bool OwnIdentity);

public enum Visibility { Unknown, Public, Private }

public static class RepoInfo
{
    public static async Task<RepoDetails> ReadAsync(GitRunner git, string repo, CancellationToken ct = default)
    {
        Task<GitResult> Git(params string[] args) => git.RunAsync(repo, args, ct);

        var remotes = await RemotesAsync(git, repo, ct);

        var branch = "";
        if (remotes.Count > 0 && await Git("symbolic-ref", "--quiet", "--short", $"refs/remotes/{remotes[0].Name}/HEAD") is { Ok: true } head)
            branch = head.Text[(remotes[0].Name.Length + 1)..];

        var commits = 0;
        var authors = new List<string>();
        DateTimeOffset? first = null, last = null;
        if (await Git("rev-list", "--count", "HEAD") is { Ok: true } count && int.TryParse(count.Text, out commits))
        {
            // Cada línea: «  12\tNombre <correo>», de más a menos commits.
            authors = (await Git("shortlog", "-sne", "HEAD")).Lines.Select(l => l.Trim())
                .OrderByDescending(l => int.TryParse(l.Split('\t')[0], out var n) ? n : 0).ToList();
            static DateTimeOffset? Date(string s) => DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
            last = Date((await Git("log", "-1", "--format=%aI", "HEAD")).Text);
            first = (await Git("log", "--max-parents=0", "--format=%aI", "HEAD")).Lines.Select(Date).Min();
        }

        // «size» son los objetos sueltos y «size-pack» los empaquetados, los dos en KiB.
        var size = (await Git("count-objects", "-v")).Lines.Select(l => l.Split(": ", 2))
            .Where(p => p.Length == 2 && p[0] is "size" or "size-pack").Sum(p => long.TryParse(p[1], out var kb) ? kb * 1024 : 0);

        var lfs = false;
        foreach (var file in (await Git("ls-files", "--", ".gitattributes", "*/.gitattributes")).Lines)
            lfs |= File.Exists(Path.Combine(repo, file)) && File.ReadAllText(Path.Combine(repo, file)).Contains("filter=lfs");
        var modules = File.Exists(Path.Combine(repo, ".gitmodules"))
            ? (await Git("config", "-f", ".gitmodules", "--get-regexp", @"^submodule\..*\.path$")).Lines.Count : 0;

        return new(remotes, branch, commits, authors, first, last, size, lfs, modules,
            (await Git("config", "--get", "user.name")).Text, (await Git("config", "--get", "user.email")).Text,
            (await Git("config", "--local", "--get", "user.email")).Ok);
    }

    /// <summary>Los remotos, el primero el que se usa para bajar. No pregunta a ningún servidor.</summary>
    public static async Task<List<RemoteInfo>> RemotesAsync(GitRunner git, string repo, CancellationToken ct = default)
    {
        var remotes = new List<RemoteInfo>();
        foreach (var (name, url) in await Remotes.ListAsync(git, repo, ct))
            remotes.Add(new(name, WithoutCredentials(url), RemoteUrl.Server(url), Protocol(url), RemoteUrl.ToWebUrl(WithoutCredentials(url)), remotes.Count == 0));
        return remotes;
    }

    /// <summary>«🔒 Privado»… «null» es que aún se está preguntando; una carpeta local no tiene visibilidad.</summary>
    public static string VisibilityLabel(RemoteInfo remote, Visibility? visibility) => remote.Protocol == "carpeta local" ? "" : visibility switch
    {
        Visibility.Public => "🌐 Público",
        Visibility.Private => "🔒 Privado",
        Visibility.Unknown => "visibilidad sin determinar",
        _ => "comprobando…",
    };

    /// <summary>«GitLab · usuario/proyecto · 🔒 Privado · HTTPS».</summary>
    public static string Describe(RemoteInfo remote, Visibility? visibility) => string.Join(" · ", new[]
    {
        remote.Server, remote.Project, VisibilityLabel(remote, visibility), remote.Protocol == "carpeta local" ? "" : remote.Protocol,
    }.Where(p => p.Length > 0));

    public static string WithoutCredentials(string url) => Regex.Replace(url.Trim(), @"^(https?://)[^/@]*@", "$1", RegexOptions.IgnoreCase);

    private static string Protocol(string url) => RemoteUrl.Server(url) == "carpeta local" ? "carpeta local"
        : url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "HTTPS"
        : url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "HTTP"
        : url.StartsWith("git://", StringComparison.OrdinalIgnoreCase) ? "git" : "SSH";

    // ── ¿Público o privado? ──────────────────────────────────────────────────────

    private static string CacheFile => Path.Combine(AppPaths.DataDir, "visibilidad.json");
    private static readonly TimeSpan CacheTime = TimeSpan.FromDays(7);
    private static readonly object CacheGate = new();

    private sealed record Known(Visibility Visibility, DateTime When);

    /// <summary>
    /// Pregunta al servidor sin ninguna credencial: si enseña las ramas, es público; si pide iniciar sesión, privado.
    /// La respuesta se guarda una semana. «Unknown» si no hay forma de saberlo (sin conexión, carpeta local…).
    /// </summary>
    public static async Task<Visibility> VisibilityAsync(GitRunner git, string remote, bool refresh = false, CancellationToken ct = default)
    {
        var url = WithoutCredentials(remote);
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = RemoteUrl.ChangeProtocol(url, toSsh: false) ?? "";
        if (url.Length == 0) return Visibility.Unknown;

        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16];
        if (!refresh && LoadCache().TryGetValue(key, out var known) && DateTime.UtcNow - known.When < CacheTime) return known.Visibility;

        // Con una carpeta vacía como perfil no hay configuración del usuario (que podría convertir la dirección
        // a SSH o añadir cabeceras) ni archivo netrc; además se anulan los gestores de contraseñas.
        var empty = Path.Combine(AppPaths.DataDir, "anonimo");
        Directory.CreateDirectory(empty);
        var env = new Dictionary<string, string>
        {
            ["HOME"] = empty, ["XDG_CONFIG_HOME"] = empty, ["GIT_CONFIG_GLOBAL"] = Path.Combine(empty, "gitconfig"),
            ["GIT_ASKPASS"] = "", ["SSH_ASKPASS"] = "",
        };
        var res = await git.RunAsync(empty, new[] { "-c", "credential.helper=", "-c", "core.askPass=", "-c", "http.emptyAuth=false", "ls-remote", "--heads", "--", url },
            ct, TimeSpan.FromSeconds(20), silent: true, env: env);
        var visibility = res.Ok ? Visibility.Public
            : res.Message.Contains("could not read Username") || res.Message.Contains("Authentication failed") ? Visibility.Private
            : Visibility.Unknown;

        if (visibility != Visibility.Unknown)
            lock (CacheGate)
            {
                var all = LoadCache();
                all[key] = new(visibility, DateTime.UtcNow);
                try { File.WriteAllText(CacheFile, JsonSerializer.Serialize(all)); } catch (IOException) { /* se volverá a preguntar */ }
            }
        return visibility;
    }

    private static Dictionary<string, Known> LoadCache()
    {
        try
        {
            if (File.Exists(CacheFile)) return JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllText(CacheFile)) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException) { /* caché estropeada: se rehace */ }
        return new();
    }
}
