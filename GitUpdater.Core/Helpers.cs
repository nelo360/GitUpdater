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
    /// <summary>
    /// Convierte la dirección de un remoto (ssh, scp o https) en la página web del repositorio.
    /// Devuelve null si no es un servidor web (una carpeta local, por ejemplo).
    /// </summary>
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
