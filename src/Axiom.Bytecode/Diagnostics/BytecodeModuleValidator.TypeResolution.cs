using Axiom.Semantics;

namespace Axiom.Bytecode;

public sealed partial class BytecodeModuleValidator
{
    private TypeSymbol? ResolveCreatedRecordType(
        BytecodeModule module,
        BytecodeRoutine routine,
        int instructionIndex,
        BytecodeInstruction instruction)
    {
        var typeIdentity = TryGetStringConstantValue(module, instruction.GetOperand(0));
        if (string.IsNullOrWhiteSpace(typeIdentity))
        {
            return null;
        }

        if (TryResolveKnownUserDefinedType(module, typeIdentity) is { } recordType)
        {
            return recordType;
        }

        Report(
            "BC4117",
            $"Инструкция '{instruction.Opcode}' в процедуре '{routine.Name}' ссылается на неизвестный TYPE '{typeIdentity}'.",
            module,
            routine.Id,
            instructionIndex);
        return null;
    }

    private static string? TryGetStringConstantValue(BytecodeModule module, int constantIndex)
    {
        if (constantIndex < 0 || constantIndex >= module.ConstantPool.Count)
        {
            return null;
        }

        var constant = module.ConstantPool[constantIndex];
        return constant.Kind == BytecodeConstantKind.String
            ? (string?)constant.Value
            : null;
    }

    private static UserDefinedTypeSymbol? TryResolveKnownUserDefinedType(BytecodeModule module, string typeIdentity)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeIdentity);

        var visited = new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance);

        foreach (var global in module.Globals)
        {
            if (TryResolveFromType(global.Type, typeIdentity, visited) is { } globalType)
            {
                return globalType;
            }
        }

        foreach (var routine in module.Routines)
        {
            if (TryResolveFromType(routine.ResultType, typeIdentity, visited) is { } resultType)
            {
                return resultType;
            }

            foreach (var variable in routine.ParameterVariables)
            {
                if (TryResolveFromType(variable.Type, typeIdentity, visited) is { } parameterType)
                {
                    return parameterType;
                }
            }

            foreach (var variable in routine.LocalVariables)
            {
                if (TryResolveFromType(variable.Type, typeIdentity, visited) is { } localType)
                {
                    return localType;
                }
            }

            foreach (var variable in routine.CapturedVariables)
            {
                if (TryResolveFromType(variable.Type, typeIdentity, visited) is { } capturedType)
                {
                    return capturedType;
                }
            }
        }

        return null;
    }

    private static UserDefinedTypeSymbol? TryResolveFromType(TypeSymbol type, string typeIdentity, HashSet<TypeSymbol> visited)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeIdentity);
        ArgumentNullException.ThrowIfNull(visited);

        if (!visited.Add(type))
        {
            return null;
        }

        if (type is UserDefinedTypeSymbol userType)
        {
            if (MatchesTypeIdentity(userType, typeIdentity))
            {
                return userType;
            }

            foreach (var field in userType.Fields)
            {
                if (TryResolveFromType(field.Type, typeIdentity, visited) is { } nestedType)
                {
                    return nestedType;
                }
            }

            return null;
        }

        return type is ArrayTypeSymbol arrayType
            ? TryResolveFromType(arrayType.ElementType, typeIdentity, visited)
            : null;
    }

    /// <summary>
    /// Сравнивается полная идентичность. У типов из старых снимков без модуля
    /// она совпадает с коротким именем; квалифицированные типы им не подменяются.
    /// </summary>
    private static bool MatchesTypeIdentity(UserDefinedTypeSymbol type, string typeIdentity)
    {
        return TypeIdentityFormat.Equals(type.TypeIdentity, typeIdentity);
    }
}
