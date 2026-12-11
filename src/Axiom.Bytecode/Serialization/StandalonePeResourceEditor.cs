using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Text;

namespace Axiom.Bytecode;

/// <summary>
/// Rebuilds the reserved PE resource directory without shifting any section or .NET bundle byte.
/// The caller copies the unsigned, validated runner to an atomic temporary output first.
/// </summary>
internal static class StandalonePeResourceEditor
{
    private const int ReserveId = 32766;
    private const int ReserveBytes = 512 * 1024;
    private const int MaxSectionBytes = 16 * 1024 * 1024;
    private const int MaxEntries = 4096;
    private const uint Subdirectory = 0x80000000;
    private static ReadOnlySpan<byte> ReserveMagic => "AXIOM_PE_RESOURCE_RESERVE_V1"u8;

    private readonly record struct Key(string? Name, ushort Id)
    {
        internal static Key Numeric(ushort id) => new(null, id);
    }

    private readonly record struct Resource(Key Type, Key Name, ushort Language, uint CodePage, byte[] Data);

    internal static void Apply(Stream source, Stream output, long runnerLength,
        StandaloneWindowsMetadata metadata, string fileName)
    {
        if (!metadata.HasVersionFields && metadata.IconPath is null) return;
        source.Position = 0;
        using var pe = new PEReader(source, PEStreamOptions.LeaveOpen);
        var header = pe.PEHeaders.PEHeader;
        if (header?.Magic != PEMagic.PE32Plus || pe.PEHeaders.CoffHeader.Machine != Machine.Amd64 ||
            header.CertificateTableDirectory.Size != 0 || header.CertificateTableDirectory.RelativeVirtualAddress != 0)
            throw new InvalidDataException("Настройка ресурсов требует неподписанного Windows x64 runner.");

        var directory = header.ResourceTableDirectory;
        var section = pe.PEHeaders.SectionHeaders.FirstOrDefault(s =>
            s.Name == ".rsrc" && s.VirtualAddress == directory.RelativeVirtualAddress);
        if (directory.Size <= 0 || section.SizeOfRawData < directory.Size ||
            section.SizeOfRawData > MaxSectionBytes || section.PointerToRawData <= 0 ||
            (long)section.PointerToRawData + section.SizeOfRawData > runnerLength)
            throw new InvalidDataException("В runner отсутствует поддерживаемая секция ресурсов PE.");

        var original = new byte[section.SizeOfRawData];
        source.Position = section.PointerToRawData;
        source.ReadExactly(original);
        var resources = Read(original, directory.Size, section.VirtualAddress);
        var reserveIndex = resources.FindIndex(r =>
            r.Type == Key.Numeric(10) && r.Name == Key.Numeric(ReserveId) && r.Language == 0);
        if (reserveIndex < 0 || resources[reserveIndex].Data.Length != ReserveBytes ||
            !resources[reserveIndex].Data.AsSpan().StartsWith(ReserveMagic))
            throw new InvalidDataException("Шаблон runner не содержит резерв для настройки ресурсов Windows.");
        resources.RemoveAt(reserveIndex);

        if (metadata.HasVersionFields)
        {
            resources.RemoveAll(r => r.Type == Key.Numeric(16));
            resources.Add(new Resource(Key.Numeric(16), Key.Numeric(1), 0, 0,
                StandaloneVersionResource.Build(metadata, fileName)));
        }
        if (metadata.IconPath is not null)
        {
            var (group, images) = StandaloneIconResource.Read(metadata.IconPath);
            resources.RemoveAll(r => r.Type == Key.Numeric(3) || r.Type == Key.Numeric(14));
            for (var i = 0; i < images.Length; i++)
                resources.Add(new Resource(Key.Numeric(3), Key.Numeric((ushort)(i + 1)), 0, 0, images[i]));
            resources.Add(new Resource(Key.Numeric(14), Key.Numeric(1), 0, 0, group));
        }

        // Keep the entire section, all PE headers, and every following byte at the
        // original positions. Only the section's resource bytes are changed.
        var replacement = Write(resources, section.SizeOfRawData, directory.Size, section.VirtualAddress);
        output.Position = section.PointerToRawData;
        output.Write(replacement);
        output.Position = runnerLength;
    }

    private static List<Resource> Read(byte[] data, int length, int rva)
    {
        var result = new List<Resource>();
        var unique = new HashSet<(Key, Key, ushort)>();
        var directories = new HashSet<int>();
        var entriesSeen = 0;
        long totalPayloadBytes = 0;

        void Require(int offset, int size)
        {
            if (offset < 0 || size < 0 || offset > length - size)
                throw new InvalidDataException("Повреждённая таблица ресурсов PE.");
        }
        ushort U16(int offset)
        {
            Require(offset, 2);
            return BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
        }
        uint U32(int offset)
        {
            Require(offset, 4);
            return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        }
        Key ReadKey(uint value)
        {
            if ((value & Subdirectory) == 0)
            {
                if (value > ushort.MaxValue) throw new InvalidDataException("Неверный ID ресурса PE.");
                return Key.Numeric((ushort)value);
            }
            int offset = (int)(value & ~Subdirectory);
            int bytes = 2 * U16(offset);
            Require(offset + 2, bytes);
            if (bytes == 0 || bytes > 1024) throw new InvalidDataException("Неверное имя ресурса PE.");
            return new Key(Encoding.Unicode.GetString(data, offset + 2, bytes), 0);
        }

        void Visit(int offset, int depth, Key type, Key name)
        {
            if (!directories.Add(offset))
                throw new InvalidDataException("Повторная ссылка на каталог ресурсов PE.");
            Require(offset, 16);
            int named = U16(offset + 12), count = named + U16(offset + 14);
            entriesSeen += count;
            if (count == 0 || entriesSeen > MaxEntries) throw new InvalidDataException("Слишком много ресурсов PE.");
            Require(offset + 16, 8 * count);
            for (var i = 0; i < count; i++)
            {
                int entry = offset + 16 + i * 8;
                var key = ReadKey(U32(entry));
                if ((key.Name is not null) != (i < named)) throw new InvalidDataException("Неверный порядок ресурсов PE.");
                uint target = U32(entry + 4);
                int child = (int)(target & ~Subdirectory);
                if (depth < 2)
                {
                    if ((target & Subdirectory) == 0) throw new InvalidDataException("Неверный уровень ресурса PE.");
                    Visit(child, depth + 1, depth == 0 ? key : type, depth == 1 ? key : name);
                }
                else
                {
                    if ((target & Subdirectory) != 0 || key.Name is not null ||
                        !unique.Add((type, name, key.Id)))
                        throw new InvalidDataException("Неверный или повторный ресурс PE.");
                    Require(child, 16);
                    long start = (long)U32(child) - rva;
                    uint size = U32(child + 4);
                    if (start < 0 || start > int.MaxValue || size > int.MaxValue)
                        throw new InvalidDataException("Неверная граница данных ресурса PE.");
                    Require((int)start, (int)size);
                    totalPayloadBytes += size;
                    if (totalPayloadBytes > length)
                        throw new InvalidDataException("PE resource payload budget exceeded.");
                    result.Add(new Resource(type, name, key.Id, U32(child + 8),
                        data.AsSpan((int)start, (int)size).ToArray()));
                }
            }
        }

        Visit(0, 0, default, default);
        return result;
    }

    private sealed class KeyOrder : IComparer<Key>
    {
        internal static readonly KeyOrder Instance = new();
        public int Compare(Key a, Key b)
        {
            if (a.Name is not null && b.Name is not null)
                return StringComparer.Ordinal.Compare(a.Name, b.Name);
            if (a.Name is not null) return -1;
            if (b.Name is not null) return 1;
            return a.Id.CompareTo(b.Id);
        }
    }

    private sealed record Entry(Key Key, List<Entry>? Children, Resource? Value);

    private static byte[] Write(List<Resource> resources, int rawSize, int limit, int rva)
    {
        var root = resources.GroupBy(r => r.Type).OrderBy(g => g.Key, KeyOrder.Instance)
            .Select(t => new Entry(t.Key, t.GroupBy(r => r.Name).OrderBy(g => g.Key, KeyOrder.Instance)
                .Select(n => new Entry(n.Key, n.OrderBy(r => r.Language)
                    .Select(r => new Entry(Key.Numeric(r.Language), null, r)).ToList(), null)).ToList(), null))
            .ToList();

        var data = new byte[rawSize];
        int cursor = 0;
        int Allocate(int bytes, int alignment)
        {
            int offset = checked((cursor + alignment - 1) & ~(alignment - 1));
            if (bytes < 0 || offset > limit - bytes)
                throw new InvalidDataException("Выбранные иконка и метаданные не помещаются в резерв PE.");
            cursor = offset + bytes;
            return offset;
        }
        void W16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
        void W32(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);

        var slots = new List<(int Slot, Entry Entry)>();
        int Directory(List<Entry> entries)
        {
            int table = Allocate(16 + 8 * entries.Count, 4);
            int named = entries.Count(e => e.Key.Name is not null);
            W16(table + 12, checked((ushort)named));
            W16(table + 14, checked((ushort)(entries.Count - named)));
            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                int slot = table + 16 + i * 8;
                slots.Add((slot, e));
                if (e.Children is { } children)
                    W32(slot + 4, Subdirectory | (uint)Directory(children));
            }
            return table;
        }

        // Standard PE layout: directories, then names, then data records, then
        // actual resource bytes. All offsets are relative to the original root.
        Directory(root);
        foreach (var (slot, e) in slots)
        {
            if (e.Key.Name is { } name)
            {
                int nameOffset = Allocate(2 + 2 * name.Length, 2);
                W16(nameOffset, checked((ushort)name.Length));
                Encoding.Unicode.GetBytes(name, data.AsSpan(nameOffset + 2, name.Length * 2));
                W32(slot, Subdirectory | (uint)nameOffset);
            }
            else W32(slot, e.Key.Id);
        }

        var leaves = new List<(int Record, Resource Value)>();
        foreach (var (slot, e) in slots)
        {
            if (e.Value is not { } value) continue;
            int record = Allocate(16, 4);
            W32(slot + 4, (uint)record);
            leaves.Add((record, value));
        }
        foreach (var (record, value) in leaves)
        {
            int payload = Allocate(value.Data.Length, 4);
            value.Data.CopyTo(data, payload);
            W32(record, checked((uint)(rva + payload)));
            W32(record + 4, (uint)value.Data.Length);
            W32(record + 8, value.CodePage);
        }
        return data;
    }
}
