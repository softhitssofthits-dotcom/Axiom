using Axiom.Core;
using System.Globalization;
using Axiom.Syntax;

namespace Axiom.Semantics;

public sealed partial class Binder
{
    /// <summary>
    /// Связывает выражение. <paramref name="requireValue"/> отделяет позицию
    /// значения от позиции оператора: вызов процедуры допустим отдельным
    /// оператором, но не является значением в присваивании, аргументе,
    /// инициализаторе, условии, RETURN или PRINT.
    /// </summary>
    private BoundExpression BindExpression(
        ExpressionSyntax expression,
        TypeSymbol? expectedType = null,
        bool requireValue = true)
    {
        var boundExpression = expression switch
        {
            LambdaExpressionSyntax lambda => BindLambdaExpression(lambda),
            TupleExpressionSyntax tuple => BindTupleExpression(tuple, expectedType),
            LiteralExpressionSyntax literalExpression => BindLiteralExpression(literalExpression),
            NameExpressionSyntax nameExpression => BindNameExpression(nameExpression),
            UnaryExpressionSyntax unaryExpression => BindUnaryExpression(unaryExpression),
            BinaryExpressionSyntax binaryExpression => BindBinaryExpression(binaryExpression),
            RangeExpressionSyntax rangeExpression => BindRangeExpression(rangeExpression, reportInvalidStandaloneUse: true),
            StepDirectionArgumentExpressionSyntax stepDirection => BindStepDirectionArgumentExpression(stepDirection),
            // Скобки и именованный аргумент — оболочка: требование значения
            // относится ко всему выражению и проверяется один раз снаружи.
            ParenthesizedExpressionSyntax parenthesizedExpression => BindExpression(parenthesizedExpression.Expression, expectedType, requireValue: false),
            NamedArgumentExpressionSyntax namedArgumentExpression => BindExpression(namedArgumentExpression.Expression, expectedType, requireValue: false),
            CallExpressionSyntax callExpression => BindCallExpression(callExpression),
            ArrayAccessExpressionSyntax arrayAccessExpression => BindSquareArrayAccessExpression(arrayAccessExpression),
            ArrayLiteralExpressionSyntax arrayLiteralExpression => BindArrayLiteralExpression(arrayLiteralExpression, expectedType),
            SetConstructorExpressionSyntax setConstructorExpression => BindStandaloneSetConstructorExpression(setConstructorExpression),
            FieldAccessExpressionSyntax fieldAccessExpression => BindFieldAccessExpression(fieldAccessExpression),
            InterpolatedStringExpressionSyntax interpolatedExpression => BindInterpolatedStringExpression(interpolatedExpression),
            ErrorExpressionSyntax errorExpression => new BoundErrorExpression(errorExpression.Token.Location),
            _ => throw new ArgumentOutOfRangeException(nameof(expression), expression, "Unsupported expression.")
        };

        // Вызов, не возвращающий значения, не может стоять в позиции значения.
        // Проверка идёт до согласования с ожидаемым типом, иначе тот же случай
        // давал бы ещё и несовместимость типов вместо одной причины отказа.
        if (requireValue && boundExpression.Type == TypeSymbol.Void)
        {
            ReportValueExpected(GetLocation(expression));
            return new BoundErrorExpression(GetLocation(expression));
        }

        // Литерал массива получает ожидаемый тип внутри собственного связывания:
        // приведение массива к массиву общей проверкой типов не выполняется.
        // Скалярный ожидаемый тип этой ветке не подчиняется: массив не может быть
        // его значением, и пропуск проверки переносил бы ошибку в валидатор.
        if (expression is ArrayLiteralExpressionSyntax)
        {
            if (expectedType is null
                || expectedType == TypeSymbol.Error
                || expectedType is ArrayTypeSymbol
                || boundExpression.Type == TypeSymbol.Error)
            {
                return boundExpression;
            }

            ReportTypeMismatch(boundExpression.Type, expectedType, GetLocation(expression));
            return new BoundErrorExpression(GetLocation(expression));
        }

        if (expectedType is null || expectedType == TypeSymbol.Error)
        {
            return boundExpression;
        }

        return ApplyExpectedType(expression, boundExpression, expectedType);
    }

    private BoundExpression ApplyExpectedType(
        ExpressionSyntax syntax,
        BoundExpression boundExpression,
        TypeSymbol expectedType)
    {
        if (boundExpression.Type == TypeSymbol.Error || boundExpression.Type == expectedType)
        {
            return boundExpression;
        }

        if (syntax is ArrayLiteralExpressionSyntax arrayLiteral && expectedType is ArrayTypeSymbol expectedArrayType)
        {
            return BindArrayLiteralExpression(arrayLiteral, expectedArrayType);
        }

        if (TryReportLossyTemporalConversion(syntax, boundExpression, expectedType))
        {
            return new BoundErrorExpression(GetLocation(syntax));
        }

        if (TryConvertConstant(syntax, boundExpression, expectedType, out var convertedConstant))
        {
            return convertedConstant;
        }

        if (CanConvert(boundExpression.Type, expectedType))
        {
            return new BoundConversionExpression(boundExpression.Location, expectedType, boundExpression);
        }

        if (expectedType is FunctionTypeSymbol
            && TryReportFunctionReferenceNote(boundExpression, expectedType, GetLocation(syntax)))
        {
            return new BoundErrorExpression(GetLocation(syntax));
        }

        ReportTypeMismatch(boundExpression.Type, expectedType, GetLocation(syntax));
        return new BoundErrorExpression(GetLocation(syntax));
    }

    private BoundExpression BindLiteralExpression(LiteralExpressionSyntax expression)
    {
        var type = expression.LiteralToken.Kind switch
        {
            SyntaxKind.IntegerLiteralToken => TypeSymbol.Integer,
            SyntaxKind.LongLiteralToken => TypeSymbol.Long,
            SyntaxKind.DoubleLiteralToken => TypeSymbol.Double,
            SyntaxKind.StringLiteralToken => TypeSymbol.String,
            SyntaxKind.BooleanLiteralToken => TypeSymbol.Boolean,
            _ => TypeSymbol.Error
        };

        return new BoundLiteralExpression(expression.LiteralToken.Location, expression.LiteralToken.Value, type);
    }

    /// <summary>
    /// Литерал массива, возможно заключённый в скобки. Ожидаемый тип нужно
    /// передавать до первого связывания: пустой набор не получает тип задним
    /// числом, а повторное связывание не удаляет уже выданную ошибку.
    /// </summary>
    private static ArrayLiteralExpressionSyntax? FindArrayLiteral(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ArrayLiteralExpressionSyntax literal:
                    return literal;
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// Строковое значение, известное при проверке программы. Принимается
    /// непосредственный литерал и строковая константа; вычисляемое выражение
    /// здесь не подходит, потому что проверка идёт до запуска.
    /// </summary>
    private string? TryResolveConstantStringName(BoundExpression expression)
    {
        switch (expression)
        {
            case BoundLiteralExpression literal when literal.Type == TypeSymbol.String:
                return literal.Value as string;

            case BoundVariableExpression variable when variable.Variable.IsReadOnly:
                return _boundStringConstants.TryGetValue(variable.Variable, out var text) ? text : null;

            default:
                return null;
        }
    }

    // Литерал массива: [значение, значение, ...]. Тип элементов выводится общим
    // правилом числового расширения; пустой набор требует тип из контекста,
    // потому что выводить элемент не из чего.
    private BoundExpression BindArrayLiteralExpression(ArrayLiteralExpressionSyntax expression, TypeSymbol? expectedType)
    {
        var location = expression.OpenBracketToken.Location;
        var expectedArrayType = expectedType as ArrayTypeSymbol;

        if (expectedArrayType is { Rank: > 1 })
        {
            _diagnostics.Report(
                DiagnosticCodes.ArrayLiteralRankMismatch,
                $"Литерал массива создаёт только одномерный массив, а ожидается ранг {expectedArrayType.Rank}.",
                location);
            return new BoundErrorExpression(location);
        }

        if (expression.IsEmpty)
        {
            if (expectedArrayType is null)
            {
                _diagnostics.Report(
                    DiagnosticCodes.ArrayLiteralTypeUnknown,
                    "Пустой литерал массива требует известного типа элементов: укажите тип объявления или другой ожидаемый тип массива.",
                    location);
                return new BoundErrorExpression(location);
            }

            return new BoundArrayLiteralExpression(location, expectedArrayType, []);
        }

        var itemExpressions = expression.Items.Select(item => BindExpression(item)).ToList();
        var elementType = ResolveArrayLiteralElementType(itemExpressions, expression.Items, expectedArrayType?.ElementType, location);
        if (elementType == TypeSymbol.Error)
        {
            return new BoundErrorExpression(location);
        }

        var arrayType = ArrayTypeSymbol.Create(elementType);
        if (arrayType == TypeSymbol.Error)
        {
            return new BoundErrorExpression(location);
        }

        var items = new List<BoundExpression>(itemExpressions.Count);
        foreach (var item in itemExpressions)
        {
            items.Add(ApplyExpectedType(expression.Items[items.Count], item, elementType));
        }

        return new BoundArrayLiteralExpression(location, (ArrayTypeSymbol)arrayType, items);
    }

    private TypeSymbol ResolveArrayLiteralElementType(
        IReadOnlyList<BoundExpression> items,
        IReadOnlyList<ExpressionSyntax> itemSyntaxes,
        TypeSymbol? expectedElementType,
        TextLocation location)
    {
        // Заранее заданный тип элементов не расширяется: иначе переменная
        // INTEGER[] получала бы DOUBLE[] и несовместимость всплывала бы только
        // в валидаторе байт-кода.
        if (expectedElementType is not null && expectedElementType is not ArrayTypeSymbol)
        {
            for (var index = 0; index < items.Count; index++)
            {
                var item = items[index];
                if (item.Type == TypeSymbol.Error)
                {
                    return TypeSymbol.Error;
                }

                if (item.Type == expectedElementType
                    || CanConvert(item.Type, expectedElementType)
                    || TryParseLiteralTextAsType(itemSyntaxes[index], expectedElementType, out _))
                {
                    continue;
                }

                _diagnostics.Report(
                    DiagnosticCodes.InvalidArrayLiteralElement,
                    $"Элемент литерала массива имеет тип {item.Type.Name}, несовместимый с типом элементов {expectedElementType.Name}.",
                    GetLocation(itemSyntaxes[index]));
                return TypeSymbol.Error;
            }

            return expectedElementType;
        }

        var elementType = expectedElementType;

        foreach (var item in items)
        {
            if (item.Type == TypeSymbol.Error)
            {
                return TypeSymbol.Error;
            }

            if (elementType is null)
            {
                elementType = item.Type;
                continue;
            }

            if (item.Type == elementType)
            {
                continue;
            }

            if (IsNumeric(elementType) && IsNumeric(item.Type))
            {
                elementType = PromoteNumericType(elementType, item.Type);
                continue;
            }

            _diagnostics.Report(
                DiagnosticCodes.InvalidArrayLiteralElement,
                $"Элемент литерала массива имеет тип {item.Type.Name}, несовместимый с типом элементов {elementType.Name}.",
                location);
            return TypeSymbol.Error;
        }

        if (elementType is null || elementType is ArrayTypeSymbol)
        {
            _diagnostics.Report(
                DiagnosticCodes.InvalidArrayLiteralElement,
                "Элементом литерала массива не может быть массив. Вложенные массивы не поддерживаются.",
                location);
            return TypeSymbol.Error;
        }

        return elementType;
    }

    private BoundExpression BindInterpolatedStringExpression(InterpolatedStringExpressionSyntax expression)
    {
        var parts = new List<BoundInterpolatedStringPart>();

        foreach (var part in expression.Parts)
        {
            switch (part)
            {
                case InterpolatedStringTextPartSyntax textPart:
                    parts.Add(new BoundInterpolatedStringPart(
                        new BoundLiteralExpression(
                            textPart.TextToken.Location,
                            textPart.TextToken.Value as string ?? textPart.TextToken.Text,
                            TypeSymbol.String)));
                    break;

                case InterpolatedStringExpressionPartSyntax exprPart:
                    var boundExpr = BindExpression(exprPart.Expression);
                    if (boundExpr.Type is TupleTypeSymbol)
                        ReportTuple("Вставляйте в строку отдельные компоненты кортежа.", GetLocation(exprPart.Expression));

                    int? alignment = null;
                    if (exprPart.AlignmentToken is not null)
                    {
                        alignment = (int)(exprPart.AlignmentToken.Value ?? 0);
                    }

                    string? formatSpecifier = null;
                    if (exprPart.FormatSpecifierToken is not null)
                    {
                        formatSpecifier = exprPart.FormatSpecifierToken.Value as string
                            ?? exprPart.FormatSpecifierToken.Text.Trim();
                    }

                    parts.Add(new BoundInterpolatedStringPart(boundExpr, alignment, formatSpecifier));
                    break;
            }
        }

        return new BoundInterpolatedStringExpression(expression.StartToken.Location, parts);
    }

    private BoundExpression BindNameExpression(NameExpressionSyntax expression, bool allowArrayTarget = false)
    {
        if (_scope.TryLookupVariable(expression.IdentifierToken.Text, out var variable) && variable is not null)
        {
            _editorReferences?.Add(new(variable, expression.IdentifierToken.Location, false));
            if (_usesSquareArraySyntax && variable.IsArray && !allowArrayTarget)
            {
                ReportArrayNameRequiresBrackets(variable.Name, expression.IdentifierToken.Location);
                return new BoundErrorExpression(expression.IdentifierToken.Location);
            }

            return new BoundVariableExpression(expression.IdentifierToken.Location, variable);
        }

        if (TryBindPredefinedConstant(expression.IdentifierToken.Text, expression.IdentifierToken.Location, out var predefinedConstant))
        {
            var identifier = expression.IdentifierToken;
            _editorConstants?.Add(new EditorHoverInfo(identifier.Span.Start, identifier.Span.Length,
                identifier.Text, "constant", predefinedConstant.Type.Name));
            return predefinedConstant;
        }

        if (_scope.TryLookupFunction(expression.IdentifierToken.Text, out var function) && function is not null)
        {
            if (function.IsSub)
            {
                ReportProcedureCannotBeUsedAsValue(function.Name, expression.IdentifierToken.Location);
                return new BoundErrorExpression(expression.IdentifierToken.Location);
            }

            if (function.Parameters.Any(static parameter => parameter.IsByRef))
            {
                ReportUnsupportedByRefCallableValue(function.Name, expression.IdentifierToken.Location);
                return new BoundErrorExpression(expression.IdentifierToken.Location);
            }

            return new BoundFunctionExpression(expression.IdentifierToken.Location, function);
        }

        ReportUnknownName(expression.IdentifierToken.Text, expression.IdentifierToken.Location);
        return new BoundErrorExpression(expression.IdentifierToken.Location);
    }

    private BoundExpression BindUnaryExpression(UnaryExpressionSyntax expression)
    {
        var operand = BindExpression(expression.Operand);

        if (operand.Type == TypeSymbol.Error)
        {
            return new BoundErrorExpression(GetLocation(expression));
        }

        if (expression.OperatorToken.Kind == SyntaxKind.MinusToken
            && TryFoldNegatedLiteral(operand, expression.OperatorToken.Location, out var foldedLiteral))
        {
            return foldedLiteral;
        }

        return expression.OperatorToken.Kind switch
            {
            SyntaxKind.MinusToken when IsNumeric(operand.Type) => new BoundUnaryExpression(expression.OperatorToken.Location, expression.OperatorToken.Kind, operand, operand.Type),
            SyntaxKind.NotKeyword when operand.Type == TypeSymbol.Boolean => new BoundUnaryExpression(expression.OperatorToken.Location, expression.OperatorToken.Kind, operand, TypeSymbol.Boolean),
            SyntaxKind.NotKeyword when IsIntegral(operand.Type) => new BoundUnaryExpression(expression.OperatorToken.Location, expression.OperatorToken.Kind, operand, operand.Type),
            _ => ReportInvalidUnaryOperator(expression.OperatorToken.Kind, operand.Type, expression.OperatorToken.Location)
        };
    }

    private BoundExpression BindBinaryExpression(BinaryExpressionSyntax expression)
    {
        // IN связывается отдельно: правый операнд — конструктор набора,
        // множество или массив, а не обычное выражение.
        if (expression.OperatorToken.Kind == SyntaxKind.InKeyword)
        {
            return BindInExpression(expression);
        }

        var left = BindExpression(expression.Left);
        var right = BindExpression(expression.Right);

        if (left.Type == TypeSymbol.Error || right.Type == TypeSymbol.Error)
        {
            return new BoundErrorExpression(GetLocation(expression));
        }

        return expression.OperatorToken.Kind switch
        {
            SyntaxKind.AmpersandToken => BindStringConcatenationExpression(left, right, expression),
            SyntaxKind.PlusToken => BindPlusExpression(left, right, expression),
            SyntaxKind.MinusToken or SyntaxKind.StarToken => BindNumericBinaryExpression(left, right, expression, useFloatingPointResult: false),
            SyntaxKind.SlashToken => BindDivisionExpression(left, right, expression),
            SyntaxKind.CaretToken => BindPowerExpression(left, right, expression),
            SyntaxKind.BackslashToken or SyntaxKind.ModKeyword => BindIntegralBinaryExpression(left, right, expression),
            SyntaxKind.EqualsToken or SyntaxKind.NotEqualsToken or SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken or SyntaxKind.GreaterToken or SyntaxKind.GreaterOrEqualsToken
                => BindComparisonExpression(left, right, expression),
            SyntaxKind.AndAlsoKeyword or SyntaxKind.OrElseKeyword => BindShortCircuitExpression(left, right, expression),
            SyntaxKind.AndKeyword or SyntaxKind.OrKeyword or SyntaxKind.XorKeyword or SyntaxKind.EqvKeyword or SyntaxKind.ImpKeyword => BindLogicalExpression(left, right, expression),
            SyntaxKind.LessLessToken or SyntaxKind.GreaterGreaterToken => BindShiftExpression(left, right, expression),
            _ => ReportInvalidBinaryOperator(expression.OperatorToken.Kind, left.Type, right.Type, expression.OperatorToken.Location)
        };
    }

    private BoundExpression BindRangeExpression(RangeExpressionSyntax expression, bool reportInvalidStandaloneUse)
    {
        var lowerBound = BindNumericExpression(expression.LowerBound);
        var upperBound = BindNumericExpression(expression.UpperBound);

        if (reportInvalidStandaloneUse)
        {
            ReportInvalidRangeExpression(expression.ToKeyword.Location);
        }

        return new BoundArrayRangeExpression(expression.ToKeyword.Location, lowerBound, upperBound);
    }

    /// <summary>
    /// STEP как аргумент вызова разбирается парсером для любого вызова, но
    /// осмыслен только у сортировки массива записей. Здесь форма вне этого
    /// места получает диагностику, а связывание самой сортировки обрабатывает
    /// направление отдельно, не вызывая этот метод.
    /// </summary>
    private BoundExpression BindStepDirectionArgumentExpression(StepDirectionArgumentExpressionSyntax expression)
    {
        ReportInvalidSortDirection(expression.StepKeyword.Location, usedOutsideSort: true);
        return new BoundErrorExpression(expression.StepKeyword.Location);
    }

    private BoundExpression BindCondition(ExpressionSyntax expression)
    {
        var condition = BindExpression(expression);

        if (condition.Type == TypeSymbol.Error)
        {
            return condition;
        }

        if (condition.Type == TypeSymbol.Boolean)
        {
            return condition;
        }

        ReportInvalidCondition(condition.Type, GetLocation(expression));
        return new BoundErrorExpression(GetLocation(expression));
    }

    private BoundExpression BindNumericExpression(ExpressionSyntax expression)
    {
        var boundExpression = BindExpression(expression);

        if (boundExpression.Type == TypeSymbol.Error)
        {
            return boundExpression;
        }

        if (IsNumeric(boundExpression.Type))
        {
            return boundExpression;
        }

        ReportTypeMismatch(boundExpression.Type, TypeSymbol.Integer, GetLocation(expression));
        return new BoundErrorExpression(GetLocation(expression));
    }

    private BoundExpression BindPlusExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (left.Type == TypeSymbol.String && right.Type == TypeSymbol.String)
        {
            return new BoundBinaryExpression(syntax.OperatorToken.Location, left, syntax.OperatorToken.Kind, right, TypeSymbol.String);
        }

        return BindNumericBinaryExpression(left, right, syntax, useFloatingPointResult: false);
    }

    private BoundExpression BindStringConcatenationExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (!CanConcatenateAsString(left.Type) || !CanConcatenateAsString(right.Type))
        {
            return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
        }

        return new BoundBinaryExpression(syntax.OperatorToken.Location, left, syntax.OperatorToken.Kind, right, TypeSymbol.String);
    }

    private BoundExpression BindNumericBinaryExpression(
        BoundExpression left,
        BoundExpression right,
        BinaryExpressionSyntax syntax,
        bool useFloatingPointResult)
    {
        if (!IsNumeric(left.Type) || !IsNumeric(right.Type))
        {
            return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
        }

        var operandType = PromoteNumericType(left.Type, right.Type, useFloatingPointResult);
        var leftOperand = ApplyExpectedType(syntax.Left, left, operandType);
        var rightOperand = ApplyExpectedType(syntax.Right, right, operandType);
        var resultType = useFloatingPointResult ? TypeSymbol.Double : operandType;

        return new BoundBinaryExpression(syntax.OperatorToken.Location, leftOperand, syntax.OperatorToken.Kind, rightOperand, resultType);
    }

    private BoundExpression BindDivisionExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (!IsNumeric(left.Type) || !IsNumeric(right.Type))
        {
            return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
        }

        var operandType = left.Type == TypeSymbol.Double || right.Type == TypeSymbol.Double
            ? TypeSymbol.Double
            : left.Type == TypeSymbol.Decimal || right.Type == TypeSymbol.Decimal
                ? TypeSymbol.Decimal
                : TypeSymbol.Double;

        var leftOperand = ApplyExpectedType(syntax.Left, left, operandType);
        var rightOperand = ApplyExpectedType(syntax.Right, right, operandType);

        if (leftOperand.Type == TypeSymbol.Error || rightOperand.Type == TypeSymbol.Error)
        {
            return new BoundErrorExpression(syntax.OperatorToken.Location);
        }

        return new BoundBinaryExpression(syntax.OperatorToken.Location, leftOperand, syntax.OperatorToken.Kind, rightOperand, operandType);
    }

    private BoundExpression BindIntegralBinaryExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (!IsIntegral(left.Type) || !IsIntegral(right.Type))
        {
            return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
        }

        var operandType = PromoteNumericType(left.Type, right.Type);
        var leftOperand = ApplyExpectedType(syntax.Left, left, operandType);
        var rightOperand = ApplyExpectedType(syntax.Right, right, operandType);

        if (leftOperand.Type == TypeSymbol.Error || rightOperand.Type == TypeSymbol.Error)
        {
            return new BoundErrorExpression(syntax.OperatorToken.Location);
        }

        return new BoundBinaryExpression(syntax.OperatorToken.Location, leftOperand, syntax.OperatorToken.Kind, rightOperand, operandType);
    }

    private BoundExpression BindPowerExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (!IsNumeric(left.Type) || !IsNumeric(right.Type))
        {
            return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
        }

        var leftOperand = ConvertNumericExpressionToDouble(syntax.Left, left);
        var rightOperand = ConvertNumericExpressionToDouble(syntax.Right, right);

        if (leftOperand.Type == TypeSymbol.Error || rightOperand.Type == TypeSymbol.Error)
        {
            return new BoundErrorExpression(syntax.OperatorToken.Location);
        }

        return new BoundBinaryExpression(syntax.OperatorToken.Location, leftOperand, syntax.OperatorToken.Kind, rightOperand, TypeSymbol.Double);
    }

    private BoundExpression BindComparisonExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (IsNumeric(left.Type) && IsNumeric(right.Type))
        {
            var operandType = PromoteNumericType(left.Type, right.Type);

            var leftOperand = ApplyExpectedType(syntax.Left, left, operandType);
            var rightOperand = ApplyExpectedType(syntax.Right, right, operandType);
            return new BoundBinaryExpression(syntax.OperatorToken.Location, leftOperand, syntax.OperatorToken.Kind, rightOperand, TypeSymbol.Boolean);
        }

        var isEqualityOnly = syntax.OperatorToken.Kind is SyntaxKind.EqualsToken or SyntaxKind.NotEqualsToken;

        if (left.Type == right.Type && left.Type == TypeSymbol.String)
        {
            return new BoundBinaryExpression(syntax.OperatorToken.Location, left, syntax.OperatorToken.Kind, right, TypeSymbol.Boolean);
        }

        if (left.Type == right.Type && left.Type == TypeSymbol.Boolean && isEqualityOnly)
        {
            return new BoundBinaryExpression(syntax.OperatorToken.Location, left, syntax.OperatorToken.Kind, right, TypeSymbol.Boolean);
        }

        if (left.Type == right.Type
            && left.Type is UserDefinedTypeSymbol userDefinedType
            && isEqualityOnly)
        {
            if (!SupportsStructuralEquality(userDefinedType))
            {
                return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
            }

            return new BoundBinaryExpression(syntax.OperatorToken.Location, left, syntax.OperatorToken.Kind, right, TypeSymbol.Boolean);
        }

        if (IsTemporalComparisonOperand(left.Type, right.Type))
        {
            var comparisonType = ResolveTemporalComparisonType(left.Type, right.Type);

            if (comparisonType == TypeSymbol.Error)
            {
                return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
            }

            var leftOperand = BindExpression(syntax.Left, comparisonType);
            var rightOperand = BindExpression(syntax.Right, comparisonType);

            if (leftOperand.Type == TypeSymbol.Error || rightOperand.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression(syntax.OperatorToken.Location);
            }

            return new BoundBinaryExpression(syntax.OperatorToken.Location, leftOperand, syntax.OperatorToken.Kind, rightOperand, TypeSymbol.Boolean);
        }

        return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
    }

    private BoundExpression BindShortCircuitExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (left.Type != TypeSymbol.Boolean || right.Type != TypeSymbol.Boolean)
        {
            return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
        }

        return new BoundBinaryExpression(syntax.OperatorToken.Location, left, syntax.OperatorToken.Kind, right, TypeSymbol.Boolean);
    }

    private BoundExpression BindLogicalExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (left.Type == TypeSymbol.Boolean && right.Type == TypeSymbol.Boolean)
        {
            return new BoundBinaryExpression(syntax.OperatorToken.Location, left, syntax.OperatorToken.Kind, right, TypeSymbol.Boolean);
        }

        if (IsIntegral(left.Type) && IsIntegral(right.Type))
        {
            var operandType = PromoteNumericType(left.Type, right.Type);
            var leftOperand = ApplyExpectedType(syntax.Left, left, operandType);
            var rightOperand = ApplyExpectedType(syntax.Right, right, operandType);

            if (leftOperand.Type == TypeSymbol.Error || rightOperand.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression(syntax.OperatorToken.Location);
            }

            return new BoundBinaryExpression(syntax.OperatorToken.Location, leftOperand, syntax.OperatorToken.Kind, rightOperand, operandType);
        }

        return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
    }

    private BoundExpression BindShiftExpression(BoundExpression left, BoundExpression right, BinaryExpressionSyntax syntax)
    {
        if (!IsIntegral(left.Type) || !IsIntegral(right.Type))
        {
            return ReportInvalidBinaryOperator(syntax.OperatorToken.Kind, left.Type, right.Type, syntax.OperatorToken.Location);
        }

        return new BoundBinaryExpression(syntax.OperatorToken.Location, left, syntax.OperatorToken.Kind, right, left.Type);
    }

    private static BoundLiteralExpression CreateDefaultStepExpression(TextLocation location, TypeSymbol type)
    {
        if (type == TypeSymbol.Double)
        {
            return new BoundLiteralExpression(location, 1d, TypeSymbol.Double);
        }

        if (type == TypeSymbol.Decimal)
        {
            return new BoundLiteralExpression(location, 1m, TypeSymbol.Decimal);
        }

        if (type == TypeSymbol.Long)
        {
            return new BoundLiteralExpression(location, 1L, TypeSymbol.Long);
        }

        return new BoundLiteralExpression(location, 1, TypeSymbol.Integer);
    }

    private bool TryConvertConstant(ExpressionSyntax syntax, BoundExpression expression, TypeSymbol expectedType, out BoundExpression convertedExpression)
    {
        convertedExpression = expression;

        if (TryParseLiteralTextAsType(syntax, expectedType, out var constantValue))
        {
            convertedExpression = new BoundLiteralExpression(expression.Location, constantValue, expectedType);
            return true;
        }

        if (TryGetNumericLiteralText(syntax, out _)
            && (expectedType == TypeSymbol.Integer || expectedType == TypeSymbol.Long || expectedType == TypeSymbol.Decimal))
        {
            ReportConstantOutOfRange(expectedType, GetLocation(syntax));
            convertedExpression = new BoundErrorExpression(GetLocation(syntax));
            return true;
        }

        return false;
    }

    private static bool TryFoldNegatedLiteral(BoundExpression operand, TextLocation location, out BoundLiteralExpression literal)
    {
        if (operand is BoundLiteralExpression operandLiteral && operandLiteral.Value is not null)
        {
            if (operandLiteral.Type == TypeSymbol.Integer && operandLiteral.Value is int intValue)
            {
                literal = new BoundLiteralExpression(location, checked(-intValue), TypeSymbol.Integer);
                return true;
            }

            if (operandLiteral.Type == TypeSymbol.Long && operandLiteral.Value is long longValue)
            {
                literal = new BoundLiteralExpression(location, checked(-longValue), TypeSymbol.Long);
                return true;
            }

            if (operandLiteral.Type == TypeSymbol.Double && operandLiteral.Value is double doubleValue)
            {
                literal = new BoundLiteralExpression(location, -doubleValue, TypeSymbol.Double);
                return true;
            }

            if (operandLiteral.Type == TypeSymbol.Decimal && operandLiteral.Value is decimal decimalValue)
            {
                literal = new BoundLiteralExpression(location, checked(-decimalValue), TypeSymbol.Decimal);
                return true;
            }
        }

        literal = null!;
        return false;
    }

    private static BoundExpression ConvertNumericExpressionToDouble(ExpressionSyntax syntax, BoundExpression operand)
    {
        return operand.Type switch
        {
            var type when type == TypeSymbol.Double => operand,
            var type when type == TypeSymbol.Integer || type == TypeSymbol.Long || type == TypeSymbol.Decimal
                => new BoundConversionExpression(GetLocation(syntax), TypeSymbol.Double, operand),
            _ => new BoundErrorExpression(GetLocation(syntax))
        };
    }

    private bool TryResolveNumericBuiltinArgumentTypes(
        CallExpressionSyntax expression,
        IReadOnlyList<BoundExpression> rawArguments,
        BuiltinFunctionDescriptor descriptor,
        out IReadOnlyList<TypeSymbol> resolvedArgumentTypes)
    {
        switch (descriptor.OperandBindingPolicy)
        {
            case BuiltinOperandBindingPolicy.PreserveNumericArguments:
                resolvedArgumentTypes = rawArguments.Select(static argument => argument.Type).ToArray();
                return true;

            case BuiltinOperandBindingPolicy.ConvertNumericArgumentsToDouble:
                resolvedArgumentTypes = Enumerable.Repeat(TypeSymbol.Double, rawArguments.Count).ToArray();
                return true;

            case BuiltinOperandBindingPolicy.PromoteNumericArguments:
            {
                var promotedType = rawArguments[0].Type;

                for (var index = 1; index < rawArguments.Count; index++)
                {
                    promotedType = PromoteNumericType(promotedType, rawArguments[index].Type);
                }

                for (var index = 0; index < rawArguments.Count; index++)
                {
                    if (promotedType == TypeSymbol.Double && rawArguments[index].Type == TypeSymbol.Decimal)
                    {
                        ReportTypeMismatch(TypeSymbol.Decimal, TypeSymbol.Double, GetLocation(expression.Arguments[index]));
                        resolvedArgumentTypes = Array.Empty<TypeSymbol>();
                        return false;
                    }
                }

                resolvedArgumentTypes = Enumerable.Repeat(promotedType, rawArguments.Count).ToArray();
                return true;
            }

            default:
                resolvedArgumentTypes = descriptor.Parameters.Select(static parameter => parameter.Type).ToArray();
                return true;
        }
    }

    private IReadOnlyList<BoundExpression> RebindNumericBuiltinArguments(
        IReadOnlyList<ExpressionSyntax> argumentSyntax,
        IReadOnlyList<BoundExpression> rawArguments,
        IReadOnlyList<TypeSymbol> resolvedArgumentTypes,
        BuiltinFunctionDescriptor descriptor)
    {
        var reboundArguments = new List<BoundExpression>(rawArguments.Count);

        for (var index = 0; index < rawArguments.Count; index++)
        {
            var argument = rawArguments[index];
            var targetType = resolvedArgumentTypes[index];

            if (argument.Type == targetType)
            {
                reboundArguments.Add(argument);
                continue;
            }

            if (descriptor.OperandBindingPolicy == BuiltinOperandBindingPolicy.ConvertNumericArgumentsToDouble
                && targetType == TypeSymbol.Double)
            {
                reboundArguments.Add(new BoundConversionExpression(argument.Location, TypeSymbol.Double, argument));
                continue;
            }

            reboundArguments.Add(BindExpression(argumentSyntax[index], targetType));
        }

        return reboundArguments;
    }

    private static TypeSymbol ResolveNumericBuiltinReturnType(
        IReadOnlyList<BoundExpression> boundArguments,
        FunctionTypeSymbol functionType,
        BuiltinFunctionDescriptor descriptor)
    {
        return descriptor.ResultTypePolicy switch
        {
            BuiltinResultTypePolicy.SameAsFirstArgument when boundArguments.Count > 0 => boundArguments[0].Type,
            BuiltinResultTypePolicy.PromotedNumeric when boundArguments.Count > 0 => boundArguments[0].Type,
            BuiltinResultTypePolicy.Integer => TypeSymbol.Integer,
            BuiltinResultTypePolicy.Double => TypeSymbol.Double,
            BuiltinResultTypePolicy.String => TypeSymbol.String,
            _ => functionType.ReturnType
        };
    }
}
