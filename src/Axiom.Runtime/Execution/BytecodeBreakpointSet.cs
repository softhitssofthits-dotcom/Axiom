namespace Axiom.Runtime;

public sealed class BytecodeBreakpointSet
{
    private readonly HashSet<SourceLine> _lines;
    private readonly HashSet<SourcePosition> _positions;
    private readonly Dictionary<SourceLine, List<string>> _conditions = [];

    public BytecodeBreakpointSet(IEnumerable<BytecodeSourceBreakpoint> breakpoints)
    {
        ArgumentNullException.ThrowIfNull(breakpoints);

        _lines = [];
        _positions = [];

        foreach (var breakpoint in breakpoints)
        {
            if (breakpoint.Condition is { } condition)
            {
                var line = new SourceLine(breakpoint.Document, breakpoint.Line);
                if (!_conditions.TryGetValue(line, out var conditions))
                    _conditions.Add(line, conditions = []);
                if (!conditions.Contains(condition, StringComparer.Ordinal))
                    conditions.Add(condition);
            }
            else if (breakpoint.Column is { } column)
            {
                _positions.Add(new SourcePosition(breakpoint.Document, breakpoint.Line, column));
            }
            else
            {
                _lines.Add(new SourceLine(breakpoint.Document, breakpoint.Line));
            }
        }
    }

    public bool IsEmpty => _lines.Count == 0 && _positions.Count == 0 && _conditions.Count == 0;

    internal IEnumerable<string> GetLineConditions(BytecodeVmExecutionSnapshot snapshot)
    {
        if (_conditions.Count == 0)
            return [];
        var location = snapshot.SourceLocation;
        _conditions.TryGetValue(new SourceLine(null, location.Line), out var wildcard);
        if (location.Document is null)
            return wildcard ?? [];
        _conditions.TryGetValue(new SourceLine(location.Document, location.Line), out var exact);
        return wildcard is null ? exact ?? [] : exact is null ? wildcard : wildcard.Concat(exact);
    }

    public static BytecodeBreakpointSet FromLines(params int[] lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return new BytecodeBreakpointSet(lines.Select(static line => new BytecodeSourceBreakpoint(line)));
    }

    public static BytecodeBreakpointSet FromPositions(params (int Line, int Column)[] positions)
    {
        ArgumentNullException.ThrowIfNull(positions);

        return new BytecodeBreakpointSet(positions.Select(static position =>
            new BytecodeSourceBreakpoint(position.Line, position.Column)));
    }

    public bool ShouldStopBefore(BytecodeVmExecutionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return ShouldStopBeforeLineBreakpoint(snapshot)
            || ShouldStopBeforePositionBreakpoint(snapshot);
    }

    public bool ShouldStopBeforeLineBreakpoint(BytecodeVmExecutionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var location = snapshot.SourceLocation;
        return _lines.Contains(new SourceLine(null, location.Line))
            || _lines.Contains(new SourceLine(location.Document, location.Line));
    }

    public bool ShouldStopBeforePositionBreakpoint(BytecodeVmExecutionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var location = snapshot.SourceLocation;
        return _positions.Contains(new SourcePosition(null, location.Line, location.Column))
            || _positions.Contains(new SourcePosition(location.Document, location.Line, location.Column));
    }

    private readonly record struct SourceLine(string? Document, int Line);

    private readonly record struct SourcePosition(string? Document, int Line, int Column);
}
