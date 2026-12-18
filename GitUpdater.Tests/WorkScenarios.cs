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
        await CommitSelectionScenarios(git);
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
