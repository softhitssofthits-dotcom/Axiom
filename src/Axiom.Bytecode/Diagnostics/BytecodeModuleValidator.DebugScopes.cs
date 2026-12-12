namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateLexicalScopes(BytecodeModule module, BytecodeRoutine routine,
        BytecodeDebugScopeTable table, IReadOnlyDictionary<int, BytecodeRoutine> routinesById,
        IReadOnlyDictionary<int, BytecodeGlobal> globalsBySlot)
    {
        void Invalid(string detail) => Report("BC4140",
            $"Некорректная лексическая отладочная карта процедуры '{routine.Name}': {detail}.",
            module, routine.Id);

        if (table.Bindings is null || table.Ranges is null)
        {
            Invalid("отсутствуют таблицы");
            return;
        }

        routinesById.TryGetValue(module.EntryPointRoutineId, out var entry);
        for (var index = 0; index < table.Bindings.Count; index++)
        {
            var binding = table.Bindings[index];
            if (binding is null || binding.ParentIndex < -1 || binding.ParentIndex >= index
                || string.IsNullOrWhiteSpace(binding.Name) || string.IsNullOrWhiteSpace(binding.TypeName))
            {
                Invalid($"запись {index}");
                continue;
            }

            var slot = binding.Slot;
            var valid = binding.Storage switch
            {
                BytecodeDebugStorage.Local => ValidLocal(routine, binding),
                BytecodeDebugStorage.EntryLocal => entry is not null && ValidLocal(entry, binding),
                BytecodeDebugStorage.Capture => (uint)slot < (uint)routine.CapturedVariables.Count
                    && Matches(routine.CapturedVariables[slot].Name, routine.CapturedVariables[slot].Type.Name, binding),
                BytecodeDebugStorage.Global => globalsBySlot.TryGetValue(slot, out var global)
                    && Matches(global.Name, global.Type.Name, binding),
                BytecodeDebugStorage.Unavailable => slot == -1,
                _ => false
            };
            if (!valid) Invalid($"хранилище записи {index}");
        }

        var expectedStart = 0;
        foreach (var range in table.Ranges)
        {
            if (range is null || range.Start != expectedStart || range.End <= range.Start
                || range.End > routine.Instructions.Count || range.ScopeIndex < -1
                || range.ScopeIndex >= table.Bindings.Count)
            {
                Invalid("диапазон инструкций");
                return;
            }
            expectedStart = range.End;
        }
        if (expectedStart != routine.Instructions.Count) Invalid("неполное покрытие инструкций");

        static bool ValidLocal(BytecodeRoutine owner, BytecodeDebugScopeBinding binding)
        {
            var slot = binding.Slot;
            return (uint)slot < (uint)owner.LocalSlotCount && (uint)slot < (uint)owner.LocalVariables.Count
                && Matches(owner.LocalVariables[slot].Name, owner.LocalVariables[slot].Type.Name, binding);
        }
        static bool Matches(string name, string typeName, BytecodeDebugScopeBinding binding)
            => name.Equals(binding.Name, StringComparison.OrdinalIgnoreCase) && typeName.Equals(binding.TypeName, StringComparison.OrdinalIgnoreCase);
    }
}
