using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace GitUpdater.Core;

/// <summary>
/// Convierte Markdown en RTF para leer un README con formato. Cubre lo habitual (títulos, listas, citas, código,
/// tablas, negrita, cursiva y enlaces); las imágenes se quedan en su texto y nunca se descarga nada.
/// </summary>
public static class MarkdownRtf
{
    // Colores de la tabla: 1 texto, 2 gris, 3 enlace, 4 fondo del código.
    /// <summary>La tabla de colores RTF a partir de colores «#RRGGBB».</summary>
    internal static string ColorTable(params string[] colors) => @"{\colortbl;" + string.Concat(colors.Select(c =>
        $@"\red{System.Convert.ToByte(c.Substring(1, 2), 16)}\green{System.Convert.ToByte(c.Substring(3, 2), 16)}\blue{System.Convert.ToByte(c.Substring(5, 2), 16)};")) + "}";

    public static string Convert(string markdown, Theme? theme = null)
    {
        var t = theme ?? Themes.All[0];
        var rtf = new StringBuilder(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}{\f1 Consolas;}}"
            + ColorTable(t.Text, t.Muted, t.Link, t.Code) + @"\viewkind4\uc1 ");
        var text = Regex.Replace(markdown.Replace("\r\n", "\n"), "<!--.*?-->", "", RegexOptions.Singleline);
        var lines = text.Split('\n');
        var paragraph = new StringBuilder();

        void Flush()
        {
            if (paragraph.Length == 0) return;
            Paragraph(rtf, @"\sa160\fs20", Inline(paragraph.ToString()));
            paragraph.Clear();
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                Flush();
                var fence = trimmed[..3];
                var code = new List<string>();
                while (++i < lines.Length && !lines[i].TrimStart().StartsWith(fence)) code.Add(lines[i].TrimEnd());
                Code(rtf, code);
                continue;
            }

            if (trimmed.Length == 0) { Flush(); continue; }

            var heading = Regex.Match(trimmed, @"^(#{1,6})\s+(.*?)\s*#*$");
            if (heading.Success)
            {
                Flush();
                var size = heading.Groups[1].Length switch { 1 => 34, 2 => 28, 3 => 24, _ => 21 };
                Paragraph(rtf, $@"\sb200\sa120\b\fs{size}", Inline(heading.Groups[2].Value));
                continue;
            }

            if (trimmed.StartsWith('|'))
            {
                Flush();
                var table = new List<string> { trimmed };
                while (i + 1 < lines.Length && lines[i + 1].TrimStart().StartsWith('|')) table.Add(lines[++i].Trim());
                Table(rtf, table);
                continue;
            }

            if (Regex.IsMatch(trimmed, @"^([-*_])(\s*\1){2,}$"))
            {
                Flush();
                Paragraph(rtf, @"\sa160\cf2\fs20", Escape(new string('─', 40)));
                continue;
            }

            var item = Regex.Match(line, @"^(\s*)([-*+]|\d{1,9}[.)])\s+(.*)$");
            if (item.Success)
            {
                Flush();
                var level = Math.Min(4, item.Groups[1].Value.Replace("\t", "  ").Length / 2);
                var mark = char.IsDigit(item.Groups[2].Value[0]) ? item.Groups[2].Value : "•";
                var body = Regex.Replace(item.Groups[3].Value, @"^\[( |x|X)\]\s+", m => m.Groups[1].Value == " " ? "☐ " : "☑ ");
                Paragraph(rtf, $@"\li{360 + level * 360}\fi-260\sa40\fs20", Escape(mark) + @"\~\~" + Inline(body));
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                Flush();
                var quote = Regex.Replace(trimmed.TrimStart('>', ' '), @"^\[!(\w+)\]$", "**$1**");
                Paragraph(rtf, @"\li360\sa80\cf2\fs20", Inline(quote));
                continue;
            }

            if (paragraph.Length > 0) paragraph.Append(' ');
            paragraph.Append(trimmed);
        }
        Flush();
        return rtf.Append('}').ToString();
    }

    private static void Paragraph(StringBuilder rtf, string format, string content)
    {
        if (content.Trim().Length == 0) return; // líneas que solo tenían HTML o insignias
        rtf.Append(@"\pard\plain\f0\cf1").Append(format).Append(' ').Append(content).Append("\\par\n");
    }

    private static void Code(StringBuilder rtf, List<string> code)
    {
        if (code.Count == 0) return;
        rtf.Append(@"\pard\plain\fs12\par");
        rtf.Append(@"\pard\plain\f1\fs18\cf1\li240\highlight4 ");
        rtf.Append(string.Join("\\line\n", code.Select(Escape)));
        rtf.Append("\\highlight0\\par\n\\pard\\plain\\fs12\\par\n");
    }

    /// <summary>Las tablas van en letra de ancho fijo, con las columnas alineadas.</summary>
    private static void Table(StringBuilder rtf, List<string> rows)
    {
        var cells = rows
            .Where(r => !Regex.IsMatch(r, @"^[|\s:-]+$"))
            .Select(r => Regex.Split(r.Trim('|'), @"(?<!\\)\|").Select(c => Plain(c.Trim().Replace("\\|", "|"))).ToList())
            .ToList();
        if (cells.Count == 0) return;

        var widths = new int[cells.Max(r => r.Count)];
        foreach (var row in cells)
            for (var c = 0; c < row.Count; c++) widths[c] = Math.Max(widths[c], Math.Min(60, row[c].Length));

        Code(rtf, cells.Select(row => string.Join("  │  ", row.Select((v, c) => v.PadRight(widths[c]))).TrimEnd()).ToList());
    }

    /// <summary>Quita las marcas de formato dentro de una línea.</summary>
    private static string Plain(string s)
    {
        s = Regex.Replace(s, @"!\[([^\]]*)\]\([^)]*\)", "$1");
        s = Regex.Replace(s, @"\[([^\]]*)\]\([^)]*\)", "$1");
        return Regex.Replace(s, @"\*\*|__|`", "");
    }

    private static readonly Regex InlineToken = new(
        @"`(?<code>[^`]+)`" +
        @"|!\[(?<alt>[^\]]*)\]\([^)]*\)" +
        @"|\[(?<text>(?:!\[[^\]]*\]\([^)]*\)|[^\]])*)\]\((?<url>[^)\s]*)[^)]*\)" +
        @"|\*\*(?<bold>.+?)\*\*|__(?<bold>.+?)__" +
        @"|(?<![\w*])\*(?<italic>[^*\s][^*]*)\*(?![\w*])|(?<![\w_])_(?<italic>[^_\s][^_]*)_(?![\w_])" +
        @"|<(?<auto>https?://[^>\s]+)>" +
        @"|(?<tag></?[A-Za-z][^>]*>)" +
        @"|\\(?<esc>[\\`*_{}\[\]()#+\-.!|>])",
        RegexOptions.Compiled);

    private static string Inline(string s)
    {
        var rtf = new StringBuilder();
        var from = 0;
        foreach (Match m in InlineToken.Matches(s))
        {
            rtf.Append(Text(s[from..m.Index]));
            from = m.Index + m.Length;

            if (m.Groups["code"].Success) rtf.Append(@"{\f1\highlight4 ").Append(Escape(m.Groups["code"].Value)).Append('}');
            else if (m.Groups["alt"].Success) rtf.Append(m.Groups["alt"].Value.Length > 0 ? @"{\cf2 [" + Escape(m.Groups["alt"].Value) + "]}" : "");
            else if (m.Groups["url"].Success)
            {
                var label = m.Groups["text"].Value;
                var url = m.Groups["url"].Value;
                rtf.Append(@"{\cf3 ").Append(Inline(label)).Append('}');
                // La dirección se escribe al lado para que se vea a dónde lleva (y se pueda pulsar).
                if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && url != label)
                    rtf.Append(@"{\cf2  (").Append(Escape(url)).Append(")}");
            }
            else if (m.Groups["bold"].Success) rtf.Append(@"{\b ").Append(Inline(m.Groups["bold"].Value)).Append('}');
            else if (m.Groups["italic"].Success) rtf.Append(@"{\i ").Append(Inline(m.Groups["italic"].Value)).Append('}');
            else if (m.Groups["auto"].Success) rtf.Append(Escape(m.Groups["auto"].Value));
            else if (m.Groups["esc"].Success) rtf.Append(Escape(m.Groups["esc"].Value));
            // Las etiquetas HTML sueltas se omiten.
        }
        return rtf.Append(Text(s[from..])).ToString();
    }

    private static string Text(string s) => Escape(WebUtility.HtmlDecode(s));

    internal static string Escape(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is '\\' or '{' or '}') b.Append('\\').Append(c);
            else if (c == '\t') b.Append(@"\tab ");
            else if (c < 128) b.Append(c);
            else b.Append(@"\u").Append((short)c).Append('?'); // cada mitad de un par sustituto va por separado
        }
        return b.ToString();
    }
}
