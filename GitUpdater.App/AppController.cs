using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Lógica de la aplicación sin ventanas: ajustes, ejecuciones, resultados e historial.</summary>
public sealed class AppController
{
    private GitRunner? _git;
    private CancellationTokenSource? _cts;
    private readonly List<RepoResult> _live = new();

    // Fecha del último pull con cambios de cada repositorio; se conserva entre ejecuciones.
    private readonly Dictionary<string, DateTime> _pulls = new(StringComparer.OrdinalIgnoreCase);
    private bool _pullsDirty;

    public AppSettings Settings { get; private set; }
    public List<RepoResult> Results { get; private set; } = new();
    public DateTime? LastRunTime { get; private set; }
    public RunRecord? LastRecord { get; private set; }
    public bool IsRunning { get; private set; }

    public event EventHandler? RunStarted;
    public event EventHandler<RunProgress>? ProgressChanged;
    public event EventHandler<RunReport>? RunFinished;
    public event EventHandler? RunCancelled;
    public event EventHandler<string>? Failed;
    public event EventHandler? ResultsChanged;
    public event EventHandler? SettingsChanged;

    public AppController()
    {
        Settings = SettingsStore.Load();
        var last = HistoryStore.LoadLast();
        if (last is not null)
        {
            Results = last.Results;
            LastRunTime = last.Time;
        }
        LastRecord = HistoryStore.Load().FirstOrDefault();

        foreach (var (path, date) in Json.ReadFile<Dictionary<string, DateTime>>(AppPaths.PullDatesFile) ?? new())
            _pulls[path] = date;
        foreach (var r in Results) Stamp(r); // resultados guardados de antes de que existiera la columna
        SavePulls();
    }

    /// <summary>Si el resultado trae fecha de pull, la recuerda; si no, le pone la última que se conoce.</summary>
    private void Stamp(RepoResult r)
    {
        if (r.PulledAt is { } date)
        {
            if (!_pulls.TryGetValue(r.Path, out var known) || known < date) { _pulls[r.Path] = date; _pullsDirty = true; }
        }
        else if (_pulls.TryGetValue(r.Path, out var known))
        {
            r.PulledAt = known;
        }
    }

    private void SavePulls()
    {
        if (!_pullsDirty) return;
        Json.WriteFile(AppPaths.PullDatesFile, _pulls);
        _pullsDirty = false;
    }

    public GitRunner? Git => _git ??= GitRunner.Create(Settings.GitPath);

    public void ApplySettings(AppSettings settings)
    {
        settings.Normalize();
        SettingsStore.Save(settings);
        Settings = settings;
        _git = null; // se vuelve a buscar con la nueva ruta
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task RunAsync(string trigger)
    {
        if (IsRunning) return;
        var git = Git;
        if (git is null)
        {
            Failed?.Invoke(this, "No se encuentra git en este equipo. Instálalo (https://git-scm.com) o indica su ruta en Ajustes.");
            return;
        }

        IsRunning = true;
        _live.Clear();
        _cts = new CancellationTokenSource();
        RunStarted?.Invoke(this, EventArgs.Empty);
        try
        {
            var progress = new Progress<RunProgress>(p =>
            {
                if (p.Last is not null) { Stamp(p.Last); _live.Add(p.Last); }
                ProgressChanged?.Invoke(this, p);
            });
            var report = await UpdateRunner.RunAsync(Settings.Clone(), git, trigger, progress, _cts.Token);

            foreach (var r in report.Results) Stamp(r);
            Results = report.Results;
            LastRunTime = report.Record.End;
            LastRecord = report.Record;
            HistoryStore.Append(report.Record);
            HistoryStore.SaveLast(Results);
            RunFinished?.Invoke(this, report);
        }
        catch (OperationCanceledException)
        {
            Results = _live.OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
            RunCancelled?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Failed?.Invoke(this, "La ejecución se ha interrumpido: " + ex.Message);
        }
        finally
        {
            SavePulls();
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    public void Cancel() => _cts?.Cancel();

    // ── Acciones sobre un repositorio ────────────────────────────────────────────

    public async Task<RepoResult?> RecheckAsync(string path)
    {
        var git = Git;
        if (git is null) return null;
        var fresh = await new RepoUpdater(git, Settings).UpdateAsync(path);
        Replace(fresh);
        return fresh;
    }

    public async Task<ActionOutcome> StashAndPullAsync(string path)
    {
        var git = Git;
        if (git is null) return new(false, "No se encuentra git.");
        var before = await HeadAsync(git, path);
        var outcome = await new RepoUpdater(git, Settings).StashAndPullAsync(path);
        await AfterActionAsync(git, path, before, outcome);
        return outcome;
    }

    public async Task<ActionOutcome> MergeAsync(string path)
    {
        var git = Git;
        if (git is null) return new(false, "No se encuentra git.");
        var before = await HeadAsync(git, path);
        var outcome = await new RepoUpdater(git, Settings).MergeAsync(path);
        await AfterActionAsync(git, path, before, outcome);
        return outcome;
    }

    private static async Task<string> HeadAsync(GitRunner git, string path) => (await git.RunAsync(path, new[] { "rev-parse", "HEAD" })).Text;

    /// <summary>Vuelve a comprobar el repositorio y, si la acción trajo commits nuevos, anota la fecha del pull.</summary>
    private async Task AfterActionAsync(GitRunner git, string path, string headBefore, ActionOutcome outcome)
    {
        var fresh = await RecheckAsync(path);
        if (fresh is null || !outcome.Ok || await HeadAsync(git, path) == headBefore) return;

        fresh.PulledAt = DateTime.Now;
        Stamp(fresh);
        SavePulls();
        HistoryStore.SaveLast(Results);
        ResultsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Añade el repositorio a las exclusiones y lo quita de la lista.</summary>
    public void ExcludeRepo(string path)
    {
        var s = Settings.Clone();
        if (!s.Exclusions.Contains(path, StringComparer.OrdinalIgnoreCase)) s.Exclusions.Add(path);
        Results.RemoveAll(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        HistoryStore.SaveLast(Results);
        ApplySettings(s);
        ResultsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Replace(RepoResult fresh)
    {
        Stamp(fresh);
        SavePulls();
        var i = Results.FindIndex(r => r.Path.Equals(fresh.Path, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) Results[i] = fresh; else Results.Add(fresh);
        HistoryStore.SaveLast(Results);
        ResultsChanged?.Invoke(this, EventArgs.Empty);
    }
}
