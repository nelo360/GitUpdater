namespace GitUpdater.Core;

/// <summary>
/// En qué se está trabajando ahora mismo en cada repositorio, para pintarlo en su fila de la lista.
/// Lo escriben las ejecuciones y git desde cualquier hilo; la ventana lo consulta mientras haya algo en marcha.
/// </summary>
public static class RepoActivity
{
    /// <param name="Percent">Lo que lleva git, o «null» si no se sabe (conectando, o una tarea sin porcentaje).</param>
    public sealed record State(string Label, int? Percent, bool Waiting)
    {
        public string Text => Waiting ? "En espera" : Percent is { } p ? $"{Label} {p} %" : $"{Label}…";
    }

    private sealed class Entry
    {
        public string Label = "";
        public int? Percent;
        public int Running;
        public bool Queued;
    }

    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string repo) => repo.TrimEnd('\\', '/');

    public static bool Any
    {
        get { lock (Entries) return Entries.Count > 0; }
    }

    public static State? Get(string repo)
    {
        lock (Entries)
            return Entries.TryGetValue(Key(repo), out var e) ? new State(e.Label, e.Percent, e.Running == 0) : null;
    }

    /// <summary>Le llegará el turno en esta ejecución.</summary>
    public static void Queue(string repo)
    {
        lock (Entries) Of(repo).Queued = true;
    }

    /// <summary>Se está trabajando en él hasta que se suelte lo devuelto. Se puede anidar (subir y volver a comprobar).</summary>
    public static IDisposable Begin(string repo, string label)
    {
        lock (Entries)
        {
            var e = Of(repo);
            (e.Label, e.Percent, e.Queued) = (label, null, false);
            e.Running++;
        }
        return new Scope(Key(repo));
    }

    public static bool IsRunning(string repo)
    {
        lock (Entries) return Entries.TryGetValue(Key(repo), out var e) && e.Running > 0;
    }

    public static void Report(string repo, string label, int percent)
    {
        lock (Entries)
            if (Entries.TryGetValue(Key(repo), out var e) && e.Running > 0) (e.Label, e.Percent) = (label, Math.Clamp(percent, 0, 100));
    }

    /// <summary>La ejecución ha terminado o se ha cancelado: nadie más queda esperando turno.</summary>
    public static void ClearQueued()
    {
        lock (Entries)
            foreach (var (key, e) in Entries.ToList())
            {
                e.Queued = false;
                if (e.Running == 0) Entries.Remove(key);
            }
    }

    private static Entry Of(string repo)
    {
        if (!Entries.TryGetValue(Key(repo), out var e)) Entries[Key(repo)] = e = new Entry();
        return e;
    }

    private sealed class Scope(string key) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            lock (Entries)
            {
                if (_done || !Entries.TryGetValue(key, out var e)) return;
                _done = true;
                if (--e.Running <= 0 && !e.Queued) Entries.Remove(key);
            }
        }
    }
}
