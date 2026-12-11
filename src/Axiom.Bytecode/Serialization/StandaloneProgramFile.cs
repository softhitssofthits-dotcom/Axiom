using System.Buffers;
using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using Axiom.Core;

namespace Axiom.Bytecode;

/// <summary>Windows x64 single-file runner followed by an AXBC envelope and a fixed footer.</summary>
public static class StandaloneProgramFile
{
    public const string Extension = ".exe";
    public const string TemplateFileName = "axiom-runner.exe";
    private const int FooterSize = 56;
    private const int ResourceHeaderSize = 40;
    private static ReadOnlySpan<byte> Magic => "AXEXE001"u8;
    private static ReadOnlySpan<byte> ResourceMagic => "AXEXE002"u8;
    private static ReadOnlySpan<byte> ConsoleTemplateMagic => "AXRUN002"u8;
    private static readonly byte[] CompilerIdentity = SHA256.HashData(Encoding.UTF8.GetBytes(AxiomVersionInfo.CompilerVersion));

    /// <summary>Only the published runner itself calls this build-time operation.</summary>
    public static void CreateTemplate(string publishedRunnerPath, string templatePath, bool consoleOnly = false)
    {
        using var runner = OpenSource(publishedRunnerPath, templatePath);
        if (GetImagePayloadEnd(runner) != runner.Length)
            throw new InvalidDataException("Шаблон runner должен быть неподписанным.");
        if (FindFooter(runner, runner.Length) >= 0)
            throw new InvalidDataException("Исполняемый файл уже содержит метку Axiom.");
        WriteAtomic(templatePath, output =>
        {
            runner.Position = 0;
            runner.CopyTo(output);
            WriteFooter(output, 0, consoleOnlyTemplate: consoleOnly);
        });
    }

    /// <summary>Package a validated bytecode module using the matching runner, without SDK invocation.</summary>
    public static void Save(string path, string templatePath, BytecodeModule module, IReadOnlyList<StandaloneResource>? resources = null, StandaloneWindowsMetadata? metadata = null, StandaloneApplicationMode? applicationMode = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        using var runner = OpenSource(templatePath, path);
        if (GetImagePayloadEnd(runner) != runner.Length)
            throw new InvalidDataException("Шаблон runner должен быть неподписанным.");
        if (ReadFooter(runner, runner.Length - FooterSize, out var resourceTemplate, out var consoleOnlyTemplate) != 0 || resourceTemplate)
            throw new InvalidDataException("Ожидался шаблон runner без программы.");
        if (consoleOnlyTemplate)
        {
            StandaloneConsoleCompatibility.Validate(module);
            if (applicationMode == StandaloneApplicationMode.Graphical)
                throw new InvalidDataException("Облегчённый консольный runner не поддерживает графическую подсистему.");
            applicationMode = StandaloneApplicationMode.Console;
        }
        var runnerLength = runner.Length - FooterSize;
        using var archive = resources is { Count: > 0 } ? StandaloneResourceArchive.Create(resources, path, templatePath) : null;
        WriteAtomic(path, output =>
        {
            runner.Position = 0;
            CopyExactly(runner, output, runnerLength);
            if (applicationMode is { } mode)
                StandalonePeSubsystem.Apply(runner, output, runnerLength, module, mode);
            if (metadata is not null)
                StandalonePeResourceEditor.Apply(runner, output, runnerLength, metadata, Path.GetFileName(path));
            var before = output.Position;
            BytecodeProgramFile.Write(output, module);
            var bytecodeLength = output.Position - before;
            if (archive is not null)
            {
                Span<byte> header = stackalloc byte[ResourceHeaderSize];
                BinaryPrimitives.WriteInt64LittleEndian(header, archive.Length);
                SHA256.HashData(archive, header[8..]);
                archive.Position = 0;
                archive.CopyTo(output);
                output.Write(header);
            }
            WriteFooter(output, bytecodeLength, archive is not null);
        });
    }

    public static bool IsSealed(string path)
    {
        using var stream = File.OpenRead(path);
        return FindFooter(stream, GetImagePayloadEnd(stream)) >= 0;
    }

    /// <summary>Read AXBC directly from the executable; no temporary bytecode file.</summary>
    public static BytecodeModule Load(string path) => ReadPackage(path, extract: false).Module;

    /// <summary>Validate the executable and extract its selected resources for one run.</summary>
    public static StandaloneProgramPackage LoadPackage(string path) => ReadPackage(path, extract: true);

    private static StandaloneProgramPackage ReadPackage(string path, bool extract)
    {
        using var stream = File.OpenRead(path);
        var footerOffset = FindFooter(stream, GetImagePayloadEnd(stream));
        var length = ReadFooter(stream, footerOffset, out var hasResources, out _);
        if (length == 0)
            throw new InvalidDataException("Шаблон Axiom не содержит программы.");
        if (!hasResources)
        {
            stream.Position = footerOffset - length;
            return new StandaloneProgramPackage(BytecodeProgramFile.Read(stream, length), null);
        }

        var metadataOffset = footerOffset - ResourceHeaderSize;
        if (metadataOffset <= length)
            throw new InvalidDataException("Неверная граница архива ресурсов EXE.");
        Span<byte> header = stackalloc byte[ResourceHeaderSize];
        stream.Position = metadataOffset;
        stream.ReadExactly(header);
        var archiveLength = BinaryPrimitives.ReadInt64LittleEndian(header);
        if (archiveLength <= 0 || archiveLength > StandaloneResourceArchive.MaxArchiveBytes ||
            archiveLength >= metadataOffset - length)
            throw new InvalidDataException("Неверная длина архива ресурсов EXE.");
        var archiveOffset = metadataOffset - archiveLength;
        stream.Position = archiveOffset - length;
        var module = BytecodeProgramFile.Read(stream, length);
        using var archive = new ResourceArchiveSlice(stream, archiveOffset, archiveLength);
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(archive, digest);
        if (!CryptographicOperations.FixedTimeEquals(digest, header[8..]))
            throw new InvalidDataException("Нарушена целостность встроенных ресурсов (SHA-256).");
        archive.Position = 0;
        var directory = StandaloneResourceArchive.Read(archive, extract);
        return new StandaloneProgramPackage(module, directory);
    }

    private static FileStream OpenSource(string source, string destination)
    {
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Нельзя перезаписать шаблон runner.");
        return File.OpenRead(source);
    }

    // The PE security directory is a file offset, not an RVA. Authenticode appends
    // an aligned certificate table after the overlay. This is structural parsing,
    // not signature validation; trust remains the responsibility of Windows.
    private static long GetImagePayloadEnd(Stream stream)
    {
        stream.Position = 0;
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        var header = pe.PEHeaders.PEHeader;
        if (pe.PEHeaders.CoffHeader.Machine != Machine.Amd64 || header?.Magic != PEMagic.PE32Plus)
            throw new InvalidDataException("Ожидался исполняемый файл Windows x64.");
        var directory = header.CertificateTableDirectory;
        long offset = directory.RelativeVirtualAddress;
        long size = directory.Size;
        if (offset == 0 && size == 0) return stream.Length;
        if (offset <= 0 || (offset & 7) != 0 || size < 8 || (size & 7) != 0 ||
            offset + size != stream.Length || offset < header.SizeOfHeaders)
            throw new InvalidDataException("Неверная граница таблицы сертификатов EXE.");
        foreach (var section in pe.PEHeaders.SectionHeaders)
            if ((long)section.PointerToRawData + section.SizeOfRawData > offset)
                throw new InvalidDataException("Таблица сертификатов пересекает секцию EXE.");
        Span<byte> entry = stackalloc byte[8];
        for (long cursor = offset; cursor < stream.Length;)
        {
            stream.Position = cursor;
            stream.ReadExactly(entry);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(entry);
            var aligned = ((long)length + 7) & ~7L;
            if (length < 8 || aligned > stream.Length - cursor)
                throw new InvalidDataException("Неверная запись таблицы сертификатов EXE.");
            cursor += aligned;
        }
        return offset;
    }

    private static long FindFooter(Stream stream, long payloadEnd)
    {
        // Only a certificate table permits up to seven zero alignment bytes.
        var maxPadding = payloadEnd == stream.Length ? 0 : 7;
        Span<byte> magic = stackalloc byte[8];
        for (var padding = 0; padding <= maxPadding; padding++)
        {
            if (padding != 0)
            {
                stream.Position = payloadEnd - padding;
                if (stream.ReadByte() != 0) break;
            }
            var offset = payloadEnd - padding - FooterSize;
            if (offset < 0) break;
            stream.Position = offset;
            stream.ReadExactly(magic);
            if (magic.SequenceEqual(Magic) || magic.SequenceEqual(ResourceMagic) || magic.SequenceEqual(ConsoleTemplateMagic)) return offset;
        }
        return -1;
    }

    private static long ReadFooter(Stream stream, long footerOffset, out bool hasResources, out bool consoleOnlyTemplate)
    {
        if (footerOffset < 0)
            throw new InvalidDataException("Отсутствует метка автономного Axiom EXE.");
        Span<byte> footer = stackalloc byte[FooterSize];
        stream.Position = footerOffset;
        stream.ReadExactly(footer);
        hasResources = footer[..8].SequenceEqual(ResourceMagic);
        consoleOnlyTemplate = footer[..8].SequenceEqual(ConsoleTemplateMagic);
        if (!hasResources && !consoleOnlyTemplate && !footer[..8].SequenceEqual(Magic))
            throw new InvalidDataException("Отсутствует метка автономного Axiom EXE.");
        if (BinaryPrimitives.ReadInt32LittleEndian(footer[8..]) != BytecodeProgramFile.ContainerVersion ||
            BinaryPrimitives.ReadInt32LittleEndian(footer[12..]) != BytecodeModuleSerializer.CurrentArtifactSchemaVersion ||
            !CryptographicOperations.FixedTimeEquals(CompilerIdentity, footer[24..]))
            throw new InvalidDataException("Несовместимая версия шаблона Axiom runner.");
        var length = BinaryPrimitives.ReadInt64LittleEndian(footer[16..]);
        if ((hasResources && length == 0) || (consoleOnlyTemplate && length != 0) || length < 0 || length > BytecodeProgramFile.MaxContainerBytes ||
            (length != 0 && length < BytecodeProgramFile.HeaderSize + 1) ||
            footerOffset - length <= 0)
            throw new InvalidDataException("Неверная длина встроенного байт-кода.");
        return length;
    }

    private static void WriteFooter(Stream stream, long length, bool hasResources = false, bool consoleOnlyTemplate = false)
    {
        Span<byte> footer = stackalloc byte[FooterSize];
        (consoleOnlyTemplate ? ConsoleTemplateMagic : hasResources ? ResourceMagic : Magic).CopyTo(footer);
        BinaryPrimitives.WriteInt32LittleEndian(footer[8..], BytecodeProgramFile.ContainerVersion);
        BinaryPrimitives.WriteInt32LittleEndian(footer[12..], BytecodeModuleSerializer.CurrentArtifactSchemaVersion);
        BinaryPrimitives.WriteInt64LittleEndian(footer[16..], length);
        CompilerIdentity.CopyTo(footer[24..]);
        stream.Write(footer);
    }

    private static void CopyExactly(Stream source, Stream destination, long length)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            while (length > 0)
            {
                var chunk = (int)Math.Min(length, buffer.Length);
                source.ReadExactly(buffer.AsSpan(0, chunk));
                destination.Write(buffer.AsSpan(0, chunk));
                length -= chunk;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void WriteAtomic(string path, Action<FileStream> write)
    {
        path = Path.GetFullPath(path);
        if (!Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Ожидалось расширение .exe.", nameof(path));
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Запись EXE через ссылку запрещена.");
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.exe.tmp");
        var created = false;
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                write(output);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
            created = false;
        }
        finally { if (created) File.Delete(temporary); }
    }
}
