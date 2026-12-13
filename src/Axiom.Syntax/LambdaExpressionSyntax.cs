namespace Axiom.Syntax;

public sealed class LambdaExpressionSyntax(
    SyntaxToken functionKeyword, SyntaxToken openParenToken,
    IReadOnlyList<ParameterSyntax> parameters, IReadOnlyList<SyntaxToken> commaTokens,
    SyntaxToken closeParenToken, SyntaxToken asKeyword, TypeSyntax returnType,
    SyntaxToken arrowToken, ExpressionSyntax body) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LambdaExpression;
    public SyntaxToken FunctionKeyword { get; } = functionKeyword;
    public SyntaxToken OpenParenToken { get; } = openParenToken;
    public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;
    public IReadOnlyList<SyntaxToken> CommaTokens { get; } = commaTokens;
    public SyntaxToken CloseParenToken { get; } = closeParenToken;
    public SyntaxToken AsKeyword { get; } = asKeyword;
    public TypeSyntax ReturnType { get; } = returnType;
    public SyntaxToken ArrowToken { get; } = arrowToken;
    public ExpressionSyntax Body { get; } = body;
}
