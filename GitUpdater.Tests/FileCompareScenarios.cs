using GitUpdater.Core;

static partial class Tests
{
    static async Task FileCompareScenarios(GitRunner git)
    {
        Console.WriteLine("Comparar archivos y carpetas");

        var rows = TextDiff.FromUnified("diff --git a/x.txt b/x.txt\n--- a/x.txt\n+++ b/x.txt\n@@ -1,3 +1,4 @@\n igual\n--- guiones\n+otra\n+nueva\n fin\n");
        Check("el diff se pone en dos columnas", rows.Select(r => r.Kind).SequenceEqual(new[] { DiffKind.Header, DiffKind.Same, DiffKind.Changed, DiffKind.Added, DiffKind.Same }),
            string.Join(",", rows.Select(r => r.Kind)));
        Check("una línea quitada que empieza por guiones no se confunde con la cabecera", rows[2].Left == "-- guiones" && rows[2].Right == "otra", rows[2].Left);
        Check("cada lado lleva su número de línea", rows[4].LeftNo == 3 && rows[4].RightNo == 4, $"{rows[4].LeftNo} {rows[4].RightNo}");
        Check("una fusión combinada no se parte en columnas", TextDiff.FromUnified("@@@ -1 -1 +1 @@@\n- a\n -b\n++c\n").Count == 0);
        Check("el resaltado es solo el tramo que cambia", TextDiff.Inline("color = rojo;", "color = azul;") == (8, 4, 4), TextDiff.Inline("color = rojo;", "color = azul;").ToString());

        var root = Path.Combine(_base, "comparar");
        string Write(string relative, string text)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }
        var a = Write("a/uno.txt", "uno\ndos\ntres\n");
        var b = Write("b/uno.txt", "uno\nDOS\ntres\n");
        var crlf = Write("c/uno.txt", "uno\r\ndos\r\ntres\r\n");
        Write("a/sub/solo-a.txt", "a");
        Write("b/sub/solo-b.txt", "b");
        Write("a/igual.txt", "mismo");
        Write("b/igual.txt", "mismo");
        Write("a/.git/config", "no se mira");

        var diff = await TextDiff.FilesAsync(git, a, b);
        Check("dos archivos distintos: cambia una línea y se ven todas", diff.Rows.Count == 3 && diff.Rows[1].Kind == DiffKind.Changed, $"{diff.Rows.Count} {diff.Note}");
        var same = await TextDiff.FilesAsync(git, a, a);
        Check("un archivo consigo mismo es idéntico", same.Rows.Count == 3 && same.Note.Contains("idénticos"), same.Note);
        var eol = await TextDiff.FilesAsync(git, a, crlf);
        Check("si solo cambian los finales de línea, se dice", eol.Rows.All(r => r.Kind == DiffKind.Same) && eol.Note.Contains("finales de línea"), eol.Note);
        var alone = await TextDiff.FilesAsync(git, null, b);
        Check("un archivo que solo está a un lado sale como añadido", alone.Rows.Count == 3 && alone.Rows.All(r => r.Kind == DiffKind.Added), $"{alone.Rows.Count} {alone.Note}");

        var entries = await FolderDiff.CompareAsync(Path.Combine(root, "a"), Path.Combine(root, "b"));
        var got = string.Join("|", entries.Select(e => $"{e.Path.Replace('\\', '/')}={e.State}"));
        Check("las carpetas se comparan sin mirar .git", got == "igual.txt=Same|sub/solo-a.txt=OnlyLeft|sub/solo-b.txt=OnlyRight|uno.txt=Different", got);
    }
}
