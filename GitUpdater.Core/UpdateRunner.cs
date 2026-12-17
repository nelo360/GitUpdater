namespace GitUpdater.Core;

/// <summary>Busca los repositorios y los actualiza (o solo los comprueba), varios a la vez.</summary>
public static class UpdateRunner
{
    private const string Source = "ejecución";

    public static async Task<RunReport> RunAsync(
        AppSettings settings, GitRunner git, string trigger, IProgress<RunProgress>? progress, CancellationToken ct,
        RunMode mode = RunMode.Pull)
    {
        var started = DateTime.Now;
        ActivityLog.Info(Source, (mode == RunMode.Check ? "Comprobando" : "Actualizando") + $" repositorios ({trigger})…");
        ActivityLog.Info(Source, "Buscando repositorios en: " + string.Join(", ", settings.Folders));
        var repos = await Task.Run(() => RepoScanner.Find(settings, ct), ct);
        ActivityLog.Info(Source, $"Se han encontrado {repos.Count} repositorios.");
        progress?.Report(new RunProgress(0, repos.Count, null));

        var updater = new RepoUpdater(git, settings);
        var results = new RepoResult[repos.Count];
        var done = 0;

        try
        {
            await Parallel.ForEachAsync(
                Enumerable.Range(0, repos.Count),
                new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(settings.Parallelism, 1, 16), CancellationToken = ct },
                async (i, token) =>
                {
                    var result = mode == RunMode.Check
                        ? await updater.CheckAsync(repos[i], token)
                        : await updater.UpdateAsync(repos[i], token);
                    results[i] = result;
                    LogResult(repos[i], result);
                    progress?.Report(new RunProgress(Interlocked.Increment(ref done), repos.Count, result));
                });
        }
        catch (OperationCanceledException)
        {
            ActivityLog.Warning(Source, $"⊘ Cancelado ({done} de {repos.Count} revisados).");
            throw;
        }

        var list = results.ToList();
        var record = RunRecord.From(list, started, trigger);
        var summary = $"Terminado en {(DateTime.Now - started).TotalSeconds:0} s: {record.Total} repositorios, {record.Updated} actualizados, " +
                      $"{record.UpToDate} al día" + (record.Behind > 0 ? $", {record.Behind} por bajar" : "") + $", {record.Skipped} omitidos, {record.Problems} con problemas.";
        if (record.Problems > 0) ActivityLog.Warning(Source, summary); else ActivityLog.Success(Source, "✓ " + summary);
        return new RunReport(record, list);
    }

    private static void LogResult(string repo, RepoResult r)
    {
        var name = Path.GetFileName(repo.TrimEnd('\\', '/'));
        var first = r.Detail.Split('\n')[0].Trim();
        var text = $"{r.Status.Label()}" + (first.Length > 0 ? " — " + first : "");
        var level = r.Status switch
        {
            RepoStatus.Updated => LogLevel.Success,
            RepoStatus.Error or RepoStatus.Conflict => LogLevel.Error,
            RepoStatus.Diverged => LogLevel.Warning,
            RepoStatus.Skipped => LogLevel.Detail,
            _ => LogLevel.Info,
        };
        ActivityLog.Write(level, name, text);
        foreach (var w in r.Warnings) ActivityLog.Write(LogLevel.Warning, name, "⚠ " + w);
    }
}
