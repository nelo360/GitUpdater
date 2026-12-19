namespace GitUpdater.Core;

/// <summary>Los colores de un tema, como «#RRGGBB».</summary>
public sealed record Theme(string Key, string Label, bool Dark)
{
    public bool Mono { get; init; }
    public string Window { get; init; } = "#F0F0F0";
    public string Surface { get; init; } = "#FFFFFF";
    public string Text { get; init; } = "#202020";
    public string Muted { get; init; } = "#6E6E6E";
    public string Border { get; init; } = "#C8C8C8";
    public string Link { get; init; } = "#005AB4";
    public string Selection { get; init; } = "#0078D7";
    public string SelectionText { get; init; } = "#FFFFFF";
    public string Console { get; init; } = "#FAFAFA";
    public string Command { get; init; } = "#285AA0";
    public string Success { get; init; } = "#1E823C";
    public string Warning { get; init; } = "#BE7800";
    public string Error { get; init; } = "#B22222";
    public string Added { get; init; } = "#146E28";
    public string AddedBack { get; init; } = "#E4F6E6";
    public string Removed { get; init; } = "#AA1E1E";
    public string RemovedBack { get; init; } = "#FDE8E6";
    public string Code { get; init; } = "#F2F2F2";

    /// <summary>Colores de serie de las filas; lo que falte usa el del tema claro.</summary>
    public IReadOnlyDictionary<string, string> Rows { get; init; } = new Dictionary<string, string>();

    public string RowDefault(string key) => Rows.TryGetValue(key, out var hex) ? hex : RowColors.All.First(c => c.Key == key).Default;
}

public static class Themes
{
    public const string Auto = "auto", Light = "light", DarkKey = "dark";

    private static Dictionary<string, string> Rows(string upToDate, string updated, string push, string behind, string skipped, string diverged, string conflict, string error) => new()
    {
        [nameof(RepoStatus.UpToDate)] = upToDate, [nameof(RepoStatus.Updated)] = updated, [RowColors.PendingPush] = push,
        [nameof(RepoStatus.Behind)] = behind, [nameof(RepoStatus.Skipped)] = skipped, [nameof(RepoStatus.Diverged)] = diverged,
        [nameof(RepoStatus.Conflict)] = conflict, [nameof(RepoStatus.Error)] = error,
    };

    public static readonly IReadOnlyList<Theme> All = new[]
    {
        new Theme(Light, "Claro", false),
        new Theme(DarkKey, "Oscuro", true)
        {
            Window = "#202020", Surface = "#2B2B2B", Text = "#EDEDED", Muted = "#A0A0A0", Border = "#444444", Link = "#4CC2FF",
            Selection = "#2F6690", Console = "#1A1A1A", Command = "#7FB4FF", Success = "#6FD08C", Warning = "#E5B567", Error = "#FF8A80",
            Added = "#8FE3A5", AddedBack = "#1E3A26", Removed = "#FF9E96", RemovedBack = "#47221F", Code = "#383838",
            Rows = Rows("#2B2B2B", "#24472F", "#43345A", "#23405C", "#3A3A3A", "#574A1C", "#64381C", "#5E2B28"),
        },
        new Theme("console", "Consola", true)
        {
            Mono = true,
            Window = "#050A05", Surface = "#0A110A", Text = "#4DFF7A", Muted = "#2FB455", Border = "#1C5A2C", Link = "#B6FFC8",
            Selection = "#1F6B33", SelectionText = "#E8FFEE", Console = "#000000", Command = "#B6FFC8", Success = "#4DFF7A",
            Warning = "#E5E54D", Error = "#FF6B5A", Added = "#4DFF7A", AddedBack = "#0E2A14", Removed = "#FF6B5A", RemovedBack = "#2E100C", Code = "#132013",
            Rows = Rows("#0A110A", "#12361C", "#0F2F2F", "#10261A", "#171C17", "#33330A", "#3A2408", "#3A1410"),
        },
        new Theme("nord", "Nord", true)
        {
            Window = "#2E3440", Surface = "#3B4252", Text = "#ECEFF4", Muted = "#A7B1C2", Border = "#4C566A", Link = "#88C0D0",
            Selection = "#5E81AC", Console = "#292E39", Command = "#8FB6DD", Success = "#A3BE8C", Warning = "#EBCB8B", Error = "#E8939B",
            Added = "#B9D4A2", AddedBack = "#3C4A3F", Removed = "#EBA9AF", RemovedBack = "#4F3A45", Code = "#434C5E",
            Rows = Rows("#3B4252", "#46584A", "#4F4766", "#3F5573", "#434954", "#6B5F3F", "#75503F", "#6E3F47"),
        },
        new Theme("solarized", "Solarized claro", false)
        {
            Window = "#EEE8D5", Surface = "#FDF6E3", Text = "#3F5258", Muted = "#6F8287", Border = "#D3CBB4", Link = "#1F74B4",
            Selection = "#268BD2", Console = "#FDF6E3", Command = "#1F74B4", Success = "#5F7300", Warning = "#8F6B00", Error = "#C42B28",
            Added = "#5F7300", AddedBack = "#EDF0C8", Removed = "#C42B28", RemovedBack = "#FADFD3", Code = "#EEE8D5",
            Rows = Rows("#FDF6E3", "#E3EDC4", "#E6DDF0", "#D6E8F0", "#E8E3D3", "#F5E6B3", "#F6D9B8", "#F5CFC4"),
        },
        new Theme("midnight", "Medianoche", true)
        {
            Window = "#1E1F29", Surface = "#282A36", Text = "#F8F8F2", Muted = "#9AA2C8", Border = "#44475A", Link = "#8BE9FD",
            Selection = "#6D5A99", Console = "#191A21", Command = "#8BE9FD", Success = "#50FA7B", Warning = "#F1FA8C", Error = "#FF7B7B",
            Added = "#50FA7B", AddedBack = "#1F3D2B", Removed = "#FF8A8A", RemovedBack = "#47262E", Code = "#343746",
            Rows = Rows("#282A36", "#24503A", "#46365F", "#24485A", "#343644", "#55552A", "#664326", "#5F2A36"),
        },
    };

    /// <summary>El tema que toca: «automático» sigue a Windows; una clave desconocida es el claro.</summary>
    public static Theme Resolve(string key, bool systemIsDark)
    {
        if (key == Auto) key = systemIsDark ? DarkKey : Light;
        return All.FirstOrDefault(t => t.Key == key) ?? All[0];
    }
}
