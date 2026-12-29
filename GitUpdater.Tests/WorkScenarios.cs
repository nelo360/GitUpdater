using GitUpdater.App;
using GitUpdater.Core;

static partial class Tests
{
    static string WorkRepo(string name)
    {
        var repo = Path.Combine(_base, name);
        G(_base, "init", "-q", "-b", "main", repo);
        G(repo, "config", "user.name", "Test");
        G(repo, "config", "user.email", "test@example.invalid");
        G(repo, "config", "core.autocrlf", "false");
        Commit(repo, "a.txt", "uno\n", "base");
        return repo;
    }

    static async Task WorkScenarios(GitRunner git)
    {
        SearchScenarios();
        await ProtocolScenarios(git);
        await PendingScenarios(git);
        await MonitorScenarios(git);
        await NewBranchScenarios(git);
        await NewsScenarios(git);
        await DiffScenarios(git);
        await CommitSelectionScenarios(git);
        await MergeScenarios(git);
        await CompareScenarios(git);
        await RevertScenarios(git);
        await CleanupScenarios(git);
        await StashScenarios(git);
        await UndoScenarios(git);
        await CloneScenarios(git);
    }

    static async Task CommitSelectionScenarios(GitRunner git)
    {
        Console.WriteLine("\nElegir archivos y descartar");
        var repo = WorkRepo("seleccion");
        Commit(repo, "borrar.txt", "x\n", "otro");
        var tree = new WorkingTree(git, repo);
        File.WriteAllText(Path.Combine(repo, "a.txt"), "cambiado\n");
        File.WriteAllText(Path.Combine(repo, "nuevo ñ [1].txt"), "n\n");
        File.WriteAllText(Path.Combine(repo, "fuera.txt"), "f\n");
        G(repo, "rm", "-q", "borrar.txt");
        var changes = await tree.ChangesAsync();
        Check("lista cada archivo con su estado", changes.Count == 4 && changes.Any(c => c.Path == "nuevo ñ [1].txt" && c.Untracked), string.Join(";", changes));
        var done = await tree.CommitAsync(changes.Where(c => c.Path != "fuera.txt").ToList(), "parcial");
        var left = await tree.ChangesAsync();
        Check("el commit lleva solo lo marcado", done.Ok && left.Count == 1 && left[0].Path == "fuera.txt", done.Message);

        File.WriteAllText(Path.Combine(repo, "a.txt"), "me equivoqué\n");
        var discard = await tree.DiscardAsync((await tree.ChangesAsync()).Where(c => c.Path == "a.txt").ToList());
        Check("descartar deja el archivo como en el commit", discard.Ok && File.ReadAllText(Path.Combine(repo, "a.txt")) == "cambiado\n"
              && File.Exists(Path.Combine(repo, "fuera.txt")), discard.Message);
        Check("y lo descartado queda en el stash", G(repo, "stash", "show", "-p").Contains("me equivoqué"));
        Check("también descarta un archivo nuevo", (await tree.DiscardAsync(await tree.ChangesAsync())).Ok && !File.Exists(Path.Combine(repo, "fuera.txt")));
    }

    static async Task MergeScenarios(GitRunner git)
    {
        Console.WriteLine("\nFusionar");
        var repo = WorkRepo("fusionar");
        var m = new RefManager(git, repo);
        G(repo, "switch", "-q", "-c", "otra");
        Commit(repo, "b.txt", "b\n", "en otra");
        G(repo, "switch", "-q", "main");
        var preview = await m.PreviewMergeAsync("otra");
        Check("anuncia que solo avanzará", preview is { Commits: 1, FastForward: true, Conflicts.Count: 0 }, preview.ToString());
        Commit(repo, "c.txt", "c\n", "en main");
        Check("fusiona creando un commit", (await m.MergeAsync("otra")).Ok && File.Exists(Path.Combine(repo, "b.txt")));
        Check("si no hay nada que traer lo dice", (await m.PreviewMergeAsync("otra")).Commits == 0);

        G(repo, "switch", "-q", "-c", "choque");
        Commit(repo, "a.txt", "choque\n", "cambia a en choque");
        G(repo, "switch", "-q", "main");
        Commit(repo, "a.txt", "main\n", "cambia a en main");
        var head = G(repo, "rev-parse", "HEAD");
        var clash = await m.MergeAsync("choque");
        Check("con conflictos no toca nada", !clash.Ok && clash.Message.Contains("a.txt") && G(repo, "rev-parse", "HEAD") == head
              && G(repo, "status", "--porcelain") == "", clash.Message);
    }

    static async Task CompareScenarios(GitRunner git)
    {
        Console.WriteLine("\nComparar y traer commits");
        var repo = WorkRepo("comparar");
        var m = new RefManager(git, repo);
        G(repo, "switch", "-q", "-c", "otra");
        Commit(repo, "b.txt", "b\n", "suelto");
        Commit(repo, "a.txt", "otra\n", "choca");
        G(repo, "switch", "-q", "main");
        Commit(repo, "a.txt", "main\n", "solo en main");
        var incoming = await m.OnlyInAsync("otra", "main");
        var mine = await m.OnlyInAsync("main", "otra");
        Check("separa lo que tiene cada rama", incoming.Count == 2 && mine.Count == 1 && mine[0].Subject == "solo en main");
        Check("trae un commit suelto", (await m.CherryPickAsync(incoming[1].Hash)).Ok && File.Exists(Path.Combine(repo, "b.txt")));
        var head = G(repo, "rev-parse", "HEAD");
        var clash = await m.CherryPickAsync(incoming[0].Hash);
        Check("si choca no cambia nada", !clash.Ok && G(repo, "rev-parse", "HEAD") == head && G(repo, "status", "--porcelain") == "", clash.Message);
    }

    static async Task RevertScenarios(GitRunner git)
    {
        Console.WriteLine("\nRevertir commits");
        var repo = WorkRepo("revertir");
        var m = new RefManager(git, repo);
        string Head() => G(repo, "rev-parse", "HEAD");
        bool Clean() => G(repo, "status", "--porcelain", "--untracked-files=no") == "" && !File.Exists(Path.Combine(repo, ".git", "REVERT_HEAD"))
            && !Directory.Exists(Path.Combine(repo, ".git", "sequencer"));
        string Read(string name) => File.ReadAllText(Path.Combine(repo, name)).Replace("\r", "");
        string Hash(string subject) => G(repo, "log", "--all", "--format=%H", "--fixed-strings", "--grep=" + subject);

        Commit(repo, "x.txt", "1\n", "crea x");
        Commit(repo, "x.txt", "1\n2\n", "añade dos");
        Commit(repo, "y.txt", "y\n", "crea y");
        Commit(repo, "x.txt", "1\n2\n3\n", "añade tres");

        var preview = await m.PreviewRevertAsync(new[] { Hash("añade dos"), Hash("añade tres") });
        Check("ordena del más nuevo al más antiguo", preview.Problem is null && preview.Commits.Select(c => c.Subject).SequenceEqual(new[] { "añade tres", "añade dos" }), preview.Problem ?? "");

        var head = Head();
        var one = await m.RevertAsync(new[] { Hash("crea y") }, single: false);
        Check("revierte un commit intermedio con un commit nuevo", one.Ok && !File.Exists(Path.Combine(repo, "y.txt")) && G(repo, "rev-parse", "HEAD~1") == head && Clean(), one.Message);

        head = Head();
        var two = await m.RevertAsync(new[] { Hash("añade dos"), Hash("añade tres") }, single: false);
        Check("varios: un commit por cada uno", two.Ok && Read("x.txt") == "1\n" && G(repo, "rev-parse", "HEAD~2") == head && Clean(), two.Message);

        G(repo, "reset", "-q", "--hard", head);
        var joined = await m.RevertAsync(new[] { Hash("añade dos"), Hash("añade tres") }, single: true);
        Check("varios: un solo commit", joined.Ok && Read("x.txt") == "1\n" && G(repo, "rev-parse", "HEAD~1") == head && Clean()
            && G(repo, "log", "-1", "--format=%s") == "Revertir 2 commits", joined.Message);

        G(repo, "reset", "-q", "--hard", head);
        foreach (var single in new[] { false, true })
        {
            // El primero se puede anular; el segundo choca con «añade dos».
            var clash = await m.RevertAsync(new[] { Hash("añade tres"), Hash("crea x") }, single);
            Check($"si uno choca no cambia nada ({(single ? "uno solo" : "por separado")})", !clash.Ok && clash.Message.Contains("x.txt") && Head() == head
                && Read("x.txt") == "1\n2\n3\n" && Clean(), clash.Message);
        }

        File.WriteAllText(Path.Combine(repo, "x.txt"), "a medias\n");
        var dirty = await m.RevertAsync(new[] { Hash("añade tres") }, single: false);
        Check("con cambios sin commit no empieza", !dirty.Ok && Read("x.txt") == "a medias\n" && Head() == head, dirty.Message);
        G(repo, "checkout", "-q", "--", "x.txt");

        G(repo, "switch", "-q", "-c", "aparte");
        Commit(repo, "z.txt", "z\n", "solo aparte");
        G(repo, "switch", "-q", "main");
        var outside = await m.PreviewRevertAsync(new[] { Hash("solo aparte") });
        Check("rechaza commits que no están en la rama", outside.Problem?.Contains("no está en tu rama") == true, outside.Problem ?? "");
        G(repo, "merge", "-q", "--no-ff", "-m", "la fusión", "aparte");
        var merged = await m.PreviewRevertAsync(new[] { Hash("la fusión") });
        Check("rechaza las fusiones", merged.Problem?.Contains("es una fusión") == true, merged.Problem ?? "");
    }

    static async Task StashScenarios(GitRunner git)
    {
        Console.WriteLine("\nStash");
        var repo = WorkRepo("pila-stash");
        var s = new StashManager(git, repo);
        var a = Path.Combine(repo, "a.txt");
        Check("sin cambios no guarda nada", !(await s.SaveAsync("x")).Ok);
        File.WriteAllText(a, "a medias\n");
        Check("guarda y deja limpio", (await s.SaveAsync("mi trabajo")).Ok && File.ReadAllText(a) == "uno\n");
        var entry = (await s.ListAsync()).Single();
        Check("lista y enseña lo guardado", entry.Message.Contains("mi trabajo") && (await s.DiffAsync(entry)).Contains("+a medias"));
        Check("recupera sin quitarlo", (await s.RestoreAsync(entry, false)).Ok && File.ReadAllText(a) == "a medias\n" && (await s.ListAsync()).Count == 1);
        Check("borra del stash", (await s.DropAsync(entry)).Ok && (await s.ListAsync()).Count == 0);
        Check("no actúa sobre una entrada que ya no está", !(await s.DropAsync(entry)).Ok);
    }

    static async Task UndoScenarios(GitRunner git)
    {
        Console.WriteLine("\nDeshacer el último commit");
        var repo = WorkRepo("deshacer");
        var setup = new RepoSetup(git);
        Check("el primer commit no se deshace", (await setup.UndoableCommitAsync(repo)).Problem is not null);
        Commit(repo, "a.txt", "dos\n", "segundo");
        var last = await setup.UndoableCommitAsync(repo);
        var done = await setup.UndoCommitAsync(repo, last.Hash);
        Check("deshace conservando los cambios", done.Ok && File.ReadAllText(Path.Combine(repo, "a.txt")) == "dos\n"
              && G(repo, "log", "--format=%s") == "base" && G(repo, "status", "--porcelain").StartsWith("M"), done.Message);
        G(repo, "commit", "-q", "-m", "otra vez");
        G(repo, "update-ref", "refs/remotes/origin/main", "HEAD");
        Check("un commit ya subido no se deshace", (await setup.UndoableCommitAsync(repo)).Problem?.Contains("subido") == true);
    }

    static async Task CloneScenarios(GitRunner git)
    {
        Console.WriteLine("\nClonar");
        var source = WorkRepo("para-clonar");
        var setup = new RepoSetup(git);
        var dest = Path.Combine(_base, "clonado");
        Check("saca el nombre de la carpeta de la dirección", RepoSetup.FolderNameFor("git@host:grupo/mi-repo.git") == "mi-repo"
              && RepoSetup.FolderNameFor("https://host/a/b/") == "b");
        Check("clona en una carpeta nueva", (await setup.CloneAsync(new Uri(source).AbsoluteUri, dest)).Ok && File.Exists(Path.Combine(dest, "a.txt")));
        Check("no pisa una carpeta con cosas", !(await setup.CloneAsync(new Uri(source).AbsoluteUri, dest)).Ok);
    }

    static void SearchScenarios()
    {
        Console.WriteLine("\nBuscar en la lista");
        var r = new RepoResult { Path = @"C:\proyectos\Mi-Web", Branch = "develop" };
        Check("busca por nombre y por rama sin distinguir mayúsculas", RepoFilter.Matches(r, "web") && RepoFilter.Matches(r, "DEVEL") && RepoFilter.Matches(r, ""));
        Check("con varias palabras tienen que estar todas", RepoFilter.Matches(r, "mi develop") && !RepoFilter.Matches(r, "mi main"));
    }

    static async Task NewsScenarios(GitRunner git)
    {
        Console.WriteLine("\nNovedades");
        var origin = WorkRepo("novedades-origen");
        var local = Path.Combine(_base, "novedades");
        G(_base, "clone", "-q", new Uri(origin).AbsoluteUri, local);
        var news = new NewsReader(git);
        var lastWeek = DateTime.Now.AddDays(-7);
        Check("recién clonado no hay novedades", (await news.ReadAsync(new[] { local }, lastWeek)).Count == 0);
        Commit(origin, "n.txt", "n\n", "llega hoy");
        G(local, "fetch", "-q");
        var items = await news.ReadAsync(new[] { local, Path.Combine(_base, "no-existe") }, lastWeek);
        Check("enseña lo que ha llegado", items.Count == 1 && items[0].Commit.Subject == "llega hoy" && items[0].Repo == local, items.Count.ToString());
        Check("y no lo anterior a la fecha pedida", (await news.ReadAsync(new[] { local }, DateTime.Now.AddMinutes(5))).Count == 0);
    }

    static async Task CleanupScenarios(GitRunner git)
    {
        Console.WriteLine("\nLimpiar ramas fusionadas");
        var repo = WorkRepo("limpiar");
        G(repo, "branch", "vieja");
        G(repo, "branch", "develop");
        G(repo, "switch", "-q", "-c", "pendiente");
        Commit(repo, "p.txt", "p\n", "sin fusionar");
        G(repo, "switch", "-q", "main");
        var merged = await new RefManager(git, repo).MergedBranchesAsync();
        Check("solo ofrece las fusionadas que no son principales", merged.Select(b => b.Name).SequenceEqual(new[] { "vieja" }), string.Join(",", merged.Select(b => b.Name)));
    }

    static async Task PendingScenarios(GitRunner git)
    {
        Console.WriteLine("\nPendiente al apagar");
        var origin = WorkRepo("apagar-origen");
        var repo = Path.Combine(_base, "apagar");
        G(_base, "clone", "-q", new Uri(origin).AbsoluteUri, repo);
        G(repo, "config", "user.name", "Test");
        G(repo, "config", "user.email", "test@example.invalid");
        var lonely = WorkRepo("apagar-sin-remoto");
        var all = new[] { repo, lonely, Path.Combine(_base, "no-existe") };
        var time = TimeSpan.FromSeconds(30);
        Check("sin nada pendiente no avisa (ni por los que no tienen remoto)", (await PendingCheck.RunAsync(git, all, true, time)).Count == 0);

        G(repo, "switch", "-q", "-c", "otra");
        Commit(repo, "n.txt", "n\n", "sin subir en otra rama");
        G(repo, "switch", "-q", "main");
        File.WriteAllText(Path.Combine(repo, "a.txt"), "a medias\n");
        var commits = await PendingCheck.RunAsync(git, all, false, time);
        Check("cuenta los commits sin subir de cualquier rama", commits.Count == 1 && commits[0] is { Unpushed: 1, Changes: 0 });
        var both = await PendingCheck.RunAsync(git, all, true, time);
        Check("los cambios sin commit solo si se piden", both[0].Changes == 1
              && PendingCheck.Reason(both) == "Quedan commits sin subir en 1 repositorio y cambios sin guardar en 1 repositorio.", PendingCheck.Reason(both));
        Check("dice en qué rama y qué archivo", both[0].Branches.Single() is { Branch: "otra", Count: 1 } && both[0].Files.Single() == "a.txt",
              string.Join("|", both[0].Files));

        var row = await new RepoUpdater(git, new AppSettings()).CheckAsync(repo);
        Check("la lista enseña lo mismo aunque sea un solo archivo", row.ChangedFiles.SequenceEqual(new[] { "a.txt" })
              && row.OtherUnpushed.Single().Branch == "otra" && row.HasPending && row.Warnings.Count == 0, string.Join(" · ", row.Notes));
    }

    static async Task ProtocolScenarios(GitRunner git)
    {
        Console.WriteLine("\nTemas");
        Check("automático sigue a Windows", Themes.Resolve(Themes.Auto, true).Key == Themes.DarkKey && Themes.Resolve(Themes.Auto, false).Key == Themes.Light);
        Check("un tema desconocido es el claro", Themes.Resolve("borrado", true).Key == Themes.Light);
        Check("cada tema tiene un color para cada estado", Themes.All.All(t => RowColors.All.All(c => t.RowDefault(c.Key).Length == 7)));
        var saved = new AppSettings { StatusColors = { ["Error"] = "#111111" }, ThemeColors = { ["nord"] = new() { ["Error"] = "#222222" } } }.Clone();
        Check("los colores cambiados van por tema", saved.ColorsOf(Themes.Light)["Error"] == "#111111" && saved.ColorsOf("nord")["Error"] == "#222222"
              && saved.ColorsOf(Themes.DarkKey).Count == 0);

        Console.WriteLine("\nActualizaciones");
        Check("compara versiones número a número", UpdateCheck.Compare("2.51.0.windows.2", "2.51.0.windows.1") > 0
              && UpdateCheck.Compare("10.0.10", "10.0.9") > 0 && UpdateCheck.Compare("2.51.0", "2.51.0.windows.0") == 0);
        Check("sin versión instalada o sin consulta no hay actualización",
              !new ProductVersion("x", null, "2.0").HasUpdate && !new ProductVersion("x", "1.0", null).HasUpdate && new ProductVersion("x", "1.0", "1.1").HasUpdate);

        Console.WriteLine("\nAvisos");
        var rows = new List<RepoResult> { new() { Path = @"C:\a\zeus", Status = RepoStatus.Error, Detail = "cambios <sin> guardar\nmás" },
            new() { Path = @"C:\a\web", Status = RepoStatus.UpToDate, Branch = "main", Ahead = 2 } };
        var run = RunRecord.From(rows, DateTime.Now, "manual");
        var cfg = new AppSettings();
        var notice = Notices.ForRun(run, rows, cfg)!;
        Check("resume, nombra el primer problema y pone los botones que tocan", notice.Body == "0 actualizados · 1 por subir · 1 con problemas\nzeus: cambios <sin> guardar"
              && string.Join(",", notice.Buttons) == "details,push,retry", notice.Body);
        Check("no avisa de tareas sin marcar ni con «nunca»", Notices.ForRun(RunRecord.From(rows, DateTime.Now, "comprobación"), rows, cfg) is null
              && Notices.ForRun(run, rows, new AppSettings { Notify = NotifyMode.Never }) is null);
        Check("«solo si hay algo que hacer» calla cuando no lo hay", Notices.ForRun(RunRecord.From(new List<RepoResult>(), DateTime.Now, "manual"), new List<RepoResult>(), cfg) is null);
#if FULL
        var xml = new Windows.Data.Xml.Dom.XmlDocument();
        xml.LoadXml(Notifier.ToastXml(notice, false));
        Check("el XML de la notificación es válido y lleva los botones", xml.GetElementsByTagName("action").Count == 3);
#endif

        Console.WriteLine("\nClaves SSH");
        var folder = Path.Combine(_base, "claves");
        var ssh = new SshKeys(folder, SshKeys.FindTools(git.Executable)!);
        var made = await ssh.GenerateAsync("id_prueba", "prueba@equipo", false);
        var key = ssh.List().SingleOrDefault();
        Check("crea la pareja de claves y la lista", made.Ok && key is { Name: "id_prueba", Type: "ed25519", Comment: "prueba@equipo" }, made.Message);
        var original = File.ReadAllText(Path.Combine(folder, "id_prueba"));
        Check("no sobrescribe una clave que ya existe", !(await ssh.GenerateAsync("id_prueba", "otra", false)).Ok && File.ReadAllText(Path.Combine(folder, "id_prueba")) == original);
        Check("rechaza nombres y servidores raros", new[] { "../x", "config", "a b", "-x", "x.pub" }.All(n => !SshKeys.IsValidName(n))
              && !SshKeys.IsValidHost("-oProxyCommand=x") && !SshKeys.IsValidHost("a b"));
        File.WriteAllText(ssh.ConfigPath, "Host otro\n    User yo");
        var added = ssh.AddHost("github.com", "git", "id_prueba");
        var config = File.ReadAllText(ssh.ConfigPath);
        Check("añade el servidor sin tocar lo que había", added.Ok && config.StartsWith("Host otro\n    User yo\n\nHost github.com\n") && config.Contains("IdentityFile ~/.ssh/id_prueba"), config);
        Check("no repite un servidor ya configurado", !ssh.AddHost("GitHub.com", "git", "id_prueba").Ok && File.ReadAllText(ssh.ConfigPath) == config);
        Check("interpreta las respuestas del servidor", SshKeys.Classify(1, "Hi ana! You've successfully authenticated") == SshTestResult.Ok
              && SshKeys.Classify(255, "git@github.com: Permission denied (publickey).") == SshTestResult.Denied
              && SshKeys.Classify(255, "Host key verification failed.") == SshTestResult.UnknownHost && SshKeys.Classify(255, "timeout") == SshTestResult.Failed);
        var own = ssh.SshFor("");
        var other = Path.Combine(folder, "otro ssh.exe");
        File.WriteAllText(other, "");
        var slashes = other.Replace('\\', '/');
        Check("prueba con el ssh que usa git", own == Path.Combine(SshKeys.FindTools(git.Executable)!, "ssh.exe")
              && ssh.SshFor($"\"{slashes}\" -o BatchMode=yes") == other && ssh.SshFor($"'/{slashes[0]}{slashes[2..^4]}' -v") == other
              && ssh.SshFor("ssh -i clave") == own && ssh.SshFor("C:/no/existe/ssh.exe") == own);

        Console.WriteLine("\nActualizador interno");
        var release = AppUpdate.Parse("""
            [{"tag_name":"v9.8.7","description":"Cosas","assets":{"links":[
            {"name":"GitUpdater.exe","url":"https://gitlab.com/a/b/GitUpdater.exe"},
            {"name":"raro.exe","url":"http://gitlab.com/a/raro.exe"},{"name":"otro.exe","url":"https://gitlab.com.ejemplo.invalid/otro.exe"}]}}]
            """)!;
        Check("lee la versión y solo admite descargas HTTPS de GitLab", release is { Version: "9.8.7", Notes: "Cosas" } && release.Files.Keys.SequenceEqual(new[] { "GitUpdater.exe" }));
        Check("sin versiones publicadas no hay nada que instalar", AppUpdate.Parse("[]") is null && AppUpdate.Parse("""[{"tag_name":"prueba"}]""") is null);
        var swap = Path.Combine(_base, "cambio");
        Directory.CreateDirectory(swap);
        var (current, next) = (Path.Combine(swap, "app.exe"), Path.Combine(swap, "nueva.exe"));
        File.WriteAllText(current, "vieja");
        File.WriteAllText(next, "nueva");
        var sum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(next))).ToLowerInvariant();
        Check("comprueba la huella publicada", AppUpdate.HashFor($"{sum}  nueva.exe\n", "nueva.exe") == sum && AppUpdate.Matches(next, sum)
              && !AppUpdate.Matches(current, sum) && AppUpdate.HashFor($"{sum}  otra.exe", "nueva.exe") is null);
        AppUpdate.Swap(current, next);
        Check("sustituye el programa y guarda el anterior", File.ReadAllText(current) == "nueva" && File.ReadAllText(AppUpdate.OldCopy(current)) == "vieja");
        var failed = false;
        try { AppUpdate.Swap(current, Path.Combine(swap, "no-existe.exe")); } catch (IOException) { failed = true; }
        Check("si no se puede sustituir, lo deja como estaba", failed && File.ReadAllText(current) == "nueva");

        Console.WriteLine("\nHTTPS y SSH");
        Check("de HTTPS a SSH", RemoteUrl.ChangeProtocol("https://yo@gitlab.com/grupo/sub/repo", true) == "git@gitlab.com:grupo/sub/repo.git");
        Check("de SSH a HTTPS", RemoteUrl.ChangeProtocol("git@github.com:ana/web.git", false) == "https://github.com/ana/web.git"
              && RemoteUrl.ChangeProtocol("ssh://git@github.com/ana/web", false) == "https://github.com/ana/web.git");
        Check("no toca lo que ya está, carpetas, puertos ni alias", new[] { "git@github.com:a/b.git", @"C:\repos\a", "https://servidor.local:8443/a/b" }
              .All(u => RemoteUrl.ChangeProtocol(u, true) is null) && RemoteUrl.ChangeProtocol("git@github-trabajo:a/b.git", false) is null);

        var origin = WorkRepo("protocolo-origen");
        var repo = Path.Combine(_base, "protocolo");
        G(_base, "clone", "-q", new Uri(origin).AbsoluteUri, repo);
        var setup = new RepoSetup(git);
        var bad = await setup.ChangeRemoteAsync(repo, "origin", new Uri(Path.Combine(_base, "no-existe")).AbsoluteUri);
        Check("si la dirección nueva falla no se cambia", !bad.Ok && (await setup.GetRemoteAsync(repo))?.Url == new Uri(origin).AbsoluteUri);
        var good = await setup.ChangeRemoteAsync(repo, "origin", origin);
        Check("si responde, se cambia", good.Ok && (await setup.GetRemoteAsync(repo))?.Url == origin, good.Message);
    }

    static async Task MonitorScenarios(GitRunner git)
    {
        Console.WriteLine("\nVigilar lo pendiente");
        var origin = WorkRepo("vigilar-origen");
        var repo = Path.Combine(_base, "vigilar");
        G(_base, "clone", "-q", new Uri(origin).AbsoluteUri, repo);
        G(repo, "config", "user.name", "Test");
        G(repo, "config", "user.email", "test@example.invalid");

        using var monitor = new PendingMonitor(() => git);
        monitor.Configure(new[] { repo }, enabled: true, includeChanges: false);
        await monitor.RefreshAsync();
        Check("al principio no hay nada", monitor.Current.Count == 0);

        Commit(repo, "n.txt", "n\n", "recién hecho");
        for (var i = 0; i < 100 && monitor.Current.Count == 0; i++) await Task.Delay(100);
        Check("un commit se detecta solo, sin esperar al turno de cada minuto", monitor.Current.Count == 1);

        monitor.Freeze();
        G(repo, "push", "-q", "origin", "HEAD:subida");
        await monitor.RefreshAsync();
        Check("durante el apagado no vuelve a ejecutar git y conserva lo último", monitor.Current.Count == 1);
        monitor.Resume();
        for (var i = 0; i < 100 && monitor.Current.Count > 0; i++) await Task.Delay(100);
        Check("si se cancela el apagado, se pone al día", monitor.Current.Count == 0);
    }

    static async Task NewBranchScenarios(GitRunner git)
    {
        Console.WriteLine("\nRamas nuevas en el servidor");
        var origin = WorkRepo("ramas-origen");
        G(origin, "branch", "de-antes");
        var repo = Path.Combine(_base, "ramas-nuevas");
        G(_base, "clone", "-q", new Uri(origin).AbsoluteUri, repo);
        var updater = new RepoUpdater(git, new AppSettings());
        static string News(RepoResult r) => r.Warnings.FirstOrDefault(w => w.Contains("en el servidor")) ?? "";

        var r = await updater.CheckAsync(repo);
        Check("las que ya venían al clonar no son nuevas", News(r) == "", News(r));

        G(origin, "branch", "feature/otra");
        r = await updater.CheckAsync(repo);
        bool Has() => G(repo, "branch", "--list", "feature/otra").Contains("feature/otra");
        Check("comprobar avisa de la rama que aparece, sin crearla", News(r) == "Rama nueva en el servidor: feature/otra" && !Has(), News(r));

        r = await updater.UpdateAsync(repo);
        Check("actualizar la crea siguiendo a la remota y lo dice", Has() && G(repo, "config", "branch.feature/otra.merge").Contains("refs/heads/feature/otra")
              && r.Warnings.Contains("Rama nueva descargada: feature/otra"), string.Join(" | ", r.Warnings));
        Check("sin cambiar de rama", G(repo, "branch", "--show-current").Trim() == "main");

        G(origin, "switch", "-q", "feature/otra");
        Commit(origin, "f.txt", "f\n", "sigue avanzando");
        G(origin, "switch", "-q", "main");
        await updater.UpdateAsync(repo);
        Check("la mantiene al día", G(repo, "rev-parse", "feature/otra") == G(origin, "rev-parse", "feature/otra"));

        G(repo, "branch", "-q", "-D", "feature/otra");
        r = await updater.UpdateAsync(repo);
        Check("si la borras no la vuelve a crear", !Has());

        G(origin, "branch", "otra-mas");
        r = await new RepoUpdater(git, new AppSettings { DownloadNewBranches = false }).UpdateAsync(repo);
        Check("desactivado, solo avisa", News(r) == "Rama nueva en el servidor: otra-mas" && G(repo, "branch", "--list", "otra-mas").Trim() == "", News(r));
    }

    static async Task DiffScenarios(GitRunner git)
    {
        Console.WriteLine("\nVer cambios");
        var repo = WorkRepo("diff");
        var diffs = new DiffReader(git, repo);
        Check("sin cambios lo dice", (await diffs.WorkingAsync()).StartsWith("No hay cambios"));
        File.WriteAllText(Path.Combine(repo, "a.txt"), "dos\n");
        File.WriteAllText(Path.Combine(repo, "nuevo ñ.txt"), "recién creado\n");
        var text = await diffs.WorkingAsync();
        Check("enseña lo modificado y lo nuevo", text.Contains("-uno") && text.Contains("+dos") && text.Contains("+recién creado"), text);
        var one = await diffs.WorkingAsync(new[] { "a.txt" });
        Check("se puede pedir un solo archivo", one.Contains("+dos") && !one.Contains("recién"), one);
        var commit = await diffs.CommitAsync(G(repo, "rev-parse", "HEAD"));
        Check("enseña los cambios de un commit", commit.Contains("+uno"), commit);
        Check("colorea el diff escapando las llaves", DiffReader.ToRtf("+{x}").Contains(@"\cf2\highlight5 +\{x\}"));
    }
}
