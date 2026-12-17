using System.Diagnostics;
using System.Text;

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

    /// <summary>Ejecuta git sin repositorio concreto (ajustes globales, credenciales…).</summary>
    public Task<GitResult> RunGlobalAsync(IEnumerable<string> args, CancellationToken ct = default, string? stdin = null) =>
        RunAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), args, ct, stdin: stdin);

    /// <param name="interactive">
    /// Permite que git y el gestor de credenciales abran sus ventanas para iniciar sesión
    /// (en las ejecuciones automáticas se desactiva para que nunca se quede esperando).
    /// </param>
    /// <param name="stdin">Texto que se envía a la entrada de git (lo usa «git credential»).</param>
    public async Task<GitResult> RunAsync(string repo, IEnumerable<string> args, CancellationToken ct = default,
        TimeSpan? timeout = null, bool interactive = false, string? stdin = null)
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

        psi.Environment["LC_ALL"] = "C"; // mensajes de git en inglés para poder interpretarlos
        if (!interactive)
        {
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
            psi.Environment["GCM_INTERACTIVE"] = "never";
            if (_batchSsh) psi.Environment["GIT_SSH_COMMAND"] = "ssh -o BatchMode=yes -o ConnectTimeout=20";
        }

        var stdout = new StringBuilder();
        var all = new StringBuilder();
        var gate = new object();

        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (gate) { stdout.AppendLine(e.Data); all.AppendLine(e.Data); }
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (gate) { all.AppendLine(e.Data); }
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
            if (ct.IsCancellationRequested) throw;
            return new GitResult(-1, "", "Tiempo de espera agotado: git no respondió.");
        }

        p.WaitForExit(); // vacía los últimos datos pendientes de las salidas
        lock (gate) return new GitResult(p.ExitCode, stdout.ToString(), all.ToString());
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
