using Axiom.Core;
using Axiom.Syntax;

namespace Axiom.Semantics;

public sealed partial class Binder
{
    private readonly BoundDataTable _dataTable = new();

    private BoundStatement BindDataReadRestore(DataReadRestoreSyntax syntax)
    {
        var location = syntax.Keyword.Location;
        if (syntax.Kind == SyntaxKind.DataStatement)
        {
            if (_currentFunction is not null || _scope != _globalScope)
                Report(DiagnosticCodes.TypeMismatch, "DATA допустим только на верхнем уровне модуля.", location);
            foreach (var item in syntax.Items)
            {
                BoundExpression? value = item switch
                {
                    LiteralExpressionSyntax literal => BindLiteralExpression(literal),
                    UnaryExpressionSyntax { Operand: LiteralExpressionSyntax literal, OperatorToken.Kind: SyntaxKind.PlusToken } => BindLiteralExpression(literal),
                    UnaryExpressionSyntax { Operand: LiteralExpressionSyntax, OperatorToken.Kind: SyntaxKind.MinusToken } unary => BindUnaryExpression(unary),
                    _ => null
                };
                if (value is BoundLiteralExpression bound && IsDataScalar(bound.Type)
                    && (item is not UnaryExpressionSyntax || IsNumeric(bound.Type)))
                    _dataTable.Add(bound);
                else
                    Report(DiagnosticCodes.TypeMismatch, "DATA требует скалярные литералы, а не вычисляемые выражения.", GetLocation(item));
            }
            return new BoundDataStatement(location, BoundNodeKind.DataStatement, _dataTable, []);
        }

        if (syntax.Kind == SyntaxKind.RestoreStatement)
            return new BoundDataStatement(location, BoundNodeKind.RestoreStatement, _dataTable, []);

        var targets = new List<BoundExpression>();
        foreach (var item in syntax.Items)
        {
            var target = BindAssignableTarget(item, reportInvalidTarget: true);
            var variable = TryGetAssignedVariable(target);
            if (variable?.IsReadOnly == true)
                ReportAssignToConst(variable.Name, GetLocation(item));
            if (target.Type != TypeSymbol.Error && (!IsDataScalar(target.Type)
                || variable is null || target is not (BoundVariableExpression or BoundArrayAccessExpression or BoundFieldAccessExpression)))
                Report(DiagnosticCodes.TypeMismatch, "READ требует изменяемую скалярную переменную, элемент массива или поле TYPE.", GetLocation(item));
            targets.Add(target);
        }
        return new BoundDataStatement(location, BoundNodeKind.ReadStatement, _dataTable, targets);
    }

    private static bool IsDataScalar(TypeSymbol type) => IsNumeric(type) || type == TypeSymbol.String
        || type == TypeSymbol.Boolean || type == TypeSymbol.Date || type == TypeSymbol.Time
        || type == TypeSymbol.DateTime || type == TypeSymbol.UtcDateTime;
}
