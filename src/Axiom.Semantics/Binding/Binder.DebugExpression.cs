using Axiom.Core;
using Axiom.Syntax;

namespace Axiom.Semantics;

public sealed partial class Binder
{
    public static BoundExpression BindDebugExpression(ExpressionSyntax expression,
        IEnumerable<VariableSymbol> variables, out DiagnosticBag diagnostics)
    {
        var binder = new Binder { _usesSquareArraySyntax = true };
        foreach (var variable in variables)
            if (!binder._scope.TryDeclareVariable(variable))
                throw new ArgumentException("Duplicate debugger variable.", nameof(variables));
        var result = binder.BindExpression(expression);
        diagnostics = binder.Diagnostics;
        return result;
    }
}
