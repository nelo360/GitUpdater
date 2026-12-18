using System.Globalization;

namespace GitUpdater.Core;

/// <summary>Un commit llegado a un repositorio.</summary>
public sealed record NewsItem(string Repo, CommitInfo Commit);

/// <summary>Junta los commits que han llegado del servidor a varios repositorios desde una fecha. No consulta la red.</summary>
public sealed class NewsReader
{
    private readonly GitRunner _git;

    public NewsReader(GitRunner git) => _git = git;

    public GitRunner Runner => _git;

    public DiffReader Diffs(string repo) => new(_git, repo);

    public async Task<List<NewsItem>> ReadAsync(IReadOnlyList<string> repos, DateTime since, CancellationToken ct = default)
    {
        var items = new List<NewsItem>();
        foreach (var repo in repos)
        {
            if (!Directory.Exists(repo)) continue;
            var upstream = await _git.RunAsync(repo, new[] { "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}" }, ct);
            if (!upstream.Ok) continue;

            // Dónde estaba la rama remota en esa fecha, según git (reflog): lo posterior es lo que ha llegado.
            // Sin reflog no se ha movido desde que se clonó.
            var date = since.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var before = await _git.RunAsync(repo, new[] { "rev-parse", "--verify", "--quiet", $"{upstream.Text}@{{{date}}}" }, ct);
            if (!before.Ok) continue;

            try
            {
                var commits = await new RepoBrowser.LogReader(_git, repo).ReadAsync($"{before.Text}..{upstream.Text}", ct);
                items.AddRange(commits.Select(c => new NewsItem(repo, c)));
            }
            catch (InvalidOperationException) { /* repositorio dañado o commit ya borrado: se omite */ }
        }
        return items.OrderByDescending(i => i.Commit.Date).ToList();
    }
}
