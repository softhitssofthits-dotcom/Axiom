using Axiom.Core;
using Axiom.Syntax;

namespace Axiom.Semantics;

public sealed partial class Binder
{
    private BoundExpression BindCallExpression(CallExpressionSyntax expression)
    {
        if (expression.Target is NameExpressionSyntax nameExpression)
        {
            if (_declaredTypes.TryGetValue(nameExpression.IdentifierToken.Text, out var recordType)
                || _importedTypes.TryGetValue(nameExpression.IdentifierToken.Text, out recordType))
            {
                if (IsAmbiguousEditorType(recordType))
                {
                    foreach (var argument in expression.Arguments)
                        BindExpression(argument is NamedArgumentExpressionSyntax named ? named.Expression : argument);
                    return new BoundErrorExpression(nameExpression.IdentifierToken.Location);
                }

                _editorReferences?.Add(new(recordType, nameExpression.IdentifierToken.Location, false));
                return BindTypeCreationExpression(recordType, expression);
            }

            if (_scope.TryLookupVariable(nameExpression.IdentifierToken.Text, out var variable) && variable is not null)
            {
                if (TryReportUnsupportedNamedArguments(expression))
                {
                    return new BoundErrorExpression(nameExpression.IdentifierToken.Location);
                }

                if (variable.Type is DictionaryTypeSymbol)
                {
                    _editorReferences?.Add(new(variable, nameExpression.IdentifierToken.Location, false));
                    ReportDictionaryRequiresKey(variable.Name, nameExpression.IdentifierToken.Location);
                    foreach (var argument in expression.Arguments)
                    {
                        BindExpression(argument);
                    }

                    return new BoundErrorExpression(nameExpression.IdentifierToken.Location);
                }

                // Множество не вызывается как функция: его методы вызываются
                // после точки, а Count читается как свойство.
                if (variable.Type is SetTypeSymbol)
                {
                    _editorReferences?.Add(new(variable, nameExpression.IdentifierToken.Location, false));
                    ReportSetRequiresMethodCall(variable.Name, nameExpression.IdentifierToken.Location);
                    foreach (var argument in expression.Arguments)
                    {
                        BindExpression(argument);
                    }

                    return new BoundErrorExpression(nameExpression.IdentifierToken.Location);
                }

                if (variable.IsArray)
                {
                    _editorReferences?.Add(new(variable, nameExpression.IdentifierToken.Location, false));
                    if (_usesSquareArraySyntax)
                    {
                        return RejectParenthesizedArrayAccess(
                            new BoundVariableExpression(nameExpression.IdentifierToken.Location, variable), expression);
                    }

                    var arrayType = (ArrayTypeSymbol)variable.Type;
                    if (expression.Arguments.Count == 0)
                        return new BoundVariableExpression(nameExpression.IdentifierToken.Location, variable);

                    if (!IsValidReadableArrayIndexCount(arrayType, expression.Arguments.Count))
                    {
                        ReportReadableArrayIndexCount(variable.Name, arrayType.Rank, expression.Arguments.Count, nameExpression.IdentifierToken.Location);

                        foreach (var argument in expression.Arguments)
                        {
                            BindExpression(argument);
                        }

                        return new BoundErrorExpression(nameExpression.IdentifierToken.Location);
                    }

                    return BindArrayAccess(
                        new BoundVariableExpression(nameExpression.IdentifierToken.Location, variable),
                        expression.Arguments,
                        nameExpression.IdentifierToken.Location,
                        variable.Name);
                }

                return BindInvocationExpression(
                    new BoundVariableExpression(nameExpression.IdentifierToken.Location, variable),
                    expression,
                    nameExpression.IdentifierToken.Location,
                    variable.Name);
            }

            if (_scope.TryLookupFunction(nameExpression.IdentifierToken.Text, out var function) && function is not null)
            {
                if (TryReportUnsupportedNamedArguments(expression))
                {
                    return new BoundErrorExpression(nameExpression.IdentifierToken.Location);
                }

                return BindInvocationExpression(
                    new BoundFunctionExpression(nameExpression.IdentifierToken.Location, function),
                    expression,
                    nameExpression.IdentifierToken.Location,
                    function.Name);
            }

            ReportUnknownCallable(nameExpression.IdentifierToken.Text, nameExpression.IdentifierToken.Location);

            foreach (var argument in expression.Arguments)
            {
                BindExpression(argument);
            }

            return new BoundErrorExpression(nameExpression.IdentifierToken.Location);
        }

        if (expression.Target is FieldAccessExpressionSyntax methodAccess
            && TryBindTypeMethodCall(methodAccess, expression, out var methodCall))
        {
            return methodCall;
        }

        var target = BindArrayTarget(expression.Target);

        if (TryReportUnsupportedNamedArguments(expression))
        {
            return new BoundErrorExpression(GetLocation(expression.Target));
        }

        if (target.Type is ArrayTypeSymbol)
        {
            if (_usesSquareArraySyntax)
            {
                return RejectParenthesizedArrayAccess(target, expression);
            }

            if (expression.Arguments.Count == 0) return target;
            var displayName = GetArrayTargetDisplayName(target);
            var arrayType = (ArrayTypeSymbol)target.Type;

            if (!IsValidReadableArrayIndexCount(arrayType, expression.Arguments.Count))
            {
                ReportReadableArrayIndexCount(displayName, arrayType.Rank, expression.Arguments.Count, GetLocation(expression.Target));

                foreach (var argument in expression.Arguments)
                {
                    BindExpression(argument);
                }

                return new BoundErrorExpression(GetLocation(expression.Target));
            }

            return BindArrayAccess(target, expression.Arguments, GetLocation(expression.Target), displayName);
        }

        return BindInvocationExpression(target, expression, GetLocation(expression.Target), "вызываемого значения");
    }

    private BoundExpression BindAssignableTarget(ExpressionSyntax target, bool reportInvalidTarget = false)
    {
        var diagnosticCount = _diagnostics.Count;
        var boundTarget = target switch
        {
            NameExpressionSyntax nameExpression => BindAssignableNameTarget(nameExpression),
            CallExpressionSyntax callExpression => BindAssignableCallTarget(callExpression),
            ArrayAccessExpressionSyntax arrayAccessExpression => BindSquareArrayAccessExpression(arrayAccessExpression, forAssignment: true),
            FieldAccessExpressionSyntax fieldAccessExpression => BindFieldAccessExpression(fieldAccessExpression),
            _ => new BoundErrorExpression(GetLocation(target))
        };

        // BYREF сохраняет собственную диагностику. Присваивание не должно
        // попадать в понижатель с безмолвной ошибкой или временным значением.
        if (reportInvalidTarget && boundTarget is not (BoundVariableExpression or BoundFieldAccessExpression or BoundArrayAccessExpression or BoundDictionaryAccessExpression))
        {
            if (_diagnostics.Count == diagnosticCount)
            {
                Report(DiagnosticCodes.TypeMismatch,
                    "Недопустимая цель присваивания: требуется переменная, поле или элемент массива, а не результат вызова или другое временное значение.",
                    GetLocation(target));
            }

            return new BoundErrorExpression(GetLocation(target));
        }

        return boundTarget;
    }

    private BoundExpression BindAssignableNameTarget(NameExpressionSyntax expression)
    {
        var variable = LookupVariable(expression.IdentifierToken.Text, expression.IdentifierToken.Location);
        _editorReferences?.Add(new(variable, expression.IdentifierToken.Location, false));
        if (_usesSquareArraySyntax && variable.IsArray)
        {
            ReportArrayNameRequiresBrackets(variable.Name, expression.IdentifierToken.Location);
            return new BoundErrorExpression(expression.IdentifierToken.Location);
        }

        return new BoundVariableExpression(expression.IdentifierToken.Location, variable);
    }

    private BoundExpression BindInvocationExpression(
        BoundExpression target,
        CallExpressionSyntax expression,
        TextLocation location,
        string callableName)
    {
        if (target.Type == TypeSymbol.Error)
        {
            foreach (var argument in expression.Arguments)
            {
                BindExpression(argument);
            }

            return new BoundErrorExpression(location);
        }

        if (target.Type is not FunctionTypeSymbol functionType)
        {
            ReportValueIsNotCallable(target.Type, location);

            foreach (var argument in expression.Arguments)
            {
                BindExpression(argument);
            }

            return new BoundErrorExpression(location);
        }

        if (target is BoundFunctionExpression functionExpression
            && functionExpression.Function.IsBuiltIn
            && BuiltinFunctions.TryGetDescriptors(functionExpression.Function.Name, out var descriptors))
        {
            return BindBuiltInInvocation(functionExpression, expression, descriptors, location, callableName);
        }

        if (target is not BoundFunctionExpression && functionType.ParameterPassingModes.Any(static mode => mode.IsByRef()))
        {
            ReportUnsupportedByRefCallableValue(callableName, location);

            var invalidArguments = expression.Arguments
                .Select((argument, index) => index < functionType.ParameterTypes.Count
                    ? BindExpression(argument, functionType.ParameterTypes[index])
                    : BindExpression(argument))
                .ToArray();

            return new BoundCallExpression(location, target, invalidArguments, functionType.ReturnType);
        }

        var declared = (target as BoundFunctionExpression)?.Function;
        if (declared is not null)
        {
            if (!declared.AcceptsArgumentCount(expression.Arguments.Count))
                ReportWrongArgumentCount(callableName, Enumerable.Range(declared.MinimumArgumentCount,
                    declared.Parameters.Count - declared.MinimumArgumentCount + 1).ToArray(), expression.Arguments.Count, location);
        }
        else if (expression.Arguments.Count != functionType.ParameterTypes.Count)
        {
            ReportWrongArgumentCount(callableName, functionType.ParameterTypes.Count, expression.Arguments.Count, location);
        }

        return BindDeclaredInvocation(target, expression, functionType, location);
    }

    private bool TryReportUnsupportedNamedArguments(CallExpressionSyntax expression)
    {
        foreach (var argument in expression.Arguments)
        {
            if (argument is not NamedArgumentExpressionSyntax namedArgument)
            {
                continue;
            }

            ReportNamedArgumentsOnlySupportedForTypeLiterals(namedArgument.ColonEqualsToken.Location);

            foreach (var nestedArgument in expression.Arguments)
            {
                BindCallArgumentForDiagnostics(nestedArgument);
            }

            return true;
        }

        return false;
    }

    private void BindCallArgumentForDiagnostics(ExpressionSyntax argument)
    {
        if (argument is NamedArgumentExpressionSyntax namedArgument)
        {
            BindExpression(namedArgument.Expression);
            return;
        }

        BindExpression(argument);
    }

    private BoundExpression BindDeclaredInvocation(
        BoundExpression target,
        CallExpressionSyntax expression,
        FunctionTypeSymbol functionType,
        TextLocation location)
    {
        var arguments = new List<BoundExpression>(expression.Arguments.Count);

        for (var index = 0; index < expression.Arguments.Count; index++)
        {
            var argument = expression.Arguments[index];
            var expectsByRef = index < functionType.ParameterPassingModes.Count && functionType.ParameterPassingModes[index].IsByRef();

            if (index < functionType.ParameterTypes.Count)
            {
                arguments.Add(expectsByRef
                    ? BindByRefArgument(argument, functionType.ParameterTypes[index])
                    : BindExpression(argument, functionType.ParameterTypes[index]));
            }
            else
            {
                arguments.Add(BindExpression(argument));
            }
        }

        if (target is BoundFunctionExpression declared && declared.Function.AcceptsArgumentCount(arguments.Count))
            AppendDefaultArguments(declared.Function, arguments, arguments.Count, location);

        return new BoundCallExpression(location, target, arguments, functionType.ReturnType);
    }

    private static void AppendDefaultArguments(FunctionSymbol callable, List<BoundExpression> arguments,
        int firstMissingParameter, TextLocation location)
    {
        for (var index = firstMissingParameter; index < callable.Parameters.Count; index++)
        {
            var parameter = callable.Parameters[index];
            arguments.Add(new BoundLiteralExpression(location, parameter.DefaultValue, parameter.Type));
        }
    }

    private BoundExpression BindByRefArgument(ExpressionSyntax argument, TypeSymbol expectedType)
    {
        var boundArgument = BindAssignableTarget(argument);

        if (boundArgument.Type == TypeSymbol.Error)
        {
            var fallback = BindExpression(argument, expectedType);

            if (fallback.Type != TypeSymbol.Error)
            {
                ReportInvalidByRefArgument(GetLocation(argument));
            }

            return new BoundErrorExpression(GetLocation(argument));
        }

        if (boundArgument is not BoundVariableExpression variableExpression)
        {
            ReportInvalidByRefArgument(GetLocation(argument));
            return new BoundErrorExpression(GetLocation(argument));
        }

        if (variableExpression.Variable.IsReadOnly)
        {
            ReportAssignToConst(variableExpression.Variable.Name, GetLocation(argument));
            return new BoundErrorExpression(GetLocation(argument));
        }

        if (variableExpression.Type != expectedType)
        {
            ReportTypeMismatch(variableExpression.Type, expectedType, GetLocation(argument));
            return new BoundErrorExpression(GetLocation(argument));
        }

        return variableExpression;
    }

}
