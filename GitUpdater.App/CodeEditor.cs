#if FULL
using System.Runtime.CompilerServices;
using ScintillaNET;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>El editor (Scintilla, el componente de Notepad++) con números de línea, colores y el tema de la aplicación.</summary>
public sealed class CodeEditor : Scintilla
{
    private const string NativeVersion = "7.1.1";
    private static bool _ready;

    /// <summary>
    /// Las librerías nativas van dentro del programa (que es un solo archivo) y se sacan a disco la primera vez.
    /// Scintilla las busca junto a la aplicación, así que mientras se carga se le señala esa carpeta.
    /// </summary>
    private static void LoadNative()
    {
        if (_ready) return;
        var custom = Environment.GetEnvironmentVariable("GITUPDATER_DATA");
        var home = Path.Combine(string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitUpdater")
            : custom, "editor", NativeVersion);
        var native = Path.Combine(home, "runtimes", "win-x64", "native");
        Directory.CreateDirectory(native);
        foreach (var name in new[] { "Scintilla.dll", "Lexilla.dll" })
        {
            using var from = typeof(CodeEditor).Assembly.GetManifestResourceStream("editor." + name)
                ?? throw new InvalidOperationException("El programa no lleva el editor dentro.");
            var target = Path.Combine(native, name);
            if (File.Exists(target) && new FileInfo(target).Length == from.Length) continue;
            using var to = File.Create(target);
            from.CopyTo(to);
        }
        var before = AppContext.GetData("APP_CONTEXT_BASE_DIRECTORY");
        AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", home + Path.DirectorySeparatorChar);
        try { RuntimeHelpers.RunClassConstructor(typeof(Scintilla).TypeHandle); }
        finally { AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", before); }
        _ready = true;
    }

    public static CodeEditor Create()
    {
        LoadNative();
        return new CodeEditor();
    }

    private CodeEditor()
    {
        Dock = DockStyle.Fill;
        BorderStyle = ScintillaNET.BorderStyle.None;
        ScrollWidth = 1;
        ScrollWidthTracking = true;
        // Sin esto, estas combinaciones escriben caracteres de control en el texto.
        foreach (var key in new[] { Keys.S, Keys.F, Keys.H, Keys.W, Keys.G, Keys.Q, Keys.R, Keys.D })
            ClearCmdKey(Keys.Control | key);
        ClearCmdKey(Keys.Control | Keys.Shift | Keys.F);
        TextChanged += (_, _) => FitMargin();
    }

    private void FitMargin() => Margins[0].Width = TextWidth(Style.LineNumber, new string('9', Math.Max(3, Lines.Count.ToString().Length) + 1));

    /// <summary>Carga un archivo sin que cuente como cambio ni se pueda «deshacer» hasta dejarlo vacío.</summary>
    public void Open(TextFile file, string path)
    {
        ReadOnly = false;
        ApplyStyle(Path.GetExtension(path));
        Text = file.ReadOnlyReason is null || file.Text.Length > 0 ? file.Text : file.ReadOnlyReason;
        EolMode = file.Crlf ? Eol.CrLf : Eol.Lf;
        var indented = file.Text.Split('\n').Take(500).Where(l => l.StartsWith(' ') || l.StartsWith('\t')).ToList();
        UseTabs = indented.Count(l => l[0] == '\t') > indented.Count / 2;
        var spaces = indented.Where(l => l[0] == ' ').Select(l => l.Length - l.TrimStart(' ').Length).Where(n => n is 2 or 4).ToList();
        TabWidth = IndentWidth = spaces.Count > 0 && spaces.Min() == 2 ? 2 : 4;
        EmptyUndoBuffer();
        SetSavePoint();
        ReadOnly = file.ReadOnlyReason is not null;
        FitMargin();
    }

    public void GoToLine(int number)
    {
        var line = Lines[Math.Clamp(number - 1, 0, Lines.Count - 1)];
        SetSelection(line.EndPosition, line.Position);
        FirstVisibleLine = Math.Max(0, line.Index - LinesOnScreen / 2);
    }

    /// <summary>Selecciona la siguiente aparición (o la anterior), dando la vuelta al llegar al final.</summary>
    public bool Find(string text, bool backwards = false)
    {
        if (text.Length == 0) return false;
        SearchFlags = SearchFlags.None;
        for (var turn = 0; turn < 2; turn++)
        {
            TargetStart = turn == 0 ? (backwards ? SelectionStart : SelectionEnd) : (backwards ? TextLength : 0);
            TargetEnd = backwards ? 0 : TextLength;
            if (SearchInTarget(text) < 0) continue;
            SetSelection(TargetEnd, TargetStart);
            ScrollCaret();
            return true;
        }
        return false;
    }

    public void ReplaceSelectionIf(string find, string replacement)
    {
        if (!ReadOnly && string.Equals(SelectedText, find, StringComparison.OrdinalIgnoreCase)) ReplaceSelection(replacement);
    }

    public int ReplaceAll(string find, string replacement)
    {
        if (ReadOnly || find.Length == 0) return 0;
        SearchFlags = SearchFlags.None;
        var count = 0;
        BeginUndoAction();
        TargetStart = 0;
        TargetEnd = TextLength;
        while (SearchInTarget(find) >= 0)
        {
            ReplaceTarget(replacement);
            count++;
            TargetStart = TargetEnd;
            TargetEnd = TextLength;
        }
        EndUndoAction();
        return count;
    }

    // ── Colores ──────────────────────────────────────────────────────────────────

    private void ApplyStyle(string extension)
    {
        var theme = Theming.Current;
        var plain = theme.Key == Themes.Light;
        var back = plain ? Color.White : Theming.Of(theme.Surface);
        var text = plain ? Color.Black : Theming.Of(theme.Text);
        StyleResetDefault();
        Styles[Style.Default].Font = "Consolas";
        Styles[Style.Default].SizeF = 10;
        Styles[Style.Default].BackColor = back;
        Styles[Style.Default].ForeColor = text;
        StyleClearAll();
        CaretForeColor = text;
        SelectionBackColor = theme.Dark ? Color.FromArgb(60, 80, 120) : Color.FromArgb(173, 214, 255);
        Styles[Style.LineNumber].BackColor = plain ? Color.FromArgb(245, 245, 245) : Theming.Of(theme.Window);
        Styles[Style.LineNumber].ForeColor = plain ? Color.Gray : Theming.Of(theme.Muted);
        Margins[0].Type = MarginType.Number;
        Margins[1].Width = 0;

        var comment = theme.Dark ? Color.FromArgb(106, 153, 85) : Color.FromArgb(0, 128, 0);
        var keyword = theme.Dark ? Color.FromArgb(86, 156, 214) : Color.FromArgb(0, 0, 200);
        var literal = theme.Dark ? Color.FromArgb(206, 145, 120) : Color.FromArgb(163, 21, 21);
        var number = theme.Dark ? Color.FromArgb(181, 206, 168) : Color.FromArgb(9, 134, 88);
        var meta = theme.Dark ? Color.FromArgb(197, 134, 192) : Color.FromArgb(128, 0, 128);
        void Paint(Color color, params int[] styles) { foreach (var s in styles) Styles[s].ForeColor = color; }

        // Los números de estilo son los de cada analizador de Lexilla.
        var ext = extension.ToLowerInvariant();
        switch (ext)
        {
            case ".cs" or ".c" or ".h" or ".cpp" or ".java" or ".js" or ".ts" or ".tsx" or ".jsx" or ".go" or ".rs" or ".kt" or ".swift" or ".php" or ".iss":
                LexerName = "cpp";
                SetKeywords(0, ext == ".cs" ? CSharpWords : CommonWords);
                Paint(comment, 1, 2, 3, 15); Paint(keyword, 5); Paint(literal, 6, 7, 13); Paint(number, 4); Paint(meta, 9);
                break;
            case ".xml" or ".csproj" or ".slnx" or ".props" or ".targets" or ".config" or ".html" or ".htm" or ".svg" or ".xaml" or ".manifest" or ".resx":
                LexerName = ext is ".html" or ".htm" ? "hypertext" : "xml";
                Paint(keyword, 1, 2); Paint(meta, 3, 4); Paint(literal, 6, 7); Paint(number, 5); Paint(comment, 9);
                break;
            case ".json":
                LexerName = "json";
                Paint(number, 1); Paint(literal, 2); Paint(keyword, 4, 11); Paint(comment, 6, 7);
                break;
            case ".py":
                LexerName = "python";
                SetKeywords(0, "and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return True try while with yield");
                Paint(comment, 1); Paint(number, 2); Paint(literal, 3, 4, 6, 7); Paint(keyword, 5);
                break;
            case ".css" or ".scss" or ".less":
                LexerName = "css";
                Paint(keyword, 1, 6); Paint(meta, 2); Paint(comment, 9); Paint(literal, 13, 14);
                break;
            case ".sql":
                LexerName = "sql";
                SetKeywords(0, "add all alter and as asc between by case create delete desc distinct drop else end exists from group having in index inner insert into is join key left like limit not null on or order outer primary references right select set table then union update values view when where");
                Paint(comment, 1, 2, 3); Paint(number, 4); Paint(keyword, 5); Paint(literal, 6, 7);
                break;
            case ".ps1" or ".psm1" or ".psd1":
                LexerName = "powershell";
                SetKeywords(0, "begin break catch class continue do else elseif end exit filter finally for foreach from function if in param process return switch throw trap try until using while");
                Paint(comment, 1, 13); Paint(literal, 2, 3); Paint(number, 4); Paint(meta, 5); Paint(keyword, 8, 9);
                break;
            case ".bat" or ".cmd":
                LexerName = "batch";
                SetKeywords(0, "call cd copy del echo else exist exit for goto if in mkdir move not pause rem set setlocal shift start");
                Paint(comment, 1); Paint(keyword, 2); Paint(meta, 3, 6);
                break;
            case ".yml" or ".yaml":
                LexerName = "yaml";
                Paint(comment, 1); Paint(keyword, 2); Paint(meta, 3); Paint(number, 4);
                break;
            case ".ini" or ".toml" or ".properties" or ".editorconfig" or ".gitconfig":
                LexerName = "props";
                Paint(comment, 1); Paint(meta, 2); Paint(keyword, 5);
                break;
            case ".md" or ".markdown":
                LexerName = "markdown";
                Paint(keyword, 6, 7, 8, 9, 10, 11); Paint(literal, 19, 20);
                break;
            default:
                LexerName = "null";
                break;
        }
    }

    private const string CommonWords = "abstract as async await base bool boolean break byte case catch char class const continue default defer delete do double else enum export extends false final finally float fn for from func function go if implements import in instanceof int interface let long match mod mut namespace new nil null override package private protected public return self static struct super switch this throw throws trait true try type typeof use var void while yield";
    private const string CSharpWords = "abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach get goto if implicit in init int interface internal is lock long namespace new null object operator out override params partial private protected public readonly record ref return sbyte sealed set short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using var virtual void volatile when where while with yield";
}
#endif
