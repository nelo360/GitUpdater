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

        var head = await w.HeadFileAsync(Of("b.txt"), "b.txt");
        Check("saca el archivo como está en el último commit", head is not null && head.Text == G(repo, "show", "HEAD:b.txt") + head.Text[head.Text.TrimEnd().Length..], head?.Text);
        Check("lo que no está en el último commit no sale", await w.HeadFileAsync(null, "no-existe.txt") is null);

        await CopyBlocksScenarios(git);

        var cases = new (string Url, string Server)[]
        {
            ("https://github.com/a/b.git", "GitHub"), ("git@gitlab.com:a/b.git", "GitLab"), ("ssh://git@ssh.github.com:443/a/b", "GitHub"),
            ("https://usuario:clave@bitbucket.org/a/b", "Bitbucket"), ("git@ssh.dev.azure.com:v3/o/p/r", "Azure DevOps"),
            ("https://git.miempresa.es:8443/a/b", "git.miempresa.es"), ("trabajo:a/b.git", "trabajo"), (@"C:\repos\b.git", "carpeta local"),
            (@"\\servidor\repos\b", "carpeta local"), ("../otro", "carpeta local"), ("file:///c:/b.git", "carpeta local"),
        };
        var wrong = cases.Where(c => RemoteUrl.Server(c.Url) != c.Server).Select(c => $"{c.Url} -> {RemoteUrl.Server(c.Url)}").ToList();
        Check("dice en qué servidor está cada dirección", wrong.Count == 0, string.Join(" | ", wrong));
        var named = await Remotes.ServersAsync(git, repo);
        Check("sin remotos no hay servidores", named.Count == 0);
        G(repo, "remote", "add", "origin", "git@gitlab.com:a/b.git");
        G(repo, "remote", "add", "github", "https://github.com/a/b.git");
        named = await Remotes.ServersAsync(git, repo);
        Check("y el de cada remoto del repositorio", named.Count == 2 && named["origin"] == "GitLab" && named["github"] == "GitHub",
            string.Join(" | ", named.Select(x => $"{x.Key}={x.Value}")));
    }

    /// <summary>Copiar todos los bloques de un lado deja el otro igual, con los finales de línea del destino.</summary>
    static async Task CopyBlocksScenarios(GitRunner git)
    {
        var random = new Random(7);
        var failures = new List<string>();
        for (var round = 0; round < 60; round++)
        {
            string Make(List<string> lines, string eol, bool final) => string.Join(eol, lines) + (final && lines.Count > 0 ? eol : "");
            var a = Enumerable.Range(0, random.Next(0, 12)).Select(i => "linea " + i).ToList();
            var b = a.ToList();
            for (var n = random.Next(1, 5); n > 0; n--)
                switch (random.Next(3))
                {
                    case 0: b.Insert(random.Next(b.Count + 1), "nueva " + n); break;
                    case 1 when b.Count > 0: b.RemoveAt(random.Next(b.Count)); break;
                    case 2 when b.Count > 0: b[random.Next(b.Count)] = "otra " + n; break;
                }
            var toRight = round % 2 == 0;
            var source = Make(a, "\n", random.Next(4) > 0);
            var target = Make(b, round % 3 == 0 ? "\r\n" : "\n", random.Next(4) > 0);
            var original = target;
            for (var steps = 0; steps < 20; steps++)
            {
                var diff = await TextMerge.DiffAsync(git, toRight ? source : target, toRight ? target : source);
                var rows = diff.Rows.ToList();
                var first = rows.FindIndex(r => r.Kind != DiffKind.Same);
                if (first < 0) break;
                var last = first;
                while (last + 1 < rows.Count && rows[last + 1].Kind != DiffKind.Same) last++;
                target = TextMerge.CopyBlock(source, target, rows, first, last, toRight);
            }
            // El salto del final no cuenta como diferencia al comparar.
            if (target.Replace("\r\n", "\n").TrimEnd('\n') != source.TrimEnd('\n')) failures.Add($"{round}: [{source}] [{original}] -> [{target}]".Replace("\n", "\\n").Replace("\r", "\\r"));
        }
        Check("copiar todos los bloques iguala los dos textos (60 casos al azar)", failures.Count == 0, string.Join("  ||  ", failures.Take(3)));

        const string left = "uno\r\ndos\r\ntres\r\ncuatro\r\ncinco\r\n", right = "uno\r\nDOS\r\ntres\r\ncuatro\r\nCINCO\r\n";
        var two = (await TextMerge.DiffAsync(git, left, right)).Rows;
        Check("copiar un bloque deja los demás como estaban",
            TextMerge.CopyBlock(left, right, two, 1, 1, toRight: true) == "uno\r\ndos\r\ntres\r\ncuatro\r\nCINCO\r\n"
            && TextMerge.CopyBlock(right, left, two, 4, 4, toRight: false) == "uno\r\ndos\r\ntres\r\ncuatro\r\nCINCO\r\n");
    }
}
