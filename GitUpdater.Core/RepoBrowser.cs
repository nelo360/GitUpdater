using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GitUpdater.Core;

/// <summary>Un commit de la lista del historial.</summary>
public sealed record CommitInfo(string Hash, string ShortHash, string Author, DateTimeOffset Date, bool IsMerge, string Subject);

/// <summary>El README de una rama: su nombre y su texto.</summary>
public sealed record ReadmeFile(string Name, string Text);

/// <summary>
/// Lee el historial y el README de un repositorio sin tocar sus archivos: de uno que ya está en el equipo
/// (mirando sus ramas remotas) o de una dirección cualquiera, mediante una copia temporal sin archivos.
/// </summary>
public sealed class RepoBrowser
{
    private const int CacheDays = 14;

    private readonly GitRunner _git;

    /// <summary>Carpeta que se consulta: el repositorio local o la copia temporal.</summary>
    public string Folder { get; }

    /// <summary>Dirección explorada, o null si es un repositorio del equipo.</summary>
    public string? Url { get; }

    private RepoBrowser(GitRunner git, string folder, string? url)
    {
        _git = git;
        Folder = folder;
        Url = url;
    }

    public DiffReader Diffs => new(_git, Folder);

    public GitRunner Runner => _git;

    public static RepoBrowser Local(GitRunner git, string repo) => new(git, repo, null);

    public static RepoBrowser Remote(GitRunner git, string url)
    {
        url = url.Trim();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16];
        return new(git, Path.Combine(CacheRoot, key), url);
    }

    public static string CacheRoot => Path.Combine(AppPaths.DataDir, "explorar");

    private Task<GitResult> Git(CancellationToken ct, params string[] args) =>
        _git.RunAsync(Folder, args, ct, interactive: true); // lo pide el usuario: git puede pedir que inicie sesión

    /// <summary>
    /// Trae del servidor lo último (fetch), o descarga la copia temporal la primera vez.
    /// No cambia ninguna rama local ni ningún archivo de un repositorio del equipo.
    /// </summary>
    public async Task<ActionOutcome> RefreshAsync(CancellationToken ct = default)
    {
        if (Url is null)
        {
            if ((await Git(ct, "remote")).Text.Length == 0) return new(true, "No tiene remoto: se muestra el historial local.");
            var fetch = await Git(ct, "fetch", "--all", "--prune");
            return fetch.Ok ? new(true, "Consultado el servidor.") : Failed(fetch);
        }

        if (RepoSetup.ValidateRemote("origin", Url) is { } reason) return new(false, reason);
        PruneCache();

        if (File.Exists(Path.Combine(Folder, "HEAD")))
        {
            var fetch = await Git(ct, "fetch", "--prune", "origin", "+refs/heads/*:refs/heads/*");
            if (!fetch.Ok) return Failed(fetch);
        }
        else
        {
            DeleteFolder(Folder); // restos de una descarga que se cortó
            Directory.CreateDirectory(CacheRoot);
            try
            {
                // Sin copia de trabajo y sin contenidos (blob:none): solo el historial; el README se pide al leerlo.
                var clone = await _git.RunGlobalAsync(new[] { "clone", "--bare", "--filter=blob:none", "--", Url, Folder }, ct);
                if (!clone.Ok)
                {
                    DeleteFolder(Folder);
                    return Failed(clone);
                }
            }
            catch (OperationCanceledException)
            {
                DeleteFolder(Folder);
                throw;
            }
        }
        Directory.SetLastWriteTimeUtc(Folder, DateTime.UtcNow);
        return new(true, "Consultado el servidor.");
    }

    private static ActionOutcome Failed(GitResult r) => new(false, (GitErrors.IsAuthFailure(r.Message)
        ? "No se pudo acceder al servidor: faltan credenciales o la dirección no es correcta."
        : "No se pudo consultar el servidor.") + "\n" + r.Message);

    /// <summary>
    /// Ramas que se pueden mirar, con la más interesante la primera: la que sigue la rama actual
    /// o, si no, la principal del servidor. En un repositorio del equipo, las remotas antes que las locales.
    /// </summary>
    public async Task<List<string>> BranchesAsync(CancellationToken ct = default)
    {
        var refs = (await Git(ct, "for-each-ref", "--format=%(refname)", "refs/remotes", "refs/heads")).Lines;
        var remotes = refs.Where(r => r.StartsWith("refs/remotes/") && !r.EndsWith("/HEAD")).Select(r => r["refs/remotes/".Length..]).ToList();
        var locals = refs.Where(r => r.StartsWith("refs/heads/")).Select(r => r["refs/heads/".Length..]).ToList();
        var all = remotes.Concat(locals).ToList();

        var preferred = new List<string>();
        if (Url is null)
        {
            var upstream = await Git(ct, "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}");
            if (upstream.Ok) preferred.Add(upstream.Text);
            var head = await Git(ct, "symbolic-ref", "--quiet", "--short", "refs/remotes/origin/HEAD");
            if (head.Ok) preferred.Add(head.Text);
            preferred.Add("origin/main");
            preferred.Add("origin/master");
        }
        else
        {
            var head = await Git(ct, "symbolic-ref", "--quiet", "--short", "HEAD");
            if (head.Ok) preferred.Add(head.Text);
        }

        var first = preferred.FirstOrDefault(all.Contains);
        if (first is not null)
        {
            all.Remove(first);
            all.Insert(0, first);
        }
        return all;
    }

    /// <summary>Todo el historial de una rama, del commit más reciente al más antiguo.</summary>
    public Task<List<CommitInfo>> HistoryAsync(string branch, CancellationToken ct = default) =>
        new LogReader(_git, Folder).ReadAsync(branch, ct);

    /// <summary>Lee una lista de commits de una rama o de un rango («a..b»).</summary>
    internal sealed class LogReader(GitRunner git, string folder)
    {
        public async Task<List<CommitInfo>> ReadAsync(string range, CancellationToken ct)
        {
            var log = await git.RunAsync(folder, new[] { "log", "--format=%H%x1f%h%x1f%an%x1f%aI%x1f%P%x1f%s", range, "--" }, ct);
            if (!log.Ok) throw new InvalidOperationException("No se pudo leer el historial:\n" + log.Message);

            var commits = new List<CommitInfo>();
            foreach (var line in log.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var f = line.TrimEnd('\r').Split('\u001f', 6);
                if (f.Length < 6) continue;
                DateTimeOffset.TryParse(f[3], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date);
                commits.Add(new CommitInfo(f[0], f[1], f[2], date, f[4].Contains(' '), f[5]));
            }
            return commits;
        }
    }

    /// <summary>Mensaje completo, autor y archivos cambiados de un commit.</summary>
    public async Task<string> CommitDetailAsync(string hash, CancellationToken ct = default)
    {
        // --name-status sin detectar renombrados: así no hace falta descargar el contenido de los archivos.
        var show = await Git(ct, "show", "--no-renames", "--name-status", "--date=format:%d/%m/%Y %H:%M",
            "--format=commit %H%nAutor:  %an <%ae>%nFecha:  %ad%n%n%B", hash, "--");
        return show.Ok ? show.Stdout.TrimEnd() : "No se pudo leer el commit:\n" + show.Message;
    }

    /// <summary>El README de la raíz en esa rama, o null si no tiene.</summary>
    public async Task<ReadmeFile?> ReadmeAsync(string branch, CancellationToken ct = default)
    {
        var tree = await Git(ct, "ls-tree", branch, "--");
        if (!tree.Ok) return null;

        // Cada línea: «modo tipo hash<TAB>nombre». Solo archivos normales (no carpetas ni enlaces simbólicos).
        var name = tree.Lines
            .Where(l => l.StartsWith("100") && l.Contains('\t'))
            .Select(l => l[(l.IndexOf('\t') + 1)..])
            .Where(n => n.Equals("README", StringComparison.OrdinalIgnoreCase) || n.StartsWith("README.", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(IsMarkdown)
            .ThenBy(n => n.Length) // README.md antes que README.es.md
            .FirstOrDefault();
        if (name is null) return null;

        var blob = await Git(ct, "show", $"{branch}:{name}");
        return blob.Ok ? new ReadmeFile(name, blob.Stdout.TrimStart('\uFEFF')) : null;
    }

    public static bool IsMarkdown(string name) =>
        name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

    /// <summary>Borra las copias temporales que no se han usado en las últimas semanas.</summary>
    private static void PruneCache()
    {
        if (!Directory.Exists(CacheRoot)) return;
        foreach (var dir in Directory.GetDirectories(CacheRoot))
            if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-CacheDays)) DeleteFolder(dir);
    }

    private static void DeleteFolder(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal); // git marca los objetos como de solo lectura
            Directory.Delete(dir, true);
        }
        catch (IOException) { /* en uso: se intentará otro día */ }
        catch (UnauthorizedAccessException) { }
    }
}
