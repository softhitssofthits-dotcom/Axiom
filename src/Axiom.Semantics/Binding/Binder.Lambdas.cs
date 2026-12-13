using Axiom.Core;
using Axiom.Syntax;

namespace Axiom.Semantics;

public sealed partial class Binder
{
    private int _nextLambdaId;

    private BoundExpression BindLambdaExpression(LambdaExpressionSyntax syntax)
    {
        var location = syntax.FunctionKeyword.Location;
        var parameters = new List<ParameterSymbol>(syntax.Parameters.Count);
        foreach (var parameter in syntax.Parameters)
        {
            if (string.IsNullOrWhiteSpace(parameter.Identifier.Text))
                return new BoundErrorExpression(location);
            if (parameter.DefaultValue is not null)
                Report(DiagnosticCodes.InvalidParameterDefault,
                    "Параметры лямбды не имеют значений по умолчанию.", GetLocation(parameter.DefaultValue));
            if (ParameterPassingModes.FromKeyword(parameter.PassingKeyword) == ParameterPassingMode.ByRef)
                ReportUnsupportedByRefCallableValue("FUNCTION", parameter.Identifier.Location);

            parameters.Add(new ParameterSymbol(parameter.Identifier.Text,
                ResolveParameterType(parameter), parameters.Count));
        }

        var returnType = ReportUnsupportedFixedStringType(new TypeClauseSyntax(syntax.AsKeyword, syntax.ReturnType), "FUNCTION")
            ? TypeSymbol.Error : ResolveType(syntax.ReturnType);
        // The generated name is not a legal source identifier. Never publish it
        // in the enclosing scope or module exports.
        var symbol = new FunctionSymbol($"<lambda:{++_nextLambdaId}>", parameters, returnType, _currentFunction);
        var parentScope = _scope;
        var parentFunction = _currentFunction;
        _scope = new BoundScope(parentScope, parentScope, parentScope);
        _currentFunction = symbol;
        try
        {
            for (var index = 0; index < parameters.Count; index++)
            {
                var parameterLocation = syntax.Parameters[index].Identifier.Location;
                TryDeclareScopedVariable(parameters[index], parameterLocation, DeclarationContexts.RoutineParameters);
                _editorReferences?.Add(new(parameters[index], parameterLocation, true));
            }

            var value = BindExpression(syntax.Body, returnType);
            var statement = new BoundReturnStatement(GetLocation(syntax.Body), value)
                { DebugScope = _scope.DebugScope, DebugScopeAfter = _scope.DebugScope };
            _routines.Add(new BoundRoutine(location, symbol, [statement]) { DebugExitScope = _scope.DebugScope });
            return new BoundFunctionExpression(location, symbol);
        }
        finally
        {
            _scope = parentScope;
            _currentFunction = parentFunction;
        }
    }
}
