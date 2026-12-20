using System.Diagnostics;
using GitUpdater.Core;

// Pruebas de extremo a extremo contra repositorios git reales creados en una carpeta temporal.
// Uso: dotnet run --project GitUpdater.Tests            (sin argumentos: todas las pruebas)
//      dotnet run --project GitUpdater.Tests -- ui <carpeta>   (guarda capturas PNG de las ventanas con datos de ejemplo)
if (args.Length >= 2 && args[0] == "ui")
{
    var code = 0;
    var t = new Thread(() => code = UiSnapshots.Run(args[1]));
    t.SetApartmentState(ApartmentState.STA);
    t.Start();
    t.Join();
    return code;
}
return await Tests.RunAllAsync();

static partial class Tests
{
    static int _pass, _fail;
    static string _base = "";
    static string _zona = "";
    static string _origin = "";
    static string _author = "";

    public static void Check(string name, bool ok, string? info = null)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine($"  [{(ok ? "OK " : "FALLO")}] {name}{(ok || info is null ? "" : "  -> " + info)}");
    }

    public static string Git(string dir, params string[] args) => G(dir, args);
    public static bool GitOk(string dir, params string[] args) { try { G(dir, args); return true; } catch { return false; } }
    public static int Failures => _fail;

    // ── helpers para montar repositorios ─────────────────────────────────────────

    static string G(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-C"); psi.ArgumentList.Add(dir);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd();
        var e = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception($"git {string.Join(' ', args)} en {dir}: {e}");
        return o.Trim();
    }

    static string Commit(string dir, string file, string text, string msg)
    {
        var path = Path.Combine(dir, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        G(dir, "add", "-A");
        G(dir, "commit", "-q", "-m", msg);
        return msg;
    }

    static string Clone(string name, string? autocrlf = null, string? from = null)
    {
        var dest = Path.Combine(_zona, name);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var args = new List<string> { "clone", "-q" };
        if (autocrlf is not null) { args.Add("-c"); args.Add($"core.autocrlf={autocrlf}"); }
        args.Add(from ?? _origin); args.Add(dest);
        G(_base, args.ToArray());
        return dest;
    }

    static void Push() => G(_author, "push", "-q");

    static string Lines(int changeAt = -1, string? text = null) =>
        string.Join("\n", Enumerable.Range(1, 30).Select(i => i == changeAt ? text : $"linea {i}")) + "\n";

    // ── escenario ────────────────────────────────────────────────────────────────

    public static async Task<int> RunAllAsync()
    {
        _base = Path.Combine(Path.GetTempPath(), "gitupdater-tests-" + Guid.NewGuid().ToString("N")[..8]);
        _zona = Path.Combine(_base, "zona");
        _origin = Path.Combine(_base, "origen.git");
        _author = Path.Combine(_base, "autor");
        Directory.CreateDirectory(_zona);
        Directory.CreateDirectory(Path.Combine(_base, "data"));

        // Aislar de la configuración de git y de los datos reales del usuario.
        var emptyConfig = Path.Combine(_base, "gitconfig");
        File.WriteAllText(emptyConfig, "[init]\n\tdefaultBranch = main\n");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", emptyConfig);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        Environment.SetEnvironmentVariable("GIT_TERMINAL_PROMPT", "0"); // subir e iniciar sesión no deben abrir ventanas aquí
        Environment.SetEnvironmentVariable("GCM_INTERACTIVE", "never");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Test");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "test@example.invalid");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_NAME", "Test");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_EMAIL", "test@example.invalid");
        Environment.SetEnvironmentVariable("GITUPDATER_DATA", Path.Combine(_base, "data"));

        try
        {
            var git = GitRunner.Create(null);
            if (git is null) { Console.WriteLine("No se encuentra git."); return 2; }
            Console.WriteLine($"git: {git.Executable}\n");

            Build();
            var settings = new AppSettings { Folders = { }, DirtyWarningThreshold = 3 };
            settings.Folders = new List<string> { _zona };
            var updater = new RepoUpdater(git, settings);

            await UpdateScenarios(updater);
            await ActionScenarios(updater);
            ScannerScenarios();
            await RunnerScenarios(git, settings);
            StorageScenarios();
            await ExtraScenarios.RunAsync(git, _base, _origin, _author);
            await BrowseScenarios(git);
            await RefScenarios(git);
            await WorkScenarios(git);
            await CommitScenarios(git);
            await FileCompareScenarios(git);
            await MultiRemoteScenarios(git);
            await WorkspaceScenarios(git);
        }
        finally
        {
            try
            {
                foreach (var f in Directory.EnumerateFileSystemEntries(_base, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(_base, true);
            }
            catch { /* los .git tienen archivos de solo lectura: no pasa nada si queda algo en temp */ }
        }

        Console.WriteLine($"\n{_pass} correctas, {_fail} con fallos.");
        return _fail == 0 ? 0 : 1;
    }

    static void Build()
    {
        G(_base, "init", "-q", "--bare", "-b", "main", _origin);
        G(_base, "clone", "-q", _origin, _author);
        G(_author, "checkout", "-q", "-b", "main");
        Commit(_author, "a.txt", "inicial\n", "inicial");
        File.WriteAllText(Path.Combine(_author, "lineas.txt"), Lines());
        File.WriteAllText(Path.Combine(_author, "auto gen.ts"), "a\nb\n");
        G(_author, "add", "-A"); G(_author, "commit", "-q", "-m", "archivos base");
        G(_author, "push", "-q", "-u", "origin", "main");

        // Una rama extra que luego se borrará en el remoto.
        G(_author, "checkout", "-q", "-b", "feat");
        Commit(_author, "feat.txt", "f\n", "feat");
        G(_author, "push", "-q", "-u", "origin", "feat");
        G(_author, "checkout", "-q", "main");

        foreach (var n in new[] { "atrasado", "conflicto", "divergente", "sucio", "roto", "suelto", "avisos", "grupo/anidado", "pila", "fusion" })
            Clone(n);
        var feat = Clone("rama-borrada");
        G(feat, "checkout", "-q", "feat");
        var falso = Clone("falso", "true");
        var real = Clone("real", "true");
        var ajeno = Clone("ajeno");

        Directory.CreateDirectory(Path.Combine(_zona, ".oculto"));
        Clone(".oculto/repo-oculto");
        Directory.CreateDirectory(Path.Combine(_zona, "sucio", "vendor"));
        G(_base, "clone", "-q", _origin, Path.Combine(_zona, "sucio", "vendor", "interno"));
        G(_zona, "init", "-q", Path.Combine(_zona, "sin-remoto"));

        // Cambios locales
        Commit(Path.Combine(_zona, "conflicto"), "a.txt", "local\n", "local");
        Commit(Path.Combine(_zona, "divergente"), "b.txt", "local\n", "local");
        Commit(Path.Combine(_zona, "fusion"), "c.txt", "local\n", "local");
        File.WriteAllText(Path.Combine(_zona, "sucio", "a.txt"), "sin guardar\n");
        File.WriteAllText(Path.Combine(_zona, "pila", "lineas.txt"), Lines(1, "mi cambio local"));
        for (var i = 0; i < 4; i++) File.WriteAllText(Path.Combine(_zona, "avisos", $"nuevo{i}.txt"), "x");
        G(Path.Combine(_zona, "roto"), "remote", "set-url", "origin", Path.Combine(_base, "no-existe.git"));
        G(Path.Combine(_zona, "suelto"), "checkout", "-q", "--detach");
        // Falso modificado: mismo contenido, pero en disco con LF en vez de CRLF.
        File.WriteAllText(Path.Combine(falso, "auto gen.ts"), "a\nb\n");
        File.WriteAllText(Path.Combine(real, "auto gen.ts"), "a\nb\n");
        File.WriteAllText(Path.Combine(real, "lineas.txt"), Lines(1, "cambio real"));
        // Historia ajena: el remoto "origin" pasa a ser otro repositorio sin relación.
        var otro = Path.Combine(_base, "otro.git");
        var otroAutor = Path.Combine(_base, "otro-autor");
        G(_base, "init", "-q", "--bare", "-b", "main", otro);
        G(_base, "init", "-q", "-b", "main", otroAutor);
        Commit(otroAutor, "x.txt", "otro\n", "otro");
        G(otroAutor, "push", "-q", otro, "main");
        G(ajeno, "remote", "set-url", "origin", otro);
        G(ajeno, "fetch", "-q", "origin");

        // Cambios en el remoto
        Commit(_author, "a.txt", "remoto\n", "remoto a");
        File.WriteAllText(Path.Combine(_author, "auto gen.ts"), "a\nb\nc\n");
        File.WriteAllText(Path.Combine(_author, "lineas.txt"), Lines(25, "cambio remoto"));
        G(_author, "add", "-A"); G(_author, "commit", "-q", "-m", "remoto 2");
        G(_author, "push", "-q");
        G(_author, "push", "-q", "origin", "--delete", "feat");
    }

    static async Task UpdateScenarios(RepoUpdater u)
    {
        Console.WriteLine("Actualización de repositorios");
        async Task<RepoResult> Up(string n) => await u.UpdateAsync(Path.Combine(_zona, n.Replace('/', '\\')));

        var r = await Up("atrasado");
        Check("atrasado -> Actualizado", r.Status == RepoStatus.Updated && r.Detail.Contains("2 commit"), $"{r.Status} {r.Detail}");
        Check("guarda qué commits ha traído el pull", r.NewCommits.Count == 2 && r.NewCommits.Any(c => c.Contains("remoto a") && c.Contains("(Test)")), string.Join(" | ", r.NewCommits));

        r = await Up("grupo/anidado");
        Check("repositorio anidado -> Actualizado", r.Status == RepoStatus.Updated, $"{r.Status} {r.Detail}");

        r = await Up("atrasado");
        Check("segunda pasada -> Al día", r.Status == RepoStatus.UpToDate, $"{r.Status} {r.Detail}");

        r = await Up("conflicto");
        Check("choque de cambios -> Conflicto con el archivo", r.Status == RepoStatus.Conflict && r.Detail.Contains("a.txt") && !r.CanMerge, $"{r.Status} {r.Detail}");
        Check("el conflicto no toca el repositorio", File.ReadAllText(Path.Combine(_zona, "conflicto", "a.txt")).Trim() == "local");

        r = await Up("divergente");
        Check("divergente sin choques -> Divergente y fusionable", r.Status == RepoStatus.Diverged && r.CanMerge, $"{r.Status} {r.Detail}");

        r = await Up("roto");
        Check("remoto roto -> Error", r.Status == RepoStatus.Error && r.Detail.Contains("does not appear"), $"{r.Status} {r.Detail}");

        r = await Up("sin-remoto");
        Check("sin remoto -> Omitido", r.Status == RepoStatus.Skipped, $"{r.Status} {r.Detail}");

        r = await Up("suelto");
        Check("HEAD suelto -> Omitido", r.Status == RepoStatus.Skipped, $"{r.Status} {r.Detail}");

        r = await Up("sucio");
        Check("cambios sin guardar que chocan -> Error con HasLocalChanges", r.Status == RepoStatus.Error && r.HasLocalChanges, $"{r.Status} {r.Detail}");
        Check("el mensaje del error no incluye ruido del fetch", !r.Detail.Contains("From ") && r.Detail.Contains("a.txt"), r.Detail);

        r = await Up("falso");
        Check("falso modificado (CRLF) -> se refresca y se actualiza", r.Status == RepoStatus.Updated && r.Detail.Contains("Refrescados 1"), $"{r.Status} {r.Detail}");
        Check("el refresco no deja nada preparado para commit", G(Path.Combine(_zona, "falso"), "diff", "--cached", "--name-only") == "");

        r = await Up("real");
        Check("cambio real + falso -> Error y no toca el cambio real", r.Status == RepoStatus.Error && r.HasLocalChanges
              && File.ReadAllText(Path.Combine(_zona, "real", "lineas.txt")).Contains("cambio real"), $"{r.Status} {r.Detail}");

        // Un repositorio con un commit local que el remoto aún no tiene (se clona ahora, con el remoto ya al día).
        var adelantado = Clone("adelantado");
        Commit(adelantado, "d.txt", "local\n", "local sin subir");
        r = await Up("adelantado");
        Check("commits sin subir -> Aviso", r.Status == RepoStatus.UpToDate && r.Warnings.Any(w => w.Contains("sin subir")), $"{r.Status} {string.Join('|', r.Warnings)}");

        r = await Up("avisos");
        Check("muchos archivos sin guardar -> Aviso", r.Warnings.Any(w => w.Contains("archivos con cambios")), $"{r.Status} {string.Join('|', r.Warnings)}");
        Check("la lista dice cuántos quedan sin guardar", r.ChangedFiles.Count > 0 && r.ListLabel == $"{r.StateLabel} · {r.ChangedFiles.Count} sin guardar", r.ListLabel);
        Check("sin cambios, la lista solo dice el estado", new RepoResult { Status = RepoStatus.UpToDate }.ListLabel == "Al día");
        Check("una carpeta sin programas abiertos no avisa de git en uso", GitInstaller.RunningFromGit(Path.Combine(_zona, "nada", "cmd", "git.exe")).Count == 0);
        var propio = Environment.ProcessPath!;
        Check("detecta un programa abierto desde la carpeta", GitInstaller.RunningFromGit(Path.Combine(Path.GetDirectoryName(propio)!, "cmd", "git.exe")).Count > 0);

        r = await Up("ajeno");
        Check("historia reescrita -> Divergente sin fusión", r.Status == RepoStatus.Diverged && !r.CanMerge && r.Detail.Contains("No comparten historia"), $"{r.Status} {r.Detail}");

        r = await Up("rama-borrada");
        Check("rama remota borrada -> Error explicado", r.Status == RepoStatus.Error && r.Detail.StartsWith("La rama remota"), $"{r.Status} {r.Detail}");
        Check("comando sugerido existe", r.SuggestedCommand.Contains("branch -vv"), r.SuggestedCommand);
    }

    static async Task ActionScenarios(RepoUpdater u)
    {
        Console.WriteLine("\nAcciones para resolver");
        var pila = Path.Combine(_zona, "pila");
        var first = await u.UpdateAsync(pila);
        Check("antes de resolver, el pull se bloquea", first.Status == RepoStatus.Error && first.HasLocalChanges, $"{first.Status} {first.Detail}");

        var o = await u.StashAndPullAsync(pila);
        var content = File.ReadAllText(Path.Combine(pila, "lineas.txt"));
        Check("stash + pull -> correcto", o.Ok, o.Message);
        Check("conserva mi cambio y trae el remoto", content.Contains("mi cambio local") && content.Contains("cambio remoto"));
        Check("no deja nada en el stash", G(pila, "stash", "list") == "");

        var fusion = Path.Combine(_zona, "fusion");
        var m = await u.MergeAsync(fusion);
        Check("fusión -> correcta", m.Ok, m.Message);
        Check("crea un commit de fusión", G(fusion, "log", "--merges", "--oneline") != "");
        Check("sin marcas de conflicto", G(fusion, "status", "--porcelain") == "");
    }

    static void ScannerScenarios()
    {
        Console.WriteLine("\nBúsqueda de repositorios");
        var s = new AppSettings { Folders = new List<string> { _zona } };
        string[] Find(AppSettings x) => RepoScanner.Find(x).Select(p => Path.GetRelativePath(_zona, p).Replace('\\', '/')).ToArray();

        var found = Find(s);
        Check("encuentra los repositorios normales", found.Contains("atrasado") && found.Contains("grupo/anidado"), string.Join(", ", found));
        Check("ignora los ocultos por defecto", !found.Contains(".oculto/repo-oculto"));
        Check("no entra dentro de un repositorio", !found.Contains("sucio/vendor/interno"));

        s.IncludeHidden = true;
        Check("con IncludeHidden encuentra los ocultos", Find(s).Contains(".oculto/repo-oculto"));

        s.IncludeHidden = false;
        s.Exclusions = new List<string> { "grupo" };
        Check("exclusión por nombre", !Find(s).Contains("grupo/anidado") && Find(s).Contains("atrasado"));

        s.Exclusions = new List<string> { Path.Combine(_zona, "atrasado") };
        Check("exclusión por ruta completa", !Find(s).Contains("atrasado") && Find(s).Contains("grupo/anidado"));

        s.Exclusions = new();
        s.Depth = 1;
        Check("la profundidad limita la búsqueda", !Find(s).Contains("grupo/anidado") && Find(s).Contains("atrasado"));

        s.Depth = 4;
        s.Folders = new List<string> { _zona, Path.GetDirectoryName(_zona)! };
        Check("carpetas solapadas no repiten repositorios", Find(s).Length == Find(s).Distinct().Count());
    }

    static async Task RunnerScenarios(GitRunner git, AppSettings settings)
    {
        Console.WriteLine("\nEjecución completa");
        var events = new List<RunProgress>();
        var progress = new Progress<RunProgress>(p => { lock (events) events.Add(p); });
        var report = await UpdateRunner.RunAsync(settings, git, "prueba", progress, CancellationToken.None);
        await Task.Delay(200); // Progress<T> entrega los eventos en otro hilo

        var rec = report.Record;
        Check("revisa todos los repositorios", rec.Total == report.Results.Count && rec.Total >= 15, $"total={rec.Total}");
        Check("los contadores cuadran", rec.Updated + rec.UpToDate + rec.Skipped + rec.Problems == rec.Total,
            $"{rec.Updated}+{rec.UpToDate}+{rec.Skipped}+{rec.Problems} vs {rec.Total}");
        Check("hay problemas detectados", rec.Problems >= 4, $"problemas={rec.Problems}");
        Check("informa del progreso", events.Count >= rec.Total && events.Any(e => e.Done == rec.Total), $"eventos={events.Count}");

        await PullDateScenarioAsync();

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = false;
        try { await UpdateRunner.RunAsync(settings, git, "x", null, cts.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Check("se puede cancelar", cancelled);
    }

    /// <summary>La fecha del pull se anota al bajar cambios y se conserva cuando las siguientes ejecuciones están al día.</summary>
    static async Task PullDateScenarioAsync()
    {
        var carry = Path.Combine(_base, "zona-fechas");
        Directory.CreateDirectory(carry);
        var repo = Path.Combine(carry, "con-novedades");
        G(_base, "clone", "-q", _origin, repo);
        Commit(_author, "novedad.txt", "n\n", "novedad");
        Push();

        var s = new AppSettings { Folders = new List<string> { carry } };
        SettingsStore.Save(s);
        var c = new GitUpdater.App.AppController();
        var before = DateTime.Now.AddSeconds(-1);
        await c.RunAsync("prueba");
        var first = c.Results.Single();
        Check("al bajar cambios se anota la fecha del pull", first.Status == RepoStatus.Updated && first.PulledAt is { } d && d > before, $"{first.Status} {first.PulledAt}");

        await c.RunAsync("prueba");
        var second = c.Results.Single();
        Check("si luego está al día, se conserva la fecha anterior", second.Status == RepoStatus.UpToDate && second.PulledAt == first.PulledAt, $"{second.Status} {second.PulledAt} vs {first.PulledAt}");

        var reopened = new GitUpdater.App.AppController();
        Check("la fecha sobrevive al cerrar y abrir la aplicación", reopened.Results.Single().PulledAt == first.PulledAt, $"{reopened.Results.Single().PulledAt}");

        // Una acción de resolver que trae commits también la anota.
        File.WriteAllText(Path.Combine(repo, "lineas.txt"), Lines(1, "cambio local")); // cambia la línea 1
        var remoteLines = File.ReadAllText(Path.Combine(_author, "lineas.txt")).Replace("linea 20", "linea 20 remota");
        Commit(_author, "lineas.txt", remoteLines, "cambia la línea 20");
        Push();
        await c.RecheckAsync(repo);
        Check("antes de resolver sigue con la fecha antigua", c.Results.Single().PulledAt == first.PulledAt);
        var outcome = await c.StashAndPullAsync(repo);
        Check("resolver con stash anota una fecha nueva", c.Results.Single().PulledAt > first.PulledAt, $"{outcome.Message} / {c.Results.Single().PulledAt} vs {first.PulledAt}");
    }

    static void StorageScenarios()
    {
        Console.WriteLine("\nAjustes e historial");
        var s = new AppSettings { Folders = new List<string> { @"C:\uno", " C:\\uno ", @"C:\dos" }, Depth = 99, IntervalHours = 6, Notify = NotifyMode.Always };
        SettingsStore.Save(s);
        var back = SettingsStore.Load();
        Check("los ajustes se guardan y se leen", back.IntervalHours == 6 && back.Notify == NotifyMode.Always);
        Check("se normalizan (duplicados y rangos)", back.Folders.Count == 2 && back.Depth == 10, $"{back.Folders.Count} carpetas, depth={back.Depth}");

        File.WriteAllText(AppPaths.SettingsFile, "{ esto no es json");
        Check("un archivo de ajustes dañado no rompe nada", SettingsStore.Load().Depth == 4);

        var rec = new RunRecord { Start = DateTime.Now, End = DateTime.Now, Trigger = "prueba", Total = 1, Items = { new RepoResult { Path = "x", Status = RepoStatus.Error, Detail = "d" } } };
        for (var i = 0; i < 55; i++) HistoryStore.Append(rec);
        var runs = HistoryStore.Load();
        Check("el historial se limita a 50 ejecuciones", runs.Count == 50, $"{runs.Count}");
        Check("el historial conserva los detalles", runs[0].Items[0].Status == RepoStatus.Error && runs[0].Items[0].Detail == "d");

        HistoryStore.SaveLast(new[] { new RepoResult { Path = "p", Status = RepoStatus.Updated } });
        Check("se recuerda la última ejecución", HistoryStore.LoadLast()?.Results.Single().Status == RepoStatus.Updated);
    }
}
