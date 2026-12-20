using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Lo que hace cada opción del menú de la bandeja.</summary>
public sealed record TrayActions(
    Action Open, Action Update, Action Check, Action Push, Action Cancel,
    Action Explore, Action Settings, Action Help, Action PauseChanged, Action Exit);

/// <summary>Menú del icono de la bandeja. Se pone al día cada vez que se abre.</summary>
public sealed class TrayMenu : ContextMenuStrip
{
    private const int MaxProblems = 15;

    private readonly AppController _c;
    private readonly TrayActions _actions;
    private readonly ToolStripMenuItem _update = new("Actualizar ahora");
    private readonly ToolStripMenuItem _check = new("Comprobar (sin actualizar)");
    private readonly ToolStripMenuItem _push = new("Subir todo lo pendiente…");
    private readonly ToolStripMenuItem _cancel = new("Cancelar") { Available = false };
    private readonly ToolStripMenuItem _problems = new("Con problemas") { Available = false };
    private readonly ToolStripMenuItem _pause = new("Pausar las actualizaciones automáticas") { CheckOnClick = true };
    private readonly ToolStripMenuItem _settings = new("Ajustes…");

    /// <summary>Las actualizaciones automáticas están en pausa (hasta que se quite o se reinicie la aplicación).</summary>
    public bool Paused => _pause.Checked;

    /// <summary>Indica si la ventana tiene una acción en marcha (subir, hacer commit…).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<bool> WindowBusy { get; set; } = () => false;

    public TrayMenu(AppController controller, TrayActions actions)
    {
        _c = controller;
        _actions = actions;

        var open = new ToolStripMenuItem("Abrir GitUpdater");
        open.Font = new Font(open.Font, FontStyle.Bold);
        open.Click += (_, _) => _actions.Open();
        _update.Click += (_, _) => _actions.Update();
        _check.Click += (_, _) => _actions.Check();
        _push.Click += (_, _) => _actions.Push();
        _cancel.Click += (_, _) => _actions.Cancel();
        var explore = new ToolStripMenuItem("Explorar remoto…");
        explore.Click += (_, _) => _actions.Explore();
        _pause.CheckedChanged += (_, _) => _actions.PauseChanged();
        _settings.Click += (_, _) => _actions.Settings();
        var help = new ToolStripMenuItem("Ayuda e información");
        help.Click += (_, _) => _actions.Help();
        var exit = new ToolStripMenuItem("Salir");
        exit.Click += (_, _) => _actions.Exit();

        Items.AddRange(new ToolStripItem[]
        {
            open, new ToolStripSeparator(),
            _update, _check, _push, _cancel, _problems, new ToolStripSeparator(),
            explore, _pause, _settings, help, new ToolStripSeparator(),
            exit,
        });
        Opening += (_, _) => Sync();
    }

    /// <summary>Ajusta qué opciones se ven y cuáles se pueden usar.</summary>
    public void Sync()
    {
        var busy = _c.IsRunning || WindowBusy();
        _update.Enabled = _check.Enabled = _push.Enabled = _settings.Enabled = !busy;
        _cancel.Available = busy;
        _pause.Enabled = _pause.Checked || _c.Settings.IntervalHours > 0 || _c.Settings.RunOnStart;
        ListProblems();
    }

    private void ListProblems()
    {
        foreach (var old in _problems.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose();
        _problems.DropDownItems.Clear();

        var bad = _c.Results.Where(r => r.Status.IsProblem()).OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
        _problems.Available = bad.Count > 0;
        _problems.Text = $"Con problemas ({bad.Count})";

        foreach (var r in bad.Take(MaxProblems))
        {
            var path = r.Path;
            // En un menú «&» marca la letra de acceso rápido: se duplica para que se vea.
            var item = new ToolStripMenuItem($"{Shell.Name(path)} — {r.Status.Label()}".Replace("&", "&&")) { ToolTipText = path };
            item.DropDownItems.Add("Abrir carpeta", null, (_, _) => Shell.OpenFolder(path));
            item.DropDownItems.Add("Abrir terminal aquí", null, (_, _) => Shell.OpenTerminal(path));
            _problems.DropDownItems.Add(item);
        }
        if (bad.Count > MaxProblems)
            _problems.DropDownItems.Add($"Ver los {bad.Count} en GitUpdater…", null, (_, _) => _actions.Open());
    }
}
