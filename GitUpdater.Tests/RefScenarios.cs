using GitUpdater.Core;

static partial class Tests
{
    static async Task BranchRowScenarios(GitRunner git)
    {
        var origin = Path.Combine(_base, "filas.git");
        var repo = Path.Combine(_base, "filas-local");
        G(_base, "init", "-q", "--bare", "-b", "main", origin);
        G(_base, "clone", "-q", origin, repo);
        G(repo, "checkout", "-q", "-b", "main");
        Commit(repo, "a.txt", "a\n", "base");
        G(repo, "push", "-q", "-u", "origin", "main");
        foreach (var name in new[] { "igual", "atrasada", "divergida", "borrada", "lejana" })
        {
            G(repo, "switch", "-q", "-c", name, "main");
            Commit(repo, name + ".txt", "1\n", "crea " + name);
            G(repo, "push", "-q", "-u", "origin", name);
        }
        G(repo, "switch", "-q", "atrasada");
        Commit(repo, "atrasada.txt", "2\n", "segundo de atrasada");
        G(repo, "push", "-q");
        G(repo, "reset", "-q", "--hard", "HEAD~1");
        G(repo, "switch", "-q", "divergida");
        Commit(repo, "divergida.txt", "2\n", "en el servidor");
        G(repo, "push", "-q");
        G(repo, "reset", "-q", "--hard", "HEAD~1");
        Commit(repo, "divergida.txt", "3\n", "en el equipo");
        G(repo, "switch", "-q", "main");
        Commit(repo, "a.txt", "b\n", "sin subir");
        G(repo, "branch", "-q", "-D", "lejana");
        G(repo, "push", "-q", "origin", "--delete", "borrada");
        G(repo, "branch", "-q", "solo-pc");
        G(repo, "branch", "-q", "--track", "otro-nombre", "origin/igual");

        var m = new RefManager(git, repo);
        var rows = await m.BranchRowsAsync();
        BranchRow Row(string name) => rows.Single(r => r.Name == name);
        string Show(string name) => $"{Row(name).Where} | {Row(name).State}";
        Check("cada rama sale una sola vez", rows.Count == 8 && rows.Select(r => r.Name).Distinct().Count() == 8, string.Join(", ", rows.Select(r => r.Name)));
        Check("con commits sin subir", Show("main") == "PC y servidor | ↑ 1 por subir" && Row("main").Current && Row("main").Newest.Subject == "sin subir", Show("main"));
        Check("al día", Show("igual") == "PC y servidor | Al día", Show("igual"));
        Check("atrasada: enseña y usa lo del servidor", Show("atrasada") == "PC y servidor | ↓ 1 por bajar"
            && Row("atrasada").Source.Full == "origin/atrasada", Show("atrasada"));
        Check("divergida: usa la del equipo", Show("divergida") == "PC y servidor | ↑ 1 ↓ 1, han divergido" && Row("divergida").Source.Full == "divergida", Show("divergida"));
        Check("borrada en el servidor", Show("borrada") == "Solo en tu PC | Borrada en el servidor", Show("borrada"));
        Check("nunca subida", Show("solo-pc") == "Solo en tu PC | Sin subir nunca", Show("solo-pc"));
        Check("solo en el servidor, al final", Show("lejana") == "Solo en el servidor | Sin descargar" && rows[^1].Name == "lejana", Show("lejana"));
        Check("si sigue a otra con distinto nombre, lo dice", Row("otro-nombre").State == "Al día (origin/igual)", Row("otro-nombre").State);
        Check("sabe cuándo se consultó el servidor", await m.LastFetchAsync() is null && (await m.FetchAsync()).Ok && await m.LastFetchAsync() is not null);
    }

    static async Task RepoInfoScenarios(GitRunner git)
    {
        var repo = Path.Combine(_base, "info");
        G(_base, "init", "-q", "-b", "main", repo);
        Commit(repo, "a.txt", "a\n", "uno");
        Commit(repo, "b.txt", "b\n", "dos");
        Commit(repo, ".gitattributes", "*.bin filter=lfs\n", "lfs");
        G(repo, "remote", "add", "origin", "https://ana:secreto@gitlab.com/ana/info.git");
        G(repo, "remote", "add", "github", "git@github.com:ana/info.git");
        G(repo, "gc", "-q"); // en Windows git cuenta como 0 los objetos sueltos muy pequeños
        var d = await RepoInfo.ReadAsync(git, repo);
        Check("información: remotos sin la contraseña", d.Remotes.Count == 2 && d.Remotes[0] is { Name: "origin", Server: "GitLab", Protocol: "HTTPS", Primary: true }
            && d.Remotes[0].Url == "https://gitlab.com/ana/info.git" && d.Remotes[0].Web == "https://gitlab.com/ana/info"
            && d.Remotes[1] is { Server: "GitHub", Protocol: "SSH" }, string.Join(" | ", d.Remotes));
        Check("información: commits, autores, fechas y LFS", d.Commits == 3 && d.Authors.Count == 1 && d.Authors[0].StartsWith("3\t")
            && d.First <= d.Last && d.First is not null && d.SizeBytes > 0 && d.Lfs && d.Submodules == 0, d.ToString());

        Check("información: resumen de un remoto", RepoInfo.Describe(d.Remotes[0], Visibility.Private) == "GitLab · ana/info · 🔒 Privado · HTTPS"
            && RepoInfo.Describe(d.Remotes[1], null) == "GitHub · ana/info · comprobando… · SSH", RepoInfo.Describe(d.Remotes[1], null));

        var requests = new System.Collections.Concurrent.ConcurrentBag<string>();
        var refs = System.Text.Encoding.ASCII.GetBytes("1111111111111111111111111111111111111111\trefs/heads/main\n");
        using var server = new ExtraScenarios.MiniHttp(request =>
        {
            requests.Add(request);
            if (request.StartsWith("GET /publico.git/info/refs")) return (200, "Content-Type: text/plain\r\n", refs);
            if (request.StartsWith("GET /publico.git/HEAD")) return (200, "", System.Text.Encoding.ASCII.GetBytes("ref: refs/heads/main\n"));
            if (request.StartsWith("GET /privado.git/")) return (401, "WWW-Authenticate: Basic realm=\"prueba\"\r\n", Array.Empty<byte>());
            return (404, "", Array.Empty<byte>());
        });
        var url = $"http://127.0.0.1:{server.Port}/";
        var open = await RepoInfo.VisibilityAsync(git, url + "publico.git");
        var closed = await RepoInfo.VisibilityAsync(git, $"http://ana:secreto@127.0.0.1:{server.Port}/privado.git");
        Check("si el servidor responde sin contraseña, es público", open == Visibility.Public, open.ToString());
        Check("si pide iniciar sesión, privado", closed == Visibility.Private, closed.ToString());
        Check("y nunca se le manda ninguna credencial", requests.All(r => !r.Contains("Authorization:")));
        Check("si no responde eso, no se adivina", await RepoInfo.VisibilityAsync(git, url + "nada.git") == Visibility.Unknown
            && await RepoInfo.VisibilityAsync(git, repo) == Visibility.Unknown);
        var asked = requests.Count;
        Check("la respuesta se recuerda", await RepoInfo.VisibilityAsync(git, url + "publico.git") == Visibility.Public && requests.Count == asked);
        Check("salvo que se pida otra vez", await RepoInfo.VisibilityAsync(git, url + "publico.git", refresh: true) == Visibility.Public && requests.Count > asked);
    }

    static async Task RefScenarios(GitRunner git)
    {
        Console.WriteLine("\nRamas y tags");
        var origin = Path.Combine(_base, "refs.git");
        var repo = Path.Combine(_base, "refs-local");
        G(_base, "init", "-q", "--bare", "-b", "main", origin);
        G(_base, "clone", "-q", origin, repo);
        G(repo, "checkout", "-q", "-b", "main");
        Commit(repo, "a.txt", "a\n", "base");
        G(repo, "push", "-q", "-u", "origin", "main");
        var m = new RefManager(git, repo);
        bool Server(string r) => GitOk(origin, "rev-parse", "--verify", "--quiet", r);

        Check("crea una rama sin cambiar a ella", (await m.CreateBranchAsync("uno", "main", false)).Ok && G(repo, "branch", "--show-current") == "main");
        Check("rechaza un nombre no válido", !(await m.CreateBranchAsync("mal nombre", "main", false)).Ok && !(await m.CreateBranchAsync("-f", "main", false)).Ok);
        Check("rechaza un origen que no existe", !(await m.CreateBranchAsync("dos", "no-hay", false)).Ok);
        Check("sube la rama", (await m.PushBranchAsync("uno", "origin")).Ok && Server("refs/heads/uno"));
        G(repo, "branch", "-q", "-D", "uno");
        var back = await m.CreateBranchAsync("uno", "origin/uno", false);
        Check("clonar una rama remota la deja enlazada", back.Ok && (await m.BranchesAsync()).Any(b => b.Full == "uno" && b.Upstream == "origin/uno"), back.Message);
        Check("la lista distingue locales y remotas", (await m.BranchesAsync()).Any(b => b.Remote == "origin" && b.Name == "uno"));
        await BranchRowScenarios(git);
        await RepoInfoScenarios(git);
        Check("borra la rama del servidor", (await m.DeleteRemoteBranchAsync("origin", "uno")).Ok && !Server("refs/heads/uno"));

        await m.CreateBranchAsync("tres", "main", true);
        Commit(repo, "t.txt", "t\n", "solo en tres");
        await m.SwitchAsync("main");
        var refused = await m.DeleteBranchAsync("tres", false);
        Check("no borra sin forzar una rama sin fusionar", !refused.Ok && refused.NotMerged, refused.Message);
        Check("forzando sí", (await m.DeleteBranchAsync("tres", true)).Ok && !GitOk(repo, "rev-parse", "--verify", "tres"));

        Check("crea un tag anotado y lo sube", (await m.CreateTagAsync("v1", "main", "versión 1", "origin")).Ok && Server("refs/tags/v1"));
        Check("clona un tag apuntando al commit", (await m.CreateTagAsync("v1-copia", "v1", "", null)).Ok
              && G(repo, "cat-file", "-t", "v1-copia") == "commit");
        var server = await m.RemoteTagsAsync("origin");
        Check("sabe qué tags están en el servidor", server is not null && server.Contains("v1") && !server.Contains("v1-copia"));
        Check("lista los tags", (await m.TagsAsync()).Select(t => t.Name).OrderBy(n => n).SequenceEqual(new[] { "v1", "v1-copia" }));
        Check("borra el tag aquí y en el servidor", (await m.DeleteRemoteTagAsync("origin", "v1")).Ok && (await m.DeleteTagAsync("v1")).Ok
              && !Server("refs/tags/v1") && !GitOk(repo, "rev-parse", "--verify", "v1"));
    }
}
