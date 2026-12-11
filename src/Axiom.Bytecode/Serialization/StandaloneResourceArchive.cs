using System.Buffers;
using System.IO.Compression;

namespace Axiom.Bytecode;

/// <summary>A selected immutable file, named relative to the project root.</summary>
public sealed record StandaloneResource(string Name, string SourcePath);

/// <summary>Owns the private temporary resource directory for one run.</summary>
public sealed class StandaloneProgramPackage : IDisposable
{
    internal StandaloneProgramPackage(BytecodeModule module, string? resourceDirectory)
    {
        Module = module;
        ResourceDirectory = resourceDirectory;
    }

    public BytecodeModule Module { get; }
    public string? ResourceDirectory { get; }
    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (ResourceDirectory is not null)
            StandaloneResourceArchive.RemoveDirectory(ResourceDirectory);
    }
}

internal static class StandaloneResourceArchive
{
    internal const int MaxEntries = 10_000;
    internal const long MaxExpandedBytes = 1024L * 1024 * 1024;
    internal const long MaxArchiveBytes = MaxExpandedBytes + 16 * 1024 * 1024;

    internal static FileStream Create(IReadOnlyList<StandaloneResource> resources, string outputPath, string templatePath)
    {
        if (resources.Count is <= 0 or > MaxEntries)
            throw new InvalidDataException("Недопустимое количество встроенных ресурсов.");
        ValidateNames(resources.Select(r => r.Name));
        var scratch = new FileStream(Path.Combine(Path.GetTempPath(), $"axiom-assets-{Guid.NewGuid():N}.zip"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 128 * 1024, FileOptions.DeleteOnClose);
        try
        {
            long total = 0;
            using (var zip = new ZipArchive(scratch, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var resource in resources.OrderBy(r => r.Name, StringComparer.Ordinal))
                {
                    var path = Path.GetFullPath(resource.SourcePath);
                    if (path.Equals(Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase) ||
                        path.Equals(Path.GetFullPath(templatePath), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Выходной EXE или runner не может быть встроенным ресурсом.");
                    for (string? item = path; item is not null; item = Path.GetDirectoryName(item))
                        if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException("Ссылки во встроенных ресурсах запрещены: " + item);
                    using var input = File.OpenRead(path);
                    if (input.Length > MaxExpandedBytes - total)
                        throw new InvalidDataException("Встроенные ресурсы превышают 1 ГиБ.");
                    total += input.Length;
                    var entry = zip.CreateEntry(resource.Name, CompressionLevel.Optimal);
                    entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var destination = entry.Open();
                    CopyBounded(input, destination, input.Length);
                }
            }
            if (scratch.Length > MaxArchiveBytes)
                throw new InvalidDataException("Архив встроенных ресурсов слишком велик.");
            scratch.Position = 0;
            return scratch;
        }
        catch
        {
            scratch.Dispose();
            throw;
        }
    }

    internal static string? Read(Stream archive, bool extract)
    {
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count is <= 0 or > MaxEntries)
            throw new InvalidDataException("Недопустимое количество встроенных ресурсов.");
        ValidateNames(zip.Entries.Select(e => e.FullName));
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            if (entry.Length < 0 || entry.Length > MaxExpandedBytes - total)
                throw new InvalidDataException("Распакованные ресурсы превышают 1 ГиБ.");
            total += entry.Length;
        }
        if (!extract) return null;

        var directory = Directory.CreateTempSubdirectory("axiom-res-").FullName;
        try
        {
            foreach (var entry in zip.Entries)
            {
                var path = Path.Combine(directory, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var input = entry.Open())
                using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    CopyBounded(input, output, entry.Length);
                File.SetAttributes(path, FileAttributes.ReadOnly);
            }
            return directory;
        }
        catch
        {
            RemoveDirectory(directory);
            throw;
        }
    }

    internal static void RemoveDirectory(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(directory, recursive: true);
    }

    private static void CopyBounded(Stream input, Stream output, long expected)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            long count = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (read > expected - count)
                    throw new InvalidDataException("Размер ресурса не соответствует объявленному.");
                output.Write(buffer, 0, read);
                count += read;
            }
            if (count != expected)
                throw new InvalidDataException("Размер ресурса не соответствует объявленному.");
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void ValidateNames(IEnumerable<string> names)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 1024)
                throw new InvalidDataException("Недопустимое имя встроенного ресурса.");
            var segments = name.Split('/');
            foreach (var segment in segments)
            {
                if (segment.Length is 0 or > 255 || segment is "." or ".." ||
                    segment.EndsWith('.') || segment.EndsWith(' ') ||
                    segment.Any(c => c < 32 || "<>:\"\\|?*".Contains(c)) || IsDeviceName(segment))
                    throw new InvalidDataException("Недопустимое имя встроенного ресурса: " + name);
            }
            if (!files.Add(name) || directories.Contains(name))
                throw new InvalidDataException("Конфликт имён встроенных ресурсов: " + name);
            for (var index = name.IndexOf('/'); index >= 0; index = name.IndexOf('/', index + 1))
            {
                var parent = name[..index];
                if (files.Contains(parent))
                    throw new InvalidDataException("Конфликт файла и каталога ресурсов: " + name);
                directories.Add(parent);
            }
        }
    }

    private static bool IsDeviceName(string segment)
    {
        var stem = segment.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[3]));
    }
}

/// <summary>Read-only seekable view; ZIP offsets are relative to the embedded archive.</summary>
internal sealed class ResourceArchiveSlice(Stream source, long offset, long length) : Stream
{
    private long _position;
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position
    {
        get => _position;
        set
        {
            if (value < 0 || value > length) throw new IOException("Недопустимая позиция архива.");
            _position = value;
        }
    }
    public override int Read(byte[] buffer, int offsetInBuffer, int count) =>
        Read(buffer.AsSpan(offsetInBuffer, count));
    public override int Read(Span<byte> buffer)
    {
        source.Position = offset + _position;
        var count = source.Read(buffer[..(int)Math.Min(buffer.Length, length - _position)]);
        _position += count;
        return count;
    }
    public override long Seek(long value, SeekOrigin origin)
    {
        Position = checked(value + (origin switch
        {
            SeekOrigin.Begin => 0,
            SeekOrigin.Current => _position,
            SeekOrigin.End => length,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        }));
        return Position;
    }
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offsetInBuffer, int count) => throw new NotSupportedException();
}
