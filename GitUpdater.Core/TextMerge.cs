using System.Text;

namespace GitUpdater.Core;

/// <summary>Pasa un bloque de diferencias de un texto a otro, a partir de las filas de la comparación.</summary>
public static class TextMerge
{
    /// <summary>Compara dos textos que están en memoria (con cambios sin guardar, por ejemplo).</summary>
    public static async Task<FileComparison> DiffAsync(GitRunner git, string left, string right, bool ignoreSpaces = false, CancellationToken ct = default)
    {
        var a = Path.GetTempFileName();
        var b = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(a, left, new UTF8Encoding(false), ct);
            await File.WriteAllTextAsync(b, right, new UTF8Encoding(false), ct);
            return await TextDiff.FilesAsync(git, a, b, ignoreSpaces, ct);
        }
        finally { File.Delete(a); File.Delete(b); }
    }

    /// <summary>
    /// Devuelve <paramref name="target"/> con las líneas de las filas <paramref name="first"/> a <paramref name="last"/>
    /// sustituidas por las de <paramref name="source"/>. Lo demás no se toca, y los finales de línea siguen siendo los
    /// del destino.
    /// </summary>
    /// <param name="toRight">El origen es la columna izquierda y el destino la derecha; si no, al revés.</param>
    public static string CopyBlock(string source, string target, IReadOnlyList<DiffRow> rows, int first, int last, bool toRight)
    {
        var from = Lines(source);
        var to = Lines(target);
        int? SourceNo(DiffRow r) => toRight ? r.LeftNo : r.RightNo;
        int? TargetNo(DiffRow r) => toRight ? r.RightNo : r.LeftNo;

        var block = rows.Skip(first).Take(last - first + 1).ToList();
        var taken = block.Select(SourceNo).OfType<int>().Where(n => n >= 1 && n <= from.Count).Select(n => from[n - 1]).ToList();
        var replaced = block.Select(TargetNo).OfType<int>().ToList();

        // Si el destino no tiene ninguna línea en el bloque, se inserta detrás de la última que haya antes.
        var start = replaced.Count > 0 ? replaced[0] - 1 : rows.Take(first).Select(TargetNo).OfType<int>().LastOrDefault();
        start = Math.Clamp(start, 0, to.Count);
        var count = Math.Min(replaced.Count, to.Count - start);

        var eol = EndOfLine(target.Length > 0 ? target : source);
        var toTheEnd = start + count == to.Count;
        var added = taken.Select(l => (l.Text, End: l.End.Length == 0 ? "" : eol)).ToList();
        // Una línea que era la última y no tenía salto, si deja de serlo lo necesita.
        for (var i = 0; i < added.Count; i++)
            if (added[i].End.Length == 0 && (i < added.Count - 1 || !toTheEnd)) added[i] = (added[i].Text, eol);

        to.RemoveRange(start, count);
        if (added.Count > 0 && start > 0 && to[start - 1].End.Length == 0) to[start - 1] = (to[start - 1].Text, eol);
        to.InsertRange(start, added);

        var result = new StringBuilder();
        foreach (var (text, end) in to) result.Append(text).Append(end);
        return result.ToString();
    }

    private static string EndOfLine(string text)
    {
        int crlf = 0, lf = 0;
        for (var i = 0; i < text.Length; i++)
            if (text[i] == '\n') { if (i > 0 && text[i - 1] == '\r') crlf++; else lf++; }
        return crlf >= lf && crlf > 0 ? "\r\n" : lf > 0 ? "\n" : Environment.NewLine;
    }

    // Las líneas se cortan como las cuenta git: en «\n».
    private static List<(string Text, string End)> Lines(string text)
    {
        var lines = new List<(string, string)>();
        for (var start = 0; start < text.Length;)
        {
            var at = text.IndexOf('\n', start);
            if (at < 0) { lines.Add((text[start..], "")); break; }
            var cr = at > start && text[at - 1] == '\r';
            lines.Add((text[start..(cr ? at - 1 : at)], cr ? "\r\n" : "\n"));
            start = at + 1;
        }
        return lines;
    }
}
