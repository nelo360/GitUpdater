namespace GitUpdater.Core;

/// <summary>Un archivo con cambios sin guardar. <see cref="Code"/> son las dos letras de «git status».</summary>
public sealed record FileChange(string Code, string Path, string? OldPath = null)
{
    public bool Untracked => Code == "??";

    /// <summary>Las rutas que hay que pasar a git (un renombrado son dos).</summary>
    public IEnumerable<string> Paths => OldPath is null ? new[] { Path } : new[] { OldPath, Path };

    public override string ToString() => $"{Code} {(OldPath is null ? Path : $"{OldPath} → {Path}")}";
}

/// <summary>Los cambios sin guardar: cuáles son, guardar solo algunos y descartarlos.</summary>
public sealed class WorkingTree
{
    private readonly GitRunner _git;
    private readonly string _repo;

    public WorkingTree(GitRunner git, string repo)
    {
        _git = git;
        _repo = repo;
    }

    private Task<GitResult> Git(CancellationToken ct, params string[] args) => _git.RunAsync(_repo, args, ct);

    public async Task<List<FileChange>> ChangesAsync(CancellationToken ct = default)
    {
        var res = await Git(ct, "--no-optional-locks", "status", "--porcelain=v1", "-z", "--untracked-files=all");
        var parts = res.Stdout.TrimEnd('\r', '\n').Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<FileChange>();
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length < 4) continue;
            var code = parts[i][..2];
            var path = parts[i][3..];
            // En un renombrado o copia, el nombre anterior viene a continuación.
            var old = (code.Contains('R') || code.Contains('C')) && i + 1 < parts.Length ? parts[++i] : null;
            list.Add(new FileChange(code, path, old));
        }
        return list;
    }

    /// <summary>Las rutas van por la entrada de git: así da igual cuántas sean o qué caracteres tengan.</summary>
    private Task<GitResult> WithPaths(IEnumerable<string> paths, CancellationToken ct, params string[] args) =>
        _git.RunAsync(_repo, new[] { "--literal-pathspecs" }.Concat(args).Append("--pathspec-from-file=-").Append("--pathspec-file-nul"),
            ct, stdin: string.Join('\0', paths));

    /// <summary>Hace un commit solo con los archivos indicados; el resto se queda como estaba.</summary>
    public async Task<ActionOutcome> CommitAsync(IReadOnlyList<FileChange> files, string message, CancellationToken ct = default)
    {
        message = message.Trim();
        if (message.Length == 0) return new(false, "Escribe el mensaje del commit.");
        if (files.Count == 0) return new(false, "Marca al menos un archivo.");
        if ((await Git(ct, "config", "user.name")).Text.Length == 0 || (await Git(ct, "config", "user.email")).Text.Length == 0)
            return new(false, "git no sabe quién eres. Rellena tu nombre y correo en Ajustes > Cuenta de git y vuelve a intentarlo.");

        // Solo se añade lo que aún tiene algo sin preparar (lo ya preparado, como un «git rm», no se puede volver a añadir).
        var pending = files.Where(f => f.Untracked || f.Code[1] != ' ').Select(f => f.Path).ToList();
        if (pending.Count > 0)
        {
            var add = await WithPaths(pending, ct, "add", "-A");
            if (!add.Ok) return new(false, "No se pudieron añadir los archivos:\n" + add.Message);
        }

        var commit = await WithPaths(files.SelectMany(f => f.Paths), ct, "commit", "-q", "-m", message);
        if (!commit.Ok) return new(false, "No se pudo hacer el commit:\n" + commit.Message);
        var info = (await Git(ct, "log", "-1", "--format=%h %s")).Text;
        return new(true, $"Commit hecho con {files.Count} archivo(s): {info}");
    }

    /// <summary>
    /// Quita los cambios de esos archivos dejándolos como en el último commit. No se borran del todo:
    /// quedan guardados en el stash, de donde se pueden recuperar.
    /// </summary>
    public async Task<ActionOutcome> DiscardAsync(IReadOnlyList<FileChange> files, CancellationToken ct = default)
    {
        if (files.Count == 0) return new(false, "No hay ningún archivo elegido.");
        var what = files.Count == 1 ? files[0].Path : $"{files.Count} archivos";
        var res = await WithPaths(files.SelectMany(f => f.Paths), ct, "stash", "push", "--include-untracked", "-m", "Descartado: " + what);
        return res.Ok
            ? new(true, $"Descartados los cambios de {what}. Se pueden recuperar desde «Stash…».")
            : new(false, "No se pudieron descartar los cambios:\n" + res.Message);
    }
}
