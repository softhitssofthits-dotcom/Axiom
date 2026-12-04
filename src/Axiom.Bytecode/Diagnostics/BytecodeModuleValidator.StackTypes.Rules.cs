using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateExpectedStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? actualType,
        TypeSymbol expectedType,
        string role)
    {
        if (actualType is null || actualType == expectedType)
        {
            return;
        }

        Report(
            "BC4111",
            $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает {role} типа {expectedType.Name}, но получила {actualType.Name}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private void ValidateExpectedIntegralStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? actualType,
        string role)
    {
        if (actualType is null || actualType == TypeSymbol.Integer || actualType == TypeSymbol.Long)
        {
            return;
        }

        Report(
            "BC4111",
            $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает {role} типа INTEGER или LONG, но получила {actualType.Name}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private ArrayTypeSymbol? ValidateArrayStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? actualType,
        string role)
    {
        if (actualType is null)
        {
            return null;
        }

        if (actualType is ArrayTypeSymbol arrayType)
        {
            return arrayType;
        }

        Report(
            "BC4112",
            $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает {role}, но получила {actualType.Name}.",
            module,
            routine.Id,
            instructionIndex);
        return null;
    }

    private void ValidateNumericStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? actualType,
        string role)
    {
        if (actualType is null || IsNumericType(actualType))
        {
            return;
        }

        Report(
            "BC4113",
            $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает числовое значение для роли '{role}', но получила {actualType.Name}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private void ValidateRankTwoNumericArrayStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? actualType,
        string role)
    {
        var arrayType = ValidateArrayStackType(module, routine, instructionIndex, opcode, actualType, role);
        if (arrayType is null)
        {
            return;
        }

        if (arrayType.Rank != 2)
        {
            Report(
                "BC4130",
                $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает двумерный массив для роли '{role}', но получила массив ранга {arrayType.Rank}.",
                module,
                routine.Id,
                instructionIndex);
        }

        if (!IsNumericType(arrayType.ElementType))
        {
            Report(
                "BC4131",
                $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает числовой массив для роли '{role}', но получила элементы типа {arrayType.ElementType.Name}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidatePaintFillStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? actualType)
    {
        if (actualType is null
            || actualType == TypeSymbol.String
            || IsNumericType(actualType))
        {
            return;
        }

        Report(
            "BC4130",
            $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает для аргумента 'краска' числовой или строковый тип, но получила {actualType.Name}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private TypeSymbol? ValidateRecordFieldStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        TypeSymbol? actualType)
    {
        if (actualType is null)
        {
            return null;
        }

        var fieldName = TryGetStringConstantValue(module, instruction.GetOperand(0));
        if (actualType == TypeSymbol.RuntimeError)
        {
            if (fieldName is not null
                && TypeSymbol.RuntimeError.TryGetField(fieldName, out var errorField)
                && errorField is not null)
            {
                return errorField.Type;
            }

            Report(
                "BC4115",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на отсутствующее поле '{fieldName ?? "<field>"}' типа ERROR.",
                module,
                routine.Id,
                instructionIndex);
            return null;
        }

        if (actualType is not UserDefinedTypeSymbol recordType)
        {
            Report(
                "BC4114",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ожидает значение TYPE для доступа к полю '{fieldName ?? "<field>"}', но получила {actualType.Name}.",
                module,
                routine.Id,
                instructionIndex);
            return null;
        }

        if (fieldName is null || !recordType.TryGetField(fieldName, out var field) || field is null
            || (instruction.Opcode is Opcode.LoadFieldOrdinal or Opcode.StoreFieldOrdinal
                && field.Ordinal != instruction.GetOperand(1)))
        {
            Report(
                "BC4115",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на отсутствующее поле '{fieldName ?? "<field>"}' типа {recordType.Name}.",
                module,
                routine.Id,
                instructionIndex);
            return null;
        }

        return field.Type;
    }

    private void ValidateAssignableStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? actualType,
        TypeSymbol expectedType,
        string role)
    {
        if (actualType is null || actualType == expectedType)
        {
            return;
        }

        Report(
            "BC4116",
            $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает {role} типа {expectedType.Name}, но получила {actualType.Name}.",
            module,
            routine.Id,
                instructionIndex);
    }

    private void ValidateUnaryOperationStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? operandType)
    {
        if (operandType is null || IsUnaryOperationCompatible(opcode, operandType))
        {
            return;
        }

        if (opcode == Opcode.Negate)
        {
            ValidateNumericStackType(module, routine, instructionIndex, opcode, operandType, "операнд унарного '-'");
            return;
        }

        ReportIncompatibleOperationStackType(module, routine, instructionIndex, opcode, operandType, "операнд NOT");
    }

    private void ValidateBinaryOperationStackTypes(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol? leftType,
        TypeSymbol? rightType)
    {
        if (leftType is null || rightType is null || IsBinaryOperationCompatible(opcode, leftType, rightType))
        {
            return;
        }

        Report(
            "BC4116",
            $"Инструкция '{opcode}' в процедуре '{routine.Name}' получила несовместимые типы операндов {leftType.Name} и {rightType.Name}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private void ValidateConversionStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        TypeSymbol? sourceType,
        TypeSymbol targetType)
    {
        if (sourceType is null || IsConversionCompatible(sourceType, targetType))
        {
            return;
        }

        Report(
            "BC4116",
            $"Инструкция Convert в процедуре '{routine.Name}' не поддерживает преобразование {sourceType.Name} -> {targetType.Name}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private void ReportIncompatibleOperationStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        TypeSymbol actualType,
        string role)
    {
        Report(
            "BC4116",
            $"Инструкция '{opcode}' в процедуре '{routine.Name}' получила несовместимый тип {actualType.Name} для роли '{role}'.",
            module,
            routine.Id,
            instructionIndex);
    }

    private static bool IsUnaryOperationCompatible(Opcode opcode, TypeSymbol operandType)
    {
        return opcode switch
        {
            Opcode.Negate => IsNumericType(operandType),
            Opcode.Not => operandType == TypeSymbol.Boolean
                || operandType == TypeSymbol.Integer
                || operandType == TypeSymbol.Long,
            _ => true
        };
    }

    private static TypeSymbol? GetUnaryOperationResultType(Opcode opcode, TypeSymbol? operandType)
    {
        return operandType is not null && IsUnaryOperationCompatible(opcode, operandType)
            ? operandType
            : null;
    }

    private static bool IsBinaryOperationCompatible(Opcode opcode, TypeSymbol leftType, TypeSymbol rightType)
    {
        return opcode switch
        {
            Opcode.Add => (leftType == TypeSymbol.String && rightType == TypeSymbol.String)
                || IsArithmeticOperationCompatible(leftType, rightType),
            Opcode.Subtract or Opcode.Multiply => IsArithmeticOperationCompatible(leftType, rightType),
            Opcode.Power => leftType == TypeSymbol.Double && rightType == TypeSymbol.Double,
            Opcode.Divide => IsDivisionOperationCompatible(leftType, rightType),
            Opcode.IntegralDivide => IsIntegralOperationCompatible(leftType, rightType),
            Opcode.Modulo => leftType == rightType && (leftType == TypeSymbol.Integer || leftType == TypeSymbol.Long),
            Opcode.And or Opcode.Or or Opcode.Xor or Opcode.Eqv or Opcode.Imp => leftType == rightType
                && (leftType == TypeSymbol.Boolean || leftType == TypeSymbol.Integer || leftType == TypeSymbol.Long),
            Opcode.ShiftLeft or Opcode.ShiftRight => IsShiftOperationCompatible(leftType, rightType),
            Opcode.CompareEqual or Opcode.CompareNotEqual => IsEqualityOperationCompatible(leftType, rightType),
            Opcode.CompareLess or Opcode.CompareLessOrEqual or Opcode.CompareGreater or Opcode.CompareGreaterOrEqual =>
                IsComparisonOperationCompatible(leftType, rightType),
            _ => true
        };
    }

    private static TypeSymbol? GetBinaryOperationResultType(Opcode opcode, TypeSymbol? leftType, TypeSymbol? rightType)
    {
        if (opcode is Opcode.CompareEqual
            or Opcode.CompareNotEqual
            or Opcode.CompareLess
            or Opcode.CompareLessOrEqual
            or Opcode.CompareGreater
            or Opcode.CompareGreaterOrEqual)
        {
            return TypeSymbol.Boolean;
        }

        if (leftType is null || rightType is null || !IsBinaryOperationCompatible(opcode, leftType, rightType))
        {
            return null;
        }

        if (opcode == Opcode.Divide)
        {
            return leftType == TypeSymbol.Decimal ? TypeSymbol.Decimal : TypeSymbol.Double;
        }

        if (opcode == Opcode.Power)
        {
            return TypeSymbol.Double;
        }

        return leftType;
    }

    private static Opcode MapBranchComparisonOpcode(Opcode opcode)
    {
        return opcode switch
        {
            Opcode.JumpIfEqual => Opcode.CompareEqual,
            Opcode.JumpIfNotEqual => Opcode.CompareNotEqual,
            Opcode.JumpIfLess => Opcode.CompareLess,
            Opcode.JumpIfLessOrEqual => Opcode.CompareLessOrEqual,
            Opcode.JumpIfGreater => Opcode.CompareGreater,
            Opcode.JumpIfGreaterOrEqual => Opcode.CompareGreaterOrEqual,
            _ => throw new InvalidOperationException($"Opcode '{opcode}' is not a comparison branch.")
        };
    }

    private static bool IsArithmeticOperationCompatible(TypeSymbol leftType, TypeSymbol rightType)
    {
        if (leftType == TypeSymbol.Integer || leftType == TypeSymbol.Long)
        {
            return rightType == leftType;
        }

        if (leftType == TypeSymbol.Double)
        {
            return rightType == TypeSymbol.Integer || rightType == TypeSymbol.Long || rightType == TypeSymbol.Double;
        }

        return leftType == TypeSymbol.Decimal
            && (rightType == TypeSymbol.Integer || rightType == TypeSymbol.Long || rightType == TypeSymbol.Decimal);
    }

    private static bool IsDivisionOperationCompatible(TypeSymbol leftType, TypeSymbol rightType)
    {
        if (leftType == TypeSymbol.Integer || leftType == TypeSymbol.Long || leftType == TypeSymbol.Double)
        {
            return rightType == TypeSymbol.Integer || rightType == TypeSymbol.Long || rightType == TypeSymbol.Double;
        }

        return leftType == TypeSymbol.Decimal
            && (rightType == TypeSymbol.Integer || rightType == TypeSymbol.Long || rightType == TypeSymbol.Decimal);
    }

    private static bool IsIntegralOperationCompatible(TypeSymbol leftType, TypeSymbol rightType)
    {
        return leftType == rightType && (leftType == TypeSymbol.Integer || leftType == TypeSymbol.Long);
    }

    private static bool IsShiftOperationCompatible(TypeSymbol leftType, TypeSymbol rightType)
    {
        return (leftType == TypeSymbol.Integer || leftType == TypeSymbol.Long)
            && (rightType == TypeSymbol.Integer || rightType == TypeSymbol.Long);
    }

    private static bool IsEqualityOperationCompatible(TypeSymbol leftType, TypeSymbol rightType)
    {
        if (leftType == rightType
            && leftType is UserDefinedTypeSymbol userDefinedType
            && SupportsStructuralEquality(userDefinedType))
        {
            return true;
        }

        if (leftType == TypeSymbol.String || leftType == TypeSymbol.Boolean)
        {
            return rightType == leftType;
        }

        return IsComparisonOperationCompatible(leftType, rightType);
    }

    private static bool IsComparisonOperationCompatible(TypeSymbol leftType, TypeSymbol rightType)
    {
        if (leftType == TypeSymbol.Integer || leftType == TypeSymbol.Long || leftType == TypeSymbol.String
            || leftType == TypeSymbol.Date || leftType == TypeSymbol.Time
            || leftType == TypeSymbol.DateTime || leftType == TypeSymbol.UtcDateTime)
        {
            return rightType == leftType;
        }

        if (leftType == TypeSymbol.Double)
        {
            return rightType == TypeSymbol.Integer || rightType == TypeSymbol.Long || rightType == TypeSymbol.Double;
        }

        return leftType == TypeSymbol.Decimal
            && (rightType == TypeSymbol.Integer || rightType == TypeSymbol.Long || rightType == TypeSymbol.Decimal);
    }

    private static bool SupportsStructuralEquality(TypeSymbol type)
    {
        return StructuralEqualitySupport.IsSupported(type);
    }

    private static bool IsConversionCompatible(TypeSymbol sourceType, TypeSymbol targetType)
    {
        if (targetType == TypeSymbol.Integer)
        {
            return sourceType == TypeSymbol.Integer;
        }

        if (targetType == TypeSymbol.Long)
        {
            return sourceType == TypeSymbol.Integer || sourceType == TypeSymbol.Long;
        }

        if (targetType == TypeSymbol.Double)
        {
            return sourceType == TypeSymbol.Integer
                || sourceType == TypeSymbol.Long
                || sourceType == TypeSymbol.Double
                || sourceType == TypeSymbol.Decimal;
        }

        if (targetType == TypeSymbol.String)
        {
            return sourceType == TypeSymbol.Date
                || sourceType == TypeSymbol.Time
                || sourceType == TypeSymbol.DateTime
                || sourceType == TypeSymbol.UtcDateTime;
        }

        // Потеря календарной даты или времени суток не является допустимым
        // преобразованием Convert: для неё существует явное извлечение части.
        if (targetType == TypeSymbol.Date)
        {
            return sourceType == TypeSymbol.String;
        }

        if (targetType == TypeSymbol.Time)
        {
            return sourceType == TypeSymbol.String;
        }

        if (targetType == TypeSymbol.DateTime)
        {
            return sourceType == TypeSymbol.Date
                || sourceType == TypeSymbol.Time
                || sourceType == TypeSymbol.String;
        }

        if (targetType == TypeSymbol.UtcDateTime)
        {
            return sourceType == TypeSymbol.String;
        }

        return targetType == TypeSymbol.Decimal
            && (sourceType == TypeSymbol.Integer || sourceType == TypeSymbol.Long || sourceType == TypeSymbol.Decimal);
    }

    private void ValidateReturnStackType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        IReadOnlyList<TypeSymbol?> stack)
    {
        if (routine.ResultType == TypeSymbol.Void || stack.Count == 0)
        {
            return;
        }

        ValidateAssignableStackType(
            module,
            routine,
            instructionIndex,
            Opcode.Return,
            stack[^1],
            routine.ResultType,
            "возвращаемое значение");
    }

    private static bool IsNumericType(TypeSymbol type)
    {
        return type == TypeSymbol.Integer
            || type == TypeSymbol.Long
            || type == TypeSymbol.Double
            || type == TypeSymbol.Decimal;
    }
}
