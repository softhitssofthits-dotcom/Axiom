using Axiom.Syntax;

namespace Axiom.Semantics;

public sealed partial class Binder
{
    // Проверяем всю форму до связывания: никаких ссылок на переменные,
    // пользовательских вызовов и скрытых эффектов даже в недостижимой ветви.
    private static bool IsParameterDefaultExpression(ExpressionSyntax syntax) => syntax switch
    {
        LiteralExpressionSyntax => true,
        ParenthesizedExpressionSyntax p => IsParameterDefaultExpression(p.Expression),
        UnaryExpressionSyntax u => IsParameterDefaultExpression(u.Operand),
        BinaryExpressionSyntax b => IsParameterDefaultExpression(b.Left) && IsParameterDefaultExpression(b.Right),
        CallExpressionSyntax { Target: NameExpressionSyntax name } call
            => IsDefaultBuiltinName(name.IdentifierToken.Text) && call.Arguments.All(IsParameterDefaultExpression),
        _ => false
    };

    private static bool IsDefaultBuiltinName(string name) =>
        name.ToUpperInvariant() is "ABS" or "SGN" or "SIN" or "COS" or "SQR";

    private static bool TryEvaluateParameterDefault(BoundExpression expression, out object? value)
    {
        value = null;
        switch (expression)
        {
            case BoundLiteralExpression literal:
                value = literal.Value;
                break;
            case BoundUnaryExpression unary:
                if (!TryEvaluateParameterDefault(unary.Operand, out var operand)
                    || !ConstantFolding.TryFoldUnary(unary.OperatorKind, operand, unary.Operand.Type, out value))
                    return false;
                break;
            case BoundBinaryExpression binary:
                if (!TryEvaluateParameterDefault(binary.Left, out var left))
                    return false;
                if (binary.OperatorKind == SyntaxKind.AndAlsoKeyword && left is false
                    || binary.OperatorKind == SyntaxKind.OrElseKeyword && left is true)
                {
                    value = left;
                    break;
                }
                if (!TryEvaluateParameterDefault(binary.Right, out var right))
                    return false;
                var kind = binary.OperatorKind switch
                {
                    SyntaxKind.AndAlsoKeyword => SyntaxKind.AndKeyword,
                    SyntaxKind.OrElseKeyword => SyntaxKind.OrKeyword,
                    _ => binary.OperatorKind
                };
                if (!ConstantFolding.TryFoldBinary(kind, left, binary.Left.Type, right, binary.Right.Type, binary.Type, out value)
                    && !ConstantFolding.TryFoldAdditionalScalarBinary(kind, left, right, out value))
                    return false;
                break;
            case BoundConversionExpression conversion:
                if (!TryEvaluateParameterDefault(conversion.Expression, out var raw) || raw is null)
                    return false;
                // Сохраняем договор типизированных полей для числовых и временных литералов.
                if (!TryEvaluateConstantFieldDefault(new BoundConversionExpression(conversion.Location,
                        conversion.Type, new BoundLiteralExpression(conversion.Location, raw, conversion.Expression.Type)),
                        conversion.Type, out value))
                    return false;
                break;
            case BoundCallExpression { Target: BoundFunctionExpression target, Arguments.Count: 1 } call
                when target.Function.IsBuiltIn:
                if (!TryEvaluateParameterDefault(call.Arguments[0], out var argument)
                    || !TryFoldDefaultBuiltin(target.Function.BuiltinId, argument, out value))
                    return false;
                break;
            default:
                return false;
        }
        return value is not null && (value is not double number || double.IsFinite(number));
    }

    private static bool TryFoldDefaultBuiltin(BuiltinFunctionId? id, object? argument, out object? value)
    {
        value = null;
        try
        {
            // Ограниченный белый список: те же Math/decimal операции, что и VM.
            value = (id, argument) switch
            {
                (BuiltinFunctionId.Abs, int n) => (object)Math.Abs(n),
                (BuiltinFunctionId.Abs, long n) => (object)Math.Abs(n),
                (BuiltinFunctionId.Abs, decimal n) => (object)decimal.Abs(n),
                (BuiltinFunctionId.Abs, double n) => (object)Math.Abs(n),
                (BuiltinFunctionId.Sgn, int n) => (object)Math.Sign(n),
                (BuiltinFunctionId.Sgn, long n) => (object)Math.Sign(n),
                (BuiltinFunctionId.Sgn, decimal n) => (object)Math.Sign(n),
                (BuiltinFunctionId.Sgn, double n) => (object)Math.Sign(n),
                (BuiltinFunctionId.Sin, double n) => (object)Math.Sin(n),
                (BuiltinFunctionId.Cos, double n) => (object)Math.Cos(n),
                (BuiltinFunctionId.Sqr, double n) when n >= 0 => (object)Math.Sqrt(n),
                _ => null
            };
        }
        catch (ArithmeticException)
        {
            return false;
        }
        return value is not null;
    }
}
