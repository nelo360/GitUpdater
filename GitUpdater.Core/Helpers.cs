using System.Text.RegularExpressions;

namespace GitUpdater.Core;

/// <summary>Reconoce por el texto de los mensajes de git (que se piden en inglés con LC_ALL=C) qué ha fallado.</summary>
public static class GitErrors
{
    private static readonly string[] AuthPatterns =
    {
        "authentication failed",
        "could not read username",
        "could not read password",
        "terminal prompts disabled",
        "permission denied (publickey",
        "host key verification failed",
        "invalid username or password",
        "requested url returned error: 401",
        "requested url returned error: 403",
        "http basic: access denied",
        "support for password authentication was removed",
        "repository not found", // GitHub responde así cuando no tienes acceso o no has iniciado sesión
    };

    public static bool IsAuthFailure(string message) =>
        AuthPatterns.Any(p => message.Contains(p, StringComparison.OrdinalIgnoreCase));

    public static bool IsRemoteBranchGone(string message) =>
        message.Contains("no such ref was fetched", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("couldn't find remote ref", StringComparison.OrdinalIgnoreCase);

    public static bool IsPushRejectedNonFastForward(string message) =>
        message.Contains("non-fast-forward", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("fetch first", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("tip of your current branch is behind", StringComparison.OrdinalIgnoreCase);

    public static bool IsPushRejectedByServer(string message) =>
        message.Contains("protected branch", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("pre-receive hook declined", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("remote rejected", StringComparison.OrdinalIgnoreCase);
}

public static class RemoteUrl
{
    /// <summary>En qué servidor está un remoto, por su dirección: «GitHub», «GitLab», el nombre del equipo o «carpeta local».</summary>
    public static string Server(string remote)
    {
        remote = remote.Trim();
        var m = Regex.Match(remote, @"^(?:https?|ssh|git)://(?:[^@/]*@)?(?<host>[^/:?#]+)", RegexOptions.IgnoreCase);
        // La forma corta de SSH («git@equipo:ruta»). Una sola letra antes de «:» es una unidad de Windows.
        if (!m.Success && !remote.Contains("://")) m = Regex.Match(remote, @"^(?:[^@/\\:]+@)?(?<host>[^/\\:@]{2,}):");
        if (!m.Success) return "carpeta local";
        var host = m.Groups["host"].Value.ToLowerInvariant();
        bool Is(string domain) => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
        return Is("github.com") ? "GitHub" : Is("gitlab.com") ? "GitLab" : Is("bitbucket.org") ? "Bitbucket"
            : Is("codeberg.org") ? "Codeberg" : Is("dev.azure.com") || Is("visualstudio.com") ? "Azure DevOps" : host;
    }

    /// <summary>
    /// Convierte la dirección de un remoto (ssh, scp o https) en la página web del repositorio.
    /// Devuelve null si no es un servidor web (una carpeta local, por ejemplo).
    /// </summary>
    /// <summary>
    /// La misma dirección con el otro protocolo (SSH o HTTPS). Null si ya lo usa o no se sabe convertir
    /// (carpetas locales, puertos propios, alias de SSH o usuarios distintos de «git»).
    /// </summary>
    public static string? ChangeProtocol(string remote, bool toSsh)
    {
        remote = remote.Trim().TrimEnd('/');
        var pattern = toSsh
            ? @"^https://(?:[^@/]+@)?(?<host>[\w\-]+(?:\.[\w\-]+)+)/(?<path>[^?#]+)$"
            : @"^(?:git@(?<host>[\w\-]+(?:\.[\w\-]+)+):(?!/)|ssh://git@(?<host>[\w\-]+(?:\.[\w\-]+)+)/)(?<path>[^?#]+)$";
        var m = Regex.Match(remote, pattern, RegexOptions.IgnoreCase);
        if (!m.Success) return null;

        var path = m.Groups["path"].Value;
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
        var host = m.Groups["host"].Value;
        return toSsh ? $"git@{host}:{path}.git" : $"https://{host}/{path}.git";
    }

    /// <summary>La página de un commit en la web del repositorio.</summary>
    public static string CommitPage(string web, string hash) =>
        $"{web}/{(web.Contains("//bitbucket.org/", StringComparison.OrdinalIgnoreCase) ? "commits" : "commit")}/{hash}";

    /// <summary>La página de un tag en la web del repositorio.</summary>
    public static string TagPage(string web, string tag)
    {
        var path = web.Contains("//bitbucket.org/", StringComparison.OrdinalIgnoreCase) ? "src"
            : web.Contains("//gitlab.", StringComparison.OrdinalIgnoreCase) ? "-/tags" : "releases/tag";
        return $"{web}/{path}/{Uri.EscapeDataString(tag)}";
    }

    public static string? ToWebUrl(string remote)
    {
        remote = remote.Trim();
        if (remote.Length == 0) return null;
        if (Regex.IsMatch(remote, @"^[A-Za-z]:[\\/]") || remote.StartsWith(@"\\") || remote.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;

        string host, path;
        var scp = Regex.Match(remote, @"^(?:[\w.\-]+@)?(?<host>[\w.\-]+):(?!//)(?<path>.+)$");
        if (scp.Success && !remote.Contains("://"))
        {
            host = scp.Groups["host"].Value;
            path = scp.Groups["path"].Value;
        }
        else if (Uri.TryCreate(remote, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "ssh" or "git")
        {
            host = uri.Host;
            path = uri.AbsolutePath;
            if (uri.Scheme is "https" or "http" && !uri.IsDefaultPort) host += ":" + uri.Port; // el puerto de ssh no sirve para la web
        }
        else
        {
            return null;
        }

        path = path.Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
        if (host.Length == 0 || path.Length == 0 || !host.Contains('.') && !host.Contains(':')) return null;
        return $"https://{host}/{path}";
    }
}
