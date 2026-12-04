using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ApplyJumpIfForDoneLocalStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var currentType = GetRoutineLocalType(routine, instruction.GetOperand(0));
        var endType = GetRoutineLocalType(routine, instruction.GetOperand(1));
        var stepType = GetRoutineLocalType(routine, instruction.GetOperand(2));
        ValidateBinaryOperationStackTypes(module, routine, instructionIndex, Opcode.CompareGreater, currentType, endType);
        ValidateNumericStackType(module, routine, instructionIndex, instruction.Opcode, stepType, "шаг локального цикла FOR");

        if (currentType is not null && stepType is not null && currentType != stepType)
        {
            Report(
                "BC3069",
                $"Инструкция '{instruction.Opcode}' ожидает одинаковые типы счётчика и шага, но получила {currentType.Name} и {stepType.Name}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ApplyStoreGlobalStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot)
    {
        var valueType = PopStackType(workingStack);
        if (globalsBySlot.TryGetValue(instruction.GetOperand(0), out var targetGlobal))
        {
            ValidateAssignableStackType(module, routine, instructionIndex, instruction.Opcode, valueType, targetGlobal.Type, "значение глобального слота");
        }
    }

    private void ApplyStoreLocalStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueType = PopStackType(workingStack);
        if (GetRoutineLocalType(routine, instruction.GetOperand(0)) is { } expectedType)
        {
            ValidateAssignableStackType(module, routine, instructionIndex, instruction.Opcode, valueType, expectedType, "значение локального слота");
        }
    }

    private void ApplyStoreArgumentStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueType = PopStackType(workingStack);
        if (GetRoutineParameterType(routine, instruction.GetOperand(0)) is { } expectedType)
        {
            ValidateAssignableStackType(module, routine, instructionIndex, instruction.Opcode, valueType, expectedType, "значение параметрического слота");
        }
    }

    private void ApplyStoreCaptureStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueType = PopStackType(workingStack);
        if (GetRoutineCaptureType(routine, instruction.GetOperand(0)) is { } expectedType)
        {
            ValidateAssignableStackType(module, routine, instructionIndex, instruction.Opcode, valueType, expectedType, "значение захваченного слота");
        }
    }

    private void ApplySnapshotValueStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueType = PopStackType(workingStack);
        workingStack.Add(valueType);
    }

    private void ApplySleepStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        if (instruction.GetOperand(0) == 1)
        {
            var durationType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, durationType, TypeSymbol.Long, "длительность SLEEP");
        }
    }

    private void ApplyReseedRandomStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        if (instruction.GetOperand(0) == 1)
        {
            var seedType = PopStackType(workingStack);
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, seedType, TypeSymbol.Long, "seed оператора RANDOMIZE");
        }
    }

    private void ApplyUnaryOperationStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var operandType = PopStackType(workingStack);
        ValidateUnaryOperationStackType(module, routine, instructionIndex, instruction.Opcode, operandType);
        workingStack.Add(GetUnaryOperationResultType(instruction.Opcode, operandType));
    }

    private void ApplyConvertStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueType = PopStackType(workingStack);
        var targetType = GetScalarType(instruction.GetOperand(0));
        if (targetType is not null)
        {
            ValidateConversionStackType(module, routine, instructionIndex, valueType, targetType);
        }

        workingStack.Add(targetType);
    }

    private void ApplyAddLongIntegerStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var rightType = PopStackType(workingStack);
        var leftType = PopStackType(workingStack);
        if (leftType is not null && rightType is not null
            && (leftType != TypeSymbol.Long || rightType != TypeSymbol.Integer))
        {
            Report(
                "BC3068",
                $"Инструкция '{instruction.Opcode}' ожидает на стеке пару Long + Integer, но получила {leftType.Name} + {rightType.Name}.",
                module,
                routine.Id,
                instructionIndex);
        }

        workingStack.Add(TypeSymbol.Long);
    }

    private void ApplyValidateForStepStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var stepType = PopStackType(workingStack);
        ValidateNumericStackType(module, routine, instructionIndex, instruction.Opcode, stepType, "шаг цикла FOR");
    }

    private void ApplyAdvanceForLoopLocalStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var currentType = GetRoutineLocalType(routine, instruction.GetOperand(0));
        var stepType = GetRoutineLocalType(routine, instruction.GetOperand(1));
        ValidateBinaryOperationStackTypes(module, routine, instructionIndex, Opcode.Add, currentType, stepType);

        if (currentType is not null && stepType is not null && currentType != stepType)
        {
            Report(
                "BC3070",
                $"Инструкция '{instruction.Opcode}' ожидает одинаковые типы счётчика и шага, но получила {currentType.Name} и {stepType.Name}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ApplyConcatStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        // Интерполяция использует Concat для любых отображаемых значений.
        _ = PopStackType(workingStack);
        _ = PopStackType(workingStack);
        workingStack.Add(TypeSymbol.String);
    }

    private void ApplyBinaryOperationStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var rightType = PopStackType(workingStack);
        var leftType = PopStackType(workingStack);
        ValidateBinaryOperationStackTypes(module, routine, instructionIndex, instruction.Opcode, leftType, rightType);
        workingStack.Add(GetBinaryOperationResultType(instruction.Opcode, leftType, rightType));
    }

    private void ApplyCloseFileStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var fileType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, fileType, TypeSymbol.File, "открытый FILE");
        workingStack.Add(TypeSymbol.File);
    }

    private void ApplyFormatInterpolatedPartStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var formatType = PopStackType(workingStack);
        var alignmentType = PopStackType(workingStack);
        _ = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, formatType, TypeSymbol.String, "строку формата");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, alignmentType, TypeSymbol.Integer, "выравнивание");
        workingStack.Add(TypeSymbol.String);
    }

    private void ApplyOpenFileStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var fileType = PopStackType(workingStack);
        if (instruction.OperandCount == 3)
        {
            ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, PopStackType(workingStack), TypeSymbol.String, "кодировка файла");
        }
        var pathType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, pathType, TypeSymbol.String, "путь файла");
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, fileType, TypeSymbol.File, "файловую переменную");
        workingStack.Add(TypeSymbol.File);
    }

    private void ApplyRegisterKeyHandlerStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var handlerType = PopStackType(workingStack);
        var keyType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, keyType, TypeSymbol.String, "имя клавиши");
        if (handlerType is FunctionTypeSymbol functionType)
        {
            var passKeyText = instruction.OperandCount > 0 && instruction.GetOperand(0) != 0;
            var expectedParameterCount = passKeyText ? 1 : 0;
            var hasExpectedParameters = passKeyText
                ? functionType.ParameterTypes.Count == 1 && functionType.ParameterTypes[0] == TypeSymbol.String
                : functionType.ParameterTypes.Count == 0;

            if (functionType.ReturnType != TypeSymbol.Void || !hasExpectedParameters)
            {
                Report(
                    "BC4122",
                    $"Инструкция '{instruction.Opcode}' ожидает обработчик-процедуру с количеством параметров {expectedParameterCount}, но получила несовместимую сигнатуру.",
                    module,
                    routine.Id,
                    instructionIndex);
            }
        }
        else if (handlerType is not null)
        {
            ReportIncompatibleOperationStackType(module, routine, instructionIndex, instruction.Opcode, handlerType, "обработчик клавиши");
        }
    }

    private void ApplyKeyHandlerControlStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var keyType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, keyType, TypeSymbol.String, "имя клавиши");
    }

    private void ApplyRegisterMouseHandlerStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var handlerType = PopStackType(workingStack);
        var buttonType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, buttonType, TypeSymbol.Integer, "номер кнопки мыши");
        if (handlerType is FunctionTypeSymbol functionType)
        {
            var passEvent = instruction.OperandCount > 0 && instruction.GetOperand(0) != 0;
            var expectedParameterCount = passEvent ? 3 : 0;
            var hasExpectedParameters = passEvent
                ? functionType.ParameterTypes.Count == 3
                  && functionType.ParameterTypes[0] == TypeSymbol.Integer
                  && functionType.ParameterTypes[1] == TypeSymbol.Long
                  && functionType.ParameterTypes[2] == TypeSymbol.Long
                : functionType.ParameterTypes.Count == 0;

            if (functionType.ReturnType != TypeSymbol.Void || !hasExpectedParameters)
            {
                Report(
                    "BC4124",
                    $"Инструкция '{instruction.Opcode}' ожидает обработчик-процедуру с количеством параметров {expectedParameterCount}, но получила несовместимую сигнатуру.",
                    module,
                    routine.Id,
                    instructionIndex);
            }
        }
        else if (handlerType is not null)
        {
            ReportIncompatibleOperationStackType(module, routine, instructionIndex, instruction.Opcode, handlerType, "обработчик мыши");
        }
    }

    private void ApplyMouseHandlerControlStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var buttonType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, buttonType, TypeSymbol.Integer, "номер кнопки мыши");
    }

    private void ApplyGetArrayStructuralVersionStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var arrayType = PopStackType(workingStack);
        if (arrayType is not null and not ArrayTypeSymbol)
        {
            ReportIncompatibleOperationStackType(
                module,
                routine,
                instructionIndex,
                instruction.Opcode,
                arrayType,
                "источник FOR EACH");
        }

        workingStack.Add(TypeSymbol.Long);
    }

    private void ApplyPrintUsingStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var valueCount = instruction.GetOperand(0);
        for (var index = 0; index < valueCount; index++)
        {
            _ = PopStackType(workingStack);
        }

        var formatType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, formatType, TypeSymbol.String, "строку формата");
    }

    private void ApplyConditionalJumpStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var conditionType = PopStackType(workingStack);
        ValidateExpectedStackType(module, routine, instructionIndex, instruction.Opcode, conditionType, TypeSymbol.Boolean, "логическое условие");
    }

    private void ApplyEqualityBranchStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var rightType = PopStackType(workingStack);
        var leftType = PopStackType(workingStack);
        ValidateBinaryOperationStackTypes(module, routine, instructionIndex, MapBranchComparisonOpcode(instruction.Opcode), leftType, rightType);
    }

    private void ApplyRelationalBranchStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var rightType = PopStackType(workingStack);
        var leftType = PopStackType(workingStack);
        ValidateBinaryOperationStackTypes(module, routine, instructionIndex, MapBranchComparisonOpcode(instruction.Opcode), leftType, rightType);
    }
}
