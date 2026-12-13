namespace Axiom.Syntax;

public sealed class DataReadRestoreSyntax(SyntaxKind kind, SyntaxToken keyword, IReadOnlyList<ExpressionSyntax> items, IReadOnlyList<SyntaxToken> commas) : StatementSyntax
{
    public override SyntaxKind Kind { get; } = kind;
    public SyntaxToken Keyword { get; } = keyword;
    public IReadOnlyList<ExpressionSyntax> Items { get; } = items;
    public IReadOnlyList<SyntaxToken> Commas { get; } = commas;
}
