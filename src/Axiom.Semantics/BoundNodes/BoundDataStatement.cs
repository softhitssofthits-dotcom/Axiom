using Axiom.Core;

namespace Axiom.Semantics;

// One distinct immutable-after-binding stream per source module.
public sealed class BoundDataTable
{
    private readonly List<BoundLiteralExpression> _items = [];
    public IReadOnlyList<BoundLiteralExpression> Items => _items;
    internal void Add(BoundLiteralExpression item) => _items.Add(item);
}

public sealed class BoundDataStatement(TextLocation location, BoundNodeKind kind, BoundDataTable table, IReadOnlyList<BoundExpression> targets) : BoundStatement(location)
{
    public override BoundNodeKind Kind { get; } = kind;
    public BoundDataTable Table { get; } = table;
    public IReadOnlyList<BoundExpression> Targets { get; } = targets;
}
