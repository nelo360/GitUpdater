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
        async Task<RepoResult> One(string repo, CancellationToken token)
        {
            using var activity = RepoActivity.Begin(repo, mode == RunMode.Check ? "Comprobando" : "Actualizando");
            return await (mode == RunMode.Check ? updater.CheckAsync(repo, token) : updater.UpdateAsync(repo, token));
        }
        foreach (var repo in repos) RepoActivity.Queue(repo);
        var results = new RepoResult[repos.Count];
        var done = 0;

        try
        {
            // El acceso por HTTPS puede caducar y git lo renueva solo, pero la renovación vale una única vez:
            // si varios la intentan a la vez, fallan. Por eso va primero un repositorio de cada servidor.
            var servers = new string?[repos.Count];
            for (var i = 0; i < repos.Count; i++) servers[i] = await ServerAsync(git, repos[i], ct);
            var first = Enumerable.Range(0, repos.Count).Where(i => servers[i] is not null).GroupBy(i => servers[i]).Select(g => g.First()).ToList();

            foreach (var batch in new[] { first, Enumerable.Range(0, repos.Count).Except(first).ToList() })
            {
                await Parallel.ForEachAsync(
                    batch,
                    new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(settings.Parallelism, 1, 16), CancellationToken = ct },
                    async (i, token) =>
                    {
                        var result = await One(repos[i], token);
                        results[i] = result;
                        LogResult(repos[i], result);
                        progress?.Report(new RunProgress(Interlocked.Increment(ref done), repos.Count, result));
                    });
            }

            // Los que aun así hayan fallado por el acceso se repiten de uno en uno.
            var hopeless = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < repos.Count; i++)
            {
                if (!results[i].AuthFailed || servers[i] is not { } server || hopeless.Contains(server)) continue;
                var again = await One(repos[i], ct);
                if (again.AuthFailed) { hopeless.Add(server); continue; }
                results[i] = again;
                LogResult(repos[i], again);
                progress?.Report(new RunProgress(done, repos.Count, again));
            }
        }
        catch (OperationCanceledException)
        {
            ActivityLog.Warning(Source, $"⊘ Cancelado ({done} de {repos.Count} revisados).");
            throw;
        }
        finally
        {
            RepoActivity.ClearQueued();
        }

        var list = results.ToList();
        var record = RunRecord.From(list, started, trigger);
        var summary = $"Terminado en {(DateTime.Now - started).TotalSeconds:0} s: {record.Total} repositorios, {record.Updated} actualizados, " +
                      $"{record.UpToDate} al día" + (record.Behind > 0 ? $", {record.Behind} por bajar" : "") + $", {record.Skipped} omitidos, {record.Problems} con problemas.";
        if (record.Problems > 0) ActivityLog.Warning(Source, summary); else ActivityLog.Success(Source, "✓ " + summary);
        return new RunReport(record, list);
    }

    /// <summary>Usuario y servidor del remoto HTTPS; null si no usa HTTPS (SSH y carpetas no caducan).</summary>
    private static async Task<string?> ServerAsync(GitRunner git, string repo, CancellationToken ct)
    {
        var urls = await git.RunAsync(repo, new[] { "config", "--get-regexp", @"^remote\..*\.url$" }, ct);
        var url = urls.Lines.FirstOrDefault()?.Split(' ', 2).LastOrDefault();
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? $"{u.UserInfo}@{u.Authority}" : null;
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
