using GitUpdater.Core;

static partial class Tests
{
    static async Task BrowseScenarios(GitRunner git)
    {
        Console.WriteLine("\nHistorial y README");
        var origin = Path.Combine(_base, "explorar.git");
        var author = Path.Combine(_base, "explorar-autor");
        G(_base, "init", "-q", "--bare", "-b", "main", origin);
        G(origin, "config", "uploadpack.allowFilter", "true");
        G(_base, "clone", "-q", origin, author);
        G(author, "checkout", "-q", "-b", "main");
        Commit(author, "README.md", "# Título\n\ntexto\n", "primero");
        G(author, "push", "-q", "-u", "origin", "main");
        var local = Clone("z-explorar", from: origin);
        Commit(author, "nuevo.txt", "n\n", "segundo, aún sin bajar");
        G(author, "push", "-q");
        var head = G(local, "rev-parse", "HEAD");

        var mine = RepoBrowser.Local(git, local);
        var refreshed = await mine.RefreshAsync();
        var branches = await mine.BranchesAsync();
        Check("la primera rama es la remota que se sigue", refreshed.Ok && branches.FirstOrDefault() == "origin/main", string.Join(",", branches));
        var history = await mine.HistoryAsync("origin/main");
        Check("enseña los commits del remoto sin bajarlos", history.Count == 2 && history[0].Subject == "segundo, aún sin bajar" && G(local, "rev-parse", "HEAD") == head);
        var detail = await mine.CommitDetailAsync(history[0].Hash);
        Check("el detalle lista los archivos cambiados", detail.Contains("nuevo.txt") && detail.Contains("segundo, aún sin bajar"), detail);
        var readme = await mine.ReadmeAsync("origin/main");
        Check("lee el README", readme?.Name == "README.md" && readme.Text.Contains("# Título"), readme?.Text);

        var url = new Uri(origin).AbsoluteUri;
        var remote = RepoBrowser.Remote(git, url);
        var cloned = await remote.RefreshAsync();
        Check("explora una dirección sin clonarla en las carpetas", cloned.Ok && remote.Folder.StartsWith(RepoBrowser.CacheRoot), cloned.Message);
        Check("y lee su historial y su README", (await remote.HistoryAsync((await remote.BranchesAsync())[0])).Count == 2
                                                && (await remote.ReadmeAsync("main"))?.Text.Contains("texto") == true);
        Commit(author, "otro.txt", "o\n", "tercero");
        G(author, "push", "-q");
        await remote.RefreshAsync();
        Check("al volver a consultar trae lo nuevo", (await remote.HistoryAsync("main")).Count == 3);

        var missing = RepoBrowser.Remote(git, new Uri(Path.Combine(_base, "no-hay.git")).AbsoluteUri);
        Check("una dirección que no existe falla y no deja restos", !(await missing.RefreshAsync()).Ok && !Directory.Exists(missing.Folder));

        var updater = new RepoUpdater(git, new AppSettings());
        Check("sin ningún push no hay fecha", (await updater.CheckAsync(local)).PushedAt is null);
        Commit(author, "subido.txt", "s\n", "cuarto");
        G(author, "push", "-q");
        var pushed = (await updater.CheckAsync(author)).PushedAt;
        Check("lee del reflog la fecha del último push", pushed is { } p && (DateTime.Now - p).Duration() < TimeSpan.FromMinutes(2), pushed?.ToString());

        var none = await updater.CheckAsync(author);
        Check("lee el último commit y no hay tag", none.LastCommitSubject == "cuarto" && none.LastCommitAt is { } at && (DateTime.Now - at).Duration() < TimeSpan.FromMinutes(2) && none.LastTag == "", none.LastCommitSubject + "|" + none.LastTag);
        G(author, "tag", "v1.2.3");
        Commit(author, "despues.txt", "d\n", "quinto");
        var tagged = await updater.CheckAsync(author);
        Check("y el último tag que alcanza la rama", tagged.LastTag == "v1.2.3" && tagged.LastCommitSubject == "quinto", tagged.LastTag);

        Commit(author, "grande.txt", new string('x', 200_000), "sexto");
        GitResult sent;
        RepoActivity.State? during;
        using (RepoActivity.Begin(author, "Subiendo"))
        {
            sent = await git.RunAsync(author, new[] { "push" });
            during = RepoActivity.Get(author);
        }
        Check("al subir, git cuenta el avance", sent.Ok && during is { Percent: 100, Waiting: false }, $"{during} {sent.Message}");
        Check("y esas líneas no ensucian el mensaje", !sent.Message.Contains('%'), sent.Message);
        Check("al terminar ya no figura en marcha", RepoActivity.Get(author) is null);
        RepoActivity.Queue(author);
        Check("un repositorio en cola sale en espera", RepoActivity.Get(author)?.Text == "En espera");
        RepoActivity.ClearQueued();
        Check("y deja de estarlo al acabar la ejecución", RepoActivity.Get(author) is null);

        var rtf = MarkdownRtf.Convert("# A {b}\n\n**negrita** `x\\y` [web](https://example.com) <img src=x>\n\n```\n{\n```\n");
        Check("convierte el Markdown escapando las llaves", rtf.Contains(@"A \{b\}") && rtf.Contains(@"{\b negrita}") && rtf.Contains("https://example.com") && !rtf.Contains("<img"), rtf);
    }
}
