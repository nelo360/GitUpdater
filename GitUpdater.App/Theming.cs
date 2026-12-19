using GitUpdater.Core;
using Microsoft.Win32;

namespace GitUpdater.App;

/// <summary>Ventana que se pinta con el tema elegido.</summary>
public class ThemedForm : Form
{
    protected override void OnLoad(EventArgs e)
    {
        Theming.Apply(this);
        base.OnLoad(e);
    }
}

/// <summary>
/// Aplica el tema. Se decide al arrancar, antes de crear ventanas; para cambiarlo, la aplicación se reinicia.
/// El tema claro deja los colores de Windows tal cual.
/// </summary>
public static class Theming
{
    public static Theme Current { get; private set; } = Themes.All[0];

    public static Color Of(string hex) => ColorTranslator.FromHtml(hex);

    /// <summary>Texto de una fila: el del tema si contrasta con el fondo; si no, negro o blanco.</summary>
    public static Color RowText(Color back)
    {
        static int Light(Color c) => (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
        var text = Of(Current.Text);
        return !Plain && Math.Abs(Light(text) - Light(back)) > 90 ? text : Shell.TextOn(back);
    }

    private static bool Plain => Current.Key == Themes.Light;

    public static bool SystemIsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    public static void Init(string themeKey)
    {
        Current = Themes.Resolve(themeKey, SystemIsDark());
        // Barras de título, de desplazamiento, pestañas y cabeceras: Windows solo sabe de claro u oscuro.
        Application.SetColorMode(Current.Dark ? SystemColorMode.Dark : SystemColorMode.Classic);
        if (!Plain) ToolStripManager.Renderer = new ThemeRenderer(Current);
    }

    public static void Apply(Form form)
    {
        if (Plain) return;
        if (Current.Mono)
        {
            // Cambiar la letra borra el formato de los textos ya cargados (ayuda, diffs): se guarda y se repone.
            var rich = All(form).OfType<RichTextBox>().Select(r => (Box: r, r.Rtf)).ToList();
            form.Font = new Font("Consolas", 9f);
            foreach (var (box, rtf) in rich) box.Rtf = rtf;
            // Consolas es más ancha: los diálogos de tamaño fijo se ensanchan para que no se corte nada.
            if (form.FormBorderStyle == FormBorderStyle.FixedDialog)
                form.ClientSize = new Size(form.ClientSize.Width * 115 / 100, form.ClientSize.Height);
        }
        Paint(form);
    }

    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));

    // En oscuro, Windows deja casi invisible el texto de una casilla desactivada: se repinta atenuado.
    private static void PaintDisabled(object? sender, PaintEventArgs e)
    {
        if (sender is not ButtonBase { Enabled: false } b) return;
        var left = b.LogicalToDeviceUnits(17);
        var area = new Rectangle(left, 0, b.Width - left, b.Height);
        using var back = new SolidBrush(b.BackColor);
        e.Graphics.FillRectangle(back, area);
        TextRenderer.DrawText(e.Graphics, b.Text, b.Font, area, Of(Current.Muted), TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
    }

    private static void Paint(Control c)
    {
        var t = Current;
        Color window = Of(t.Window), surface = Of(t.Surface), text = Of(t.Text);
        // Lo que ya se había pedido «blanco de documento» (SystemColors.Window) sigue siendo superficie.
        var document = c.BackColor == SystemColors.Window;
        var muted = c.ForeColor == SystemColors.GrayText;

        switch (c)
        {
            case Button { Tag: "swatch" }:
                break;
            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Of(t.Border);
                b.UseVisualStyleBackColor = false;
                b.BackColor = surface;
                b.ForeColor = text;
                break;
            case DataGridView g:
                g.BackgroundColor = surface;
                g.GridColor = Of(t.Border);
                g.EnableHeadersVisualStyles = false;
                g.ColumnHeadersDefaultCellStyle.BackColor = window;
                g.ColumnHeadersDefaultCellStyle.ForeColor = Of(t.Muted);
                g.ColumnHeadersDefaultCellStyle.SelectionBackColor = window;
                g.DefaultCellStyle.BackColor = surface;
                g.DefaultCellStyle.ForeColor = text;
                g.DefaultCellStyle.SelectionBackColor = Of(t.Selection);
                g.DefaultCellStyle.SelectionForeColor = Of(t.SelectionText);
                break;
            case TextBoxBase or ListView or ListBox or TreeView or ComboBox or UpDownBase:
                c.BackColor = surface;
                c.ForeColor = muted ? Of(t.Muted) : text;
                break;
            default:
                c.BackColor = document ? surface : window;
                c.ForeColor = muted ? Of(t.Muted) : text;
                if (c is LinkLabel link)
                {
                    link.LinkColor = link.VisitedLinkColor = link.ActiveLinkColor = Of(t.Link);
                }
                if (t.Dark && c is CheckBox or RadioButton) c.Paint += PaintDisabled;
                break;
        }

        foreach (Control child in c.Controls) Paint(child);
        // Lo que se añada después (pestañas que se cargan al abrirlas, avisos…).
        c.ControlAdded += (_, e) => { if (e.Control is { } added) Paint(added); };
    }

    private sealed class ThemeRenderer(Theme theme) : ToolStripProfessionalRenderer(new ThemeColors(theme))
    {
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Of(e.Item.Enabled ? theme.Text : theme.Muted);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Of(theme.Text);
            base.OnRenderArrow(e);
        }
    }

    private sealed class ThemeColors(Theme theme) : ProfessionalColorTable
    {
        private Color Back => Of(theme.Surface);
        private Color Bar => Of(theme.Window);
        private Color Line => Of(theme.Border);
        public override Color ToolStripDropDownBackground => Back;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color MenuStripGradientBegin => Bar;
        public override Color MenuStripGradientEnd => Bar;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Line;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Back;
        public override Color MenuItemSelected => Line;
        public override Color MenuItemSelectedGradientBegin => Line;
        public override Color MenuItemSelectedGradientEnd => Line;
        public override Color MenuItemPressedGradientBegin => Back;
        public override Color MenuItemPressedGradientMiddle => Back;
        public override Color MenuItemPressedGradientEnd => Back;
        public override Color CheckBackground => Line;
        public override Color CheckSelectedBackground => Line;
    }
}
