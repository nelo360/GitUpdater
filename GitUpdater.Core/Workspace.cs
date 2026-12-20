using System.Text;

namespace GitUpdater.Core;

/// <summary>Un bloque de cambios de un archivo, que se puede incluir o no en el commit.</summary>
public sealed record Hunk(string Header, string Raw, string Preview);

/// <summary>Los cambios de un archivo partidos en bloques.</summary>
public sealed record FilePatch(string Path, string Header, IReadOnlyList<Hunk> Hunks);

public sealed record SearchHit(string Path, int Line, string Text);

/// <summary>Lo que necesita el explorador: estado, comparación con el último commit, commit por partes y búsqueda.</summary>
public sealed class Workspace
{
    private readonly GitRunner _git;
    private readonly string _repo;

    public Workspace(GitRunner git, string repo)
    {
        _git = git;
        _repo = repo;
    }

    private Task<GitResult> Git(CancellationToken ct, params string[] args) => _git.RunAsync(_repo, args, ct);

    public Task<List<FileChange>> ChangesAsync(CancellationToken ct = default) => new WorkingTree(_git, _repo).ChangesAsync(ct);

    public async Task<string> BranchAsync(CancellationToken ct = default) => (await Git(ct, "branch", "--show-current")).Text;

    public static bool IsConflict(FileChange f) => f.Code is "DD" or "AU" or "UD" or "UA" or "DU" or "AA" or "UU";

    private async Task<bool> HasHeadAsync(CancellationToken ct) => (await Git(ct, "rev-parse", "--verify", "--quiet", "HEAD")).Ok;

    /// <summary>Hay una fusión, cherry-pick o revert a medias: el commit tiene que llevarlo todo.</summary>
    public async Task<bool> OperationInProgressAsync(CancellationToken ct = default)
    {
        foreach (var head in new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD" })
            if ((await Git(ct, "rev-parse", "--verify", "--quiet", head)).Ok) return true;
        return false;
    }

    // El diff se escribe en un archivo: así llegan los bytes tal cual, con sus finales de línea.
    private async Task<byte[]> DiffBytesAsync(string path, int context, CancellationToken ct)
    {
        var output = System.IO.Path.GetTempFileName();
        try
        {
            var res = await _git.RunAsync(_repo, new[]
            {
                "--literal-pathspecs", "-c", "diff.noprefix=false", "-c", "diff.mnemonicprefix=false", "diff", "HEAD",
                "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames", "--unified=" + context, "--output=" + output, "--", path,
            }, ct);
            if (!res.Ok) throw new InvalidOperationException(res.Message);
            return await File.ReadAllBytesAsync(output, ct);
        }
        finally { File.Delete(output); }
    }

    /// <summary>El archivo entero en dos columnas: a la izquierda como está en el último commit.</summary>
    public async Task<FileComparison> CompareWithHeadAsync(FileChange? change, string path, CancellationToken ct = default)
    {
        var full = System.IO.Path.Combine(_repo, path);
        if (change is { Untracked: true } || !await HasHeadAsync(ct))
            return await TextDiff.FilesAsync(_git, null, full, ct: ct);
        if (new FileInfo(full) is { Exists: true, Length: > TextDiff.MaxBytes })
            return new(Array.Empty<DiffRow>(), "El archivo pasa de 5 MB: no se compara línea a línea.");
        var rows = TextDiff.FromUnified(Encoding.UTF8.GetString(await DiffBytesAsync(path, 1000000, ct)), titles: false);
        return new(rows, rows.Count == 0 ? "No hay cambios de texto respecto al último commit." : "");
    }

    /// <summary>El archivo tal como lo dejaría git al sacarlo del último commit, o null si allí no está.</summary>
    public async Task<TextFile?> HeadFileAsync(FileChange? change, string path, CancellationToken ct = default)
    {
        if (change is { Untracked: true } || !await HasHeadAsync(ct)) return null;
        var old = change?.OldPath ?? path;
        var folder = Directory.CreateTempSubdirectory("gitupdater-head-").FullName;
        try
        {
            var env = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = System.IO.Path.Combine(folder, "indice") };
            var outside = System.IO.Path.Combine(folder, "archivos") + System.IO.Path.DirectorySeparatorChar;
            var read = await _git.RunAsync(_repo, new[] { "read-tree", "HEAD" }, ct, env: env);
            if (!read.Ok) return null;
            var checkout = await _git.RunAsync(_repo, new[] { "checkout-index", "--prefix=" + outside.Replace('\\', '/'), "--", old }, ct, env: env);
            var file = System.IO.Path.Combine(outside, old);
            return checkout.Ok && File.Exists(file) ? TextFile.Load(file) : null;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Los bloques de cambios de un archivo ya conocido por git, o null si solo se puede incluir entero.</summary>
    public async Task<FilePatch?> PatchAsync(FileChange change, CancellationToken ct = default)
    {
        if (change.Untracked || change.OldPath is not null || IsConflict(change) || !await HasHeadAsync(ct)) return null;
        // Latin-1 convierte cada byte en un carácter: el parche se puede recomponer sin alterar nada.
        var text = Encoding.Latin1.GetString(await DiffBytesAsync(change.Path, 3, ct));
        var first = text.IndexOf("\n@@ ", StringComparison.Ordinal);
        if (first < 0 || text.Contains("\nnew file mode ") || text.Contains("\ndeleted file mode ")) return null;

        var header = text[..(first + 1)];
        var hunks = new List<Hunk>();
        for (var start = first + 1; start < text.Length;)
        {
            var next = text.IndexOf("\n@@ ", start, StringComparison.Ordinal);
            var raw = next < 0 ? text[start..] : text[start..(next + 1)];
            var preview = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(raw)).Replace("\r", "").TrimEnd('\n');
            hunks.Add(new Hunk(preview.Split('\n')[0], raw, preview));
            start += raw.Length;
        }
        return new FilePatch(change.Path, header, hunks);
    }

    /// <summary>
    /// Commit de los archivos indicados y, de los que vienen partidos, solo de los bloques elegidos. Se prepara en un índice
    /// aparte: lo que no se incluye (también lo ya preparado con «git add») se queda como estaba.
    /// </summary>
    public async Task<ActionOutcome> CommitAsync(IReadOnlyList<FileChange> whole, IReadOnlyList<(FilePatch Patch, IReadOnlyList<int> Selected)> partial,
        string message, CancellationToken ct = default)
    {
        message = message.Trim();
        partial = partial.Where(p => p.Selected.Count > 0).ToList();
        if (message.Length == 0) return new(false, "Escribe el mensaje del commit.");
        if (whole.Count == 0 && partial.Count == 0) return new(false, "Marca al menos un archivo o un bloque.");
        if (whole.Any(IsConflict)) return new(false, "Hay archivos en conflicto: resuélvelos y márcalos con «git add» antes del commit.");

        if (await OperationInProgressAsync(ct))
        {
            if (partial.Count > 0) return new(false, "Hay una fusión a medias: en este commit cada archivo va entero.");
            return await CommitMergeAsync(whole, message, ct);
        }
        if ((await Git(ct, "config", "user.name")).Text.Length == 0 || (await Git(ct, "config", "user.email")).Text.Length == 0)
            return new(false, "git no sabe quién eres. Rellena tu nombre y correo en Ajustes > Cuenta de git y vuelve a intentarlo.");

        var index = System.IO.Path.GetTempFileName();
        var patchFile = System.IO.Path.GetTempFileName();
        File.Delete(index); // git no admite un índice vacío: que lo cree él
        var env = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = index };
        Task<GitResult> OnIndex(string? stdin, params string[] args) => _git.RunAsync(_repo, args, ct, stdin: stdin, env: env);
        try
        {
            var hasHead = await HasHeadAsync(ct);
            var read = await OnIndex(null, "read-tree", hasHead ? "HEAD" : "--empty");
            if (!read.Ok) return new(false, "No se pudo preparar el commit:\n" + read.Message);

            if (whole.Count > 0)
            {
                var add = await OnIndex(string.Join('\0', whole.SelectMany(f => f.Paths)),
                    "--literal-pathspecs", "add", "-A", "-f", "--pathspec-from-file=-", "--pathspec-file-nul");
                if (!add.Ok) return new(false, "No se pudieron añadir los archivos:\n" + add.Message);
            }
            foreach (var (patch, selected) in partial)
            {
                var text = patch.Header + string.Concat(selected.OrderBy(i => i).Select(i => patch.Hunks[i].Raw));
                await File.WriteAllBytesAsync(patchFile, Encoding.Latin1.GetBytes(text), ct);
                var apply = await OnIndex(null, "apply", "--cached", "--recount", "--whitespace=nowarn", patchFile);
                if (!apply.Ok) return new(false, $"No se pudieron aplicar los bloques de «{patch.Path}» (¿ha cambiado el archivo?):\n" + apply.Message);
            }

            if (hasHead && (await OnIndex(null, "diff", "--cached", "--quiet")).Ok) return new(false, "No hay nada que guardar en lo que has marcado.");
            var commit = await OnIndex(null, "commit", "-q", "-m", message);
            if (!commit.Ok) return new(false, "No se pudo hacer el commit:\n" + commit.Message);

            // El índice de siempre tiene que reflejar lo recién guardado en esos archivos.
            var done = whole.SelectMany(f => f.Paths).Concat(partial.Select(p => p.Patch.Path));
            await _git.RunAsync(_repo, new[] { "--literal-pathspecs", "reset", "-q", "--pathspec-from-file=-", "--pathspec-file-nul" }, ct, stdin: string.Join('\0', done));
            var info = (await Git(ct, "log", "-1", "--format=%h %s")).Text;
            return new(true, "Commit hecho: " + info);
        }
        finally
        {
            File.Delete(patchFile);
            if (File.Exists(index)) File.Delete(index);
        }
    }

    private async Task<ActionOutcome> CommitMergeAsync(IReadOnlyList<FileChange> files, string message, CancellationToken ct)
    {
        var add = await _git.RunAsync(_repo, new[] { "--literal-pathspecs", "add", "-A", "--pathspec-from-file=-", "--pathspec-file-nul" }, ct,
            stdin: string.Join('\0', files.Where(f => f.Untracked || f.Code[1] != ' ').Select(f => f.Path)));
        if (!add.Ok) return new(false, "No se pudieron añadir los archivos:\n" + add.Message);
        var commit = await Git(ct, "commit", "-q", "-m", message);
        return commit.Ok ? new(true, "Commit de la fusión hecho.") : new(false, "No se pudo hacer el commit:\n" + commit.Message);
    }

    /// <summary>Busca un texto en los archivos seguidos y en los nuevos (no en los ignorados), sin distinguir mayúsculas.</summary>
    public async Task<List<SearchHit>> SearchAsync(string text, CancellationToken ct = default, int max = 500)
    {
        var res = await _git.RunAsync(_repo, new[] { "grep", "-n", "-I", "-i", "-z", "--untracked", "--no-color", "-F", "-e", text }, ct, silent: true);
        if (res.ExitCode > 1) throw new InvalidOperationException(res.Message);
        var hits = new List<SearchHit>();
        foreach (var line in res.Stdout.Split('\n'))
        {
            var parts = line.TrimEnd('\r').Split('\0', 3);
            if (parts.Length == 3 && int.TryParse(parts[1], out var number)) hits.Add(new SearchHit(parts[0], number, parts[2].Trim()));
            if (hits.Count == max) break;
        }
        return hits;
    }
}
