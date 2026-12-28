using System.Text.Json;
using System.Text.Json.Serialization;

namespace GitUpdater.Core;

/// <summary>Protocolo preferido para los remotos; Any = el de cada dirección.</summary>
public enum RemoteProtocol { Any, Https, Ssh }

public enum NotifyMode { Never, OnProblems, Always }

/// <summary>Qué puede hacer el doble clic sobre un repositorio de la lista (clave que se guarda y nombre que se enseña).</summary>
public static class DoubleClickActions
{
    public const string Folder = "folder", Terminal = "terminal", VsCode = "vscode", Web = "web", History = "history",
        Refs = "refs", Commit = "commit", Stash = "stash", Check = "check", Update = "update";

    public static readonly IReadOnlyList<(string Key, string Label)> All = new[]
    {
        (Folder, "Abrir la carpeta"), (Terminal, "Abrir terminal aquí"), (VsCode, "Abrir en Visual Studio Code"),
        (Web, "Abrir en la web"), (History, "Ver historial y README"), (Refs, "Ramas y tags"), (Commit, "Hacer commit"),
        (Stash, "Stash (cambios guardados)"), (Check, "Comprobar este repositorio"), (Update, "Actualizar este repositorio"),
    };
}

public sealed class AppSettings
{
    /// <summary>Carpetas donde se buscan repositorios.</summary>
    public List<string> Folders { get; set; } = DefaultFolders();

    /// <summary>Niveles de subcarpetas que se revisan dentro de cada carpeta.</summary>
    public int Depth { get; set; } = 4;

    public bool IncludeHidden { get; set; }

    /// <summary>Nombres de carpeta o rutas completas que se ignoran.</summary>
    public List<string> Exclusions { get; set; } = new();

    /// <summary>Ruta de git.exe; vacío = buscarlo automáticamente.</summary>
    public string GitPath { get; set; } = "";

    public bool StartWithWindows { get; set; }

    /// <summary>Ejecutar automáticamente al abrir la aplicación.</summary>
    public bool RunOnStart { get; set; }

    /// <summary>Ejecutar cada X horas mientras la aplicación esté abierta (0 = solo manual).</summary>
    public int IntervalHours { get; set; }

    public NotifyMode Notify { get; set; } = NotifyMode.OnProblems;

    /// <summary>Al apagar, avisar si quedan commits sin subir (y, si se pide, también cambios sin commit).</summary>
    public bool WarnOnShutdown { get; set; } = true;
    public bool ShutdownIncludesChanges { get; set; }

    /// <summary>Al actualizar, crear en local las ramas que aparezcan en el servidor.</summary>
    public bool DownloadNewBranches { get; set; } = true;

    public RemoteProtocol Protocol { get; set; } = RemoteProtocol.Any;

    /// <summary>Colorear las filas de la lista según el estado.</summary>
    public bool ColorRows { get; set; } = true;

    /// <summary>Colores cambiados por el usuario (estado → «#RRGGBB»); los demás usan el de serie.</summary>
    public Dictionary<string, string> StatusColors { get; set; } = new();

    /// <summary>Clave del tema (ver <see cref="Themes"/>) o «auto» para seguir a Windows.</summary>
    public string Theme { get; set; } = Themes.Light;

    /// <summary>Colores de fila cambiados en los temas que no son el claro (tema → estado → «#RRGGBB»).</summary>
    public Dictionary<string, Dictionary<string, string>> ThemeColors { get; set; } = new();

    /// <summary>Los colores de fila cambiados por el usuario en ese tema.</summary>
    public Dictionary<string, string> ColorsOf(string theme) =>
        theme == Themes.Light ? StatusColors : ThemeColors.TryGetValue(theme, out var c) ? c : new Dictionary<string, string>();

    /// <summary>Acción del doble clic en la lista (ver <see cref="DoubleClickActions"/>).</summary>
    public string DoubleClick { get; set; } = DoubleClickActions.Folder;

    /// <summary>Mirar una vez al día si hay versiones nuevas de git y .NET, y avisar.</summary>
    public bool CheckToolUpdates { get; set; } = true;

    /// <summary>Días que se conservan los registros y cuánto pueden ocupar en total.</summary>
    public int LogKeepDays { get; set; } = 14;
    public int LogMaxMB { get; set; } = 50;

    /// <summary>Avisos de la versión completa (ver <see cref="NotifyOptions"/>).</summary>
    public string NotifyStyle { get; set; } = NotifyOptions.WindowsStyle;
    public List<string> NotifyTasks { get; set; } = new() { NotifyOptions.Manual, NotifyOptions.Automatic, NotifyOptions.OnStart, NotifyOptions.Actions };
    public List<string> NotifyButtons { get; set; } = new() { NotifyOptions.Details, NotifyOptions.Push, NotifyOptions.Retry };
    /// <summary>Segundos que dura la mini barra; 0 = hasta cerrarla.</summary>
    public int NotifySeconds { get; set; } = 10;
    public bool NotifySound { get; set; }
    public bool NotifyQuietFullscreen { get; set; } = true;

    /// <summary>A partir de cuántos archivos con cambios sin commit se avisa.</summary>
    public int DirtyWarningThreshold { get; set; } = 25;

    /// <summary>Repositorios que se actualizan a la vez.</summary>
    public int Parallelism { get; set; } = 4;

    /// <summary>La consola de actividad de la ventana principal está desplegada.</summary>
    public bool ConsoleVisible { get; set; }

    /// <summary>La consola enseña también las consultas internas de git.</summary>
    public bool ConsoleDetail { get; set; }

    /// <summary>Orden de las columnas de la lista de repositorios, si el usuario lo ha cambiado.</summary>
    public List<string> ColumnOrder { get; set; } = new();

    /// <summary>Tamaño de la ventana y ancho de las columnas tal como los dejó el usuario.</summary>
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    /// <summary>Alto del panel de detalle y de la consola; 0 = el de serie.</summary>
    public int DetailHeight { get; set; }
    public int ConsoleHeight { get; set; }
    /// <summary>Alto del mensaje en la ventana del commit; 0 = según lo largo que sea.</summary>
    public int CommitMessageHeight { get; set; }
    public Dictionary<string, float> ColumnWidths { get; set; } = new();

    /// <summary>A qué remotos se sube en los repositorios con varios («ruta|remoto» → sí o no).</summary>
    public Dictionary<string, bool> PushRemotes { get; set; } = new();

    /// <summary>Columnas de la lista que el usuario ha quitado; «null» si no ha elegido (salen las de serie).</summary>
    public List<string>? HiddenColumns { get; set; }

    /// <summary>Las columnas opcionales, que no salen hasta que se piden.</summary>
    public static readonly string[] DefaultHiddenColumns = { "Servidor", "Cambios", "OtrasRamas", "Carpeta", "UltCommit", "UltTag" };

    /// <summary>Enseñar la columna con la ruta completa, además del nombre.</summary>
    public bool ShowPath { get; set; } = true;

    public AppSettings Clone() => new()
    {
        ShowPath = ShowPath,
        PushRemotes = new Dictionary<string, bool>(PushRemotes),
        ConsoleVisible = ConsoleVisible,
        ConsoleDetail = ConsoleDetail,
        Folders = new List<string>(Folders),
        Depth = Depth,
        IncludeHidden = IncludeHidden,
        Exclusions = new List<string>(Exclusions),
        GitPath = GitPath,
        StartWithWindows = StartWithWindows,
        RunOnStart = RunOnStart,
        IntervalHours = IntervalHours,
        Notify = Notify,
        WarnOnShutdown = WarnOnShutdown,
        ShutdownIncludesChanges = ShutdownIncludesChanges,
        DownloadNewBranches = DownloadNewBranches,
        Protocol = Protocol,
        ColorRows = ColorRows,
        StatusColors = new Dictionary<string, string>(StatusColors),
        Theme = Theme,
        NotifyStyle = NotifyStyle,
        NotifyTasks = new List<string>(NotifyTasks),
        NotifyButtons = new List<string>(NotifyButtons),
        NotifySeconds = NotifySeconds,
        NotifySound = NotifySound,
        NotifyQuietFullscreen = NotifyQuietFullscreen,
        LogKeepDays = LogKeepDays,
        LogMaxMB = LogMaxMB,
        CheckToolUpdates = CheckToolUpdates,
        DoubleClick = DoubleClick,
        ThemeColors = ThemeColors.ToDictionary(p => p.Key, p => new Dictionary<string, string>(p.Value)),
        DirtyWarningThreshold = DirtyWarningThreshold,
        Parallelism = Parallelism,
    };

    public static List<string> DefaultFolders()
    {
        var list = new List<string>();
        foreach (var f in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                     Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                 })
        {
            if (!string.IsNullOrWhiteSpace(f) && !list.Contains(f, StringComparer.OrdinalIgnoreCase)) list.Add(f);
        }
        return list;
    }

    /// <summary>Deja los valores dentro de rangos razonables.</summary>
    public void Normalize()
    {
        Folders = Folders.Select(f => f.Trim()).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Exclusions = Exclusions.Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Depth = Math.Clamp(Depth, 0, 10);
        IntervalHours = Math.Clamp(IntervalHours, 0, 168);
        DirtyWarningThreshold = Math.Clamp(DirtyWarningThreshold, 1, 100000);
        Parallelism = Math.Clamp(Parallelism, 1, 16);
        LogKeepDays = Math.Clamp(LogKeepDays, 1, 365);
        LogMaxMB = Math.Clamp(LogMaxMB, 5, 1000);
        GitPath = GitPath.Trim();
    }
}

public static class AppPaths
{
    /// <summary>Registro de actividad: un archivo .log por día.</summary>
    public static string LogsDir => Path.Combine(DataDir, "logs");

    /// <summary>%AppData%\GitUpdater (o la carpeta de la variable GITUPDATER_DATA, que usan las pruebas).</summary>
    public static string DataDir
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("GITUPDATER_DATA");
            var dir = !string.IsNullOrWhiteSpace(custom)
                ? custom
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GitUpdater");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string HistoryFile => Path.Combine(DataDir, "history.json");
    public static string LastRunFile => Path.Combine(DataDir, "last-run.json");

    /// <summary>Fecha del último pull con cambios de cada repositorio.</summary>
    public static string PullDatesFile => Path.Combine(DataDir, "pull-dates.json");
    public static string PushDatesFile => Path.Combine(DataDir, "push-dates.json");
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static T? ReadFile<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;
        }
        catch
        {
            return null; // archivo dañado: se empieza de cero
        }
    }

    public static void WriteFile<T>(string path, T value)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        File.Move(temp, path, overwrite: true);
    }
}

public static class SettingsStore
{
    public static AppSettings Load()
    {
        var s = Json.ReadFile<AppSettings>(AppPaths.SettingsFile) ?? new AppSettings();
        s.Normalize();
        return s;
    }

    public static void Save(AppSettings settings)
    {
        settings.Normalize();
        Json.WriteFile(AppPaths.SettingsFile, settings);
    }
}
