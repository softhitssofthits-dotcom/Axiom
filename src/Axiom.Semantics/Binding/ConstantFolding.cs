using Axiom.Syntax;

namespace Axiom.Semantics;

/// <summary>Общие правила свёртки типизированных скалярных операций.</summary>
public static class ConstantFolding
{
    public static bool TryFoldUnary(SyntaxKind operatorKind, object? operandValue, TypeSymbol operandType, out object? result)
    {
        result = null;

        if (operandValue is null)
        {
            return false;
        }

        try
        {
            if (operatorKind == SyntaxKind.MinusToken)
            {
                if (operandType == TypeSymbol.Integer)
                {
                    result = checked(-(int)operandValue);
                    return true;
                }

                if (operandType == TypeSymbol.Long)
                {
                    result = checked(-(long)operandValue);
                    return true;
                }

                if (operandType == TypeSymbol.Double)
                {
                    var value = -(double)operandValue;
                    if (double.IsFinite(value))
                    {
                        result = value;
                        return true;
                    }

                    return false;
                }

                if (operandType == TypeSymbol.Decimal)
                {
                    result = checked(-(decimal)operandValue);
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.NotKeyword)
            {
                if (operandType == TypeSymbol.Boolean)
                {
                    result = !(bool)operandValue;
                    return true;
                }

                if (operandType == TypeSymbol.Integer)
                {
                    result = ~(int)operandValue;
                    return true;
                }

                if (operandType == TypeSymbol.Long)
                {
                    result = ~(long)operandValue;
                    return true;
                }
            }
        }
        catch (OverflowException)
        {
        }

        return false;
    }

    public static bool TryFoldBinary(
        SyntaxKind operatorKind,
        object? leftValue, TypeSymbol leftType,
        object? rightValue, TypeSymbol rightType,
        TypeSymbol resultType,
        out object? result)
    {
        result = null;

        if (leftValue is null || rightValue is null)
        {
            return false;
        }

        try
        {
            if (operatorKind == SyntaxKind.PlusToken)
            {
                if (leftType == TypeSymbol.Integer && rightType == TypeSymbol.Integer)
                {
                    result = checked((int)leftValue + (int)rightValue);
                    return true;
                }

                if (leftType == TypeSymbol.Long && rightType == TypeSymbol.Long)
                {
                    result = checked((long)leftValue + (long)rightValue);
                    return true;
                }

                if (leftType == TypeSymbol.Double && rightType == TypeSymbol.Double)
                {
                    var value = (double)leftValue + (double)rightValue;
                    if (double.IsFinite(value))
                    {
                        result = value;
                        return true;
                    }

                    return false;
                }

                if (leftType == TypeSymbol.Decimal && rightType == TypeSymbol.Decimal)
                {
                    result = checked((decimal)leftValue + (decimal)rightValue);
                    return true;
                }

                if (leftType == TypeSymbol.String && rightType == TypeSymbol.String)
                {
                    result = (string)leftValue + (string)rightValue;
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.MinusToken)
            {
                if (leftType == TypeSymbol.Integer && rightType == TypeSymbol.Integer)
                {
                    result = checked((int)leftValue - (int)rightValue);
                    return true;
                }

                if (leftType == TypeSymbol.Long && rightType == TypeSymbol.Long)
                {
                    result = checked((long)leftValue - (long)rightValue);
                    return true;
                }

                if (leftType == TypeSymbol.Double && rightType == TypeSymbol.Double)
                {
                    var value = (double)leftValue - (double)rightValue;
                    if (double.IsFinite(value))
                    {
                        result = value;
                        return true;
                    }

                    return false;
                }

                if (leftType == TypeSymbol.Decimal && rightType == TypeSymbol.Decimal)
                {
                    result = checked((decimal)leftValue - (decimal)rightValue);
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.StarToken)
            {
                if (leftType == TypeSymbol.Integer && rightType == TypeSymbol.Integer)
                {
                    result = checked((int)leftValue * (int)rightValue);
                    return true;
                }

                if (leftType == TypeSymbol.Long && rightType == TypeSymbol.Long)
                {
                    result = checked((long)leftValue * (long)rightValue);
                    return true;
                }

                if (leftType == TypeSymbol.Double && rightType == TypeSymbol.Double)
                {
                    var value = (double)leftValue * (double)rightValue;
                    if (double.IsFinite(value))
                    {
                        result = value;
                        return true;
                    }

                    return false;
                }

                if (leftType == TypeSymbol.Decimal && rightType == TypeSymbol.Decimal)
                {
                    result = checked((decimal)leftValue * (decimal)rightValue);
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.SlashToken)
            {
                if (leftType == TypeSymbol.Double && rightType == TypeSymbol.Double)
                {
                    var divisor = (double)rightValue;
                    if (divisor == 0d)
                    {
                        return false;
                    }

                    var value = (double)leftValue / divisor;
                    if (double.IsFinite(value))
                    {
                        result = value;
                        return true;
                    }

                    return false;
                }

                if (leftType == TypeSymbol.Decimal && rightType == TypeSymbol.Decimal)
                {
                    var divisor = (decimal)rightValue;
                    if (divisor == 0m)
                    {
                        return false;
                    }

                    result = (decimal)leftValue / divisor;
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.AmpersandToken)
            {
                if (leftType == TypeSymbol.String && rightType == TypeSymbol.String)
                {
                    result = (string)leftValue + (string)rightValue;
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.EqualsToken)
            {
                if (leftType == TypeSymbol.Integer && rightType == TypeSymbol.Integer)
                {
                    result = (int)leftValue == (int)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.Long && rightType == TypeSymbol.Long)
                {
                    result = (long)leftValue == (long)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.Boolean && rightType == TypeSymbol.Boolean)
                {
                    result = (bool)leftValue == (bool)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.String && rightType == TypeSymbol.String)
                {
                    result = string.Equals((string)leftValue, (string)rightValue, StringComparison.Ordinal);
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.NotEqualsToken)
            {
                if (leftType == TypeSymbol.Integer && rightType == TypeSymbol.Integer)
                {
                    result = (int)leftValue != (int)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.Long && rightType == TypeSymbol.Long)
                {
                    result = (long)leftValue != (long)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.Boolean && rightType == TypeSymbol.Boolean)
                {
                    result = (bool)leftValue != (bool)rightValue;
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.AndKeyword)
            {
                if (leftType == TypeSymbol.Boolean && rightType == TypeSymbol.Boolean)
                {
                    result = (bool)leftValue && (bool)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.Integer && rightType == TypeSymbol.Integer)
                {
                    result = (int)leftValue & (int)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.Long && rightType == TypeSymbol.Long)
                {
                    result = (long)leftValue & (long)rightValue;
                    return true;
                }
            }

            if (operatorKind == SyntaxKind.OrKeyword)
            {
                if (leftType == TypeSymbol.Boolean && rightType == TypeSymbol.Boolean)
                {
                    result = (bool)leftValue || (bool)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.Integer && rightType == TypeSymbol.Integer)
                {
                    result = (int)leftValue | (int)rightValue;
                    return true;
                }

                if (leftType == TypeSymbol.Long && rightType == TypeSymbol.Long)
                {
                    result = (long)leftValue | (long)rightValue;
                    return true;
                }
            }
        }
        catch (OverflowException)
        {
        }
        catch (DivideByZeroException)
        {
        }

        return false;
    }

    // Дополнительные скалярные операции для обязательной свёртки
    // значений по умолчанию. Обычная оптимизация lowering не меняет
    // ранее установленную политику свёртки этих инструкций.
    public static bool TryFoldAdditionalScalarBinary(SyntaxKind kind, object? left, object? right, out object? result)
    {
        result = null;
        try
        {
            if (kind is SyntaxKind.BackslashToken or SyntaxKind.ModKeyword)
            {
                result = (left, right) switch
                {
                    (int a, int b) when b != 0 => kind == SyntaxKind.ModKeyword
                        ? (object)checked(a % b) : checked(a / b),
                    (long a, long b) when b != 0 => kind == SyntaxKind.ModKeyword
                        ? (object)checked(a % b) : checked(a / b),
                    _ => null
                };
            }
            else if (kind == SyntaxKind.CaretToken && left is double a && right is double b)
            {
                if (a < 0 && !double.IsInteger(b)) return false;
                var power = Math.Pow(a, b);
                if (double.IsFinite(power)) result = power;
            }
            else if (kind is SyntaxKind.XorKeyword or SyntaxKind.EqvKeyword or SyntaxKind.ImpKeyword)
            {
                result = (left, right) switch
                {
                    (int x, int y) => kind switch
                    {
                        SyntaxKind.XorKeyword => (object)(x ^ y),
                        SyntaxKind.EqvKeyword => ~(x ^ y),
                        _ => ~x | y
                    },
                    (long x, long y) => kind switch
                    {
                        SyntaxKind.XorKeyword => (object)(x ^ y),
                        SyntaxKind.EqvKeyword => ~(x ^ y),
                        _ => ~x | y
                    },
                    (bool x, bool y) => kind switch
                    {
                        SyntaxKind.XorKeyword => (object)(x ^ y),
                        SyntaxKind.EqvKeyword => x == y,
                        _ => !x || y
                    },
                    _ => null
                };
            }
            else if (kind is SyntaxKind.LessLessToken or SyntaxKind.GreaterGreaterToken)
            {
                var count = right switch { int n => (long)n, long n => n, _ => -1L };
                if (count is < 0 or > 63) return false;
                result = left switch
                {
                    int n => kind == SyntaxKind.LessLessToken ? (object)(n << (int)count) : n >> (int)count,
                    long n => kind == SyntaxKind.LessLessToken ? (object)(n << (int)count) : n >> (int)count,
                    _ => null
                };
            }
            else if (kind is SyntaxKind.EqualsToken or SyntaxKind.NotEqualsToken
                     or SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken
                     or SyntaxKind.GreaterToken or SyntaxKind.GreaterOrEqualsToken)
            {
                int? comparison = (left, right) switch
                {
                    (int x, int y) => x.CompareTo(y),
                    (long x, long y) => x.CompareTo(y),
                    (double x, double y) => x.CompareTo(y),
                    (decimal x, decimal y) => x.CompareTo(y),
                    (string x, string y) => string.CompareOrdinal(x, y),
                    (DateOnly x, DateOnly y) => x.CompareTo(y),
                    (TimeOnly x, TimeOnly y) => x.CompareTo(y),
                    (DateTime x, DateTime y) => x.CompareTo(y),
                    _ => null
                };
                if (comparison is int cmp)
                {
                    result = kind switch
                    {
                        SyntaxKind.EqualsToken => cmp == 0,
                        SyntaxKind.NotEqualsToken => cmp != 0,
                        SyntaxKind.LessToken => cmp < 0,
                        SyntaxKind.LessOrEqualsToken => cmp <= 0,
                        SyntaxKind.GreaterToken => cmp > 0,
                        _ => cmp >= 0
                    };
                }
            }
        }
        catch (ArithmeticException)
        {
            return false;
        }
        return result is not null;
    }

    public static bool TryFoldConversion(object? value, TypeSymbol fromType, TypeSymbol toType, out object? result)
    {
        result = null;

        if (value is null)
        {
            return false;
        }

        try
        {
            if (fromType == TypeSymbol.Integer)
            {
                var intValue = (int)value;

                if (toType == TypeSymbol.Long)
                {
                    result = (long)intValue;
                    return true;
                }

                if (toType == TypeSymbol.Double)
                {
                    result = (double)intValue;
                    return true;
                }

                if (toType == TypeSymbol.Decimal)
                {
                    result = (decimal)intValue;
                    return true;
                }

                if (toType == TypeSymbol.String)
                {
                    result = intValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                }
            }

            if (fromType == TypeSymbol.Long)
            {
                var longValue = (long)value;

                if (toType == TypeSymbol.Integer)
                {
                    result = checked((int)longValue);
                    return true;
                }

                if (toType == TypeSymbol.Double)
                {
                    result = (double)longValue;
                    return true;
                }

                if (toType == TypeSymbol.Decimal)
                {
                    result = (decimal)longValue;
                    return true;
                }
            }

            if (fromType == TypeSymbol.Double)
            {
                var doubleValue = (double)value;

                if (toType == TypeSymbol.Integer)
                {
                    result = checked((int)doubleValue);
                    return true;
                }

                if (toType == TypeSymbol.Long)
                {
                    result = checked((long)doubleValue);
                    return true;
                }

                if (toType == TypeSymbol.Decimal)
                {
                    result = (decimal)doubleValue;
                    return true;
                }
            }

            if (fromType == TypeSymbol.Decimal)
            {
                var decimalValue = (decimal)value;

                if (toType == TypeSymbol.Integer)
                {
                    result = checked((int)decimalValue);
                    return true;
                }

                if (toType == TypeSymbol.Long)
                {
                    result = checked((long)decimalValue);
                    return true;
                }

                if (toType == TypeSymbol.Double)
                {
                    result = (double)decimalValue;
                    return true;
                }
            }

            if (fromType == TypeSymbol.String && toType == TypeSymbol.Integer)
            {
                if (int.TryParse((string)value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    result = parsed;
                    return true;
                }

                return false;
            }

            if (fromType == TypeSymbol.String && toType == TypeSymbol.Long)
            {
                if (long.TryParse((string)value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    result = parsed;
                    return true;
                }

                return false;
            }

            if (fromType == TypeSymbol.String && toType == TypeSymbol.Double)
            {
                if (double.TryParse((string)value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    result = parsed;
                    return true;
                }

                return false;
            }
        }
        catch (OverflowException)
        {
        }
        catch (FormatException)
        {
        }

        return false;
    }
}
