using GitUpdater.Core;

static partial class Tests
{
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
