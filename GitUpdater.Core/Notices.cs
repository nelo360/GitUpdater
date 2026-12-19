namespace GitUpdater.Core;

/// <summary>Claves de las tareas de las que se puede avisar y de los botones del aviso.</summary>
public static class NotifyOptions
{
    public const string Manual = "manual", Automatic = "auto", OnStart = "start", Check = "check", Actions = "actions";
    public const string Details = "details", Push = "push", Retry = "retry", Snooze = "snooze";
    public const string WindowsStyle = "windows", BarStyle = "bar";

    public static readonly IReadOnlyList<(string Key, string Label)> Tasks = new[]
    {
        (Manual, "Actualización manual"), (Automatic, "Actualización automática"), (OnStart, "Al iniciar"),
        (Check, "Comprobar"), (Actions, "Subir, clonar y otras acciones largas"),
    };

    public static readonly IReadOnlyList<(string Key, string Label)> Buttons = new[]
    {
        (Details, "Ver detalles"), (Push, "Subir pendientes"), (Retry, "Reintentar los que fallan"), (Snooze, "Posponer 1 hora"),
    };

    public static string ButtonText(string key, int pushable) => key switch
    {
        Push => $"Subir ({pushable})", Retry => "Reintentar", Snooze => "Posponer", _ => "Ver detalles",
    };
}

/// <summary>Lo que dice un aviso y qué botones lleva.</summary>
public sealed record Notice(string Title, string Body, bool Problem, int Pushable, IReadOnlyList<string> Buttons);

public static class Notices
{
    private static string TaskOf(string trigger) => trigger switch
    {
        "automática" => NotifyOptions.Automatic, "al iniciar" => NotifyOptions.OnStart, "comprobación" => NotifyOptions.Check, _ => NotifyOptions.Manual,
    };

    /// <summary>El aviso de una ejecución terminada, o null si los ajustes dicen que no se avise.</summary>
    public static Notice? ForRun(RunRecord rec, IReadOnlyList<RepoResult> results, AppSettings s)
    {
        var pushable = results.Count(r => r.CanPush);
        if (s.Notify == NotifyMode.Never || !s.NotifyTasks.Contains(TaskOf(rec.Trigger))) return null;
        // «Solo si hay algo que hacer»: problemas o commits por subir.
        if (s.Notify == NotifyMode.OnProblems && rec.Problems == 0 && pushable == 0) return null;

        var parts = new List<string> { $"{rec.Updated} actualizados" };
        if (pushable > 0) parts.Add($"{pushable} por subir");
        if (rec.Behind > 0) parts.Add($"{rec.Behind} por bajar");
        if (rec.Problems > 0) parts.Add($"{rec.Problems} con problemas");
        var body = string.Join(" · ", parts);
        if (results.FirstOrDefault(r => r.Status.IsProblem()) is { } bad)
            body += $"\n{System.IO.Path.GetFileName(bad.Path.TrimEnd('\\', '/'))}: {bad.Detail.Split('\n')[0].Trim()}";

        var title = rec.Trigger == "comprobación" ? "Comprobación terminada" : "Actualización terminada";
        return new Notice(title, body, rec.Problems > 0, pushable, ButtonsFor(s, pushable, rec.Problems));
    }

    /// <summary>El aviso de una acción suelta (subir, clonar…).</summary>
    public static Notice? ForAction(string what, bool ok, string message, AppSettings s)
    {
        if (s.Notify == NotifyMode.Never || !s.NotifyTasks.Contains(NotifyOptions.Actions)) return null;
        if (s.Notify == NotifyMode.OnProblems && ok) return null;
        return new Notice(ok ? "Terminado" : "Ha fallado", $"{what}\n{message.Split('\n')[0].Trim()}".Trim(), !ok, 0, ButtonsFor(s, 0, 0));
    }

    public static IReadOnlyList<string> ButtonsFor(AppSettings s, int pushable, int problems) => NotifyOptions.Buttons
        .Select(b => b.Key)
        .Where(k => s.NotifyButtons.Contains(k) && (k != NotifyOptions.Push || pushable > 0) && (k != NotifyOptions.Retry || problems > 0))
        .ToList();
}
