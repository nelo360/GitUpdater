using System.Text.RegularExpressions;

namespace GitUpdater.Core;

public sealed record ActionOutcome(bool Ok, string Message);

/// <summary>
/// Actualiza un repositorio de forma segura: solo avanza la rama cuando es un fast-forward.
/// Nunca crea commits de fusión, ni hace rebase, ni deja el repositorio a medias por su cuenta.
/// Las acciones que modifican algo más (push, stash, fusión…) solo se ejecutan cuando el usuario las pide.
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
        public List<string> Files = new();
        public List<string> Unmerged = new();
        public List<(string Path, string IndexHash)> Phantoms = new();
    }

    private Task<GitResult> Git(string repo, CancellationToken ct, params string[] args) => _git.RunAsync(repo, args, ct);

    // ── Actualizar y comprobar ───────────────────────────────────────────────────

    /// <summary>Hace pull (solo fast-forward).</summary>
    public Task<RepoResult> UpdateAsync(string repo, CancellationToken ct = default) => SafeAsync(repo, ct, UpdateCoreAsync, update: true);

    /// <summary>Consulta el servidor (fetch) y cuenta los commits por subir y por bajar, sin tocar la rama.</summary>
    public Task<RepoResult> CheckAsync(string repo, CancellationToken ct = default) => SafeAsync(repo, ct, CheckCoreAsync);

    private async Task<RepoResult> SafeAsync(string repo, CancellationToken ct, Func<string, CancellationToken, Task<RepoResult>> core, bool update = false)
    {
        try
        {
            var result = await core(repo, ct);
            result.Path = repo;
            result.PushedAt = await LastPushAsync(repo, ct);
            result.Remotes = await Remotes.StatesAsync(_git, _settings, repo, fetch: result.Status != RepoStatus.Error, ct);
            result.Servers = await Remotes.ServersAsync(_git, repo, ct);
            var create = update && _settings.DownloadNewBranches && result.Status != RepoStatus.Error;
            await NewBranchesAsync(repo, result, create, ct);
            await ReadLastAsync(repo, result, ct);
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

    /// <summary>Último commit y último tag, para las columnas opcionales de la lista.</summary>
    private async Task ReadLastAsync(string repo, RepoResult result, CancellationToken ct)
    {
        var log = await _git.RunAsync(repo, new[] { "log", "-1", "--format=%ct%x1f%s" }, ct, silent: true);
        if (log.Ok && log.Text.Split('\u001f') is { Length: 2 } f && long.TryParse(f[0], out var seconds))
        {
            result.LastCommitAt = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
            result.LastCommitSubject = f[1].Trim();
        }
        var tag = await _git.RunAsync(repo, new[] { "describe", "--tags", "--abbrev=0" }, ct, silent: true);
        if (tag.Ok) result.LastTag = tag.Text.Trim();
    }

    /// <summary>Las ramas que GitUpdater ha creado, anotadas en la configuración de cada repositorio.</summary>
    private const string CreatedKey = "gitupdater.branch";

    /// <summary>
    /// Avisa de las ramas que han aparecido en el servidor en los últimos 7 días y, con <paramref name="create"/>,
    /// crea la rama local (sin cambiar a ella) y mantiene al día las que creó antes.
    /// </summary>
    private async Task NewBranchesAsync(string repo, RepoResult result, bool create, CancellationToken ct)
    {
        // La primera anotación de una rama remota es «storing head» cuando llegó con un fetch o un pull.
        // Las que ya venían al clonar no tienen anotación, y las que subió uno mismo dicen «update by push».
        var log = await Git(repo, ct, "log", "--walk-reflogs", "--date=unix", "--format=%gd%x1f%gs", "--remotes");
        if (!log.Ok) return;

        var first = new Dictionary<string, (long At, string How)>(StringComparer.Ordinal);
        foreach (var line in log.Lines) // de la más reciente a la más antigua: se queda la última leída
        {
            var m = Regex.Match(line, @"^(?:refs/remotes/)?(.+)@\{(\d+)\}\u001f(.*)$");
            if (m.Success) first[m.Groups[1].Value] = (long.Parse(m.Groups[2].Value), m.Groups[3].Value);
        }

        var created = (await Git(repo, ct, "config", "--get-all", CreatedKey)).Lines.ToHashSet(StringComparer.Ordinal);
        var since = DateTimeOffset.UtcNow.AddDays(-7).ToUnixTimeSeconds();
        var added = first.Where(f => f.Value.At >= since && f.Value.How.EndsWith("storing head") && !f.Key.EndsWith("/HEAD"))
            .Select(f => f.Key).Order().ToList();
        if (added.Count == 0 && created.Count == 0) return;

        var local = (await Git(repo, ct, "for-each-ref", "--format=%(refname:short)", "refs/heads")).Lines.ToHashSet(StringComparer.Ordinal);
        var downloaded = new List<string>();
        var pending = new List<string>();
        foreach (var remote in added)
        {
            var fromOrigin = remote.StartsWith("origin/", StringComparison.Ordinal);
            var name = fromOrigin ? remote["origin/".Length..] : remote;
            if (local.Contains(name))
            {
                if (created.Contains(name)) downloaded.Add(name);
            }
            else if (!created.Contains(name)) // si la creó y ya no está, la borró el usuario: no se repite
            {
                if (create && fromOrigin && (await Git(repo, ct, "branch", "--track", name, $"refs/remotes/{remote}")).Ok)
                {
                    await Git(repo, ct, "config", "--add", CreatedKey, name);
                    downloaded.Add(name);
                }
                else pending.Add(name);
            }
        }

        // Solo avanzan si no hay nada que mezclar; git no toca la rama en la que se está.
        if (create)
            foreach (var name in created.Where(local.Contains))
                await Git(repo, ct, "fetch", "--no-prune", "--no-tags", "--no-write-fetch-head", ".", $"refs/remotes/origin/{name}:refs/heads/{name}");

        Note("Rama nueva descargada", "ramas nuevas descargadas", downloaded);
        Note("Rama nueva en el servidor", "ramas nuevas en el servidor", pending);

        void Note(string one, string many, List<string> names)
        {
            if (names.Count == 0) return;
            result.Warnings.Add((names.Count == 1 ? one : $"{names.Count} {many}") + ": " + string.Join(", ", names.Take(3)) + (names.Count > 3 ? "…" : ""));
        }
    }

    /// <summary>
    /// Cuándo se hizo el último push desde esta copia. Git lo anota en el reflog de las ramas remotas
    /// («update by push»), tanto si se subió desde aquí como desde un terminal o un editor.
    /// </summary>
    private async Task<DateTime?> LastPushAsync(string repo, CancellationToken ct)
    {
        var log = await Git(repo, ct, "log", "--walk-reflogs", "--date=unix", "--format=%gd%x1f%gs", "--remotes");
        if (!log.Ok) return null;

        long latest = 0;
        foreach (var line in log.Lines)
        {
            // «refs/remotes/origin/main@{1700000000}<US>update by push»
            var m = Regex.Match(line, @"@\{(\d+)\}\u001fupdate by push$");
            if (m.Success && long.TryParse(m.Groups[1].Value, out var seconds) && seconds > latest) latest = seconds;
        }
        return latest == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(latest).LocalDateTime;
    }

    /// <summary>Comprobaciones previas comunes. Si devuelve un resultado, no hay nada más que hacer.</summary>
    private async Task<(RepoResult? Early, RepoState? State)> PreflightAsync(string repo, CancellationToken ct)
    {
        var (state, statusRes) = await ReadStateAsync(repo, ct);
        if (state is null) return (Make(RepoStatus.Error, Clean(statusRes.Message)), null);

        var branch = state.Branch ?? "";
        if (state.Unmerged.Count > 0)
            return (Make(RepoStatus.Conflict, "Ya tenía conflictos sin resolver:\n" + string.Join("\n", state.Unmerged), branch), state);

        if ((await Git(repo, ct, "remote")).Text.Length == 0)
            return (await WithWarnings(repo, Make(RepoStatus.Skipped, "No tiene remoto configurado.", branch), ct), state);
        if (state.Branch is null)
            return (await WithWarnings(repo, Make(RepoStatus.Skipped, "HEAD suelto: no está en ninguna rama (o hay un rebase en curso).", branch), ct), state);
        if (state.Oid is null)
            return (await WithWarnings(repo, Make(RepoStatus.Skipped, "Todavía no tiene ningún commit.", branch), ct), state);
        if (!(await Git(repo, ct, "config", "--get", $"branch.{state.Branch}.merge")).Ok)
            return (await WithWarnings(repo, Make(RepoStatus.Skipped, $"La rama '{state.Branch}' no sigue a ninguna rama remota.", branch), ct), state);

        return (null, state);
    }

    private async Task<RepoResult> UpdateCoreAsync(string repo, CancellationToken ct)
    {
        var (early, state) = await PreflightAsync(repo, ct);
        if (early is not null) return early;
        var branch = state!.Branch!;

        // Archivos que git marca como modificados sin cambios reales (finales de línea con core.autocrlf).
        var refreshed = await RefreshPhantomsAsync(repo, state, ct);
        var note = refreshed > 0 ? $"Refrescados {refreshed} archivo(s) marcados como modificados sin cambios reales." : "";

        var before = (await Git(repo, ct, "rev-parse", "HEAD")).Text;
        var pull = await Git(repo, ct, "pull", "--no-rebase", "--ff-only", "--no-autostash");

        if (pull.Ok)
        {
            var after = (await Git(repo, ct, "rev-parse", "HEAD")).Text;
            if (after == before) return await WithWarnings(repo, Make(RepoStatus.UpToDate, note, branch), ct);

            var count = (await Git(repo, ct, "rev-list", "--count", $"{before}..{after}")).Text;
            var updated = Make(RepoStatus.Updated, $"{count} commit(s) nuevos en '{branch}'. {note}".Trim(), branch);
            updated.PulledAt = DateTime.Now;
            updated.NewCommits = (await Git(repo, ct, "log", "--format=%h %s (%an)", "-n", "50", $"{before}..{after}")).Lines.ToList();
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

        return await WithWarnings(repo, ClassifyError(branch, pull.Message), ct);
    }

    private async Task<RepoResult> CheckCoreAsync(string repo, CancellationToken ct)
    {
        var (early, state) = await PreflightAsync(repo, ct);
        if (early is not null) return early;
        var branch = state!.Branch!;

        // --prune quita las referencias a ramas remotas que ya no existen: así se detecta si la nuestra ha desaparecido.
        var fetch = await Git(repo, ct, "fetch", "--prune");
        if (!fetch.Ok) return await WithWarnings(repo, ClassifyError(branch, fetch.Message), ct);

        var (now, res) = await ReadStateAsync(repo, ct);
        if (now is null) return Make(RepoStatus.Error, Clean(res.Message), branch);

        if (now.Upstream is not null && !now.HasAheadBehind)
            return await WithWarnings(repo, ClassifyError(branch, "no such ref was fetched"), ct);

        if (now.Ahead > 0 && now.Behind > 0) return await DivergedAsync(repo, branch, now.Ahead, now.Behind, ct);
        if (now.Behind > 0)
            return await WithWarnings(repo, Make(RepoStatus.Behind, $"{now.Behind} commit(s) por bajar en '{branch}'.", branch), ct);
        return await WithWarnings(repo, Make(RepoStatus.UpToDate, "", branch), ct);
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
            return Make(RepoStatus.Conflict, $"{summary} Al fusionar chocarían:\n{files}", branch, local, remote);
        }

        var r = Make(RepoStatus.Diverged, summary, branch, local, remote);
        if (test.ExitCode == 0 && !unrelated)
        {
            r.CanMerge = true;
            r.Detail += " Se pueden fusionar sin conflictos.";
        }
        return r;
    }

    private RepoResult ClassifyError(string branch, string message)
    {
        if (GitErrors.IsRemoteBranchGone(message))
        {
            var r = Make(RepoStatus.Error,
                "La rama remota ya no existe en el servidor (¿se renombró o se borró?). " +
                "Elige otra rama remota con el botón derecho → Resolver.", branch);
            r.RemoteBranchGone = true;
            r.Detail += "\n\n" + Clean(message);
            return r;
        }

        if (GitErrors.IsAuthFailure(message))
        {
            var r = Make(RepoStatus.Error,
                "No se pudo acceder al servidor: faltan las credenciales o han caducado. " +
                "Inicia sesión con el botón derecho → Resolver → Iniciar sesión.", branch);
            r.AuthFailed = true;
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

        if (state.HasAheadBehind && result.Status is not (RepoStatus.Diverged or RepoStatus.Conflict))
        {
            result.Ahead = state.Ahead;
            result.Behind = state.Behind;
            if (state.Ahead > 0) result.Warnings.Add($"{state.Ahead} commit(s) sin subir");
        }
        if (state.Dirty >= _settings.DirtyWarningThreshold)
            result.Warnings.Add($"{state.Dirty} archivos con cambios sin guardar");

        result.ChangedFiles = state.Files;
        if ((await Git(repo, ct, "remote")).Text.Length > 0)
        {
            var total = await Git(repo, ct, "rev-list", "--count", "--branches", "--not", "--remotes");
            if (total.Ok && total.Text != "0")
                result.OtherUnpushed = (await PendingCheck.BranchesAsync(_git, repo, ct))
                    // La rama actual ya sale como «sin subir» si sigue a una rama remota.
                    .Where(b => !(state.HasAheadBehind && b.Branch == state.Branch)).ToList();
        }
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
                s.Files.Add(line.Split(' ', 9)[^1]);
                // 1 XY sub modoHEAD modoÍndice modoDisco hashHEAD hashÍndice ruta
                var f = line.Split(' ', 9);
                if (f.Length == 9 && f[1][1] == 'M' && f[2][0] == 'N' && f[4] == f[5] && !f[8].StartsWith('"'))
                    s.Phantoms.Add((f[8], f[7]));
            }
            else if (line.StartsWith("2 ")) { s.Dirty++; s.Files.Add(line.Split(' ', 10)[^1].Split('\t')[0]); }
            else if (line.StartsWith("? ")) { s.Dirty++; s.Files.Add(line[2..]); }
            else if (line.StartsWith("u "))
            {
                s.Dirty++;
                s.Unmerged.Add(line.Split(' ', 11)[^1]);
                s.Files.Add(s.Unmerged[^1]);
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

    // ── Acciones que pide el usuario ─────────────────────────────────────────────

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

    /// <summary>Los commits que aún no están en el remoto (lo que subiría un push).</summary>
    public async Task<List<string>> UnpushedCommitsAsync(string repo, CancellationToken ct = default) =>
        (await Git(repo, ct, "log", "--format=%h %s (%an)", "-n", "50", "@{upstream}..HEAD")).Lines.ToList();

    /// <summary>
    /// Sube la rama actual a la rama remota que sigue. Es un push normal: nunca fuerza, así que el servidor
    /// lo rechaza si tiene commits que no tenemos.
    /// </summary>
    public async Task<ActionOutcome> PushAsync(string repo, CancellationToken ct = default)
    {
        var branch = (await Git(repo, ct, "symbolic-ref", "--quiet", "--short", "HEAD")).Text;
        if (branch.Length == 0) return new(false, "No está en ninguna rama (HEAD suelto).");
        var remote = (await Git(repo, ct, "config", "--get", $"branch.{branch}.remote")).Text;
        var merge = (await Git(repo, ct, "config", "--get", $"branch.{branch}.merge")).Text;
        if (remote.Length == 0 || merge.Length == 0)
            return new(false, $"La rama '{branch}' no sigue a ninguna rama remota, así que no sé dónde subirla.");

        return await PushOneAsync(repo, remote, merge, ct);
    }

    /// <summary>Sube la rama actual a cada remoto pedido; en los que no sigue, a la rama del mismo nombre.</summary>
    public async Task<ActionOutcome> PushToAsync(string repo, IReadOnlyList<string> remotes, CancellationToken ct = default)
    {
        var branch = (await Git(repo, ct, "symbolic-ref", "--quiet", "--short", "HEAD")).Text;
        if (branch.Length == 0) return new(false, "No está en ninguna rama (HEAD suelto).");
        if (remotes.Count == 0) return new(false, "No hay ningún remoto marcado.");
        var followed = (await Git(repo, ct, "config", "--get", $"branch.{branch}.remote")).Text;
        var merge = (await Git(repo, ct, "config", "--get", $"branch.{branch}.merge")).Text;

        var results = new List<ActionOutcome>();
        foreach (var remote in remotes)
        {
            var one = await PushOneAsync(repo, remote, remote == followed && merge.Length > 0 ? merge : $"refs/heads/{branch}", ct);
            results.Add(one.Ok ? one : new(false, $"{remote}: {one.Message}"));
        }
        return new(results.All(r => r.Ok), string.Join("\n", results.Select(r => r.Message)));
    }

    private async Task<ActionOutcome> PushOneAsync(string repo, string remote, string target, CancellationToken ct)
    {
        var push = await _git.RunSigningInAsync(repo, remote, new[] { "push", remote, $"HEAD:{target}" }, ct);
        if (push.Ok) return new(true, $"Subido a {remote}/{target.Replace("refs/heads/", "")}.");

        var msg = push.Message;
        if (GitErrors.IsAuthFailure(msg))
            return new(false, "No se pudo acceder al servidor: faltan las credenciales o han caducado (botón derecho → Más → Iniciar sesión).\n" + Clean(msg));
        if (GitErrors.IsPushRejectedNonFastForward(msg))
            return new(false, "El servidor tiene commits que no tienes. Actualiza primero (pull) y vuelve a intentarlo.\n" + Clean(msg));
        if (GitErrors.IsPushRejectedByServer(msg))
            return new(false, "El servidor ha rechazado el push (rama protegida o regla del servidor):\n" + Clean(msg));
        return new(false, Clean(msg));
    }

    /// <summary>Quita las referencias a ramas remotas que ya no existen y devuelve las que sí hay.</summary>
    public async Task<(ActionOutcome Outcome, List<string> Branches)> PruneAndListRemoteBranchesAsync(string repo, CancellationToken ct = default)
    {
        var remote = await RemoteNameAsync(repo, ct);
        var prune = await Git(repo, ct, "fetch", "--prune", remote);
        if (!prune.Ok) return (new(false, Clean(prune.Message)), new());

        var refs = await Git(repo, ct, "for-each-ref", "--format=%(refname:short)", $"refs/remotes/{remote}");
        var branches = refs.Lines.Where(l => l.Contains('/') && !l.EndsWith("/HEAD")).ToList();
        return (new(true, ""), branches);
    }

    /// <summary>Hace que la rama actual siga a otra rama remota (por ejemplo «origin/main»).</summary>
    public async Task<ActionOutcome> SetUpstreamAsync(string repo, string remoteBranch, CancellationToken ct = default)
    {
        var r = await Git(repo, ct, "branch", $"--set-upstream-to={remoteBranch}");
        return new(r.Ok, r.Ok ? $"Ahora sigue a {remoteBranch}." : Clean(r.Message));
    }

    /// <summary>Deja la rama actual sin rama remota asociada.</summary>
    public async Task<ActionOutcome> UnsetUpstreamAsync(string repo, CancellationToken ct = default)
    {
        var r = await Git(repo, ct, "branch", "--unset-upstream");
        return new(r.Ok, r.Ok ? "La rama ya no sigue a ninguna rama remota." : Clean(r.Message));
    }

    /// <summary>La página web del repositorio (GitHub, GitLab…), o null si el remoto no es un servidor web.</summary>
    public async Task<string?> WebUrlAsync(string repo, CancellationToken ct = default)
    {
        var remote = await RemoteNameAsync(repo, ct);
        var url = await Git(repo, ct, "remote", "get-url", remote);
        return url.Ok ? RemoteUrl.ToWebUrl(url.Text) : null;
    }

    /// <summary>
    /// Comprueba el acceso al servidor permitiendo que git y el gestor de credenciales abran su ventana
    /// de inicio de sesión. Si se completa, las credenciales quedan guardadas para las ejecuciones automáticas.
    /// </summary>
    public async Task<ActionOutcome> LoginAsync(string repo, CancellationToken ct = default)
    {
        var remote = await RemoteNameAsync(repo, ct);
        var r = await _git.RunAsync(repo, new[] { "ls-remote", "--heads", remote }, ct, TimeSpan.FromMinutes(3), interactive: true);
        if (!r.Ok) return new(false, "No se pudo acceder:\n" + Clean(r.Message));

        // En un repositorio público la consulta funciona sin identificarse: solo una subida de prueba pide las credenciales.
        var head = await Git(repo, ct, "symbolic-ref", "--quiet", "HEAD");
        if (!head.Ok || !(await Git(repo, ct, "rev-parse", "--verify", "--quiet", "HEAD")).Ok)
            return new(true, $"Se puede leer '{remote}'. No se ha probado a subir: no hay ninguna rama con commits.");
        var merge = (await Git(repo, ct, "config", "--get", $"branch.{head.Text.Replace("refs/heads/", "")}.merge")).Text;

        var test = await _git.RunSigningInAsync(repo, remote,
            new[] { "push", "--dry-run", "--no-verify", remote, $"HEAD:{(merge.Length > 0 ? merge : head.Text)}" }, ct);
        // Que el servidor vaya por delante no es un problema de acceso: para saberlo ya ha habido que identificarse.
        return test.Ok || GitErrors.IsPushRejectedNonFastForward(test.Message)
            ? new(true, $"Acceso correcto a '{remote}' para leer y subir. Las credenciales quedan guardadas por git.")
            : new(false, $"Se puede leer '{remote}', pero no subir:\n" + Clean(test.Message));
    }

    private async Task<string> RemoteNameAsync(string repo, CancellationToken ct)
    {
        var branch = (await Git(repo, ct, "symbolic-ref", "--quiet", "--short", "HEAD")).Text;
        if (branch.Length > 0)
        {
            var configured = (await Git(repo, ct, "config", "--get", $"branch.{branch}.remote")).Text;
            if (configured.Length > 0 && configured != ".") return configured;
        }
        return (await Git(repo, ct, "remote")).Lines.FirstOrDefault() ?? "origin";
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

    private static RepoResult Make(RepoStatus status, string detail, string branch = "", int ahead = 0, int behind = 0) =>
        new() { Status = status, Detail = detail, Branch = branch, Ahead = ahead, Behind = behind };

    private static readonly Regex FetchNoise = new(
        @"^(From .+|\s+[0-9a-f]{7,}\.\.[0-9a-f]{7,}\s.+|\s*\* \[new (branch|tag)\].+|\s*- \[deleted\].+|remote: .+)$", RegexOptions.Compiled);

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
            RepoStatus.Error when r.RemoteBranchGone => $"{p} branch -vv",
            RepoStatus.Error when r.AuthFailed => $"{p} ls-remote",
            RepoStatus.Error or RepoStatus.Skipped => $"{p} status -sb",
            RepoStatus.Behind => $"{p} pull",
            _ => r.Ahead > 0 ? $"{p} push" : $"{p} pull",
        };
    }
}
