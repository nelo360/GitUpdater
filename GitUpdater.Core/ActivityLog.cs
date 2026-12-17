using System.Text;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

public enum LogLevel
{
    /// <summary>Consultas internas de git (rev-parse, status, config…): solo se enseñan si se pide el detalle.</summary>
    Detail,
    Info,
    /// <summary>Un comando que se lanza.</summary>
    Command,
    /// <summary>Lo que imprime un comando.</summary>
    Output,
    Success,
    Warning,
    Error,
}

public sealed record LogEntry(DateTime Time, LogLevel Level, string Source, string Text);

/// <summary>
/// Registro de actividad: todo lo que hace la aplicación (comandos de git, descargas, resultados) pasa por aquí.
/// La interfaz lo enseña en la consola y, si se activa, también se guarda en un archivo por día.
/// </summary>
public static class ActivityLog
{
    public const int KeepDays = 14;

    private static readonly object Gate = new();
    private static string? _dir;

    /// <summary>Se dispara por cada línea, desde el hilo que la escribe (quien escuche debe pasar al hilo de la interfaz).</summary>
    public static event Action<LogEntry>? Written;

    public static void Write(LogLevel level, string source, string text)
    {
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = Redact(raw).TrimEnd();
            if (line.Length == 0) continue;
            var entry = new LogEntry(DateTime.Now, level, source, line);
            ToFile(entry);
            try { Written?.Invoke(entry); } catch { /* un oyente roto no debe tumbar la acción que se registra */ }
        }
    }

    public static void Info(string source, string text) => Write(LogLevel.Info, source, text);
    public static void Success(string source, string text) => Write(LogLevel.Success, source, text);
    public static void Warning(string source, string text) => Write(LogLevel.Warning, source, text);
    public static void Error(string source, string text) => Write(LogLevel.Error, source, text);

    // Direcciones con usuario y contraseña (https://usuario:token@host) y tokens conocidos.
    private static readonly Regex UrlCredentials = new(@"(?<=\b[a-z][a-z0-9+.-]*://)[^/@\s]+@", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Tokens = new(@"\b(gh[pousr]_[A-Za-z0-9]{16,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,})", RegexOptions.Compiled);

    /// <summary>Quita contraseñas y tokens de un texto antes de enseñarlo o guardarlo.</summary>
    public static string Redact(string text) =>
        Secrets.Replace(Tokens.Replace(UrlCredentials.Replace(text, "***@"), "***"), "$1=***");

    // Líneas del protocolo de credenciales de git («password=…»).
    private static readonly Regex Secrets = new(@"\b(password|passwd|token|secret)=\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // ── Archivo ──────────────────────────────────────────────────────────────────

    /// <summary>Empieza a guardar el registro en <paramref name="directory"/> (un archivo por día) y borra los antiguos.</summary>
    public static void EnableFile(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var old in Directory.EnumerateFiles(directory, "*.log"))
                if (File.GetLastWriteTime(old) < DateTime.Now.AddDays(-KeepDays)) File.Delete(old);
        }
        catch { /* si no se puede, la consola sigue funcionando */ }
        lock (Gate) _dir = directory;
    }

    public static void DisableFile() { lock (Gate) _dir = null; }

    private static void ToFile(LogEntry e)
    {
        lock (Gate)
        {
            if (_dir is null) return;
            try
            {
                var tag = e.Level switch { LogLevel.Error => "ERR", LogLevel.Warning => "AVI", LogLevel.Success => "OK ", LogLevel.Command => "CMD", LogLevel.Output => "   ", LogLevel.Detail => "DET", _ => "INF" };
                var line = $"{e.Time:HH:mm:ss} [{tag}] {(e.Source.Length > 0 ? e.Source + ": " : "")}{e.Text}{Environment.NewLine}";
                File.AppendAllText(Path.Combine(_dir, $"{e.Time:yyyy-MM-dd}.log"), line, new UTF8Encoding(false));
            }
            catch { /* disco lleno o archivo bloqueado: se ignora */ }
        }
    }
}
