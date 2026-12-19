using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

/// <summary>Lo que queda pendiente en un repositorio.</summary>
public sealed record PendingWork(string Repo, int Unpushed, int Changes)
{
    /// <summary>Ramas locales con commits que no están en el servidor.</summary>
    public IReadOnlyList<BranchPending> Branches { get; init; } = Array.Empty<BranchPending>();

    /// <summary>Archivos con cambios sin commit.</summary>
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
}

/// <summary>Commits sin subir de una rama.</summary>
public sealed record BranchPending(string Branch, int Count)
{
    public override string ToString() => $"{Count} commit(s) sin subir en la rama '{Branch}'";
}

/// <summary>
/// Busca commits sin subir y cambios sin guardar mirando solo en este equipo (sin consultar servidores),
/// con un tiempo máximo. No sirve durante el apagado (ver <see cref="PendingMonitor"/>).
/// </summary>
public static class PendingCheck
{
    public static async Task<List<PendingWork>> RunAsync(GitRunner git, IReadOnlyList<string> repos, bool includeChanges, TimeSpan budget)
    {
        var found = new ConcurrentBag<PendingWork>();
        using var cts = new CancellationTokenSource(budget);
        try
        {
            await Parallel.ForEachAsync(repos, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cts.Token }, async (repo, ct) =>
            {
                if (!Directory.Exists(repo)) return;

                // Commits de cualquier rama local que no están en ninguna remota. Sin remoto no hay dónde subirlos.
                var unpushed = 0;
                var branches = new List<BranchPending>();
                if ((await git.RunAsync(repo, new[] { "remote" }, ct, silent: true).ConfigureAwait(false)).Text.Length > 0)
                {
                    var count = await git.RunAsync(repo, new[] { "rev-list", "--count", "--branches", "--not", "--remotes" }, ct, silent: true).ConfigureAwait(false);
                    if (count.Ok) int.TryParse(count.Text, out unpushed);
                    if (unpushed > 0) branches = await BranchesAsync(git, repo, ct).ConfigureAwait(false);
                }

                var files = new List<string>();
                if (includeChanges && await git.RunAsync(repo, new[] { "--no-optional-locks", "status", "--porcelain" }, ct, silent: true).ConfigureAwait(false) is { Ok: true } s)
                    files = s.Lines.Select(l => Regex.Replace(l, @"^\s*\S{1,2}\s+", "")).ToList();

                if (unpushed > 0 || files.Count > 0)
                    found.Add(new PendingWork(repo, unpushed, files.Count) { Branches = branches, Files = files });
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* se acabó el tiempo: vale lo que se haya encontrado */ }
        return found.OrderBy(p => p.Repo, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Qué ramas locales tienen commits que no están en ninguna remota.</summary>
    public static async Task<List<BranchPending>> BranchesAsync(GitRunner git, string repo, CancellationToken ct)
    {
        var found = new List<BranchPending>();
        var names = await git.RunAsync(repo, new[] { "for-each-ref", "--format=%(refname)", "refs/heads" }, ct, silent: true).ConfigureAwait(false);
        foreach (var name in names.Ok ? names.Lines : new List<string>())
        {
            var count = await git.RunAsync(repo, new[] { "rev-list", "--count", name, "--not", "--remotes" }, ct, silent: true).ConfigureAwait(false);
            if (count.Ok && int.TryParse(count.Text, out var n) && n > 0) found.Add(new BranchPending(name["refs/heads/".Length..], n));
        }
        return found;
    }

    /// <summary>La frase que Windows enseña al detener el apagado.</summary>
    public static string Reason(IReadOnlyList<PendingWork> pending)
    {
        static string Repos(int n) => n == 1 ? "1 repositorio" : $"{n} repositorios";
        var unpushed = pending.Count(p => p.Unpushed > 0);
        var changed = pending.Count(p => p.Changes > 0);
        var parts = new List<string>();
        if (unpushed > 0) parts.Add($"commits sin subir en {Repos(unpushed)}");
        if (changed > 0) parts.Add($"cambios sin guardar en {Repos(changed)}");
        return parts.Count == 0 ? "" : "Quedan " + string.Join(" y ", parts) + ".";
    }
}
