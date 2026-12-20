using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>
/// Barra de progreso con los colores del tema: la de Windows en oscuro deja la pista y el relleno casi sin contraste.
/// Con el tema claro se queda la de Windows.
/// </summary>
public sealed class ThemedProgress : ProgressBar
{
    private readonly bool _themed = Theming.Current.Key != Themes.Light;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 30 };
    private int _phase;

    public ThemedProgress()
    {
        if (_themed) SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _tick.Tick += (_, _) =>
        {
            _phase = (_phase + 12) % 1000;
            if (Style == ProgressBarStyle.Marquee) Invalidate();
        };
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _tick.Enabled = _themed && Visible;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!_themed) { base.OnPaint(e); return; }
        var theme = Theming.Current;
        using var track = new SolidBrush(Theming.Of(theme.Border));
        using var fill = new SolidBrush(Theming.Of(theme.Link));
        e.Graphics.FillRectangle(track, ClientRectangle);
        if (Style == ProgressBarStyle.Marquee)
        {
            var width = Math.Max(20, Width / 4);
            var x = (int)((Width + width) * _phase / 1000.0) - width;
            e.Graphics.FillRectangle(fill, x, 0, width, Height);
            return;
        }
        var span = Maximum - Minimum;
        var done = span <= 0 ? 0 : (int)((long)Width * (Value - Minimum) / span);
        e.Graphics.FillRectangle(fill, 0, 0, done, Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tick.Dispose();
        base.Dispose(disposing);
    }
}
