using Axiom.Parsing;
using Axiom.Semantics;
using Axiom.Syntax;

namespace Axiom.Runtime;

public sealed record BytecodeDebugWatch(string? Type, string? Value, bool Truncated, string? Error);

public sealed partial class BytecodeVm
{
    internal const int DebugExpressionMaxLength = 512;
    private const int DebugExpressionMaxDepth = 32;
    private const int DebugExpressionMaxString = 4096;

    // This evaluator never dispatches bytecode or calls a user routine. Failures
    // are returned as debugger data, not recorded as program runtime errors.
    internal BytecodeDebugWatch EvaluateDebugWatch(int frameIndex, string expression)
    {
        if ((uint)frameIndex >= (uint)_callStack.Count)
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        try
        {
            var value = EvaluateDebugValue(frameIndex, expression);
            var row = InspectVariable("", value.Type, "watch", 0, () => value);
            if (row.Value is null)
                throw WatchError("Значение недоступно.");
            return new(row.Type, row.Value, row.Truncated, null);
        }
        catch (Exception exception) when (exception is ArgumentException or ArithmeticException
            or InvalidOperationException or ExpiredArrayViewException or IndexOutOfRangeException)
        {
            return new(null, null, false, exception is ExpiredArrayViewException
                ? "Представление массива недействительно." : exception.Message);
        }
    }

    private RuntimeValue EvaluateDebugValue(int frameIndex, string expression)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > DebugExpressionMaxLength
            || expression.IndexOfAny(['\r', '\n']) >= 0)
            throw WatchError("Введите одно выражение длиной до 512 символов.");

        var syntax = Parser.ParseDebugExpression(expression, out var parseDiagnostics);
        if (parseDiagnostics.Count != 0)
            throw WatchError(parseDiagnostics.First().Message);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectWatchNames(syntax, names, 0);
        var frame = _callStack.ElementAt(frameIndex);
        var bindings = new Dictionary<VariableSymbol, Func<RuntimeValue>>();
        foreach (var name in names)
        {
            var candidates = new List<(TypeSymbol Type, Func<RuntimeValue> Read)>();
            for (var index = 0; index < frame.Routine.LocalVariables.Count && index < frame.LocalCount; index++)
            {
                var variable = frame.Routine.LocalVariables[index];
                if (!name.Equals(variable.Name, StringComparison.OrdinalIgnoreCase))
                    continue;
                var slot = index;
                candidates.Add((variable.Type, () => frame.GetExistingLocalSlot(slot)?.Value
                    ?? frame.PeekUnsharedLocalForSnapshot(slot).Materialize()));
            }
            for (var index = 0; index < frame.Routine.CapturedVariables.Count && index < frame.Captures.Length; index++)
            {
                var variable = frame.Routine.CapturedVariables[index];
                if (!name.Equals(variable.Name, StringComparison.OrdinalIgnoreCase))
                    continue;
                var slot = index;
                candidates.Add((variable.Type, () => frame.Captures[slot].Value));
            }
            foreach (var global in _module.Globals)
                if (name.Equals(global.Name, StringComparison.OrdinalIgnoreCase))
                    candidates.Add((global.Type, () => _globalValuesBySlot[global.Slot].Materialize()));

            // Physical slot names are not yet a lexical scope map. Do not
            // silently pick an arbitrary slot when names are ambiguous.
            if (candidates.Count > 1)
                throw WatchError($"Неоднозначное имя: {name}.");
            if (candidates.Count == 1)
            {
                var candidate = candidates[0];
                bindings.Add(new VariableSymbol(name, candidate.Type, true, false), candidate.Read);
            }
        }

        var bound = Binder.BindDebugExpression(syntax, bindings.Keys, out var bindDiagnostics);
        if (bindDiagnostics.Count != 0)
            throw WatchError(bindDiagnostics.First().Message);
        ValidateWatchBound(bound, 0);
        return EvaluateWatchBound(bound, bindings);
    }

    private bool EvaluateBreakpointCondition(string condition, out string? error)
    {
        try
        {
            var value = EvaluateDebugValue(0, condition);
            if (value.Type != TypeSymbol.Boolean)
                throw WatchError("Условие точки останова должно иметь тип BOOLEAN.");
            error = null;
            return value.AsBoolean();
        }
        catch (Exception exception) when (exception is ArgumentException or ArithmeticException
            or InvalidOperationException or ExpiredArrayViewException or IndexOutOfRangeException)
        {
            error = exception is ExpiredArrayViewException
                ? "Представление массива недействительно." : exception.Message;
            return false;
        }
    }

    private static InvalidOperationException WatchError(string message) => new(message);

    private static void CollectWatchNames(ExpressionSyntax expression, HashSet<string> names, int depth)
    {
        if (depth > DebugExpressionMaxDepth)
            throw WatchError("Слишком глубокое выражение Watch.");
        switch (expression)
        {
            case LiteralExpressionSyntax:
                return;
            case NameExpressionSyntax name:
                names.Add(name.IdentifierToken.Text);
                return;
            case ParenthesizedExpressionSyntax parenthesized:
                CollectWatchNames(parenthesized.Expression, names, depth + 1);
                return;
            case UnaryExpressionSyntax unary:
                CollectWatchNames(unary.Operand, names, depth + 1);
                return;
            case BinaryExpressionSyntax binary when binary.OperatorToken.Kind != SyntaxKind.InKeyword:
                CollectWatchNames(binary.Left, names, depth + 1);
                CollectWatchNames(binary.Right, names, depth + 1);
                return;
            case FieldAccessExpressionSyntax field:
                CollectWatchNames(field.Target, names, depth + 1);
                return;
            case ArrayAccessExpressionSyntax array:
                CollectWatchNames(array.Target, names, depth + 1);
                foreach (var index in array.Indices)
                    CollectWatchNames(index, names, depth + 1);
                return;
            default:
                throw WatchError("Вызовы функций, конструкторы и другие исполняемые выражения в Watch запрещены.");
        }
    }

    private static bool IsWatchScalar(TypeSymbol type) =>
        type == TypeSymbol.Integer || type == TypeSymbol.Long || type == TypeSymbol.Double
        || type == TypeSymbol.Decimal || type == TypeSymbol.Boolean || type == TypeSymbol.String
        || type == TypeSymbol.Date || type == TypeSymbol.Time
        || type == TypeSymbol.DateTime || type == TypeSymbol.UtcDateTime;

    private static bool IsWatchNumeric(TypeSymbol type) =>
        type == TypeSymbol.Integer || type == TypeSymbol.Long || type == TypeSymbol.Double || type == TypeSymbol.Decimal;

    private static void ValidateWatchBound(BoundExpression expression, int depth)
    {
        if (depth > DebugExpressionMaxDepth)
            throw WatchError("Слишком глубокое связанное выражение Watch.");
        void Check(BoundExpression child) => ValidateWatchBound(child, depth + 1);
        switch (expression)
        {
            case BoundLiteralExpression literal when IsWatchScalar(literal.Type):
            case BoundVariableExpression:
                return;
            case BoundUnaryExpression unary when IsWatchScalar(unary.Operand.Type):
                Check(unary.Operand);
                return;
            case BoundBinaryExpression binary when IsWatchScalar(binary.Left.Type) && IsWatchScalar(binary.Right.Type):
                Check(binary.Left);
                Check(binary.Right);
                return;
            case BoundConversionExpression conversion when IsWatchNumeric(conversion.Type)
                && IsWatchNumeric(conversion.Expression.Type):
                Check(conversion.Expression);
                return;
            case BoundFieldAccessExpression field when field.Target.Type is UserDefinedTypeSymbol:
                Check(field.Target);
                return;
            case BoundArrayAccessExpression array when array.Target.Type is ArrayTypeSymbol type
                && array.Indices.Count == type.Rank && array.Indices.All(index => IsWatchNumeric(index.Type)):
                Check(array.Target);
                foreach (var index in array.Indices)
                    Check(index);
                return;
            case BoundDictionaryAccessExpression dictionary:
                Check(dictionary.Target);
                Check(dictionary.Key);
                return;
            case BoundDictionaryCountExpression count:
                Check(count.Target);
                return;
            case BoundSetCountExpression count:
                Check(count.Target);
                return;
            default:
                throw WatchError("Этот тип операции пока не поддерживается в Watch.");
        }
    }

    private static RuntimeValue EvaluateWatchBound(BoundExpression expression,
        IReadOnlyDictionary<VariableSymbol, Func<RuntimeValue>> bindings)
    {
        RuntimeValue Read(BoundExpression child) => EvaluateWatchBound(child, bindings);
        switch (expression)
        {
            case BoundLiteralExpression literal:
                return WatchScalar(literal.Type, literal.Value);
            case BoundVariableExpression variable:
                if (!bindings.TryGetValue(variable.Variable, out var read))
                    throw WatchError("Переменная недоступна.");
                var value = read();
                if (value.Type != variable.Type)
                    throw WatchError("Слот переменной ещё недоступен.");
                return value;
            case BoundConversionExpression conversion:
                var operand = Read(conversion.Expression);
                if (ConstantFolding.TryFoldConversion(operand.Value, operand.Type, conversion.Type, out var converted))
                    return WatchScalar(conversion.Type, converted);
                throw WatchError("Недопустимое преобразование Watch.");
            case BoundUnaryExpression unary:
                var argument = Read(unary.Operand);
                if (ConstantFolding.TryFoldUnary(unary.OperatorKind, argument.Value, argument.Type, out var unaryResult))
                    return WatchScalar(unary.Type, unaryResult);
                throw WatchError("Недопустимая унарная операция или переполнение.");
            case BoundBinaryExpression binary:
                var left = Read(binary.Left);
                if (binary.OperatorKind == SyntaxKind.AndAlsoKeyword && !left.AsBoolean())
                    return RuntimeValue.FromBoolean(false);
                if (binary.OperatorKind == SyntaxKind.OrElseKeyword && left.AsBoolean())
                    return RuntimeValue.FromBoolean(true);
                return EvaluateWatchBinary(binary, left, Read(binary.Right));
            case BoundFieldAccessExpression field:
                var record = Read(field.Target).AsRecord();
                return record.TryGetNumericField(field.Field, out var numeric)
                    ? numeric.Materialize() : record.GetField(field.Field);
            case BoundArrayAccessExpression array:
                var target = Read(array.Target).AsArray();
                var indices = array.Indices.Select(index => WatchIndex(Read(index))).ToArray();
                return target.ReadDebugValue(indices);
            case BoundDictionaryAccessExpression dictionary:
                var collection = Read(dictionary.Target).AsDictionary();
                var key = DetachWatchString(Read(dictionary.Key));
                if (!collection.TryGetValue(key, out var entry))
                    throw WatchError("Ключ словаря не найден.");
                return entry;
            case BoundDictionaryCountExpression count:
                return RuntimeValue.FromInteger(Read(count.Target).AsDictionary().Count);
            case BoundSetCountExpression count:
                return RuntimeValue.FromInteger(Read(count.Target).AsSet().Count);
            default:
                throw WatchError("Недопустимый связанный узел Watch.");
        }
    }

    private static RuntimeValue DetachWatchString(RuntimeValue value)
    {
        if (value.Type != TypeSymbol.String)
            return value;
        if (value.AsStringAccumulator() is { } accumulator)
        {
            var text = accumulator.GetDebugPreview(DebugExpressionMaxString, out var truncated);
            if (truncated)
                throw WatchError("Строка для вычисления Watch слишком длинная.");
            return RuntimeValue.FromString(text);
        }
        if (value.AsString().Length > DebugExpressionMaxString)
            throw WatchError("Строка для вычисления Watch слишком длинная.");
        return value;
    }

    private static RuntimeValue EvaluateWatchBinary(BoundBinaryExpression binary, RuntimeValue left, RuntimeValue right)
    {
        left = DetachWatchString(left);
        right = DetachWatchString(right);
        var kind = binary.OperatorKind;
        if (kind is SyntaxKind.AndAlsoKeyword or SyntaxKind.OrElseKeyword)
            return RuntimeValue.FromBoolean(right.AsBoolean());
        if (kind is SyntaxKind.EqualsToken or SyntaxKind.NotEqualsToken)
            return RuntimeValue.FromBoolean(RuntimeValueHelpers.ValuesEqual(left, right) == (kind == SyntaxKind.EqualsToken));
        if (kind is SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken or SyntaxKind.GreaterToken or SyntaxKind.GreaterOrEqualsToken)
        {
            var comparison = RuntimeValueHelpers.Compare(left, right);
            return RuntimeValue.FromBoolean(kind switch
            {
                SyntaxKind.LessToken => comparison < 0,
                SyntaxKind.LessOrEqualsToken => comparison <= 0,
                SyntaxKind.GreaterToken => comparison > 0,
                _ => comparison >= 0
            });
        }
        if (kind == SyntaxKind.AmpersandToken)
            return WatchScalar(TypeSymbol.String, left.ToDisplayString() + right.ToDisplayString());

        // The VM's shift count normalization precedes the shared scalar fold.
        if (kind is SyntaxKind.LessLessToken or SyntaxKind.GreaterGreaterToken)
            right = RuntimeValue.FromInteger(GetShiftCount(right));
        if (ConstantFolding.TryFoldBinary(kind, left.Value, left.Type, right.Value, right.Type, binary.Type, out var result)
            || ConstantFolding.TryFoldAdditionalScalarBinary(kind, left.Value, right.Value, out result))
            return WatchScalar(binary.Type, result);
        throw WatchError("Недопустимая операция, деление на ноль или переполнение.");
    }

    private static int WatchIndex(RuntimeValue value) => value.Value switch
    {
        int number => number,
        long number => checked((int)number),
        double number when double.IsFinite(number) && number == Math.Truncate(number) => checked((int)number),
        decimal number when number == decimal.Truncate(number) => checked((int)number),
        _ => throw WatchError("Индекс должен быть целым числом.")
    };

    private static RuntimeValue WatchScalar(TypeSymbol type, object? value)
    {
        return value switch
        {
            int number when type == TypeSymbol.Integer => RuntimeValue.FromInteger(number),
            long number when type == TypeSymbol.Long => RuntimeValue.FromLong(number),
            double number when type == TypeSymbol.Double && double.IsFinite(number) => RuntimeValue.FromDouble(number),
            decimal number when type == TypeSymbol.Decimal => RuntimeValue.FromDecimal(number),
            bool boolean when type == TypeSymbol.Boolean => RuntimeValue.FromBoolean(boolean),
            string text when type == TypeSymbol.String && text.Length <= DebugExpressionMaxString => RuntimeValue.FromString(text),
            DateOnly date when type == TypeSymbol.Date => RuntimeValue.FromDate(date),
            TimeOnly time when type == TypeSymbol.Time => RuntimeValue.FromTime(time),
            DateTime date when type == TypeSymbol.DateTime => RuntimeValue.FromDateTime(date),
            DateTime date when type == TypeSymbol.UtcDateTime => RuntimeValue.FromUtcDateTime(date),
            _ => throw WatchError("Значение Watch недоступно или превышает ограничение.")
        };
    }
}
