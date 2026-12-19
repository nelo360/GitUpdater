namespace GitUpdater.Core;

/// <summary>Un color configurable de la lista: clave con la que se guarda, nombre que se enseña y color de serie.</summary>
public sealed record RowColor(string Key, string Label, string Default);

/// <summary>Colores de las filas según el estado del repositorio.</summary>
public static class RowColors
{
    /// <summary>Al día o actualizado, pero con commits que aún no se han subido.</summary>
    public const string PendingPush = "PendingPush";

    public static readonly IReadOnlyList<RowColor> All = new RowColor[]
    {
        new(nameof(RepoStatus.UpToDate), RepoStatus.UpToDate.Label(), "#FFFFFF"),
        new(nameof(RepoStatus.Updated), RepoStatus.Updated.Label(), "#C8EBC9"),
        new(PendingPush, "Por subir", "#E5D4F7"),
        new(nameof(RepoStatus.Behind), RepoStatus.Behind.Label(), "#CBE0FA"),
        new(nameof(RepoStatus.Skipped), RepoStatus.Skipped.Label(), "#E4E4E4"),
        new(nameof(RepoStatus.Diverged), RepoStatus.Diverged.Label(), "#FFE59A"),
        new(nameof(RepoStatus.Conflict), RepoStatus.Conflict.Label(), "#FFC59A"),
        new(nameof(RepoStatus.Error), RepoStatus.Error.Label(), "#F7B4AE"),
    };

    public static string KeyFor(RepoResult r) => r.CanPush ? PendingPush : r.Status.ToString();

    /// <summary>El color elegido por el usuario («#RRGGBB») o, si no hay uno válido, el de serie.</summary>
    public static string Of(IReadOnlyDictionary<string, string> chosen, string key, Theme? theme = null) =>
        chosen.TryGetValue(key, out var hex) && IsValid(hex) ? hex : (theme ?? Themes.All[0]).RowDefault(key);

    private static bool IsValid(string hex) => hex is { Length: 7 } && hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit);
}
