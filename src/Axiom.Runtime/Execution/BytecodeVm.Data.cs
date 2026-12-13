using Axiom.Bytecode;
using Axiom.Core;
using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    private readonly int[] _dataCursors;

    private void ExecuteDataInstruction(BytecodeCallFrame frame, int instructionIndex, VmInstruction instruction)
    {
        var stream = instruction.GetOperand(0);
        var table = _module.DataTables[stream];
        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        switch (instruction.Opcode)
        {
            case Opcode.PeekData:
                if (_dataCursors[stream] >= table.Length)
                {
                    ReportBuiltInArgumentError("READ", "DATA", "список данных исчерпан.", location);
                    throw new RuntimeFailureException();
                }
                var value = ReadConstant(table[_dataCursors[stream]]);
                frame.EvaluationStack.PushUnchecked(ConvertDataValue(value, (BytecodeDataType)instruction.GetOperand(1), location));
                break;
            case Opcode.AdvanceData:
                if (_dataCursors[stream] >= table.Length)
                {
                    ReportBuiltInArgumentError("READ", "DATA", "список данных исчерпан.", location);
                    throw new RuntimeFailureException();
                }
                InvalidateReverseExecutionHistory();
                _dataCursors[stream]++;
                break;
            case Opcode.RestoreData:
                InvalidateReverseExecutionHistory();
                _dataCursors[stream] = 0;
                break;
        }
    }

    private RuntimeValue ConvertDataValue(RuntimeValue value, BytecodeDataType target, TextLocation location)
    {
        var source = value.Type;
        if (target == BytecodeDataType.Boolean && source == TypeSymbol.Boolean ||
            target == BytecodeDataType.String && source == TypeSymbol.String ||
            target == BytecodeDataType.Integer && source == TypeSymbol.Integer ||
            target == BytecodeDataType.Long && source == TypeSymbol.Long ||
            target == BytecodeDataType.Double && source == TypeSymbol.Double ||
            target == BytecodeDataType.Decimal && source == TypeSymbol.Decimal)
            return value;

        if (target is BytecodeDataType.Integer or BytecodeDataType.Long &&
            (source == TypeSymbol.Integer || source == TypeSymbol.Long || source == TypeSymbol.Double))
        {
            long number;
            if (source == TypeSymbol.Double)
            {
                var d = value.AsDouble();
                if (Math.Truncate(d) != d)
                    return DataTypeError(value, target, location);
                if (d < -9223372036854775808d || d >= 9223372036854775808d)
                    return DataOverflow(target, location);
                number = checked((long)d);
            }
            else number = source == TypeSymbol.Integer ? value.AsInteger() : value.AsLong();
            if (target == BytecodeDataType.Long) return RuntimeValue.FromLong(number);
            if (number < int.MinValue || number > int.MaxValue) return DataOverflow(target, location);
            return RuntimeValue.FromInteger((int)number);
        }

        if (target == BytecodeDataType.Double && (source == TypeSymbol.Integer || source == TypeSymbol.Long || source == TypeSymbol.Decimal))
            return ConvertValue(value, BytecodeScalarTypeCode.Double, location);
        if (target == BytecodeDataType.Decimal && (source == TypeSymbol.Integer || source == TypeSymbol.Long))
            return ConvertValue(value, BytecodeScalarTypeCode.Decimal, location);
        if (source == TypeSymbol.String && target is BytecodeDataType.Date or BytecodeDataType.Time or BytecodeDataType.DateTime or BytecodeDataType.UtcDateTime)
        {
            var code = target switch
            {
                BytecodeDataType.Date => BytecodeScalarTypeCode.Date,
                BytecodeDataType.Time => BytecodeScalarTypeCode.Time,
                BytecodeDataType.DateTime => BytecodeScalarTypeCode.DateTime,
                _ => BytecodeScalarTypeCode.UtcDateTime
            };
            return ConvertValue(value, code, location);
        }
        return DataTypeError(value, target, location);
    }

    private RuntimeValue DataTypeError(RuntimeValue value, BytecodeDataType target, TextLocation location)
    {
        ReportBuiltInArgumentError("READ", "DATA", $"значение {value.Type.Name} несовместимо с {target}.", location);
        throw new RuntimeFailureException();
    }

    private RuntimeValue DataOverflow(BytecodeDataType target, TextLocation location)
    {
        ReportNumericOverflow("Значение READ", target == BytecodeDataType.Integer ? TypeSymbol.Integer : TypeSymbol.Long, location);
        throw new RuntimeFailureException();
    }
}
