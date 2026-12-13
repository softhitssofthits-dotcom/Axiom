using Axiom.Core;

namespace Axiom.Semantics;

public sealed class BoundOnTimerStatement(TextLocation location, BoundExpression intervalExpression,
    BoundFunctionExpression? handlerExpression, BoundOnKeyActionKind actionKind) : BoundStatement(location)
{
    public override BoundNodeKind Kind => BoundNodeKind.OnTimerStatement;
    public BoundExpression IntervalExpression { get; } = intervalExpression;
    public BoundFunctionExpression? HandlerExpression { get; } = handlerExpression;
    public BoundOnKeyActionKind ActionKind { get; } = actionKind;
}
