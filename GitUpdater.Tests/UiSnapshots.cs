using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using GitUpdater.App;
using GitUpdater.Core;

/// <summary>Dibuja las ventanas con datos de ejemplo y las guarda como PNG para revisarlas sin abrir la aplicación.</summary>
static class UiSnapshots
{
    public static int Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var data = Path.Combine(Path.GetTempPath(), "gitupdater-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(data);
        Environment.SetEnvironmentVariable("GITUPDATER_DATA", data);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var results = new List<RepoResult>
        {
            new() { Path = Path.Combine(home, "Documents", "nbar"), Status = RepoStatus.Updated, Branch = "main", Detail = "25 commit(s) nuevos en 'main'." },
            new() { Path = Path.Combine(home, "Documents", "garmin"), Status = RepoStatus.UpToDate, Branch = "main", Warnings = { "2 commit(s) sin subir" } },
            new() { Path = Path.Combine(home, "Documents", "caldo"), Status = RepoStatus.UpToDate, Branch = "main" },
            new() { Path = Path.Combine(home, "zeus"), Status = RepoStatus.Error, Branch = "master", HasLocalChanges = true,
                    Detail = "error: Your local changes to the following files would be overwritten by merge:\n\tsrc/App.tsx\n\tsrc/pages/Contacto.tsx\nPlease commit your changes or stash them before you merge.\nUpdating 8d0142a..3fc15c2\nAborting",
                    SuggestedCommand = $"git -C \"{Path.Combine(home, "zeus")}\" stash push --include-untracked" },
            new() { Path = Path.Combine(home, "Documents", "GitHub", "Configurations"), Status = RepoStatus.Diverged, Branch = "bugfix-2.1.x",
                    Detail = "'bugfix-2.1.x' tiene 3 commit(s) locales y 3 remotos. No comparten historia (probablemente se reescribió en el remoto).",
                    SuggestedCommand = $"git -C \"{Path.Combine(home, "Documents", "GitHub", "Configurations")}\" pull --no-rebase" },
            new() { Path = Path.Combine(home, "Documents", "GitHub", "Marlin"), Status = RepoStatus.Error, Branch = "bugfix-2.1.x-swx2",
                    Detail = "La rama remota ya no existe en el servidor (¿se renombró o se borró?). Cambia de rama o asigna otra con: git branch --set-upstream-to=origin/<rama>" },
            new() { Path = Path.Combine(home, "Documents", "laser"), Status = RepoStatus.Diverged, Branch = "main", CanMerge = true,
                    Detail = "'main' tiene 1 commit(s) locales y 2 remotos. Se pueden fusionar sin conflictos.", Warnings = { "30 archivos con cambios sin guardar" } },
            new() { Path = Path.Combine(home, "proyecto-sin-remoto"), Status = RepoStatus.Skipped, Detail = "No tiene remoto configurado." },
        };
        results.Add(new() { Path = Path.Combine(home, "Documents", "web"), Status = RepoStatus.UpToDate, Branch = "main", Ahead = 3,
                            Warnings = { "3 commit(s) sin subir" }, SuggestedCommand = "git push" });
        results.Add(new() { Path = Path.Combine(home, "Documents", "api"), Status = RepoStatus.Behind, Branch = "develop", Behind = 5,
                            Detail = "Hay 5 commit(s) por bajar en 'develop'." });
        results[0].Behind = 0;
        results[0].NewCommits = new() { "3fc15c2 Arregla el menú móvil (Ana)", "8d0142a Actualiza dependencias (Luis)", "a1b2c3d Añade la página de contacto (Ana)" };
        results[1].Ahead = 2;
        results[1].PushedAt = DateTime.Now.AddDays(-4);
        results[2].PushedAt = DateTime.Now.AddHours(-5);
        results[0].PulledAt = DateTime.Now;                        // nbar: acaba de bajar cambios
        results[1].PulledAt = DateTime.Now.AddDays(-2).AddHours(-3); // garmin: bajó cambios hace dos días
        results[3].PulledAt = DateTime.Now.AddDays(-9);              // zeus
        results[0].ChangedFiles = new() { "declaracion/plantilla.txt", "web/index.html" };
        results[0].Servers = new() { ["origin"] = "GitHub" };
        results[1].Servers = new() { ["origin"] = "GitLab", ["github"] = "GitHub" };
        results[0].LastCommitAt = DateTime.Now.AddHours(-3); results[0].LastCommitSubject = "Arregla el menú móvil"; results[0].LastTag = "v2.4.0";
        results[1].LastCommitAt = DateTime.Now.AddDays(-12); results[1].LastCommitSubject = "Versión 0.2.2"; results[1].LastTag = "v0.2.2";
        results[1].OtherUnpushed = new() { new("desarrollo", 4) };
        foreach (var r in results) if (r.SuggestedCommand.Length == 0) r.SuggestedCommand = $"git -C \"{r.Path}\" status -sb";
        HistoryStore.SaveLast(results);
        for (var i = 0; i < 3; i++)
        {
            var rec = RunRecord.From(results, DateTime.Now.AddHours(-i * 6 - 1), i == 0 ? "manual" : "automática");
            rec.End = rec.Start.AddSeconds(14 + i);
            HistoryStore.Append(rec);
        }

        ApplicationConfiguration.Initialize();
        Theming.Init(Environment.GetEnvironmentVariable("GITUPDATER_THEME") ?? "light"); // para revisar cada tema
        var controller = new AppController();

        using (var busy = new MainForm(controller))
        {
            var rows = results.Select(r => r.Path).OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var path in rows) RepoActivity.Queue(path);
            using var uploading = RepoActivity.Begin(rows[0], "Subiendo");
            RepoActivity.Report(rows[0], "Subiendo", 62);
            using var checking = RepoActivity.Begin(rows[1], "Comprobando");
            using var downloading = RepoActivity.Begin(rows[2], "Bajando");
            RepoActivity.Report(rows[2], "Bajando", 15);
            Show(busy);
            for (var i = 0; i < 12; i++) { Pump(); Thread.Sleep(50); }
            Save(busy, Path.Combine(outDir, "1c-progreso.png"));
        }
        RepoActivity.ClearQueued();
        controller.Settings.HiddenColumns = new();
        using (var cols = new MainForm(controller))
        {
            Show(cols);
            Save(cols, Path.Combine(outDir, "1b-columnas.png"));
            Console.WriteLine("Columnas: " + cols.ColumnChoices());
            cols.ToggleColumn("Carpeta");
            Console.WriteLine("Tras quitar «Carpeta»: " + string.Join(",", controller.Settings.HiddenColumns ?? new()));
        }
        controller.Settings.HiddenColumns = null;
        using (var main = new MainForm(controller))
        {
            Show(main);
            Save(main, Path.Combine(outDir, "1-repositorios.png"));

            // La barra de progreso no debe mover el contenido al aparecer
            static IEnumerable<Control> Tree(Control c) => c.Controls.Cast<Control>().SelectMany(x => Tree(x).Prepend(x));
            var progress = Tree(main).OfType<ProgressBar>().First();
            var pages = Tree(main).OfType<TabControl>().First();
            var restTop = pages.Top;
            progress.Visible = true;
            Pump();
            Console.WriteLine(pages.Top == restTop ? "OK: la barra de progreso no mueve el contenido" : $"FALLO: el contenido pasa de {restTop} a {pages.Top}");
            progress.Visible = false;

            // Un repositorio con cambios sin guardar enseña el enlace para verlos
            static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
            var repoGrid = All(main).OfType<DataGridView>().First();
            var before = repoGrid.SelectedRows.Cast<DataGridViewRow>().ToList();
            repoGrid.ClearSelection();
            repoGrid.Rows.Cast<DataGridViewRow>().First(r => r.Tag is RepoResult { ChangedFiles.Count: > 0 }).Selected = true;
            Pump();
            Save(main, Path.Combine(outDir, "1b-cambios.png"));
            var context = repoGrid.ContextMenuStrip!;
            context.Show(repoGrid, new Point(120, 40));
            Pump();
            using (var shot = new Bitmap(context.Width, context.Height))
            {
                context.DrawToBitmap(shot, new Rectangle(Point.Empty, context.Size));
                shot.Save(Path.Combine(outDir, "1c-menu.png"), ImageFormat.Png);
            }
            context.Close();
            repoGrid.ClearSelection();
            foreach (var row in before) row.Selected = true;
            Pump();

            // Consola desplegada con actividad de ejemplo
            ActivityLog.Info("ejecución", "Actualizando repositorios (manual)…");
            ActivityLog.Write(LogLevel.Command, "nbar", "$ git fetch --prune origin");
            ActivityLog.Write(LogLevel.Output, "nbar", "From https://github.com/nelo/nbar");
            ActivityLog.Write(LogLevel.Success, "nbar", "✓ listo (1,2 s)");
            ActivityLog.Write(LogLevel.Success, "nbar", "Actualizado — 25 commit(s) nuevos en 'main'.");
            ActivityLog.Write(LogLevel.Command, "zeus", "$ git pull --no-rebase --ff-only --no-autostash");
            ActivityLog.Write(LogLevel.Error, "zeus", "✗ código 1 (0,4 s)");
            ActivityLog.Write(LogLevel.Warning, "laser", "⚠ 30 archivos con cambios sin guardar");
            ActivityLog.Write(LogLevel.Detail, "web", "$ git rev-parse HEAD");
            ActivityLog.Success("ejecución", "✓ Terminado en 14 s: 10 repositorios, 1 actualizados, 3 al día, 4 con problemas.");
            var menus = main.MainMenuStrip!.Items.Cast<ToolStripMenuItem>().ToList();
            var consoleItem = menus.SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>()).Single(i => i.Text == "Consola");
            foreach (var menu in menus)
            {
                menu.ShowDropDown();
                Pump();
                using var bmp = new Bitmap(menu.DropDown.Width, menu.DropDown.Height);
                menu.DropDown.DrawToBitmap(bmp, new Rectangle(Point.Empty, menu.DropDown.Size));
                bmp.Save(Path.Combine(outDir, $"30-menu-{menus.IndexOf(menu) + 1}.png"), ImageFormat.Png);
                menu.HideDropDown();
            }
            consoleItem.Checked = true;
            Pump();
            Find<ConsolePanel>(main)!.FlushNow();
            Pump();
            Save(main, Path.Combine(outDir, "1b-consola.png"));
            var panel = Find<ConsolePanel>(main)!;
            var box = Find<RichTextBox>(panel)!;
            int Top() => box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, 1)));
            int Lines() => box.GetLineFromCharIndex(box.TextLength);
            void Log(int n)
            {
                for (var i = 0; i < n; i++) ActivityLog.Info("prueba", $"línea {i} " + new string('x', i % 7 == 0 ? 400 : 10));
                panel.FlushNow();
                Pump();
            }
            Log(200);
            var follows = Lines() - Top() < 40;
            box.Select(box.GetFirstCharIndexFromLine(20), 0);
            box.ScrollToCaret();
            Pump();
            var reading = Top();
            Log(50);
            var stays = Top() == reading;
            Log(6000);
            Console.WriteLine($"Consola -> sigue al final: {follows}; no arrastra al leer arriba: {stays}; recorta: {Lines() < 5100}");
            consoleItem.Checked = false;
            Pump();

            var tabs = Find<TabControl>(main)!;
            tabs.SelectedIndex = 1;
            Pump();
            Save(main, Path.Combine(outDir, "2-historial.png"));

            // El tamaño y los anchos se recuerdan al abrir otra ventana
            tabs.SelectedIndex = 0;
            main.Size = new Size(1000, 600);
            var grid = Find<DataGridView>(main)!;
            grid.Columns["Rama"]!.Width = 180;
            main.Close();
            using var again = new MainForm(controller);
            var same = again.Size == new Size(1000, 600) && Find<DataGridView>(again)!.Columns["Rama"]!.Width == 180;
            Console.WriteLine($"Ventana y columnas recordadas: {same}");
            controller.SaveLayout(Size.Empty, false, new()); // el resto de capturas, con el tamaño normal
        }

        var s = controller.Settings.Clone();
        s.Exclusions.Add("node_modules");
        using var settings = new SettingsForm(s, controller);
        Show(settings);
        var tabsS = Find<TabControl>(settings)!;
        for (var i = 0; i < tabsS.TabCount; i++)
        {
            tabsS.SelectedIndex = i;
            Pump();
            Save(settings, Path.Combine(outDir, $"3-ajustes-{i + 1}.png"));
        }

        // La ruta de git detectada se enseña en el cuadro, pero al guardar no se fija como ruta manual.
        var fromForm = typeof(SettingsForm).GetMethod("FromForm", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var gitBox = Find<TextBox>(Find<TabControl>(settings)!.TabPages.Cast<TabPage>().Single(p => p.Text == "Avanzado"))!;
        var detected = GitRunner.Locate(null);
        var ok1 = (bool)fromForm.Invoke(settings, null)! && settings.Result.GitPath == "" && gitBox.Text == detected;
        gitBox.Text = typeof(object).Assembly.Location; // un archivo que existe, distinto de git
        var ok2 = (bool)fromForm.Invoke(settings, null)! && settings.Result.GitPath == gitBox.Text;
        gitBox.Text = "";
        var ok3 = (bool)fromForm.Invoke(settings, null)! && settings.Result.GitPath == "";
        Console.WriteLine($"Ruta de git en ajustes -> detectada no se fija: {ok1}; ruta propia se respeta: {ok2}; vacía = automática: {ok3}");

        settings.Close();

        // Historial y README, con un repositorio de verdad
        var sample = Path.Combine(data, "ejemplo");
        Directory.CreateDirectory(sample);
        void G(params string[] a) => Tests.Git(sample, new[] { "-c", "user.name=Ana", "-c", "user.email=ana@example.invalid", "-c", "commit.gpgsign=false" }.Concat(a).ToArray());
        G("init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(sample, "README.md"),
            "# Proyecto de ejemplo\n\nSirve para **probar** la vista, con `código`, *cursiva* y un [enlace](https://example.com).\n\n## Uso\n\n- Primero\n- Segundo\n  - Anidado\n\n```powershell\ndotnet run\n```\n\n| Estado | Significado |\n|---|---|\n| Al día | Sin cambios |\n\n> Nota: acentos áéíóúñ.\n");
        G("add", "-A"); G("commit", "-q", "-m", "Primera versión");
        for (var i = 1; i <= 8; i++) { File.WriteAllText(Path.Combine(sample, $"f{i}.txt"), "x"); G("add", "-A"); G("commit", "-q", "-m", $"Cambio número {i}"); }
        using (var browse = new BrowseForm(RepoBrowser.Local(controller.Git!, sample)))
        {
            Show(browse);
            for (var i = 0; i < 200 && !browse.Loading.IsCompleted; i++) Pump();
            Save(browse, Path.Combine(outDir, "10-readme.png"));
            Find<TabControl>(browse)!.SelectedIndex = 1;
            for (var i = 0; i < 10; i++) Pump();
            Save(browse, Path.Combine(outDir, "11-commits.png"));
        }
        var toRevert = Task.Run(async () =>
        {
            var m = new RefManager(controller.Git!, sample);
            var last = Tests.Git(sample, new[] { "log", "-2", "--format=%H" }).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return await m.PreviewRevertAsync(last);
        }).GetAwaiter().GetResult();
        using (var revert = new RevertDialog("ejemplo", toRevert))
        { Show(revert); Save(revert, Path.Combine(outDir, "11b-revertir.png")); }
        G("branch", "desarrollo"); G("tag", "-a", "-m", "Primera entrega", "v1.0");
        using (var refs = new RefsForm(new RefManager(controller.Git!, sample)))
        {
            Show(refs);
            for (var i = 0; i < 200 && !refs.Loading.IsCompleted; i++) Pump();
            Save(refs, Path.Combine(outDir, "15-ramas.png"));
            Find<TabControl>(refs)!.SelectedIndex = 1;
            for (var i = 0; i < 5; i++) Pump();
            Save(refs, Path.Combine(outDir, "16-tags.png"));
        }
        using (var nr2 = new NewRefDialog(true, false, "v1.1", "main", new[] { "main", "v1.0" }, "origin"))
        { Show(nr2); Save(nr2, Path.Combine(outDir, "17-nuevo-tag.png")); }
        // Cambios, comparación y stash sobre el repositorio de ejemplo
        G("config", "user.name", "Ana"); G("config", "user.email", "ana@example.invalid");
        G("switch", "-q", "desarrollo");
        File.WriteAllText(Path.Combine(sample, "nuevo.txt"), "n"); G("add", "-A"); G("commit", "-q", "-m", "Trabajo en desarrollo");
        G("switch", "-q", "main");
        File.WriteAllText(Path.Combine(sample, "f1.txt"), "guardado"); G("stash", "push", "-q", "-m", "Prueba a medias");
        File.WriteAllText(Path.Combine(sample, "f2.txt"), "cambiado\n");
        File.WriteAllText(Path.Combine(sample, "apuntes.txt"), "nuevo\n");
        var tree = new WorkingTree(controller.Git!, sample);
        var diffs = new DiffReader(controller.Git!, sample);
        var changes = tree.ChangesAsync().GetAwaiter().GetResult();
        using (var commit = new CommitDialog(sample, changes, tree, diffs))
        { Show(commit); Save(commit, Path.Combine(outDir, "18-commit-archivos.png")); }
        using (var diff = new DiffForm("Cambios sin guardar", diffs.WorkingAsync().GetAwaiter().GetResult()))
        { Show(diff); Save(diff, Path.Combine(outDir, "19-diff.png")); }
        using (var compare = new CompareForm(new RefManager(controller.Git!, sample), "main", "desarrollo"))
        {
            Show(compare);
            for (var i = 0; i < 200 && !compare.Loading.IsCompleted; i++) Pump();
            Save(compare, Path.Combine(outDir, "20-comparar.png"));
        }
        using (var stash = new StashForm(new StashManager(controller.Git!, sample), sample))
        {
            Show(stash);
            for (var i = 0; i < 200 && !stash.Loading.IsCompleted; i++) Pump();
            Save(stash, Path.Combine(outDir, "21-stash.png"));
        }
        using (var refs2 = new RefsForm(new RefManager(controller.Git!, sample)))
        {
            Show(refs2);
            for (var i = 0; i < 200 && !refs2.Loading.IsCompleted; i++) Pump();
            Save(refs2, Path.Combine(outDir, "22-ramas-acciones.png"));
        }
        // Una fila por rama: al día, por subir, solo en el equipo y solo en el servidor
        var rowsOrigin = Path.Combine(data, "filas.git");
        var rowsRepo = Path.Combine(data, "filas");
        Tests.Git(data, "clone", "-q", "--bare", new Uri(sample).AbsoluteUri, rowsOrigin);
        Tests.Git(data, "clone", "-q", new Uri(rowsOrigin).AbsoluteUri, rowsRepo);
        void R(params string[] a) => Tests.Git(rowsRepo, new[] { "-c", "user.name=Ana", "-c", "user.email=ana@example.invalid", "-c", "commit.gpgsign=false" }.Concat(a).ToArray());
        R("switch", "-q", "-c", "feature/pagos"); R("commit", "-q", "--allow-empty", "-m", "Pasarela de pago"); R("push", "-q", "-u", "origin", "feature/pagos");
        R("switch", "-q", "main"); R("branch", "-q", "-D", "feature/pagos"); R("branch", "-q", "copia-antigua");
        R("commit", "-q", "--allow-empty", "-m", "Primer cambio sin subir"); R("commit", "-q", "--allow-empty", "-m", "Segundo cambio sin subir");
        using (var rows = new RefsForm(new RefManager(controller.Git!, rowsRepo)))
        {
            Show(rows);
            for (var i = 0; i < 200 && !rows.Loading.IsCompleted; i++) Pump();
            Find<ListView>(rows)!.Items.Cast<ListViewItem>().First(x => x.Text.StartsWith("●")).Selected = true;
            for (var i = 0; i < 100; i++) Pump();
            Environment.SetEnvironmentVariable("UI_OUT", outDir);
            Save(rows, Path.Combine(outDir, "22b-ramas-filas.png"));
            for (var i = 0; i < 200 && !rows.Checking.IsCompleted; i++) Pump();
            Find<TabControl>(rows)!.SelectedIndex = 2;
            for (var i = 0; i < 10; i++) Pump();
            Save(rows, Path.Combine(outDir, "22d-informacion.png"));
        }
        using (var del = new DeleteBranchDialog("feature/pagos", true, new[] { new BranchRemote(new GitRef("feature/pagos", "origin", "abc1234", "", false, DateTime.Now, "x"), 0, 2) }))
        { Show(del); Save(del, Path.Combine(outDir, "22c-borrar-rama.png")); }
        // Novedades y limpieza de ramas
        var copy = Path.Combine(data, "copia");
        Tests.Git(data, "clone", "-q", new Uri(sample).AbsoluteUri, copy);
        File.WriteAllText(Path.Combine(sample, "llegado.txt"), "x"); G("add", "-A"); G("commit", "-q", "-m", "Un cambio que acaba de llegar");
        Tests.Git(copy, "fetch", "-q");
        using (var news = new NewsForm(new NewsReader(controller.Git!), new[] { copy }))
        {
            Show(news);
            for (var i = 0; i < 200 && !news.Loading.IsCompleted; i++) Pump();
            Save(news, Path.Combine(outDir, "23-novedades.png"));
        }
        using (var clean = new CleanupDialog("main", new RefManager(controller.Git!, sample).MergedBranchesAsync().GetAwaiter().GetResult()
                   .DefaultIfEmpty(new GitRef("vieja", null, "abc1234", "", false, DateTime.Now, "Una rama ya fusionada")).ToList()))
        { Show(clean); Save(clean, Path.Combine(outDir, "24-limpiar.png")); }
        using (var help = new HelpForm(controller.Git))
        {
            Show(help);
            for (var i = 0; i < 200 && !help.Loading.IsCompleted; i++) Pump();
            Save(help, Path.Combine(outDir, "25-ayuda.png"));
            Find<TabControl>(help)!.SelectedIndex = 2;
            Pump();
            Save(help, Path.Combine(outDir, "26-informacion.png"));
        }
        // El aviso al apagar, enviando a la ventana el mismo mensaje que manda Windows
        using (var guard = new ShutdownGuard(controller, () => { }))
        {
            var saved = controller.Results.ToList();
            controller.Results.Clear();
            guard.RefreshAsync().GetAwaiter().GetResult();
            var free = SendMessage(guard.Handle, 0x0011, IntPtr.Zero, IntPtr.Zero) == 1;
            Tests.Git(copy, "-c", "user.name=Ana", "-c", "user.email=ana@example.invalid", "commit", "-q", "--allow-empty", "-m", "Sin subir");
            controller.Results.Add(new RepoResult { Path = copy });
            controller.Settings.ShutdownIncludesChanges = true;
            SendMessage(guard.Handle, 0x0016, IntPtr.Zero, IntPtr.Zero);
            guard.RefreshAsync().GetAwaiter().GetResult();
            var blocked = SendMessage(guard.Handle, 0x0011, IntPtr.Zero, IntPtr.Zero) == 0 && guard.Visible;
            Console.WriteLine($"Apagado -> sin pendientes deja apagar: {free}; con pendientes lo detiene: {blocked}");
            guard.Location = new Point(-4000, 100);
            Pump();
            Save(guard, Path.Combine(outDir, "27-apagar.png"));
            SendMessage(guard.Handle, 0x0016, IntPtr.Zero, IntPtr.Zero);
            controller.Settings.ShutdownIncludesChanges = false;
            controller.Results.Clear();
            controller.Results.AddRange(saved);
        }
        var walk = Tests.Git(sample, new[] { "log", "--format=%h", "-n", "6" }).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => new CommitRef(sample, x.Trim())).ToList();
        using (var nav = new CommitForm(controller.Git!, walk[1], walk))
        {
            Show(nav);
            for (var i = 0; i < 200 && !nav.Loading.IsCompleted; i++) Pump();
            for (var i = 0; i < 30; i++) Pump();
            var step = nav.GoAsync(2);
            for (var i = 0; i < 200 && !step.IsCompleted; i++) Pump();
            for (var i = 0; i < 10; i++) Pump();
            Save(nav, Path.Combine(outDir, "31b-navegar.png"));
        }
        using (var cf = new CommitForm(controller.Git!, new CommitRef(sample, "desarrollo")))
        {
            Show(cf);
            for (var i = 0; i < 200 && !cf.Loading.IsCompleted; i++) Pump();
            Save(cf, Path.Combine(outDir, "31-commit.png"));
        }
        {
            var saved = controller.Results.ToList();
            controller.Results.Clear();
            controller.Results.Add(new RepoResult { Path = sample, Status = RepoStatus.UpToDate, Branch = "main" });
            using var panel = new MainForm(controller);
            Show(panel);
            for (var i = 0; i < 10; i++) Pump();
            Save(panel, Path.Combine(outDir, "32-panel-commits.png"));
            Console.WriteLine("Cuadro flotante:\n" + panel.PeekText(controller.Results[0]));
            controller.Results.Clear();
            controller.Results.AddRange(saved);
        }
        using (var peek = new CommitPeek(controller.Git!, new CommitRef(sample, "desarrollo")))
        {
            Show(peek);
            for (var i = 0; i < 200 && !peek.Loading.IsCompleted; i++) Pump();
            Save(peek, Path.Combine(outDir, "33-vista-previa.png"));
        }
        using (var tagForm = new TagForm(controller.Git!, new CommitRef(sample, "v1.0", TagName: "v1.0")))
        {
            Show(tagForm);
            for (var i = 0; i < 200 && !tagForm.Loading.IsCompleted; i++) Pump();
            Save(tagForm, Path.Combine(outDir, "34-tag.png"));
        }
        using (var tagged = new CommitForm(controller.Git!, new CommitRef(sample, "v1.0")))
        {
            Show(tagged);
            for (var i = 0; i < 200 && !tagged.Loading.IsCompleted; i++) Pump();
            Save(tagged, Path.Combine(outDir, "35-commit-con-tag.png"));
        }
        G("remote", "add", "origin", "https://gitlab.com/ana/ejemplo.git");
        using (var protocol = new ProtocolDialog(controller.Git!, new[] { sample }, ssh: true))
        {
            Show(protocol);
            for (var i = 0; i < 200 && !protocol.Loading.IsCompleted; i++) Pump();
            Save(protocol, Path.Combine(outDir, "28-protocolo.png"));
        }
        G("remote", "remove", "origin");
        using (var clone = new CloneDialog("git@github.com:ana/ejemplo.git", Path.Combine(home, "Documents"), RemoteProtocol.Https))
        {
            Show(clone);
            Console.WriteLine($"Clonar -> SSH pasado a HTTPS: {clone.Url == "https://github.com/ana/ejemplo.git"}; carpeta propuesta: {Path.GetFileName(clone.Folder) == "ejemplo"}");
            Save(clone, Path.Combine(outDir, "29-clonar.png"));
        }
        using (var ex = new ExploreDialog())
        { Show(ex); Save(ex, Path.Combine(outDir, "12-explorar.png")); }

        // Menú de la bandeja
        Action nothing = () => { };
        using (var menu = new TrayMenu(controller, new TrayActions(nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing)))
        {
            void Draw(string file)
            {
                menu.Show(new Point(-4000, 100));
                Pump();
                using var bmp = new Bitmap(menu.Width, menu.Height);
                menu.DrawToBitmap(bmp, new Rectangle(Point.Empty, menu.Size));
                bmp.Save(Path.Combine(outDir, file), ImageFormat.Png);
                menu.Close();
            }
            Draw("13-bandeja.png");
            menu.WindowBusy = () => true;
            Draw("14-bandeja-ocupado.png");
        }

        // Cuadros de diálogo nuevos
        var pushable = results.Where(r => r.CanPush).ToList();
        using (var push = new PushDialog(pushable.Select(r => new PushItem(r, Enumerable.Range(1, r.Ahead).Select(n => $"abc{n}de{n} Cambio número {n} (Nelo)").ToList())).ToList()))
        { Show(push); Save(push, Path.Combine(outDir, "4-subir.png")); }
        // Explorador: árbol con cambios, editor, comparación y commit
        {
            var work = Path.Combine(data, "explorar-muestra");
            Directory.CreateDirectory(Path.Combine(work, "src"));
            var git = GitRunner.Create(null)!;
            void W(params string[] a)
            {
                var r = Task.Run(() => git.RunAsync(work, a)).GetAwaiter().GetResult();
                if (!r.Ok) Console.WriteLine($"ERROR git {string.Join(' ', a)}: {r.Combined}");
            }
            var code = string.Join("\r\n", "using System;", "", "// Saluda al usuario", "class Programa", "{", "    static void Main()", "    {", "        var nombre = \"mundo\";", "        Console.WriteLine($\"Hola, {nombre}\");", "    }", "}", "");
            File.WriteAllText(Path.Combine(work, "src", "Programa.cs"), code);
            File.WriteAllText(Path.Combine(work, "README.md"), "# Ejemplo\n");
            W("init", "-q", "-b", "main"); W("config", "user.name", "Ana"); W("config", "user.email", "ana@example.invalid");
            W("add", "-A"); W("commit", "-q", "-m", "base");
            File.WriteAllText(Path.Combine(work, "src", "Programa.cs"), code.Replace("\"mundo\"", "\"GitUpdater\""));
            File.WriteAllText(Path.Combine(work, "notas.txt"), "pendiente\n");
            // Sin bucle de mensajes propio, lo que sigue a cada «await» tiene que volver a este hilo.
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var explorer = new WorkspaceForm(git, work);
            Show(explorer);
            void Wait(Task t) { while (!t.IsCompleted) { Application.DoEvents(); Thread.Sleep(10); } t.GetAwaiter().GetResult(); }
            Wait(explorer.Loading);
            explorer.OpenFile("src/Programa.cs");
            Pump();
            Save(explorer, Path.Combine(outDir, "49-explorador.png"));
            explorer.ShowTab(1);
            Wait(explorer.CompareCurrentAsync());
            Pump();
            Save(explorer, Path.Combine(outDir, "50-explorador-cambios.png"));
            explorer.ShowTab(2);
            Wait(explorer.SearchAsync("nombre"));
            Pump();
            Save(explorer, Path.Combine(outDir, "51-explorador-buscar.png"));

            // El flujo entero desde la ventana: escribir, guardar, elegir un bloque y hacer commit.
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            object? Call(string name, params object?[] args) => typeof(WorkspaceForm).GetMethod(name, hidden)!.Invoke(explorer, args);
            T Field<T>(string name) => (T)typeof(WorkspaceForm).GetField(name, hidden)!.GetValue(explorer)!;
            string Log(params string[] a) => Task.Run(() => git.RunAsync(work, a)).GetAwaiter().GetResult().Stdout.Trim();

            var page = explorer.OpenFile("src/Programa.cs")!;
            page.ShowCompare(false);
            var path = Path.Combine(work, "src", "Programa.cs");
            var before = File.ReadAllText(path);
            page.Editor.InsertText(0, "// cabecera\r\n");
            var dirty = page.Modified && page.Text.Contains('●');
            Call("Save", page);
            var saved = !page.Modified && File.ReadAllBytes(path).SequenceEqual(System.Text.Encoding.UTF8.GetBytes("// cabecera\r\n" + before));
            Console.WriteLine($"Explorador -> se marca sin guardar: {dirty}; guarda sin tocar lo demás: {saved}");

            var workspace = new GitUpdater.Core.Workspace(git, work);
            // Dos bloques separados, para elegir solo uno.
            File.WriteAllText(Path.Combine(work, "lista.txt"), string.Concat(Enumerable.Range(1, 40).Select(i => $"linea {i}\n")));
            W("add", "lista.txt"); W("commit", "-q", "-m", "lista");
            File.WriteAllText(Path.Combine(work, "lista.txt"), string.Concat(Enumerable.Range(1, 40).Select(i => i is 3 or 35 ? $"linea {i} cambiada\n" : $"linea {i}\n")));
            Wait((Task)Call("RefreshAsync")!);
            var change = Field<List<GitUpdater.Core.FileChange>>("_files").Single(f => f.Path == "lista.txt");
            var patch = Task.Run(() => workspace.PatchAsync(change)).GetAwaiter().GetResult()!;
            using (var blocks = new HunkDialog(patch, new HashSet<int> { 0 }))
            {
                Show(blocks);
                Pump();
                Save(blocks, Path.Combine(outDir, "52-bloques.png"));
            }
            Field<Dictionary<string, (GitUpdater.Core.FilePatch, HashSet<int>)>>("_partial")["lista.txt"] = (patch, new HashSet<int> { 0 });
            Field<TextBox>("_message").Text = "Desde el explorador";
            Wait((Task)Call("CommitAsync", false)!);
            var committed = Log("show", "HEAD:lista.txt");
            var oneBlock = committed.Contains("linea 3 cambiada") && !committed.Contains("linea 35 cambiada");
            var whole = Log("show", "HEAD:src/Programa.cs").Contains("cabecera") && Log("log", "-1", "--format=%s") == "Desde el explorador";
            var left = Log("status", "--porcelain");
            Console.WriteLine($"Explorador -> commit con archivos enteros: {whole}; solo el bloque elegido: {oneBlock}; queda pendiente el otro: {left == "M lista.txt"}; mensaje vaciado: {Field<TextBox>("_message").Text.Length == 0}");

            // Un clic enseña el archivo en una pestaña que el siguiente clic reutiliza
            var nav = Field<System.Windows.Forms.TreeView>("_tree");
            var tabs = Field<TabControl>("_documents");
            void Click(string name) => typeof(System.Windows.Forms.TreeView).GetMethod("OnNodeMouseClick", hidden)!.Invoke(nav,
                new object[] { new TreeNodeMouseClickEventArgs(nav.Nodes[0].Nodes.Cast<TreeNode>().Single(n => n.Text.StartsWith(name)), MouseButtons.Left, 1, 0, 0) });
            var open = tabs.TabCount;
            Click("README.md");
            Click("notas.txt");
            var reused = tabs.TabCount == open + 1 && tabs.SelectedTab!.Text.StartsWith("notas.txt");
            explorer.OpenFile("notas.txt"); // doble clic: se queda
            Click("README.md");
            Console.WriteLine($"Explorador -> un clic abre y reutiliza la pestaña: {reused}; con doble clic se queda: {tabs.TabCount == open + 2}");

            // Recuperar del último commit un bloque, desde la comparación
            page.ShowCompare(false);
            var lines = Path.Combine(work, "lista.txt");
            var list = explorer.OpenFile("lista.txt")!;
            Wait(explorer.CompareCurrentAsync());
            var row = list.Compare.Rows.ToList().FindIndex(r => r.Kind != DiffKind.Same);
            var onDisk = File.ReadAllText(lines);
            Wait((Task)Call("RestoreBlockAsync", list, row, row)!);
            var restored = list.Modified && !list.Editor.Text.Contains("35 cambiada") && File.ReadAllText(lines) == onDisk && list.Compare.Rows.All(r => r.Kind == DiffKind.Same);
            Call("Save", list);
            Console.WriteLine($"Explorador -> recupera un bloque del commit: {restored}; y se guarda: {!File.ReadAllText(lines).Contains("35 cambiada")}");
            Wait((Task)Call("RefreshAsync")!);

            // Otro programa cambia un archivo abierto y sin modificar: se recarga solo.
            File.AppendAllText(path, "// añadido fuera\r\n");
            Wait((Task)Call("CheckDiskAsync")!);
            Console.WriteLine($"Explorador -> recarga lo cambiado fuera: {page.Editor.Text.Contains("añadido fuera") && !page.Modified}");

            SynchronizationContext.SetSynchronizationContext(null);
            WindowsFormsSynchronizationContext.AutoInstall = true;
        }

        var two = new RepoResult
        {
            Path = results[3].Path, Branch = "main", Ahead = 1, Status = RepoStatus.UpToDate,
            Remotes =
            {
                new() { Name = "origin", Url = "https://gitlab.com/ana/ejemplo.git", Primary = true, Published = true, Ahead = 1, Included = true },
                new() { Name = "github", Url = "git@github.com:ana/ejemplo.git", Published = true, Ahead = 3, Included = true },
                new() { Name = "upstream", Url = "https://git.miempresa.es/equipo/ejemplo.git", Published = true, Behind = 2 },
            },
        };
        using (var push = new PushDialog(new[] { new PushItem(two, new List<string> { "abc1234 Cambio de ejemplo (Nelo)" }) }))
        { Show(push); Save(push, Path.Combine(outDir, "47-subir-remotos.png")); }
        using (var rd = new RemoteDialog(results[3].Path, "main", new[] { ("origin", "https://gitlab.com/ana/ejemplo.git"), ("github", "https://github.com/ana/ejemplo.git") }))
        { Show(rd); Save(rd, Path.Combine(outDir, "48-remotos.png")); }
        using (var branch = new BranchDialog(results[5].Path, "bugfix-2.1.x-swx2", new[] { "origin/bugfix-2.1.x", "origin/main", "origin/2.0.x" }))
        { Show(branch); Save(branch, Path.Combine(outDir, "5-rama.png")); }
        using (var nr = new NewRepoDialog(Path.Combine(home, "Documents") + Path.DirectorySeparatorChar))
        { Show(nr); Save(nr, Path.Combine(outDir, "7-nuevo-repo.png")); }
        using (var rd = new RemoteDialog(results[7].Path, "main", Array.Empty<(string, string)>()))
        { Show(rd); Save(rd, Path.Combine(outDir, "8-remoto.png")); }
        using (var cd = new CommitDialog(results[3].Path, new[] { new FileChange(" M", "src/App.tsx"), new FileChange(" M", "src/pages/Contacto.tsx"), new FileChange("??", "src/nuevo.ts") }))
        { Show(cd); Save(cd, Path.Combine(outDir, "9-commit.png")); }
        using (var creds = new CredentialsDialog())
        { Show(creds); Save(creds, Path.Combine(outDir, "6-credenciales.png")); }

        try { Directory.Delete(data, true); } catch { }
        using (var updates = new UpdatesForm(controller, new ProductVersion[] { new("Git for Windows", "2.51.0.windows.1", "2.52.0.windows.1"), new(".NET 10 Desktop Runtime", "10.0.8", "10.0.8") }))
        {
            Show(updates);
            Save(updates, Path.Combine(outDir, "36-actualizaciones.png"));
        }

        var logDir = Path.Combine(data, "logs-muestra");
        Directory.CreateDirectory(logDir);
        File.WriteAllText(Path.Combine(logDir, "2026-12-19.log"), "09:00:01 [INF] ejecución: Actualizando repositorios…\n09:00:02 [CMD] nbar: $ git fetch --prune origin\n09:00:03 [OK ] nbar: ✓ listo (1,2 s)\n09:00:04 [AVI] laser: ⚠ 30 archivos con cambios sin guardar\n09:00:05 [ERR] zeus: ✗ código 1\n");
        File.WriteAllText(Path.Combine(logDir, "2026-12-18.log"), "18:00:00 [INF] ejecución: Terminado\n");
        using (var logs = new LogsForm(logDir))
        {
            Show(logs);
            Save(logs, Path.Combine(outDir, "37-registros.png"));
        }

        using (var bar = new MiniBar(new Notice("Actualización terminada", "3 actualizados · 2 por subir", true, 2, new[] { "details", "push", "retry" }), 0, _ => { }))
        {
            bar.Show();
            Pump();
            Save(bar, Path.Combine(outDir, "38-mini-barra.png"));
        }

        var keyDir = Path.Combine(data, "ssh-muestra");
        Directory.CreateDirectory(keyDir);
        File.WriteAllText(Path.Combine(keyDir, "id_ed25519"), "muestra");
        File.WriteAllText(Path.Combine(keyDir, "id_ed25519.pub"), "ssh-ed25519 AAAAC3NzaMuestra ana@portatil");
        using (var keys = new SshKeysForm(controller, new SshKeys(keyDir, keyDir)))
        {
            Show(keys);
            Save(keys, Path.Combine(outDir, "39-claves-ssh.png"));
        }
        using (var newKey = new NewSshKeyDialog("id_github", "ana@portatil"))
        {
            Show(newKey);
            Save(newKey, Path.Combine(outDir, "40-nueva-clave.png"));
        }

        using (var exclude = new ExcludeNameDialog())
        {
            Show(exclude);
            Save(exclude, Path.Combine(outDir, "41-excluir-nombre.png"));
        }

        var cmp = Path.Combine(data, "comparar-muestra");
        void Sample(string relative, string text)
        {
            var path = Path.Combine(cmp, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        var sampleOld = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"linea {i} = valor {i};"));
        var sampleNew = sampleOld.Replace("valor 8;", "otro valor 8;").Replace("linea 12 = valor 12;\n", "").Replace("linea 20 = valor 20;", "linea 20 = valor 20;\n// nueva\n// otra nueva");
        Sample("izq/src/config.cs", sampleOld);
        Sample("der/src/config.cs", sampleNew);
        Sample("izq/src/viejo.cs", "a");
        Sample("der/src/nuevo.cs", "b");
        Sample("izq/LEEME.md", "hola");
        Sample("der/LEEME.md", "hola");
        var runner = GitUpdater.Core.GitRunner.Create(null)!;
        using (var files = new CompareFilesForm(runner, Path.Combine(cmp, "izq/src/config.cs"), Path.Combine(cmp, "der/src/config.cs")))
        {
            Show(files);
            for (var i = 0; i < 200 && (files.Loading == Task.CompletedTask || !files.Loading.IsCompleted); i++) { Pump(); Thread.Sleep(20); }
            Pump();
            Save(files, Path.Combine(outDir, "43-comparar-archivos.png"));
        }
        // Pasar bloques de un lado a otro, deshacer y guardar
        {
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            var a = Path.Combine(data, "pasar-izq.txt");
            var b = Path.Combine(data, "pasar-der.txt");
            var one = "uno\r\ndos\r\ntres\r\ncuatro\r\ncinco\r\n";
            var other = "uno\r\nDOS\r\ntres\r\ncuatro\r\nCINCO\r\n";
            File.WriteAllText(a, one);
            File.WriteAllText(b, other);
            using var files = new CompareFilesForm(runner, a, b);
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var view = (SideBySideView)typeof(CompareFilesForm).GetField("_view", hidden)!.GetValue(files)!;
            void Act(string name) { typeof(CompareFilesForm).GetMethod(name, hidden)!.Invoke(files, null); Done(); }
            void Done() { while (files.Loading == Task.CompletedTask || !files.Loading.IsCompleted) { Application.DoEvents(); Thread.Sleep(10); } Pump(); }
            Show(files);
            Done();
            view.Jump(1);
            view.CopyCurrent(toRight: true);
            Done();
            var pending = view.Rows.Count(r => r.Kind != DiffKind.Same) == 1 && File.ReadAllText(b) == other;
            Save(files, Path.Combine(outDir, "54-comparar-pasar.png"));
            Act("Undo");
            var undone = view.Rows.Count(r => r.Kind != DiffKind.Same) == 2;
            view.Jump(-1);
            view.CopyCurrent(toRight: false); // ahora de derecha a izquierda, el primer bloque
            Done();
            Act("Save");
            Console.WriteLine($"Comparar -> pasa un bloque sin guardar solo: {pending}; deshace: {undone}; guarda el lado cambiado: {File.ReadAllText(a) == "uno\r\nDOS\r\ntres\r\ncuatro\r\ncinco\r\n" && File.ReadAllText(b) == other}");
            SynchronizationContext.SetSynchronizationContext(null);
            WindowsFormsSynchronizationContext.AutoInstall = true;
        }

        using (var folders = new CompareFoldersForm(runner, Path.Combine(cmp, "izq"), Path.Combine(cmp, "der")))
        {
            Show(folders);
            for (var i = 0; i < 200 && (folders.Loading == Task.CompletedTask || !folders.Loading.IsCompleted); i++) { Pump(); Thread.Sleep(20); }
            Pump();
            Save(folders, Path.Combine(outDir, "44-comparar-carpetas.png"));
        }
        using (var diffView = new DiffForm("src/config.cs", "diff --git a/src/config.cs b/src/config.cs\n--- a/src/config.cs\n+++ b/src/config.cs\n@@ -7,4 +7,4 @@\n igual\n-puerto = 80;\n+puerto = 8080;\n fin\n otra\n"))
        {
            Show(diffView);
            static IEnumerable<Control> Inside(Control c) => c.Controls.Cast<Control>().SelectMany(x => Inside(x).Prepend(x));
            Inside(diffView).OfType<CheckBox>().Single(c => c.Text == "Lado a lado").Checked = true;
            Pump();
            Save(diffView, Path.Combine(outDir, "46-diff-lado-a-lado.png"));
        }
        using (var open = new CompareOpenDialog())
        {
            Show(open);
            Save(open, Path.Combine(outDir, "45-comparar-elegir.png"));
        }

        using (var self = new AppUpdateForm(controller, new AppRelease("99.0.0", "- Novedad de muestra\n- Otra mejora", new Dictionary<string, string>())))
        {
            Show(self);
            Save(self, Path.Combine(outDir, "42-actualizar-app.png"));
        }

        return ok1 && ok2 && ok3 ? 0 : 1;
    }

    static void Show(Form f)
    {
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-4000, 100); // fuera de la pantalla: solo interesa dibujarla
        f.ShowInTaskbar = false;
        f.Show();
        Pump();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    static void Pump()
    {
        for (var i = 0; i < 5; i++) { Application.DoEvents(); Thread.Sleep(30); }
    }

    static void Save(Form f, string path)
    {
        // DrawToBitmap dibuja la ventana entera (con la barra de título), así que se usa el tamaño completo.
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(path, ImageFormat.Png);
        Console.WriteLine("Guardado " + path);
        OpenMenus(f, f, Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Abre el menú del botón derecho de cada lista de la ventana y dice qué ofrece.</summary>
    static void OpenMenus(Form form, Control parent, string name)
    {
        foreach (Control c in parent.Controls)
        {
            if (c.Visible && c.ContextMenuStrip is { } menu && c is ListView or ListBox or TreeView)
            {
                if (c is ListView { SelectedIndices.Count: 0 } list && (list.VirtualMode ? list.VirtualListSize : list.Items.Count) > 0) list.SelectedIndices.Add(0);
                if (c is ListBox { SelectedIndex: < 0, Items.Count: > 0 } box) box.SelectedIndex = 0;
                if (c is TreeView { SelectedNode: null, Nodes.Count: > 0 } tree) tree.SelectedNode = tree.Nodes[0];
                Application.DoEvents();
                menu.Show(c, new Point(40, 30));
                Application.DoEvents();
                if (menu.Visible)
                {
                    Console.WriteLine($"Menu {name} {c.GetType().Name}: " + string.Join(" | ", menu.Items.Cast<ToolStripItem>()
                        .Select(i => i is ToolStripSeparator ? "-" : i.Enabled ? i.Text : $"({i.Text})")));
                    if (name == "22b-ramas-filas")
                    {
                        using var shot = new Bitmap(menu.Width, menu.Height);
                        menu.DrawToBitmap(shot, new Rectangle(Point.Empty, menu.Size));
                        shot.Save(Path.Combine(Environment.GetEnvironmentVariable("UI_OUT")!, "22e-menu.png"), ImageFormat.Png);
                    }
                    menu.Close();
                }
            }
            OpenMenus(form, c, name);
        }
    }

    static T? Find<T>(Control parent, Func<T, bool> match) where T : Control
    {
        foreach (Control c in parent.Controls)
        {
            if (c is T t && match(t)) return t;
            if (Find(c, match) is { } inner) return inner;
        }
        return null;
    }

    static T? Find<T>(Control parent) where T : Control
    {
        foreach (Control c in parent.Controls)
        {
            if (c is T t) return t;
            if (Find<T>(c) is { } inner) return inner;
        }
        return null;
    }
}
