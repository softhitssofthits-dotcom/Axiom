using System.IO;
using System.Text.Json;
using Axiom.Execution;
using Axiom.Bytecode;
using Axiom.Formatting;
using Axiom.Ide.Contracts;
using Axiom.Ide.Models;
using Axiom.Lexing;
using Axiom.Parsing;
using Axiom.Semantics;

namespace Axiom.DesktopHost;

internal static class DocumentCommands
{
    public static object Execute(string method, JsonElement payload, EditorSyntaxCache syntaxCache)
    {
        if (!payload.TryGetProperty("documentRevision", out var revision) || !revision.TryGetInt32(out _))
            throw new ArgumentException("Отсутствует корректная версия документа.");
        var snapshot = payload.Deserialize<DocumentSnapshot>(new JsonSerializerOptions
            { PropertyNameCaseInsensitive = true }) ?? throw new ArgumentException("Отсутствует снимок документа.");
        if (string.IsNullOrWhiteSpace(snapshot.DocumentId) || snapshot.DocumentId.Length > 128 ||
            snapshot.DocumentRevision < 0 || snapshot.SourceText is null)
            throw new ArgumentException("Некорректный снимок документа.");
        // Only a negative answer for an isolated, valid snapshot permits the
        // main process to omit the foreground delegation helper. Imports or
        // any uncertainty keep the existing behavior.
        if (method == "document.graphicsCapability")
        {
            bool mayOpenGraphics = true;
            if (snapshot.ProjectFilePath is null && (snapshot.ProjectDocuments is null or { Count: 0 }) &&
                snapshot.SourceText.Length <= 262_144)
            {
                _ = syntaxCache.ParseWithTokens(snapshot.SourceText, out var syntaxDiagnostics, out var tokens, snapshot.SourceFilePath);
                mayOpenGraphics = syntaxDiagnostics.Count > 0 || tokens.Any(t =>
                    t.Kind is TokenKind.ScreenKeyword or TokenKind.CanvasKeyword or TokenKind.ImportKeyword);
            }
            return new { snapshot.DocumentId, snapshot.DocumentRevision, mayOpenGraphics };
        }
        if (method == "document.structure")
            return new { snapshot.DocumentId, snapshot.DocumentRevision, structure = EditorDocumentStructure.Analyse(snapshot.SourceText, snapshot.SourceFilePath, syntaxCache) };
        var projectDocuments = ProjectSnapshot.Validate(snapshot.SourceFilePath,snapshot.ProjectDocuments,snapshot.DocumentId);
        var project=snapshot.ProjectFilePath is null?null:AxiomProject.Load(snapshot.ProjectFilePath);
        IReadOnlyList<SourceDocument> Dependencies(string text,string? file,IEnumerable<SourceDocument> open) => project is not null && file is not null ? project.Dependencies(text,file,open,syntaxCache) : SourceProject.LoadDependencies(text,file,open,syntaxCache:syntaxCache);
        string? exportPath = null;
        var executable = method == "document.exportExecutable";
        var executableOptions = executable ? ExecutableExportOptions.Read(payload, project) : null;
        if (method is "document.exportBytecode" or "document.exportExecutable")
        {
            exportPath = payload.GetProperty("outputPath").GetString();
            if (string.IsNullOrWhiteSpace(exportPath) || !Path.IsPathFullyQualified(exportPath) ||
                !Path.GetExtension(exportPath).Equals(executable ? StandaloneProgramFile.Extension : BytecodeProgramFile.Extension, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(executable ? "Ожидался полный путь файла .exe." : "Ожидался полный путь файла .axbc.");
            if (project is not null)
            {
                project.RequireEntry();
                if (snapshot.SourceFilePath is null || !AxiomProject.PathComparer.Equals(
                    Path.GetFullPath(snapshot.SourceFilePath), project.EntryPath))
                    throw new ArgumentException("Точка входа проекта изменилась. Повторите компиляцию.");
            }
        }
        var openDocuments = projectDocuments.Select(document=>new SourceDocument(document.SourceFilePath,document.SourceText)).ToArray();
        var entryText = snapshot.SourceText;
        var entryPath = snapshot.SourceFilePath;
        var navigationDocuments = openDocuments.ToList();
        if (entryPath is not null) navigationDocuments.Add(new SourceDocument(entryPath, entryText));
        if (method is "document.navigation" or "document.analyse" or "document.compile" && snapshot.NavigationEntryPath is { } selected)
        {
            if (!Path.IsPathFullyQualified(selected) || entryPath is null ||
                !string.Equals(Path.GetDirectoryName(Path.GetFullPath(selected)), Path.GetDirectoryName(Path.GetFullPath(entryPath)), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetExtension(selected), ".axm", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Точка входа навигации должна быть файлом .axm в той же папке.");
            var entry = navigationDocuments.FirstOrDefault(d => string.Equals(Path.GetFullPath(d.Name), Path.GetFullPath(selected), StringComparison.OrdinalIgnoreCase));
            if (entry is null && method == "document.navigation")
                throw new ArgumentException("Откройте точку входа навигации в редакторе.");
            entry ??= new SourceDocument(selected, File.ReadAllText(selected));
            entryPath = entry.Name; entryText = entry.Text;
        }
        if (method == "document.navigation")
        {
            var graph = EditorCallGraph.Analyse(entryText, entryPath,
                Dependencies(entryText, entryPath, navigationDocuments), syntaxCache);
            if (!graph.SourceDocuments.Any(d => string.Equals(d.SourceFilePath, snapshot.SourceFilePath, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Текущий файл не входит в IMPORT выбранной точки входа. Выберите другую точку входа навигации.");
            return new { snapshot.DocumentId, snapshot.DocumentRevision, graph.Routines, graph.Calls, graph.IndirectCalls, graph.Complete, graph.SourceDocuments, graph.Symbols };
        }
        if (method == "document.hover")
        {
            var identifiers = syntaxCache.Lex(snapshot.SourceText, snapshot.SourceFilePath)
                .Where(token => token.Kind == TokenKind.IdentifierToken)
                .Select(token => new EditorIdentifier(token.Text, token.Location.Span)).ToArray();
            // Редакторские метаданные строятся на терпимом модульном связывании:
            // посторонняя ошибка в main не должна удалять корректные импорты.
            var binding = EditorModuleBindingService.Bind(snapshot.SourceText, snapshot.SourceFilePath,
                Dependencies(snapshot.SourceText, snapshot.SourceFilePath, openDocuments), syntaxCache);
            var hovers = Binder.GetEditorHovers(binding.Syntax, identifiers, binding.ImportedModules);
            return new { snapshot.DocumentId, snapshot.DocumentRevision, hovers };
        }
        var formatter = new AxiomCodeFormattingService();
        var style = CodeFormattingStyle.Classic;
        if (payload.TryGetProperty("formattingStyle", out var styleValue) &&
            (!Enum.TryParse(styleValue.GetString(), out style) || !Enum.IsDefined(style)))
            throw new ArgumentException("Неизвестный стиль форматирования.");
        if (method == "document.normalizeIdentifiers")
            return new { snapshot.DocumentId, snapshot.DocumentRevision,
                sourceText = NormalizeIdentifiers(snapshot.SourceText, payload) };
        if (method == "document.format")
            return new { snapshot.DocumentId, snapshot.DocumentRevision,
                sourceText = NormalizeIdentifiers(formatter.FormatDocument(snapshot.SourceText, style), payload) };
        if (method == "document.editTransition")
        {
            var previous = payload.GetProperty("previousLineNumber").GetInt32();
            var caret = payload.GetProperty("caretOffset").GetInt32();
            var source = FormatPreviousLine(snapshot.SourceText, previous, formatter, style, ref caret);
            var plan = new BlockEditPlanner(formatter).Plan(source, previous,
                payload.GetProperty("currentLineNumber").GetInt32(),
                caret, style);
            var resultText = NormalizeIdentifiers(source[..plan.Start] + plan.NewText + source[(plan.Start + plan.Length)..], payload);
            var prefix = 0;
            while (prefix < snapshot.SourceText.Length && prefix < resultText.Length && snapshot.SourceText[prefix] == resultText[prefix]) prefix++;
            var suffix = 0;
            while (suffix < snapshot.SourceText.Length - prefix && suffix < resultText.Length - prefix && snapshot.SourceText[^(suffix + 1)] == resultText[^(suffix + 1)]) suffix++;
            return new { snapshot.DocumentId, snapshot.DocumentRevision,
                edits = resultText != snapshot.SourceText ? new[] { new TextEdit(prefix, snapshot.SourceText.Length - prefix - suffix, resultText.Substring(prefix, resultText.Length - prefix - suffix)) } : [],
                plan.NewCaretOffset };
        }
        var dependencies = Dependencies(entryText, entryPath, navigationDocuments);
        // Файл вне графа выбранного запуска остаётся самостоятельным документом.
        if (!string.Equals(entryPath, snapshot.SourceFilePath, StringComparison.OrdinalIgnoreCase) &&
            !dependencies.Any(d => string.Equals(d.Name, snapshot.SourceFilePath, StringComparison.OrdinalIgnoreCase)))
        {
            entryText = snapshot.SourceText; entryPath = snapshot.SourceFilePath;
            dependencies = Dependencies(entryText, entryPath, openDocuments);
        }
        var result = new AxiomExecutionPipeline(syntaxCache).Compile(new CompilationRequest(entryText, includeUsageWarnings: true,
            sourceName: entryPath, additionalDocuments: dependencies));
        var diagnostics = result.Diagnostics.Concat(result.BackendDiagnostics)
            .DistinctBy(d => (d.Code, d.Location.Document, d.Location.Span, d.Message))
            .Select(d => {
                var item = ProgramDiagnosticItem.FromDiagnostic(d);
                var owner=projectDocuments.FirstOrDefault(document=>string.Equals(Path.GetFullPath(document.SourceFilePath),item.SourceFilePath,StringComparison.OrdinalIgnoreCase));
                return new { item.Code, item.Stage, item.Message, item.Line, item.Column,
                    item.Length, item.SpanStart, item.SpanLength,
                    documentId=owner?.DocumentId ?? snapshot.DocumentId, documentRevision=owner?.DocumentRevision ?? snapshot.DocumentRevision,
                    sourceFilePath = item.SourceFilePath ?? snapshot.SourceFilePath,
                    severity = d.Severity.ToString().ToLowerInvariant() };
            }).ToArray();
        if (method is "document.exportBytecode" or "document.exportExecutable")
        {
            if (result.Succeeded)
            {
                var module = result.CompiledProgram!.BytecodeModule!;
                if (executable)
                {
                    var options = executableOptions!;
                    StandaloneProgramFile.Save(exportPath!, Path.Combine(AppContext.BaseDirectory, options.TemplateName), module,
                        options.EmbedResources ? project!.GetStandaloneResources() : null, options.Metadata, options.Mode);
                }
                else
                    BytecodeProgramFile.Save(exportPath!, module);
            }
            return new { snapshot.DocumentId, snapshot.DocumentRevision,
                status = result.Status.ToString(), diagnostics, exportedPath = result.Succeeded ? exportPath : null };
        }
        return new { snapshot.DocumentId, snapshot.DocumentRevision,
            status = result.Status.ToString(), diagnostics };
    }

    private static string NormalizeIdentifiers(string source, JsonElement payload)
    {
        if (!payload.TryGetProperty("smartIdentifierEnabled", out var enabled)) return source;
        if (enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ArgumentException("Некорректное значение настройки умного идентификатора.");
        return enabled.GetBoolean() ? new IdentifierNormalizationService().NormalizeDocument(source) : source;
    }

    private static string FormatPreviousLine(string source, int lineNumber, ICodeFormattingService formatter, CodeFormattingStyle style, ref int caret)
    {
        if (MultilineStringLines.Find(source).Contains(lineNumber)) return source;
        var start = 0;
        for (var line = 1; line < lineNumber; line++)
        {
            var end = source.IndexOfAny(['\r', '\n'], start);
            if (end < 0) return source;
            start = end + (source[end] == '\r' && end + 1 < source.Length && source[end + 1] == '\n' ? 2 : 1);
        }
        if (lineNumber < 1) return source;
        var lineEnd = source.IndexOfAny(['\r', '\n'], start);
        if (lineEnd < 0) lineEnd = source.Length;
        var text = source[start..lineEnd];
        if (string.IsNullOrWhiteSpace(text) || !formatter.IsLineSyntaxValid(text)) return source;
        var formatted = formatter.FormatLine(text, style);
        if (caret >= lineEnd) caret += formatted.Length - text.Length;
        else if (caret > start) caret = start + Math.Min(caret - start, formatted.Length);
        return source[..start] + formatted + source[lineEnd..];
    }
}
