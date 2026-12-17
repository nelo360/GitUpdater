namespace GitUpdater.Core;

/// <summary>Busca los repositorios y los actualiza (o solo los comprueba), varios a la vez.</summary>
public static class UpdateRunner
{
    public static async Task<RunReport> RunAsync(
        AppSettings settings, GitRunner git, string trigger, IProgress<RunProgress>? progress, CancellationToken ct,
        RunMode mode = RunMode.Pull)
    {
        var started = DateTime.Now;
        var repos = await Task.Run(() => RepoScanner.Find(settings, ct), ct);
        progress?.Report(new RunProgress(0, repos.Count, null));

        var updater = new RepoUpdater(git, settings);
        var results = new RepoResult[repos.Count];
        var done = 0;

        await Parallel.ForEachAsync(
            Enumerable.Range(0, repos.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(settings.Parallelism, 1, 16), CancellationToken = ct },
            async (i, token) =>
            {
                var result = mode == RunMode.Check
                    ? await updater.CheckAsync(repos[i], token)
                    : await updater.UpdateAsync(repos[i], token);
                results[i] = result;
                progress?.Report(new RunProgress(Interlocked.Increment(ref done), repos.Count, result));
            });

        var list = results.ToList();
        return new RunReport(RunRecord.From(list, started, trigger), list);
    }
}
