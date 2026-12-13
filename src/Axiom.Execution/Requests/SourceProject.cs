using Axiom.Parsing;
using Axiom.Syntax;

namespace Axiom.Execution;

/// <summary>Загрузка явно импортированных файлов из папки точки входа.</summary>
public static class SourceProject
{
    public static IReadOnlyList<SourceDocument> LoadDependencies(string entryText, string? entryPath,
        IEnumerable<SourceDocument>? openDocuments = null, IReadOnlySet<string>? allowedFiles = null, EditorSyntaxCache? syntaxCache = null)
    {
        ArgumentNullException.ThrowIfNull(entryText);
        if (string.IsNullOrWhiteSpace(entryPath))
        {
            return [];
        }

        var path = Path.GetFullPath(entryPath);
        var directory = Path.GetDirectoryName(path)!;
        var replacements = new Dictionary<string, SourceDocument>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in openDocuments ?? [])
        {
            var documentPath = Path.GetFullPath(document.Name, directory);
            if (!string.Equals(Path.GetDirectoryName(documentPath), directory, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetExtension(documentPath), ".axm", StringComparison.OrdinalIgnoreCase)
                || string.Equals(documentPath, path, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!replacements.TryAdd(documentPath, document))
            {
                throw new ArgumentException($"Документ '{documentPath}' передан в снимке несколько раз.", nameof(openDocuments));
            }
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFileNameWithoutExtension(path) };
        var pending = new Queue<string>();
        var documents = new List<SourceDocument>();
        EnqueueImports(entryText, entryPath);
        var diskFiles = (pending.Count > 0 && Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory).Where(file => string.Equals(Path.GetExtension(file), ".axm", StringComparison.OrdinalIgnoreCase))
                : Enumerable.Empty<string>())
            .Order(StringComparer.Ordinal)
            .ToArray();
        // Не сворачиваем два физических файла, различающихся регистром:
        // Binder должен получить оба и сообщить о конфликте имени модуля.
        // Снимок уже найденного файла не создаёт вторую физическую запись.
        var diskPaths = diskFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = diskFiles
            .Concat(replacements.Keys.Where(file => !diskPaths.Contains(file)))
            .ToLookup(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
        while (pending.TryDequeue(out var name))
        {
            if (!seen.Add(name))
            {
                continue;
            }

            foreach (var modulePath in files[name])
            {
                if(allowedFiles is not null && !allowedFiles.Contains(Path.GetFullPath(modulePath)))
                    throw new ArgumentException("IMPORT обращается к исключённому исходнику: " + modulePath);
                var text = replacements.TryGetValue(modulePath, out var document) ? document.Text : File.ReadAllText(modulePath);
                documents.Add(new SourceDocument(modulePath, text));
                EnqueueImports(text, modulePath);
            }
        }

        return documents;

        void EnqueueImports(string text, string? name)
        {
            var syntax = syntaxCache is null ? Parser.Parse(text, out _) : syntaxCache.Parse(text, out _, name);
            foreach (var import in syntax.Members.OfType<ImportStatementSyntax>())
            {
                if (import.NameToken.Kind == SyntaxKind.IdentifierToken && !string.IsNullOrEmpty(import.ModuleName))
                {
                    pending.Enqueue(import.ModuleName);
                }
            }
        }
    }
}
