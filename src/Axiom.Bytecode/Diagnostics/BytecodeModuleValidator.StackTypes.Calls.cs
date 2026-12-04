using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private void ValidateCallArgumentStackTypes(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        IReadOnlyList<TypeSymbol?> actualTypes,
        IReadOnlyList<VariableSymbol> parameters,
        string targetName)
    {
        if (actualTypes.Count != parameters.Count)
        {
            return;
        }

        for (var index = 0; index < actualTypes.Count; index++)
        {
            ValidateAssignableStackType(
                module,
                routine,
                instructionIndex,
                opcode,
                actualTypes[index],
                parameters[index].Type,
                $"аргумент {index + 1} вызова '{targetName}'");
        }
    }

    private void ValidateFunctionValueCallStackTypes(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        IReadOnlyList<TypeSymbol?> actualTypes,
        FunctionTypeSymbol functionType)
    {
        if (actualTypes.Count != functionType.ParameterTypes.Count)
        {
            Report(
                "BC4116",
                $"Инструкция '{opcode}' в процедуре '{routine.Name}' передаёт {actualTypes.Count} аргумент(а/ов) в функциональное значение типа {functionType.Name}.",
                module,
                routine.Id,
                instructionIndex);
            return;
        }

        for (var index = 0; index < actualTypes.Count; index++)
        {
            ValidateAssignableStackType(
                module,
                routine,
                instructionIndex,
                opcode,
                actualTypes[index],
                functionType.ParameterTypes[index],
                $"аргумент {index + 1} косвенного вызова");
        }
    }

    private void ValidateFunctionValueReturnFlag(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        FunctionTypeSymbol functionType,
        bool returnsValue)
    {
        var expectedReturnsValue = functionType.ReturnType != TypeSymbol.Void;
        if (returnsValue == expectedReturnsValue)
        {
            return;
        }

        Report(
            "BC4118",
            $"Инструкция CallValue в процедуре '{routine.Name}' содержит признак возвращаемого значения, несовместимый с типом {functionType.Name}.",
            module,
            routine.Id,
            instructionIndex);
    }

    private void ValidateBuiltinCallArgumentStackTypes(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        IReadOnlyList<TypeSymbol?> actualTypes,
        IReadOnlyList<ParameterSymbol> parameters,
        BuiltinFunctionId builtinId,
        string targetName)
    {
        if (actualTypes.Count != parameters.Count)
        {
            return;
        }

        for (var index = 0; index < actualTypes.Count; index++)
        {
            var actualType = actualTypes[index];
            var expectedType = parameters[index].Type;
            if (IsBuiltinArgumentCompatible(actualType, expectedType)
                || IsPartExtractionArgument(builtinId, actualType, expectedType))
            {
                continue;
            }

            Report(
                "BC4116",
                $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает аргумент {index + 1} вызова '{targetName}' типа {expectedType.Name}, но получила {actualType!.Name}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private void ValidateBuiltinCallArgumentStackTypes(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        Opcode opcode,
        IReadOnlyList<TypeSymbol?> actualTypes,
        BuiltinFunctionDescriptor descriptor,
        string targetName)
    {
        if (actualTypes.Count != descriptor.Parameters.Count)
        {
            return;
        }

        for (var index = 0; index < actualTypes.Count; index++)
        {
            var actualType = actualTypes[index];
            var expectedType = descriptor.Parameters[index].Type;
            if (IsBuiltinDescriptorArgumentCompatible(actualType, expectedType, descriptor, index, actualTypes)
                || IsPartExtractionArgument(descriptor.Id, actualType, expectedType))
            {
                continue;
            }

            Report(
                "BC4116",
                $"Инструкция '{opcode}' в процедуре '{routine.Name}' ожидает аргумент {index + 1} вызова '{targetName}' типа {expectedType.Name}, но получила {actualType!.Name}.",
                module,
                routine.Id,
                instructionIndex);
        }
    }

    private static bool IsBuiltinArgumentCompatible(TypeSymbol? actualType, TypeSymbol expectedType)
    {
        if (actualType is null || actualType == expectedType)
        {
            return true;
        }

        return expectedType == TypeSymbol.Double && IsNumericType(actualType);
    }

    /// <summary>
    /// Валидатор повторяет договор связывания: функция извлечения части принимает
    /// DATETIME и канонический текст напрямую, остальные аргументы подчиняются
    /// общему запрету потери компонента.
    /// </summary>
    private static bool IsPartExtractionArgument(
        BuiltinFunctionId builtinId,
        TypeSymbol? actualType,
        TypeSymbol expectedType)
    {
        return actualType is not null
            && TemporalConversionRules.IsPartExtractionBuiltin(builtinId)
            && (expectedType == TypeSymbol.Date || expectedType == TypeSymbol.Time)
            && TemporalConversionRules.AcceptsPartExtractionArgument(actualType, expectedType);
    }

    private static bool IsBuiltinDescriptorArgumentCompatible(
        TypeSymbol? actualType,
        TypeSymbol expectedType,
        BuiltinFunctionDescriptor descriptor,
        int parameterIndex,
        IReadOnlyList<TypeSymbol?> actualTypes)
    {
        if (actualType is null || actualType == expectedType)
        {
            return true;
        }

        if (descriptor.BindingKind == BuiltinBindingKind.Numeric
            && expectedType == TypeSymbol.Double
            && IsNumericType(actualType))
        {
            return true;
        }

        if (descriptor.BindingKind == BuiltinBindingKind.Array
            && IsArrayDescriptorArgumentCompatible(actualType, expectedType, descriptor, parameterIndex, actualTypes))
        {
            return true;
        }

        return false;
    }

    private static bool IsArrayDescriptorArgumentCompatible(
        TypeSymbol actualType,
        TypeSymbol expectedType,
        BuiltinFunctionDescriptor descriptor,
        int parameterIndex,
        IReadOnlyList<TypeSymbol?> actualTypes)
    {
        var parameterName = descriptor.Parameters[parameterIndex].Name;
        var elementType = actualTypes.Count > 0 && actualTypes[0] is ArrayTypeSymbol arrayType
            ? arrayType.ElementType
            : null;

        if (expectedType is ArrayTypeSymbol)
        {
            return actualType is ArrayTypeSymbol actualArrayType
                && (parameterIndex == 0 || elementType is null || actualArrayType.ElementType == elementType);
        }

        if (string.Equals(parameterName, "start", StringComparison.OrdinalIgnoreCase)
            || string.Equals(parameterName, "count", StringComparison.OrdinalIgnoreCase)
            || string.Equals(parameterName, "index", StringComparison.OrdinalIgnoreCase))
        {
            return actualType == TypeSymbol.Integer;
        }

        if (string.Equals(parameterName, "predicate", StringComparison.OrdinalIgnoreCase)
            && actualType is FunctionTypeSymbol predicateType)
        {
            return elementType is null
                || predicateType.Equals(FunctionTypeSymbol.Create([elementType], TypeSymbol.Boolean));
        }

        if (string.Equals(parameterName, "selector", StringComparison.OrdinalIgnoreCase)
            && actualType is FunctionTypeSymbol selectorType)
        {
            return elementType is null
                || (selectorType.ParameterTypes.Count == 1
                    && selectorType.ParameterTypes[0] == elementType
                    && selectorType.ReturnType != TypeSymbol.Void
                    && selectorType.ReturnType is not ArrayTypeSymbol);
        }

        if (string.Equals(parameterName, "reducer", StringComparison.OrdinalIgnoreCase)
            && actualType is FunctionTypeSymbol reducerType)
        {
            var accumulatorType = actualTypes.Count > 1 ? actualTypes[1] : null;
            return elementType is null
                || accumulatorType is null
                || reducerType.Equals(FunctionTypeSymbol.Create([accumulatorType, elementType], accumulatorType));
        }

        if (string.Equals(parameterName, "value", StringComparison.OrdinalIgnoreCase)
            && elementType is not null)
        {
            return actualType == elementType;
        }

        if (string.Equals(parameterName, "seed", StringComparison.OrdinalIgnoreCase))
        {
            return actualType != TypeSymbol.Void;
        }

        return actualType == expectedType;
    }

    private static TypeSymbol? GetBuiltinReturnType(BuiltinBinding builtin, IReadOnlyList<TypeSymbol?> argumentTypes)
    {
        if (BuiltinFunctions.TryGetDescriptor(builtin.CanonicalId, out var descriptor))
        {
            // Тип-сохраняющие политики должны выводить тип из фактического аргумента,
            // а не из объявленного (обычно Double) возвращаемого типа.
            switch (descriptor.ResultTypePolicy)
            {
                case BuiltinResultTypePolicy.SameAsFirstArgument:
                case BuiltinResultTypePolicy.PromotedNumeric:
                    return argumentTypes.Count > 0 ? argumentTypes[0] : descriptor.DeclaredReturnType;
            }
        }

        if (builtin.Function is not null)
        {
            return builtin.Function.ReturnType;
        }

        if (descriptor is not null)
        {
            return descriptor.ResultTypePolicy switch
            {
                BuiltinResultTypePolicy.ElementTypeOfFirstArrayArgument => argumentTypes.Count > 0 && argumentTypes[0] is ArrayTypeSymbol arrayType
                    ? arrayType.ElementType
                    : descriptor.DeclaredReturnType,
                BuiltinResultTypePolicy.ArrayMapSelectorReturnArray => argumentTypes.Count > 1
                    && argumentTypes[1] is FunctionTypeSymbol selectorType
                    && selectorType.ReturnType != TypeSymbol.Void
                    && selectorType.ReturnType is not ArrayTypeSymbol
                        ? ArrayTypeSymbol.Create(selectorType.ReturnType)
                        : descriptor.DeclaredReturnType,
                BuiltinResultTypePolicy.ArrayReduceAccumulator => argumentTypes.Count > 1 && argumentTypes[1] is not null
                    ? argumentTypes[1]
                    : descriptor.DeclaredReturnType,
                _ => descriptor.DeclaredReturnType
            };
        }

        return null;
    }

    private void ApplyRoutineCallStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack,
        IReadOnlyDictionary<int, BytecodeRoutine> routinesById)
    {
        var argumentCount = instruction.Opcode == Opcode.CallByRef ? instruction.GetOperand(2) : instruction.GetOperand(1);
        var argumentTypes = new TypeSymbol?[argumentCount];
        for (var index = argumentCount - 1; index >= 0; index--)
        {
            argumentTypes[index] = PopStackType(workingStack);
        }

        routinesById.TryGetValue(instruction.GetOperand(0), out var targetRoutine);

        if (targetRoutine is not null)
        {
            var stackParameters = instruction.Opcode == Opcode.CallByRef
                ? targetRoutine.ParameterVariables.Where(static parameter => parameter is not ParameterSymbol { IsByRef: true }).ToArray()
                : targetRoutine.ParameterVariables;

            if (stackParameters.Count == argumentCount)
            {
                ValidateCallArgumentStackTypes(
                    module,
                    routine,
                    instructionIndex,
                    instruction.Opcode,
                    argumentTypes,
                    stackParameters,
                    targetRoutine.Name);
            }
        }

        if (targetRoutine is not null && targetRoutine.ResultType != TypeSymbol.Void)
        {
            workingStack.Add(targetRoutine.ResultType);
        }
    }

    private void ApplyFunctionValueCallStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack)
    {
        var argumentCount = instruction.GetOperand(0);
        var returnsValue = instruction.GetOperand(1) != 0;
        var argumentTypes = new TypeSymbol?[argumentCount];
        for (var index = argumentCount - 1; index >= 0; index--)
        {
            argumentTypes[index] = PopStackType(workingStack);
        }

        var targetType = PopStackType(workingStack);
        if (targetType is FunctionTypeSymbol functionType)
        {
            ValidateFunctionValueReturnFlag(module, routine, instructionIndex, functionType, returnsValue);
            ValidateFunctionValueCallStackTypes(
                module,
                routine,
                instructionIndex,
                instruction.Opcode,
                argumentTypes,
                functionType);

            if (returnsValue && functionType.ReturnType != TypeSymbol.Void)
            {
                workingStack.Add(functionType.ReturnType);
            }
        }
        else if (targetType is not null)
        {
            ReportIncompatibleOperationStackType(module, routine, instructionIndex, instruction.Opcode, targetType, "цель косвенного вызова");
        }
        else if (returnsValue)
        {
            workingStack.Add(null);
        }
    }

    private void ApplyBuiltinCallStackTypeEffect(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction,
        List<TypeSymbol?> workingStack,
        IReadOnlyDictionary<int, BuiltinBinding> builtinsById)
    {
        var argumentCount = instruction.GetOperand(1);
        var argumentTypes = new TypeSymbol?[argumentCount];
        for (var index = argumentCount - 1; index >= 0; index--)
        {
            argumentTypes[index] = PopStackType(workingStack);
        }

        if (builtinsById.TryGetValue(instruction.GetOperand(0), out var builtin)
            && builtin.Function is { } function
            && function.Parameters.Count == argumentCount)
        {
            ValidateBuiltinCallArgumentStackTypes(
                module,
                routine,
                instructionIndex,
                instruction.Opcode,
                argumentTypes,
                function.Parameters,
                builtin.CanonicalId,
                builtin.Name);
        }
        else if (builtin is not null
            && BuiltinFunctions.TryGetDescriptor(builtin.CanonicalId, out var descriptor)
            && descriptor.Parameters.Count == argumentCount)
        {
            ValidateBuiltinCallArgumentStackTypes(
                module,
                routine,
                instructionIndex,
                instruction.Opcode,
                argumentTypes,
                descriptor,
                builtin.Name);
        }

        if (builtin is not null && builtin.ReturnsValue)
        {
            workingStack.Add(GetBuiltinReturnType(builtin, argumentTypes));
        }
    }
}
