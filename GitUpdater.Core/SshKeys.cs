using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

/// <summary>Una pareja de claves de ~/.ssh. Solo se lee la pública.</summary>
public sealed record SshKey(string Name, string PrivatePath, string PublicText)
{
    public string Type => PublicText.Split(' ').ElementAtOrDefault(0)?.Replace("ssh-", "") ?? "";
    public string Comment => string.Join(" ", PublicText.Split(' ').Skip(2));
}

public sealed record SshServer(string Label, string Host, string User, string? KeysPage);

public enum SshTestResult { Ok, Denied, UnknownHost, Failed }

/// <summary>Claves SSH: listar, crear, apuntar un servidor a una clave y probar el acceso. Nunca sobrescribe nada.</summary>
public sealed class SshKeys
{
    public static readonly IReadOnlyList<SshServer> Servers = new SshServer[]
    {
        new("GitHub", "github.com", "git", "https://github.com/settings/ssh/new"),
        new("GitLab", "gitlab.com", "git", "https://gitlab.com/-/user_settings/ssh_keys"),
        new("Bitbucket", "bitbucket.org", "git", "https://bitbucket.org/account/settings/ssh-keys/"),
        new("Otro servidor", "", "git", null),
    };

    private readonly string _tools;

    /// <param name="toolsDirectory">Carpeta de ssh y ssh-keygen (la de git, para probar con el mismo ssh que usa git).</param>
    public SshKeys(string directory, string toolsDirectory)
    {
        Directory = directory;
        _tools = toolsDirectory;
    }

    public string Directory { get; }
    public string ConfigPath => Path.Combine(Directory, "config");
    public string Keygen => Path.Combine(_tools, "ssh-keygen.exe");
    public string Ssh => Path.Combine(_tools, "ssh.exe");

    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
    public static string WindowsTools => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH");

    /// <summary>La carpeta de herramientas de SSH de la instalación de git, o la de Windows.</summary>
    public static string? FindTools(string? gitExe)
    {
        for (var dir = Path.GetDirectoryName(gitExe); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            var usr = Path.Combine(dir, "usr", "bin");
            if (File.Exists(Path.Combine(usr, "ssh-keygen.exe"))) return usr;
        }
        return File.Exists(Path.Combine(WindowsTools, "ssh-keygen.exe")) ? WindowsTools : null;
    }

    public List<SshKey> List()
    {
        var keys = new List<SshKey>();
        if (!System.IO.Directory.Exists(Directory)) return keys;
        foreach (var pub in System.IO.Directory.EnumerateFiles(Directory, "*.pub"))
        {
            var priv = pub[..^4];
            if (File.Exists(priv)) keys.Add(new SshKey(Path.GetFileName(priv), priv, File.ReadAllText(pub).Trim()));
        }
        return keys.OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsValidName(string name) => Regex.IsMatch(name, @"^[A-Za-z0-9_][A-Za-z0-9._-]*$") && !name.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)
        && name is not ("config" or "known_hosts" or "authorized_keys");

    public static bool IsValidHost(string host) => Regex.IsMatch(host, @"^[A-Za-z0-9][A-Za-z0-9.-]*$");

    /// <summary>
    /// Crea una clave ed25519. Con frase de paso, ssh-keygen la pide en su propia ventana: GitUpdater nunca la ve.
    /// </summary>
    public async Task<ActionOutcome> GenerateAsync(string name, string comment, bool askPassphrase, CancellationToken ct = default)
    {
        if (!IsValidName(name)) return new(false, "El nombre solo puede llevar letras, números, punto, guion y guion bajo.");
        var path = Path.Combine(Directory, name);
        if (File.Exists(path) || File.Exists(path + ".pub")) return new(false, $"Ya existe «{name}»: elige otro nombre. No se sobrescribe ninguna clave.");
        System.IO.Directory.CreateDirectory(Directory);

        var psi = new ProcessStartInfo(Keygen) { UseShellExecute = false, CreateNoWindow = !askPassphrase };
        foreach (var a in new[] { "-q", "-t", "ed25519", "-f", path, "-C", comment }) psi.ArgumentList.Add(a);
        if (!askPassphrase) { psi.ArgumentList.Add("-N"); psi.ArgumentList.Add(""); }
        ActivityLog.Info("ssh", $"Creando la clave «{name}»…");
        using var p = Process.Start(psi)!;
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0 || !File.Exists(path + ".pub")) return new(false, "No se ha creado la clave (¿se cerró la ventana de ssh-keygen?).");
        ActivityLog.Success("ssh", $"✓ clave «{name}» creada");
        return new(true, $"Clave «{name}» creada.");
    }

    // ── ~/.ssh/config ────────────────────────────────────────────────────────────

    public bool HasHost(string host) => File.Exists(ConfigPath) && File.ReadLines(ConfigPath).Any(line =>
    {
        var parts = line.Split(new[] { ' ', '\t', '=' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 && parts[0].Equals("Host", StringComparison.OrdinalIgnoreCase) && parts.Skip(1).Contains(host, StringComparer.OrdinalIgnoreCase);
    });

    public static string ConfigBlock(string host, string user, string keyName) =>
        $"Host {host}\n    HostName {host}\n    User {user}\n    IdentityFile ~/.ssh/{keyName}\n    IdentitiesOnly yes\n";

    /// <summary>Añade el servidor al final del archivo; si ya estaba, no toca nada.</summary>
    public ActionOutcome AddHost(string host, string user, string keyName)
    {
        if (!IsValidHost(host) || !IsValidHost(user) || !IsValidName(keyName)) return new(false, "Servidor, usuario o clave no válidos.");
        if (HasHost(host)) return new(false, $"«{host}» ya está en {ConfigPath}. Para cambiarlo, edita el archivo.");
        System.IO.Directory.CreateDirectory(Directory);
        var before = File.Exists(ConfigPath) ? File.ReadAllText(ConfigPath) : "";
        var gap = before.Length == 0 ? "" : before.EndsWith('\n') ? "\n" : "\n\n";
        File.AppendAllText(ConfigPath, gap + ConfigBlock(host, user, keyName), new UTF8Encoding(false));
        return new(true, $"Añadido «{host}» a {ConfigPath}.");
    }

    // ── Probar ───────────────────────────────────────────────────────────────────

    /// <summary>GitHub y compañía responden con un saludo (y a veces con código 1) cuando la clave vale.</summary>
    public static SshTestResult Classify(int exitCode, string output)
    {
        if (output.Contains("successfully authenticated", StringComparison.OrdinalIgnoreCase) || output.Contains("Welcome to GitLab", StringComparison.OrdinalIgnoreCase)
            || output.Contains("authenticated via", StringComparison.OrdinalIgnoreCase) || output.Contains("logged in as", StringComparison.OrdinalIgnoreCase)) return SshTestResult.Ok;
        if (output.Contains("Host key verification failed", StringComparison.OrdinalIgnoreCase)) return SshTestResult.UnknownHost;
        if (output.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)) return SshTestResult.Denied;
        return exitCode == 0 ? SshTestResult.Ok : SshTestResult.Failed;
    }

    public async Task<(SshTestResult Result, string Output)> TestAsync(string host, string user, string keyPath, CancellationToken ct = default)
    {
        if (!IsValidHost(host) || !IsValidHost(user)) return (SshTestResult.Failed, "Servidor no válido.");
        var psi = new ProcessStartInfo(Ssh) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-T", "-o", "BatchMode=yes", "-o", "ConnectTimeout=20", "-i", keyPath, $"{user}@{host}" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEndAsync(ct);
        var error = p.StandardError.ReadToEndAsync(ct);
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { p.Kill(true); throw; }
        var text = (await output + await error).Trim();
        ActivityLog.Info("ssh", text);
        return (Classify(p.ExitCode, text), text);
    }
}
