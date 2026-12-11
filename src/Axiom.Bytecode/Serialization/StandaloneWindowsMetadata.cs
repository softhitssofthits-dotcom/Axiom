using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Axiom.Bytecode;

/// <summary>Optional Windows shell metadata. It does not change Axiom execution semantics.</summary>
public sealed record StandaloneWindowsMetadata(string? Name = null, string? Company = null,
    string? Version = null, string? IconPath = null)
{
    internal bool HasVersionFields => Name is not null || Company is not null || Version is not null;
}

internal static class StandaloneVersionResource
{
    internal static byte[] Build(StandaloneWindowsMetadata metadata, string fileName)
    {
        var name = Validate(metadata.Name ?? Path.GetFileNameWithoutExtension(fileName), "Название");
        var company = Validate(metadata.Company ?? "", "Автор");
        fileName = Validate(fileName, "Имя файла");
        var version = metadata.Version ?? "1.0.0.0";
        var parts = version.Split('.');
        var numbers = new ushort[4];
        if (parts.Length != 4 || parts.Where((part, i) =>
                !ushort.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])).Any())
            throw new ArgumentException("Версия EXE должна содержать четыре числа от 0 до 65535.");
        version = string.Join(".", numbers.Select(n => n.ToString(CultureInfo.InvariantCulture)));
        uint ms = ((uint)numbers[0] << 16) | numbers[1];
        uint ls = ((uint)numbers[2] << 16) | numbers[3];
        var fixedInfo = new byte[52];
        uint[] values = [0xFEEF04BD, 0x00010000, ms, ls, ms, ls, 0x3f, 0, 0x40004, 1, 0, 0, 0];
        for (var i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(fixedInfo.AsSpan(4 * i), values[i]);

        byte[] StringValue(string key, string value)
        {
            var bytes = Encoding.Unicode.GetBytes(value + "\0");
            return Block(key, 1, bytes, bytes.Length / 2);
        }

        var table = Block("040904B0", 1, [], 0,
            StringValue("CompanyName", company),
            StringValue("FileDescription", name),
            StringValue("FileVersion", version),
            StringValue("InternalName", Path.GetFileNameWithoutExtension(fileName)),
            StringValue("OriginalFilename", fileName),
            StringValue("ProductName", name),
            StringValue("ProductVersion", version));
        byte[] translation = [0x09, 0x04, 0xb0, 0x04];
        return Block("VS_VERSION_INFO", 0, fixedInfo, fixedInfo.Length,
            Block("StringFileInfo", 1, [], 0, table),
            Block("VarFileInfo", 1, [], 0, Block("Translation", 0, translation, translation.Length)));
    }

    private static string Validate(string value, string field)
    {
        if (value.Length > 256 || value.Contains('\0') || value.Any(char.IsControl))
            throw new ArgumentException(field + ": не более 256 символов без управляющих символов.");
        return value;
    }

    private static byte[] Block(string key, ushort type, byte[] value, int valueLength, params byte[][] children)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.Unicode, leaveOpen: true);
        writer.Write((ushort)0);
        writer.Write(checked((ushort)valueLength));
        writer.Write(type);
        writer.Write(Encoding.Unicode.GetBytes(key + "\0"));
        Align();
        writer.Write(value);
        foreach (var child in children)
        {
            Align();
            writer.Write(child);
        }
        var result = stream.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(result, checked((ushort)result.Length));
        return result;

        void Align()
        {
            while ((stream.Position & 3) != 0) writer.Write((byte)0);
        }
    }
}

internal static class StandaloneIconResource
{
    internal const int MaxIconBytes = 448 * 1024;

    internal static (byte[] Group, byte[][] Images) Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is < 22 or > MaxIconBytes)
            throw new InvalidDataException("ICO должен иметь размер от 22 до 458752 байт.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        var span = bytes.AsSpan();
        var count = BinaryPrimitives.ReadUInt16LittleEndian(span[4..]);
        if (BinaryPrimitives.ReadUInt16LittleEndian(span) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(span[2..]) != 1 ||
            count is < 1 or > 32 || 6 + 16 * count > bytes.Length)
            throw new InvalidDataException("Неверная структура ICO.");
        var group = new byte[6 + 14 * count];
        span[..6].CopyTo(group);
        var images = new byte[count][];
        var ranges = new List<(int Start, int End)>();
        for (var i = 0; i < count; i++)
        {
            var entry = span.Slice(6 + 16 * i, 16);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (entry[3] != 0 || size == 0 || offset < 6 + 16 * count ||
                (ulong)offset + size > (ulong)bytes.Length)
                throw new InvalidDataException("Неверная граница изображения ICO.");
            int start = (int)offset, end = start + (int)size;
            if (ranges.Any(r => start < r.End && r.Start < end && (start != r.Start || end != r.End)))
                throw new InvalidDataException("Пересекающиеся изображения ICO.");
            ranges.Add((start, end));
            var image = span[start..end];
            int width = entry[0] == 0 ? 256 : entry[0];
            int height = entry[1] == 0 ? 256 : entry[1];
            ValidateImage(image, width, height);
            images[i] = image.ToArray();
            entry[..12].CopyTo(group.AsSpan(6 + 14 * i));
            BinaryPrimitives.WriteUInt16LittleEndian(group.AsSpan(6 + 14 * i + 12), (ushort)(i + 1));
        }
        if (images.Sum(x => x.Length) > MaxIconBytes)
            throw new InvalidDataException("Изображения ICO превышают допустимый объём.");
        return (group, images);
    }

    private static void ValidateImage(ReadOnlySpan<byte> image, int width, int height)
    {
        ReadOnlySpan<byte> png = [137, 80, 78, 71, 13, 10, 26, 10];
        if (image.StartsWith(png))
        {
            if (image.Length < 33 || BinaryPrimitives.ReadUInt32BigEndian(image[8..]) != 13 ||
                !image.Slice(12, 4).SequenceEqual("IHDR"u8) ||
                BinaryPrimitives.ReadUInt32BigEndian(image[16..]) != width ||
                BinaryPrimitives.ReadUInt32BigEndian(image[20..]) != height)
                throw new InvalidDataException("Неверные размеры PNG в ICO.");
            return;
        }

        if (image.Length >= 12)
        {
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(image);
            if (headerSize == 12 &&
                BinaryPrimitives.ReadUInt16LittleEndian(image[4..]) == width &&
                BinaryPrimitives.ReadUInt16LittleEndian(image[6..]) == 2 * height)
                return;
            if (headerSize >= 40 && headerSize <= image.Length &&
                BinaryPrimitives.ReadInt32LittleEndian(image[4..]) == width &&
                BinaryPrimitives.ReadInt32LittleEndian(image[8..]) == 2 * height)
                return;
        }
        throw new InvalidDataException("Изображение ICO должно быть PNG или DIB с корректными размерами.");
    }
}
