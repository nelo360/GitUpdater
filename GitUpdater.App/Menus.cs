using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace GitUpdater.App;

/// <summary>Los menús del botón derecho de listas y árboles, iguales en toda la aplicación.</summary>
internal static class Menus
{
    private static readonly ConditionalWeakTable<Control, List<Action<ContextMenuStrip>>> Parts = new();

    /// <summary>
    /// Añade opciones al menú del control. Se piden cada vez que se abre, según lo que haya seleccionado;
    /// se puede llamar varias veces y cada grupo queda separado. Sin ninguna opción, el menú no sale.
    /// </summary>
    public static void Attach(Control control, Action<ContextMenuStrip> fill)
    {
        if (Parts.TryGetValue(control, out var parts)) { parts.Add(fill); return; }
        Parts.Add(control, parts = new() { fill });

        var menu = control.ContextMenuStrip = new ContextMenuStrip();
        menu.Opening += (_, e) =>
        {
            menu.Items.Clear();
            foreach (var part in parts)
            {
                var before = menu.Items.Count;
                part(menu);
                if (before > 0 && menu.Items.Count > before) menu.Items.Insert(before, new ToolStripSeparator());
            }
            e.Cancel = menu.Items.Count == 0;
        };
        // Las listas de Windows seleccionan solas con el botón derecho; el resto de controles, no.
        control.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            switch (control)
            {
                case ListBox box when box.IndexFromPoint(e.Location) is var i && i >= 0: box.SelectedIndex = i; break;
                case TreeView tree when tree.GetNodeAt(e.Location) is { } node: tree.SelectedNode = node; break;
            }
        };
    }

    public static void Add(this ContextMenuStrip menu, string text, Action action, bool enabled = true) =>
        menu.Add(text, () => { action(); return Task.CompletedTask; }, enabled);

    public static void Add(this ContextMenuStrip menu, string text, Func<Task> action, bool enabled = true)
    {
        var item = new ToolStripMenuItem(text) { Enabled = enabled };
        item.Click += async (_, _) =>
        {
            try { await action(); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "GitUpdater", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        menu.Items.Add(item);
    }

    /// <summary>La misma acción que un botón de la ventana, con su texto y disponible cuando lo esté él.</summary>
    public static void Add(this ContextMenuStrip menu, Button button) => menu.Add(button.Text, button.PerformClick, button.Enabled);

    public static void Copy(this ContextMenuStrip menu, string text, string value) =>
        menu.Add(text, () => Put(value), value.Length > 0);

    public static void Put(string value)
    {
        if (value.Length > 0) Clipboard.SetText(value);
    }

    /// <summary>Para un archivo de un repositorio. No se ofrece ejecutarlo: puede venir de fuera.</summary>
    public static void AddFile(this ContextMenuStrip menu, string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative));
        menu.Add("Mostrar en la carpeta", () => Reveal(full));
        menu.Copy("Copiar ruta", full);
        menu.Copy("Copiar ruta dentro del repositorio", relative.Replace('\\', '/'));
    }

    public static void AddFolder(this ContextMenuStrip menu, string folder)
    {
        menu.Add("Abrir la carpeta", () => Shell.OpenFolder(folder), Directory.Exists(folder));
        menu.Copy("Copiar ruta", folder);
    }

    /// <summary>Abre el Explorador de Windows con el archivo señalado; si ya no existe, su carpeta.</summary>
    public static void Reveal(string path)
    {
        if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        else if (Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder)) Shell.OpenFolder(folder);
    }

    public static void AddChecks(this ContextMenuStrip menu, CheckedListBox list)
    {
        void All(bool value) { for (var i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, value); }
        menu.Add("Marcar todos", () => All(true), list.Items.Count > 0);
        menu.Add("Desmarcar todos", () => All(false), list.Items.Count > 0);
    }
}
