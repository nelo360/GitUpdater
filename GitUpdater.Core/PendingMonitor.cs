namespace GitUpdater.Core;

/// <summary>
/// Mantiene al día, en segundo plano, lo que queda sin subir. Hace falta tenerlo calculado de antemano:
/// cuando Windows está apagando ya no deja arrancar programas, así que entonces no se puede preguntar a git.
/// Revisa cada minuto y enseguida cuando algo cambia en la carpeta .git de un repositorio.
/// </summary>
public sealed class PendingMonitor : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(1), Settle = TimeSpan.FromSeconds(1);

    private readonly Func<GitRunner?> _git;
    private readonly Timer _timer;
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private IReadOnlyList<string> _repos = Array.Empty<string>();
    private bool _enabled, _includeChanges, _frozen, _disposed;

    public PendingMonitor(Func<GitRunner?> git)
    {
        _git = git;
        _timer = new Timer(_ => _ = RefreshAsync());
    }

    /// <summary>Lo último que se ha encontrado. Leerlo no ejecuta nada.</summary>
    public IReadOnlyList<PendingWork> Current { get; private set; } = Array.Empty<PendingWork>();

    public void Configure(IEnumerable<string> repos, bool enabled, bool includeChanges)
    {
        lock (_gate)
        {
            _repos = repos.ToList();
            _enabled = enabled;
            _includeChanges = includeChanges;
            Watch(enabled ? _repos : Array.Empty<string>());
            if (!enabled) Current = Array.Empty<PendingWork>();
        }
        Poke();
    }

    /// <summary>Al empezar el apagado: deja de lanzar git.</summary>
    public void Freeze()
    {
        _frozen = true;
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>El apagado se ha cancelado.</summary>
    public void Resume()
    {
        _frozen = false;
        Poke();
    }

    private void Poke()
    {
        if (!_frozen && !_disposed) _timer.Change(Settle, Every);
    }

    public async Task RefreshAsync()
    {
        await _busy.WaitAsync().ConfigureAwait(false);
        try
        {
            IReadOnlyList<string> repos;
            bool enabled, includeChanges;
            lock (_gate) (repos, enabled, includeChanges) = (_repos, _enabled, _includeChanges);
            if (_frozen || _disposed || !enabled || _git() is not { } git) return;
            var found = await PendingCheck.RunAsync(git, repos, includeChanges, TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            if (!_frozen) Current = found; // una revisión cortada por el apagado no vale
        }
        catch (Exception ex) { ActivityLog.Warning("apagado", "No se pudo revisar lo pendiente: " + ex.Message); }
        finally { _busy.Release(); }
    }

    private void Watch(IReadOnlyList<string> repos)
    {
        var wanted = repos.Select(r => Path.Combine(r, ".git")).Where(Directory.Exists).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var old in _watchers.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _watchers[old].Dispose();
            _watchers.Remove(old);
        }
        foreach (var dir in wanted.Where(d => !_watchers.ContainsKey(d)))
        {
            try
            {
                var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true };
                void Changed(object _, FileSystemEventArgs e)
                {
                    var name = e.Name ?? "";
                    // Commits, ramas, subidas y preparación de archivos; los objetos y los bloqueos no interesan.
                    if (!name.StartsWith("objects", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) Poke();
                }
                w.Changed += Changed;
                w.Created += Changed;
                w.Deleted += Changed;
                w.Renamed += (s, e) => Changed(s, e);
                w.EnableRaisingEvents = true;
                _watchers[dir] = w;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { /* queda la revisión de cada minuto */ }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        lock (_gate) Watch(Array.Empty<string>());
    }
}
