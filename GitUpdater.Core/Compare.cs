using System.Text.RegularExpressions;

namespace GitUpdater.Core;

public enum DiffKind { Same, Changed, Added, Removed, Header }

/// <summary>Una fila de la vista lado a lado. Sin número, ese lado está vacío.</summary>
public sealed record DiffRow(DiffKind Kind, int? LeftNo, string Left, int? RightNo, string Right)
{
    public static DiffRow Title(string text) => new(DiffKind.Header, null, text, null, "");
}

/// <summary>El resultado de comparar dos archivos: las filas y, si hace falta, qué se ha observado.</summary>
public sealed record FileComparison(IReadOnlyList<DiffRow> Rows, string Note);

/// <summary>Convierte un diff de git en dos columnas y compara archivos sueltos. No modifica nada.</summary>
public static class TextDiff
{
    public const long MaxBytes = 5 * 1024 * 1024;

    private static readonly Regex Hunk = new(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@");

    /// <summary>
    /// Empareja las líneas quitadas con las añadidas que las sustituyen. Un diff combinado (fusiones, «@@@») no se
    /// puede poner en dos columnas: devuelve una lista vacía.
    /// </summary>
    public static List<DiffRow> FromUnified(string diff, bool titles = true)
    {
        var rows = new List<DiffRow>();
        var removed = new List<(int No, string Text)>();
        var added = new List<(int No, string Text)>();
        int left = 0, right = 0, leftPending = 0, rightPending = 0;

        void Flush()
        {
            for (var i = 0; i < Math.Max(removed.Count, added.Count); i++)
            {
                if (i >= removed.Count) rows.Add(new(DiffKind.Added, null, "", added[i].No, added[i].Text));
                else if (i >= added.Count) rows.Add(new(DiffKind.Removed, removed[i].No, removed[i].Text, null, ""));
                else rows.Add(new(DiffKind.Changed, removed[i].No, removed[i].Text, added[i].No, added[i].Text));
            }
            removed.Clear();
            added.Clear();
        }

        foreach (var raw in diff.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (leftPending > 0 || rightPending > 0)
            {
                // Dentro de un bloque manda la primera letra: «--- x» es aquí la línea «-- x» quitada.
                var mark = line.Length > 0 ? line[0] : ' ';
                var text = line.Length > 0 ? line[1..] : "";
                if (mark == '-') { removed.Add((left++, text)); leftPending--; }
                else if (mark == '+') { added.Add((right++, text)); rightPending--; }
                else if (mark == ' ')
                {
                    Flush();
                    rows.Add(new(DiffKind.Same, left++, text, right++, text));
                    leftPending--;
                    rightPending--;
                }
                continue; // «\ No newline at end of file»
            }

            if (line.StartsWith("@@@", StringComparison.Ordinal)) return new();
            var hunk = Hunk.Match(line);
            if (hunk.Success)
            {
                Flush();
                left = int.Parse(hunk.Groups[1].Value);
                right = int.Parse(hunk.Groups[3].Value);
                leftPending = hunk.Groups[2].Success ? int.Parse(hunk.Groups[2].Value) : 1;
                rightPending = hunk.Groups[4].Success ? int.Parse(hunk.Groups[4].Value) : 1;
                if (titles && left > 1 && right > 1) rows.Add(DiffRow.Title($"⋯  desde la línea {right}"));
            }
            else if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Flush();
                var at = line.LastIndexOf(" b/", StringComparison.Ordinal);
                if (titles) rows.Add(DiffRow.Title(at > 0 ? line[(at + 3)..].TrimEnd('"') : line[11..]));
            }
            else if (line.StartsWith("Binary files ", StringComparison.Ordinal))
            {
                Flush();
                rows.Add(DiffRow.Title("Archivo binario: no se puede comparar línea a línea."));
            }
        }
        Flush();
        return rows;
    }

    /// <summary>El tramo que cambia entre dos líneas: lo que queda al quitar el principio y el final comunes.</summary>
    public static (int Start, int LeftLength, int RightLength) Inline(string left, string right)
    {
        var max = Math.Min(left.Length, right.Length);
        var start = 0;
        while (start < max && left[start] == right[start]) start++;
        var end = 0;
        while (end < max - start && left[left.Length - 1 - end] == right[right.Length - 1 - end]) end++;
        return (start, left.Length - start - end, right.Length - start - end);
    }

    /// <summary>Compara dos archivos con el diff de git. Un lado nulo es un archivo que no existe.</summary>
    public static async Task<FileComparison> FilesAsync(GitRunner git, string? left, string? right, bool ignoreSpaces = false, CancellationToken ct = default)
    {
        foreach (var path in new[] { left, right })
            if (path is not null && new FileInfo(path).Length > MaxBytes)
                return new(Array.Empty<DiffRow>(), "Uno de los archivos pasa de 5 MB: no se compara línea a línea.");

        left = left is null ? null : Path.GetFullPath(left);
        right = right is null ? null : Path.GetFullPath(right);
        // git se ejecuta desde una carpeta neutra: desde la de los archivos leería su «.git/config», que puede no valer.
        var folder = Path.GetTempPath();
        // Sin programas externos ni conversiones: se comparan los archivos tal como están.
        var args = new List<string> { "-c", "core.autocrlf=false", "diff", "--no-index", "--no-color", "--no-ext-diff", "--no-textconv", "--ignore-cr-at-eol", "-U1000000" };
        if (ignoreSpaces) args.Add("--ignore-space-change");
        args.AddRange(new[] { "--", left ?? "/dev/null", right ?? "/dev/null" });

        var result = await git.RunAsync(folder, args, ct);
        // 0: iguales; 1: distintos. Cualquier otro código es un fallo.
        if (result.ExitCode > 1) return new(Array.Empty<DiffRow>(), "No se pudieron comparar:\n" + result.Combined.Trim());

        var rows = FromUnified(result.Stdout, titles: false);
        if (rows.Count > 0) return new(rows, rows.All(r => r.Kind == DiffKind.Same) ? "No hay diferencias de texto." : "");
        if (result.Stdout.Contains("Binary files ", StringComparison.Ordinal))
            return new(Array.Empty<DiffRow>(), "Son archivos binarios y son distintos.");
        if (left is null || right is null) return new(rows, "El archivo está vacío.");

        // Sin diferencias, git no dice nada: se enseña el contenido a los dos lados.
        var same = await FolderDiff.SameContentAsync(left, right, ct);
        var lines = await File.ReadAllLinesAsync(right, ct);
        if (lines.Any(l => l.Contains('\0'))) return new(Array.Empty<DiffRow>(), same ? "Son archivos binarios idénticos." : "Son archivos binarios y son distintos.");
        return new(lines.Select((l, i) => new DiffRow(DiffKind.Same, i + 1, l, i + 1, l)).ToList(),
            same ? "Los archivos son idénticos." : ignoreSpaces ? "Solo cambian los espacios o los finales de línea." : "Solo cambian los finales de línea o la codificación.");
    }
}

public enum EntryState { Same, Different, OnlyLeft, OnlyRight, Unreadable }

/// <summary>Un archivo de la comparación de carpetas, con su ruta dentro de ellas.</summary>
public sealed record FolderEntry(string Path, EntryState State);

public static class FolderDiff
{
    public const int MaxFiles = 20_000;

    /// <summary>Compara dos carpetas archivo por archivo. La carpeta «.git» y los enlaces a otras carpetas no se recorren.</summary>
    public static Task<List<FolderEntry>> CompareAsync(string left, string right, IProgress<int>? progress = null, CancellationToken ct = default) => Task.Run(async () =>
    {
        var a = Files(left, ct);
        var b = Files(right, ct);
        var all = a.Union(b, StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        var result = new List<FolderEntry>(all.Count);
        foreach (var path in all)
        {
            ct.ThrowIfCancellationRequested();
            EntryState state;
            if (!b.Contains(path)) state = EntryState.OnlyLeft;
            else if (!a.Contains(path)) state = EntryState.OnlyRight;
            else
            {
                try { state = await SameContentAsync(Path.Combine(left, path), Path.Combine(right, path), ct) ? EntryState.Same : EntryState.Different; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { state = EntryState.Unreadable; }
            }
            result.Add(new(path, state));
            if (result.Count % 100 == 0) progress?.Report(result.Count);
        }
        return result;
    }, ct);

    private static HashSet<string> Files(string root, CancellationToken ct)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            FileSystemInfo[] entries;
            try { entries = folder.GetFileSystemInfos(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var entry in entries)
            {
                if (entry is DirectoryInfo dir)
                {
                    if (!dir.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) && (dir.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(dir);
                }
                else found.Add(System.IO.Path.GetRelativePath(root, entry.FullName));

                if (found.Count > MaxFiles) throw new InvalidOperationException($"Hay más de {MaxFiles} archivos: elige una carpeta más pequeña.");
            }
        }
        return found;
    }

    public static async Task<bool> SameContentAsync(string a, string b, CancellationToken ct = default)
    {
        await using var x = File.OpenRead(a);
        await using var y = File.OpenRead(b);
        if (x.Length != y.Length) return false;
        var first = new byte[81920];
        var second = new byte[81920];
        int read;
        while ((read = await x.ReadAtLeastAsync(first, first.Length, throwOnEndOfStream: false, ct)) > 0)
        {
            var other = await y.ReadAtLeastAsync(second.AsMemory(0, read), read, throwOnEndOfStream: false, ct);
            if (other != read || !first.AsSpan(0, read).SequenceEqual(second.AsSpan(0, read))) return false;
        }
        return true;
    }
}
