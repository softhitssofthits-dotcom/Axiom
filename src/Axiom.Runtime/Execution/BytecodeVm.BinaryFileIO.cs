using Axiom.Core;
using Axiom.Runtime.Builtins;
using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    private RuntimeTextFile RequireBinaryFile(RuntimeValue handle, string operation, TextLocation location)
    {
        var file = BuiltinFileIOHelpers.RequireOpenFile(handle, location, operation, ReportFileIOError);
        if (file.Mode == RuntimeTextFileMode.Binary) return file;
        ReportBuiltInArgumentError(operation, "file", "должен быть открыт в режиме BINARY.", location);
        throw new RuntimeFailureException();
    }

    private RuntimeValue EvaluateReadByteBuiltin(RuntimeValue handle, TextLocation location)
    {
        var file = RequireBinaryFile(handle, "READBYTE", location);
        try
        {
            return RuntimeValue.FromInteger(file.ReadBinaryByte());
        }
        catch (Exception ex) when (BuiltinFileIOHelpers.IsFileIoException(ex))
        {
            ReportFileIOError($"Функция READBYTE: не удалось прочитать байт: {ex.Message}", location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateReadBytesBuiltin(RuntimeValue handle, int count, TextLocation location)
    {
        var file = RequireBinaryFile(handle, "READBYTES", location);
        RequireNonNegativeCount("READBYTES", "count", count, location);
        try
        {
            var bytes = file.ReadBinaryBytes(count);
            var array = RuntimeArrayValue.CreateCompactByteIntegerArray(bytes, ThrowIfBuiltinCancellationRequested);
            return RuntimeValue.FromArray((ArrayTypeSymbol)ArrayTypeSymbol.Create(TypeSymbol.Integer), array);
        }
        catch (Exception ex) when (BuiltinFileIOHelpers.IsFileIoException(ex))
        {
            ReportFileIOError($"Функция READBYTES: не удалось прочитать байты: {ex.Message}", location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateWriteByteBuiltin(RuntimeValue handle, int value, TextLocation location)
    {
        var file = RequireBinaryFile(handle, "WRITEBYTE", location);
        if ((uint)value > byte.MaxValue)
        {
            ReportBuiltInArgumentError("WRITEBYTE", "value", "должен находиться в диапазоне 0..255.", location);
            throw new RuntimeFailureException();
        }
        try
        {
            file.WriteBinaryByte((byte)value);
            return RuntimeValue.FromBoolean(true);
        }
        catch (Exception ex) when (BuiltinFileIOHelpers.IsFileIoException(ex))
        {
            ReportFileIOError($"Функция WRITEBYTE: не удалось записать байт: {ex.Message}", location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateWriteBytesBuiltin(RuntimeValue handle, RuntimeValue data, TextLocation location)
    {
        var file = RequireBinaryFile(handle, "WRITEBYTES", location);
        var array = RequireArrayArgument(data, "WRITEBYTES", location);
        if (!array.IsAllocated || array.Rank != 1 || array.ElementType != TypeSymbol.Integer)
        {
            ReportBuiltInArgumentError("WRITEBYTES", "data", "должен быть выделенным одномерным массивом INTEGER.", location);
            throw new RuntimeFailureException();
        }
        // Сначала проверяем весь блок. Ошибка диапазона не оставляет частичной записи.
        var bytes = new byte[array.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            if ((i & 4095) == 0) ThrowIfBuiltinCancellationRequested();
            var index = array.LowerBound + i;
            if (!array.TryGetInteger1(index, out var value) || (uint)value > byte.MaxValue)
            {
                ReportBuiltInArgumentError("WRITEBYTES", "data", $"элемент с индексом {index} должен находиться в диапазоне 0..255.", location);
                throw new RuntimeFailureException();
            }
            bytes[i] = (byte)value;
        }
        try
        {
            file.WriteBinaryBytes(bytes);
            return RuntimeValue.FromBoolean(true);
        }
        catch (Exception ex) when (BuiltinFileIOHelpers.IsFileIoException(ex))
        {
            ReportFileIOError($"Функция WRITEBYTES: не удалось записать байты: {ex.Message}", location);
            throw new RuntimeFailureException();
        }
    }
}
