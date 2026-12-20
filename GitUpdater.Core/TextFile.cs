using System.Text;

namespace GitUpdater.Core;

/// <summary>Un archivo de texto tal como está en disco: para guardarlo después sin cambiar nada más de lo que se edite.</summary>
public sealed class TextFile
{
    public const long MaxBytes = 10 * 1024 * 1024;

    public string Text { get; private init; } = "";
    public Encoding Encoding { get; private init; } = new UTF8Encoding(false);
    public bool Bom { get; private init; }

    /// <summary>Por qué no se puede editar, o null si se puede.</summary>
    public string? ReadOnlyReason { get; private init; }

    /// <summary>El final de línea que predomina: es el que llevan las líneas nuevas.</summary>
    public bool Crlf { get; private init; } = true;

    private byte[] _disk = Array.Empty<byte>();

    public string EncodingName => Encoding.CodePage switch
    {
        65001 => Bom ? "UTF-8 con BOM" : "UTF-8",
        1200 => "UTF-16 LE",
        1201 => "UTF-16 BE",
        _ => "Windows-1252",
    };

    private static Encoding Ansi => CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    public static TextFile Load(string path)
    {
        if (new FileInfo(path).Length > MaxBytes) return new() { ReadOnlyReason = "Pasa de 10 MB: no se abre en el editor." };
        return Parse(File.ReadAllBytes(path));
    }

    public static TextFile Parse(byte[] bytes)
    {
        Encoding encoding;
        var skip = 0;
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) (encoding, skip) = (new UTF8Encoding(false), 3);
        else if (bytes is [0xFF, 0xFE, 0, 0, ..]) return new() { ReadOnlyReason = "Está en UTF-32: no se edita aquí.", _disk = bytes };
        else if (bytes is [0xFF, 0xFE, ..]) (encoding, skip) = (new UnicodeEncoding(false, false), 2);
        else if (bytes is [0xFE, 0xFF, ..]) (encoding, skip) = (new UnicodeEncoding(true, false), 2);
        else if (Array.IndexOf(bytes, (byte)0) >= 0) return new() { ReadOnlyReason = "Es un archivo binario.", _disk = bytes };
        else
        {
            encoding = new UTF8Encoding(false);
            try { new UTF8Encoding(false, true).GetCharCount(bytes); }
            catch (DecoderFallbackException) { encoding = Ansi; }
        }

        var text = encoding.GetString(bytes, skip, bytes.Length - skip);
        // Si al volver a codificarlo no saliera lo mismo, guardarlo estropearía el archivo.
        var safe = encoding.GetBytes(text).AsSpan().SequenceEqual(bytes.AsSpan(skip));
        var crlf = 0;
        var lf = 0;
        for (var i = 0; i < text.Length; i++)
            if (text[i] == '\n') { if (i > 0 && text[i - 1] == '\r') crlf++; else lf++; }
        return new()
        {
            Text = text, Encoding = encoding, Bom = skip > 0, Crlf = lf == 0 || crlf >= lf, _disk = bytes,
            ReadOnlyReason = safe ? null : "Tiene caracteres que no se podrían guardar igual: solo lectura.",
        };
    }

    /// <summary>El archivo ya no es el que se leyó (o ha desaparecido).</summary>
    public bool ChangedOnDisk(string path)
    {
        if (!File.Exists(path)) return true;
        var info = new FileInfo(path);
        return info.Length != _disk.Length || !File.ReadAllBytes(path).AsSpan().SequenceEqual(_disk);
    }

    /// <summary>Guarda con la misma codificación y marca inicial. Los finales de línea van tal como estén en el texto.</summary>
    public TextFile Save(string path, string text)
    {
        if (ReadOnlyReason is not null) throw new InvalidOperationException(ReadOnlyReason);
        var encoding = Encoding;
        if (encoding.CodePage == 1252 && encoding.GetString(encoding.GetBytes(text)) != text)
            encoding = new UTF8Encoding(false); // se han escrito caracteres que Windows-1252 no tiene
        byte[] preamble = !Bom ? Array.Empty<byte>() : encoding.CodePage switch
        {
            1200 => new byte[] { 0xFF, 0xFE },
            1201 => new byte[] { 0xFE, 0xFF },
            _ => new byte[] { 0xEF, 0xBB, 0xBF },
        };
        var bytes = preamble.Concat(encoding.GetBytes(text)).ToArray();
        File.WriteAllBytes(path, bytes);
        return Parse(bytes);
    }
}
