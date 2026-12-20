using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GitUpdater.Core;

/// <summary>Comprobar, push, poda de ramas, errores de acceso, credenciales, firma digital y descargas.</summary>
static class ExtraScenarios
{
    static string _base = "", _origin = "", _author = "", _zona = "";

    static void Check(string name, bool ok, string? info = null) => Tests.Check(name, ok, info);
    static string G(string dir, params string[] args) => Tests.Git(dir, args);

    static string Clone(string name, string? from = null)
    {
        var dest = Path.Combine(_zona, name);
        G(_base, "clone", "-q", from ?? _origin, dest);
        return dest;
    }

    static void AuthorCommit(string file, string text, string msg)
    {
        G(_author, "pull", "-q", "--no-rebase", "--no-edit"); // por si otro clon ha subido algo antes
        File.WriteAllText(Path.Combine(_author, file), text);
        G(_author, "add", "-A");
        G(_author, "commit", "-q", "-m", msg);
        G(_author, "push", "-q");
    }

    static void LocalCommit(string repo, string file, string text, string msg)
    {
        File.WriteAllText(Path.Combine(repo, file), text);
        G(repo, "add", "-A");
        G(repo, "commit", "-q", "-m", msg);
    }

    public static async Task RunAsync(GitRunner git, string baseDir, string origin, string author)
    {
        (_base, _origin, _author) = (baseDir, origin, author);
        ActivityLog.Written += Capture;
        _zona = Path.Combine(_base, "zona-extra");
        Directory.CreateDirectory(_zona);
        var settings = new AppSettings { Folders = new List<string> { _zona } };
        var u = new RepoUpdater(git, settings);

        await CheckScenarios(u);
        await PushScenarios(u);
        await BranchScenarios(u, git);
        await AuthScenarios(u);
        UrlScenarios();
        await AccountScenarios(git);
        InstallerScenarios();
        await RunnerCheckScenario(git, settings);
        await SetupScenarios(git, u);
        await LogScenarios(git);

        ActivityLog.Written -= Capture;
        Check("el registro nunca contiene el token de prueba de las credenciales",
            !_captured.Any(e => e.Text.Contains("token-falso-123")), string.Join(" | ", _captured.Where(e => e.Text.Contains("token-falso-123")).Select(e => e.Text)));
    }

    // ── Registro de actividad ────────────────────────────────────────────────────

    static readonly List<LogEntry> _captured = new();
    static void Capture(LogEntry e) { lock (_captured) _captured.Add(e); }

    static async Task LogScenarios(GitRunner git)
    {
        Console.WriteLine("\nRegistro de actividad");
        Check("oculta usuario y contraseña de las direcciones", ActivityLog.Redact("clone https://usuario:clave@github.com/a/b.git") == "clone https://***@github.com/a/b.git");
        Check("oculta tokens conocidos", !ActivityLog.Redact("x ghp_abcdefghijklmnopqrstuvwxyz0123456789 y").Contains("ghp_abc") && !ActivityLog.Redact("glpat-abcdefghijklmnopqrstuv").Contains("abcdefgh"));
        Check("no toca texto normal ni direcciones sin credenciales", ActivityLog.Redact("git@github.com:a/b.git https://github.com/a/b") == "git@github.com:a/b.git https://github.com/a/b");

        var repo = Path.Combine(_zona, "log-repo");
        G(_base, "init", "-q", "-b", "main", repo);
        int before; lock (_captured) before = _captured.Count;

        var s = new RepoSetup(git);
        var r = await s.SetRemoteAsync(repo, "origin", "https://usuario:secreto-falso-9@example.invalid/x.git", false, false);
        List<LogEntry> mine; lock (_captured) mine = _captured.Skip(before).ToList();
        Check("registra el comando de escritura como Command", mine.Any(e => e.Level == LogLevel.Command && e.Text.StartsWith("$ git remote add origin")), string.Join(" | ", mine.Select(e => e.Text)));
        Check("las consultas internas son Detail", mine.Any(e => e.Level == LogLevel.Detail && e.Text.StartsWith("$ git remote")) && mine.Where(e => e.Level == LogLevel.Command).All(e => !e.Text.Contains("rev-parse")));
        Check("el comando acaba con su resultado", mine.Any(e => e.Level == LogLevel.Success && e.Text.StartsWith("✓ listo")));
        Check("la contraseña de la dirección nunca se registra", mine.All(e => !e.Text.Contains("secreto-falso-9")) && mine.Any(e => e.Text.Contains("***@example.invalid")), r.Message);
        Check("el origen es el nombre de la carpeta", mine.Any(e => e.Source == "log-repo"));

        // La salida de un comando que falla se enseña y acaba en error
        var bad = await new RepoSetup(git).SetRemoteAsync(repo, "otro", Path.Combine(_base, "no-existe.git"), fetch: true, pushFirst: false);
        List<LogEntry> after; lock (_captured) after = _captured.Skip(before).ToList();
        Check("un fallo de git queda como Error con su código", after.Any(e => e.Level == LogLevel.Error && e.Text.StartsWith("✗ código")) && !bad.Ok);

        // Archivo de registro y limpieza
        var dir = Path.Combine(_base, "logs-prueba");
        Directory.CreateDirectory(dir);
        var viejo = Path.Combine(dir, "2020-01-01.log");
        File.WriteAllText(viejo, "viejo");
        File.SetLastWriteTime(viejo, DateTime.Now.AddDays(-30));
        ActivityLog.EnableFile(dir);
        ActivityLog.Info("prueba", "línea de prueba https://u:clave-falsa@host/x");
        ActivityLog.DisableFile();
        var hoy = Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd}.log");
        var contenido = File.Exists(hoy) ? File.ReadAllText(hoy) : "";
        Check("guarda el registro en un archivo por día", contenido.Contains("[INF] prueba: línea de prueba") , contenido);
        Check("también en el archivo se ocultan las credenciales", !contenido.Contains("clave-falsa"));
        Check("borra los registros de más de 14 días", !File.Exists(viejo));

        var (max, total) = (ActivityLog.MaxFileBytes, ActivityLog.MaxTotalBytes);
        ActivityLog.MaxFileBytes = 200;
        ActivityLog.EnableFile(dir);
        for (var i = 0; i < 10; i++) ActivityLog.Warning("rota", "línea larga de prueba número " + i);
        var partes = LogFiles.List(dir);
        Check("parte el archivo del día al llegar al límite, el actual primero", partes.Count > 2 && partes[0].Path == hoy && partes[1].Part > partes[2].Part,
              string.Join(",", partes.Select(p => p.Name)));
        var leidas = LogFiles.Read(partes[0].Path);
        Check("lee hora, tipo y texto de cada línea", leidas[^1] is { Level: LogLevel.Warning, Time.Length: 8 } && leidas[^1].Text == "rota: línea larga de prueba número 9");
        var zip = Path.Combine(_base, "registros.zip");
        LogFiles.Export(partes, zip);
        using (var z = System.IO.Compression.ZipFile.OpenRead(zip)) Check("exporta los elegidos a un zip", z.Entries.Count == partes.Count);
        ActivityLog.MaxTotalBytes = 500;
        ActivityLog.Cleanup();
        var quedan = LogFiles.List(dir);
        Check("si ocupan demasiado borra los más antiguos", quedan.Count < partes.Count && quedan[0].Path == hoy && quedan.Sum(f => f.Size) <= 500);
        ActivityLog.DisableFile();
        (ActivityLog.MaxFileBytes, ActivityLog.MaxTotalBytes) = (max, total);
    }

    // ── Crear repositorio, commits y remoto ──────────────────────────────────────

    static async Task SetupScenarios(GitRunner git, RepoUpdater u)
    {
        Console.WriteLine("\nCrear repositorio, commits y asignar remoto");
        var s = new RepoSetup(git);
        var root = Path.Combine(_zona, "nuevos");
        Directory.CreateDirectory(root);

        // Carpeta con archivos ya existentes y primer commit
        var a = Path.Combine(root, "con-archivos");
        Directory.CreateDirectory(a);
        File.WriteAllText(Path.Combine(a, "hola.txt"), "hola\n");
        var r = await s.InitAsync(a, "main", true, "Primer commit", false);
        Check("crea el repo y hace el primer commit", r.Ok && G(a, "log", "-1", "--format=%s") == "Primer commit" && G(a, "branch", "--show-current") == "main", r.Message);
        Check("el commit incluye los archivos que había", G(a, "ls-files") == "hola.txt");
        Check("queda limpio", G(a, "status", "--porcelain").Length == 0);

        // Carpeta que no existe, con README y otra rama
        var b = Path.Combine(root, "no-existe-aun", "proyecto");
        r = await s.InitAsync(b, "trunk", true, "Inicio", true);
        Check("crea la carpeta y el README", r.Ok && File.Exists(Path.Combine(b, "README.md")) && G(b, "branch", "--show-current") == "trunk", r.Message);

        // Sin commit
        var c = Path.Combine(root, "sin-commit");
        r = await s.InitAsync(c, "main", false, "", false);
        Check("sin commit deja la rama sin commits", r.Ok && Tests.GitOk(c, "rev-parse", "--verify", "HEAD") == false, r.Message);

        // Rechazos
        Check("no reinicializa un repo existente", !(await s.InitAsync(a, "main", false, "", false)).Ok);
        Check("rechaza un nombre de rama inválido", !(await s.InitAsync(Path.Combine(root, "x1"), "mala rama", false, "", false)).Ok);
        Check("rechaza una rama que empieza por guion", !(await s.InitAsync(Path.Combine(root, "x2"), "-f", false, "", false)).Ok);
        Check("exige mensaje para el primer commit", !(await s.InitAsync(Path.Combine(root, "x3"), "main", true, "  ", false)).Ok);
        Check("exige ruta completa", !(await s.InitAsync("relativa", "main", false, "", false)).Ok);

        // Commits
        r = await s.CommitAsync(a, "Nada", true);
        Check("sin cambios no hay commit", !r.Ok, r.Message);
        File.WriteAllText(Path.Combine(a, "otro.txt"), "otro\n");
        File.WriteAllText(Path.Combine(a, "hola.txt"), "hola 2\n");
        r = await s.CommitAsync(a, "Dos cambios", true);
        Check("commit de todo lo pendiente (nuevos y modificados)", r.Ok && G(a, "status", "--porcelain").Length == 0 && G(a, "rev-list", "--count", "HEAD") == "2", r.Message);
        File.WriteAllText(Path.Combine(a, "tercero.txt"), "3\n");
        Check("sin preparar nada no hace commit si no se pide añadir", !(await s.CommitAsync(a, "No", false)).Ok);
        Check("mensaje vacío rechazado", !(await s.CommitAsync(a, " ", true)).Ok);
        Check("mensaje que parece opción no se interpreta como opción", (await s.CommitAsync(a, "--amend", true)).Ok && G(a, "log", "-1", "--format=%s") == "--amend");

        // Remoto: asignar y subir
        var bare = Path.Combine(_base, "remoto-nuevo.git");
        G(_base, "init", "-q", "--bare", "-b", "main", bare);
        r = await s.SetRemoteAsync(a, "origin", bare, fetch: false, pushFirst: true);
        Check("asigna el remoto, sube y enlaza", r.Ok && G(a, "remote", "get-url", "origin") == bare && G(a, "rev-parse", "--abbrev-ref", "@{upstream}") == "origin/main"
            && G(bare, "rev-parse", "main") == G(a, "rev-parse", "HEAD"), r.Message);
        var res = await u.CheckAsync(a);
        Check("la comprobación lo ve al día", res.Status == RepoStatus.UpToDate && res.Ahead == 0, $"{res.Status} {res.Detail}");
        Check("devuelve el remoto actual", await s.GetRemoteAsync(a) is { Name: "origin" } cur && cur.Url == bare);

        // Cambiar la dirección de un remoto existente
        var bare2 = Path.Combine(_base, "remoto-nuevo2.git");
        G(_base, "clone", "-q", "--bare", bare, bare2);
        r = await s.SetRemoteAsync(a, "origin", bare2, fetch: true, pushFirst: false);
        Check("cambia la dirección del remoto existente", r.Ok && G(a, "remote", "get-url", "origin") == bare2, r.Message);

        // Enlazar un repo que ya existe en el servidor
        var d = Path.Combine(_zona, "d-sin-remoto");
        G(_base, "clone", "-q", bare, d);
        G(d, "remote", "remove", "origin");
        Check("sin remoto no hay remoto que devolver", await s.GetRemoteAsync(d) is null);
        r = await s.SetRemoteAsync(d, "origin", bare, fetch: true, pushFirst: false);
        Check("asigna, consulta y enlaza con la rama que ya existe", r.Ok && G(d, "rev-parse", "--abbrev-ref", "@{upstream}") == "origin/main", r.Message);

        // Servidor que no existe: el remoto queda asignado pero avisa
        var e = Path.Combine(_zona, "e-sin-servidor");
        G(_base, "init", "-q", "-b", "main", e);
        r = await s.SetRemoteAsync(e, "origin", Path.Combine(_base, "no-hay-nada.git"), fetch: true, pushFirst: false);
        Check("dirección inaccesible: avisa pero conserva el remoto", !r.Ok && G(e, "remote", "get-url", "origin").Length > 0, r.Message);

        // Validación
        Check("rechaza una dirección que empieza por guion", !(await s.SetRemoteAsync(e, "origin", "--upload-pack=calc", false, false)).Ok);
        Check("rechaza una dirección con espacios", !(await s.SetRemoteAsync(e, "origin", "https://x/a b", false, false)).Ok);
        Check("rechaza un nombre de remoto raro", !(await s.SetRemoteAsync(e, "-x", "https://x/a", false, false)).Ok && !(await s.SetRemoteAsync(e, "a b", "https://x/a", false, false)).Ok);
        Check("rechaza dirección vacía", RepoSetup.ValidateRemote("origin", "") is not null);
    }

    // ── Comprobar (fetch, sin tocar nada) ────────────────────────────────────────

    static async Task CheckScenarios(RepoUpdater u)
    {
        Console.WriteLine("\nComprobar sin tocar nada");
        var behind = Clone("c-atrasado");
        var ahead = Clone("c-adelantado");
        var diverged = Clone("c-divergente");
        AuthorCommit("c1.txt", "1\n", "novedad 1");
        AuthorCommit("c2.txt", "2\n", "novedad 2");
        G(ahead, "pull", "-q", "--ff-only");      // se pone al día con el servidor...
        LocalCommit(ahead, "local.txt", "l\n", "local 1"); // ...y después hace un commit que aún no ha subido
        LocalCommit(diverged, "otro.txt", "o\n", "local divergente");

        var headBefore = G(behind, "rev-parse", "HEAD");
        var r = await u.CheckAsync(behind);
        Check("atrasado -> Por bajar y cuenta los commits", r.Status == RepoStatus.Behind && r.Behind == 2 && r.Ahead == 0, $"{r.Status} {r.Detail} b={r.Behind}");
        Check("comprobar no mueve la rama", G(behind, "rev-parse", "HEAD") == headBefore);

        r = await u.CheckAsync(diverged);
        Check("divergente -> cuenta lo de cada lado", r.Status == RepoStatus.Diverged && r.Ahead == 1 && r.Behind == 2, $"{r.Status} a={r.Ahead} b={r.Behind}");

        r = await u.CheckAsync(ahead);
        Check("adelantado -> Al día, 1 por subir y se puede subir", r.Status == RepoStatus.UpToDate && r.Ahead == 1 && r.Behind == 0 && r.CanPush, $"{r.Status} a={r.Ahead} b={r.Behind} push={r.CanPush}");

        // Una rama remota que desaparece se detecta al comprobar (con --prune).
        G(_author, "checkout", "-q", "-b", "temporal");
        File.WriteAllText(Path.Combine(_author, "t.txt"), "t\n");
        G(_author, "add", "-A"); G(_author, "commit", "-q", "-m", "temporal");
        G(_author, "push", "-q", "-u", "origin", "temporal");
        G(_author, "checkout", "-q", "main");
        var gone = Clone("c-rama-borrada");
        G(gone, "checkout", "-q", "temporal");
        G(_author, "push", "-q", "origin", "--delete", "temporal");
        r = await u.CheckAsync(gone);
        Check("rama remota borrada -> se detecta al comprobar", r.Status == RepoStatus.Error && r.RemoteBranchGone, $"{r.Status} {r.Detail}");
    }

    // ── Push ─────────────────────────────────────────────────────────────────────

    static async Task PushScenarios(RepoUpdater u)
    {
        Console.WriteLine("\nSubir (push)");
        var ahead = Path.Combine(_zona, "c-adelantado");
        var commits = await u.UnpushedCommitsAsync(ahead);
        Check("lista los commits sin subir", commits.Count == 1 && commits[0].Contains("local 1"), string.Join("|", commits));

        var o = await u.PushAsync(ahead);
        Check("push normal -> correcto", o.Ok, o.Message);
        Check("el servidor tiene el commit", G(_origin, "log", "--oneline", "main").Contains("local 1"));
        var r = await u.CheckAsync(ahead);
        Check("tras subir ya no hay nada por subir", r.Ahead == 0 && r.Status == RepoStatus.UpToDate, $"{r.Status} a={r.Ahead}");

        // Rechazado: el servidor avanzó mientras tanto.
        var late = Clone("p-tarde");
        AuthorCommit("p.txt", "p\n", "avanza el servidor");
        LocalCommit(late, "mio.txt", "m\n", "mi commit");
        o = await u.PushAsync(late);
        Check("si el servidor tiene commits nuevos, rechaza y lo explica", !o.Ok && o.Message.Contains("tiene commits que no tienes"), o.Message);
        Check("no se fuerza nada: el servidor no tiene mi commit", !G(_origin, "log", "--oneline", "main").Contains("mi commit"));

        var noUp = Path.Combine(_zona, "p-sin-rama");
        G(_base, "init", "-q", "-b", "main", noUp);
        LocalCommit(noUp, "x.txt", "x\n", "x");
        o = await u.PushAsync(noUp);
        Check("sin rama remota asociada -> explica que no sabe dónde subir", !o.Ok && o.Message.Contains("no sigue a ninguna rama remota"), o.Message);
    }

    // ── Ramas remotas: poda y cambio de rama ─────────────────────────────────────

    static async Task BranchScenarios(RepoUpdater u, GitRunner git)
    {
        Console.WriteLine("\nPodar y cambiar la rama remota");
        var gone = Path.Combine(_zona, "c-rama-borrada");
        var (outcome, branches) = await u.PruneAndListRemoteBranchesAsync(gone);
        Check("poda y lista las ramas que sí existen", outcome.Ok && branches.Contains("origin/main") && !branches.Contains("origin/temporal"), string.Join(",", branches));

        var set = await u.SetUpstreamAsync(gone, "origin/main");
        Check("cambia la rama que sigue", set.Ok && G(gone, "rev-parse", "--abbrev-ref", "@{upstream}") == "origin/main", set.Message);
        var r = await u.CheckAsync(gone);
        Check("después ya no da error", r.Status != RepoStatus.Error, $"{r.Status} {r.Detail}");

        var un = await u.UnsetUpstreamAsync(gone);
        r = await u.UpdateAsync(gone);
        Check("sin rama remota -> se omite sin fallar", un.Ok && r.Status == RepoStatus.Skipped, $"{r.Status} {r.Detail}");

        var web = await u.WebUrlAsync(gone);
        Check("remoto local -> sin página web", web is null, web);
        G(gone, "remote", "set-url", "origin", "git@github.com:propietario/proyecto.git");
        web = await u.WebUrlAsync(gone);
        Check("remoto ssh de github -> página web", web == "https://github.com/propietario/proyecto", web);

        var login = await u.LoginAsync(Path.Combine(_zona, "c-adelantado"));
        Check("probar acceso a un remoto accesible -> correcto", login.Ok && login.Message.Contains("leer y subir"), login.Message);
    }

    // ── Errores de acceso (servidor que pide usuario y contraseña) ───────────────

    static async Task AuthScenarios(RepoUpdater u)
    {
        Console.WriteLine("\nErrores de acceso");
        using var server = new MiniHttp(_ => (401, "WWW-Authenticate: Basic realm=\"prueba\"\r\n", Array.Empty<byte>()));
        var repo = Clone("a-protegido");
        G(repo, "remote", "set-url", "origin", $"http://127.0.0.1:{server.Port}/privado.git");

        var r = await u.UpdateAsync(repo);
        Check("servidor que pide credenciales -> AuthFailed al actualizar", r.Status == RepoStatus.Error && r.AuthFailed, $"{r.Status} {r.Detail}");
        Check("explica qué hacer", r.Detail.Contains("Iniciar sesión") && r.SuggestedCommand.Contains("ls-remote"), r.Detail + " / " + r.SuggestedCommand);

        r = await u.CheckAsync(repo);
        Check("también al comprobar", r.AuthFailed, $"{r.Status} {r.Detail}");

        var o = await u.PushAsync(repo);
        Check("y al subir", !o.Ok && o.Message.Contains("credenciales"), o.Message);

        // Como un repositorio público: se lee sin identificarse, pero para subir piden credenciales.
        var sha = new string('1', 40);
        using var open = new MiniHttp(request => request.Contains("git-receive-pack")
            ? (401, "WWW-Authenticate: Basic realm=\"prueba\"\r\n", Array.Empty<byte>())
            : (200, "Content-Type: text/plain\r\n", System.Text.Encoding.ASCII.GetBytes(
                request.Contains("info/refs") ? sha + "\trefs/heads/main\n" : "ref: refs/heads/main\n")));
        G(repo, "remote", "set-url", "origin", $"http://127.0.0.1:{open.Port}/publico.git");
        var login = await u.LoginAsync(repo);
        Check("probar acceso a un repositorio público sin credenciales -> no puede subir", !login.Ok && login.Message.Contains("pero no subir"), login.Message);

        Check("reconoce los mensajes típicos de git",
            GitErrors.IsAuthFailure("fatal: Authentication failed for 'https://x'") &&
            GitErrors.IsAuthFailure("git@github.com: Permission denied (publickey).") &&
            GitErrors.IsAuthFailure("remote: Repository not found.") &&
            !GitErrors.IsAuthFailure("error: Your local changes would be overwritten by merge") &&
            GitErrors.IsRemoteBranchGone("couldn't find remote ref refs/heads/x") &&
            GitErrors.IsPushRejectedNonFastForward("! [rejected] main -> main (non-fast-forward)") &&
            GitErrors.IsPushRejectedByServer("remote: error: GH006: Protected branch update failed"));
    }

    // ── Direcciones web ──────────────────────────────────────────────────────────

    static void UrlScenarios()
    {
        Console.WriteLine("\nDirecciones web de los remotos");
        var cases = new (string In, string? Out)[]
        {
            ("git@github.com:u/r.git", "https://github.com/u/r"),
            ("https://github.com/u/r.git", "https://github.com/u/r"),
            ("https://usuario@gitlab.com/grupo/sub/r.git", "https://gitlab.com/grupo/sub/r"),
            ("ssh://git@gitlab.com:2222/grupo/r.git", "https://gitlab.com/grupo/r"),
            ("https://git.empresa.com:8443/u/r", "https://git.empresa.com:8443/u/r"),
            ("git@bitbucket.org:eq/r.git", "https://bitbucket.org/eq/r"),
            (@"C:\repos\origen.git", null),
            ("/home/u/origen.git", null),
            ("file:///c:/x/origen.git", null),
            ("", null),
        };
        foreach (var (input, expected) in cases)
        {
            var actual = RemoteUrl.ToWebUrl(input);
            Check($"«{input}» -> {expected ?? "(ninguna)"}", actual == expected, actual);
        }
    }

    // ── Cuenta de git y credenciales (con un ~/.gitconfig temporal) ──────────────

    static async Task AccountScenarios(GitRunner git)
    {
        Console.WriteLine("\nCuenta de git y credenciales");
        var account = new GitAccount(git);
        var creds = Path.Combine(_base, "credenciales-prueba.txt").Replace('\\', '/');

        Check("lee la versión de git", (await account.VersionAsync()).Length > 0);

        await account.SetGlobalAsync("user.name", "Nombre Prueba");
        await account.SetGlobalAsync("user.email", "prueba@example.invalid");
        Check("guarda y lee el nombre y el correo", await account.GetGlobalAsync("user.name") == "Nombre Prueba" && await account.GetGlobalAsync("user.email") == "prueba@example.invalid");
        var unset = await account.SetGlobalAsync("user.signingkey", "");
        Check("borrar una clave que no existe no es un error", unset.Ok);

        Check("sin gestor de credenciales configurado, no hay ninguno", await account.CredentialHelperAsync() == "");
        var denied = await account.StoreCredentialAsync("git.ejemplo.test", "tester", "token-falso-123");
        Check("sin gestor, explica que no hay dónde guardarlas", !denied.Ok && denied.Message.Contains("gestor de credenciales"), denied.Message);

        var en = await account.EnableCredentialManagerAsync();
        Check("activar Git Credential Manager", en.Ok && await account.CredentialHelperAsync() == "manager", en.Message);

        // Para la prueba se usa un almacén en un archivo temporal, así no se toca el Administrador de credenciales real.
        await account.SetGlobalAsync("credential.helper", $"store --file={creds}");
        var ok = await account.StoreCredentialAsync("git.ejemplo.test", "tester", "token-falso-123");
        Check("entrega las credenciales al gestor", ok.Ok && File.Exists(creds) && File.ReadAllText(creds).Contains("token-falso-123"), ok.Message);

        var fill = await git.RunGlobalAsync(new[] { "credential", "fill" }, default, "protocol=https\nhost=git.ejemplo.test\n\n");
        Check("git las recupera para ese servidor", fill.Text.Contains("username=tester") && fill.Text.Contains("password=token-falso-123"), fill.Message);
        Check("la configuración de GitUpdater no guarda el token", !File.Exists(AppPaths.SettingsFile) || !File.ReadAllText(AppPaths.SettingsFile).Contains("token-falso-123"));

        var inj = await account.StoreCredentialAsync("git.ejemplo.test", "tester", "abc\nhost=otro.test");
        Check("rechaza saltos de línea (inyección de claves)", !inj.Ok && !File.ReadAllText(creds).Contains("otro.test"), inj.Message);
        var inj2 = await account.StoreCredentialAsync("a.test\nprotocol=ssh", "tester", "x");
        Check("rechaza servidores con saltos de línea", !inj2.Ok, inj2.Message);
        var empty = await account.StoreCredentialAsync("git.ejemplo.test", "", "x");
        Check("exige todos los datos", !empty.Ok);
    }

    // ── Firma digital, instalador de git y descargas ─────────────────────────────

    static void InstallerScenarios()
    {
        Console.WriteLine("\nFirma digital, instalador y descargas");
        var signed = typeof(object).Assembly.Location; // System.Private.CoreLib.dll, firmada por Microsoft
        Check("un archivo firmado por Microsoft es válido", Authenticode.IsValid(signed, out var signer) && signer.Contains("Microsoft"), signer);
        Check("un archivo sin firma no es válido", !Authenticode.IsValid(typeof(Tests).Assembly.Location, out _));
        Check("un archivo que no existe no es válido", !Authenticode.IsValid(Path.Combine(_base, "no-existe.exe"), out _));

        var tampered = Path.Combine(_base, "alterado.dll");
        var bytes = File.ReadAllBytes(signed);
        bytes[bytes.Length / 2] ^= 0xFF; // un solo byte cambiado invalida la firma
        File.WriteAllBytes(tampered, bytes);
        Check("un archivo firmado pero modificado no es válido", !Authenticode.IsValid(tampered, out _));

        const string sample = """
            { "tag_name": "v2.50.1.windows.1", "assets": [
              { "name": "PortableGit-2.50.1-64-bit.7z.exe", "size": 1, "browser_download_url": "https://github.com/git-for-windows/git/releases/download/x/PortableGit-2.50.1-64-bit.7z.exe" },
              { "name": "MinGit-2.50.1-64-bit.zip", "size": 2, "browser_download_url": "https://github.com/git-for-windows/git/releases/download/x/MinGit-2.50.1-64-bit.zip" },
              { "name": "Git-2.50.1-32-bit.exe", "size": 3, "browser_download_url": "https://github.com/git-for-windows/git/releases/download/x/Git-2.50.1-32-bit.exe" },
              { "name": "Git-2.50.1-64-bit.exe", "size": 62000000, "digest": "sha256:ABCDEF01", "browser_download_url": "https://github.com/git-for-windows/git/releases/download/x/Git-2.50.1-64-bit.exe" } ] }
            """;
        using (var doc = JsonDocument.Parse(sample))
        {
            var rel = GitInstaller.ParseRelease(doc.RootElement);
            Check("elige el instalador normal de 64 bits", rel.FileName == "Git-2.50.1-64-bit.exe" && rel.Size == 62000000 && rel.Sha256 == "ABCDEF01" && rel.Version.StartsWith("2.50.1"), $"{rel.FileName} {rel.Version}");
        }
        using (var doc = JsonDocument.Parse(sample.Replace("https://github.com/git-for-windows", "https://malo.example/git-for-windows")))
        {
            var rejected = false;
            try { GitInstaller.ParseRelease(doc.RootElement); } catch (InvalidOperationException) { rejected = true; }
            Check("rechaza descargas que no sean de github.com", rejected);
        }

        var payload = Encoding.UTF8.GetBytes(new string('x', 300_000));
        using var server = new MiniHttp(_ => (200, "", payload));
        var dest = Path.Combine(_base, "descarga.bin");
        long lastDone = 0, lastTotal = 0;
        Downloader.DownloadAsync($"http://127.0.0.1:{server.Port}/f", dest, new SyncProgress<(long, long)>(p => (lastDone, lastTotal) = p), default).GetAwaiter().GetResult();
        Check("descarga un archivo informando del progreso", File.ReadAllBytes(dest).Length == payload.Length && lastDone == payload.Length && lastTotal == payload.Length, $"{lastDone}/{lastTotal}");
    }

    // ── Una ejecución completa en modo comprobar ─────────────────────────────────

    static async Task RunnerCheckScenario(GitRunner git, AppSettings settings)
    {
        Console.WriteLine("\nEjecución completa en modo comprobar");
        var behind = Clone("z-por-bajar");
        AuthorCommit("z.txt", "z\n", "para que quede atrasado");
        var before = G(behind, "rev-parse", "HEAD");
        var report = await UpdateRunner.RunAsync(settings, git, "comprobación", null, CancellationToken.None, RunMode.Check);
        var rec = report.Record;
        Check("cuenta los repositorios por bajar", rec.Behind >= 1 && report.Results.Any(r => r.Path == behind && r.Status == RepoStatus.Behind), $"behind={rec.Behind}");
        Check("no ha movido ninguna rama", G(behind, "rev-parse", "HEAD") == before);
        Check("los contadores cuadran", rec.Updated + rec.UpToDate + rec.Behind + rec.Skipped + rec.Problems == rec.Total,
            $"{rec.Updated}+{rec.UpToDate}+{rec.Behind}+{rec.Skipped}+{rec.Problems} vs {rec.Total}");
    }

    // ── Utilidades de prueba ─────────────────────────────────────────────────────

    sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    /// <summary>Servidor HTTP mínimo en el puerto local, para probar descargas y errores de acceso sin internet.</summary>
    internal sealed class MiniHttp : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public MiniHttp(Func<string, (int Status, string Headers, byte[] Body)> handler)
        {
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    TcpClient client;
                    try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
                    catch { return; }
                    _ = Task.Run(async () =>
                    {
                        using var c = client;
                        try
                        {
                            var stream = c.GetStream();
                            var buffer = new byte[8192];
                            var request = new StringBuilder();
                            while (!request.ToString().Contains("\r\n\r\n"))
                            {
                                var n = await stream.ReadAsync(buffer);
                                if (n == 0) return;
                                request.Append(Encoding.ASCII.GetString(buffer, 0, n));
                            }
                            var (status, headers, body) = handler(request.ToString());
                            var head = $"HTTP/1.1 {status} X\r\n{headers}Content-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                            await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                            await stream.WriteAsync(body);
                        }
                        catch { /* el cliente cerró la conexión */ }
                    });
                }
            });
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
        }
    }
}
