using System.Runtime.InteropServices;
using System.Text;

namespace Axiom.Runtime.Builtins;

internal static class BuiltinTextEncodingHelpers
{
    public static Encoding Resolve(string name)
    {
        return name.Trim().ToUpperInvariant() switch
        {
            "UTF-8" => new UTF8Encoding(false, true),
            "UTF-16LE" => new UnicodeEncoding(false, true, true),
            "UTF-16BE" => new UnicodeEncoding(true, true, true),
            "WINDOWS-1251" => StrictWindows1251(),
            _ => throw new ArgumentException($"Неизвестная кодировка '{name}'. Допустимы UTF-8, WINDOWS-1251, UTF-16LE, UTF-16BE.")
        };
    }

    private static Encoding StrictWindows1251()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public static string Read(string path, string name, Action? checkCancellation = null)
    {
        var encoding = Resolve(name);
        var bytes = RuntimeStringLimits.ReadBytes(path, checkCancellation);
        var start = ContentStart(bytes, encoding);
        return RuntimeStringLimits.Decode(encoding, bytes, start);
    }

    public static IReadOnlyList<string> ReadLines(string path, string? name, Action? checkCancellation = null)
    {
        var encoding = name is null ? BuiltinFileSystemHelpers.StrictUtf8TextEncoding : Resolve(name);
        var bytes = RuntimeStringLimits.ReadBytes(path, checkCancellation);
        return ReadBufferedLines(encoding, bytes, name is null, checkCancellation);
    }

    private static IReadOnlyList<string> ReadBufferedLines(Encoding encoding, byte[] bytes,
        bool fallback, Action? checkCancellation)
    {
        var start = fallback
            ? (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? 3 : 0)
            : ContentStart(bytes, encoding);
        // Retain the whole-text decoder for short-line workloads. A short
        // header followed by a long line can also benefit from byte spans.
        var content = bytes.AsSpan(start);
        if (encoding.CodePage is 1200 or 1201)
        {
            if (content.Length >= 131072 && content.Length % 2 == 0)
            {
                var nativeOrder = (encoding.CodePage == 1200) == BitConverter.IsLittleEndian;
                var cr = nativeOrder ? (ushort)13 : (ushort)0x0d00;
                var lf = nativeOrder ? (ushort)10 : (ushort)0x0a00;
                var units = MemoryMarshal.Cast<byte, ushort>(content);
                if (units[..1024].IndexOfAny(cr, lf) < 0
                    || (units.Length >= 1_048_576 && units.Slice(1024, 4096).IndexOfAny(cr, lf) < 0))
                {
                    RuntimeStringLimits.Check(encoding.GetCharCount(bytes, start, bytes.Length - start));
                    return ReadValidatedUtf16Lines(encoding, content, cr, lf, checkCancellation);
                }
            }
            return ReadWholeLines(encoding, bytes, start, fallback, checkCancellation);
        }

        if (encoding.CodePage is not (65001 or 1251) || content.Length < 65536
            || (content[..1024].IndexOfAny((byte)13, (byte)10) >= 0
                && (content.Length < 1_048_576
                    || content.Slice(1024, 4096).IndexOfAny((byte)13, (byte)10) >= 0)))
            return ReadWholeLines(encoding, bytes, start, fallback, checkCancellation);

        try
        {
            RuntimeStringLimits.Check(encoding.GetCharCount(content));
        }
        catch (DecoderFallbackException) when (fallback)
        {
            return ReadFallbackLines(bytes, checkCancellation);
        }

        return ReadValidatedByteLines(encoding, content, checkCancellation);
    }

    private static IReadOnlyList<string> ReadFallbackLines(byte[] bytes, Action? checkCancellation)
    {
        var encoding = BuiltinFileSystemHelpers.Windows1251TextEncoding;
        // The entire original snapshot, including a UTF-8 BOM, belongs to
        // the fallback encoding. Avoid the intermediate decoded string
        // only for long-line workloads; keep the short-line path unchanged.
        if (bytes.Length < 65536 || bytes.AsSpan(0, 1024).IndexOfAny((byte)13, (byte)10) >= 0)
            return BuiltinFileSystemHelpers.ReadDecodedLines(RuntimeStringLimits.Decode(encoding, bytes), checkCancellation);

        RuntimeStringLimits.Check(encoding.GetCharCount(bytes));
        return ReadValidatedByteLines(encoding, bytes, checkCancellation);
    }

    private static IReadOnlyList<string> ReadValidatedByteLines(Encoding encoding, ReadOnlySpan<byte> content,
        Action? checkCancellation)
    {
        var lines = new List<string>();
        while (true)
        {
            checkCancellation?.Invoke();
            if (content.IsEmpty) break;
            var end = content.IndexOfAny((byte)13, (byte)10);
            if (end < 0) end = content.Length;
            lines.Add(encoding.GetString(content[..end]));
            if (end == content.Length) content = [];
            else
            {
                var cr = content[end++] == 13;
                if (cr && end < content.Length && content[end] == 10) end++;
                content = content[end..];
            }
        }
        return lines;
    }

    private static IReadOnlyList<string> ReadValidatedUtf16Lines(Encoding encoding, ReadOnlySpan<byte> content,
        ushort cr, ushort lf, Action? checkCancellation)
    {
        var lines = new List<string>();
        var units = MemoryMarshal.Cast<byte, ushort>(content);
        while (true)
        {
            checkCancellation?.Invoke();
            if (units.IsEmpty) break;
            var end = units.IndexOfAny(cr, lf);
            if (end < 0) end = units.Length;
            lines.Add(encoding.GetString(MemoryMarshal.AsBytes(units[..end])));
            if (end == units.Length) units = [];
            else
            {
                var carriageReturn = units[end++] == cr;
                if (carriageReturn && end < units.Length && units[end] == lf) end++;
                units = units[end..];
            }
        }
        return lines;
    }

    private static IReadOnlyList<string> ReadWholeLines(Encoding encoding, byte[] bytes, int start,
        bool fallback, Action? checkCancellation)
    {
        string text;
        try
        {
            text = RuntimeStringLimits.Decode(encoding, bytes, start);
        }
        catch (DecoderFallbackException) when (fallback)
        {
            return ReadFallbackLines(bytes, checkCancellation);
        }
        return BuiltinFileSystemHelpers.ReadDecodedLines(text, checkCancellation);
    }

    public static void Write(string path, string text, string name, bool append, Action? checkCancellation = null)
    {
        var encoding = Resolve(name);
        // Кодирование завершено до создания/обнуления файла: ошибка не портит его.
        var payload = encoding.GetBytes(text);
        var preamble = encoding.GetPreamble();
        using var stream = new FileStream(path, append ? FileMode.OpenOrCreate : FileMode.Create,
            FileAccess.ReadWrite, FileShare.Read);
        if (append && stream.Length > 0)
        {
            ValidateStream(stream, encoding, checkCancellation);
            stream.Seek(0, SeekOrigin.End);
        }
        else
        {
            stream.Write(preamble);
        }
        stream.Write(payload);
    }

    public static long ValidateStream(FileStream stream, Encoding encoding, Action? checkCancellation = null)
    {
        stream.Position = 0;
        var header = new byte[3];
        var read = stream.ReadAtLeast(header, (int)Math.Min(3, stream.Length), throwOnEndOfStream: false);
        var start = ContentStart(header.AsSpan(0, read), encoding);
        stream.Position = start;
        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: false,
            bufferSize: 4096, leaveOpen: true);
        Span<char> characters = stackalloc char[4096];
        while (true)
        {
            checkCancellation?.Invoke();
            if (reader.Read(characters) == 0) break;
        }
        return start;
    }

    private static int ContentStart(ReadOnlySpan<byte> bytes, Encoding encoding)
    {
        // В WINDOWS-1251 эти же байты могут быть обычными буквами («яю»).
        // Явный выбор однобайтовой кодировки запрещает угадывать Unicode BOM.
        if (encoding.CodePage == 1251) return 0;
        var codePage = bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? 65001
            : bytes.StartsWith(new byte[] { 0xFF, 0xFE }) ? 1200
            : bytes.StartsWith(new byte[] { 0xFE, 0xFF }) ? 1201 : 0;
        if (codePage == 0) return 0;
        if (codePage != encoding.CodePage)
            throw new ArgumentException("BOM файла не соответствует выбранной кодировке.");
        return codePage == 65001 ? 3 : 2;
    }
}
