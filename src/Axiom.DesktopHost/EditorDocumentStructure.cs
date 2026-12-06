using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Axiom.Core;
using Axiom.Execution;
using Axiom.Lexing;
using Axiom.Parsing;
using Axiom.Syntax;

namespace Axiom.DesktopHost;

// Syntax projection only: no binding, compilation or dependency loading.
internal static class EditorDocumentStructure
{
    internal sealed record Declaration(string Name, int LineNo, int EndLineNo,
        string[] Scope, string? Signature, string Description)
    {
        public string? RegionId { get; set; }
    }

    internal sealed record Region(string Id, object[][] Path, string? ParentId, string Name, int LineNo)
    {
        public int EndLineNo { get; set; }
        public bool Closed { get; set; }
    }

    internal sealed record RegionWarning(string Kind, int LineNo);
    internal sealed record Structure(Declaration[] Subs, Declaration[] Functions, Declaration[] Types,
        Region[] Regions, RegionWarning[] RegionWarnings);

    private static readonly JsonSerializerOptions RegionIds = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static Structure? Analyse(string source, string? sourceFilePath, EditorSyntaxCache syntaxCache)
    {
        var syntax = syntaxCache.ParseWithTokens(source, out var diagnostics, out var tokens, sourceFilePath);
        // Recovery can change a declaration's ownership/range. Until a valid tree
        // is available, the renderer retains its tolerant, immediate preview.
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)) return null;

        var comments = tokens
            .Where(t => t.Kind == TokenKind.CommentToken).ToDictionary(t => t.Location.Line);
        var lines = Regex.Split(source, "\r\n|\r|\n");
        var subs = new List<Declaration>();
        var functions = new List<Declaration>();
        var types = new List<Declaration>();

        string Description(int line) => comments.TryGetValue(line, out var comment)
            ? (comment.Text.StartsWith('\'') ? comment.Text[1..] : comment.Text[3..]).Trim()
            : string.Empty;

        string Signature(string kind, SyntaxToken name, SyntaxToken open, SyntaxToken close, bool function)
        {
            var parameters = source[open.Span.End..close.Span.Start].Trim();
            var signature = kind + " " + name.Text + "(" + parameters + ")";
            if (!function) return signature;
            var end = comments.TryGetValue(close.Location.Line, out var comment)
                ? comment.Location.Column - 1 : lines[close.Location.Line - 1].Length;
            var result = lines[close.Location.Line - 1][(close.Location.Column - 1 + close.Text.Length)..end].Trim();
            var match = Regex.Match(result, @"^AS\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return match.Success ? signature + " AS " + match.Groups[1].Value.Trim() : signature;
        }

        void VisitStatements(IEnumerable<StatementSyntax> statements, string[] scope)
        {
            foreach (var statement in statements)
                switch (statement)
                {
                    case LocalSubDeclarationStatementSyntax local: Visit(local.Declaration, scope); break;
                    case LocalFunctionDeclarationStatementSyntax local: Visit(local.Declaration, scope); break;
                }
        }

        void Visit(MemberSyntax member, string[] scope)
        {
            switch (member)
            {
                case SubDeclarationSyntax sub:
                    var subLine = (sub.VisibilityKeyword ?? sub.SubKeyword).Location.Line;
                    subs.Add(new(sub.Identifier.Text, subLine, sub.EndSubKeyword.Location.Line, scope,
                        Signature("SUB", sub.Identifier, sub.OpenParenToken, sub.CloseParenToken, false), Description(sub.SubKeyword.Location.Line)));
                    VisitStatements(sub.Statements, [..scope, sub.Identifier.Text]);
                    break;
                case FunctionDeclarationSyntax function:
                    var functionLine = (function.VisibilityKeyword ?? function.FunctionKeyword).Location.Line;
                    functions.Add(new(function.Identifier.Text, functionLine, function.EndFunctionKeyword.Location.Line, scope,
                        Signature("FUNCTION", function.Identifier, function.OpenParenToken, function.CloseParenToken, true), Description(function.FunctionKeyword.Location.Line)));
                    VisitStatements(function.Statements, [..scope, function.Identifier.Text]);
                    break;
                case TypeDeclarationSyntax type:
                    var typeLine = (type.VisibilityKeyword ?? type.TypeKeyword).Location.Line;
                    types.Add(new(type.Identifier.Text, typeLine, type.EndTypeKeyword.Location.Line, scope, null, Description(type.TypeKeyword.Location.Line)));
                    foreach (var method in type.Methods) Visit(method, [..scope, type.Identifier.Text]);
                    break;
            }
        }

        foreach (var member in syntax.Members) Visit(member, []);
        var declarations = subs.Concat(functions).Concat(types).OrderBy(d => d.LineNo).ToArray();
        var regions = new List<Region>();
        var warnings = new List<RegionWarning>();
        var stack = new Stack<Region>();
        var occurrences = new Dictionary<(string?, string), int>();
        var outer = declarations.Where(d => d.Scope.Length == 0).ToArray();
        var declarationIndex = 0;
        foreach (var (line, comment) in comments.OrderBy(pair => pair.Key))
        {
            while (declarationIndex < outer.Length && outer[declarationIndex].EndLineNo < line) declarationIndex++;
            if (declarationIndex < outer.Length && outer[declarationIndex].LineNo <= line) continue;
            if (!comment.Text.StartsWith('\'') || !string.IsNullOrWhiteSpace(lines[line - 1][..(comment.Location.Column - 1)])) continue;
            var open = Regex.Match(comment.Text, @"^'\s*#region(?:\s+(.*?))?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (open.Success)
            {
                var name = open.Groups[1].Value.Trim();
                if (name.Length == 0) { warnings.Add(new("unnamed", line)); continue; }
                var parent = stack.TryPeek(out var current) ? current : null;
                var lower = name.ToLowerInvariant();
                var key = (parent?.Id, lower);
                var ordinal = occurrences.GetValueOrDefault(key) + 1;
                occurrences[key] = ordinal;
                object[][] path = [..parent?.Path ?? [], [lower, ordinal]];
                var region = new Region(JsonSerializer.Serialize(path, RegionIds), path, parent?.Id, name, line)
                    { EndLineNo = lines.Length };
                regions.Add(region);
                stack.Push(region);
            }
            else if (Regex.IsMatch(comment.Text, @"^'\s*#endregion\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                if (stack.TryPop(out var region)) { region.EndLineNo = line; region.Closed = true; }
                else warnings.Add(new("orphan", line));
            }
        }

        foreach (var region in stack.Reverse()) warnings.Add(new("unclosed", region.LineNo));
        foreach (var declaration in declarations)
            declaration.RegionId = regions.LastOrDefault(r => r.LineNo < declaration.LineNo && r.EndLineNo >= declaration.EndLineNo)?.Id;

        return new(subs.ToArray(), functions.ToArray(), types.ToArray(), regions.ToArray(), warnings.ToArray());
    }
}
