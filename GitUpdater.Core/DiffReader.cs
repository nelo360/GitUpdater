using System.Text;

namespace GitUpdater.Core;

/// <summary>Lee los cambios línea a línea (diff) de un commit o de lo que aún no se ha guardado. No modifica nada.</summary>
public sealed class DiffReader
{
    public const int MaxLines = 5000;

    // Sin programas externos de diff: la salida es siempre la de git y no se ejecuta nada del repositorio.
    private static readonly string[] Safe = { "--no-color", "--no-ext-diff", "--no-textconv" };

    private readonly GitRunner _git;
    private readonly string _repo;

    public DiffReader(GitRunner git, string repo)
    {
        _git = git;
        _repo = repo;
    }

    private Task<GitResult> Git(CancellationToken ct, IEnumerable<string> args) => _git.RunAsync(_repo, args, ct, interactive: true);

    public async Task<string> CommitAsync(string hash, CancellationToken ct = default)
    {
        var res = await Git(ct, new[] { "show", "--format=", "--patch", "-M" }.Concat(Safe).Append(hash).Append("--"));
        if (!res.Ok) return "No se pudieron leer los cambios:\n" + res.Message;
        return res.Stdout.Trim().Length > 0 ? Limit(res.Stdout) : "Este commit no cambia ningún archivo (o es una fusión sin conflictos).";
    }

    /// <summary>Cambios sin guardar de los archivos indicados, o de todos si no se indica ninguno.</summary>
    public async Task<string> WorkingAsync(IReadOnlyCollection<string>? paths = null, CancellationToken ct = default)
    {
        var pathspec = paths is null ? Array.Empty<string>() : paths.ToArray();
        var hasHead = (await Git(ct, new[] { "rev-parse", "--verify", "--quiet", "HEAD" })).Ok;
        var args = new[] { "--literal-pathspecs", "diff" }.Concat(Safe).Append("-M").Append(hasHead ? "HEAD" : "--cached").Append("--").Concat(pathspec);
        var tracked = await Git(ct, args);
        var text = new StringBuilder(tracked.Ok ? tracked.Stdout : "No se pudieron leer los cambios:\n" + tracked.Message);

        // Los archivos nuevos que git aún no sigue no salen en el diff: se comparan contra la nada.
        var untracked = await Git(ct, new[] { "--literal-pathspecs", "ls-files", "--others", "--exclude-standard", "-z", "--" }.Concat(pathspec));
        foreach (var file in untracked.Stdout.TrimEnd('\r', '\n').Split('\0', StringSplitOptions.RemoveEmptyEntries).Take(100))
        {
            var diff = await Git(ct, new[] { "diff", "--no-index" }.Concat(Safe).Append("--").Append("/dev/null").Append(file));
            text.Append(diff.Stdout);
        }

        return text.Length > 0 ? Limit(text.ToString()) : "No hay cambios que mostrar.";
    }

    private static string Limit(string text)
    {
        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        return lines.Length <= MaxLines
            ? string.Join("\n", lines)
            : string.Join("\n", lines.Take(MaxLines)) + $"\n\n… {lines.Length - MaxLines} líneas más que no se muestran.";
    }

    /// <summary>El diff en RTF, con las líneas añadidas en verde y las quitadas en rojo.</summary>
    public static string ToRtf(string diff)
    {
        // Colores: 1 texto, 2 verde, 3 rojo, 4 gris, 5 fondo verde, 6 fondo rojo, 7 azul.
        var rtf = new StringBuilder(
            @"{\rtf1\ansi\deff0{\fonttbl{\f0 Consolas;}}{\colortbl;\red32\green32\blue32;\red20\green110\blue40;\red170\green30\blue30;" +
            @"\red120\green120\blue120;\red228\green246\blue230;\red253\green232\blue230;\red0\green90\blue180;}\viewkind4\uc1\f0\fs19 ");
        foreach (var line in diff.Split('\n'))
        {
            var style = line.StartsWith("diff --git") ? @"\b\cf1"
                : line.StartsWith("+++") || line.StartsWith("---") || line.StartsWith("index ") ? @"\cf4"
                : line.StartsWith('+') ? @"\cf2\highlight5"
                : line.StartsWith('-') ? @"\cf3\highlight6"
                : line.StartsWith("@@") ? @"\cf7"
                : @"\cf1";
            rtf.Append('{').Append(style).Append(' ').Append(MarkdownRtf.Escape(line.TrimEnd('\r'))).Append("}\\par\n");
        }
        return rtf.Append('}').ToString();
    }
}
