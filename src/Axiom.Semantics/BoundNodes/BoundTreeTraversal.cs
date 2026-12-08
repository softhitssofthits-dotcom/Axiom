using System.Collections;
using Axiom.Syntax;

namespace Axiom.Semantics;

/// <summary>
/// Общий типизированный обход связанных и синтаксических деревьев.
/// Используется индексом символов, графом вызовов и мигратором массивов.
/// </summary>
public static partial class BoundTreeTraversal
{
    /// <summary>
    /// Выдаёт корень и каждый достижимый объект не более одного раза.
    /// Родитель предшествует своим потомкам, порядок помещения дочерних
    /// ссылок в стек совпадает с прежним обходом.
    /// </summary>
    /// <remarks>
    /// Контейнеры и последовательности также выдаются; символы, типы и
    /// значения не раскрываются (кроме элементов последовательностей).
    /// Строки и значимые свойства не помещаются в стек.
    /// </remarks>
    public static IEnumerable<object> Descendants(object root)
    {
        ArgumentNullException.ThrowIfNull(root);

        var pending = new Stack<object>();
        pending.Push(root);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var value))
        {
            if (!visited.Add(value)) continue;
            yield return value;

            if (value is IEnumerable sequence && value is not string)
            {
                foreach (var child in sequence)
                {
                    if (child is not null) pending.Push(child);
                }

                continue;
            }

            // Новый тип дерева нельзя незаметно пропустить: для него требуется
            // явная ветвь обхода. Остальные объекты являются непрозрачными листьями.
            if (value is SyntaxNode syntax)
            {
                if (!PushSyntaxChildren(syntax, pending))
                    throw new NotSupportedException($"Unsupported syntax node: {value.GetType().Name}");
            }
            else if (value is BoundNode bound)
            {
                if (!PushBoundNodeChildren(bound, pending))
                    throw new NotSupportedException($"Unsupported bound node: {value.GetType().Name}");
            }
            else if (value is BoundInItem or BoundSelectCaseSelector
                or BoundArrayBound or BoundInterpolatedStringPart or BoundPrintItem
                or BoundRecordLiteralFieldInitializer or BoundScope or BoundSelectCaseClause)
            {
                if (!PushBoundContainerChildren(value, pending))
                    throw new NotSupportedException($"Unsupported bound node: {value.GetType().Name}");
            }
        }
    }

    private static void PushReference<T>(Stack<object> pending, T? child) where T : class
    {
        if (child is not null) pending.Push(child);
    }

    private static void PushReference(Stack<object> pending, object? child)
    {
        if (child is not null and not string and not ValueType)
            pending.Push(child);
    }
}
