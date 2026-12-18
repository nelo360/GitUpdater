using System.Collections.Concurrent;

namespace GitUpdater.Core;

/// <summary>Lo que queda pendiente en un repositorio.</summary>
public sealed record PendingWork(string Repo, int Unpushed, int Changes);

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
                if ((await git.RunAsync(repo, new[] { "remote" }, ct, silent: true).ConfigureAwait(false)).Text.Length > 0)
                {
                    var count = await git.RunAsync(repo, new[] { "rev-list", "--count", "--branches", "--not", "--remotes" }, ct, silent: true).ConfigureAwait(false);
                    if (count.Ok) int.TryParse(count.Text, out unpushed);
                }

                var changes = includeChanges
                    ? (await git.RunAsync(repo, new[] { "--no-optional-locks", "status", "--porcelain" }, ct, silent: true).ConfigureAwait(false)) is { Ok: true } s ? s.Lines.Count : 0
                    : 0;

                if (unpushed > 0 || changes > 0) found.Add(new PendingWork(repo, unpushed, changes));
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* se acabó el tiempo: vale lo que se haya encontrado */ }
        return found.OrderBy(p => p.Repo, StringComparer.OrdinalIgnoreCase).ToList();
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
