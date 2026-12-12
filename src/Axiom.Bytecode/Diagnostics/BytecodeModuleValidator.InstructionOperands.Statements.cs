using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateOpenFileInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 2)
        {
            return;
        }

        if (instruction.OperandCount == 3 && instruction.GetOperand(2) != 1)
        {
            Report("BC4023", "Инструкция OpenFile содержит неизвестный признак явной кодировки.", module, routine.Id, instructionIndex);
        }

        var mode = instruction.GetOperand(0);
        if (mode is < 0 or > 3)
        {
            Report(
                "BC4023",
                $"Инструкция OpenFile в процедуре '{routine.Name}' содержит неизвестный режим открытия файла {mode}.",
                module,
                routine.Id,
                instructionIndex);
        }

        if (mode == 3 && instruction.OperandCount == 3)
        {
            Report("BC4023", "Инструкция OpenFile в режиме BINARY не допускает явную кодировку.", module, routine.Id, instructionIndex);
        }

        ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 1, "имя файловой переменной");
    }

    private void ValidatePrintUsingInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 2)
        {
            return;
        }

        var valueCount = instruction.GetOperand(0);
        if (valueCount < 0)
        {
            Report(
                "BC4037",
                $"Инструкция PrintUsing в процедуре '{routine.Name}' содержит отрицательное количество значений {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
        }

        var separator = instruction.GetOperand(1);
        if (separator is < 0 or > 2)
        {
            Report(
                "BC4038",
                $"Инструкция PrintUsing в процедуре '{routine.Name}' содержит неизвестный разделитель {separator}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidatePrintSeparatorInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 1)
        {
            return;
        }

        var separator = instruction.GetOperand(0);
        if (separator is < 0 or > 1)
        {
            Report(
                "BC4050",
                $"Инструкция PrintSeparator в процедуре '{routine.Name}' содержит неизвестный разделитель {separator}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateRegisterKeyHandlerInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 1)
        {
            return;
        }

        var passKeyTextFlag = instruction.GetOperand(0);
        if (passKeyTextFlag is < 0 or > 1)
        {
            Report(
                "BC4123",
                $"Инструкция RegisterKeyHandler в процедуре '{routine.Name}' содержит неизвестный флаг передачи имени клавиши {passKeyTextFlag}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateRegisterMouseHandlerInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 1)
        {
            return;
        }

        var passEventFlag = instruction.GetOperand(0);
        if (passEventFlag is < 0 or > 1)
        {
            Report(
                "BC4125",
                $"Инструкция RegisterMouseHandler в процедуре '{routine.Name}' содержит неизвестный флаг передачи события мыши {passEventFlag}.",
                module,
                routine.Id,
                instructionIndex);
        }

        if (instruction.OperandCount < 2)
        {
            return;
        }

        ValidateMouseEventKind(module, routine, instructionIndex, instruction, operandIndex: 1);
    }

    private void ValidateSleepInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 1)
        {
            return;
        }

        var durationFlag = instruction.GetOperand(0);
        if (durationFlag is < 0 or > 1)
        {
            Report(
                "BC4127",
                $"Инструкция Sleep в процедуре '{routine.Name}' содержит неизвестный флаг длительности {durationFlag}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidatePaletteInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 1)
        {
            return;
        }

        var valueCount = instruction.GetOperand(0);
        if (valueCount is 0 or 1 or 2)
        {
            return;
        }

        Report(
            "BC4128",
            $"Инструкция Palette в процедуре '{routine.Name}' содержит некорректное число аргументов {valueCount}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private void ValidateMouseEventKind(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        int operandIndex)
    {
        var eventKind = instruction.GetOperand(operandIndex);
        if (eventKind is < 0 or > 3)
        {
            Report(
                "BC4126",
                $"Инструкция {instruction.Opcode} в процедуре '{routine.Name}' содержит неизвестный вид события мыши {eventKind}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateRedimArrayInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 3)
        {
            return;
        }

        var preserveFlag = instruction.GetOperand(0);
        if (preserveFlag is < 0 or > 1)
        {
            Report(
                "BC4051",
                $"Инструкция RedimArray в процедуре '{routine.Name}' содержит неизвестный флаг PRESERVE {preserveFlag}.",
                module,
                routine.Id,
                instructionIndex);
        }

        ValidateStringConstantIndex(module, routine, instructionIndex, instruction, operandIndex: 1, "имя массива");
        ValidatePositiveCountOperand(module, routine, instructionIndex, instruction, operandIndex: 2, code: "BC4109", label: "число измерений");
    }

    private void ValidateBindArrayElementInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 4)
        {
            Report("BC4122", $"Инструкция BindArrayElement в процедуре '{routine.Name}' содержит недостаточно операндов.", module, routine.Id, instructionIndex);
            return;
        }

        var rank = instruction.GetOperand(3);
        if (rank <= 0 || instruction.OperandCount != rank + 4)
        {
            Report("BC4122", $"Инструкция BindArrayElement в процедуре '{routine.Name}' содержит некорректный ранг или число операндов.", module, routine.Id, instructionIndex);
            return;
        }

        ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 0);
        ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 1);
        ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: 2);
        for (var dimension = 0; dimension < rank; dimension++)
        {
            ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex: dimension + 4);
        }

        var targetType = GetRoutineLocalType(routine, instruction.GetOperand(0));
        var sourceType = GetRoutineLocalType(routine, instruction.GetOperand(1));
        var revisionType = GetRoutineLocalType(routine, instruction.GetOperand(2));
        var indicesAreIntegers = Enumerable.Range(0, rank)
            .All(dimension => GetRoutineLocalType(routine, instruction.GetOperand(dimension + 4)) == TypeSymbol.Integer);

        if (sourceType is not ArrayTypeSymbol arrayType
            || arrayType.Rank != rank
            || arrayType.ElementType != targetType
            || revisionType != TypeSymbol.Long
            || !indicesAreIntegers)
        {
            Report("BC4122", $"Инструкция BindArrayElement в процедуре '{routine.Name}' несовместима с типами её слотов.", module, routine.Id, instructionIndex);
        }
    }

    private void ValidateElementInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        ValidatePositiveCountOperand(module, routine, instructionIndex, instruction, operandIndex: 1, code: "BC4110", label: "число индексов");

        if (instruction.Opcode == Opcode.LoadElement && instruction.OperandCount >= 3)
        {
            var indexCount = instruction.GetOperand(1);
            var rangeMask = instruction.GetOperand(2);

            if (rangeMask < 0 || (indexCount < 31 && (rangeMask >> indexCount) != 0))
            {
                Report(
                    "BC4111",
                    $"Инструкция LoadElement в процедуре '{routine.Name}' содержит некорректную маску диапазонов {rangeMask} для {indexCount} индексов.",
                    module,
                    routine.Id,
                    instructionIndex);
            }
        }
    }

    private static bool IsRangeDimension(int rangeMask, int dimension)
    {
        return (rangeMask & (1 << dimension)) != 0;
    }

    private void ValidatePositiveCountOperand(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        int operandIndex,
        string code,
        string label)
    {
        if (instruction.OperandCount <= operandIndex)
        {
            return;
        }

        var value = instruction.GetOperand(operandIndex);
        if (value > 0)
        {
            return;
        }

        Report(
            code,
            $"Инструкция {instruction.Opcode} в процедуре '{routine.Name}' содержит некорректное {label} {value}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private void ValidateInputInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot)
    {
        if (instruction.OperandCount < 2)
        {
            Report(
                "BC4039",
                $"Инструкция Input в процедуре '{routine.Name}' ожидает минимум 2 операнда, но получила {instruction.OperandCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        var valueCount = instruction.GetOperand(0);
        if (valueCount < 0)
        {
            Report(
                "BC4087",
                $"Инструкция Input в процедуре '{routine.Name}' содержит отрицательное количество значений {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        var expectedOperandCount = 2L + (long)valueCount * 2L;
        if (expectedOperandCount > int.MaxValue)
        {
            Report(
                "BC4052",
                $"Инструкция Input в процедуре '{routine.Name}' содержит слишком большое количество значений {valueCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (instruction.OperandCount != expectedOperandCount)
        {
            Report(
                "BC4040",
                $"Инструкция Input в процедуре '{routine.Name}' для {valueCount} значений ожидает {expectedOperandCount} операнда, но получила {instruction.OperandCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        ValidateInputPromptOperand(module, routine, instructionIndex, instruction);

        for (var targetIndex = 0; targetIndex < valueCount; targetIndex++)
        {
            var operandOffset = 2 + targetIndex * 2;
            ValidateInputTarget(module, routine, instructionIndex, instruction, operandOffset, globalsBySlot);
        }
    }

    private void ValidateInputPromptOperand(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        var promptOperand = instruction.GetOperand(1);
        if (promptOperand == 0)
        {
            return;
        }

        var constantIndex = promptOperand - 1;
        if (!TryGetConstant(module, routine, instructionIndex, instruction.Opcode, constantIndex, out var constant))
        {
            return;
        }

        if (constant!.Kind != BytecodeConstantKind.String)
        {
            Report(
                "BC4048",
                $"Инструкция Input в процедуре '{routine.Name}' ожидает строковую константу подсказки, но получила '{constant.Kind}'.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateInputTarget(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        int operandOffset,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot)
    {
        var targetKind = instruction.GetOperand(operandOffset);
        var slot = instruction.GetOperand(operandOffset + 1);

        switch (targetKind)
        {
            case 0:
                if (slot < 0)
                {
                    Report(
                        "BC4083",
                        $"Инструкция Input в процедуре '{routine.Name}' ссылается на отрицательный глобальный слот {slot}.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
                }

                if (!globalsBySlot.TryGetValue(slot, out var global))
                {
                    Report(
                        "BC4042",
                        $"Инструкция Input в процедуре '{routine.Name}' ссылается на несуществующий глобальный слот {slot}.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
                }

                ValidateInputTargetType(module, routine, instructionIndex, global.Name, global.Type);
                break;

            case 1:
                if (slot < 0)
                {
                    Report(
                        "BC4084",
                        $"Инструкция Input в процедуре '{routine.Name}' ссылается на отрицательный локальный слот {slot}.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
                }

                if (slot >= routine.LocalSlotCount)
                {
                    Report(
                        "BC4043",
                        $"Инструкция Input в процедуре '{routine.Name}' ссылается на несуществующий локальный слот {slot}.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
                }

                ValidateInputTargetType(module, routine, instructionIndex, routine.LocalVariables[slot].Name, routine.LocalVariables[slot].Type);
                break;

            case 2:
                if (slot < 0)
                {
                    Report(
                        "BC4085",
                        $"Инструкция Input в процедуре '{routine.Name}' ссылается на отрицательный слот аргумента {slot}.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
                }

                if (slot >= routine.ParameterCount)
                {
                    Report(
                        "BC4044",
                        $"Инструкция Input в процедуре '{routine.Name}' ссылается на несуществующий слот аргумента {slot}.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
                }

                ValidateInputTargetType(module, routine, instructionIndex, routine.ParameterVariables[slot].Name, routine.ParameterVariables[slot].Type);
                break;

            case 3:
                if (slot < 0)
                {
                    Report(
                        "BC4086",
                        $"Инструкция Input в процедуре '{routine.Name}' ссылается на отрицательный захваченный слот {slot}.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
                }

                if (slot >= routine.CapturedVariables.Count)
                {
                    Report(
                        "BC4045",
                        $"Инструкция Input в процедуре '{routine.Name}' ссылается на несуществующий захваченный слот {slot}.",
                        module,
                        routine.Id,
                        instructionIndex);
                    break;
                }

                ValidateInputTargetType(module, routine, instructionIndex, routine.CapturedVariables[slot].Name, routine.CapturedVariables[slot].Type);
                break;

            default:
                Report(
                    "BC4046",
                    $"Инструкция Input в процедуре '{routine.Name}' содержит неизвестный вид цели {targetKind}.",
                    module,
                    routine.Id,
                    instructionIndex);
                break;
        }
    }

    private void ValidateInputTargetType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        string targetName,
        TypeSymbol targetType)
    {
        if (IsSupportedInputTargetType(targetType))
        {
            return;
        }

        Report(
            "BC4110",
            $"Инструкция Input в процедуре '{routine.Name}' ссылается на цель '{targetName}' неподдерживаемого типа {targetType.Name}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private static bool IsSupportedInputTargetType(TypeSymbol type)
    {
        return type == TypeSymbol.Integer
            || type == TypeSymbol.Long
            || type == TypeSymbol.Double
            || type == TypeSymbol.Decimal
            || type == TypeSymbol.String
            || type == TypeSymbol.Boolean
            || type == TypeSymbol.Date
            || type == TypeSymbol.Time
            || type == TypeSymbol.DateTime
            || type == TypeSymbol.UtcDateTime;
    }
}
