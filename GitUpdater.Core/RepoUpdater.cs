using System.Text.RegularExpressions;

namespace GitUpdater.Core;

public sealed record ActionOutcome(bool Ok, string Message);

/// <summary>
/// Actualiza un repositorio de forma segura: solo avanza la rama cuando es un fast-forward.
/// Nunca crea commits de fusión, ni hace rebase, ni deja el repositorio a medias por su cuenta.
/// </summary>
public sealed class RepoUpdater
{
    private readonly GitRunner _git;
    private readonly AppSettings _settings;

    public RepoUpdater(GitRunner git, AppSettings settings)
    {
        _git = git;
        _settings = settings;
    }

    private sealed class RepoState
    {
        public string? Branch;
        public string? Oid;
        public string? Upstream;
        public bool HasAheadBehind;
        public int Ahead, Behind;
        public int Dirty;
        public List<string> Unmerged = new();
        public List<(string Path, string IndexHash)> Phantoms = new();
    }

    private Task<GitResult> Git(string repo, CancellationToken ct, params string[] args) => _git.RunAsync(repo, args, ct);

    public async Task<RepoResult> UpdateAsync(string repo, CancellationToken ct = default)
    {
        try
        {
            var result = await UpdateCoreAsync(repo, ct);
            result.Path = repo;
            if (result.SuggestedCommand.Length == 0) result.SuggestedCommand = Suggest(result);
            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new RepoResult { Path = repo, Status = RepoStatus.Error, Detail = ex.Message, SuggestedCommand = $"git -C \"{repo}\" status" };
        }
    }

    private async Task<RepoResult> UpdateCoreAsync(string repo, CancellationToken ct)
    {
        var (state, statusRes) = await ReadStateAsync(repo, ct);
        if (state is null) return Make(RepoStatus.Error, Clean(statusRes.Message));

        var branch = state.Branch ?? "";
        RepoResult Done(RepoStatus s, string detail) => Make(s, detail, branch);

        if (state.Unmerged.Count > 0)
            return Done(RepoStatus.Conflict, "Ya tenía conflictos sin resolver:\n" + string.Join("\n", state.Unmerged));

        if ((await Git(repo, ct, "remote")).Text.Length == 0)
            return await WithWarnings(repo, Done(RepoStatus.Skipped, "No tiene remoto configurado."), ct);
        if (state.Branch is null)
            return await WithWarnings(repo, Done(RepoStatus.Skipped, "HEAD suelto: no está en ninguna rama (o hay un rebase en curso)."), ct);
        if (state.Oid is null)
            return await WithWarnings(repo, Done(RepoStatus.Skipped, "Todavía no tiene ningún commit."), ct);
        if (!(await Git(repo, ct, "config", "--get", $"branch.{state.Branch}.merge")).Ok)
            return await WithWarnings(repo, Done(RepoStatus.Skipped, $"La rama '{state.Branch}' no sigue a ninguna rama remota."), ct);

        // Archivos que git marca como modificados sin cambios reales (finales de línea con core.autocrlf).
        var refreshed = await RefreshPhantomsAsync(repo, state, ct);
        var note = refreshed > 0 ? $"Refrescados {refreshed} archivo(s) marcados como modificados sin cambios reales." : "";

        var before = (await Git(repo, ct, "rev-parse", "HEAD")).Text;
        var pull = await Git(repo, ct, "pull", "--no-rebase", "--ff-only", "--no-autostash");

        if (pull.Ok)
        {
            var after = (await Git(repo, ct, "rev-parse", "HEAD")).Text;
            if (after == before) return await WithWarnings(repo, Done(RepoStatus.UpToDate, note), ct);
            var count = (await Git(repo, ct, "rev-list", "--count", $"{before}..{after}")).Text;
            var updated = Done(RepoStatus.Updated, $"{count} commit(s) nuevos en '{branch}'. {note}".Trim());
            updated.PulledAt = DateTime.Now;
            return await WithWarnings(repo, updated, ct);
        }

        // El pull ha fallado: ¿es porque las dos ramas han avanzado por separado?
        var counts = await Git(repo, ct, "rev-list", "--left-right", "--count", "HEAD...@{upstream}");
        if (counts.Ok)
        {
            var parts = counts.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var local) && int.TryParse(parts[1], out var remote) && local > 0 && remote > 0)
                return await DivergedAsync(repo, branch, local, remote, ct);
        }

        return await WithWarnings(repo, ClassifyPullError(branch, pull.Message), ct);
    }

    private async Task<RepoResult> DivergedAsync(string repo, string branch, int local, int remote, CancellationToken ct)
    {
        var summary = $"'{branch}' tiene {local} commit(s) locales y {remote} remotos.";

        // merge-tree simula la fusión sin tocar ningún archivo (git 2.38 o posterior).
        var test = await Git(repo, ct, "merge-tree", "--write-tree", "--name-only", "--no-messages", "HEAD", "@{upstream}");
        var unrelated = (await Git(repo, ct, "merge-base", "HEAD", "@{upstream}")).ExitCode == 1;
        if (unrelated) summary += " No comparten historia (probablemente se reescribió en el remoto).";

        if (test.ExitCode == 1)
        {
            var files = string.Join("\n", test.Lines.Skip(1));
            return Make(RepoStatus.Conflict, $"{summary} Al fusionar chocarían:\n{files}", branch);
        }

        var r = Make(RepoStatus.Diverged, summary, branch);
        if (test.ExitCode == 0 && !unrelated)
        {
            r.CanMerge = true;
            r.Detail += " Se pueden fusionar sin conflictos.";
        }
        return r;
    }

    private RepoResult ClassifyPullError(string branch, string message)
    {
        if (message.Contains("no such ref was fetched", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("couldn't find remote ref", StringComparison.OrdinalIgnoreCase))
        {
            var r = Make(RepoStatus.Error,
                "La rama remota ya no existe en el servidor (¿se renombró o se borró?). " +
                "Cambia de rama o asigna otra con: git branch --set-upstream-to=origin/<rama>", branch);
            r.SuggestedCommand = ""; // se rellena en Suggest
            r.Detail += "\n\n" + Clean(message);
            return r;
        }

        var result = Make(RepoStatus.Error, Clean(message), branch);
        result.HasLocalChanges = message.Contains("would be overwritten by merge", StringComparison.OrdinalIgnoreCase);
        return result;
    }

    // ── Avisos: cosas que no impiden el pull pero conviene saber ──────────────────

    private async Task<RepoResult> WithWarnings(string repo, RepoResult result, CancellationToken ct)
    {
        var (state, _) = await ReadStateAsync(repo, ct);
        if (state is null) return result;

        if (state.HasAheadBehind && state.Ahead > 0 && result.Status is not (RepoStatus.Diverged or RepoStatus.Conflict))
            result.Warnings.Add($"{state.Ahead} commit(s) sin subir");
        if (state.Dirty >= _settings.DirtyWarningThreshold)
            result.Warnings.Add($"{state.Dirty} archivos con cambios sin guardar");
        return result;
    }

    // ── Estado del repositorio ───────────────────────────────────────────────────

    private async Task<(RepoState? State, GitResult Result)> ReadStateAsync(string repo, CancellationToken ct)
    {
        var res = await Git(repo, ct, "status", "--porcelain=v2", "--branch", "--untracked-files=normal");
        if (!res.Ok) return (null, res);

        var s = new RepoState();
        foreach (var line in res.Lines)
        {
            if (line.StartsWith("# branch.head ")) { var h = line[14..]; s.Branch = h == "(detached)" ? null : h; }
            else if (line.StartsWith("# branch.oid ")) { var o = line[13..]; s.Oid = o == "(initial)" ? null : o; }
            else if (line.StartsWith("# branch.upstream ")) s.Upstream = line[18..];
            else if (line.StartsWith("# branch.ab "))
            {
                var m = Regex.Match(line, @"\+(\d+) -(\d+)");
                if (m.Success) { s.HasAheadBehind = true; s.Ahead = int.Parse(m.Groups[1].Value); s.Behind = int.Parse(m.Groups[2].Value); }
            }
            else if (line.StartsWith("1 "))
            {
                s.Dirty++;
                // 1 XY sub modoHEAD modoÍndice modoDisco hashHEAD hashÍndice ruta
                var f = line.Split(' ', 9);
                if (f.Length == 9 && f[1][1] == 'M' && f[2][0] == 'N' && f[4] == f[5] && !f[8].StartsWith('"'))
                    s.Phantoms.Add((f[8], f[7]));
            }
            else if (line.StartsWith("2 ") || line.StartsWith("? ")) s.Dirty++;
            else if (line.StartsWith("u "))
            {
                s.Dirty++;
                s.Unmerged.Add(line.Split(' ', 11)[^1]);
            }
        }
        return (s, res);
    }

    /// <summary>
    /// 'git add' de un archivo idéntico al del índice no prepara nada para commit:
    /// solo actualiza los datos que git guarda de él, y desaparece el falso "modificado".
    /// </summary>
    private async Task<int> RefreshPhantomsAsync(string repo, RepoState state, CancellationToken ct)
    {
        var count = 0;
        foreach (var (path, indexHash) in state.Phantoms)
        {
            var disk = await Git(repo, ct, "hash-object", $"--path={path}", "--", path);
            if (!disk.Ok || disk.Text != indexHash) continue;
            if ((await Git(repo, ct, "add", "--", $":(literal){path}")).Ok) count++;
        }
        return count;
    }

    // ── Acciones para resolver problemas (siempre las pide el usuario) ────────────

    /// <summary>Guarda los cambios locales en un stash, hace pull y los vuelve a aplicar.</summary>
    public async Task<ActionOutcome> StashAndPullAsync(string repo, CancellationToken ct = default)
    {
        var identity = await IdentityArgsAsync(repo, ct);
        var stash = await Git(repo, ct, [.. identity, "stash", "push", "--include-untracked", "--message", $"GitUpdater {DateTime.Now:yyyy-MM-dd HH:mm}"]);
        if (!stash.Ok) return new(false, "No se pudieron guardar los cambios locales:\n" + Clean(stash.Message));
        var stashed = !stash.Message.Contains("No local changes to save", StringComparison.OrdinalIgnoreCase);

        var pull = await Git(repo, ct, "pull", "--no-rebase", "--ff-only", "--no-autostash");
        if (!pull.Ok)
        {
            string restore = "";
            if (stashed)
            {
                var back = await Git(repo, ct, "stash", "pop");
                restore = back.Ok ? "\nTus cambios locales se han devuelto a su sitio."
                                  : "\nOjo: tus cambios siguen guardados en el stash (git stash list).";
            }
            return new(false, "El pull ha fallado:\n" + Clean(pull.Message) + restore);
        }

        if (!stashed) return new(true, "Pull hecho (no había nada que guardar).");

        var pop = await Git(repo, ct, "stash", "pop");
        return pop.Ok
            ? new(true, "Pull hecho y tus cambios locales vuelven a estar en su sitio.")
            : new(false, "Pull hecho, pero al devolver tus cambios hay conflictos. Siguen guardados en el stash (git stash list) y el repositorio puede tener marcas de conflicto:\n" + Clean(pop.Message));
    }

    /// <summary>Fusiona los commits remotos con los locales (solo si no hay conflictos).</summary>
    public async Task<ActionOutcome> MergeAsync(string repo, CancellationToken ct = default)
    {
        var identity = await IdentityArgsAsync(repo, ct);
        var pull = await Git(repo, ct, [.. identity, "pull", "--no-rebase", "--no-edit", "--no-autostash"]);
        if (pull.Ok) return new(true, "Fusión hecha.");

        await Git(repo, ct, "merge", "--abort"); // no dejar el repositorio a medias
        return new(false, "No se pudo fusionar; el repositorio se ha dejado como estaba:\n" + Clean(pull.Message));
    }

    // git necesita nombre y correo para crear un stash o un commit de fusión.
    private async Task<string[]> IdentityArgsAsync(string repo, CancellationToken ct)
    {
        var email = await Git(repo, ct, "config", "user.email");
        return email.Ok && email.Text.Length > 0
            ? Array.Empty<string>()
            : new[] { "-c", "user.name=GitUpdater", "-c", "user.email=gitupdater@localhost" };
    }

    // ── Utilidades ───────────────────────────────────────────────────────────────

    private static RepoResult Make(RepoStatus status, string detail, string branch = "") =>
        new() { Status = status, Detail = detail, Branch = branch };

    private static readonly Regex FetchNoise = new(
        @"^(From .+|\s+[0-9a-f]{7,}\.\.[0-9a-f]{7,}\s.+|\s*\* \[new (branch|tag)\].+|remote: .+)$", RegexOptions.Compiled);

    /// <summary>Quita de los mensajes de git las líneas de progreso del fetch, que no aportan.</summary>
    private static string Clean(string message)
    {
        var lines = message.Split('\n').Select(l => l.TrimEnd('\r'))
            .Where(l => l.Trim().Length > 0 && !FetchNoise.IsMatch(l));
        return string.Join("\n", lines).Trim();
    }

    private static string Suggest(RepoResult r)
    {
        var p = $"git -C \"{r.Path}\"";
        return r.Status switch
        {
            RepoStatus.Conflict when r.Detail.StartsWith("Ya tenía") => $"{p} status",
            RepoStatus.Conflict or RepoStatus.Diverged => $"{p} pull --no-rebase",
            RepoStatus.Error when r.HasLocalChanges => $"{p} stash push --include-untracked",
            RepoStatus.Error when r.Detail.StartsWith("La rama remota") => $"{p} branch -vv",
            RepoStatus.Error or RepoStatus.Skipped => $"{p} status -sb",
            _ => $"{p} pull",
        };
    }
}
