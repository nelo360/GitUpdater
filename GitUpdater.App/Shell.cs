using System.Diagnostics;
using Microsoft.Win32;

namespace GitUpdater.App;

/// <summary>Abrir carpetas, terminales y editores desde la tabla de repositorios.</summary>
public static class Shell
{
    /// <summary>Texto negro o blanco, el que se lea mejor sobre ese fondo.</summary>
    public static Color TextOn(Color back) => back.R * 299 + back.G * 587 + back.B * 114 > 128_000 ? Color.Black : Color.White;

    public static void OpenFolder(string path)
    {
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add(path);
        Process.Start(psi);
    }

    public static void OpenTerminal(string path)
    {
        // Windows Terminal si está; si no, una ventana de PowerShell.
        if (FindOnPath("wt.exe") is { } wt)
        {
            var psi = new ProcessStartInfo(wt) { UseShellExecute = false };
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add(path);
            Process.Start(psi);
            return;
        }
        Process.Start(new ProcessStartInfo("powershell.exe") { Arguments = "-NoExit", WorkingDirectory = path, UseShellExecute = true });
    }

    /// <summary>Devuelve false si Visual Studio Code no está instalado (o no está en el PATH).</summary>
    public static bool OpenVsCode(string path)
    {
        var code = FindOnPath("code.cmd");
        if (code is null) return false;
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add($"\"{code}\" \"{path}\"");
        Process.Start(psi);
        return true;
    }

    public static string? FindOnPath(string fileName)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { /* entrada rara en el PATH */ }
        }
        return null;
    }

    private static Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Los repositorios de la lista, para distinguir por su carpeta a los que se llaman igual.</summary>
    public static void KnowRepos(IEnumerable<string> paths) => _names = GitUpdater.Core.RepoNames.Of(paths);

    /// <summary>El nombre con el que se enseña un repositorio.</summary>
    public static string Name(string path) =>
        _names.TryGetValue(path, out var name) ? name : GitUpdater.Core.RepoNames.Of(new[] { path })[path];

    /// <summary>Sustituye la carpeta personal por ~ para acortar las rutas en pantalla.</summary>
    public static string Shorten(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..] : path;
    }
}

/// <summary>Arranque automático con Windows, solo para el usuario actual (no pide permisos de administrador).</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GitUpdater";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            // Se registra la ruta actual del .exe: si se mueve, basta con abrirlo una vez para que se actualice.
            key.SetValue(ValueName, $"\"{Application.ExecutablePath}\" --background");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
