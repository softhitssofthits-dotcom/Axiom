namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateConversionInstruction(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (instruction.OperandCount == 0)
        {
            return;
        }

        var typeCode = instruction.GetOperand(0);
        if (!Enum.IsDefined(typeof(BytecodeScalarTypeCode), typeCode))
        {
            Report(
                "BC4047",
                $"Инструкция Convert в процедуре '{routine.Name}' содержит неизвестный код типа {typeCode}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidatePushConstant(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        if (!TryGetConstant(module, routine, instructionIndex, instruction, operandIndex: 0, out var constant))
        {
            return;
        }

        if (constant!.Kind is BytecodeConstantKind.RoutineName or BytecodeConstantKind.BuiltinName)
        {
            Report(
                "BC4049",
                $"Инструкция PushConst в процедуре '{routine.Name}' ссылается на служебную константу вида '{constant.Kind}', а не на значение времени выполнения.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateStringConstantIndex(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        int operandIndex,
        string role)
    {
        if (!TryGetConstant(module, routine, instructionIndex, instruction, operandIndex, out var constant))
        {
            return;
        }

        if (constant!.Kind != BytecodeConstantKind.String)
        {
            Report(
                "BC4048",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ожидает строковую константу для роли '{role}', но получила '{constant.Kind}'.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private bool TryGetConstant(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        int operandIndex,
        out BytecodeConstant? constant)
    {
        if (instruction.OperandCount <= operandIndex)
        {
            constant = null;
            return false;
        }

        var constantIndex = instruction.GetOperand(operandIndex);
        return TryGetConstant(module, routine, instructionIndex, instruction.Opcode, constantIndex, out constant);
    }

    private bool TryGetConstant(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        int constantIndex,
        out BytecodeConstant? constant)
    {
        if (constantIndex < 0)
        {
            constant = null;
            Report(
                "BC4081",
                $"Инструкция '{opcode}' в процедуре '{routine.Name}' ссылается на отрицательный индекс константы {constantIndex}.",
                module,
                routine.Id,
                instructionIndex);
            return false;
        }

        if (constantIndex >= module.ConstantPool.Count)
        {
            constant = null;
            Report(
                "BC4013",
                $"Инструкция '{opcode}' в процедуре '{routine.Name}' ссылается на несуществующую константу {constantIndex}.",
                module,
                routine.Id,
                instructionIndex);
            return false;
        }

        constant = module.ConstantPool[constantIndex];
        return true;
    }

    private void ValidateGlobalSlot(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot,
        int operandIndex = 0)
    {
        if (instruction.OperandCount <= operandIndex)
        {
            return;
        }

        var slot = instruction.GetOperand(operandIndex);
        if (slot < 0)
        {
            Report(
                "BC4083",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на отрицательный глобальный слот {slot}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (!globalsBySlot.ContainsKey(slot))
        {
            Report(
                "BC4014",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на несуществующий глобальный слот {slot}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateLocalSlot(BytecodeModule module, BytecodeRoutine routine, int instructionIndex, BytecodeInstruction instruction, int operandIndex = 0)
    {
        if (instruction.OperandCount <= operandIndex)
        {
            return;
        }

        var slot = instruction.GetOperand(operandIndex);
        if (slot < 0)
        {
            Report(
                "BC4084",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на отрицательный локальный слот {slot}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (slot >= routine.LocalSlotCount)
        {
            Report(
                "BC4015",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на несуществующий локальный слот {slot}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateArgumentSlot(BytecodeModule module, BytecodeRoutine routine, int instructionIndex, BytecodeInstruction instruction, int operandIndex = 0)
    {
        if (instruction.OperandCount <= operandIndex)
        {
            return;
        }

        var slot = instruction.GetOperand(operandIndex);
        if (slot < 0)
        {
            Report(
                "BC4085",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на отрицательный слот аргумента {slot}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (slot >= routine.ParameterCount)
        {
            Report(
                "BC4016",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на несуществующий аргумент {slot}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateCaptureSlot(BytecodeModule module, BytecodeRoutine routine, int instructionIndex, BytecodeInstruction instruction, int operandIndex = 0)
    {
        if (instruction.OperandCount <= operandIndex)
        {
            return;
        }

        var slot = instruction.GetOperand(operandIndex);
        if (slot < 0)
        {
            Report(
                "BC4086",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на отрицательный захваченный слот {slot}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        if (slot >= routine.CapturedVariables.Count)
        {
            Report(
                "BC4022",
                $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на несуществующий захваченный слот {slot}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    /// <summary>
    /// Проверяет пару операндов «вид источника, слот» для инструкций, которые
    /// пишут в переменную по тем же видам, что и BYREF-аргумент.
    /// </summary>
    private void ValidateVariableSourceOperand(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        int operandIndex,
        string role)
    {
        if (instruction.OperandCount <= operandIndex + 1)
        {
            return;
        }

        var sourceKind = instruction.GetOperand(operandIndex);
        var sourceSlot = instruction.GetOperand(operandIndex + 1);

        switch (sourceKind)
        {
            case ByRefArgumentSourceKind.Global:
                if (sourceSlot < 0 || !module.Globals.Any(global => global.Slot == sourceSlot))
                {
                    Report(
                        "BC4136",
                        $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на несуществующий глобальный слот {sourceSlot} для {role}.",
                        module,
                        routine.Id,
                        instructionIndex);
                }

                return;

            case ByRefArgumentSourceKind.Argument:
                ValidateArgumentSlot(module, routine, instructionIndex, instruction, operandIndex + 1);
                return;

            case ByRefArgumentSourceKind.Local:
                ValidateLocalSlot(module, routine, instructionIndex, instruction, operandIndex + 1);
                return;

            case ByRefArgumentSourceKind.Capture:
                ValidateCaptureSlot(module, routine, instructionIndex, instruction, operandIndex + 1);
                return;

            default:
                Report(
                    "BC4122",
                    $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' содержит неизвестный вид источника {sourceKind} для {role}.",
                    module,
                    routine.Id,
                    instructionIndex);
                return;
        }
    }
}
