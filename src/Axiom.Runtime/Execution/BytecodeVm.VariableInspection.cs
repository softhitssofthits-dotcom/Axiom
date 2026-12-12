using Axiom.Semantics;

namespace Axiom.Runtime;

// Detached display data only; never expose a live slot or mutable RuntimeValue.
public sealed record BytecodeDebugVariable(string Name, string Type, string Kind, int Slot,
    string? Value, bool Truncated, bool Expandable = false);

public sealed record BytecodeDebugVariables(string RoutineName,
    IReadOnlyList<BytecodeDebugVariable> Variables, int OmittedCount, int FrameIndex = 0, bool LexicalVisibility = false);

public sealed record BytecodeDebugFrame(int Index, string RoutineName, int? Line,
    int? Column, string? SourceFilePath);

public sealed partial class BytecodeVm
{
    private const int DebugVariableLimitPerGroup = 256;
    private const int DebugVariablePreviewLength = 256;

    internal IReadOnlyList<BytecodeDebugFrame> InspectCallFrames(BytecodeVmExecutionSnapshot stop)
    {
        var frames = _callStack.ToArray();
        var result = new BytecodeDebugFrame[frames.Length];
        for (var index = 0; index < frames.Length; index++)
        {
            // The caller's IP has already advanced; use the callee's saved
            // call site, not the next instruction in the suspended caller.
            var location = index == 0 ? stop.SourceLocation : frames[index - 1].CallSiteLocation;
            result[index] = new(index, frames[index].Routine.Name,
                location.Line > 0 ? location.Line : null,
                location.Column > 0 ? location.Column : null, location.Document);
        }
        return result;
    }

    internal BytecodeDebugVariables InspectVariables(int frameIndex)
    {
        if ((uint)frameIndex >= (uint)_callStack.Count)
            throw new ArgumentOutOfRangeException(nameof(frameIndex));

        var frame = _callStack.ElementAt(frameIndex);
        var bindings = GetDebugBindings(frameIndex, out var lexical);
        var rows = new List<BytecodeDebugVariable>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var omitted = 0;
        foreach (var binding in bindings)
        {
            var group = binding.Kind == "parameter" ? "local" : binding.Kind;
            var count = counts.GetValueOrDefault(group);
            if (count >= DebugVariableLimitPerGroup)
            {
                omitted++;
                continue;
            }
            counts[group] = count + 1;
            rows.Add(binding.Type is { } type
                ? InspectVariable(binding.Name, type, binding.Kind, binding.Slot, () => ReadDebugBinding(binding))
                : new(binding.Name, binding.TypeName, binding.Kind, binding.Slot, null, false));
        }
        return new BytecodeDebugVariables(frame.Routine.Name, rows.ToArray(), omitted, frameIndex, lexical);
    }

    private static BytecodeDebugVariable InspectVariable(string name, TypeSymbol type,
        string kind, int slot, Func<RuntimeValue> read)
    {
        try
        {
            var value = read();
            if (value.Type == TypeSymbol.Void)
                return new(name, type.Name, kind, slot, null, false);

            // Never recurse into record graphs or invoke user code. The string
            // accumulator has a bounded, non-caching preview for this purpose.
            string preview;
            bool truncated;
            if (value.AsStringAccumulator() is { } accumulator)
            {
                preview = accumulator.GetDebugPreview(DebugVariablePreviewLength, out truncated);
            }
            else
            {
                var text = value.Type is TupleTypeSymbol
                    ? $"<{value.Type.Name}>"
                    : value.ToDisplayString();
                truncated = text.Length > DebugVariablePreviewLength;
                preview = truncated ? text[..DebugVariablePreviewLength] : text;
            }

            if (truncated && preview.Length > 0 && char.IsHighSurrogate(preview[^1]))
                preview = preview[..^1];

            return new(name, type.Name, kind, slot, preview, truncated, DebugChildCount(value) > 0);
        }
        catch (Exception exception) when (exception is ExpiredArrayViewException or InvalidOperationException)
        {
            return new(name, type.Name, kind, slot, null, false);
        }
    }
}
