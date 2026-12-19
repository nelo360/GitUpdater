using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>
/// Vista previa de un commit mientras se mantiene pulsado el botón del ratón sobre su fila (o la barra espaciadora).
/// Al soltar desaparece. No coge el foco.
/// </summary>
public sealed class CommitPeek : ThemedForm
{
    public const string Hint = "Doble clic o Enter: abrir  ·  Mantener pulsado o Espacio: vista previa";
    private const int HoldMs = 450, TickMs = 50;

    private readonly Label _text = new() { Location = new Point(10, 8), AutoSize = true, MaximumSize = new Size(480, 0), UseMnemonic = false, Text = "Leyendo…" };

    /// <summary>Termina cuando se ha cargado el commit.</summary>
    public Task Loading { get; }

    protected override bool ShowWithoutActivation => true;

    public CommitPeek(GitRunner git, CommitRef commit)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = SystemColors.Info;
        ForeColor = SystemColors.InfoText;
        Padding = new Padding(10, 8, 10, 8);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Controls.Add(_text);
        Loading = LoadAsync(git, commit);
    }

    private async Task LoadAsync(GitRunner git, CommitRef commit)
    {
        string text;
        try { text = Describe(await new CommitInspector(git, commit.Repo).ReadAsync(commit.Hash)); }
        catch (Exception ex) { text = ex.Message; }
        if (!IsDisposed) _text.Text = text;
    }

    public static string Describe(CommitDetails d)
    {
        const int MaxMessage = 12, MaxFiles = 12;
        var message = d.Message.Split('\n');
        var lines = message.Take(MaxMessage).ToList();
        if (message.Length > MaxMessage) lines.Add("…");
        lines.Add("");
        lines.Add($"{d.Author}  ·  {d.Date.LocalDateTime:dd/MM/yyyy HH:mm}  ·  {d.ShortHash}");
        lines.Add($"{d.Files.Count} archivo(s)  ·  +{d.Files.Sum(f => f.Added)} −{d.Files.Sum(f => f.Removed)}");
        lines.AddRange(d.Files.Take(MaxFiles).Select(f => $"   {f.Path}   +{f.Added} −{f.Removed}"));
        if (d.Files.Count > MaxFiles) lines.Add($"   … y {d.Files.Count - MaxFiles} más");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Añade la vista previa a una lista, con la línea de ayuda debajo.</summary>
    public static void Attach(ListView list, GitRunner git, Func<ListViewItem, CommitRef?> of)
    {
        CommitPeek? peek = null;
        var timer = new System.Windows.Forms.Timer { Interval = TickMs };
        var held = 0;
        var origin = Point.Empty;
        CommitRef? target = null;

        void Hide()
        {
            timer.Stop();
            peek?.Dispose();
            peek = null;
        }

        void Open(CommitRef commit, Point near)
        {
            peek = new CommitPeek(git, commit);
            var area = Screen.FromPoint(near).WorkingArea;
            peek.Location = new Point(Math.Max(area.Left, Math.Min(near.X + 16, area.Right - 520)),
                                      Math.Max(area.Top, Math.Min(near.Y + 16, area.Bottom - 440)));
            peek.Show(list.FindForm());
        }

        // Se mira el botón con un temporizador: la lista no siempre avisa de que se ha soltado.
        timer.Tick += (_, _) =>
        {
            if ((MouseButtons & MouseButtons.Left) == 0) { Hide(); return; }
            if (peek is not null) return;
            var moved = Cursor.Position;
            if (Math.Abs(moved.X - origin.X) > SystemInformation.DragSize.Width || Math.Abs(moved.Y - origin.Y) > SystemInformation.DragSize.Height) { Hide(); return; }
            if ((held += TickMs) >= HoldMs && target is not null) Open(target, origin);
        };
        list.MouseDown += (_, e) =>
        {
            Hide();
            if (e.Button != MouseButtons.Left || e.Clicks > 1 || list.GetItemAt(e.X, e.Y) is not { } item) return;
            (target, origin, held) = (of(item), Cursor.Position, 0);
            timer.Start();
        };
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space) return;
            e.Handled = e.SuppressKeyPress = true;
            if (peek is not null || list.SelectedIndices.Count == 0) return;
            var item = list.Items[list.SelectedIndices[0]];
            if (of(item) is { } commit) Open(commit, list.PointToScreen(new Point(item.Bounds.Left + 60, item.Bounds.Bottom)));
        };
        list.KeyUp += (_, e) => { if (e.KeyCode == Keys.Space) Hide(); };
        list.LostFocus += (_, _) => Hide();
        list.Disposed += (_, _) => { Hide(); timer.Dispose(); };

        // La última en añadirse se acopla más afuera: queda debajo de la lista.
        list.Parent?.Controls.Add(new Label { Text = Hint, Dock = DockStyle.Bottom, Height = 18, AutoEllipsis = true, ForeColor = SystemColors.GrayText });
    }
}
