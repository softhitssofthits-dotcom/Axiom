namespace Axiom.Bytecode;

public enum BytecodeDebugStorage
{
    Local,
    Capture,
    Global,
    EntryLocal,
    Unavailable
}

// ParentIndex is -1 for the empty environment; otherwise it points backward.
// Unavailable declarations still shadow outer names, but never allocate storage.
public sealed record BytecodeDebugScopeBinding(int ParentIndex, string Name, string TypeName,
    BytecodeDebugStorage Storage, int Slot);

public sealed record BytecodeDebugScopeRange(int Start, int End, int ScopeIndex);

public sealed record BytecodeDebugScopeTable(IReadOnlyList<BytecodeDebugScopeBinding> Bindings,
    IReadOnlyList<BytecodeDebugScopeRange> Ranges)
{
    public int FindScope(int instructionIndex)
    {
        var low = 0;
        var high = Ranges.Count - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var range = Ranges[middle];
            if (instructionIndex < range.Start) high = middle - 1;
            else if (instructionIndex >= range.End) low = middle + 1;
            else return range.ScopeIndex;
        }
        // -2 distinguishes absent metadata from a known empty scope.
        return -2;
    }
}
