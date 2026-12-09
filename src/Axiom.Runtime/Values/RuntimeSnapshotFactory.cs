using Axiom.Semantics;

namespace Axiom.Runtime;

/// <summary>
/// Копирует граф значений и слотов виртуальной машины, сохраняя общие ссылки
/// между массивами, записями, замыканиями и захваченными ячейками.
/// </summary>
internal static class RuntimeSnapshotFactory
{
    private static readonly object FunctionSnapshotInProgress = new();

    internal static bool TryCreatePackedSnapshot(
        VmValue value, int? fixedStringLength, Dictionary<object, object> visited, out VmValue snapshot)
    {
        if (value.Kind != VmValueKind.Empty && value.Kind != VmValueKind.Object
            && value.Object is null && fixedStringLength is null)
        {
            snapshot = value;
            return true;
        }

        // Кэшированная материализация DECIMAL/времени и ссылочные
        // значения проходят прежний путь. Граф и нормализация сохраняются.
        var materialized = value.Kind == VmValueKind.Empty ? RuntimeValue.Void : value.Materialize();
        if (TryCreateValueSnapshot(materialized, fixedStringLength, visited, out var copy))
        {
            snapshot = VmValue.FromRuntime(copy);
            return true;
        }

        snapshot = default;
        return false;
    }

    public static bool TryCreateValueSnapshot(
        RuntimeValue value,
        int? fixedStringLength,
        Dictionary<object, object> visited,
        out RuntimeValue snapshot)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(visited);

        if (value.Type is UserDefinedTypeSymbol recordType)
        {
            var record = value.AsRecord();
            if (visited.TryGetValue(record, out var existing))
            {
                snapshot = RuntimeValue.FromRecord(recordType, (RuntimeRecordValue)existing);
                return true;
            }

            if (record.TryShareAtomicFieldsForSnapshot() is { } sharedRecord)
            {
                visited[record] = sharedRecord;
                snapshot = RuntimeValue.FromRecord(recordType, sharedRecord);
                return true;
            }

            var target = RuntimeRecordValue.CreateForSnapshot(recordType);
            visited[record] = target;
            foreach (var field in recordType.Fields)
            {
                if (!TryCreateValueSnapshot(record.GetField(field), field.FixedStringLength, visited, out var fieldSnapshot))
                {
                    snapshot = RuntimeValue.Void;
                    return false;
                }

                target.SetSnapshotField(field, fieldSnapshot);
            }

            snapshot = RuntimeValue.FromRecord(recordType, target);
            return true;
        }

        if (value.Type is ArrayTypeSymbol arrayType)
        {
            return TryCreateArraySnapshot(value, arrayType, visited, out snapshot);
        }

        if (value.Type is DictionaryTypeSymbol dictionaryType)
        {
            var dictionary = value.AsDictionary();
            if (visited.TryGetValue(dictionary, out var existingDictionary))
            {
                snapshot = RuntimeValue.FromDictionary(dictionaryType, (RuntimeDictionaryValue)existingDictionary);
                return true;
            }

            if (dictionary.TryShareAtomicStorage(minimumCount: 32, allowSparse: true) is { } shared)
            {
                visited[dictionary] = shared;
                snapshot = RuntimeValue.FromDictionary(dictionaryType, shared);
                return true;
            }

            var target = dictionary.CreateEmptyForSnapshot();
            visited[dictionary] = target;

            var succeeded = true;
            target.ReserveForSnapshot(dictionary.Count);
            var entries = dictionary.GetRawEntriesEnumerator();
            while (entries.MoveNext())
            {
                var entry = entries.Current;
                if (entry is null) continue;
                if (!TryCreateValueSnapshot(entry.Value, fixedStringLength: null, visited, out var valueSnapshot))
                {
                    succeeded = false;
                    break;
                }
                target.AppendForSnapshotRaw(entry.Key, valueSnapshot);
            }

            snapshot = RuntimeValue.FromDictionary(dictionaryType, target);
            return succeeded;
        }

        if (value.Type is SetTypeSymbol setType)
        {
            var set = value.AsSet();
            if (visited.TryGetValue(set, out var existingSet))
            {
                snapshot = RuntimeValue.FromSet(setType, (RuntimeSetValue)existingSet);
                return true;
            }

            // Объект регистрируется в общем графе до обхода элементов: два имени
            // одного множества после восстановления обозначают один экземпляр.
            if (set.TryShareForSnapshot() is { } shared)
            {
                visited[set] = shared;
                snapshot = RuntimeValue.FromSet(setType, shared);
                return true;
            }

            var target = set.CreateEmptyForSnapshot();
            visited[set] = target;

            target.ReserveForSnapshot(set.Count);
            var entries = set.GetRawEntriesEnumerator();
            while (entries.MoveNext())
            {
                if (entries.Current is { } key)
                    target.AppendForSnapshotRaw(key);
            }
            snapshot = RuntimeValue.FromSet(setType, target);
            return true;
        }

        if (value.Type is FunctionTypeSymbol functionType)
        {
            var functionValue = value.AsFunction();
            if (functionValue is null)
            {
                snapshot = RuntimeValue.FromFunction(functionType, value: null);
                return true;
            }

            if (visited.TryGetValue(functionValue, out var existingFunction))
            {
                if (existingFunction is RuntimeValue existingSnapshot)
                {
                    snapshot = existingSnapshot;
                    return true;
                }

                snapshot = RuntimeValue.Void;
                return false;
            }

            if (functionValue.Function.IsBuiltIn)
            {
                snapshot = functionValue.BytecodeBuiltinBindingId is { } builtinBindingId
                    ? RuntimeValue.FromBytecodeBuiltinFunction(functionValue.Function, builtinBindingId)
                    : RuntimeValue.FromBytecodeFunction(functionValue.Function, []);
                visited[functionValue] = snapshot;
                return true;
            }

            if (functionValue.BytecodeCapturedSlots is not { } capturedSlots)
            {
                snapshot = RuntimeValue.Void;
                return false;
            }

            visited[functionValue] = FunctionSnapshotInProgress;
            var snapshotCaptures = new BytecodeVariableSlot[capturedSlots.Count];
            for (var index = 0; index < capturedSlots.Count; index++)
            {
                if (!TryCreateSlotSnapshot(capturedSlots[index], visited, out snapshotCaptures[index]))
                {
                    visited.Remove(functionValue);
                    snapshot = RuntimeValue.Void;
                    return false;
                }
            }

            snapshot = functionValue.BytecodeRoutine is { } routine
                ? RuntimeValue.FromBytecodeFunction(routine, snapshotCaptures)
                : RuntimeValue.FromBytecodeFunction(functionValue.Function, snapshotCaptures);
            visited[functionValue] = snapshot;
            return true;
        }

        if (value.Type == TypeSymbol.Integer
            || value.Type == TypeSymbol.Long
            || value.Type == TypeSymbol.Double
            || value.Type == TypeSymbol.Decimal
            || value.Type == TypeSymbol.String
            || value.Type == TypeSymbol.Boolean
            || value.Type == TypeSymbol.Date
            || value.Type == TypeSymbol.Time
            || value.Type == TypeSymbol.DateTime
            || value.Type == TypeSymbol.UtcDateTime
            || value.Type == TypeSymbol.RuntimeError
            || value.Type == TypeSymbol.Void)
        {
            snapshot = value.CopyForStorage(fixedStringLength);
            return true;
        }

        snapshot = RuntimeValue.Void;
        return false;
    }

    // Keep the array fill callback's captured state off the scalar path.
    private static bool TryCreateArraySnapshot(
        RuntimeValue value,
        ArrayTypeSymbol arrayType,
        Dictionary<object, object> visited,
        out RuntimeValue snapshot)
    {
        var array = value.AsArray();
        if (visited.TryGetValue(array, out var existing))
        {
            snapshot = RuntimeValue.FromArray(arrayType, (RuntimeArrayValue)existing);
            return true;
        }

        if (!array.IsAllocated)
        {
            var unallocatedTarget = array.CreateEmptyForSnapshot();
            visited[array] = unallocatedTarget;
            snapshot = RuntimeValue.FromArray(arrayType, unallocatedTarget);
            return true;
        }

        var storageIdentity = array.SnapshotStorageIdentity;
        if (visited.TryGetValue(storageIdentity, out existing))
        {
            var sharedStorage = (RuntimeArrayValue)existing;
            var sharedTarget = array.IsView
                ? array.CreateViewForSnapshot(sharedStorage)
                : sharedStorage;
            visited[array] = sharedTarget;
            snapshot = RuntimeValue.FromArray(arrayType, sharedTarget);
            return true;
        }

        var storageTarget = array.CreateStorageForSnapshot(out var storageCopied);
        visited[storageIdentity] = storageTarget;
        var target = array.IsView
            ? array.CreateViewForSnapshot(storageTarget)
            : storageTarget;
        visited[array] = target;

        if (storageCopied)
        {
            snapshot = RuntimeValue.FromArray(arrayType, target);
            return true;
        }

        var succeeded = true;
        array.FillStorageSnapshotInto(storageTarget, element =>
        {
            if (TryCreateValueSnapshot(element, array.FixedStringLength, visited, out var elementSnapshot))
            {
                return elementSnapshot;
            }

            succeeded = false;
            return RuntimeValue.Void;
        }, copyNativeDouble: true);

        snapshot = RuntimeValue.FromArray(arrayType, target);
        return succeeded;
    }

    public static bool TryCreateSlotSnapshot(
        BytecodeVariableSlot sourceSlot,
        Dictionary<object, object> visited,
        out BytecodeVariableSlot snapshotSlot)
    {
        ArgumentNullException.ThrowIfNull(sourceSlot);
        ArgumentNullException.ThrowIfNull(visited);

        if (visited.TryGetValue(sourceSlot, out var existing) && existing is BytecodeVariableSlot existingSlot)
        {
            snapshotSlot = existingSlot;
            return true;
        }

        if (sourceSlot is BytecodeAddressVariableSlot addressSlot)
        {
            if (!TryCreateSlotSnapshot(addressSlot.BaseSlot, visited, out var baseSnapshot))
            {
                snapshotSlot = BytecodeVariableSlot.Adopt(RuntimeValue.Void);
                return false;
            }

            var steps = new BytecodeAddressStep[addressSlot.Steps.Count];
            for (var stepIndex = 0; stepIndex < steps.Length; stepIndex++)
            {
                var step = addressSlot.Steps[stepIndex];
                var indices = new BytecodeVariableSlot[step.IndexSlots.Length];
                for (var index = 0; index < indices.Length; index++)
                {
                    if (!TryCreateSlotSnapshot(step.IndexSlots[index], visited, out indices[index]))
                    {
                        snapshotSlot = BytecodeVariableSlot.Adopt(RuntimeValue.Void);
                        return false;
                    }
                }

                steps[stepIndex] = step with { IndexSlots = indices };
            }

            snapshotSlot = addressSlot.Rebind(baseSnapshot, steps);
            visited[sourceSlot] = snapshotSlot;
            return true;
        }

        if (sourceSlot is BytecodeArrayElementVariableSlot arrayElementSlot)
        {
            if (!TryCreateValueSnapshot(
                    RuntimeValue.FromArray(arrayElementSlot.ArrayType, arrayElementSlot.Array),
                    fixedStringLength: null,
                    visited,
                    out var arraySnapshot))
            {
                snapshotSlot = BytecodeVariableSlot.Adopt(RuntimeValue.Void);
                return false;
            }

            snapshotSlot = new BytecodeArrayElementVariableSlot(
                arrayElementSlot.ArrayType,
                arraySnapshot.AsArray(),
                arrayElementSlot.Indices,
                arrayElementSlot.ExpectedStructuralVersion);
            visited[sourceSlot] = snapshotSlot;
            return true;
        }

        if (!TryCreateValueSnapshot(sourceSlot.Value, sourceSlot.FixedStringLength, visited, out var valueSnapshot))
        {
            snapshotSlot = BytecodeVariableSlot.Adopt(RuntimeValue.Void);
            return false;
        }

        snapshotSlot = BytecodeVariableSlot.Adopt(
            valueSnapshot,
            sourceSlot.FixedStringLength,
            sourceSlot.IsForEachItem,
            sourceSlot.IsForEachItemPending);
        visited[sourceSlot] = snapshotSlot;
        return true;
    }
}
