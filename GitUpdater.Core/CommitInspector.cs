using System.Globalization;

namespace GitUpdater.Core;

/// <summary>Un archivo tocado por un commit, con sus líneas añadidas y quitadas y su trozo del diff.</summary>
public sealed record CommitFile(string Path, int Added, int Removed, string Patch);

/// <summary>Todo lo que se enseña de un commit.</summary>
/// <param name="Pushed">Está en alguna rama del servidor; null si no hay remoto con el que comparar.</param>
public sealed record CommitDetails(string Hash, string ShortHash, string Author, string Email, DateTimeOffset Date, string Message,
    bool IsMerge, IReadOnlyList<CommitFile> Files, IReadOnlyList<string> Branches, IReadOnlyList<string> Tags, bool? Pushed)
{
    public string Subject => Message.Split('\n')[0];
}

/// <summary>Lee un commit a fondo. Solo consulta.</summary>
public sealed class CommitInspector
{
    private readonly GitRunner _git;
    private readonly string _repo;

    public CommitInspector(GitRunner git, string repo)
    {
        _git = git;
        _repo = repo;
    }

    private Task<GitResult> Git(CancellationToken ct, params string[] args) => _git.RunAsync(_repo, args, ct, interactive: true);

    public async Task<CommitDetails> ReadAsync(string revision, CancellationToken ct = default)
    {
        if (revision.StartsWith('-')) throw new InvalidOperationException("Ese commit no es válido.");
        var head = await Git(ct, "show", "--no-patch", "--format=%H%x1f%h%x1f%an%x1f%ae%x1f%aI%x1f%P%x1f%B", revision + "^{commit}", "--");
        var f = head.Stdout.Split('\u001f', 7);
        if (!head.Ok || f.Length < 7) throw new InvalidOperationException("No se pudo leer el commit:\n" + head.Message);
        var hash = f[0].Trim();

        // En una fusión se enseña lo que entró respecto a la rama en la que se fusionó.
        var patch = await Git(ct, "show", "--format=", "--patch", "-M", "--diff-merges=first-parent",
            "--no-color", "--no-ext-diff", "--no-textconv", hash, "--");
        if (!patch.Ok) throw new InvalidOperationException("No se pudieron leer los cambios:\n" + patch.Message);

        var refs = (await Git(ct, "for-each-ref", "--contains", hash, "--format=%(refname)", "refs/heads", "refs/remotes", "refs/tags")).Lines;
        var branches = refs.Where(r => !r.StartsWith("refs/tags/") && !r.EndsWith("/HEAD"))
            .Select(r => r.StartsWith("refs/heads/") ? r["refs/heads/".Length..] : r["refs/remotes/".Length..]).ToList();
        var tags = refs.Where(r => r.StartsWith("refs/tags/")).Select(r => r["refs/tags/".Length..]).ToList();

        bool? pushed = (await Git(ct, "remote")).Text.Length == 0 ? null : refs.Any(r => r.StartsWith("refs/remotes/"));

        DateTimeOffset.TryParse(f[4], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date);
        return new CommitDetails(hash, f[1], f[2], f[3], date, f[6].Replace("\r", "").Trim(), f[5].Trim().Contains(' '),
            Split(patch.Stdout), branches, tags, pushed);
    }

    /// <summary>Parte un diff completo en un trozo por archivo y cuenta sus líneas.</summary>
    public static List<CommitFile> Split(string patch)
    {
        var files = new List<CommitFile>();
        var chunk = new List<string>();
        foreach (var line in patch.Replace("\r\n", "\n").TrimEnd('\n').Split('\n'))
        {
            if (line.StartsWith("diff --git ") && chunk.Count > 0) Add();
            if (chunk.Count > 0 || line.StartsWith("diff --git ")) chunk.Add(line);
        }
        if (chunk.Count > 0) Add();
        return files;

        void Add()
        {
            int added = 0, removed = 0;
            var inHunk = false;
            string? name = null;
            foreach (var l in chunk)
            {
                if (l.StartsWith("@@")) inHunk = true;
                else if (inHunk)
                {
                    if (l.StartsWith('+')) added++;
                    else if (l.StartsWith('-')) removed++;
                }
                else if (l.StartsWith("+++ b/")) name = l[6..];
                else if (l.StartsWith("--- a/")) name ??= l[6..];
                else if (l.StartsWith("rename to ")) name = l[10..];
            }
            // Binarios y cambios de permisos no traen «+++»: se saca de la primera línea.
            if (name is null)
            {
                var at = chunk[0].LastIndexOf(" b/", StringComparison.Ordinal);
                name = at >= 0 ? chunk[0][(at + 3)..] : chunk[0];
            }
            files.Add(new CommitFile(name.TrimEnd('\t'), added, removed, string.Join("\n", chunk.Take(DiffReader.MaxLines))));
            chunk.Clear();
        }
    }
}
