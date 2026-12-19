using System.Diagnostics;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Ayuda, cambios de cada versión e información del programa.</summary>
public sealed class HelpForm : ThemedForm
{
    public static string Version => typeof(HelpForm).Assembly.GetName().Version?.ToString(3) ?? "?";

    public const int InfoTab = 2;

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly TextBox _info = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window };

    /// <summary>Termina cuando se ha preguntado a git su versión.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public HelpForm(GitRunner? git)
    {
        Text = "Ayuda e información";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(720, 560);
        MinimumSize = new Size(480, 360);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        _tabs.TabPages.Add(MarkdownPage("Ayuda", "AYUDA.md"));
        _tabs.TabPages.Add(MarkdownPage("Cambios", "CHANGELOG.md"));

        var info = new TabPage("Información") { BackColor = SystemColors.Window, Padding = new Padding(16) };
        var logs = new Button { Text = "Abrir la carpeta de datos", AutoSize = true, Dock = DockStyle.Left };
        logs.Click += (_, _) => Shell.OpenFolder(AppPaths.DataDir);
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 34 };
        bottom.Controls.Add(logs);
        info.Controls.Add(_info);
        info.Controls.Add(bottom);
        _tabs.TabPages.Add(info);
        Controls.Add(_tabs);

        ShowInfo(git is null ? "no encontrado" : "…", git?.Executable);
        Shown += (_, _) => Loading = ReadGitAsync(git);
    }

    public void SelectTab(int index) => _tabs.SelectedIndex = index;

    private async Task ReadGitAsync(GitRunner? git)
    {
        if (git is null) return;
        var res = await git.RunGlobalAsync(new[] { "version" });
        if (!IsDisposed) ShowInfo(res.Text.Replace("git version ", ""), git.Executable);
    }

    private void ShowInfo(string gitVersion, string? gitPath)
    {
        _info.Text = string.Join(Environment.NewLine,
            $"GitUpdater {Version}",
            "Actualiza con git todos tus repositorios.",
            "",
            $"Programa:  {Application.ExecutablePath}",
            $"git:       {gitVersion}" + (gitPath is null ? "" : $"  ({gitPath})"),
            $".NET:      {Environment.Version}",
            $"Windows:   {Environment.OSVersion.Version}",
            "",
            $"Datos y registros:  {AppPaths.DataDir}");
        _info.Select(0, 0);
    }

    /// <summary>Los textos van dentro del propio programa, así que no hace falta red ni archivos al lado.</summary>
    private static TabPage MarkdownPage(string title, string resource)
    {
        var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, DetectUrls = false };
        using var stream = typeof(HelpForm).Assembly.GetManifestResourceStream(resource)
                           ?? throw new InvalidOperationException("Falta el texto " + resource);
        using var reader = new StreamReader(stream);
        box.Rtf = MarkdownRtf.Convert(reader.ReadToEnd(), Theming.Current);
        var page = new TabPage(title) { BackColor = SystemColors.Window, Padding = new Padding(16, 8, 4, 0) };
        page.Controls.Add(box);
        return page;
    }
}
