namespace Axiom.Runtime;

public readonly record struct BytecodeSourceBreakpoint
{
    public BytecodeSourceBreakpoint(int line, int? column = null, string? document = null, string? condition = null)
    {
        if (line < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(line), line, "Line must be greater than or equal to 1.");
        }

        if (column is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(column), column, "Column must be greater than or equal to 1.");
        }

        condition = string.IsNullOrWhiteSpace(condition) ? null : condition.Trim();
        if (condition is not null && (column is not null || condition.Length > BytecodeVm.DebugExpressionMaxLength
            || condition.IndexOfAny(['\r', '\n']) >= 0))
            throw new ArgumentException("Conditional breakpoints require a single-line expression on a line breakpoint.", nameof(condition));
        Condition = condition;
        Line = line;
        Column = column;
        Document = document;
    }

    public int Line { get; }

    public int? Column { get; }

    public string? Document { get; }
    public string? Condition { get; }

    public bool Matches(BytecodeVmExecutionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return snapshot.SourceLocation.Line == Line
            && (Document is null || string.Equals(Document, snapshot.SourceLocation.Document, StringComparison.Ordinal))
            && (Column is null || snapshot.SourceLocation.Column == Column.Value);
    }
}
