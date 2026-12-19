using System.Text.RegularExpressions;

namespace GitUpdater.Core;

/// <summary>Crear repositorios locales, hacer commits y asignar el repositorio remoto.</summary>
public sealed class RepoSetup
{
    private readonly GitRunner _git;

    public RepoSetup(GitRunner git) => _git = git;

    private Task<GitResult> Git(string repo, CancellationToken ct, params string[] args) => _git.RunAsync(repo, args, ct);

    private static string Clean(string message) => message.Replace("\r", "").Trim();

    // ── Crear e inicializar ──────────────────────────────────────────────────────

    /// <summary>
    /// Crea la carpeta si hace falta y la inicializa como repositorio. Opcionalmente añade un README (si no hay uno)
    /// y hace un primer commit con todo lo que haya en la carpeta.
    /// </summary>
    public async Task<ActionOutcome> InitAsync(string folder, string branch, bool firstCommit, string message, bool addReadme, CancellationToken ct = default)
    {
        folder = folder.Trim();
        branch = branch.Trim();
        if (folder.Length == 0 || !Path.IsPathFullyQualified(folder)) return new(false, "Indica la ruta completa de la carpeta.");
        if (branch.Length == 0) branch = "main";
        if (!await ValidBranchNameAsync(branch, ct)) return new(false, $"'{branch}' no es un nombre de rama válido.");
        if (firstCommit && message.Trim().Length == 0) return new(false, "Escribe el mensaje del primer commit.");
        if (Directory.Exists(Path.Combine(folder, ".git")) || File.Exists(Path.Combine(folder, ".git")))
            return new(false, "Esa carpeta ya es un repositorio git.");
        if (File.Exists(folder)) return new(false, "Esa ruta es un archivo, no una carpeta.");

        var created = !Directory.Exists(folder);
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) { return new(false, "No se pudo crear la carpeta: " + ex.Message); }

        var init = await Git(folder, ct, "init", "-b", branch);
        if (!init.Ok) return new(false, "No se pudo inicializar:\n" + Clean(init.Message));

        var text = $"Repositorio creado en '{folder}' (rama '{branch}').";
        if (addReadme)
        {
            var readme = Path.Combine(folder, "README.md");
            if (!File.Exists(readme)) File.WriteAllText(readme, $"# {Path.GetFileName(folder.TrimEnd('\\', '/'))}{Environment.NewLine}");
        }

        if (!firstCommit) return new(true, text + (created ? "" : " Los archivos que ya había quedan sin añadir."));

        var commit = await CommitAsync(folder, message, stageAll: true, ct);
        // Si el commit falla el repositorio ya está creado, pero se avisa como error para que no pase desapercibido.
        return commit.Ok ? new(true, text + "\n" + commit.Message) : new(false, text + "\nPero el primer commit no se hizo:\n" + commit.Message);
    }

    private async Task<bool> ValidBranchNameAsync(string name, CancellationToken ct) =>
        !name.StartsWith('-') && (await _git.RunGlobalAsync(new[] { "check-ref-format", "--branch", name }, ct)).Ok;

    /// <summary>Cambia la dirección de un remoto solo si antes se puede acceder a la nueva.</summary>
    public async Task<ActionOutcome> ChangeRemoteAsync(string repo, string remote, string url, CancellationToken ct = default)
    {
        // Con HTTPS se deja que se abra el inicio de sesión; SSH no puede preguntar nada.
        var test = await _git.RunAsync(repo, new[] { "ls-remote", "--heads", url }, ct, TimeSpan.FromMinutes(2),
            interactive: url.StartsWith("https:", StringComparison.OrdinalIgnoreCase));
        if (!test.Ok) return new(false, "Sin cambios, no se pudo acceder: " + Clean(test.Message));
        var set = await Git(repo, ct, "remote", "set-url", remote, url);
        return set.Ok ? new(true, "Cambiado") : new(false, "Sin cambios: " + Clean(set.Message));
    }

    /// <summary>El nombre de carpeta que git pondría al clonar esa dirección.</summary>
    public static string FolderNameFor(string url)
    {
        var name = url.Trim().TrimEnd('/', '\\');
        name = name[(name.LastIndexOfAny(new[] { '/', '\\', ':' }) + 1)..];
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        return name.Length > 0 ? name : "repositorio";
    }

    /// <summary>Clona un repositorio en una carpeta nueva (o vacía).</summary>
    public async Task<ActionOutcome> CloneAsync(string url, string folder, CancellationToken ct = default)
    {
        url = url.Trim();
        if (ValidateRemote("origin", url) is { } reason) return new(false, reason);
        if (!Path.IsPathFullyQualified(folder)) return new(false, "Indica la ruta completa de la carpeta.");
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            return new(false, $"'{folder}' ya existe y no está vacía.");

        var res = await _git.RunAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            new[] { "clone", "--", url, folder }, ct, timeout: TimeSpan.FromHours(1), interactive: true);
        return res.Ok
            ? new(true, $"Clonado en '{folder}'.")
            : new(false, (GitErrors.IsAuthFailure(res.Message) ? "No se pudo clonar: faltan credenciales.\n" : "No se pudo clonar:\n") + Clean(res.Message));
    }

    // ── Commits ──────────────────────────────────────────────────────────────────

    /// <summary>Los archivos con cambios sin guardar, en el formato corto de git (por ejemplo « M archivo.txt»).</summary>
    public async Task<List<string>> ChangesAsync(string repo, CancellationToken ct = default) =>
        (await Git(repo, ct, "status", "--short", "--untracked-files=all")).Lines.Take(500).ToList();

    /// <summary>Hace un commit. Con <paramref name="stageAll"/> añade antes todos los cambios y archivos nuevos.</summary>
    public async Task<ActionOutcome> CommitAsync(string repo, string message, bool stageAll, CancellationToken ct = default)
    {
        message = message.Trim();
        if (message.Length == 0) return new(false, "Escribe el mensaje del commit.");

        var name = await Git(repo, ct, "config", "user.name");
        var email = await Git(repo, ct, "config", "user.email");
        if (name.Text.Length == 0 || email.Text.Length == 0)
            return new(false, "git no sabe quién eres. Rellena tu nombre y correo en Ajustes > Cuenta de git y vuelve a intentarlo.");

        if (stageAll)
        {
            var add = await Git(repo, ct, "add", "-A");
            if (!add.Ok) return new(false, "No se pudieron añadir los archivos:\n" + Clean(add.Message));
        }

        // diff --cached --quiet: código 1 si hay algo preparado para el commit.
        var staged = await Git(repo, ct, "diff", "--cached", "--quiet");
        if (staged.ExitCode == 0) return new(false, "No hay nada que guardar: no hay cambios preparados.");

        var commit = await Git(repo, ct, "commit", "-q", "-m", message);
        if (!commit.Ok) return new(false, "No se pudo hacer el commit:\n" + Clean(commit.Message));

        var info = (await Git(repo, ct, "log", "-1", "--format=%h %s")).Text;
        var count = (await Git(repo, ct, "diff", "--shortstat", "HEAD~1", "HEAD")).Text;
        return new(true, $"Commit hecho: {info}" + (count.Length > 0 ? $"\n{count}" : ""));
    }

    /// <summary>
    /// El último commit, si se puede deshacer: que no esté subido, que no sea una fusión y que no sea el primero.
    /// Devuelve su hash y asunto, o el motivo por el que no.
    /// </summary>
    public async Task<(string Hash, string Subject, string? Problem)> UndoableCommitAsync(string repo, CancellationToken ct = default)
    {
        var head = await Git(repo, ct, "log", "-1", "--format=%H%x1f%s%x1f%P");
        var f = head.Text.Split('\u001f');
        if (!head.Ok || f.Length < 3) return ("", "", "Todavía no hay ningún commit.");
        var parents = f[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var problem = parents == 0 ? "Es el primer commit: no se puede deshacer."
            : parents > 1 ? "El último commit es una fusión: deshacerlo desde aquí no es seguro."
            : (await Git(repo, ct, "branch", "-r", "--contains", f[0])).Text.Length > 0 ? "El último commit ya está subido al servidor: deshacerlo obligaría a forzar el push."
            : null;
        return (f[0], f[1], problem);
    }

    /// <summary>Deshace el último commit conservando sus cambios, que quedan preparados para volver a guardarlos.</summary>
    public async Task<ActionOutcome> UndoCommitAsync(string repo, string hash, CancellationToken ct = default)
    {
        var last = await UndoableCommitAsync(repo, ct);
        if (last.Problem is not null) return new(false, last.Problem);
        if (last.Hash != hash) return new(false, "El último commit ha cambiado mientras tanto. Vuelve a intentarlo.");
        var res = await Git(repo, ct, "reset", "--soft", "HEAD~1");
        return res.Ok
            ? new(true, $"Deshecho el commit «{last.Subject}». Sus cambios siguen en los archivos, listos para un nuevo commit.")
            : new(false, "No se pudo deshacer:\n" + Clean(res.Message));
    }

    // ── Repositorio remoto ───────────────────────────────────────────────────────

    /// <summary>El remoto principal (nombre y dirección), o null si no tiene ninguno.</summary>
    public async Task<(string Name, string Url)?> GetRemoteAsync(string repo, CancellationToken ct = default)
    {
        var all = await Remotes.ListAsync(_git, repo, ct);
        return all.Count > 0 ? all[0] : null;
    }

    public async Task<ActionOutcome> RemoveRemoteAsync(string repo, string name, CancellationToken ct = default)
    {
        var r = await Git(repo, ct, "remote", "remove", name);
        return new(r.Ok, r.Ok ? $"Remoto '{name}' quitado. En el servidor no se ha borrado nada." : "No se pudo quitar:\n" + Clean(r.Message));
    }

    /// <summary>Comprueba el nombre y la dirección del remoto; devuelve el motivo si no valen, o null.</summary>
    public static string? ValidateRemote(string name, string url)
    {
        if (!Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9._-]*$")) return "El nombre del remoto solo puede llevar letras, números, punto, guion y guion bajo (por ejemplo «origin»).";
        if (url.Length == 0) return "Escribe la dirección del repositorio remoto.";
        if (url.StartsWith('-') || url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) return "La dirección no es válida (no puede llevar espacios ni empezar por «-»).";
        return null;
    }

    /// <summary>
    /// Asigna (o cambia) la dirección de un remoto. Después, si se pide, lo consulta y enlaza la rama actual con su
    /// homóloga remota si existe, y con <paramref name="pushFirst"/> sube la rama actual y la enlaza (push -u, nunca forzado).
    /// </summary>
    public async Task<ActionOutcome> SetRemoteAsync(string repo, string name, string url, bool fetch, bool pushFirst, CancellationToken ct = default)
    {
        name = name.Trim();
        url = url.Trim();
        if (ValidateRemote(name, url) is { } reason) return new(false, reason);

        var exists = (await Git(repo, ct, "remote")).Lines.Contains(name);
        var set = await Git(repo, ct, "remote", exists ? "set-url" : "add", name, url);
        if (!set.Ok) return new(false, "No se pudo asignar el remoto:\n" + Clean(set.Message));

        var lines = new List<string> { exists ? $"Remoto '{name}' cambiado a {url}." : $"Remoto '{name}' asignado: {url}." };
        var branch = (await Git(repo, ct, "symbolic-ref", "--quiet", "--short", "HEAD")).Text;
        var ok = true;
        // Un remoto secundario no se queda con la rama: solo se enlaza si no sigue a otro que exista.
        var followed = branch.Length == 0 ? "" : (await Git(repo, ct, "config", "--get", $"branch.{branch}.remote")).Text;
        var link = followed == name || !(await Git(repo, ct, "remote")).Lines.Contains(followed);

        if (fetch || pushFirst)
        {
            var f = await _git.RunSigningInAsync(repo, name, new[] { "fetch", "--prune", name }, ct);
            if (!f.Ok)
            {
                lines.Add((GitErrors.IsAuthFailure(f.Message)
                    ? "No se pudo acceder al servidor: faltan credenciales (botón derecho → Más → Iniciar sesión) o la dirección no es correcta."
                    : "No se pudo consultar el servidor:") + "\n" + Clean(f.Message));
                return new(false, string.Join("\n", lines));
            }

            if (link && branch.Length > 0 && (await Git(repo, ct, "rev-parse", "--verify", "--quiet", $"refs/remotes/{name}/{branch}")).Ok)
            {
                var up = await Git(repo, ct, "branch", $"--set-upstream-to={name}/{branch}");
                lines.Add(up.Ok ? $"La rama '{branch}' ahora sigue a {name}/{branch}." : Clean(up.Message));
            }
            else if (!link)
                lines.Add($"La rama '{branch}' sigue bajando de {followed}; para subir a '{name}' usa «Subir».");
            else if (!pushFirst)
                lines.Add(branch.Length > 0 ? $"El servidor aún no tiene la rama '{branch}'." : "No estás en ninguna rama.");
        }

        if (pushFirst)
        {
            if (branch.Length == 0) { lines.Add("No se subió nada: no estás en ninguna rama."); ok = false; }
            else if (!(await Git(repo, ct, "rev-parse", "--verify", "--quiet", "HEAD")).Ok) { lines.Add("No se subió nada: la rama aún no tiene commits."); ok = false; }
            else
            {
                var push = await _git.RunSigningInAsync(repo, name, link ? new[] { "push", "-u", name, branch } : new[] { "push", name, branch }, ct);
                if (push.Ok) lines.Add($"Rama '{branch}' subida {(link ? "y enlazada con" : "a")} {name}/{branch}.");
                else
                {
                    ok = false;
                    lines.Add(GitErrors.IsPushRejectedNonFastForward(push.Message)
                        ? "El servidor ya tiene commits en esa rama que tú no tienes: baja primero (pull) y vuelve a subir.\n" + Clean(push.Message)
                        : GitErrors.IsAuthFailure(push.Message)
                            ? "No se pudo subir: faltan credenciales.\n" + Clean(push.Message)
                            : "No se pudo subir:\n" + Clean(push.Message));
                }
            }
        }
        return new(ok, string.Join("\n", lines));
    }
}
