using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed record BytecodeDebugChild(int Index, string Name, string Type, string? Value,
    bool Truncated, bool Expandable, bool Cycle);

public sealed record BytecodeDebugChildren(IReadOnlyList<BytecodeDebugChild> Children, int Offset,
    int? NextOffset, int Count, bool Unavailable);

public sealed partial class BytecodeVm
{
    internal const int DebugChildrenPageSize = 64;
    internal const int DebugChildrenMaxDepth = 16;

    internal BytecodeDebugChildren InspectChildren(int frameIndex, string kind, int slot,
        IReadOnlyList<int> path, int offset)
    {
        ArgumentNullException.ThrowIfNull(path);
        if ((uint)frameIndex >= (uint)_callStack.Count)
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        if (path.Count > DebugChildrenMaxDepth || path.Any(index => index < 0))
            throw new ArgumentOutOfRangeException(nameof(path));
        if (offset < 0)
            throw new ArgumentOutOfRangeException(nameof(offset));

        var frame = _callStack.ElementAt(frameIndex);
        RuntimeValue value;
        try
        {
            value = kind switch
            {
                "parameter" when slot >= 0 && slot < frame.Routine.ParameterCount
                    && slot < frame.LocalCount => ReadLocal(),
                "local" when slot >= frame.Routine.ParameterCount && slot < frame.LocalCount
                    && slot < frame.Routine.LocalVariables.Count => ReadLocal(),
                "capture" when (uint)slot < (uint)frame.Captures.Length => frame.Captures[slot].Value,
                "global" when _module.Globals.Any(global => global.Slot == slot) =>
                    _globalValuesBySlot[slot].Materialize(),
                _ => throw new ArgumentOutOfRangeException(nameof(slot))
            };

            RuntimeValue ReadLocal() => frame.GetExistingLocalSlot(slot)?.Value
                ?? frame.PeekUnsharedLocalForSnapshot(slot).Materialize();

            var ancestors = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var index in path)
            {
                if (value.Value is not { } identity || !ancestors.Add(identity)
                    || !TryReadDebugChild(value, index, out _, out var child))
                    throw new ArgumentOutOfRangeException(nameof(path));
                value = child;
            }

            if (value.Value is { } current && !ancestors.Add(current))
                throw new ArgumentOutOfRangeException(nameof(path));

            var slots = DebugChildSlots(value);
            if (offset > slots)
                throw new ArgumentOutOfRangeException(nameof(offset));
            var end = offset + Math.Min(DebugChildrenPageSize, slots - offset);
            var children = new List<BytecodeDebugChild>(end - offset);
            for (var index = offset; index < end; index++)
            {
                if (!TryReadDebugChild(value, index, out var name, out var child))
                    continue; // Removed collection entry; never scan beyond the page.
                var row = InspectVariable(name, child.Type, "child", index, () => child);
                var cycle = child.Value is { } childIdentity && ancestors.Contains(childIdentity);
                children.Add(new(index, name, row.Type, row.Value, row.Truncated,
                    !cycle && path.Count < DebugChildrenMaxDepth && row.Expandable, cycle));
            }
            return new(children.ToArray(), offset, end < slots ? end : null,
                DebugChildCount(value), false);
        }
        catch (Exception exception) when (exception is ExpiredArrayViewException or InvalidOperationException)
        {
            return new([], offset, null, 0, true);
        }
    }

    private static int DebugChildCount(RuntimeValue value) => value.Value switch
    {
        RuntimeArrayValue array => array.Length,
        RuntimeRecordValue record => record.Type.Fields.Count,
        RuntimeDictionaryValue dictionary => dictionary.Count,
        RuntimeSetValue set => set.Count,
        _ => 0
    };

    private static int DebugChildSlots(RuntimeValue value) => value.Value switch
    {
        RuntimeDictionaryValue dictionary => dictionary.DebugSlotCount,
        RuntimeSetValue set => set.DebugSlotCount,
        _ => DebugChildCount(value)
    };

    private static bool TryReadDebugChild(RuntimeValue parent, int index, out string name, out RuntimeValue child)
    {
        name = string.Empty;
        child = RuntimeValue.Void;
        if ((uint)index >= (uint)DebugChildSlots(parent))
            return false;
        switch (parent.Value)
        {
            case RuntimeArrayValue array:
                var coordinates = new int[array.Rank];
                var remaining = index;
                for (var dimension = coordinates.Length - 1; dimension >= 0; dimension--)
                {
                    var lower = array.LowerBounds[dimension];
                    var length = (long)array.UpperBounds[dimension] - lower + 1;
                    coordinates[dimension] = checked((int)(lower + remaining % length));
                    remaining = (int)(remaining / length);
                }
                name = "[" + string.Join(", ", coordinates) + "]";
                child = array.ReadDebugValue(coordinates);
                return true;
            case RuntimeRecordValue record:
                var field = record.Type.Fields[index];
                name = parent.Type is TupleTypeSymbol tuple ? tuple.ElementNames[index] ?? field.Name : field.Name;
                child = record.TryGetNumericField(field, out var numeric)
                    ? numeric.Materialize() : record.GetField(field);
                return true;
            case RuntimeDictionaryValue dictionary:
                if (!dictionary.TryReadDebugEntry(index, out var key, out child))
                    return false;
                var keyPreview = InspectVariable("", key.Type, "key", index, () => key);
                name = "[" + keyPreview.Value + (keyPreview.Truncated ? "…" : "") + "]";
                return true;
            case RuntimeSetValue set:
                if (!set.TryReadDebugEntry(index, out child))
                    return false;
                name = "[" + index + "]";
                return true;
            default:
                return false;
        }
    }
}
