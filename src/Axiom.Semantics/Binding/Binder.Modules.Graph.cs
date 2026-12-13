using Axiom.Core;

namespace Axiom.Semantics;

// Граф импортов, порядок обхода и обнаружение циклов. Таблица модулей и
// координация проходов остаются в Binder.Modules.cs.
public sealed partial class Binder
{
    /// <summary>
    /// Разрешает IMPORT каждого модуля в существующие модули и сообщает
    /// о самоимпорте и о неизвестном модуле. Повтор одного IMPORT в списке
    /// зависимостей не создаёт второе ребро.
    /// </summary>
    private static Dictionary<string, IReadOnlyList<ModuleSyntax>> BuildImportGraph(
        IReadOnlyDictionary<string, ModuleSyntax> modulesByName,
        DiagnosticBag result)
    {
        var importGraph = new Dictionary<string, IReadOnlyList<ModuleSyntax>>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modulesByName.Values)
        {
            var resolved = new List<ModuleSyntax>();
            foreach (var import in module.Imports)
            {
                if (string.Equals(import.ModuleName, module.Name, StringComparison.OrdinalIgnoreCase))
                {
                    result.Report(
                        DiagnosticCodes.CyclicModuleImport,
                        $"Модуль '{module.Name}' импортирует сам себя.",
                        import.NameToken.Location);
                    continue;
                }

                if (!modulesByName.TryGetValue(import.ModuleName, out var imported))
                {
                    result.Report(
                        DiagnosticCodes.UnknownModule,
                        $"Модуль '{module.Name}' импортирует несуществующий модуль '{import.ModuleName}'.",
                        import.NameToken.Location);
                    continue;
                }

                if (!resolved.Contains(imported))
                {
                    resolved.Add(imported);
                }
            }

            importGraph[module.Name] = resolved;
        }

        return importGraph;
    }

    /// <summary>
    /// Возвращает порядок инициализации: зависимости раньше импортирующих
    /// модулей. Обход начинается от точки входа, поэтому достижимость считается
    /// до посещения остальных модулей; недостижимые модули тоже проверяются,
    /// но их операторы не попадают в общий BoundProgram.
    /// </summary>
    private static List<ModuleSyntax> OrderModules(
        ModuleSyntax entryModule,
        IReadOnlyDictionary<string, ModuleSyntax> modulesByName,
        IReadOnlyDictionary<string, IReadOnlyList<ModuleSyntax>> importGraph,
        DiagnosticBag result,
        out HashSet<string> reachableModules)
    {
        var order = new List<ModuleSyntax>();
        // Active modules map to their frame index; -1 means completed.
        var states = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var stack = new List<(ModuleSyntax Module, int NextDependency)>();
        Visit(entryModule);
        reachableModules = order.Select(module => module.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modulesByName.Values)
        {
            Visit(module);
        }

        return order;

        void Visit(ModuleSyntax root)
        {
            if (states.ContainsKey(root.Name))
            {
                return;
            }

            Push(root);
            while (stack.Count > 0)
            {
                var (module, nextDependency) = stack[^1];
                var dependencies = importGraph[module.Name];
                if (nextDependency == dependencies.Count)
                {
                    states[module.Name] = -1;
                    order.Add(module);
                    stack.RemoveAt(stack.Count - 1);
                    continue;
                }

                stack[^1] = (module, nextDependency + 1);
                var dependency = dependencies[nextDependency];
                if (!states.TryGetValue(dependency.Name, out var state))
                {
                    Push(dependency);
                }
                else if (state >= 0)
                {
                    var cycle = string.Join(" -> ", stack.Skip(state).Select(frame => frame.Module.Name).Append(dependency.Name));
                    var import = module.Imports.First(item =>
                        string.Equals(item.ModuleName, dependency.Name, StringComparison.OrdinalIgnoreCase));
                    result.Report(
                        DiagnosticCodes.CyclicModuleImport,
                        $"Циклический импорт модулей: {cycle}.",
                        import.NameToken.Location);
                }
            }
        }

        void Push(ModuleSyntax module)
        {
            states.Add(module.Name, stack.Count);
            stack.Add((module, 0));
        }
    }
}
