namespace GitUpdater.Core;

public enum RepoStatus { Updated, UpToDate, Skipped, Diverged, Conflict, Error }

public static class StatusExtensions
{
    public static string Label(this RepoStatus s) => s switch
    {
        RepoStatus.Updated => "Actualizado",
        RepoStatus.UpToDate => "Al día",
        RepoStatus.Skipped => "Omitido",
        RepoStatus.Diverged => "Divergente",
        RepoStatus.Conflict => "Conflicto",
        RepoStatus.Error => "Error",
        _ => s.ToString(),
    };

    /// <summary>Estados que necesitan que el usuario haga algo.</summary>
    public static bool IsProblem(this RepoStatus s) => s is RepoStatus.Diverged or RepoStatus.Conflict or RepoStatus.Error;
}

public sealed class RepoResult
{
    public string Path { get; set; } = "";
    public RepoStatus Status { get; set; }
    public string Branch { get; set; } = "";
    public string Detail { get; set; } = "";
    public List<string> Warnings { get; set; } = new();

    /// <summary>Divergente, pero se puede fusionar sin conflictos.</summary>
    public bool CanMerge { get; set; }

    /// <summary>El pull se bloqueó por cambios locales sin commit.</summary>
    public bool HasLocalChanges { get; set; }

    public string SuggestedCommand { get; set; } = "";

    /// <summary>Cuándo se hizo el último pull que descargó cambios (aunque no sea el de esta ejecución).</summary>
    public DateTime? PulledAt { get; set; }

    public bool NeedsAttention => Status.IsProblem() || Warnings.Count > 0;
}

public sealed class RunRecord
{
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string Trigger { get; set; } = "";
    public int Total { get; set; }
    public int Updated { get; set; }
    public int UpToDate { get; set; }
    public int Skipped { get; set; }
    public int Problems { get; set; }
    public int Warned { get; set; }

    /// <summary>Solo los repositorios que no estaban simplemente al día.</summary>
    public List<RepoResult> Items { get; set; } = new();

    public static RunRecord From(IReadOnlyList<RepoResult> results, DateTime start, string trigger) => new()
    {
        Start = start,
        End = DateTime.Now,
        Trigger = trigger,
        Total = results.Count,
        Updated = results.Count(r => r.Status == RepoStatus.Updated),
        UpToDate = results.Count(r => r.Status == RepoStatus.UpToDate),
        Skipped = results.Count(r => r.Status == RepoStatus.Skipped),
        Problems = results.Count(r => r.Status.IsProblem()),
        Warned = results.Count(r => r.Warnings.Count > 0),
        Items = results.Where(r => r.Status != RepoStatus.UpToDate || r.Warnings.Count > 0).ToList(),
    };
}

public sealed record RunProgress(int Done, int Total, RepoResult? Last);

public sealed record RunReport(RunRecord Record, List<RepoResult> Results);

public sealed class LastRun
{
    public DateTime Time { get; set; }
    public List<RepoResult> Results { get; set; } = new();
}

public sealed class HistoryFile
{
    public List<RunRecord> Runs { get; set; } = new();
}

public static class HistoryStore
{
    private const int MaxRuns = 50;

    public static List<RunRecord> Load() => Json.ReadFile<HistoryFile>(AppPaths.HistoryFile)?.Runs ?? new();

    public static void Append(RunRecord record)
    {
        var runs = Load();
        runs.Insert(0, record);
        if (runs.Count > MaxRuns) runs.RemoveRange(MaxRuns, runs.Count - MaxRuns);
        Json.WriteFile(AppPaths.HistoryFile, new HistoryFile { Runs = runs });
    }

    public static LastRun? LoadLast() => Json.ReadFile<LastRun>(AppPaths.LastRunFile);

    public static void SaveLast(IReadOnlyList<RepoResult> results) =>
        Json.WriteFile(AppPaths.LastRunFile, new LastRun { Time = DateTime.Now, Results = results.ToList() });
}
