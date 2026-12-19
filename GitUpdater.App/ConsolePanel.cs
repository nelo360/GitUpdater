using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Consola de actividad: enseña en vivo todo lo que hace la aplicación (ver <see cref="ActivityLog"/>).</summary>
public sealed class ConsolePanel : Panel
{
    private const int MaxLines = 5000;
    private const int TrimTo = 4000; // al llenarse se recorta de golpe, para no redibujarlo todo en cada tanda

    private const int WM_SETREDRAW = 0x000B, WM_VSCROLL = 0x0115, SB_BOTTOM = 7, EM_GETSCROLLPOS = 0x04DD, EM_SETSCROLLPOS = 0x04DE;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, ref Point point);

    private Font? _bold;

    private readonly RichTextBox _box = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theming.Of(Theming.Current.Console),
        Font = new Font("Consolas", 9f), WordWrap = false, ScrollBars = RichTextBoxScrollBars.Both, DetectUrls = false,
    };
    private readonly CheckBox _detail = new() { Text = "Detalle", AutoSize = true, Margin = new Padding(12, 5, 0, 0) };
    private readonly CheckBox _onlyProblems = new() { Text = "Solo avisos y errores", AutoSize = true, Margin = new Padding(8, 5, 0, 0) };
    private readonly List<LogEntry> _entries = new();
    private readonly ConcurrentQueue<LogEntry> _incoming = new();
    private readonly System.Windows.Forms.Timer _flush = new() { Interval = 120 };

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowDetail { get => _detail.Checked; set => _detail.Checked = value; }

    /// <summary>El usuario pulsó el botón de ocultar.</summary>
    public event EventHandler? HideRequested;

    /// <summary>Se cambió la casilla de detalle.</summary>
    public event EventHandler? DetailChanged;

    public ConsolePanel()
    {
        Height = 220;
        BackColor = SystemColors.Control;

        var title = new Label { Text = "Consola de actividad", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 6, 0, 0) };
        var copy = new Button { Text = "Copiar", AutoSize = true, Margin = new Padding(12, 3, 3, 3) }; // mismo margen vertical que los demás
        var clear = new Button { Text = "Limpiar", AutoSize = true };
        var open = new Button { Text = "Registros…", AutoSize = true };
        var hide = new Button { Text = "Ocultar", AutoSize = true };
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(6, 3, 6, 3) };
        header.Controls.AddRange(new Control[] { title, _detail, _onlyProblems, copy, clear, open, hide });

        Controls.Add(_box);
        Controls.Add(header);

        var tip = new ToolTip();
        tip.SetToolTip(_detail, "Enseña también las consultas internas de git (rev-parse, status, config…)");
        tip.SetToolTip(open, "Ver, exportar o borrar los registros guardados");

        _detail.CheckedChanged += (_, _) => { Rebuild(); DetailChanged?.Invoke(this, EventArgs.Empty); };
        _onlyProblems.CheckedChanged += (_, _) => Rebuild();
        copy.Click += (_, _) =>
        {
            var text = string.Join(Environment.NewLine, _entries.Where(Passes).Select(Format));
            if (text.Length > 0) Clipboard.SetText(text);
        };
        clear.Click += (_, _) => { _entries.Clear(); _box.Clear(); };
        open.Click += (_, _) => { using var dlg = new LogsForm(); dlg.ShowDialog(FindForm()); };
        hide.Click += (_, _) => HideRequested?.Invoke(this, EventArgs.Empty);

        _flush.Tick += (_, _) => Flush();
        _flush.Start();
        ActivityLog.Written += OnWritten;
    }

    private void OnWritten(LogEntry e) => _incoming.Enqueue(e); // puede venir de cualquier hilo; se pinta en el temporizador

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ActivityLog.Written -= OnWritten;
            _flush.Dispose();
            _bold?.Dispose();
        }
        base.Dispose(disposing);
    }

    private bool Passes(LogEntry e)
    {
        if (e.Level == LogLevel.Detail && !_detail.Checked) return false;
        if (_onlyProblems.Checked && e.Level < LogLevel.Warning) return false;
        return true;
    }

    private static string Format(LogEntry e) =>
        $"{e.Time:HH:mm:ss}  " + (e.Source.Length > 0 ? $"[{e.Source}] " : "") + e.Text;

    private static Color ColorOf(LogLevel level) => level switch
    {
        LogLevel.Detail => Theming.Of(Theming.Current.Muted),
        LogLevel.Command => Theming.Of(Theming.Current.Command),
        LogLevel.Output => Theming.Of(Theming.Current.Muted),
        LogLevel.Success => Theming.Of(Theming.Current.Success),
        LogLevel.Warning => Theming.Of(Theming.Current.Warning),
        LogLevel.Error => Theming.Of(Theming.Current.Error),
        _ => Theming.Of(Theming.Current.Text),
    };

    private void Flush()
    {
        if (_incoming.IsEmpty) return;
        var batch = new List<LogEntry>();
        while (batch.Count < 500 && _incoming.TryDequeue(out var e)) batch.Add(e);

        _entries.AddRange(batch);
        if (_entries.Count > MaxLines)
        {
            _entries.RemoveRange(0, _entries.Count - TrimTo);
            Rebuild(follow: AtEnd());
            return;
        }

        Write(AtEnd(), () => { foreach (var e in batch.Where(Passes)) Append(e); });
    }

    private void Rebuild(bool follow = true) => Write(follow, () =>
    {
        _box.Clear();
        foreach (var e in _entries.Where(Passes)) Append(e);
    });

    /// <summary>¿Se está viendo el final? Si el usuario ha subido a leer, no se le arrastra abajo.</summary>
    private bool AtEnd()
    {
        if (!_box.IsHandleCreated || _box.TextLength == 0) return true;
        var last = _box.GetCharIndexFromPosition(new Point(1, _box.ClientSize.Height - 1));
        return _box.GetLineFromCharIndex(last) >= _box.GetLineFromCharIndex(_box.TextLength) - 2;
    }

    /// <summary>Escribe sin repintar a cada línea y deja la vista al final o donde estaba, de una sola vez.</summary>
    private void Write(bool follow, Action write)
    {
        var handle = _box.Handle;
        var before = new Point();
        SendMessage(handle, EM_GETSCROLLPOS, IntPtr.Zero, ref before);
        var (start, length) = (_box.SelectionStart, _box.SelectionLength);
        SendMessage(handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        try
        {
            write();
            if (follow)
            {
                _box.Select(_box.TextLength, 0);
                SendMessage(handle, WM_VSCROLL, SB_BOTTOM, IntPtr.Zero);
                var end = new Point();
                SendMessage(handle, EM_GETSCROLLPOS, IntPtr.Zero, ref end);
                end.X = before.X; // una línea larga no desplaza la consola hacia los lados
                SendMessage(handle, EM_SETSCROLLPOS, IntPtr.Zero, ref end);
            }
            else
            {
                _box.Select(start, length);
                SendMessage(handle, EM_SETSCROLLPOS, IntPtr.Zero, ref before);
            }
        }
        finally
        {
            SendMessage(handle, WM_SETREDRAW, 1, IntPtr.Zero);
            _box.Invalidate();
        }
    }

    private void Append(LogEntry e)
    {
        _box.SelectionStart = _box.TextLength;
        _box.SelectionLength = 0;
        _box.SelectionColor = Theming.Of(Theming.Current.Muted);
        _box.AppendText($"{e.Time:HH:mm:ss}  ");
        _box.SelectionColor = ColorOf(e.Level);
        _box.SelectionFont = e.Level == LogLevel.Command ? _bold ??= new Font(_box.Font, FontStyle.Bold) : _box.Font;
        _box.AppendText((e.Source.Length > 0 ? $"[{e.Source}] " : "") + e.Text + "\n");
    }

    /// <summary>Fuerza el volcado de lo pendiente (para las capturas y las pruebas).</summary>
    public void FlushNow() => Flush();
}
