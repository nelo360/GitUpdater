using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

public sealed record GitResult(int ExitCode, string Stdout, string Combined)
{
    public bool Ok => ExitCode == 0;

    /// <summary>Salida estándar sin espacios sobrantes.</summary>
    public string Text => Stdout.Trim();

    /// <summary>Salida estándar y de errores juntas, en el orden en que salieron.</summary>
    public string Message => Combined.Trim();

    public IReadOnlyList<string> Lines =>
        Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
}

/// <summary>Ejecuta el git instalado en el equipo, sin ventanas y sin quedarse esperando contraseñas.</summary>
public sealed class GitRunner
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    public string Executable { get; }
    private readonly bool _batchSsh;

    private GitRunner(string executable, bool batchSsh)
    {
        Executable = executable;
        _batchSsh = batchSsh;
    }

    public static GitRunner? Create(string? configuredPath)
    {
        var exe = Locate(configuredPath);
        if (exe is null) return null;

        // Si el usuario no ha configurado cómo usar SSH, se evita que ssh se quede preguntando.
        var batch = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_SSH_COMMAND"))
                    && string.IsNullOrWhiteSpace(RunSync(exe, "config", "--get", "core.sshCommand"));
        return new GitRunner(exe, batch);
    }

    public static string? Locate(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;

        var name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), name);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { /* entrada rara en el PATH */ }
        }

        if (OperatingSystem.IsWindows())
        {
            var known = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Git", "cmd", "git.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd", "git.exe"),
            };
            return known.FirstOrDefault(File.Exists);
        }
        return null;
    }

    /// <summary>
    /// Para lo que pide el usuario contra un servidor (subir, enlazar): si el remoto es HTTP(S) deja que se abra el inicio
    /// de sesión. Con SSH no, porque no habría dónde escribir la contraseña y se quedaría esperando.
    /// </summary>
    public async Task<GitResult> RunSigningInAsync(string repo, string remote, IEnumerable<string> args, CancellationToken ct = default)
    {
        var url = await RunAsync(repo, new[] { "remote", "get-url", "--push", remote }, ct);
        var web = url.Ok && url.Text.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        return await RunAsync(repo, args, ct, TimeSpan.FromMinutes(10), interactive: web); // margen para iniciar sesión
    }

    /// <summary>Ejecuta git sin repositorio concreto (ajustes globales, credenciales…).</summary>
    public Task<GitResult> RunGlobalAsync(IEnumerable<string> args, CancellationToken ct = default, string? stdin = null) =>
        RunAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), args, ct, stdin: stdin);

    /// <param name="interactive">
    /// Permite que git y el gestor de credenciales abran sus ventanas para iniciar sesión
    /// (en las ejecuciones automáticas se desactiva para que nunca se quede esperando).
    /// </param>
    /// <param name="stdin">Texto que se envía a la entrada de git (lo usa «git credential»).</param>
    public async Task<GitResult> RunAsync(string repo, IEnumerable<string> args, CancellationToken ct = default,
        TimeSpan? timeout = null, bool interactive = false, string? stdin = null, bool silent = false,
        IReadOnlyDictionary<string, string>? env = null)
    {
        var psi = new ProcessStartInfo(Executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(repo);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.quotepath=false");
        foreach (var a in args) psi.ArgumentList.Add(a);
        // Si la lista está enseñando el avance de este repositorio, se le pide a git que lo vaya contando.
        var verbAt = RepoActivity.IsRunning(repo) ? TransferVerbAt(psi.ArgumentList) : -1;
        var progress = verbAt >= 0;
        if (progress) psi.ArgumentList.Insert(verbAt + 1, "--progress");

        psi.Environment["LC_ALL"] = "C"; // mensajes de git en inglés para poder interpretarlos
        foreach (var (key, value) in env ?? new Dictionary<string, string>()) psi.Environment[key] = value;
        if (!interactive)
        {
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
            psi.Environment["GCM_INTERACTIVE"] = "never";
            if (_batchSsh) psi.Environment["GIT_SSH_COMMAND"] = "ssh -o BatchMode=yes -o ConnectTimeout=20";
        }

        var stdout = new StringBuilder();
        var all = new StringBuilder();
        var gate = new object();

        // Registro de actividad: las consultas internas van como «detalle» y no ensucian la consola.
        var argList = args as IReadOnlyList<string> ?? args.ToList();
        var quiet = IsReadOnly(argList);
        var source = SameFolder(repo, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ? "git" : Path.GetFileName(repo.TrimEnd('\\', '/'));
        var level = (LogLevel normal) => quiet ? LogLevel.Detail : normal;
        const int MaxOutputLines = 40;
        var shown = 0;
        var hidden = 0;
        var secret = silent || argList.Contains("credential") || argList.Contains("credential-store"); // su salida puede llevar contraseñas: no se registra
        void Log(LogLevel l, string text) { if (!silent) ActivityLog.Write(l, source, text); } // las revisiones de fondo no llenan el registro
        void LogLine(string text)
        {
            if (secret) return;
            if (Interlocked.Increment(ref shown) <= MaxOutputLines) ActivityLog.Write(level(LogLevel.Output), source, text);
            else Interlocked.Increment(ref hidden);
        }
        Log(level(LogLevel.Command), "$ git " + string.Join(' ', argList.Select(Quote)));
        var clock = Stopwatch.StartNew();

        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (gate) { stdout.AppendLine(e.Data); all.AppendLine(e.Data); }
            LogLine(e.Data);
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            // Las líneas de avance solo sirven para la barra: ni al registro ni al mensaje.
            if (progress && ProgressLine.Match(e.Data) is { Success: true } step)
            {
                if (!step.Groups["remote"].Success && step.Groups["percent"].Success && PhaseLabel(step.Groups["phase"].Value) is { } label)
                    RepoActivity.Report(repo, label, int.Parse(step.Groups["percent"].Value));
                return;
            }
            lock (gate) { all.AppendLine(e.Data); }
            LogLine(e.Data);
        };

        p.Start();
        if (stdin is not null) await p.StandardInput.WriteAsync(stdin).ConfigureAwait(false);
        p.StandardInput.Close();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? DefaultTimeout);
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* ya había terminado */ }
            if (ct.IsCancellationRequested)
            {
                Log(level(LogLevel.Warning), "⊘ cancelado");
                throw;
            }
            Log(level(LogLevel.Error), $"✗ tiempo de espera agotado ({clock.Elapsed.TotalSeconds:0} s): git no respondió");
            return new GitResult(-1, "", "Tiempo de espera agotado: git no respondió.");
        }

        p.WaitForExit(); // vacía los últimos datos pendientes de las salidas
        if (hidden > 0) Log(level(LogLevel.Output), $"… {hidden} líneas más");
        var seconds = clock.Elapsed.TotalSeconds;
        Log(p.ExitCode == 0 ? level(LogLevel.Success) : level(LogLevel.Error),
            p.ExitCode == 0 ? $"✓ listo ({seconds:0.0} s)" : $"✗ código {p.ExitCode} ({seconds:0.0} s)");
        lock (gate) return new GitResult(p.ExitCode, stdout.ToString(), all.ToString());
    }

    private static readonly Regex ProgressLine = new(
        @"^(?<remote>remote: )?(?<phase>Enumerating objects|Counting objects|Compressing objects|Receiving objects|Writing objects|Resolving deltas|Unpacking objects|Updating files):\s+((?<percent>\d+)%|\d+)");

    private static string? PhaseLabel(string phase) => phase switch
    {
        "Receiving objects" or "Unpacking objects" => "Bajando",
        "Writing objects" => "Subiendo",
        "Resolving deltas" or "Updating files" => "Aplicando",
        _ => null,
    };

    /// <summary>Dónde está «fetch», «pull» o «push» entre los argumentos (−1 si no es ninguno: «stash push» no cuenta).</summary>
    private static int TransferVerbAt(IList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is "-c" or "-C") { i++; continue; }
            if (args[i].StartsWith('-')) continue;
            return args[i] is "fetch" or "pull" or "push" ? i : -1;
        }
        return -1;
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static string Quote(string arg) => arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"') ? arg : "\"" + arg.Replace("\"", "\\\"") + "\"";

    private static readonly HashSet<string> ReadVerbs = new(StringComparer.Ordinal)
    {
        "rev-parse", "config", "status", "symbolic-ref", "rev-list", "log", "merge-base", "merge-tree", "diff", "for-each-ref",
        "ls-files", "show", "cat-file", "hash-object", "check-ref-format", "version", "describe", "ls-tree",
    };

    /// <summary>Comandos que solo consultan (no cambian nada ni hablan con el servidor): se registran como detalle.</summary>
    private static bool IsReadOnly(IReadOnlyList<string> args)
    {
        var rest = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "-c") { i++; continue; } // «-c clave=valor» que se pasa delante del comando
            rest.Add(args[i]);
        }
        var verb = rest.FirstOrDefault(a => !a.StartsWith('-'));
        if (verb is null) return true;
        if (verb == "config") // leer un valor es consulta; asignarlo o quitarlo, no
            return rest.Contains("--get") || rest.Contains("--get-all")
                   || (rest.Count(a => !a.StartsWith('-')) <= 2 && !rest.Any(a => a.StartsWith("--unset") || a == "--add" || a == "--replace-all"));
        if (ReadVerbs.Contains(verb)) return true;
        if (verb == "remote") return rest.Count == 1 || rest.Contains("get-url");
        if (verb == "branch") return rest.Contains("--show-current");
        return false;
    }

    private static string RunSync(string exe, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            return output;
        }
        catch
        {
            return "";
        }
    }
}
