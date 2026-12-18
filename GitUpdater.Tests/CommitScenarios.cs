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
        Commit(repo, "b.txt", "b\n", "tercero");
        G(repo, "tag", "-a", "-m", "Segunda entrega", "v2");
        var tags = new TagInspector(git, repo);
        var t = await tags.ReadAsync("v2");
        Check("lee un tag anotado y lo que entra desde el anterior", t is { Annotated: true, Previous: "v1", Message: "Segunda entrega" } && t.Commits.Count == 1, $"{t.Previous} {t.Commits.Count} {t.Message}");
        var first = await tags.ReadAsync("v1");
        Check("un tag sin anotar no toma el mensaje del commit", first is { Annotated: false, Message: "", Previous: null } && first.Commits.Count == 2);
        Check("sin remoto no dice si el tag está subido", await tags.IsPushedAsync("v2") is null);
        var rejected = false;
        try { await reader.ReadAsync("--output=x"); } catch (InvalidOperationException) { rejected = true; }
        Check("un commit que parece opción se rechaza", rejected);
    }
}
