using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateRoutineStack(
        BytecodeModule module,
        BytecodeRoutine routine,
        IReadOnlyDictionary<int, BytecodeRoutine> routinesById,
        IReadOnlyDictionary<int, BuiltinBinding> builtinsById)
    {
        if (routine.Instructions.Count == 0)
        {
            return;
        }

        var incomingHeights = new Dictionary<int, int> { [0] = 0 };
        var pending = new Queue<int>();
        pending.Enqueue(0);

        while (pending.Count > 0)
        {
            var instructionIndex = pending.Dequeue();
            var stackHeight = incomingHeights[instructionIndex];
            var instruction = routine.Instructions[instructionIndex];

            if (instruction.Opcode == Opcode.Return)
            {
                ValidateReturnStack(module, routine, instructionIndex, stackHeight);
                continue;
            }

            if (!BytecodeStackEffect.TryGet(instruction, routinesById, builtinsById, out var popCount, out var pushCount))
            {
                continue;
            }

            if (stackHeight < popCount)
            {
                Report(
                    "BC4053",
                    $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' снимает со стека {popCount} значений, но доступно только {stackHeight}.",
                    module,
                    routine.Id,
                    instructionIndex);
                continue;
            }

            var nextStackHeight = stackHeight - popCount + pushCount;
            foreach (var successor in GetSuccessorInstructionIndices(routine, instructionIndex, instruction))
            {
                EnqueueStackSuccessor(module, routine, instructionIndex, successor, nextStackHeight, incomingHeights, pending);
            }
        }
    }

    private void ValidateReturnStack(BytecodeModule module, BytecodeRoutine routine, int instructionIndex, int stackHeight)
    {
        var expectedStackHeight = routine.ResultType == TypeSymbol.Void ? 0 : 1;
        if (stackHeight == expectedStackHeight)
        {
            return;
        }

        // Пустой стек у Return в FUNCTION — легальный сценарий: ветвь завершилась
        // без RETURN со значением, ошибку MB3006 фиксирует рантайм (AXD-020a).
        if (expectedStackHeight == 1 && stackHeight == 0)
        {
            return;
        }

        Report(
            "BC4054",
            $"Инструкция Return в процедуре '{routine.Name}' ожидает высоту стека {expectedStackHeight}, но получила {stackHeight}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private static IEnumerable<int> GetSuccessorInstructionIndices(
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        return BytecodeStackDepth.GetSuccessorInstructionIndices(routine.Instructions.Count, instructionIndex, instruction);
    }

    private void EnqueueStackSuccessor(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        int successor,
        int stackHeight,
        Dictionary<int, int> incomingHeights,
        Queue<int> pending)
    {
        if (successor < 0 || successor >= routine.Instructions.Count)
        {
            return;
        }

        if (incomingHeights.TryGetValue(successor, out var existingHeight))
        {
            if (existingHeight != stackHeight)
            {
                Report(
                    "BC4055",
                    $"Инструкция {successor} процедуры '{routine.Name}' достижима с разной высотой стека: {existingHeight} и {stackHeight}.",
                    module,
                    routine.Id,
                    successor);
            }

            return;
        }

        incomingHeights[successor] = stackHeight;
        pending.Enqueue(successor);
    }
}
