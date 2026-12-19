using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

/// <summary>Un programa del que depende GitUpdater: la versión que hay y la última publicada.</summary>
public sealed record ProductVersion(string Name, string? Installed, string? Latest, string Note = "")
{
    public bool HasUpdate => Installed is not null && Latest is not null && UpdateCheck.Compare(Latest, Installed) > 0;
}

/// <summary>Mira si hay versiones nuevas de git y de .NET en sus fuentes oficiales. No descarga ni instala nada.</summary>
public static class UpdateCheck
{
    /// <summary>La serie de .NET que usa GitUpdater.</summary>
    public const int DotNetMajor = 10;
    public const string DotNetInstallerUrl = "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe";
    private const string DotNetReleases = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json";

    /// <summary>Compara número a número: «2.51.0.windows.2» es posterior a «2.51.0.windows.1».</summary>
    public static int Compare(string a, string b)
    {
        static long[] Parts(string v) => Regex.Matches(v, @"\d+").Select(m => long.Parse(m.Value)).ToArray();
        var (x, y) = (Parts(a), Parts(b));
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var d = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (d != 0) return d;
        }
        return 0;
    }

    public static async Task<ProductVersion> GitAsync(GitAccount? account, CancellationToken ct = default)
    {
        const string name = "Git for Windows";
        if (account is null) return new(name, null, null, "No está instalado.");
        var installed = await account.VersionAsync(ct);
        try { return new(name, installed, (await GitInstaller.FindLatestAsync(ct)).Version); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new(name, installed, null, "No se pudo consultar: " + ex.Message); }
    }

    /// <summary>El Desktop Runtime más nuevo de la serie instalado en el equipo, o null.</summary>
    public static string? InstalledDotNet()
    {
        var root = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var shared = Path.Combine(root, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
        if (!Directory.Exists(shared)) return null;
        return Directory.GetDirectories(shared).Select(d => Path.GetFileName(d))
            .Where(v => v.StartsWith(DotNetMajor + ".", StringComparison.Ordinal) && !v.Contains('-'))
            .OrderByDescending(v => v, Comparer<string>.Create(Compare)).FirstOrDefault();
    }

    public static async Task<ProductVersion> DotNetAsync(CancellationToken ct = default)
    {
        const string name = ".NET 10 Desktop Runtime";
        var installed = InstalledDotNet();
        // GitUpdater.exe lleva su propio .NET: sin uno en el equipo no hay nada que actualizar en Windows.
        var note = installed is null ? $"No está instalado en el equipo; GitUpdater usa el que lleva dentro ({Environment.Version})." : "";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GitUpdater", "1.0"));
            using var json = await http.GetStreamAsync(DotNetReleases, ct);
            using var doc = await JsonDocument.ParseAsync(json, cancellationToken: ct);
            return new(name, installed, doc.RootElement.GetProperty("latest-runtime").GetString(), note);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new(name, installed, null, "No se pudo consultar: " + ex.Message); }
    }
}
