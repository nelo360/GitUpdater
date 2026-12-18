using GitUpdater.Core;

static partial class Tests
{
    static async Task CommitScenarios(GitRunner git)
    {
        Console.WriteLine("\nDetalle de commits");
        var repo = Path.Combine(_base, "detalle");
        G(_base, "init", "-q", "-b", "main", repo);
        Commit(repo, "a.txt", "uno\ndos\n", "primero");
        Commit(repo, "a.txt", "uno\n-- tres\n", "segundo\n\ncon cuerpo");
        G(repo, "tag", "v1");

        var reader = new CommitInspector(git, repo);
        var d = await reader.ReadAsync("HEAD");
        Check("lee asunto y mensaje completo", d.Subject == "segundo" && d.Message.Contains("con cuerpo"), d.Message);
        Check("cuenta las líneas por archivo", d.Files is [{ Path: "a.txt", Added: 1, Removed: 1 }]);
        Check("dice en qué ramas y tags está", d.Branches.Contains("main") && d.Tags.Contains("v1"));
        Check("sin remoto no dice si está subido", d.Pushed is null);
        var rejected = false;
        try { await reader.ReadAsync("--output=x"); } catch (InvalidOperationException) { rejected = true; }
        Check("un commit que parece opción se rechaza", rejected);
    }
}
