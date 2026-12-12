using Axiom.Core;

namespace Axiom.Semantics;

public abstract class BoundNode
{
    protected BoundNode(TextLocation location)
    {
        Location = location;
    }

    public abstract BoundNodeKind Kind { get; }

    public TextLocation Location { get; }
}

public abstract class BoundStatement : BoundNode
{
    protected BoundStatement(TextLocation location)
        : base(location)
    {
    }

    internal BoundDebugScope? DebugScope { get; set; }
    internal BoundDebugScope? DebugScopeAfter { get; set; }

    // Debug metadata is not a child of the semantic tree.
    public BoundDebugScope? GetDebugScope() => DebugScope;
    public BoundDebugScope? GetDebugScopeAfter() => DebugScopeAfter;
}

public abstract class BoundExpression : BoundNode
{
    protected BoundExpression(TextLocation location, TypeSymbol type)
        : base(location)
    {
        ArgumentNullException.ThrowIfNull(type);
        Type = type;
    }

    public TypeSymbol Type { get; }
}
