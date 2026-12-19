using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

/// <summary>Un archivo de registro: el del día («2026-12-19.log») o una parte apartada de él («2026-12-19.1.log»).</summary>
public sealed record LogFile(string Path, string Name, DateTime Day, int Part, long Size);

/// <summary>Una línea guardada. Las que no tienen el formato habitual van enteras en <see cref="Text"/>.</summary>
public sealed record LogLine(string Time, LogLevel Level, string Text);

public static class LogFiles
{
    private static readonly Regex FileName = new(@"^(\d{4}-\d{2}-\d{2})(?:\.(\d+))?\.log$");
    private static readonly Regex Line = new(@"^(\d\d:\d\d:\d\d) \[(...)\] (.*)$");

    /// <summary>Los registros de la carpeta, del más reciente al más antiguo. Otros archivos se ignoran.</summary>
    public static List<LogFile> List(string directory)
    {
        var files = new List<LogFile>();
        if (!Directory.Exists(directory)) return files;
        foreach (var path in Directory.EnumerateFiles(directory, "*.log"))
        {
            var name = System.IO.Path.GetFileName(path);
            var m = FileName.Match(name);
            if (!m.Success || !DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
            // Sin número es la parte que se está escribiendo: la más nueva del día.
            var part = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : int.MaxValue;
            files.Add(new LogFile(path, name, day, part, new FileInfo(path).Length));
        }
        return files.OrderByDescending(f => f.Day).ThenByDescending(f => f.Part).ToList();
    }

    public static List<LogLine> Read(string path)
    {
        var lines = new List<LogLine>();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } raw)
        {
            var m = Line.Match(raw);
            if (!m.Success) { lines.Add(new LogLine("", LogLevel.Output, raw)); continue; }
            var level = m.Groups[2].Value switch
            {
                "ERR" => LogLevel.Error, "AVI" => LogLevel.Warning, "OK " => LogLevel.Success, "CMD" => LogLevel.Command,
                "   " => LogLevel.Output, "DET" => LogLevel.Detail, _ => LogLevel.Info,
            };
            lines.Add(new LogLine(m.Groups[1].Value, level, m.Groups[3].Value));
        }
        return lines;
    }

    /// <summary>Guarda los archivos elegidos en un .zip, para enviarlos o archivarlos.</summary>
    public static void Export(IEnumerable<LogFile> files, string zipPath)
    {
        using var output = File.Create(zipPath);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        foreach (var file in files)
        {
            using var source = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var entry = zip.CreateEntry(file.Name).Open();
            source.CopyTo(entry);
        }
    }
}
