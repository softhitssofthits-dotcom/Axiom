using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Axiom.Bytecode;

/// <summary>Portable executable envelope; diagnostic JSON snapshots remain a separate format.</summary>
public static class BytecodeProgramFile
{
    public const string Extension = ".axbc";
    public const int ContainerVersion = 1;
    public const int MaxPayloadBytes = 128 * 1024 * 1024;
    internal const int HeaderSize = 44;
    internal const long MaxContainerBytes = HeaderSize + (long)MaxPayloadBytes;
    private static ReadOnlySpan<byte> Magic => "AXBC"u8;

    public static void Save(string path, BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        path = Path.GetFullPath(path);
        if (!Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Ожидалось расширение .axbc.", nameof(path));
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Запись байт-кода через ссылку запрещена.");

        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.axbc.tmp");
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                Write(stream, module);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temporary);
        }
    }

    internal static void Write(Stream stream, BytecodeModule module)
    {
        Validate(module);
        var payload = Encoding.UTF8.GetBytes(BytecodeModuleSerializer.SerializeToJson(module));
        if (payload.Length > MaxPayloadBytes)
            throw new InvalidDataException("Байт-код превышает допустимый размер 128 МиБ.");
        Span<byte> header = stackalloc byte[HeaderSize];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], ContainerVersion);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], payload.Length);
        SHA256.HashData(payload, header[12..]);
        stream.Write(header);
        stream.Write(payload);
    }

    public static BytecodeModule Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(stream, stream.Length);
    }

    internal static BytecodeModule Read(Stream stream, long containerLength)
    {
        if (containerLength <= HeaderSize || containerLength > MaxContainerBytes)
            throw new InvalidDataException("Неверный размер файла байт-кода.");
        Span<byte> header = stackalloc byte[HeaderSize];
        stream.ReadExactly(header);
        if (!header[..4].SequenceEqual(Magic))
            throw new InvalidDataException("Неверная сигнатура файла байт-кода.");
        if (BinaryPrimitives.ReadInt32LittleEndian(header[4..]) != ContainerVersion)
            throw new InvalidDataException("Несовместимая версия контейнера байт-кода.");
        var length = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
        if (length <= 0 || length > MaxPayloadBytes || containerLength != HeaderSize + (long)length)
            throw new InvalidDataException("Неверный размер файла байт-кода.");
        var payload = new byte[length];
        stream.ReadExactly(payload);
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(payload, digest);
        if (!CryptographicOperations.FixedTimeEquals(digest, header[12..]))
            throw new InvalidDataException("Нарушена целостность файла байт-кода (SHA-256).");

        try
        {
            using var json = new MemoryStream(payload, writable: false);
            var artifact = BytecodeModuleSerializer.DeserializeArtifactFromJson(json);
            if (artifact.ArtifactSchemaVersion != BytecodeModuleSerializer.CurrentArtifactSchemaVersion)
                throw new InvalidDataException("Несовместимая схема исполняемого байт-кода.");
            var module = BytecodeModuleSerializer.FromArtifact(artifact);
            Validate(module);
            return module;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException
            or FormatException or OverflowException or KeyNotFoundException or IndexOutOfRangeException
            or NullReferenceException or InvalidCastException)
        {
            throw new InvalidDataException("Неверная структура исполняемого байт-кода.", error);
        }
    }

    private static void Validate(BytecodeModule module)
    {
        var result = new BytecodeModuleValidator().Validate(module);
        if (!result.Succeeded)
            throw new InvalidDataException("Недопустимый модуль байт-кода: " + result.Diagnostics[0].Message);
    }
}
