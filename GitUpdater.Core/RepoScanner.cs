namespace GitUpdater.Core;

public static class RepoScanner
{
    private static readonly string[] AlwaysSkipped = { "AppData", "node_modules", "$Recycle.Bin", "System Volume Information" };

    /// <summary>Busca carpetas con un .git dentro de las carpetas indicadas en los ajustes.</summary>
    public static IReadOnlyList<string> Find(AppSettings settings, CancellationToken ct = default)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Path, int Level)>();

        foreach (var root in settings.Folders)
        {
            try
            {
                if (Directory.Exists(root)) queue.Enqueue((Normalize(root), 0));
            }
            catch (ArgumentException) { /* ruta no válida */ }
        }

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.None, // los ocultos se filtran más abajo, según los ajustes
            RecurseSubdirectories = false,
        };

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (path, level) = queue.Dequeue();
            if (!visited.Add(path)) continue; // Documentos está dentro de la carpeta personal: no repetir
            if (level > 0 && IsExcluded(path, settings.Exclusions)) continue;

            var isRepo = IsRepo(path);
            if (isRepo) found.Add(path);

            // Dentro de un repositorio no se sigue buscando, salvo que sea una de las carpetas de partida.
            if ((isRepo && level > 0) || level >= settings.Depth) continue;

            IEnumerable<DirectoryInfo> children;
            try
            {
                children = new DirectoryInfo(path).EnumerateDirectories("*", options).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var child in children)
            {
                if (child.LinkTarget is not null) continue; // enlaces y uniones: pueden dar vueltas en círculo
                if (Array.Exists(AlwaysSkipped, n => n.Equals(child.Name, StringComparison.OrdinalIgnoreCase))) continue;
                if (!settings.IncludeHidden &&
                    (child.Name.StartsWith('.') || (child.Attributes & FileAttributes.Hidden) != 0)) continue;
                queue.Enqueue((Normalize(child.FullName), level + 1));
            }
        }

        return found.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsRepo(string path) =>
        Directory.Exists(Path.Combine(path, ".git")) || File.Exists(Path.Combine(path, ".git")); // .git puede ser un archivo (worktrees, submódulos)

    /// <summary>Una exclusión es un nombre de carpeta ("node_modules") o una ruta completa.</summary>
    public static bool IsExcluded(string path, IEnumerable<string> exclusions)
    {
        var name = Path.GetFileName(path);
        foreach (var raw in exclusions)
        {
            var e = raw.Trim();
            if (e.Length == 0) continue;
            if (e.Contains('\\') || e.Contains('/') || e.Contains(':'))
            {
                var full = Normalize(e);
                if (path.Equals(full, StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
            }
            else if (name.Equals(e, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) is { Length: > 2 } p ? p : Path.GetFullPath(path);
}
