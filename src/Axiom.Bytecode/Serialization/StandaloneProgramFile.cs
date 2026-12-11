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
    private static ReadOnlySpan<byte> Magic => "AXEXE001"u8;
    private static readonly byte[] CompilerIdentity = SHA256.HashData(Encoding.UTF8.GetBytes(AxiomVersionInfo.CompilerVersion));

    /// <summary>Only the published runner itself calls this build-time operation.</summary>
    public static void CreateTemplate(string publishedRunnerPath, string templatePath)
    {
        using var runner = OpenSource(publishedRunnerPath, templatePath);
        EnsureWindowsX64(runner);
        if (HasFooter(runner))
            throw new InvalidDataException("Исполняемый файл уже содержит метку Axiom.");
        WriteAtomic(templatePath, output =>
        {
            runner.Position = 0;
            runner.CopyTo(output);
            WriteFooter(output, 0);
        });
    }

    /// <summary>Package a validated bytecode module using the matching runner, without SDK invocation.</summary>
    public static void Save(string path, string templatePath, BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        using var runner = OpenSource(templatePath, path);
        EnsureWindowsX64(runner);
        if (ReadFooter(runner) != 0)
            throw new InvalidDataException("Ожидался шаблон runner без программы.");
        var runnerLength = runner.Length - FooterSize;
        WriteAtomic(path, output =>
        {
            runner.Position = 0;
            CopyExactly(runner, output, runnerLength);
            var before = output.Position;
            BytecodeProgramFile.Write(output, module);
            WriteFooter(output, output.Position - before);
        });
    }

    public static bool IsSealed(string path)
    {
        using var stream = File.OpenRead(path);
        return HasFooter(stream);
    }

    /// <summary>Read AXBC directly from the executable; no temporary bytecode file.</summary>
    public static BytecodeModule Load(string path)
    {
        using var stream = File.OpenRead(path);
        EnsureWindowsX64(stream);
        var length = ReadFooter(stream);
        if (length == 0)
            throw new InvalidDataException("Шаблон Axiom не содержит программы.");
        stream.Position = stream.Length - FooterSize - length;
        return BytecodeProgramFile.Read(stream, length);
    }

    private static FileStream OpenSource(string source, string destination)
    {
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Нельзя перезаписать шаблон runner.");
        return File.OpenRead(source);
    }

    private static void EnsureWindowsX64(Stream stream)
    {
        stream.Position = 0;
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        if (pe.PEHeaders.CoffHeader.Machine != Machine.Amd64 || pe.PEHeaders.PEHeader?.Magic != PEMagic.PE32Plus)
            throw new InvalidDataException("Ожидался исполняемый файл Windows x64.");
        stream.Position = 0;
    }

    private static bool HasFooter(Stream stream)
    {
        if (stream.Length < FooterSize) return false;
        Span<byte> magic = stackalloc byte[8];
        stream.Position = stream.Length - FooterSize;
        stream.ReadExactly(magic);
        return magic.SequenceEqual(Magic);
    }

    private static long ReadFooter(Stream stream)
    {
        if (!HasFooter(stream))
            throw new InvalidDataException("Отсутствует метка автономного Axiom EXE.");
        Span<byte> footer = stackalloc byte[FooterSize];
        stream.Position = stream.Length - FooterSize;
        stream.ReadExactly(footer);
        if (BinaryPrimitives.ReadInt32LittleEndian(footer[8..]) != BytecodeProgramFile.ContainerVersion ||
            BinaryPrimitives.ReadInt32LittleEndian(footer[12..]) != BytecodeModuleSerializer.CurrentArtifactSchemaVersion ||
            !CryptographicOperations.FixedTimeEquals(CompilerIdentity, footer[24..]))
            throw new InvalidDataException("Несовместимая версия шаблона Axiom runner.");
        var length = BinaryPrimitives.ReadInt64LittleEndian(footer[16..]);
        if (length < 0 || length > BytecodeProgramFile.MaxContainerBytes ||
            (length != 0 && length < BytecodeProgramFile.HeaderSize + 1) ||
            stream.Length - FooterSize - length <= 0)
            throw new InvalidDataException("Неверная длина встроенного байт-кода.");
        return length;
    }

    private static void WriteFooter(Stream stream, long length)
    {
        Span<byte> footer = stackalloc byte[FooterSize];
        Magic.CopyTo(footer);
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
