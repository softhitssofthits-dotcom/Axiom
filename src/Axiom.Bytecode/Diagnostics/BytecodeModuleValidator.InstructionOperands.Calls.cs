using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateRoutineCall(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        IReadOnlyDictionary<int, BytecodeRoutine> routinesById)
    {
        var isByRefCall = instruction.Opcode == Opcode.CallByRef;
        if (isByRefCall && instruction.OperandCount < 4)
        {
            Report("BC4119", $"Инструкция CallByRef в процедуре '{routine.Name}' ожидает минимум 4 операнда, но получила {instruction.OperandCount}.", module, routine.Id, instructionIndex);
            return;
        }

        if (instruction.OperandCount < 2)
        {
            return;
        }

        var targetRoutineId = instruction.GetOperand(0);
        var argumentCount = instruction.GetOperand(1);
        var byValArgumentCount = isByRefCall ? instruction.GetOperand(2) : argumentCount;
        var byRefCount = isByRefCall ? instruction.GetOperand(3) : 0;

        if (targetRoutineId < 0)
        {
            Report("BC4104", $"Инструкция {instruction.Opcode} в процедуре '{routine.Name}' ссылается на отрицательный routine-id {targetRoutineId}.", module, routine.Id, instructionIndex);
            return;
        }

        if (argumentCount < 0)
        {
            Report("BC4105", $"Инструкция {instruction.Opcode} в процедуре '{routine.Name}' содержит отрицательное число аргументов {argumentCount}.", module, routine.Id, instructionIndex);
            return;
        }

        if (!routinesById.TryGetValue(targetRoutineId, out var targetRoutine))
        {
            Report("BC4018", $"Инструкция {instruction.Opcode} в процедуре '{routine.Name}' ссылается на неизвестную процедуру {targetRoutineId}.", module, routine.Id, instructionIndex);
            return;
        }

        if (argumentCount != targetRoutine.ParameterCount)
        {
            Report("BC4019", $"Инструкция {instruction.Opcode} в процедуре '{routine.Name}' передаёт {argumentCount} аргумент(а/ов) в '{targetRoutine.Name}', но сигнатура требует {targetRoutine.ParameterCount}.", module, routine.Id, instructionIndex);
        }

        if (isByRefCall)
        {
            var operandIndex = 4;
            for (var index = 0; index < byRefCount; index++)
            {
                if (!TryReadByRefArgumentLayout(instruction, ref operandIndex, argumentCount, out var error))
                {
                    Report("BC4119", $"Инструкция CallByRef в процедуре '{routine.Name}' имеет некорректную раскладку BYREF-аргумента {index + 1}: {error}", module, routine.Id, instructionIndex);
                    return;
                }
            }

            if (operandIndex != instruction.OperandCount)
            {
                Report("BC4119", $"Инструкция CallByRef в процедуре '{routine.Name}' содержит {instruction.OperandCount} операнд(а/ов), но по раскладке используется {operandIndex}.", module, routine.Id, instructionIndex);
                return;
            }

            if (byValArgumentCount < 0 || byValArgumentCount + byRefCount != argumentCount)
            {
                Report("BC4121", $"Инструкция CallByRef в процедуре '{routine.Name}' содержит несовместимую раскладку BYVAL/BYREF для арности {argumentCount}.", module, routine.Id, instructionIndex);
            }
        }

        ValidateTargetCapturesVisible(module, routine, instructionIndex, instruction.Opcode, targetRoutine);
    }

    private static bool TryReadByRefArgumentLayout(
        BytecodeInstruction instruction,
        ref int operandIndex,
        int argumentCount,
        out string error)
    {
        if (operandIndex + 2 > instruction.OperandCount)
        {
            error = "не хватает операндов для индекса и вида источника.";
            return false;
        }

        var argumentIndex = instruction.GetOperand(operandIndex++);
        var sourceKind = instruction.GetOperand(operandIndex++);

        if (argumentIndex < 0 || argumentIndex >= argumentCount)
        {
            error = $"индекс аргумента {argumentIndex} вне диапазона 0..{argumentCount - 1}.";
            return false;
        }

        if (sourceKind is < 0 or > 3 and not ByRefArgumentSourceKind.Address)
        {
            error = $"неизвестный вид источника {sourceKind}.";
            return false;
        }

        if (sourceKind != ByRefArgumentSourceKind.Address)
        {
            if (operandIndex + 1 > instruction.OperandCount)
            {
                error = "не указан слот источника.";
                return false;
            }

            _ = instruction.GetOperand(operandIndex++);
            error = string.Empty;
            return true;
        }

        if (operandIndex + 3 > instruction.OperandCount)
        {
            error = "не хватает операндов описания адреса.";
            return false;
        }

        var baseKind = instruction.GetOperand(operandIndex++);
        _ = instruction.GetOperand(operandIndex++);
        var stepCount = instruction.GetOperand(operandIndex++);

        if (baseKind is < 0 or > 3)
        {
            error = $"неизвестный вид базовой переменной адреса {baseKind}.";
            return false;
        }

        if (stepCount <= 0)
        {
            error = "адрес не содержит шагов.";
            return false;
        }

        for (var stepIndex = 0; stepIndex < stepCount; stepIndex++)
        {
            if (operandIndex + 2 > instruction.OperandCount)
            {
                error = "не хватает операндов шага адреса.";
                return false;
            }

            var stepKind = instruction.GetOperand(operandIndex++);

            if (stepKind == 0)
            {
                _ = instruction.GetOperand(operandIndex++);
                continue;
            }

            if (stepKind == 2)
            {
                // Шаг словаря: вид источника ключа и его слот.
                if (operandIndex + 2 > instruction.OperandCount)
                {
                    error = "не хватает операндов ключа шага словаря.";
                    return false;
                }

                var keyKind = instruction.GetOperand(operandIndex++);
                _ = instruction.GetOperand(operandIndex++);

                if (keyKind is < 0 or > 3)
                {
                    error = $"неизвестный вид источника ключа словаря {keyKind}.";
                    return false;
                }

                continue;
            }

            if (stepKind != 1)
            {
                error = $"неизвестный вид шага адреса {stepKind}.";
                return false;
            }

            var indexCount = instruction.GetOperand(operandIndex++);

            if (indexCount <= 0 || operandIndex + (indexCount * 2) > instruction.OperandCount)
            {
                error = "некорректное число индексов шага адреса.";
                return false;
            }

            for (var indexIndex = 0; indexIndex < indexCount; indexIndex++)
            {
                var indexKind = instruction.GetOperand(operandIndex++);
                _ = instruction.GetOperand(operandIndex++);

                if (indexKind is < 0 or > 3)
                {
                    error = $"неизвестный вид источника индекса {indexKind}.";
                    return false;
                }
            }
        }

        error = string.Empty;
        return true;
    }

    private void ValidateFunctionValueCall(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount < 2)
        {
            return;
        }

        var argumentCount = instruction.GetOperand(0);
        var returnsValue = instruction.GetOperand(1);

        if (argumentCount < 0)
        {
            Report(
                "BC4105",
                $"Инструкция CallValue в процедуре '{routine.Name}' содержит отрицательное число аргументов {argumentCount}.",
                module,
                routine.Id,
                instructionIndex);
        }

        if (returnsValue is not 0 and not 1)
        {
            Report(
                "BC4118",
                $"Инструкция CallValue в процедуре '{routine.Name}' содержит недопустимый признак возвращаемого значения {returnsValue}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateRoutineReference(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        IReadOnlyDictionary<int, BytecodeRoutine> routinesById)
    {
        if (instruction.OperandCount == 0)
        {
            return;
        }

        var targetRoutineId = instruction.GetOperand(0);
        if (targetRoutineId < 0)
        {
            Report(
                "BC4104",
                $"Инструкция LoadFunction в процедуре '{routine.Name}' ссылается на отрицательный routine-id {targetRoutineId}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (!routinesById.ContainsKey(targetRoutineId))
        {
            Report(
                "BC4023",
                $"Инструкция LoadFunction в процедуре '{routine.Name}' ссылается на неизвестную процедуру {targetRoutineId}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        var targetRoutine = routinesById[targetRoutineId];
        if (targetRoutine.Symbol is null)
        {
            Report(
                "BC4106",
                $"Инструкция LoadFunction в процедуре '{routine.Name}' ссылается на процедуру '{targetRoutine.Name}' без сохранённого символа функции.",
                module,
                routine.Id,
                instructionIndex);
        }

        ValidateTargetCapturesVisible(module, routine, instructionIndex, instruction.Opcode, targetRoutine);
    }

    private void ValidateTargetCapturesVisible(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        BytecodeRoutine targetRoutine)
    {
        if (targetRoutine.CapturedVariables.Count == 0)
        {
            return;
        }

        var visibleVariables = new HashSet<VariableSymbol>();
        AddVisibleVariables(routine.ParameterVariables);
        AddVisibleVariables(routine.LocalVariables);
        AddVisibleVariables(routine.CapturedVariables);

        foreach (var capturedVariable in targetRoutine.CapturedVariables)
        {
            if (visibleVariables.Contains(capturedVariable))
            {
                continue;
            }

            Report(
                "BC4117",
                $"Инструкция '{opcode}' в процедуре '{routine.Name}' ссылается на процедуру '{targetRoutine.Name}', но захваченная переменная '{capturedVariable.Name}' не видна из текущей процедуры.",
                module,
                routine.Id,
                instructionIndex);
        }

        void AddVisibleVariables(IReadOnlyList<VariableSymbol> variables)
        {
            foreach (var variable in variables)
            {
                visibleVariables.Add(variable);
            }
        }
    }

    private void ValidateBuiltinCall(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        IReadOnlyDictionary<int, BuiltinBinding> builtinsById)
    {
        if (instruction.OperandCount < 2)
        {
            return;
        }

        var builtinId = instruction.GetOperand(0);
        var argumentCount = instruction.GetOperand(1);

        if (builtinId < 0)
        {
            Report(
                "BC4107",
                $"Инструкция CallBuiltin в процедуре '{routine.Name}' ссылается на отрицательный built-in id {builtinId}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (argumentCount < 0)
        {
            Report(
                "BC4108",
                $"Инструкция CallBuiltin в процедуре '{routine.Name}' содержит отрицательное число аргументов {argumentCount}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (!builtinsById.TryGetValue(builtinId, out var builtin))
        {
            Report(
                "BC4020",
                $"Инструкция CallBuiltin в процедуре '{routine.Name}' ссылается на неизвестный built-in {builtinId}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (argumentCount != builtin.ParameterCount)
        {
            Report(
                "BC4021",
                $"Инструкция CallBuiltin в процедуре '{routine.Name}' передаёт {argumentCount} аргумент(а/ов) в '{builtin.Name}', но таблица built-in требует {builtin.ParameterCount}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateBuiltinReference(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        IReadOnlyDictionary<int, BuiltinBinding> builtinsById)
    {
        if (instruction.OperandCount < 1)
        {
            return;
        }

        var builtinId = instruction.GetOperand(0);
        if (builtinId < 0)
        {
            Report(
                "BC4107",
                $"Инструкция LoadBuiltinFunction в процедуре '{routine.Name}' ссылается на отрицательный built-in id {builtinId}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (!builtinsById.TryGetValue(builtinId, out var builtin))
        {
            Report(
                "BC4024",
                $"Инструкция LoadBuiltinFunction в процедуре '{routine.Name}' ссылается на неизвестный built-in {builtinId}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (builtin.Function is null)
        {
            Report(
                "BC4109",
                $"Инструкция LoadBuiltinFunction в процедуре '{routine.Name}' ссылается на built-in '{builtin.Name}' без сохранённого символа функции.",
                module,
                routine.Id,
                instructionIndex);
        }
    }
}
