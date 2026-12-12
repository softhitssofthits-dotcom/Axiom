using Axiom.Core;
using Axiom.Syntax;

namespace Axiom.Parsing;

public sealed partial class Parser
{
    // One expression, never a program or a statement list.
    public static ExpressionSyntax ParseDebugExpression(string text, out DiagnosticBag diagnostics)
    {
        var parser = new Parser(text);
        var expression = parser.ParseExpression();
        if (parser.Current.Kind != SyntaxKind.EndOfFileToken)
            parser.ReportUnexpectedToken(parser.Current, "Ожидался конец выражения");
        diagnostics = parser.Diagnostics;
        return expression;
    }
}
