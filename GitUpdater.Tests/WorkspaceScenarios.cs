using System.Text;
using GitUpdater.Core;

static partial class Tests
{
    static async Task WorkspaceScenarios(GitRunner git)
    {
        Console.WriteLine("\nExplorador: archivos, commit por bloques y búsqueda");
        var root = Path.Combine(_base, "explorador");
        Directory.CreateDirectory(root);

        // Abrir y guardar sin alterar lo que no se toca
        var file = Path.Combine(root, "t.txt");
        foreach (var (name, bytes) in new (string, byte[])[]
                 {
                     ("UTF-8", Encoding.UTF8.GetBytes("añadir\r\nfin\n")),
                     ("UTF-8 con BOM", new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("ñ\n")).ToArray()),
                     ("UTF-16", new byte[] { 0xFF, 0xFE, (byte)'a', 0, (byte)'\n', 0 }),
                     ("Windows-1252", new byte[] { (byte)'a', 0xF1, 0x80, 0x81, (byte)'\r', (byte)'\n' }),
                 })
        {
            File.WriteAllBytes(file, bytes);
            var doc = TextFile.Load(file);
            doc.Save(file, doc.Text);
            Check($"abrir y guardar deja igual un archivo {name}", doc.ReadOnlyReason is null && File.ReadAllBytes(file).SequenceEqual(bytes), doc.EncodingName);
        }
        File.WriteAllBytes(file, new byte[] { 1, 0, 2 });
        Check("un binario se abre solo para leer", TextFile.Load(file).ReadOnlyReason is not null);
        File.WriteAllText(file, "uno\n");
        var loaded = TextFile.Load(file);
        File.WriteAllText(file, "dos\n");
        Check("se nota que otro programa lo ha cambiado", loaded.ChangedOnDisk(file));

        // Commit por bloques
        var repo = Path.Combine(root, "repo");
        G(root, "init", "-q", "-b", "main", repo);
        var lines = Enumerable.Range(1, 30).Select(n => $"línea {n}").ToArray();
        string Join() => string.Join("\r\n", lines) + "\r\n";
        File.WriteAllText(Path.Combine(repo, "a.txt"), Join());
        File.WriteAllText(Path.Combine(repo, "b.txt"), "b\n");
        File.WriteAllText(Path.Combine(repo, "c.txt"), "c\n");
        G(repo, "add", "-A"); G(repo, "commit", "-q", "-m", "base");

        lines[1] = "cambio arriba"; lines[27] = "cambio abajo";
        File.WriteAllText(Path.Combine(repo, "a.txt"), Join());
        File.WriteAllText(Path.Combine(repo, "b.txt"), "b preparado\n");
        G(repo, "add", "b.txt"); // preparado a mano: no se ha de incluir ni perder
        File.WriteAllText(Path.Combine(repo, "nuevo.txt"), "nuevo\n");
        File.Delete(Path.Combine(repo, "c.txt"));

        var w = new Workspace(git, repo);
        var changes = await w.ChangesAsync();
        FileChange Of(string p) => changes.Single(c => c.Path == p);
        var patch = await w.PatchAsync(Of("a.txt"));
        Check("un archivo con dos zonas cambiadas sale en dos bloques", patch?.Hunks.Count == 2, patch?.Hunks.Count.ToString());
        Check("un archivo nuevo va entero", await w.PatchAsync(Of("nuevo.txt")) is null);
        var diff = await w.CompareWithHeadAsync(Of("a.txt"), "a.txt");
        Check("se compara el archivo entero con el último commit", diff.Rows.Count == 30 && diff.Rows.Count(r => r.Kind == DiffKind.Changed) == 2, $"{diff.Rows.Count} {diff.Note}");

        var o = await w.CommitAsync(new[] { Of("nuevo.txt"), Of("c.txt") }, new[] { (patch!, (IReadOnlyList<int>)new[] { 1 }) }, "parcial");
        var saved = G(repo, "show", "HEAD:a.txt");
        Check("el commit lleva solo el bloque elegido", o.Ok && saved.Contains("cambio abajo") && !saved.Contains("cambio arriba"), o.Message);
        Check("y los archivos marcados, también el borrado", G(repo, "show", "--name-status", "--format=", "HEAD").Replace("\r", "").Split('\n').OrderBy(x => x).SequenceEqual(new[] { "A\tnuevo.txt", "D\tc.txt", "M\ta.txt" }),
            G(repo, "show", "--name-status", "--format=", "HEAD"));
        Check("el archivo en disco conserva el bloque sin guardar", File.ReadAllText(Path.Combine(repo, "a.txt")) == Join());
        var after = (await w.ChangesAsync()).Select(c => c.ToString()).OrderBy(x => x).ToArray();
        Check("queda pendiente lo que no se incluyó, y lo preparado sigue preparado", after.SequenceEqual(new[] { " M a.txt", "M  b.txt" }), string.Join("|", after));
        Check("sin nada marcado no hace commit", !(await w.CommitAsync(Array.Empty<FileChange>(), Array.Empty<(FilePatch, IReadOnlyList<int>)>(), "x")).Ok);

        var hits = await w.SearchAsync("CAMBIO");
        Check("busca en todo el repositorio sin distinguir mayúsculas", hits.Count == 2 && hits.All(h => h.Path == "a.txt") && hits[0].Line == 2, $"{hits.Count}");
        Check("sin coincidencias no falla", (await w.SearchAsync("no-está-en-ningún-sitio")).Count == 0);
    }
}
