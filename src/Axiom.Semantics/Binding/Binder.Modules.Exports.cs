using Axiom.Core;
using Axiom.Syntax;

namespace Axiom.Semantics;

// Импорт, экспорт и приватность модульных имён: внедрение открытых имён
// зависимостей, таблица экспорта модуля и диагностика закрытых имён.
public sealed partial class Binder
{
    private void InjectImportedSymbols()
    {
        foreach (var import in _imports)
        {
            foreach (var (name, function) in import.PublicFunctions)
            {
                if (!_injectedFunctionNames.Add(name))
                {
                    Report(
                        DiagnosticCodes.AmbiguousModuleMember,
                        $"Имя '{name}' экспортируется несколькими импортированными модулями. Переименуйте объявление или измените состав импортов.",
                        _moduleLocation);
                    continue;
                }

                if (!_globalScope.TryDeclareFunction(function))
                {
                    Report(
                        DiagnosticCodes.ImportedNameConflict,
                        $"Импортируемое имя '{name}' из модуля '{import.Name}' конфликтует с уже доступным именем.",
                        _moduleLocation);
                }
            }

            foreach (var (name, variable) in import.PublicVariables)
            {
                if (!_injectedVariableNames.Add(name))
                {
                    Report(
                        DiagnosticCodes.AmbiguousModuleMember,
                        $"Имя '{name}' экспортируется несколькими импортированными модулями. Переименуйте объявление или измените состав импортов.",
                        _moduleLocation);
                    continue;
                }

                if (!_globalScope.TryDeclareVariable(variable))
                {
                    Report(
                        DiagnosticCodes.ImportedNameConflict,
                        $"Импортируемое имя '{name}' из модуля '{import.Name}' конфликтует с уже доступным именем.",
                        _moduleLocation);
                }
            }

            foreach (var (name, type) in import.PublicTypes)
            {
                if (!_importedTypes.TryAdd(name, type))
                {
                    Report(
                        DiagnosticCodes.AmbiguousModuleMember,
                        $"Тип '{name}' экспортируется несколькими импортированными модулями. Переименуйте объявление или измените состав импортов.",
                        _moduleLocation);
                }
            }

            foreach (var (name, value) in import.PublicIntegralConstants)
            {
                _globalIntegralConstants.TryAdd(name, value);
            }

            foreach (var (name, value) in import.PublicStringConstants)
            {
                if (import.PublicVariables.TryGetValue(name, out var constant))
                {
                    _boundStringConstants.TryAdd(constant, value);
                }
            }
        }
    }

    /// <summary>
    /// Запоминает доступность глобальной переменной: модульный путь передаёт
    /// сюда решение из объявления, однофайловый путь эту регистрацию не выполняет.
    /// </summary>
    private void RegisterGlobalVariableVisibility(BoundStatement statement, bool isPublic)
    {
        switch (statement)
        {
            case BoundVariableDeclarationStatement declaration:
                RegisterVariable(declaration.Variable);
                break;

            case BoundVariableDeclarationsStatement declarations:
                foreach (var declaration in declarations.Declarations)
                {
                    RegisterVariable(declaration.Variable);
                }

                break;
        }

        void RegisterVariable(VariableSymbol variable)
        {
            // Ошибочное объявление остаётся в bound tree для диагностики,
            // но не меняет доступность принятого объявления.
            if (_globalScope.TryLookupVariableInCurrentScope(variable.Name, out var declared)
                && ReferenceEquals(variable, declared))
            {
                _globalVariableVisibility[variable] = isPublic;
            }
        }
    }

    private ModuleSymbol CreateModuleSymbol(ModuleSyntax module)
    {
        var publicFunctions = new Dictionary<string, FunctionSymbol>(StringComparer.OrdinalIgnoreCase);
        var privateNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var publicTypes = new Dictionary<string, UserDefinedTypeSymbol>(StringComparer.OrdinalIgnoreCase);
        var publicVariables = new Dictionary<string, VariableSymbol>(StringComparer.OrdinalIgnoreCase);

        foreach (var member in module.Syntax.Members)
        {
            switch (member)
            {
                case SubDeclarationSyntax subDeclaration:
                    RegisterFunction(subDeclaration.VisibilityKeyword, _declaredFunctions[subDeclaration]);
                    break;

                case FunctionDeclarationSyntax functionDeclaration:
                    RegisterFunction(functionDeclaration.VisibilityKeyword, _declaredFunctions[functionDeclaration]);
                    break;

                case TypeDeclarationSyntax typeDeclaration:
                {
                    if (!_declaredTypesBySyntax.TryGetValue(typeDeclaration, out var type))
                    {
                        break;
                    }

                    if (IsPublic(typeDeclaration.VisibilityKeyword))
                    {
                        publicTypes[type.Name] = type;
                    }
                    else
                    {
                        privateNames.Add(type.Name);
                    }

                    break;
                }
            }
        }

        foreach (var (variable, isPublic) in _globalVariableVisibility)
        {
            if (isPublic)
            {
                publicVariables[variable.Name] = variable;
            }
            else
            {
                privateNames.Add(variable.Name);
            }
        }

        // Экспорт определяется символом, а не совпадением имени: отвергнутое
        // локальное объявление не должно подменять публичную константу.
        var constants = publicVariables.Values.Where(_boundIntegralConstants.ContainsKey)
            .ToDictionary(variable => variable.Name, variable => _boundIntegralConstants[variable], StringComparer.OrdinalIgnoreCase);
        var stringConstants = publicVariables.Values.Where(_boundStringConstants.ContainsKey)
            .ToDictionary(variable => variable.Name, variable => _boundStringConstants[variable], StringComparer.OrdinalIgnoreCase);
        return new ModuleSymbol(module.Name, publicFunctions, publicTypes, publicVariables, privateNames, constants, stringConstants);

        void RegisterFunction(SyntaxToken? visibilityKeyword, FunctionSymbol function)
        {
            if (!_globalScope.TryLookupFunctionInCurrentScope(function.Name, out var declared)
                || !ReferenceEquals(function, declared))
            {
                return;
            }

            if (IsPublic(visibilityKeyword))
            {
                publicFunctions[function.Name] = function;
            }
            else
            {
                privateNames.Add(function.Name);
            }
        }
    }

    private static bool IsPublic(SyntaxToken? visibilityKeyword)
    {
        return visibilityKeyword?.Kind == SyntaxKind.PublicKeyword;
    }

    private bool TryReportPrivateModuleMember(string name, TextLocation location)
    {
        foreach (var import in _imports)
        {
            if (import.IsPrivateName(name))
            {
                Report(
                    DiagnosticCodes.PrivateModuleMember,
                    $"Имя '{name}' объявлено в модуле '{import.Name}' как PRIVATE и недоступно снаружи. Объявите его как PUBLIC.",
                    location);
                return true;
            }
        }

        return false;
    }
}
