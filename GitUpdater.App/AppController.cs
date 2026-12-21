using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Último pull que descargó cambios en un repositorio: cuándo fue y qué commits trajo.</summary>
public sealed class PullInfo
{
    public DateTime Date { get; set; }
    public List<string> Commits { get; set; } = new();
}

/// <summary>Lógica de la aplicación sin ventanas: ajustes, ejecuciones, resultados e historial.</summary>
public sealed class AppController
{
    private GitRunner? _git;
    private CancellationTokenSource? _cts;
    private readonly List<RepoResult> _live = new();

    // Último pull con cambios de cada repositorio; se conserva entre ejecuciones.
    private readonly Dictionary<string, PullInfo> _pulls = new(StringComparer.OrdinalIgnoreCase);
    private bool _pullsDirty;
    private readonly Dictionary<string, DateTime> _pushes = new(StringComparer.OrdinalIgnoreCase);
    private bool _pushesDirty;
    private readonly object _gate = new(); // en la app los avisos llegan por el hilo de la interfaz; así tampoco dependemos de eso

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
    public event EventHandler? GitMissing;
    public event EventHandler? ResultsChanged;
    public event EventHandler? SettingsChanged;

    /// <summary>Un aviso que hay que enseñar (una acción terminada o la prueba desde Ajustes).</summary>
    public event Action<Notice, AppSettings>? NoticeRequested;
    public void Notify(Notice? notice, AppSettings? settings = null)
    {
        if (notice is not null) NoticeRequested?.Invoke(notice, settings ?? Settings);
    }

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

        LoadPulls();
        foreach (var (path, date) in Json.ReadFile<Dictionary<string, DateTime>>(AppPaths.PushDatesFile) ?? new())
            _pushes[path] = date;
        foreach (var r in Results) Stamp(r); // resultados guardados de antes de que existiera la columna
        SavePulls();

        CommitForm.PreferredMessageHeight = Settings.CommitMessageHeight;
        CommitForm.MessageHeightChosen = height =>
        {
            Settings.CommitMessageHeight = height;
            SettingsStore.Save(Settings);
        };
    }

    /// <summary>Alguien pide cerrar la aplicación (al sustituirse por una versión nueva).</summary>
    public event Action? ExitRequested;
    public void RequestExit() => ExitRequested?.Invoke();

    public GitRunner? Git => _git ??= GitRunner.Create(Settings.GitPath);

    /// <summary>Vuelve a buscar git (por ejemplo, justo después de instalarlo).</summary>
    public void RefreshGit() => _git = null;

    public GitAccount? Account => Git is { } g ? new GitAccount(g) : null;

    private RepoUpdater? Updater() => Git is { } g ? new RepoUpdater(g, Settings) : null;

    /// <summary>Recuerda si la consola está desplegada y si enseña el detalle (sin tocar el resto de ajustes).</summary>
    public void SaveConsolePrefs(bool visible, bool detail)
    {
        if (Settings.ConsoleVisible == visible && Settings.ConsoleDetail == detail) return;
        Settings.ConsoleVisible = visible;
        Settings.ConsoleDetail = detail;
        SettingsStore.Save(Settings);
    }

    public void SaveShowPath(bool show)
    {
        if (Settings.ShowPath == show) return;
        Settings.ShowPath = show;
        SettingsStore.Save(Settings);
    }

    public void SaveHiddenColumns(List<string>? hidden)
    {
        Settings.HiddenColumns = hidden;
        SettingsStore.Save(Settings);
    }

    public void SaveColumnOrder(List<string> order)
    {
        if (Settings.ColumnOrder.SequenceEqual(order)) return;
        Settings.ColumnOrder = order;
        SettingsStore.Save(Settings);
    }

    public void SaveLayout(Size window, bool maximized, Dictionary<string, float> columns, int detailHeight = 0, int consoleHeight = 0)
    {
        (Settings.DetailHeight, Settings.ConsoleHeight) = (detailHeight, consoleHeight);
        Settings.WindowWidth = window.Width;
        Settings.WindowHeight = window.Height;
        Settings.WindowMaximized = maximized;
        Settings.ColumnWidths = columns;
        SettingsStore.Save(Settings);
    }

    public void ApplySettings(AppSettings settings)
    {
        settings.ColumnOrder = Settings.ColumnOrder; // se cambia arrastrando las columnas
        settings.HiddenColumns = Settings.HiddenColumns; // y se eligen con el clic derecho en la cabecera
        (settings.WindowWidth, settings.WindowHeight, settings.WindowMaximized, settings.ColumnWidths) =
            (Settings.WindowWidth, Settings.WindowHeight, Settings.WindowMaximized, Settings.ColumnWidths);
        (settings.DetailHeight, settings.ConsoleHeight) = (Settings.DetailHeight, Settings.ConsoleHeight);
        settings.ConsoleVisible = Settings.ConsoleVisible; // la consola se maneja desde su propio botón
        settings.ConsoleDetail = Settings.ConsoleDetail;
        settings.CommitMessageHeight = Settings.CommitMessageHeight;
        settings.ShowPath = Settings.ShowPath; // se cambia en el menú Ver
        settings.PushRemotes = Settings.PushRemotes; // se eligen al subir
        settings.Normalize();
        SettingsStore.Save(settings);
        Settings = settings;
        ActivityLog.KeepDays = settings.LogKeepDays;
        ActivityLog.MaxTotalBytes = (long)settings.LogMaxMB << 20;
        ActivityLog.Cleanup();
        _git = null; // se vuelve a buscar con la nueva ruta
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Ejecuciones ──────────────────────────────────────────────────────────────

    public async Task RunAsync(string trigger, RunMode mode = RunMode.Pull)
    {
        if (IsRunning) return;
        var git = Git;
        if (git is null)
        {
            GitMissing?.Invoke(this, EventArgs.Empty);
            return;
        }

        IsRunning = true;
        lock (_gate) _live.Clear();
        _cts = new CancellationTokenSource();
        RunStarted?.Invoke(this, EventArgs.Empty);
        try
        {
            var progress = new Progress<RunProgress>(p =>
            {
                if (p.Last is not null) { Stamp(p.Last); lock (_gate) { _live.RemoveAll(x => x.Path.Equals(p.Last.Path, StringComparison.OrdinalIgnoreCase)); _live.Add(p.Last); } }
                ProgressChanged?.Invoke(this, p);
            });
            var report = await UpdateRunner.RunAsync(Settings.Clone(), git, trigger, progress, _cts.Token, mode);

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
            // Los que no han llegado a revisarse se quedan como estaban.
            lock (_gate) Results = _live.Concat(Results.Where(old => !_live.Any(r => r.Path.Equals(old.Path, StringComparison.OrdinalIgnoreCase))))
                .OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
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

    /// <summary>Hace pull de un solo repositorio y refresca su fila.</summary>
    public async Task<RepoResult?> RecheckAsync(string path, CancellationToken ct = default)
    {
        using var activity = RepoActivity.Begin(path, "Actualizando");
        var u = Updater();
        if (u is null) return null;
        var fresh = await u.UpdateAsync(path, ct);
        Replace(fresh);
        return fresh;
    }

    /// <summary>Consulta el servidor (sin hacer pull) para un solo repositorio y refresca su fila.</summary>
    public async Task<RepoResult?> CheckRepoAsync(string path, CancellationToken ct = default)
    {
        using var activity = RepoActivity.Begin(path, "Comprobando");
        var u = Updater();
        if (u is null) return null;
        var fresh = await u.CheckAsync(path, ct);
        Replace(fresh);
        return fresh;
    }

    public async Task<ActionOutcome> StashAndPullAsync(string path, CancellationToken ct = default)
    {
        using var activity = RepoActivity.Begin(path, "Guardando y bajando");
        var git = Git;
        var u = Updater();
        if (git is null || u is null) return new(false, "No se encuentra git.");
        var before = await HeadAsync(git, path);
        var outcome = await u.StashAndPullAsync(path, ct);
        await AfterPullActionAsync(git, path, before, outcome);
        return outcome;
    }

    public async Task<ActionOutcome> MergeAsync(string path, CancellationToken ct = default)
    {
        using var activity = RepoActivity.Begin(path, "Fusionando");
        var git = Git;
        var u = Updater();
        if (git is null || u is null) return new(false, "No se encuentra git.");
        var before = await HeadAsync(git, path);
        var outcome = await u.MergeAsync(path, ct);
        await AfterPullActionAsync(git, path, before, outcome);
        return outcome;
    }

    public async Task<List<string>> UnpushedAsync(string path) =>
        Updater() is { } u ? await u.UnpushedCommitsAsync(path) : new List<string>();

    /// <summary>Sube la rama actual (push normal, nunca forzado) y refresca la fila con una comprobación.</summary>
    public async Task<ActionOutcome> PushAsync(string path, CancellationToken ct = default)
    {
        using var activity = RepoActivity.Begin(path, "Subiendo");
        var u = Updater();
        if (u is null) return new(false, "No se encuentra git.");
        var outcome = await u.PushAsync(path, ct);
        await CheckRepoAsync(path);
        return outcome;
    }

    /// <summary>Sube a los remotos elegidos (repositorios con varios) y refresca la fila.</summary>
    public async Task<ActionOutcome> PushToAsync(string path, IReadOnlyList<string> remotes, CancellationToken ct = default)
    {
        using var activity = RepoActivity.Begin(path, "Subiendo");
        var u = Updater();
        if (u is null) return new(false, "No se encuentra git.");
        var outcome = await u.PushToAsync(path, remotes, ct);
        await CheckRepoAsync(path);
        return outcome;
    }

    /// <summary>Recuerda a qué remotos sube cada repositorio.</summary>
    public void SavePushRemotes(IReadOnlyDictionary<string, bool> choices)
    {
        if (choices.Count == 0) return;
        foreach (var (key, value) in choices) Settings.PushRemotes[key] = value;
        foreach (var r in Results)
            foreach (var remote in r.Remotes)
                if (choices.TryGetValue(Remotes.Key(r.Path, remote.Name), out var value)) remote.Included = value;
        SettingsStore.Save(Settings);
    }

    public async Task<List<(string Name, string Url)>> RemotesAsync(string path) =>
        Git is { } g ? await Remotes.ListAsync(g, path) : new();

    public async Task<ActionOutcome> RemoveRemoteAsync(string path, string name)
    {
        if (Git is not { } git) return new(false, "No se encuentra git.");
        var outcome = await new RepoSetup(git).RemoveRemoteAsync(path, name);
        await CheckRepoAsync(path);
        return outcome;
    }

    public async Task<(ActionOutcome Outcome, List<string> Branches)> PruneAndListBranchesAsync(string path, CancellationToken ct = default) =>
        Updater() is { } u ? await u.PruneAndListRemoteBranchesAsync(path, ct) : (new ActionOutcome(false, "No se encuentra git."), new List<string>());

    /// <summary>Cambia la rama remota que sigue la rama actual (o, con null, deja de seguir ninguna) y refresca la fila.</summary>
    public async Task<ActionOutcome> SetUpstreamAsync(string path, string? remoteBranch, CancellationToken ct = default)
    {
        var u = Updater();
        if (u is null) return new(false, "No se encuentra git.");
        var outcome = remoteBranch is null ? await u.UnsetUpstreamAsync(path, ct) : await u.SetUpstreamAsync(path, remoteBranch, ct);
        await CheckRepoAsync(path);
        return outcome;
    }

    // ── Crear repositorios, commits y remoto ─────────────────────────────────────

    /// <summary>
    /// Crea e inicializa un repositorio (con primer commit opcional) y, si se da una dirección, le asigna el remoto.
    /// La fila del repositorio nuevo aparece en la lista aunque esté fuera de las carpetas de búsqueda.
    /// </summary>
    public async Task<ActionOutcome> CreateRepoAsync(string folder, string branch, bool firstCommit, string message, bool readme,
        string remoteUrl, bool pushFirst, CancellationToken ct = default)
    {
        if (Git is not { } git) return new(false, "No se encuentra git.");
        var setup = new RepoSetup(git);
        var outcome = await setup.InitAsync(folder, branch, firstCommit, message, readme, ct);
        folder = folder.Trim();
        if (!outcome.Ok)
        {
            // Si el repositorio llegó a crearse (falló solo el commit), se refresca su fila igualmente.
            if (Directory.Exists(Path.Combine(folder, ".git"))) await CheckRepoAsync(folder);
            return outcome;
        }

        if (remoteUrl.Trim().Length > 0)
        {
            var remote = await setup.SetRemoteAsync(folder, "origin", remoteUrl, fetch: true, pushFirst, ct);
            outcome = new(outcome.Ok && remote.Ok, outcome.Message + "\n" + remote.Message);
        }
        await CheckRepoAsync(folder);
        return outcome;
    }

    public async Task<List<string>> ChangesAsync(string path) =>
        Git is { } g ? await new RepoSetup(g).ChangesAsync(path) : new List<string>();

    public async Task<ActionOutcome> CommitAsync(string path, string message, bool stageAll, CancellationToken ct = default)
    {
        if (Git is not { } git) return new(false, "No se encuentra git.");
        var outcome = await new RepoSetup(git).CommitAsync(path, message, stageAll, ct);
        await CheckRepoAsync(path);
        return outcome;
    }

    public async Task<(string Name, string Url)?> GetRemoteAsync(string path) =>
        Git is { } g ? await new RepoSetup(g).GetRemoteAsync(path) : null;

    public async Task<ActionOutcome> SetRemoteAsync(string path, string name, string url, bool fetch, bool pushFirst, CancellationToken ct = default)
    {
        if (Git is not { } git) return new(false, "No se encuentra git.");
        var outcome = await new RepoSetup(git).SetRemoteAsync(path, name, url, fetch, pushFirst, ct);
        await CheckRepoAsync(path);
        return outcome;
    }

    public async Task<string?> WebUrlAsync(string path) => Updater() is { } u ? await u.WebUrlAsync(path) : null;

    /// <summary>Permite iniciar sesión en el servidor del repositorio y refresca la fila.</summary>
    public async Task<ActionOutcome> LoginAsync(string path, CancellationToken ct = default)
    {
        var u = Updater();
        if (u is null) return new(false, "No se encuentra git.");
        var outcome = await u.LoginAsync(path, ct);
        if (!outcome.Ok) return outcome;
        await CheckRepoAsync(path);
        var others = Results.Where(x => x.AuthFailed && !x.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).Select(x => x.Path).ToList();
        foreach (var other in others) await CheckRepoAsync(other, ct);
        return others.Count == 0 ? outcome : new(true, $"{outcome.Message} Se han vuelto a comprobar otros {others.Count} que fallaban por el acceso.");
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

    private static async Task<string> HeadAsync(GitRunner git, string path) => (await git.RunAsync(path, new[] { "rev-parse", "HEAD" })).Text;

    /// <summary>Vuelve a comprobar el repositorio y, si la acción trajo commits nuevos, anota la fecha y los commits.</summary>
    private async Task AfterPullActionAsync(GitRunner git, string path, string headBefore, ActionOutcome outcome)
    {
        var fresh = await RecheckAsync(path);
        var after = await HeadAsync(git, path);
        if (fresh is null || !outcome.Ok || after == headBefore) return;

        fresh.PulledAt = DateTime.Now;
        fresh.NewCommits = (await git.RunAsync(path, new[] { "log", "--format=%h %s (%an)", "-n", "50", $"{headBefore}..{after}" })).Lines.ToList();
        Stamp(fresh);
        SavePulls();
        HistoryStore.SaveLast(Results);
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

    // ── Último pull con cambios ──────────────────────────────────────────────────

    private void LoadPulls()
    {
        var current = Json.ReadFile<Dictionary<string, PullInfo>>(AppPaths.PullDatesFile);
        if (current is not null)
        {
            foreach (var (path, info) in current) _pulls[path] = info;
            return;
        }
        // Formato anterior: solo la fecha.
        foreach (var (path, date) in Json.ReadFile<Dictionary<string, DateTime>>(AppPaths.PullDatesFile) ?? new())
            _pulls[path] = new PullInfo { Date = date };
        _pullsDirty = _pulls.Count > 0;
    }

    /// <summary>Git borra el reflog con el tiempo: la fecha del último push se guarda aparte.</summary>
    private void StampPush(RepoResult r)
    {
        var known = _pushes.TryGetValue(r.Path, out var date);
        if (r.PushedAt is { } pushed && (!known || date < pushed))
        {
            _pushes[r.Path] = pushed;
            _pushesDirty = true;
        }
        else if (known) r.PushedAt = date;
    }

    /// <summary>Si el resultado trae un pull con cambios, lo recuerda; si no, le pone el último que se conoce.</summary>
    private void Stamp(RepoResult r)
    {
        lock (_gate)
        {
            StampPush(r);
            if (r.PulledAt is { } date)
            {
                if (!_pulls.TryGetValue(r.Path, out var known) || known.Date < date)
                {
                    _pulls[r.Path] = new PullInfo { Date = date, Commits = r.NewCommits.ToList() };
                    _pullsDirty = true;
                }
            }
            else if (_pulls.TryGetValue(r.Path, out var known))
            {
                r.PulledAt = known.Date;
                if (r.NewCommits.Count == 0) r.NewCommits = known.Commits.ToList();
            }
        }
    }

    private void SavePulls()
    {
        lock (_gate)
        {
            if (_pushesDirty)
            {
                Json.WriteFile(AppPaths.PushDatesFile, _pushes);
                _pushesDirty = false;
            }
            if (!_pullsDirty) return;
            Json.WriteFile(AppPaths.PullDatesFile, _pulls);
            _pullsDirty = false;
        }
    }
}
