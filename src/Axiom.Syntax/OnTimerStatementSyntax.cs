namespace Axiom.Syntax;

public sealed class OnTimerStatementSyntax(
    SyntaxToken onKeyword, SyntaxToken timerIdentifier, SyntaxToken openParenToken,
    ExpressionSyntax intervalExpression, SyntaxToken closeParenToken,
    SyntaxToken commaToken, SyntaxToken actionToken) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.OnTimerStatement;
    public SyntaxToken OnKeyword { get; } = onKeyword;
    public SyntaxToken TimerIdentifier { get; } = timerIdentifier;
    public SyntaxToken OpenParenToken { get; } = openParenToken;
    public ExpressionSyntax IntervalExpression { get; } = intervalExpression;
    public SyntaxToken CloseParenToken { get; } = closeParenToken;
    public SyntaxToken CommaToken { get; } = commaToken;
    public SyntaxToken ActionToken { get; } = actionToken;
    public bool DisablesHandler => ActionToken.Kind == SyntaxKind.OffKeyword;
    public bool PausesHandler => ActionToken.Kind == SyntaxKind.StopKeyword;
    public bool ResumesHandler => ActionToken.Kind == SyntaxKind.OnKeyword;
}
