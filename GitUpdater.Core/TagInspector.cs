using System.Globalization;

namespace GitUpdater.Core;

/// <summary>Todo lo que se enseña de un tag.</summary>
/// <param name="Annotated">Tiene mensaje, autor y fecha propios.</param>
/// <param name="Previous">El tag anterior en la historia, o null si es el primero.</param>
/// <param name="Commits">Lo que entra con este tag: desde el anterior (o desde el principio).</param>
public sealed record TagDetails(string Name, bool Annotated, string Tagger, DateTimeOffset? Date, string Message,
    string Commit, string? Previous, IReadOnlyList<CommitInfo> Commits);

/// <summary>Lee un tag a fondo. Solo consulta.</summary>
public sealed class TagInspector
{
    private readonly GitRunner _git;
    private readonly string _repo;

    public TagInspector(GitRunner git, string repo)
    {
        _git = git;
        _repo = repo;
    }

    private Task<GitResult> Git(CancellationToken ct, params string[] args) => _git.RunAsync(_repo, args, ct, interactive: true);

    public async Task<TagDetails> ReadAsync(string name, CancellationToken ct = default)
    {
        var res = await Git(ct, "for-each-ref",
            "--format=%(refname)%1f%(objecttype)%1f%(taggername)%1f%(taggerdate:iso-strict)%1f%(*objectname)%1f%(objectname)%1f%(contents)",
            "refs/tags/" + name);
        var f = res.Stdout.Split('\u001f', 7);
        if (!res.Ok || f.Length < 7 || f[0] != "refs/tags/" + name) throw new InvalidOperationException($"No se encuentra el tag «{name}».");

        var annotated = f[1] == "tag";
        var commit = f[4].Length > 0 ? f[4] : f[5];
        DateTimeOffset? date = DateTimeOffset.TryParse(f[3], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        // En un tag sin anotar, «contents» es el mensaje del commit: no es del tag.
        var message = annotated ? f[6].Replace("\r", "").Trim() : "";

        var before = await Git(ct, "describe", "--tags", "--abbrev=0", commit + "^");
        var previous = before.Ok ? before.Text : null;
        var commits = await new RepoBrowser.LogReader(_git, _repo).ReadAsync(previous is null ? commit : $"refs/tags/{previous}..{commit}", ct);
        return new TagDetails(name, annotated, f[2], date, message, commit, previous, commits);
    }

    /// <summary>Si el tag está en el servidor; null si no hay remoto o no se puede consultar.</summary>
    public async Task<bool?> IsPushedAsync(string name, CancellationToken ct = default)
    {
        var remotes = (await Git(ct, "remote")).Lines;
        var remote = remotes.Contains("origin") ? "origin" : remotes.FirstOrDefault();
        if (remote is null) return null;
        var res = await Git(ct, "ls-remote", "--tags", "--refs", remote, "refs/tags/" + name);
        return res.Ok ? res.Text.Length > 0 : null;
    }
}
