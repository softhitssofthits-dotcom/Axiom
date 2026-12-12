using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeCompiler
{
    private readonly Dictionary<VariableSymbol, int> _entryDebugSlots = [];

    private static BoundDebugScope?[]? MapLoweredScopes(LoweredRoutine routine)
    {
        if (routine.DebugScopeRanges.Count == 0) return null;
        var result = new BoundDebugScope?[routine.Instructions.Count];
        for (var index = routine.DebugScopeRanges.Count - 1; index >= 0; index--)
        {
            var range = routine.DebugScopeRanges[index];
            Array.Fill(result, range.Scope, range.Start, range.End - range.Start);
        }
        return result;
    }

    private BytecodeDebugScopeTable? BuildDebugScopeTable(
        IReadOnlyList<BoundDebugScope?> scopes,
        IReadOnlyDictionary<ParameterSymbol, int> parameters,
        IReadOnlyDictionary<VariableSymbol, int> locals,
        IReadOnlyDictionary<VariableSymbol, int> captures)
    {
        if (scopes.Count == 0 || scopes.Any(scope => scope is null)) return null;
        var indices = new Dictionary<BoundDebugScope, int> { [BoundDebugScope.Empty] = -1 };
        var bindings = new List<BytecodeDebugScopeBinding>();
        var ranges = new List<BytecodeDebugScopeRange>();
        var pending = new Stack<BoundDebugScope>();

        // Iterative, memoized chain conversion: no quadratic copies and no
        // recursive stack growth for a program with many declarations.
        int Register(BoundDebugScope scope)
        {
            while (!indices.ContainsKey(scope))
            {
                pending.Push(scope);
                scope = scope.Parent!;
            }
            var parent = indices[scope];
            while (pending.TryPop(out var node))
            {
                var variable = node.Variable!;
                var storage = BytecodeDebugStorage.Unavailable;
                var slot = -1;
                if (variable is ParameterSymbol parameter && parameters.TryGetValue(parameter, out slot))
                    storage = BytecodeDebugStorage.Local;
                else if (locals.TryGetValue(variable, out slot))
                    storage = BytecodeDebugStorage.Local;
                else if (captures.TryGetValue(variable, out slot))
                    storage = BytecodeDebugStorage.Capture;
                else if (variable.IsGlobal && _globalSlots.TryGetValue(variable, out slot))
                    storage = BytecodeDebugStorage.Global;
                else if (variable.IsGlobal && _entryDebugSlots.TryGetValue(variable, out slot))
                    storage = BytecodeDebugStorage.EntryLocal;
                else slot = -1;
                var next = bindings.Count;
                bindings.Add(new(parent, variable.Name, variable.Type.Name, storage, slot));
                indices.Add(node, next);
                parent = next;
            }
            return parent;
        }

        for (var start = 0; start < scopes.Count;)
        {
            var scope = scopes[start]!;
            var end = start + 1;
            while (end < scopes.Count && ReferenceEquals(scopes[end], scope)) end++;
            ranges.Add(new(start, end, Register(scope)));
            start = end;
        }
        return new(bindings.ToArray(), ranges.ToArray());
    }
}
