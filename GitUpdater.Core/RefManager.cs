using System.Globalization;

namespace GitUpdater.Core;

/// <summary>Una rama o un tag. En las ramas remotas, <see cref="Remote"/> es el nombre del remoto y Name va sin él.</summary>
public sealed record GitRef(string Name, string? Remote, string Hash, string Upstream, bool Current, DateTime? Date, string Subject)
{
    /// <summary>Como se le nombra a git: «main» u «origin/main».</summary>
    public string Full => Remote is null ? Name : $"{Remote}/{Name}";
}

/// <param name="NotMerged">No se borró porque tiene commits que no están en ningún otro sitio: hace falta forzarlo.</param>
public sealed record RefOutcome(bool Ok, string Message, bool NotMerged = false);

/// <summary>Lo que se va a revertir, ya ordenado; o por qué no se puede.</summary>
public sealed record RevertPreview(string? Problem, string Branch, List<CommitInfo> Commits);

/// <summary>Qué pasaría al fusionar otra rama en la actual.</summary>
public sealed record MergePreview(string Current, int Commits, bool FastForward, IReadOnlyList<string> Conflicts, string? Problem = null);

/// <summary>Crear, copiar y borrar ramas y tags. Nunca fuerza un push; el borrado forzado solo si se pide.</summary>
public sealed class RefManager
{
    private const string Format = "--format=%(refname)%1f%(objectname:short)%1f%(upstream:short)%1f%(HEAD)%1f%(creatordate:unix)%1f%(contents:subject)";

    private readonly GitRunner _git;
    public string Repo { get; }
    public DiffReader Diffs => new(_git, Repo);
    public GitRunner Runner => _git;

    public RefManager(GitRunner git, string repo)
    {
        _git = git;
        Repo = repo;
    }

    private Task<GitResult> Git(CancellationToken ct, params string[] args) =>
        _git.RunAsync(Repo, args, ct, interactive: true); // lo pide el usuario: git puede pedir que inicie sesión

    public async Task<List<string>> RemotesAsync(CancellationToken ct = default) => (await Git(ct, "remote")).Lines.ToList();

    /// <summary>Trae las ramas y los tags del servidor (sin tocar las ramas locales).</summary>
    public async Task<RefOutcome> FetchAsync(CancellationToken ct = default) =>
        Done(await Git(ct, "fetch", "--all", "--prune"), "Consultado el servidor.", "No se pudo consultar el servidor");

    public async Task<List<GitRef>> BranchesAsync(CancellationToken ct = default)
    {
        var remotes = await RemotesAsync(ct);
        var list = new List<GitRef>();
        foreach (var f in await ReadAsync(ct, "refs/heads", "refs/remotes"))
        {
            if (f[0].StartsWith("refs/heads/")) list.Add(Make(f, f[0]["refs/heads/".Length..], null));
            else
            {
                var path = f[0]["refs/remotes/".Length..];
                var remote = remotes.Where(r => path.StartsWith(r + "/")).MaxBy(r => r.Length);
                if (remote is not null && path[(remote.Length + 1)..] is var name && name != "HEAD") list.Add(Make(f, name, remote));
            }
        }
        return list;
    }

    /// <summary>Las ramas juntando cada local con la suya de los remotos; primero las que están en el equipo.</summary>
    public async Task<List<BranchRow>> BranchRowsAsync(CancellationToken ct = default)
    {
        var all = await BranchesAsync(ct);
        var remotes = await RemotesAsync(ct);
        var first = remotes.Contains("origin") ? "origin" : remotes.FirstOrDefault();
        var remoteRefs = all.Where(b => b.Remote is not null).OrderBy(b => b.Remote != first).ThenBy(b => b.Remote, StringComparer.Ordinal).ToList();
        var locals = all.Where(b => b.Remote is null).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<BranchRow>();
        foreach (var local in locals)
        {
            var mine = new List<BranchRemote>();
            foreach (var r in remoteRefs.Where(r => r.Name == local.Name || r.Full == local.Upstream))
            {
                var count = await Git(ct, "rev-list", "--left-right", "--count", $"refs/heads/{local.Name}...refs/remotes/{r.Full}", "--");
                var parts = count.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (!count.Ok || parts.Length != 2) continue;
                mine.Add(new(r, int.Parse(parts[0]), int.Parse(parts[1])));
                taken.Add(r.Full);
            }
            rows.Add(new(local.Name, local, mine));
        }
        rows.AddRange(remoteRefs.Where(r => !taken.Contains(r.Full)).GroupBy(r => r.Name)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new BranchRow(g.Key, null, g.Select(r => new BranchRemote(r, 0, 0)).ToList())));
        return rows;
    }

    /// <summary>Cuándo se consultó el servidor por última vez, o null si nunca.</summary>
    public async Task<DateTime?> LastFetchAsync(CancellationToken ct = default)
    {
        var path = await Git(ct, "rev-parse", "--git-path", "FETCH_HEAD");
        if (!path.Ok) return null;
        var file = Path.Combine(Repo, path.Text);
        return File.Exists(file) ? File.GetLastWriteTime(file) : null;
    }

    /// <summary>Los tags locales, del más reciente al más antiguo.</summary>
    public async Task<List<GitRef>> TagsAsync(CancellationToken ct = default) =>
        (await ReadAsync(ct, "refs/tags")).Select(f => Make(f, f[0]["refs/tags/".Length..], null)).OrderByDescending(t => t.Date).ToList();

    /// <summary>Los tags que hay en el servidor, o null si no se puede consultar.</summary>
    public async Task<HashSet<string>?> RemoteTagsAsync(string remote, CancellationToken ct = default)
    {
        var res = await Git(ct, "ls-remote", "--tags", "--refs", remote);
        if (!res.Ok) return null;
        return res.Lines.Select(l => l.Split('\t')).Where(p => p.Length == 2 && p[1].StartsWith("refs/tags/"))
            .Select(p => p[1]["refs/tags/".Length..]).ToHashSet(StringComparer.Ordinal);
    }

    private async Task<List<string[]>> ReadAsync(CancellationToken ct, params string[] prefixes)
    {
        var res = await Git(ct, new[] { "for-each-ref", Format }.Concat(prefixes).ToArray());
        if (!res.Ok) throw new InvalidOperationException("No se pudieron leer las ramas y los tags:\n" + res.Message);
        return res.Lines.Select(l => l.Split('\u001f', 6)).Where(f => f.Length == 6).ToList();
    }

    private static GitRef Make(string[] f, string name, string? remote) => new(name, remote, f[1], f[2], f[3] == "*",
        long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? DateTimeOffset.FromUnixTimeSeconds(s).LocalDateTime : null, f[5]);

    // ── Ramas ────────────────────────────────────────────────────────────────────

    /// <summary>Crea una rama a partir de otra rama, un tag o un commit.</summary>
    public async Task<RefOutcome> CreateBranchAsync(string name, string from, bool switchTo, CancellationToken ct = default)
    {
        name = name.Trim();
        from = from.Trim();
        if (await InvalidAsync("refs/heads/", name, from, ct) is { } why) return why;

        // Si se copia «origin/x» como «x», la rama local queda enlazada con la remota; si no, sin enlazar.
        var remotes = await RemotesAsync(ct);
        var track = remotes.Any(r => from == $"{r}/{name}");
        var res = await Git(ct, "branch", track ? "--track" : "--no-track", name, from);
        if (!res.Ok) return new(false, "No se pudo crear la rama:\n" + res.Message);
        if (!switchTo) return new(true, $"Creada la rama '{name}' a partir de '{from}'.");

        var sw = await SwitchAsync(name, ct);
        return sw.Ok ? new(true, $"Creada la rama '{name}' a partir de '{from}' y ya estás en ella.")
                     : new(false, $"La rama '{name}' se ha creado, pero no se pudo cambiar a ella:\n" + sw.Message);
    }

    public async Task<RefOutcome> SwitchAsync(string name, CancellationToken ct = default) =>
        Done(await Git(ct, "switch", "--no-guess", name), $"Ahora estás en la rama '{name}'.", "No se pudo cambiar de rama");

    public async Task<RefOutcome> PushBranchAsync(string name, string remote, CancellationToken ct = default) =>
        Done(await Git(ct, "push", "-u", remote, $"refs/heads/{name}:refs/heads/{name}"), $"Rama '{name}' subida a {remote}.", "No se pudo subir la rama");

    public async Task<RefOutcome> DeleteBranchAsync(string name, bool force, CancellationToken ct = default)
    {
        var res = await Git(ct, "branch", force ? "-D" : "-d", "--", name);
        if (res.Ok) return new(true, $"Borrada la rama '{name}'.\n{res.Message}"); // el mensaje de git trae el hash, para recuperarla
        if (!force && res.Message.Contains("not fully merged"))
            return new(false, $"La rama '{name}' tiene commits que no están fusionados.", NotMerged: true);
        return new(false, "No se pudo borrar la rama:\n" + res.Message);
    }

    /// <summary>
    /// Ramas locales cuyos commits ya están todos en la actual y que, por tanto, sobran.
    /// Nunca incluye la actual ni las principales.
    /// </summary>
    public async Task<List<GitRef>> MergedBranchesAsync(CancellationToken ct = default)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "main", "master", "develop" };
        var head = await Git(ct, "symbolic-ref", "--quiet", "--short", "refs/remotes/origin/HEAD");
        if (head.Ok) keep.Add(head.Text[(head.Text.IndexOf('/') + 1)..]); // la principal del servidor, se llame como se llame
        return (await ReadAsync(ct, "--merged=HEAD", "refs/heads"))
            .Select(f => Make(f, f[0]["refs/heads/".Length..], null))
            .Where(b => !b.Current && !keep.Contains(b.Name)).ToList();
    }

    public async Task<RefOutcome> DeleteRemoteBranchAsync(string remote, string name, CancellationToken ct = default) =>
        Done(await Git(ct, "push", remote, "--delete", $"refs/heads/{name}"), $"Borrada la rama '{name}' de {remote}.", "No se pudo borrar la rama del servidor");

    // ── Fusionar ─────────────────────────────────────────────────────────────────

    /// <summary>Simula la fusión sin tocar ningún archivo.</summary>
    public async Task<MergePreview> PreviewMergeAsync(string source, CancellationToken ct = default)
    {
        var none = Array.Empty<string>();
        var current = (await Git(ct, "symbolic-ref", "--quiet", "--short", "HEAD")).Text;
        if (current.Length == 0) return new("", 0, false, none, "No estás en ninguna rama (HEAD suelto).");
        if ((await Git(ct, "diff", "--name-only", "--diff-filter=U")).Text.Length > 0)
            return new(current, 0, false, none, "Hay conflictos sin resolver: resuélvelos antes de fusionar.");

        var count = await Git(ct, "rev-list", "--count", $"HEAD..{source}", "--");
        if (!count.Ok || !int.TryParse(count.Text, out var commits)) return new(current, 0, false, none, "No se pudo comparar:\n" + count.Message);
        if (commits == 0) return new(current, 0, false, none);
        if ((await Git(ct, "merge-base", "--is-ancestor", "HEAD", source)).Ok) return new(current, commits, true, none);

        var test = await Git(ct, "merge-tree", "--write-tree", "--name-only", "--no-messages", "HEAD", source);
        if (test.ExitCode == 0) return new(current, commits, false, none);
        if (test.ExitCode == 1) return new(current, commits, false, test.Lines.Skip(1).ToList());
        return new(current, commits, false, none, "No se pueden fusionar:\n" + test.Message);
    }

    /// <summary>Fusiona <paramref name="source"/> en la rama actual. Si algo falla, lo deja todo como estaba.</summary>
    public async Task<RefOutcome> MergeAsync(string source, CancellationToken ct = default)
    {
        var preview = await PreviewMergeAsync(source, ct);
        if (preview.Problem is not null) return new(false, preview.Problem);
        if (preview.Commits == 0) return new(true, $"'{preview.Current}' ya tiene todo lo de '{source}'.");
        if (preview.Conflicts.Count > 0) return new(false, "No se ha fusionado: chocarían estos archivos:\n" + string.Join("\n", preview.Conflicts));

        var res = await Git(ct, "merge", "--no-edit", source);
        if (res.Ok) return new(true, $"Fusionada '{source}' en '{preview.Current}' ({preview.Commits} commit(s)).");
        if ((await Git(ct, "rev-parse", "--verify", "--quiet", "MERGE_HEAD")).Ok) await Git(ct, "merge", "--abort");
        return new(false, "No se pudo fusionar (no se ha cambiado nada):\n" + res.Message);
    }

    // ── Comparar y traer commits sueltos ─────────────────────────────────────────

    /// <summary>Los commits que están en <paramref name="has"/> y no en <paramref name="lacks"/>.</summary>
    public async Task<List<CommitInfo>> OnlyInAsync(string has, string lacks, CancellationToken ct = default) =>
        await new RepoBrowser.LogReader(_git, Repo).ReadAsync($"{lacks}..{has}", ct);

    /// <summary>Copia un commit de otra rama sobre la actual. Si no se puede sin conflictos, no cambia nada.</summary>
    public async Task<RefOutcome> CherryPickAsync(string hash, CancellationToken ct = default)
    {
        if ((await Git(ct, "rev-parse", "--verify", "--quiet", hash + "^2")).Ok)
            return new(false, "Es un commit de fusión: no se puede traer suelto.");
        var res = await Git(ct, "cherry-pick", hash);
        if (res.Ok) return new(true, "Commit copiado a la rama actual.");
        if ((await Git(ct, "rev-parse", "--verify", "--quiet", "CHERRY_PICK_HEAD")).Ok) await Git(ct, "cherry-pick", "--abort");
        return new(false, "No se pudo traer el commit (no se ha cambiado nada). Puede que chocara con lo que ya tienes o que ya esté.\n" + res.Message);
    }

    // ── Revertir commits ─────────────────────────────────────────────────────────

    /// <summary>
    /// Comprueba que los commits se puedan anular en la rama actual y los ordena del más nuevo al más antiguo,
    /// que es como menos chocan. No cambia nada.
    /// </summary>
    public async Task<RevertPreview> PreviewRevertAsync(IReadOnlyList<string> hashes, CancellationToken ct = default)
    {
        static RevertPreview No(string why) => new(why, "", new());
        if (hashes.Count == 0) return No("No hay ningún commit seleccionado.");
        var branch = await Git(ct, "symbolic-ref", "--quiet", "--short", "HEAD");
        if (!branch.Ok) return No("No estás en ninguna rama (HEAD suelto). Cambia a una rama antes de revertir.");
        if ((await Git(ct, "--no-optional-locks", "status", "--porcelain", "--untracked-files=no")).Text.Length > 0)
            return No("Hay cambios sin commit (o una fusión a medias). Haz commit o guárdalos antes de revertir.");

        var order = (await Git(ct, "rev-list", "--topo-order", "HEAD")).Lines.ToList();
        var chosen = new List<(int Index, CommitInfo Commit)>();
        foreach (var hash in hashes.Distinct())
        {
            var log = await Git(ct, "log", "-1", "--format=%H%x1f%h%x1f%an%x1f%aI%x1f%P%x1f%s", hash, "--");
            var f = log.Text.Split('\u001f');
            if (!log.Ok || f.Length < 6) return No($"No se encuentra el commit {hash}.");
            var index = order.IndexOf(f[0]);
            if (index < 0)
                return No($"El commit {f[1]} «{f[5]}» no está en tu rama '{branch.Text}'. Si es del servidor, actualiza antes el repositorio.");
            if (f[4].Contains(' ')) return No($"El commit {f[1]} «{f[5]}» es una fusión: no se puede revertir desde aquí.");
            chosen.Add((index, new CommitInfo(f[0], f[1], f[2], DateTimeOffset.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture), false, f[5])));
        }
        return new(null, branch.Text, chosen.OrderBy(x => x.Index).Select(x => x.Commit).ToList());
    }

    /// <summary>
    /// Crea commits nuevos que anulan los indicados: uno por cada uno o, con <paramref name="single"/>, uno con todo.
    /// Si alguno choca, se deshace la operación entera. No sube nada.
    /// </summary>
    public async Task<RefOutcome> RevertAsync(IReadOnlyList<string> hashes, bool single, CancellationToken ct = default)
    {
        var preview = await PreviewRevertAsync(hashes, ct);
        if (preview.Problem is not null) return new(false, preview.Problem);
        var commits = preview.Commits;
        single &= commits.Count > 1;
        var start = (await Git(ct, "rev-parse", "HEAD")).Text;

        // De uno en uno, para poder decir cuál ha chocado.
        foreach (var c in commits)
        {
            var res = single ? await Git(ct, "revert", "--no-commit", c.Hash) : await Git(ct, "revert", "--no-edit", c.Hash);
            if (res.Ok) continue;
            var clashes = (await Git(ct, "diff", "--name-only", "--diff-filter=U")).Lines.ToList();
            return await UndoRevertAsync(start, $"No se ha revertido nada. Ha fallado {c.ShortHash} «{c.Subject}»" +
                (clashes.Count > 0 ? ", porque chocan estos archivos con cambios posteriores:\n" + string.Join("\n", clashes)
                    : ". Puede que ya estuviera anulado.\n" + res.Message), ct);
        }

        if (single)
        {
            var message = $"Revertir {commits.Count} commits\n\n" + string.Join("\n", commits.Select(c => $"- {c.ShortHash} {c.Subject}"));
            var res = await Git(ct, "commit", "-m", message);
            if (!res.Ok) return await UndoRevertAsync(start, "No se ha revertido nada: no se pudo crear el commit (puede que entre todos no cambien nada).\n" + res.Message, ct);
            await Git(ct, "revert", "--quit");
        }
        return new(true, commits.Count == 1 ? $"Revertido {commits[0].ShortHash} «{commits[0].Subject}» con un commit nuevo. Falta subirlo."
            : $"Revertidos {commits.Count} commits en '{preview.Branch}' con {(single ? "un commit nuevo" : "un commit por cada uno")}. Falta subirlo.");
    }

    /// <summary>Deja la rama y los archivos como antes de empezar. Antes se ha comprobado que no había cambios.</summary>
    private async Task<RefOutcome> UndoRevertAsync(string start, string why, CancellationToken ct)
    {
        await Git(ct, "revert", "--abort");
        await Git(ct, "reset", "--merge", start);
        return new(false, why);
    }

    // ── Tags ─────────────────────────────────────────────────────────────────────

    /// <summary>Crea un tag (anotado si lleva mensaje) y, si se indica un remoto, lo sube.</summary>
    public async Task<RefOutcome> CreateTagAsync(string name, string from, string message, string? pushTo, CancellationToken ct = default)
    {
        name = name.Trim();
        from = from.Trim();
        message = message.Trim();
        if (await InvalidAsync("refs/tags/", name, from, ct) is { } why) return why;

        // «^{commit}»: al copiar un tag anotado, el nuevo apunta al commit y no al otro tag.
        var target = from + "^{commit}";
        var res = message.Length > 0
            ? await Git(ct, "tag", "-a", "-m", message, name, target)
            : await Git(ct, "tag", "--no-sign", name, target);
        if (!res.Ok) return new(false, "No se pudo crear el tag:\n" + res.Message);
        if (pushTo is null) return new(true, $"Creado el tag '{name}' en '{from}'.");

        var push = await PushTagAsync(name, pushTo, ct);
        return push.Ok ? new(true, $"Creado el tag '{name}' y subido a {pushTo}.") : new(false, $"El tag '{name}' se ha creado, pero:\n" + push.Message);
    }

    public async Task<RefOutcome> PushTagAsync(string name, string remote, CancellationToken ct = default) =>
        Done(await Git(ct, "push", remote, $"refs/tags/{name}"), $"Tag '{name}' subido a {remote}.", "No se pudo subir el tag");

    public async Task<RefOutcome> DeleteTagAsync(string name, CancellationToken ct = default)
    {
        var res = await Git(ct, "tag", "-d", "--", name);
        return res.Ok ? new(true, $"Borrado el tag '{name}'.\n{res.Message}") : new(false, "No se pudo borrar el tag:\n" + res.Message);
    }

    public async Task<RefOutcome> DeleteRemoteTagAsync(string remote, string name, CancellationToken ct = default) =>
        Done(await Git(ct, "push", remote, "--delete", $"refs/tags/{name}"), $"Borrado el tag '{name}' de {remote}.", "No se pudo borrar el tag del servidor");

    // ── Comunes ──────────────────────────────────────────────────────────────────

    private async Task<RefOutcome?> InvalidAsync(string prefix, string name, string from, CancellationToken ct)
    {
        if (name.Length == 0 || name.StartsWith('-') || !(await Git(ct, "check-ref-format", prefix + name)).Ok)
            return new(false, $"«{name}» no es un nombre válido (sin espacios ni «..», y no puede empezar por «-»).");
        if (from.Length == 0 || from.StartsWith('-') || !(await Git(ct, "rev-parse", "--verify", "--quiet", from + "^{commit}")).Ok)
            return new(false, $"No se encuentra «{from}» (tiene que ser una rama, un tag o un commit).");
        return null;
    }

    private static RefOutcome Done(GitResult r, string ok, string fail) =>
        r.Ok ? new(true, ok) : new(false, fail + (GitErrors.IsAuthFailure(r.Message) ? " (faltan credenciales)" : "") + ":\n" + r.Message);
}
