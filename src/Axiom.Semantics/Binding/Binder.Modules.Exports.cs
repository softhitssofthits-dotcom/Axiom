using Axiom.Core;
using Axiom.Syntax;

namespace Axiom.Semantics;

// Импорт, экспорт и приватность модульных имён: внедрение открытых имён
// зависимостей, таблица экспорта модуля и диагностика закрытых имён.
public sealed partial class Binder
{
    private HashSet<Symbol>? _ambiguousImportedSymbols;

    private bool IsAmbiguousImportedSymbol(Symbol symbol) => _ambiguousImportedSymbols?.Contains(symbol) == true;

    // В редакторской проекции ошибочный выбор типа не должен распространяться
    // на поля, методы и конструкторы. Символы с известным типом (например,
    // результат однозначной фабрики) продолжают связываться по идентичности.
    private bool IsAmbiguousEditorType(UserDefinedTypeSymbol type) =>
        _editorStatements is not null && IsAmbiguousImportedSymbol(type);

    private void InjectImportedSymbols(ProgramSyntax syntax)
    {
        if (_imports.Count == 0)
        {
            return;
        }

        var functionOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var variableOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var typeOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var import in _imports)
        {
            foreach (var (name, function) in import.PublicFunctions)
            {
                if (!functionOwners.TryAdd(name, import.Name))
                {
                    ReportAmbiguity("Подпрограмма", name, functionOwners[name], import.Name);
                    if (_globalScope.TryLookupFunctionInCurrentScope(name, out var first) && first is not null)
                        MarkAmbiguous(first);
                    continue;
                }

                if (!_globalScope.TryDeclareFunction(function))
                {
                    Report(
                        DiagnosticCodes.ImportedNameConflict,
                        $"Импортируемое имя '{name}' из модуля '{import.Name}' конфликтует с уже доступным именем.",
                        ImportLocation(import.Name));
                }
            }

            foreach (var (name, variable) in import.PublicVariables)
            {
                if (!variableOwners.TryAdd(name, import.Name))
                {
                    ReportAmbiguity("Переменная или константа", name, variableOwners[name], import.Name);
                    if (_globalScope.TryLookupVariableInCurrentScope(name, out var first) && first is not null)
                        MarkAmbiguous(first);
                    continue;
                }

                if (!_globalScope.TryDeclareVariable(variable))
                {
                    Report(
                        DiagnosticCodes.ImportedNameConflict,
                        $"Импортируемое имя '{name}' из модуля '{import.Name}' конфликтует с уже доступным именем.",
                        ImportLocation(import.Name));
                }
            }

            foreach (var (name, type) in import.PublicTypes)
            {
                if (!typeOwners.TryAdd(name, import.Name))
                {
                    ReportAmbiguity("Тип", name, typeOwners[name], import.Name);
                    MarkAmbiguous(_importedTypes[name]);
                    continue;
                }

                _importedTypes.Add(name, type);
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

        // Сохраняем первый символ для восстановления Binder после ошибки, но
        // не выдаём его как однозначную ссылку в редакторских проекциях.
        void MarkAmbiguous(Symbol symbol) =>
            (_ambiguousImportedSymbols ??= new(ReferenceEqualityComparer.Instance)).Add(symbol);

        TextLocation ImportLocation(string name) =>
            syntax.Members.OfType<ImportStatementSyntax>().FirstOrDefault(item =>
                string.Equals(item.ModuleName, name, StringComparison.OrdinalIgnoreCase))?.NameToken.Location
            ?? _moduleLocation;

        void ReportAmbiguity(string category, string name, string firstOwner, string conflictingOwner)
        {
            Report(DiagnosticCodes.AmbiguousModuleMember,
                $"{category} '{name}' экспортируется модулями '{firstOwner}' и '{conflictingOwner}'. Переименуйте объявление или измените состав импортов.",
                ImportLocation(conflictingOwner));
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
