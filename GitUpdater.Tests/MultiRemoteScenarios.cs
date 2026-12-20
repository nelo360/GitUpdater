using GitUpdater.Core;

static partial class Tests
{
    static async Task MultiRemoteScenarios(GitRunner git)
    {
        Console.WriteLine("\nVarios remotos");
        var names = RepoNames.Of(new[] { @"C:\a\uno", @"C:\clientes\web", @"C:\personal\web\" });
        Check("el nombre es el de la carpeta, y si se repite se añade la que lo contiene",
            names.Values.SequenceEqual(new[] { "uno", "web (clientes)", "web (personal)" }), string.Join(", ", names.Values));

        var settings = new AppSettings();
        var updater = new RepoUpdater(git, settings);
        var setup = new RepoSetup(git);
        var root = Path.Combine(_base, "varios");
        Directory.CreateDirectory(root);
        var main = Path.Combine(root, "principal.git");
        var mirror = Path.Combine(root, "espejo.git");
        var repo = Path.Combine(root, "trabajo");
        G(root, "init", "-q", "--bare", "-b", "main", main);
        G(root, "init", "-q", "--bare", "-b", "main", mirror);
        G(root, "init", "-q", "-b", "main", repo);
        void Change(string name) { File.WriteAllText(Path.Combine(repo, name), name); G(repo, "add", "-A"); G(repo, "commit", "-q", "-m", name); }
        Change("uno");
        G(repo, "remote", "add", "origin", main);
        G(repo, "push", "-q", "-u", "origin", "main");

        var r = await updater.CheckAsync(repo);
        Check("con un solo remoto no se enseña nada más", r.Remotes.Count == 0 && !r.CanPush);

        // Por orden alfabético «espejo» va antes que «origin»: el principal tiene que seguir siendo el que sigue la rama.
        var o = await setup.SetRemoteAsync(repo, "espejo", mirror, fetch: true, pushFirst: false);
        Check("añadir un segundo remoto no cambia el que sigue la rama", o.Ok && G(repo, "rev-parse", "--abbrev-ref", "@{upstream}") == "origin/main", o.Message);
        Check("el remoto que se ofrece editar es el principal", await setup.GetRemoteAsync(repo) is { Name: "origin" });

        r = await updater.CheckAsync(repo);
        Check("detecta los dos, el principal primero", r.Remotes.Select(x => x.Name).SequenceEqual(new[] { "origin", "espejo" }) && r.Remotes[0].Primary,
            string.Join(",", r.Remotes.Select(x => x.Name)));
        Check("un remoto sin la rama no se marca solo", r.Remotes is [_, { Published: false, Included: false }] && !r.CanPush, r.StateLabel);

        o = await setup.SetRemoteAsync(repo, "espejo", mirror, fetch: true, pushFirst: true);
        Check("subir a un secundario no le pasa la rama", o.Ok && G(repo, "rev-parse", "--abbrev-ref", "@{upstream}") == "origin/main"
            && G(mirror, "rev-parse", "main") == G(repo, "rev-parse", "HEAD"), o.Message);

        Change("dos");
        G(repo, "push", "-q");
        r = await updater.CheckAsync(repo);
        Check("el secundario atrasado cuenta como por subir", r.CanPush && r.Ahead == 0 && r.StateLabel == "Por subir a espejo", r.StateLabel);
        Check("y dice cuánto le falta", r.Remotes[1] is { Ahead: 1, Behind: 0, Summary: "1 por subir" }, r.Remotes[1].Summary);
        Check("se pueden listar los commits que le faltan", (await Remotes.CommitsForAsync(git, repo, "espejo", "main")) is [var line] && line.Contains("dos"));

        settings.PushRemotes[Remotes.Key(repo, "espejo")] = false;
        r = await updater.CheckAsync(repo);
        Check("un remoto desmarcado no cuenta", !r.CanPush && r.StateLabel == "Al día", r.StateLabel);
        settings.PushRemotes.Clear();

        Change("tres");
        o = await updater.PushToAsync(repo, new[] { "origin", "espejo" });
        Check("sube a todos de una vez", o.Ok && G(main, "rev-parse", "main") == G(repo, "rev-parse", "HEAD") && G(mirror, "rev-parse", "main") == G(repo, "rev-parse", "HEAD"), o.Message);
        Check("sin ninguno marcado no sube", !(await updater.PushToAsync(repo, Array.Empty<string>())).Ok);

        G(repo, "remote", "set-url", "espejo", Path.Combine(root, "no-existe.git"));
        Change("cuatro");
        o = await updater.PushToAsync(repo, new[] { "origin", "espejo" });
        Check("si uno falla, los demás suben y se dice cuál", !o.Ok && o.Message.Contains("espejo:") && G(main, "rev-parse", "main") == G(repo, "rev-parse", "HEAD"), o.Message);
        r = await updater.CheckAsync(repo);
        Check("un secundario inaccesible no estropea la comprobación", r.Status == RepoStatus.UpToDate && r.Remotes[1].Unreachable, $"{r.Status} {r.Detail}");

        o = await setup.RemoveRemoteAsync(repo, "espejo");
        Check("quita un remoto", o.Ok && G(repo, "remote") == "origin", o.Message);
    }
}
