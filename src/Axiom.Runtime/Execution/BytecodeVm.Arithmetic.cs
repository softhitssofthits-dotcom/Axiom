using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Axiom.Bytecode;
using Axiom.Core;
using Axiom.Runtime.Builtins;
using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    private void ExecuteIntegralDivideInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var left, out var right)
            && right != 0 && (left != int.MinValue || right != -1))
        {
            stack.ReplaceIntegerOperands(left / right);
            return;
        }

        if (stack.TryGetLongOperands(out var longLeft, out var longRight)
            && longRight != 0)
        {
            try
            {
                stack.ReplaceLongOperands(checked(longLeft / longRight));
                return;
            }
            catch (OverflowException)
            {
                // Обычный путь выдаёт прежнюю диагностику переполнения LONG.
            }
        }

        ExecuteBinaryInstruction(frame, Opcode.IntegralDivide, instructionIndex);
    }

    private void ExecuteIntegerLogicalInstruction(BytecodeCallFrame frame, Opcode opcode, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var left, out var right))
        {
            stack.ReplaceIntegerOperands(opcode == Opcode.Eqv ? ~(left ^ right) : ~left | right);
            return;
        }

        if (stack.TryGetLongOperands(out var longLeft, out var longRight))
        {
            stack.ReplaceLongOperands(opcode == Opcode.Eqv ? ~(longLeft ^ longRight) : ~longLeft | longRight);
            return;
        }

        ExecuteBinaryInstruction(frame, opcode, instructionIndex);
    }

    private void ExecuteBinaryInstruction(BytecodeCallFrame frame, Opcode opcode, int instructionIndex)
    {
        var stack = frame.EvaluationStack;

        // Немедленная пара DOUBLE для '^': доменный отказ (отрицательное
        // основание с нецелой степенью) и не конечный результат уходят в
        // общий путь с прежними диагностиками.
        if (opcode == Opcode.Power && stack.TryGetDoubleOperands(out var powerBase, out var powerExponent))
        {
            if (!(powerBase < 0d && !double.IsInteger(powerExponent)))
            {
                var powerResult = Math.Pow(powerBase, powerExponent);
                if (double.IsFinite(powerResult))
                {
                    stack.ReplaceDoubleOperands(powerResult);
                    return;
                }
            }
        }

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateFastBinaryInstruction(opcode, left, right, out var fastResult))
        {
            stack.Push(fastResult);
            return;
        }

        var location = ResolveLocation(frame.Routine.Id, instructionIndex);

        stack.Push(opcode switch
        {
            Opcode.Add => EvaluateAdd(left, right, location),
            Opcode.Concat => RuntimeValue.FromString(RuntimeStringLimits.Concat(left.ToDisplayString(), right.ToDisplayString())),
            Opcode.Subtract => EvaluateSubtract(left, right, location),
            Opcode.Multiply => EvaluateMultiply(left, right, location),
            Opcode.Power => EvaluatePower(left, right, location),
            Opcode.Divide => EvaluateDivide(left, right, location),
            Opcode.IntegralDivide => EvaluateIntegralDivide(left, right, location),
            Opcode.Modulo => EvaluateModulo(left, right, location),
            Opcode.And => EvaluateAnd(left, right, location),
            Opcode.Or => EvaluateOr(left, right, location),
            Opcode.Xor => EvaluateXor(left, right, location),
            Opcode.Eqv => EvaluateEqv(left, right, location),
            Opcode.Imp => EvaluateImp(left, right, location),
            Opcode.ShiftLeft => EvaluateShiftLeft(left, right, location),
            Opcode.ShiftRight => EvaluateShiftRight(left, right, location),
            Opcode.CompareEqual => RuntimeValue.FromBoolean(ValuesEqual(left, right)),
            Opcode.CompareNotEqual => RuntimeValue.FromBoolean(!ValuesEqual(left, right)),
            Opcode.CompareLess => RuntimeValue.FromBoolean(Compare(left, right, location) < 0),
            Opcode.CompareLessOrEqual => RuntimeValue.FromBoolean(Compare(left, right, location) <= 0),
            Opcode.CompareGreater => RuntimeValue.FromBoolean(Compare(left, right, location) > 0),
            Opcode.CompareGreaterOrEqual => RuntimeValue.FromBoolean(Compare(left, right, location) >= 0),
            _ => throw new InvalidOperationException($"Unsupported binary opcode '{opcode}'.")
        });
    }

    private void ExecuteAddInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight))
        {
            try
            {
                stack.ReplaceIntegerOperands(checked(integerLeft + integerRight));
                return;
            }
            catch (OverflowException)
            {
                // Обычный путь выдаёт прежнюю диагностику и расположение ошибки.
            }
        }
        if (stack.TryGetLongOperands(out var longLeft, out var longRight))
        {
            try
            {
                stack.ReplaceLongOperands(checked(longLeft + longRight));
                return;
            }
            catch (OverflowException)
            {
                // Обычный путь выдаёт прежнюю диагностику и расположение ошибки.
            }
        }
        if (stack.TryGetDoubleOperands(out var doubleLeft, out var doubleRight))
        {
            var doubleSum = doubleLeft + doubleRight;
            if (double.IsFinite(doubleSum))
            {
                stack.ReplaceDoubleOperands(doubleSum);
                return;
            }

            // Неконечный результат оставляет стек нетронутым: общий путь
            // формирует действующую диагностику MB3008.
        }
        if (TryExecutePackedDecimalBinary(stack, Opcode.Add)) return;

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotAdd(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateAdd(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteAddLongIntegerInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;

        // Прямые операнды: LONG слева (непосредственный или объект) и
        // INTEGER справа; результат остаётся непосредственным LONG.
        if (stack.Count >= 2
            && stack.TryReadLong(1, out var directLeft)
            && stack.TryReadInteger(0, out var directRight))
        {
            try
            {
                var directSum = checked(directLeft + directRight);
                stack.DiscardTop(2);
                stack.PushLong(directSum);
                return;
            }
            catch (OverflowException)
            {
                // Стек не изменён: прежний путь формирует диагностику переполнения.
            }
        }

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (left.Type == TypeSymbol.Long && right.Type == TypeSymbol.Integer)
        {
            try
            {
                stack.PushUnchecked(RuntimeValue.FromLong(checked(GetLongUnchecked(left) + GetIntegerUnchecked(right))));
                return;
            }
            catch (OverflowException)
            {
            }
        }

        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        stack.PushUnchecked(EvaluateAdd(
            ConvertValue(right, BytecodeScalarTypeCode.Long, location),
            left,
            location));
    }

    private void ExecuteSubtractInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight))
        {
            try
            {
                stack.ReplaceIntegerOperands(checked(integerLeft - integerRight));
                return;
            }
            catch (OverflowException)
            {
                // Обычный путь выдаёт прежнюю диагностику и расположение ошибки.
            }
        }
        if (stack.TryGetLongOperands(out var longLeft, out var longRight))
        {
            try
            {
                stack.ReplaceLongOperands(checked(longLeft - longRight));
                return;
            }
            catch (OverflowException)
            {
                // Обычный путь выдаёт прежнюю диагностику и расположение ошибки.
            }
        }
        if (stack.TryGetDoubleOperands(out var doubleLeft, out var doubleRight))
        {
            var difference = doubleLeft - doubleRight;
            if (double.IsFinite(difference))
            {
                stack.ReplaceDoubleOperands(difference);
                return;
            }
        }
        if (TryExecutePackedDecimalBinary(stack, Opcode.Subtract)) return;

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotSubtract(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateSubtract(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteModuloInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight)
            && integerRight != 0
            && (integerLeft != int.MinValue || integerRight != -1))
        {
            stack.ReplaceIntegerOperands(integerLeft % integerRight);
            return;
        }

        if (stack.TryGetLongOperands(out var longLeft, out var longRight)
            && longRight != 0)
        {
            try
            {
                stack.ReplaceLongOperands(checked(longLeft % longRight));
                return;
            }
            catch (OverflowException)
            {
                // Обычный путь выдаёт прежнюю диагностику переполнения LONG.
            }
        }

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotModulo(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateModulo(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteAndInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight))
        {
            stack.ReplaceIntegerOperands(integerLeft & integerRight);
            return;
        }

        if (stack.TryGetLongOperands(out var longLeft, out var longRight))
        {
            stack.ReplaceLongOperands(longLeft & longRight);
            return;
        }

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotAnd(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateAnd(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteOrInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight))
        {
            stack.ReplaceIntegerOperands(integerLeft | integerRight);
            return;
        }

        if (stack.TryGetLongOperands(out var longLeft, out var longRight))
        {
            stack.ReplaceLongOperands(longLeft | longRight);
            return;
        }

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotOr(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateOr(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteXorInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight))
        {
            stack.ReplaceIntegerOperands(integerLeft ^ integerRight);
            return;
        }

        if (stack.TryGetLongOperands(out var longLeft, out var longRight))
        {
            stack.ReplaceLongOperands(longLeft ^ longRight);
            return;
        }

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotXor(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateXor(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteShiftLeftInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight) && integerRight is >= 0 and <= 63)
        {
            stack.ReplaceIntegerOperands(integerLeft << integerRight);
            return;
        }

        if (TryExecutePackedShift(stack, leftShift: true))
        {
            return;
        }

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotShiftLeft(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateShiftLeft(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteShiftRightInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight) && integerRight is >= 0 and <= 63)
        {
            stack.ReplaceIntegerOperands(integerLeft >> integerRight);
            return;
        }

        if (TryExecutePackedShift(stack, leftShift: false))
        {
            return;
        }

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotShiftRight(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateShiftRight(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    /// <summary>
    /// Сдвиг LONG-значения на целый счётчик без материализации операндов.
    /// Счётчик читается как INTEGER или LONG с тем же приведением, что и
    /// GetShiftCount; вне диапазона 0..63 работает прежний путь с MB3005.
    /// </summary>
    private static bool TryExecutePackedShift(BytecodeEvaluationStack stack, bool leftShift)
    {
        if (stack.Count < 2 || stack.PeekVmValue(1).Kind is not (VmValueKind.Integer or VmValueKind.Long))
        {
            return false;
        }

        int count;
        if (stack.TryReadInteger(0, out var integerCount))
        {
            count = integerCount;
        }
        else if (stack.TryReadLong(0, out var longCount))
        {
            count = unchecked((int)longCount);
        }
        else
        {
            return false;
        }

        if (count is < 0 or > 63)
        {
            return false;
        }

        var value = stack.PeekVmValue(1);
        if (value.Kind == VmValueKind.Integer)
            stack.ReplaceIntegerOperands(leftShift ? value.Integer << count : value.Integer >> count);
        else
            stack.ReplaceLongOperands(leftShift ? value.Long << count : value.Long >> count);
        return true;
    }

    private void ExecuteNegateInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetImmediateInteger(out var integer) && integer != int.MinValue)
        {
            stack.ReplaceImmediateInteger(-integer);
            return;
        }

        if (stack.TryGetImmediateLong(out var immediateLong))
        {
            try
            {
                stack.ReplaceImmediateLong(checked(-immediateLong));
                return;
            }
            catch (OverflowException)
            {
                // Обычный путь выдаёт прежнюю диагностику переполнения LONG.
            }
        }

        // Знаковая инверсия IEEE точна для всех значений; не конечные
        // результаты уходят в общий путь с прежней обработкой.
        if (stack.TryGetImmediateDouble(out var immediateDouble) && double.IsFinite(-immediateDouble))
        {
            stack.ReplaceTopWithDouble(-immediateDouble);
            return;
        }

        if (stack.TryGetImmediateDecimal(out var immediateDecimal))
        {
            stack.ReplaceTopWithDecimal(-immediateDecimal);
            return;
        }

        var operand = frame.EvaluationStack.PopUnchecked();

        if (TryEvaluateHotNegate(operand, out var result))
        {
            frame.EvaluationStack.PushUnchecked(result);
            return;
        }

        frame.EvaluationStack.Push(EvaluateNegate(operand, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private static bool TryEvaluateHotNegate(RuntimeValue operand, out RuntimeValue result)
    {
        result = RuntimeValue.Void;

        if (operand.Type == TypeSymbol.Integer)
        {
            try
            {
                result = RuntimeValue.FromInteger(checked(-GetIntegerUnchecked(operand)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (operand.Type == TypeSymbol.Long)
        {
            try
            {
                result = RuntimeValue.FromLong(checked(-GetLongUnchecked(operand)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (operand.Type == TypeSymbol.Double)
        {
            var value = -GetDoubleUnchecked(operand);
            if (double.IsFinite(value))
            {
                result = RuntimeValue.FromDouble(value);
                return true;
            }

            return false;
        }

        if (operand.Type == TypeSymbol.Decimal)
        {
            try
            {
                result = RuntimeValue.FromDecimal(checked(-GetDecimalUnchecked(operand)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        return false;
    }

    private void ExecuteNotInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetImmediateInteger(out var integer))
        {
            stack.ReplaceImmediateInteger(~integer);
            return;
        }

        if (stack.TryGetImmediateLong(out var immediateLong))
        {
            stack.ReplaceImmediateLong(~immediateLong);
            return;
        }

        var operand = frame.EvaluationStack.PopUnchecked();

        if (TryEvaluateHotNot(operand, out var result))
        {
            frame.EvaluationStack.PushUnchecked(result);
            return;
        }

        frame.EvaluationStack.Push(EvaluateNot(operand, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private static bool TryEvaluateHotNot(RuntimeValue operand, out RuntimeValue result)
    {
        result = RuntimeValue.Void;

        if (operand.Type == TypeSymbol.Boolean)
        {
            result = RuntimeValue.FromBoolean(!GetBooleanUnchecked(operand));
            return true;
        }

        if (operand.Type == TypeSymbol.Integer)
        {
            result = RuntimeValue.FromInteger(~GetIntegerUnchecked(operand));
            return true;
        }

        if (operand.Type == TypeSymbol.Long)
        {
            result = RuntimeValue.FromLong(~GetLongUnchecked(operand));
            return true;
        }

        return false;
    }

    private static bool TryConsumeIntegerComparison(BytecodeEvaluationStack stack, Opcode opcode, out bool result)
    {
        result = false;
        if (!stack.TryGetIntegerOperands(out var left, out var right)) return false;
        result = opcode switch
        {
            Opcode.CompareEqual => left == right,
            Opcode.CompareNotEqual => left != right,
            Opcode.CompareLess => left < right,
            Opcode.CompareLessOrEqual => left <= right,
            Opcode.CompareGreater => left > right,
            Opcode.CompareGreaterOrEqual => left >= right,
            _ => throw new InvalidOperationException("Неподдерживаемое сравнение INTEGER.")
        };
        stack.DiscardIntegerOperands();
        return true;
    }

    private static bool TryConsumeLongComparison(BytecodeEvaluationStack stack, Opcode opcode, out bool result)
    {
        result = false;
        if (!stack.TryGetLongOperands(out var left, out var right)) return false;
        result = opcode switch
        {
            Opcode.CompareEqual => left == right,
            Opcode.CompareNotEqual => left != right,
            Opcode.CompareLess => left < right,
            Opcode.CompareLessOrEqual => left <= right,
            Opcode.CompareGreater => left > right,
            Opcode.CompareGreaterOrEqual => left >= right,
            _ => throw new InvalidOperationException("Неподдерживаемое сравнение LONG.")
        };
        stack.DiscardIntegerOperands();
        return true;
    }

    /// <summary>
    /// Сравнение двух операндов одного непосредственного типа без материализации:
    /// INTEGER, LONG, конечные DOUBLE и календарные значения; прочие сочетания идут прежним путём.
    /// </summary>
    private static bool TryConsumeNumericComparison(BytecodeEvaluationStack stack, Opcode opcode, out bool result)
    {
        return TryConsumeIntegerComparison(stack, opcode, out result)
            || TryConsumeLongComparison(stack, opcode, out result)
            || TryConsumeDoubleComparison(stack, opcode, out result)
            || TryConsumeDecimalComparison(stack, opcode, out result)
            || TryConsumeTemporalComparison(stack, opcode, out result);
    }

    private static bool TryConsumeDoubleComparison(BytecodeEvaluationStack stack, Opcode opcode, out bool result)
    {
        result = false;
        // Не меняем договор сравнения неконечных или смешанных значений:
        // они остаются в общем пути с прежним порядком сравнений.
        if (!stack.TryGetDoubleOperands(out var left, out var right)
            || !double.IsFinite(left) || !double.IsFinite(right))
            return false;

        result = opcode switch
        {
            Opcode.CompareEqual => left == right,
            Opcode.CompareNotEqual => left != right,
            Opcode.CompareLess => left < right,
            Opcode.CompareLessOrEqual => left <= right,
            Opcode.CompareGreater => left > right,
            Opcode.CompareGreaterOrEqual => left >= right,
            _ => throw new InvalidOperationException("Неподдерживаемое сравнение DOUBLE.")
        };
        stack.DiscardTop(2);
        return true;
    }

    // Упакованные календарные операнды сравниваются по номеру дня или тикам
    // без материализации: пара DATE, TIME, DATETIME или UTCDATETIME одного
    // вида снимается со стека и заменяется непосредственным BOOLEAN.
    private static bool TryConsumeTemporalComparison(BytecodeEvaluationStack stack, Opcode opcode, out bool result)
    {
        result = false;
        var index = stack.Count - 2;
        if (index < 0)
        {
            return false;
        }

        var leftKind = stack.PeekVmValue(1).Kind;
        if (leftKind is not (VmValueKind.Date or VmValueKind.Time
            or VmValueKind.DateTime or VmValueKind.UtcDateTime)
            || stack.PeekVmValue(0).Kind != leftKind)
        {
            return false;
        }

        if (!stack.TryGetTemporalOperands(leftKind, out var left, out var right))
        {
            return false;
        }

        result = opcode switch
        {
            Opcode.CompareEqual => left == right,
            Opcode.CompareNotEqual => left != right,
            Opcode.CompareLess => left < right,
            Opcode.CompareLessOrEqual => left <= right,
            Opcode.CompareGreater => left > right,
            Opcode.CompareGreaterOrEqual => left >= right,
            _ => false
        };
        stack.DiscardTop(2);
        return true;
    }
    private void ExecuteJumpIfEqualInstruction(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (TryConsumeNumericComparison(stack, Opcode.CompareEqual, out var integerResult))
        {
            if (integerResult) frame.InstructionPointer = instruction.GetOperand(0);
            return;
        }
        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();
        var targetInstruction = instruction.GetOperand(0);

        if (TryEvaluateFastComparisonCondition(Opcode.CompareEqual, left, right, out var fastShouldJump))
        {
            if (fastShouldJump)
            {
                frame.InstructionPointer = targetInstruction;
            }

            return;
        }

        if (ValuesEqual(left, right))
        {
            frame.InstructionPointer = targetInstruction;
        }
    }

    private void ExecuteCompareEqualInstruction(BytecodeCallFrame frame)
    {
        var stack = frame.EvaluationStack;
        if (TryConsumeNumericComparison(stack, Opcode.CompareEqual, out var integerResult))
        {
            stack.PushUnchecked(RuntimeValue.FromBoolean(integerResult));
            return;
        }
        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();
        stack.PushUnchecked(RuntimeValue.FromBoolean(ValuesEqual(left, right)));
    }

    private void ExecuteCompareNotEqualInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (TryConsumeNumericComparison(stack, Opcode.CompareNotEqual, out var integerResult))
        {
            stack.PushUnchecked(RuntimeValue.FromBoolean(integerResult));
            return;
        }
        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateFastComparisonCondition(Opcode.CompareNotEqual, left, right, out var result))
        {
            stack.PushUnchecked(RuntimeValue.FromBoolean(result));
            return;
        }

        stack.PushUnchecked(RuntimeValue.FromBoolean(
            !ValuesEqual(left, right)));
    }

    private void ExecuteJumpIfNotEqualInstruction(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (TryConsumeNumericComparison(stack, Opcode.CompareNotEqual, out var integerResult))
        {
            if (integerResult) frame.InstructionPointer = instruction.GetOperand(0);
            return;
        }
        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();
        var targetInstruction = instruction.GetOperand(0);

        if (TryEvaluateFastComparisonCondition(Opcode.CompareNotEqual, left, right, out var fastShouldJump))
        {
            if (fastShouldJump)
            {
                frame.InstructionPointer = targetInstruction;
            }

            return;
        }

        if (!ValuesEqual(left, right))
        {
            frame.InstructionPointer = targetInstruction;
        }
    }

    private void ExecuteJumpIfLessInstruction(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        ExecuteOrderedComparisonJumpInstruction(frame, instruction, instructionIndex, Opcode.CompareLess);
    }

    private void ExecuteCompareLessInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        ExecuteOrderedComparisonInstruction(frame, instructionIndex, Opcode.CompareLess);
    }

    private void ExecuteJumpIfLessOrEqualInstruction(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        ExecuteOrderedComparisonJumpInstruction(frame, instruction, instructionIndex, Opcode.CompareLessOrEqual);
    }

    private void ExecuteCompareLessOrEqualInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        ExecuteOrderedComparisonInstruction(frame, instructionIndex, Opcode.CompareLessOrEqual);
    }

    private void ExecuteJumpIfGreaterInstruction(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        ExecuteOrderedComparisonJumpInstruction(frame, instruction, instructionIndex, Opcode.CompareGreater);
    }

    private void ExecuteJumpIfGreaterOrEqualInstruction(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        ExecuteOrderedComparisonJumpInstruction(frame, instruction, instructionIndex, Opcode.CompareGreaterOrEqual);
    }

    private void ExecuteCompareGreaterOrEqualInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        ExecuteOrderedComparisonInstruction(frame, instructionIndex, Opcode.CompareGreaterOrEqual);
    }

    private void ExecuteOrderedComparisonInstruction(
        BytecodeCallFrame frame,
        int instructionIndex,
        Opcode comparisonOpcode)
    {
        var stack = frame.EvaluationStack;
        if (TryConsumeNumericComparison(stack, comparisonOpcode, out var integerResult))
        {
            stack.PushUnchecked(RuntimeValue.FromBoolean(integerResult));
            return;
        }
        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateFastComparisonCondition(comparisonOpcode, left, right, out var result))
        {
            stack.PushUnchecked(RuntimeValue.FromBoolean(result));
            return;
        }

        var comparison = Compare(left, right, ResolveLocation(frame.Routine.Id, instructionIndex));
        var comparisonResult = comparisonOpcode switch
        {
            Opcode.CompareLess => comparison < 0,
            Opcode.CompareLessOrEqual => comparison <= 0,
            Opcode.CompareGreaterOrEqual => comparison >= 0,
            _ => false
        };

        stack.PushUnchecked(RuntimeValue.FromBoolean(comparisonResult));
    }

    private void ExecuteOrderedComparisonJumpInstruction(
        BytecodeCallFrame frame,
         VmInstruction instruction,
        int instructionIndex,
        Opcode comparisonOpcode)
    {
        var stack = frame.EvaluationStack;
        if (TryConsumeNumericComparison(stack, comparisonOpcode, out var integerResult))
        {
            if (integerResult) frame.InstructionPointer = instruction.GetOperand(0);
            return;
        }
        var right = stack.Pop();
        var left = stack.Pop();
        var targetInstruction = instruction.GetOperand(0);

        if (TryEvaluateFastComparisonCondition(comparisonOpcode, left, right, out var fastShouldJump))
        {
            if (fastShouldJump)
            {
                frame.InstructionPointer = targetInstruction;
            }

            return;
        }

        var comparison = Compare(left, right, ResolveLocation(frame.Routine.Id, instructionIndex));
        var shouldJump = comparisonOpcode switch
        {
            Opcode.CompareLess => comparison < 0,
            Opcode.CompareLessOrEqual => comparison <= 0,
            Opcode.CompareGreater => comparison > 0,
            Opcode.CompareGreaterOrEqual => comparison >= 0,
            _ => false
        };

        if (shouldJump)
        {
            frame.InstructionPointer = targetInstruction;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ExecuteJumpIfBooleanInstruction(
        BytecodeCallFrame frame,
         VmInstruction instruction,
        bool invertCondition)
    {
        var shouldJump = GetBooleanUnchecked(frame.EvaluationStack.PopUnchecked());
        if (invertCondition)
        {
            shouldJump = !shouldJump;
        }

        if (shouldJump)
        {
            frame.InstructionPointer = instruction.GetOperand(0);
        }
    }

    private void ExecuteJumpIfForDoneLocalInstruction(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        // Непосредственное INTEGER-сравнение не материализует значения слотов.
        // Условие в точности повторяет INTEGER-ветвь TryShouldTerminateLocalForLoop.
        if (frame.TryReadLocalInteger(instruction.GetOperand(0), out var immediateCurrent)
            && frame.TryReadLocalInteger(instruction.GetOperand(1), out var immediateEnd)
            && frame.TryReadLocalInteger(instruction.GetOperand(2), out var immediateStep))
        {
            if (immediateStep > 0 ? immediateCurrent > immediateEnd : immediateCurrent < immediateEnd)
            {
                frame.InstructionPointer = instruction.GetOperand(3);
            }

            return;
        }

        // Непосредственное LONG-сравнение повторяет LONG-ветвь того же метода.
        if (frame.TryReadLocalLong(instruction.GetOperand(0), out var longCurrent)
            && frame.TryReadLocalLong(instruction.GetOperand(1), out var longEnd)
            && frame.TryReadLocalLong(instruction.GetOperand(2), out var longStep))
        {
            if (longStep > 0L ? longCurrent > longEnd : longCurrent < longEnd)
            {
                frame.InstructionPointer = instruction.GetOperand(3);
            }

            return;
        }

        if (TryCheckPackedFor(frame, instruction.GetOperand(0), instruction.GetOperand(1), instruction.GetOperand(2), out var packedDone))
        {
            if (packedDone) frame.InstructionPointer = instruction.GetOperand(3);
            return;
        }

        frame.LoadForLoopLocalValues(
            instruction.GetOperand(0),
            instruction.GetOperand(1),
            instruction.GetOperand(2),
            out var current,
            out var end,
            out var step);

        if (TryShouldTerminateLocalForLoop(current, end, step, out var shouldJump))
        {
            if (shouldJump)
            {
                frame.InstructionPointer = instruction.GetOperand(3);
            }

            return;
        }

        if (IsZero(step))
        {
            ReportRuntimeDiagnostic(
                DiagnosticCodes.StepZero,
                "В цикле FOR недопустим STEP 0.",
                ResolveLocation(frame.Routine.Id, instructionIndex));
            throw new RuntimeFailureException();
        }

        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var comparison = Compare(current, end, location);
        var stepIsPositive = step.Type switch
        {
            var type when type == TypeSymbol.Integer => step.AsInteger() > 0,
            var type when type == TypeSymbol.Long => step.AsLong() > 0L,
            var type when type == TypeSymbol.Double => step.AsDouble() > 0d,
            var type when type == TypeSymbol.Decimal => step.AsDecimal() > 0m,
            _ => false
        };
        if (stepIsPositive ? comparison > 0 : comparison < 0)
        {
            frame.InstructionPointer = instruction.GetOperand(3);
        }
    }

    private void ExecuteMultiplyInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (stack.TryGetIntegerOperands(out var integerLeft, out var integerRight))
        {
            try
            {
                stack.ReplaceIntegerOperands(checked(integerLeft * integerRight));
                return;
            }
            catch (OverflowException)
            {
                // Сохраняем операнды для прежней диагностики переполнения.
            }
        }
        if (stack.TryGetLongOperands(out var longLeft, out var longRight))
        {
            try
            {
                stack.ReplaceLongOperands(checked(longLeft * longRight));
                return;
            }
            catch (OverflowException)
            {
                // Сохраняем операнды для прежней диагностики переполнения.
            }
        }
        // Однотипная пара DOUBLE остаётся в распакованном стеке.
        // Неконечный результат оставляет операнды для прежней диагностики.
        if (stack.TryGetDoubleOperands(out var doubleLeft, out var doubleRight))
        {
            var product = doubleLeft * doubleRight;
            if (double.IsFinite(product))
            {
                stack.ReplaceDoubleOperands(product);
                return;
            }
        }

        if (TryExecutePackedDecimalBinary(stack, Opcode.Multiply)) return;

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotMultiply(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateMultiply(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteDivideInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        // Деление на +/-0 и переполнение не изменяют стек: общий путь
        // сохраняет точную диагностику, координаты и обработку CATCH.
        if (stack.TryGetDoubleOperands(out var doubleLeft, out var doubleRight) && doubleRight != 0d)
        {
            var quotient = doubleLeft / doubleRight;
            if (double.IsFinite(quotient))
            {
                stack.ReplaceDoubleOperands(quotient);
                return;
            }
        }

        if (TryExecutePackedDecimalBinary(stack, Opcode.Divide)) return;

        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateHotDivide(left, right, out var result))
        {
            stack.PushUnchecked(result);
            return;
        }

        stack.PushUnchecked(EvaluateDivide(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    private void ExecuteCompareGreaterInstruction(BytecodeCallFrame frame, int instructionIndex)
    {
        var stack = frame.EvaluationStack;
        if (TryConsumeNumericComparison(stack, Opcode.CompareGreater, out var integerResult))
        {
            stack.PushUnchecked(RuntimeValue.FromBoolean(integerResult));
            return;
        }
        var right = stack.PopUnchecked();
        var left = stack.PopUnchecked();

        if (TryEvaluateFastComparisonCondition(Opcode.CompareGreater, left, right, out var isGreater))
        {
            stack.PushUnchecked(RuntimeValue.FromBoolean(isGreater));
            return;
        }

        stack.PushUnchecked(RuntimeValue.FromBoolean(
            Compare(left, right, ResolveLocation(frame.Routine.Id, instructionIndex)) > 0));
    }

    private void ExecuteAdvanceForLoopLocalInstruction(BytecodeCallFrame frame,  VmInstruction instruction, int instructionIndex)
    {
        var currentSlot = instruction.GetOperand(0);

        // Непосредственное INTEGER-продвижение: счётчик остаётся распакованным.
        // Переполнение и отказ слота передают управление прежнему пути, который
        // формирует диагностику MB3008 с прежним расположением.
        if (frame.TryReadLocalInteger(currentSlot, out var immediateCurrent)
            && frame.TryReadLocalInteger(instruction.GetOperand(1), out var immediateStep))
        {
            try
            {
                if (frame.TryStoreImmediateInteger(currentSlot, checked(immediateCurrent + immediateStep)))
                {
                    return;
                }
            }
            catch (OverflowException)
            {
            }
        }

        // Непосредственное LONG-продвижение с тем же договором переполнения.
        if (frame.TryReadLocalLong(currentSlot, out var longCurrent)
            && frame.TryReadLocalLong(instruction.GetOperand(1), out var longStep))
        {
            try
            {
                if (frame.TryStoreImmediateLong(currentSlot, checked(longCurrent + longStep)))
                {
                    return;
                }
            }
            catch (OverflowException)
            {
            }
        }

        if (TryAdvancePackedFor(frame, currentSlot, instruction.GetOperand(1))) return;

        frame.LoadForLoopAdvanceValues(currentSlot, instruction.GetOperand(1), out var current, out var step);

        if (TryAdvanceLocalForLoop(current, step, out var nextValue))
        {
            frame.StoreNumericLocalValueUnchecked(currentSlot, nextValue);
            return;
        }

        frame.StoreNumericLocalValueUnchecked(
            currentSlot,
            EvaluateAdd(current, step, ResolveLocation(frame.Routine.Id, instructionIndex)));
    }

    /// <summary>
    /// Слитная суперинструкция управления FOR (O07-1): инкремент счётчика на шаг
    /// и проверка завершения в одном диспетчере. Ветви и диагностики повторяют
    /// пару ExecuteAdvanceForLoopLocalInstruction + ExecuteJumpIfForDoneLocalInstruction
    /// ветвь-в-ветвь; отличаются только цели перехода: не завершён — вход в тело,
    /// завершён — выход из цикла.
    /// </summary>
    /// <summary>
    /// Исполнение слитной пары загрузок (LoadLocalPair/LoadLocalConst) до общего
    /// свитча плотного цикла. Тело вынесено из цикла диспетчеризации: кейсы
    /// свитча и развёрнутые обработчики в его теле увеличивали разогрев метода
    /// (наблюдение O07-6); неинлайновый вызов сохраняет компактность цикла.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ExecuteFusedLoadPair(BytecodeCallFrame frame, VmInstruction instruction, int ip)
    {
        if (instruction.Opcode == Opcode.LoadLocalPair)
        {
            frame.PushLocalValueOntoEvaluationStack(instruction.A);
            frame.PushLocalValueOntoEvaluationStack(instruction.B);
        }
        else
        {
            frame.PushLocalValueOntoEvaluationStack(instruction.A);
            frame.EvaluationStack.PushUnchecked(ReadConstantUnchecked(instruction.B));
        }

        frame.InstructionPointer = ip + 2;
    }

    private void ExecuteStepForLoopLocal(BytecodeCallFrame frame, VmInstruction instruction, int instructionIndex)
    {
        var counterSlot = instruction.A;
        var limitSlot = instruction.B;
        var stepSlot = instruction.C;
        var bodyEntry = instruction.D;
        var exitTarget = instruction.E;

        // 1. Инкремент счётчика: непосредственное INTEGER-продвижение, счётчик
        //    остаётся распакованным; переполнение и отказ слота передают управление
        //    прежним ветвям с диагностикой MB3008 на месте инструкции.
        if (frame.TryReadLocalInteger(counterSlot, out var immediateCurrent)
            && frame.TryReadLocalInteger(stepSlot, out var immediateStep))
        {
            try
            {
                if (frame.TryStoreImmediateInteger(counterSlot, checked(immediateCurrent + immediateStep)))
                {
                    StepForLoopLocalCheck(frame, instruction, instructionIndex, bodyEntry, exitTarget);
                    return;
                }
            }
            catch (OverflowException)
            {
            }
        }

        // Непосредственное LONG-продвижение с тем же договором переполнения.
        if (frame.TryReadLocalLong(counterSlot, out var longCurrent)
            && frame.TryReadLocalLong(stepSlot, out var longStep))
        {
            try
            {
                if (frame.TryStoreImmediateLong(counterSlot, checked(longCurrent + longStep)))
                {
                    StepForLoopLocalCheck(frame, instruction, instructionIndex, bodyEntry, exitTarget);
                    return;
                }
            }
            catch (OverflowException)
            {
            }
        }

        if (TryAdvancePackedFor(frame, counterSlot, stepSlot))
        {
            StepForLoopLocalCheck(frame, instruction, instructionIndex, bodyEntry, exitTarget);
            return;
        }

        frame.LoadForLoopAdvanceValues(counterSlot, stepSlot, out var current, out var step);

        if (TryAdvanceLocalForLoop(current, step, out var nextValue))
        {
            frame.StoreNumericLocalValueUnchecked(counterSlot, nextValue);
            StepForLoopLocalCheck(frame, instruction, instructionIndex, bodyEntry, exitTarget);
            return;
        }

        frame.StoreNumericLocalValueUnchecked(
            counterSlot,
            EvaluateAdd(current, step, ResolveLocation(frame.Routine.Id, instructionIndex)));
        StepForLoopLocalCheck(frame, instruction, instructionIndex, bodyEntry, exitTarget);
    }

    /// <summary>
    /// Проверка завершения слитного шага FOR: ветви повторяют
    /// ExecuteJumpIfForDoneLocalInstruction; отличаются только цели перехода.
    /// </summary>
    private void StepForLoopLocalCheck(
        BytecodeCallFrame frame,
        VmInstruction instruction,
        int instructionIndex,
        int bodyEntry,
        int exitTarget)
    {
        var counterSlot = instruction.A;
        var limitSlot = instruction.B;
        var stepSlot = instruction.C;

        // Непосредственное INTEGER-сравнение не материализует значения слотов.
        // Условие в точности повторяет INTEGER-ветвь TryShouldTerminateLocalForLoop.
        if (frame.TryReadLocalInteger(counterSlot, out var immediateCurrent)
            && frame.TryReadLocalInteger(limitSlot, out var immediateEnd)
            && frame.TryReadLocalInteger(stepSlot, out var immediateStep))
        {
            var done = immediateStep > 0 ? immediateCurrent > immediateEnd : immediateCurrent < immediateEnd;
            frame.InstructionPointer = done ? exitTarget : bodyEntry;
            return;
        }

        // Непосредственное LONG-сравнение повторяет LONG-ветвь того же метода.
        if (frame.TryReadLocalLong(counterSlot, out var longCurrent)
            && frame.TryReadLocalLong(limitSlot, out var longEnd)
            && frame.TryReadLocalLong(stepSlot, out var longStep))
        {
            var done = longStep > 0L ? longCurrent > longEnd : longCurrent < longEnd;
            frame.InstructionPointer = done ? exitTarget : bodyEntry;
            return;
        }

        if (TryCheckPackedFor(frame, counterSlot, limitSlot, stepSlot, out var packedDone))
        {
            frame.InstructionPointer = packedDone ? exitTarget : bodyEntry;
            return;
        }

        frame.LoadForLoopLocalValues(
            counterSlot,
            limitSlot,
            stepSlot,
            out var current,
            out var end,
            out var step);

        if (TryShouldTerminateLocalForLoop(current, end, step, out var shouldJump))
        {
            frame.InstructionPointer = shouldJump ? exitTarget : bodyEntry;
            return;
        }

        if (IsZero(step))
        {
            ReportRuntimeDiagnostic(
                DiagnosticCodes.StepZero,
                "В цикле FOR недопустим STEP 0.",
                ResolveLocation(frame.Routine.Id, instructionIndex));
            throw new RuntimeFailureException();
        }

        var location = ResolveLocation(frame.Routine.Id, instructionIndex);
        var comparison = Compare(current, end, location);
        var stepIsPositive = step.Type switch
        {
            var type when type == TypeSymbol.Integer => step.AsInteger() > 0,
            var type when type == TypeSymbol.Long => step.AsLong() > 0L,
            var type when type == TypeSymbol.Double => step.AsDouble() > 0d,
            var type when type == TypeSymbol.Decimal => step.AsDecimal() > 0m,
            _ => false
        };
        frame.InstructionPointer = stepIsPositive ? (comparison > 0 ? exitTarget : bodyEntry)
            : (comparison < 0 ? exitTarget : bodyEntry);
    }

    private static bool TryEvaluateFastBinaryInstruction(
        Opcode opcode,
        RuntimeValue left,
        RuntimeValue right,
        out RuntimeValue result)
    {
        result = RuntimeValue.Void;

        if (left.Type != right.Type)
        {
            return false;
        }

        if (opcode is Opcode.CompareEqual or Opcode.CompareNotEqual)
        {
            var equal = ValuesEqual(left, right);
            result = RuntimeValue.FromBoolean(opcode == Opcode.CompareEqual ? equal : !equal);
            return true;
        }

        if (TryEvaluateFastComparison(opcode, left, right, out result))
        {
            return true;
        }

        if (left.Type == TypeSymbol.Boolean)
        {
            return TryEvaluateFastBooleanBinaryInstruction(opcode, GetBooleanUnchecked(left), GetBooleanUnchecked(right), out result);
        }

        if (left.Type == TypeSymbol.Integer)
        {
            return TryEvaluateFastIntegerBinaryInstruction(opcode, GetIntegerUnchecked(left), GetIntegerUnchecked(right), out result);
        }

        if (left.Type == TypeSymbol.Long)
        {
            return TryEvaluateFastLongBinaryInstruction(opcode, GetLongUnchecked(left), GetLongUnchecked(right), out result);
        }

        if (left.Type == TypeSymbol.String && opcode is Opcode.Add or Opcode.Concat)
        {
            result = RuntimeValue.FromString(RuntimeStringLimits.Concat(GetStringUnchecked(left), GetStringUnchecked(right)));
            return true;
        }

        return false;
    }

    private static bool TryExecutePackedDecimalBinary(BytecodeEvaluationStack stack, Opcode opcode)
    {
        if (!stack.TryGetDecimalOperands(out var left, out var right)
            || (opcode == Opcode.Divide && right == 0m))
            return false;

        try
        {
            var value = opcode switch
            {
                Opcode.Add => left + right,
                Opcode.Subtract => left - right,
                Opcode.Multiply => left * right,
                Opcode.Divide => left / right,
                _ => throw new InvalidOperationException("Неподдерживаемая операция DECIMAL.")
            };
            stack.ReplaceDecimalOperands(value);
            return true;
        }
        catch (OverflowException)
        {
            // Операнды остаются на стеке для исходной диагностики.
            return false;
        }
    }

    private static bool TryConsumeDecimalComparison(BytecodeEvaluationStack stack, Opcode opcode, out bool result)
    {
        result = false;
        if (!stack.TryGetDecimalOperands(out var left, out var right)) return false;
        var comparison = decimal.Compare(left, right);
        result = opcode switch
        {
            Opcode.CompareEqual => comparison == 0,
            Opcode.CompareNotEqual => comparison != 0,
            Opcode.CompareLess => comparison < 0,
            Opcode.CompareLessOrEqual => comparison <= 0,
            Opcode.CompareGreater => comparison > 0,
            Opcode.CompareGreaterOrEqual => comparison >= 0,
            _ => throw new InvalidOperationException("Неподдерживаемое сравнение DECIMAL.")
        };
        stack.DiscardTop(2);
        return true;
    }

    private static bool TryEvaluateHotAdd(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;
        var type = left.Type;

        if (type != right.Type)
        {
            return false;
        }

        if (type == TypeSymbol.Integer)
        {
            try
            {
                result = RuntimeValue.FromInteger(checked(GetIntegerUnchecked(left) + GetIntegerUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (type == TypeSymbol.Long)
        {
            try
            {
                result = RuntimeValue.FromLong(checked(GetLongUnchecked(left) + GetLongUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (type == TypeSymbol.Double)
        {
            result = TryCreateFiniteDouble(GetDoubleUnchecked(left) + GetDoubleUnchecked(right));
            return result != RuntimeValue.Void;
        }

        if (type == TypeSymbol.Decimal)
        {
            try
            {
                result = RuntimeValue.FromDecimal(checked(GetDecimalUnchecked(left) + GetDecimalUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (type == TypeSymbol.String)
        {
            result = RuntimeValue.FromString(RuntimeStringLimits.Concat(GetStringUnchecked(left), GetStringUnchecked(right)));
            return true;
        }

        return false;
    }

    private static bool TryEvaluateHotMultiply(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;
        var type = left.Type;

        if (type != right.Type)
        {
            return false;
        }

        if (type == TypeSymbol.Integer)
        {
            try
            {
                result = RuntimeValue.FromInteger(checked(GetIntegerUnchecked(left) * GetIntegerUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (type == TypeSymbol.Long)
        {
            try
            {
                result = RuntimeValue.FromLong(checked(GetLongUnchecked(left) * GetLongUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (type == TypeSymbol.Double)
        {
            result = TryCreateFiniteDouble(GetDoubleUnchecked(left) * GetDoubleUnchecked(right));
            return result != RuntimeValue.Void;
        }

        if (type == TypeSymbol.Decimal)
        {
            try
            {
                result = RuntimeValue.FromDecimal(checked(GetDecimalUnchecked(left) * GetDecimalUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool TryEvaluateHotDivide(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;

        if (left.Type == TypeSymbol.Double && right.Type == TypeSymbol.Double)
        {
            var divisor = GetDoubleUnchecked(right);
            if (divisor == 0d)
            {
                return false;
            }

            result = TryCreateFiniteDouble(GetDoubleUnchecked(left) / divisor);
            return result != RuntimeValue.Void;
        }

        if (left.Type == TypeSymbol.Decimal && right.Type == TypeSymbol.Decimal)
        {
            var divisor = GetDecimalUnchecked(right);
            if (divisor == 0m)
            {
                return false;
            }

            try
            {
                result = RuntimeValue.FromDecimal(GetDecimalUnchecked(left) / divisor);
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool TryEvaluateHotSubtract(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;
        var type = left.Type;

        if (type != right.Type)
        {
            return false;
        }

        if (type == TypeSymbol.Integer)
        {
            try
            {
                result = RuntimeValue.FromInteger(checked(GetIntegerUnchecked(left) - GetIntegerUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (type == TypeSymbol.Long)
        {
            try
            {
                result = RuntimeValue.FromLong(checked(GetLongUnchecked(left) - GetLongUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        if (type == TypeSymbol.Double)
        {
            result = TryCreateFiniteDouble(GetDoubleUnchecked(left) - GetDoubleUnchecked(right));
            return result != RuntimeValue.Void;
        }

        if (type == TypeSymbol.Decimal)
        {
            try
            {
                result = RuntimeValue.FromDecimal(checked(GetDecimalUnchecked(left) - GetDecimalUnchecked(right)));
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool TryEvaluateHotModulo(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;
        var type = left.Type;

        if (type != right.Type)
        {
            return false;
        }

        try
        {
            if (type == TypeSymbol.Integer)
            {
                var divisor = GetIntegerUnchecked(right);
                if (divisor == 0)
                {
                    return false;
                }

                result = RuntimeValue.FromInteger(checked(GetIntegerUnchecked(left) % divisor));
                return true;
            }

            if (type == TypeSymbol.Long)
            {
                var divisor = GetLongUnchecked(right);
                if (divisor == 0L)
                {
                    return false;
                }

                result = RuntimeValue.FromLong(checked(GetLongUnchecked(left) % divisor));
                return true;
            }
        }
        catch (OverflowException)
        {
            return false;
        }

        return false;
    }

    private static bool TryEvaluateHotAnd(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;
        var type = left.Type;

        if (type != right.Type)
        {
            return false;
        }

        if (type == TypeSymbol.Boolean)
        {
            result = RuntimeValue.FromBoolean(GetBooleanUnchecked(left) && GetBooleanUnchecked(right));
            return true;
        }

        if (type == TypeSymbol.Integer)
        {
            result = RuntimeValue.FromInteger(GetIntegerUnchecked(left) & GetIntegerUnchecked(right));
            return true;
        }

        if (type == TypeSymbol.Long)
        {
            result = RuntimeValue.FromLong(GetLongUnchecked(left) & GetLongUnchecked(right));
            return true;
        }

        return false;
    }

    private static bool TryEvaluateHotOr(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;
        var type = left.Type;

        if (type != right.Type)
        {
            return false;
        }

        if (type == TypeSymbol.Boolean)
        {
            result = RuntimeValue.FromBoolean(GetBooleanUnchecked(left) || GetBooleanUnchecked(right));
            return true;
        }

        if (type == TypeSymbol.Integer)
        {
            result = RuntimeValue.FromInteger(GetIntegerUnchecked(left) | GetIntegerUnchecked(right));
            return true;
        }

        if (type == TypeSymbol.Long)
        {
            result = RuntimeValue.FromLong(GetLongUnchecked(left) | GetLongUnchecked(right));
            return true;
        }

        return false;
    }

    private static bool TryEvaluateHotXor(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;
        var type = left.Type;

        if (type != right.Type)
        {
            return false;
        }

        if (type == TypeSymbol.Boolean)
        {
            result = RuntimeValue.FromBoolean(GetBooleanUnchecked(left) ^ GetBooleanUnchecked(right));
            return true;
        }

        if (type == TypeSymbol.Integer)
        {
            result = RuntimeValue.FromInteger(GetIntegerUnchecked(left) ^ GetIntegerUnchecked(right));
            return true;
        }

        if (type == TypeSymbol.Long)
        {
            result = RuntimeValue.FromLong(GetLongUnchecked(left) ^ GetLongUnchecked(right));
            return true;
        }

        return false;
    }

    private static bool TryEvaluateHotShiftLeft(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;

        var count = right.Type == TypeSymbol.Integer
            ? GetIntegerUnchecked(right)
            : unchecked((int)GetLongUnchecked(right));

        if (count < 0 || count > 63)
            return false;

        if (left.Type == TypeSymbol.Integer)
        {
            if (right.Type == TypeSymbol.Integer)
            {
                result = RuntimeValue.FromInteger(GetIntegerUnchecked(left) << count);
                return true;
            }

            if (right.Type == TypeSymbol.Long)
            {
                result = RuntimeValue.FromInteger(GetIntegerUnchecked(left) << count);
                return true;
            }
        }

        if (left.Type == TypeSymbol.Long)
        {
            if (right.Type == TypeSymbol.Integer)
            {
                result = RuntimeValue.FromLong(GetLongUnchecked(left) << count);
                return true;
            }

            if (right.Type == TypeSymbol.Long)
            {
                result = RuntimeValue.FromLong(GetLongUnchecked(left) << count);
                return true;
            }
        }

        return false;
    }

    private static bool TryEvaluateHotShiftRight(RuntimeValue left, RuntimeValue right, out RuntimeValue result)
    {
        result = RuntimeValue.Void;

        var count = right.Type == TypeSymbol.Integer
            ? GetIntegerUnchecked(right)
            : unchecked((int)GetLongUnchecked(right));

        if (count < 0 || count > 63)
            return false;

        if (left.Type == TypeSymbol.Integer)
        {
            if (right.Type == TypeSymbol.Integer)
            {
                result = RuntimeValue.FromInteger(GetIntegerUnchecked(left) >> count);
                return true;
            }

            if (right.Type == TypeSymbol.Long)
            {
                result = RuntimeValue.FromInteger(GetIntegerUnchecked(left) >> count);
                return true;
            }
        }

        if (left.Type == TypeSymbol.Long)
        {
            if (right.Type == TypeSymbol.Integer)
            {
                result = RuntimeValue.FromLong(GetLongUnchecked(left) >> count);
                return true;
            }

            if (right.Type == TypeSymbol.Long)
            {
                result = RuntimeValue.FromLong(GetLongUnchecked(left) >> count);
                return true;
            }
        }

        return false;
    }

    private static bool TryCheckPackedFor(BytecodeCallFrame frame, int counter, int limit, int step, out bool done)
    {
        done = false;
        if (!frame.TryReadLocalPacked(counter, out var a) || !frame.TryReadLocalPacked(limit, out var b)
            || !frame.TryReadLocalPacked(step, out var c) || a.Kind != b.Kind || a.Kind != c.Kind)
            return false;
        if (a.Kind == VmValueKind.Decimal)
        {
            done = c.Decimal > 0m ? a.Decimal > b.Decimal : a.Decimal < b.Decimal;
            return true;
        }
        if (a.Kind == VmValueKind.Double)
        {
            done = c.Double > 0d ? a.Double > b.Double : a.Double < b.Double;
            return true;
        }
        return false;
    }

    private static bool TryAdvancePackedFor(BytecodeCallFrame frame, int counter, int step)
    {
        if (!frame.TryReadLocalPacked(counter, out var a) || !frame.TryReadLocalPacked(step, out var b) || a.Kind != b.Kind)
            return false;
        if (a.Kind == VmValueKind.Decimal)
        {
            try { return frame.TryStoreImmediatePacked(counter, VmValue.FromDecimal(a.Decimal + b.Decimal), TypeSymbol.Decimal); }
            catch (OverflowException) { return false; }
        }
        if (a.Kind == VmValueKind.Double)
        {
            var next = a.Double + b.Double;
            return double.IsFinite(next) && frame.TryStoreImmediateDouble(counter, next);
        }
        return false;
    }

    private static bool TryShouldTerminateLocalForLoop(RuntimeValue current, RuntimeValue end, RuntimeValue step, out bool shouldTerminate)
    {
        shouldTerminate = false;
        if (current.Type != end.Type || current.Type != step.Type)
        {
            return false;
        }

        if (current.Type == TypeSymbol.Integer)
        {
            var stepValue = GetIntegerUnchecked(step);
            var currentValue = GetIntegerUnchecked(current);
            var endValue = GetIntegerUnchecked(end);
            shouldTerminate = stepValue > 0
                ? currentValue > endValue
                : currentValue < endValue;
            return true;
        }

        if (current.Type == TypeSymbol.Long)
        {
            var stepValue = GetLongUnchecked(step);
            var currentValue = GetLongUnchecked(current);
            var endValue = GetLongUnchecked(end);
            shouldTerminate = stepValue > 0L
                ? currentValue > endValue
                : currentValue < endValue;
            return true;
        }

        if (current.Type == TypeSymbol.Double)
        {
            var stepValue = GetDoubleUnchecked(step);
            var currentValue = GetDoubleUnchecked(current);
            var endValue = GetDoubleUnchecked(end);
            shouldTerminate = stepValue > 0d
                ? currentValue > endValue
                : currentValue < endValue;
            return true;
        }

        if (current.Type == TypeSymbol.Decimal)
        {
            var stepValue = GetDecimalUnchecked(step);
            var currentValue = GetDecimalUnchecked(current);
            var endValue = GetDecimalUnchecked(end);
            shouldTerminate = stepValue > 0m
                ? currentValue > endValue
                : currentValue < endValue;
            return true;
        }

        return false;
    }

    private static bool TryAdvanceLocalForLoop(RuntimeValue current, RuntimeValue step, out RuntimeValue nextValue)
    {
        nextValue = RuntimeValue.Void;
        if (current.Type != step.Type)
        {
            return false;
        }

        try
        {
            if (current.Type == TypeSymbol.Integer)
            {
                nextValue = RuntimeValue.FromInteger(checked(GetIntegerUnchecked(current) + GetIntegerUnchecked(step)));
                return true;
            }

            if (current.Type == TypeSymbol.Long)
            {
                nextValue = RuntimeValue.FromLong(checked(GetLongUnchecked(current) + GetLongUnchecked(step)));
                return true;
            }

            if (current.Type == TypeSymbol.Double)
            {
                nextValue = TryCreateFiniteDouble(GetDoubleUnchecked(current) + GetDoubleUnchecked(step));
                return nextValue.Type != TypeSymbol.Void;
            }

            if (current.Type == TypeSymbol.Decimal)
            {
                nextValue = RuntimeValue.FromDecimal(checked(GetDecimalUnchecked(current) + GetDecimalUnchecked(step)));
                return true;
            }
        }
        catch (OverflowException)
        {
        }

        nextValue = RuntimeValue.Void;
        return false;
    }

    private static RuntimeValue TryCreateFiniteDouble(double value) =>
        double.IsFinite(value)
            ? RuntimeValue.FromDouble(value)
            : RuntimeValue.Void;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetIntegerUnchecked(RuntimeValue value) => (int)value.Value!;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long GetLongUnchecked(RuntimeValue value) => (long)value.Value!;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double GetDoubleUnchecked(RuntimeValue value) => (double)value.Value!;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static decimal GetDecimalUnchecked(RuntimeValue value) => (decimal)value.Value!;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GetStringUnchecked(RuntimeValue value) => value.AsString();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool GetBooleanUnchecked(RuntimeValue value) => (bool)value.Value!;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static RuntimeImageValue? GetImageUnchecked(RuntimeValue value) => (RuntimeImageValue?)value.Value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static RuntimeSpriteValue? GetSpriteUnchecked(RuntimeValue value) => (RuntimeSpriteValue?)value.Value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static RuntimeTilesetValue? GetTilesetUnchecked(RuntimeValue value) => (RuntimeTilesetValue?)value.Value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static RuntimeTilemapValue? GetTilemapUnchecked(RuntimeValue value) => (RuntimeTilemapValue?)value.Value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetImageWidthFast(RuntimeValue value) => GetImageUnchecked(value)?.Width ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetImageHeightFast(RuntimeValue value) => GetImageUnchecked(value)?.Height ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetSpriteWidthFast(RuntimeValue value) => GetSpriteUnchecked(value)?.FrameWidth ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetSpriteHeightFast(RuntimeValue value) => GetSpriteUnchecked(value)?.FrameHeight ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetSpriteCountFast(RuntimeValue value) => GetSpriteUnchecked(value)?.FrameCount ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetTileCountFast(RuntimeValue value) => GetTilesetUnchecked(value)?.TileCount ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetTileWidthFast(RuntimeValue value) => GetTilesetUnchecked(value)?.TileWidth ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetTileHeightFast(RuntimeValue value) => GetTilesetUnchecked(value)?.TileHeight ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetMapWidthFast(RuntimeValue value) => GetTilemapUnchecked(value)?.Width ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetMapHeightFast(RuntimeValue value) => GetTilemapUnchecked(value)?.Height ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetMapPixelWidthFast(RuntimeValue value) => GetTilemapUnchecked(value)?.PixelWidth ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetMapPixelHeightFast(RuntimeValue value) => GetTilemapUnchecked(value)?.PixelHeight ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetMapTileWidthFast(RuntimeValue value) => GetTilemapUnchecked(value)?.TileWidth ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetMapTileHeightFast(RuntimeValue value) => GetTilemapUnchecked(value)?.TileHeight ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetMapLayerCountFast(RuntimeValue value) => GetTilemapUnchecked(value)?.LayerCount ?? 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetFastWholeNumber(RuntimeValue value, out long result)
    {
        if (value.Type == TypeSymbol.Integer)
        {
            result = GetIntegerUnchecked(value);
            return true;
        }

        if (value.Type == TypeSymbol.Long)
        {
            result = GetLongUnchecked(value);
            return true;
        }

        result = default;
        return false;
    }

    private static bool TryEvaluateFastBooleanBinaryInstruction(
        Opcode opcode,
        bool left,
        bool right,
        out RuntimeValue result)
    {
        result = opcode switch
        {
            Opcode.And => RuntimeValue.FromBoolean(left && right),
            Opcode.Or => RuntimeValue.FromBoolean(left || right),
            Opcode.Xor => RuntimeValue.FromBoolean(left ^ right),
            Opcode.Eqv => RuntimeValue.FromBoolean(left == right),
            Opcode.Imp => RuntimeValue.FromBoolean(!left || right),
            _ => RuntimeValue.Void
        };

        return result != RuntimeValue.Void;
    }

    private static bool TryEvaluateFastIntegerBinaryInstruction(
        Opcode opcode,
        int left,
        int right,
        out RuntimeValue result)
    {
        try
        {
            result = opcode switch
            {
                Opcode.Add => RuntimeValue.FromInteger(checked(left + right)),
                Opcode.Subtract => RuntimeValue.FromInteger(checked(left - right)),
                Opcode.Multiply => RuntimeValue.FromInteger(checked(left * right)),
                Opcode.And => RuntimeValue.FromInteger(left & right),
                Opcode.Or => RuntimeValue.FromInteger(left | right),
                Opcode.Xor => RuntimeValue.FromInteger(left ^ right),
                Opcode.Eqv => RuntimeValue.FromInteger(~(left ^ right)),
                Opcode.Imp => RuntimeValue.FromInteger((~left) | right),
                Opcode.ShiftLeft => right is >= 0 and <= 31 ? RuntimeValue.FromInteger(left << right) : RuntimeValue.Void,
                Opcode.ShiftRight => right is >= 0 and <= 31 ? RuntimeValue.FromInteger(left >> right) : RuntimeValue.Void,
                _ => RuntimeValue.Void
            };
        }
        catch (OverflowException)
        {
            result = RuntimeValue.Void;
            return false;
        }

        return result != RuntimeValue.Void;
    }

    private static bool TryEvaluateFastLongBinaryInstruction(
        Opcode opcode,
        long left,
        long right,
        out RuntimeValue result)
    {
        try
        {
            result = opcode switch
            {
                Opcode.Add => RuntimeValue.FromLong(checked(left + right)),
                Opcode.Subtract => RuntimeValue.FromLong(checked(left - right)),
                Opcode.Multiply => RuntimeValue.FromLong(checked(left * right)),
                Opcode.And => RuntimeValue.FromLong(left & right),
                Opcode.Or => RuntimeValue.FromLong(left | right),
                Opcode.Xor => RuntimeValue.FromLong(left ^ right),
                Opcode.Eqv => RuntimeValue.FromLong(~(left ^ right)),
                Opcode.Imp => RuntimeValue.FromLong((~left) | right),
                Opcode.ShiftLeft => right is >= 0 and <= 63 ? RuntimeValue.FromLong(left << unchecked((int)right)) : RuntimeValue.Void,
                Opcode.ShiftRight => right is >= 0 and <= 63 ? RuntimeValue.FromLong(left >> unchecked((int)right)) : RuntimeValue.Void,
                _ => RuntimeValue.Void
            };
        }
        catch (OverflowException)
        {
            result = RuntimeValue.Void;
            return false;
        }

        return result != RuntimeValue.Void;
    }

    private static bool TryEvaluateFastComparison(
        Opcode opcode,
        RuntimeValue left,
        RuntimeValue right,
        out RuntimeValue result)
    {
        result = RuntimeValue.Void;

        if (!TryEvaluateFastComparisonCondition(opcode, left, right, out var comparisonResult))
        {
            return false;
        }

        result = RuntimeValue.FromBoolean(comparisonResult);
        return true;
    }

    private static bool TryEvaluateFastComparisonCondition(
        Opcode opcode,
        RuntimeValue left,
        RuntimeValue right,
        out bool result)
    {
        result = false;

        if (left.Type != right.Type)
        {
            return false;
        }

        if (opcode is Opcode.CompareEqual or Opcode.CompareNotEqual)
        {
            var equal = ValuesEqual(left, right);
            result = opcode == Opcode.CompareEqual ? equal : !equal;
            return true;
        }

        var comparison = opcode switch
        {
            Opcode.CompareLess
            or Opcode.CompareLessOrEqual
            or Opcode.CompareGreater
            or Opcode.CompareGreaterOrEqual => left.Type switch
            {
                var type when type == TypeSymbol.Integer => GetIntegerUnchecked(left).CompareTo(GetIntegerUnchecked(right)),
                var type when type == TypeSymbol.Long => GetLongUnchecked(left).CompareTo(GetLongUnchecked(right)),
                var type when type == TypeSymbol.Double => GetDoubleUnchecked(left).CompareTo(GetDoubleUnchecked(right)),
                var type when type == TypeSymbol.Decimal => GetDecimalUnchecked(left).CompareTo(GetDecimalUnchecked(right)),
                var type when type == TypeSymbol.String => string.Compare(GetStringUnchecked(left), GetStringUnchecked(right), StringComparison.Ordinal),
                _ => (int?)null
            },
            _ => (int?)null
        };

        if (comparison is null)
        {
            return false;
        }

        result = opcode switch
        {
            Opcode.CompareLess => comparison < 0,
            Opcode.CompareLessOrEqual => comparison <= 0,
            Opcode.CompareGreater => comparison > 0,
            Opcode.CompareGreaterOrEqual => comparison >= 0,
            _ => false
        };
        return true;
    }

}
