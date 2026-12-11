using System.Buffers.Binary;

namespace Axiom.Bytecode;

/// <summary>Windows process startup subsystem, independent of the Axiom graphics API.</summary>
public enum StandaloneApplicationMode
{
    Automatic,
    Console,
    Graphical
}

internal static class StandalonePeSubsystem
{
    internal static StandaloneApplicationMode Resolve(BytecodeModule module, StandaloneApplicationMode mode)
    {
        if (mode is StandaloneApplicationMode.Console or StandaloneApplicationMode.Graphical)
            return mode;
        if (mode != StandaloneApplicationMode.Automatic)
            throw new ArgumentOutOfRangeException(nameof(mode));

        // Conservative auto-selection: a native window is requested by the entry
        // routine and no routine uses terminal PRINT/INPUT. Mixed programs retain
        // the console; a developer may explicitly select Graphical if appropriate.
        var entry = module.Routines.FirstOrDefault(r => r.Id == module.EntryPointRoutineId);
        bool hasWindow = entry is not null &&
            entry.Instructions.Any(i => i.Opcode is Opcode.Screen or Opcode.Canvas);
        bool terminalIo = module.Routines.Any(r => r.Instructions.Any(i =>
            i.Opcode is Opcode.PrintValue or Opcode.PrintUsing or Opcode.PrintSeparator or
                Opcode.PrintLine or Opcode.Input ||
            (i.Opcode == Opcode.Sleep && i.OperandCount == 1 && i.GetOperand(0) == 0)));
        return hasWindow && !terminalIo ? StandaloneApplicationMode.Graphical : StandaloneApplicationMode.Console;
    }

    internal static void Apply(Stream source, Stream output, long runnerLength,
        BytecodeModule module, StandaloneApplicationMode mode)
    {
        var selected = Resolve(module, mode);
        source.Position = 0;
        Span<byte> dos = stackalloc byte[64];
        source.ReadExactly(dos);
        int peOffset = BinaryPrimitives.ReadInt32LittleEndian(dos[60..]);
        if (BinaryPrimitives.ReadUInt16LittleEndian(dos) != 0x5a4d ||
            peOffset < 64 || peOffset > runnerLength - 94)
            throw new InvalidDataException("Неверный заголовок PE при выборе режима приложения.");

        // PE signature + COFF header + first 70 bytes of PE32+ optional header.
        Span<byte> pe = stackalloc byte[94];
        source.Position = peOffset;
        source.ReadExactly(pe);
        if (BinaryPrimitives.ReadUInt32LittleEndian(pe) != 0x4550 ||
            BinaryPrimitives.ReadUInt16LittleEndian(pe[4..]) != 0x8664 ||
            BinaryPrimitives.ReadUInt16LittleEndian(pe[20..]) < 70 ||
            BinaryPrimitives.ReadUInt16LittleEndian(pe[24..]) != 0x20b)
            throw new InvalidDataException("Ожидался заголовок Windows x64 PE32+.");
        int subsystemOffset = 24 + 68;
        ushort old = BinaryPrimitives.ReadUInt16LittleEndian(pe[subsystemOffset..]);
        if (old is not (2 or 3))
            throw new InvalidDataException("Шаблон runner не является приложением Windows GUI или Console.");

        ushort value = selected == StandaloneApplicationMode.Graphical ? (ushort)2 : (ushort)3;
        if (value == old) return;
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        output.Position = (long)peOffset + subsystemOffset;
        output.Write(bytes);
        output.Position = runnerLength;
    }
}
