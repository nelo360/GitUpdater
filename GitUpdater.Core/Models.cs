using System.Text.Json.Serialization;

namespace GitUpdater.Core;

/// <summary>Behind solo lo produce la comprobación (sin pull): hay commits por bajar.</summary>
public enum RepoStatus { Updated, UpToDate, Behind, Skipped, Diverged, Conflict, Error }

/// <summary>Pull: actualiza. Check: solo consulta el servidor y cuenta commits por subir y por bajar.</summary>
public enum RunMode { Pull, Check }

public static class StatusExtensions
{
    public static string Label(this RepoStatus s) => s switch
    {
        RepoStatus.Updated => "Actualizado",
        RepoStatus.UpToDate => "Al día",
        RepoStatus.Behind => "Por bajar",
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

    /// <summary>Archivos con cambios sin commit (sean pocos o muchos).</summary>
    public List<string> ChangedFiles { get; set; } = new();

    /// <summary>Commits sin subir en ramas que no quedan contados en <see cref="Ahead"/>.</summary>
    public List<BranchPending> OtherUnpushed { get; set; } = new();

    [JsonIgnore]
    public bool HasPending => ChangedFiles.Count > 0 || OtherUnpushed.Count > 0;

    /// <summary>Los avisos más lo pendiente que no llega a ser aviso.</summary>
    [JsonIgnore]
    public IEnumerable<string> Notes => Warnings
        .Concat(ChangedFiles.Count > 0 && !Warnings.Any(w => w.Contains("con cambios sin guardar"))
            ? new[] { $"{ChangedFiles.Count} archivo(s) con cambios sin guardar" } : Array.Empty<string>())
        .Concat(OtherUnpushed.Select(b => b.ToString()));

    /// <summary>Divergente, pero se puede fusionar sin conflictos.</summary>
    public bool CanMerge { get; set; }

    /// <summary>El pull se bloqueó por cambios locales sin commit.</summary>
    public bool HasLocalChanges { get; set; }

    /// <summary>El servidor ha rechazado las credenciales (o no hay ninguna guardada).</summary>
    public bool AuthFailed { get; set; }

    /// <summary>La rama remota a la que sigue la rama local ya no existe.</summary>
    public bool RemoteBranchGone { get; set; }

    /// <summary>Todos los remotos, solo cuando hay más de uno.</summary>
    public List<RemoteState> Remotes { get; set; } = new();

    /// <summary>En qué servidor está cada remoto (nombre → servidor). Sin la dirección, que puede llevar credenciales.</summary>
    public Dictionary<string, string> Servers { get; set; } = new();

    /// <summary>«origin en GitLab», o solo el nombre si no se sabe el servidor.</summary>
    public string RemoteLabel(string name) => Servers.TryGetValue(name, out var server) ? $"{name} en {server}" : name;

    /// <summary>Remotos secundarios a los que falta subir.</summary>
    [JsonIgnore]
    public IEnumerable<RemoteState> OtherPending => Remotes.Where(x => !x.Primary && x.Pending);

    /// <summary>Commits locales que el remoto aún no tiene.</summary>
    public int Ahead { get; set; }

    /// <summary>Commits del remoto que aún no están en la rama local.</summary>
    public int Behind { get; set; }

    /// <summary>Los commits que ha traído el último pull (hash, asunto y autor).</summary>
    public List<string> NewCommits { get; set; } = new();

    public string SuggestedCommand { get; set; } = "";

    /// <summary>Cuándo se hizo el último pull que descargó cambios (aunque no sea el de esta ejecución).</summary>
    public DateTime? PulledAt { get; set; }

    /// <summary>El último commit de la rama actual: cuándo se hizo y su asunto.</summary>
    public DateTime? LastCommitAt { get; set; }
    public string LastCommitSubject { get; set; } = "";

    /// <summary>El tag más reciente que alcanza la rama actual («v0.2.3»), o vacío si no hay.</summary>
    public string LastTag { get; set; } = "";

    /// <summary>Último push desde este equipo (con GitUpdater o con cualquier otro programa).</summary>
    public DateTime? PushedAt { get; set; }

    [JsonIgnore]
    public bool NeedsAttention => Status.IsProblem() || Warnings.Count > 0;

    /// <summary>Hay commits por subir y el remoto no ha avanzado: un push normal funcionaría.</summary>
    [JsonIgnore]
    public bool CanPush => (Ahead > 0 || OtherPending.Any()) && Behind == 0 && Branch.Length > 0 && Status is RepoStatus.UpToDate or RepoStatus.Updated;

    /// <summary>El estado que se enseña: con commits sin subir no se dice «Al día», aunque no haya nada que bajar.</summary>
    [JsonIgnore]
    public string StateLabel => !CanPush ? Status.Label()
        : Ahead > 0 ? "Por subir" : "Por subir a " + string.Join(", ", OtherPending.Select(x => x.Name));

    /// <summary>El de la lista: «Al día» solo habla del servidor, así que se añade lo que falta por guardar.</summary>
    [JsonIgnore]
    public string ListLabel => ChangedFiles.Count > 0 ? $"{StateLabel} · {ChangedFiles.Count} sin guardar" : StateLabel;
}

public static class RepoNames
{
    /// <summary>El nombre de la carpeta de cada repositorio; si dos se llaman igual, con la carpeta que lo contiene.</summary>
    public static Dictionary<string, string> Of(IEnumerable<string> paths)
    {
        static string Leaf(string path) => Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : path;
        var all = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var repeated = all.GroupBy(Leaf, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.ToDictionary(p => p, p => repeated.Contains(Leaf(p)) && Path.GetDirectoryName(p.TrimEnd('\\', '/')) is { Length: > 0 } parent
            ? $"{Leaf(p)} ({Leaf(parent)})" : Leaf(p), StringComparer.OrdinalIgnoreCase);
    }
}

public static class RepoFilter
{
    /// <summary>Cada palabra buscada tiene que estar en la ruta o en la rama.</summary>
    public static bool Matches(RepoResult r, string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            r.Path.Contains(word, StringComparison.CurrentCultureIgnoreCase) || r.Branch.Contains(word, StringComparison.CurrentCultureIgnoreCase));
}

public sealed class RunRecord
{
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string Trigger { get; set; } = "";
    public int Total { get; set; }
    public int Updated { get; set; }
    public int UpToDate { get; set; }
    public int Behind { get; set; }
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
        Behind = results.Count(r => r.Status == RepoStatus.Behind),
        Skipped = results.Count(r => r.Status == RepoStatus.Skipped),
        Problems = results.Count(r => r.Status.IsProblem()),
        Warned = results.Count(r => r.Warnings.Count > 0),
        Items = results.Where(r => r.Status != RepoStatus.UpToDate || r.Warnings.Count > 0 || r.CanPush).ToList(),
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
