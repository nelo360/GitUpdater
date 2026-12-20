#if FULL
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>
/// Dos columnas que se desplazan a la vez, porque son un solo control: cada fila pinta sus dos lados.
/// Se seleccionan líneas con el ratón (Mayús para un tramo) y se copian con Ctrl+C las del lado pulsado.
/// </summary>
public sealed class SideBySideView : Control
{
    private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    private readonly VScrollBar _vertical = new() { Dock = DockStyle.Right };
    private readonly HScrollBar _horizontal = new() { Dock = DockStyle.Bottom };
    private readonly Font _font = new("Consolas", 9.5f);
    private IReadOnlyList<DiffRow> _rows = Array.Empty<DiffRow>();
    private Size _cell;
    private int _anchor = -1, _current = -1;
    private bool _rightSide = true;

    public SideBySideView()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        Dock = DockStyle.Fill;
        TabStop = true;
        Controls.Add(_vertical);
        Controls.Add(_horizontal);
        _vertical.ValueChanged += (_, _) => Invalidate();
        _horizontal.ValueChanged += (_, _) => Invalidate();
    }

    private bool _toRight, _toLeft;

    /// <summary>Qué sentidos se ofrecen para pasar bloques; sin ninguno, la vista es de solo lectura.</summary>
    public void AllowCopy(bool toRight, bool toLeft)
    {
        (_toRight, _toLeft) = (toRight, toLeft);
        if (ContextMenuStrip is null && (toRight || toLeft)) ContextMenuStrip = CopyMenu();
        Arrange();
        Invalidate();
    }

    /// <summary>Se pide pasar un bloque: primera y última fila, y si va de izquierda a derecha.</summary>
    public event Action<int, int, bool>? CopyRequested;

    private bool CanCopy => _toRight || _toLeft;
    private int Strip => CanCopy ? _cell.Width * 6 : 0;

    private bool Differs(int row) => row >= 0 && row < _rows.Count && _rows[row].Kind is DiffKind.Changed or DiffKind.Added or DiffKind.Removed;

    /// <summary>Pasa el bloque que contiene la fila; si la fila no es distinta, salta al siguiente para verlo antes.</summary>
    private void Copy(int row, bool toRight)
    {
        if (toRight ? !_toRight : !_toLeft) return;
        if (!Differs(row)) { Jump(1); return; }
        int first = row, last = row;
        while (Differs(first - 1)) first--;
        while (Differs(last + 1)) last++;
        CopyRequested?.Invoke(first, last, toRight);
    }

    /// <summary>Pasa el bloque señalado (con clic o con F8).</summary>
    public void CopyCurrent(bool toRight) => Copy(_current, toRight);

    private ContextMenuStrip CopyMenu()
    {
        var menu = new ContextMenuStrip();
        var right = menu.Items.Add("Pasar este bloque a la derecha ▶   (Alt+→)", null, (_, _) => CopyCurrent(true));
        var left = menu.Items.Add("◀ Pasar este bloque a la izquierda   (Alt+←)", null, (_, _) => CopyCurrent(false));
        menu.Opening += (_, e) =>
        {
            right.Visible = _toRight;
            left.Visible = _toLeft;
            right.Enabled = left.Enabled = Differs(_current);
            e.Cancel = !CanCopy;
        };
        return menu;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (CanCopy && keyData is (Keys.Alt | Keys.Right) or (Keys.Alt | Keys.Left))
        {
            CopyCurrent(keyData == (Keys.Alt | Keys.Right));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    public IReadOnlyList<DiffRow> Rows => _rows;

    private int LineHeight => _cell.Height + 2;
    private int PageRows => Math.Max(1, (ClientSize.Height - _horizontal.Height) / Math.Max(1, LineHeight));

    /// <param name="keepPlace">Tras pasar un bloque: no vuelve arriba y señala la diferencia que sigue.</param>
    public void SetRows(IReadOnlyList<DiffRow> rows, bool keepPlace = false)
    {
        _rows = rows;
        var (place, was) = (_vertical.Value, _current);
        _anchor = _current = -1;
        _vertical.Value = _horizontal.Value = 0;
        Arrange();
        if (keepPlace)
        {
            var next = Blocks().Where(b => b >= was - 1).DefaultIfEmpty(Blocks().LastOrDefault(-1)).First();
            _anchor = _current = next;
            if (next >= 0 && (next < place || next >= place + PageRows)) ScrollTo(next);
            else SetVertical(place);
            Invalidate();
            return;
        }
        // Se abre en la primera diferencia, con algo de contexto por encima.
        var first = Blocks().FirstOrDefault(-1);
        if (first > 0) ScrollTo(first);
        Invalidate();
    }

    /// <summary>Dónde empieza cada grupo de líneas distintas.</summary>
    private IEnumerable<int> Blocks()
    {
        static bool Differs(DiffRow r) => r.Kind is DiffKind.Changed or DiffKind.Added or DiffKind.Removed;
        for (var i = 0; i < _rows.Count; i++)
            if (Differs(_rows[i]) && (i == 0 || !Differs(_rows[i - 1]))) yield return i;
    }

    /// <summary>Salta a la diferencia siguiente (1) o anterior (-1). Devuelve false si no hay más.</summary>
    public bool Jump(int direction)
    {
        var from = _current >= 0 ? _current : direction > 0 ? _vertical.Value - 1 : _vertical.Value;
        var blocks = Blocks().ToList();
        var next = direction > 0 ? blocks.FirstOrDefault(b => b > from, -1) : blocks.LastOrDefault(b => b < from, -1);
        if (next < 0) return false;
        _anchor = _current = next;
        ScrollTo(next);
        Invalidate();
        return true;
    }

    private void ScrollTo(int row) => SetVertical(row - 3);

    private void SetVertical(int value) =>
        _vertical.Value = Math.Clamp(value, 0, Math.Max(0, _vertical.Maximum - _vertical.LargeChange + 1));

    private void Arrange()
    {
        if (_cell.IsEmpty) _cell = TextRenderer.MeasureText("0", _font, Size.Empty, Flags);
        _vertical.LargeChange = PageRows;
        _vertical.Maximum = Math.Max(0, _rows.Count - 1);
        _vertical.Enabled = _rows.Count > PageRows;
        SetVertical(_vertical.Value);

        var longest = _rows.Count == 0 ? 0 : _rows.Where(r => r.Kind != DiffKind.Header).Select(r => Math.Max(r.Left.Length, r.Right.Length)).DefaultIfEmpty(0).Max();
        var visible = Math.Max(1, (Half - Gutter - 6) / Math.Max(1, _cell.Width));
        _horizontal.LargeChange = visible;
        _horizontal.Maximum = Math.Max(0, longest + 2);
        _horizontal.Enabled = longest + 2 >= visible;
        _horizontal.Value = Math.Min(_horizontal.Value, Math.Max(0, _horizontal.Maximum - visible + 1));
    }

    private int Half => (ClientSize.Width - _vertical.Width - Strip) / 2;
    private int RightX => Half + Strip;
    private int Gutter => _cell.Width * 6;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Arrange();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theming.Current;
        var plain = t.Key == Themes.Light;
        Color back = plain ? SystemColors.Window : Theming.Of(t.Surface), text = plain ? SystemColors.WindowText : Theming.Of(t.Text);
        Color muted = Theming.Of(t.Muted), line = Theming.Of(t.Border);
        var g = e.Graphics;
        g.Clear(back);
        if (_cell.IsEmpty) Arrange();

        var half = Half;
        for (int i = _vertical.Value, y = 0; i < _rows.Count && y < ClientSize.Height; i++, y += LineHeight)
        {
            var row = _rows[i];
            if (row.Kind == DiffKind.Header)
            {
                using var band = new SolidBrush(plain ? SystemColors.Control : Theming.Of(t.Window));
                g.FillRectangle(band, 0, y, half * 2 + Strip, LineHeight);
                TextRenderer.DrawText(g, row.Left, _font, new Point(6, y + 1), muted, Flags);
                continue;
            }
            var span = row.Kind == DiffKind.Changed ? TextDiff.Inline(row.Left, row.Right) : default;
            Side(g, row.LeftNo, row.Left, 0, y, row.Kind is DiffKind.Changed or DiffKind.Removed, row.Kind == DiffKind.Added,
                Theming.Of(t.RemovedBack), Theming.Of(t.Removed), span.Start, span.LeftLength, text, muted);
            Side(g, row.RightNo, row.Right, RightX, y, row.Kind is DiffKind.Changed or DiffKind.Added, row.Kind == DiffKind.Removed,
                Theming.Of(t.AddedBack), Theming.Of(t.Added), span.Start, span.RightLength, text, muted);

            if (_current >= 0 && i >= Math.Min(_anchor, _current) && i <= Math.Max(_anchor, _current))
            {
                using var mark = new SolidBrush(Color.FromArgb(70, Theming.Of(t.Selection)));
                g.FillRectangle(mark, _rightSide ? RightX : 0, y, half, LineHeight);
            }
            if (CanCopy && Differs(i) && !Differs(i - 1))
            {
                // Una flecha por bloque: ▶ pasa lo de la izquierda a la derecha y ◀ al revés.
                if (_toRight) TextRenderer.DrawText(g, "▶", _font, new Rectangle(half, y, Strip / 2, LineHeight), text, Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                if (_toLeft) TextRenderer.DrawText(g, "◀", _font, new Rectangle(half + Strip / 2, y, Strip / 2, LineHeight), text, Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
        using var pen = new Pen(line);
        g.DrawLine(pen, half, 0, half, ClientSize.Height);
        if (CanCopy) g.DrawLine(pen, RightX - 1, 0, RightX - 1, ClientSize.Height);
    }

    private void Side(Graphics g, int? number, string content, int x, int y, bool changed, bool empty,
        Color changedBack, Color strong, int spanStart, int spanLength, Color text, Color muted)
    {
        var area = new Rectangle(x, y, Half, LineHeight);
        if (changed || empty)
        {
            using var brush = new SolidBrush(changed ? changedBack : Color.FromArgb(30, muted));
            g.FillRectangle(brush, area);
        }
        if (number is null) return;
        TextRenderer.DrawText(g, number.ToString(), _font, new Rectangle(x, y + 1, Gutter - _cell.Width, _cell.Height), muted, Flags | TextFormatFlags.Right);

        var start = x + Gutter;
        var clip = g.Clip;
        g.SetClip(new Rectangle(start, y, Half - Gutter, LineHeight));
        var origin = start - _horizontal.Value * _cell.Width;
        var shown = content.Replace("\t", "    ");
        if (changed && spanLength > 0)
        {
            var before = content[..spanStart].Replace("\t", "    ").Length;
            var length = content.Substring(spanStart, spanLength).Replace("\t", "    ").Length;
            using var highlight = new SolidBrush(Color.FromArgb(75, strong));
            g.FillRectangle(highlight, origin + before * _cell.Width, y, length * _cell.Width, LineHeight);
        }
        TextRenderer.DrawText(g, shown, _font, new Point(origin, y + 1), text, Flags | TextFormatFlags.PreserveGraphicsClipping);
        g.Clip = clip;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var row = _vertical.Value + e.Y / Math.Max(1, LineHeight);
        if (row >= _rows.Count) return;
        if (e.Button == MouseButtons.Right && CanCopy) { _anchor = _current = row; Invalidate(); }
        if (e.Button != MouseButtons.Left) return;
        if (CanCopy && e.X >= Half && e.X < RightX)
        {
            var toRight = e.X < Half + Strip / 2;
            if (Differs(row)) Copy(row, toRight);
            return;
        }
        _rightSide = e.X >= Half + Strip / 2;
        if ((ModifierKeys & Keys.Shift) == 0 || _anchor < 0) _anchor = row;
        _current = row;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        SetVertical(_vertical.Value - e.Delta / 120 * 3);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Up: SetVertical(_vertical.Value - 1); break;
            case Keys.Down: SetVertical(_vertical.Value + 1); break;
            case Keys.PageUp: SetVertical(_vertical.Value - PageRows); break;
            case Keys.PageDown: SetVertical(_vertical.Value + PageRows); break;
            case Keys.Home: SetVertical(0); break;
            case Keys.End: SetVertical(_rows.Count); break;
            case Keys.Left: _horizontal.Value = Math.Max(0, _horizontal.Value - 4); break;
            case Keys.Right: _horizontal.Value = Math.Min(Math.Max(0, _horizontal.Maximum - _horizontal.LargeChange + 1), _horizontal.Value + 4); break;
            case Keys.C when e.Control: CopySelection(); break;
            case Keys.F8: Jump(e.Shift ? -1 : 1); break;
            default: return;
        }
        e.Handled = true;
    }

    private void CopySelection()
    {
        if (_current < 0) return;
        var from = Math.Min(_anchor, _current);
        var lines = _rows.Skip(from).Take(Math.Max(_anchor, _current) - from + 1)
            .Where(r => r.Kind != DiffKind.Header && (_rightSide ? r.RightNo : r.LeftNo) is not null)
            .Select(r => _rightSide ? r.Right : r.Left);
        var text = string.Join(Environment.NewLine, lines);
        if (text.Length > 0) Clipboard.SetText(text);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _font.Dispose();
        base.Dispose(disposing);
    }
}
#endif
