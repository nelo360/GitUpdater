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
        await DiffScenarios(git);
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
