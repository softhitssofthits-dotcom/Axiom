using Axiom.Core;
using Axiom.Lexing;
using Axiom.Syntax;

namespace Axiom.Parsing;

public sealed partial class Parser
{
    private readonly IReadOnlyList<SyntaxToken> _tokens;
    private int _position;
    private readonly bool _allowSquareBracketSyntax;

    public Parser(string text, string? document = null)
        : this(text, document, allowSquareBracketSyntax: true)
    {
    }

    private Parser(string text, string? document, bool allowSquareBracketSyntax)
        : this(LexInput(text, document), allowSquareBracketSyntax)
    {
    }

    private static (IReadOnlyList<Token> Tokens, IEnumerable<Diagnostic> Diagnostics) LexInput(string text, string? document)
    {
        var tokens = Lexer.Lex(text, out var diagnostics, document);
        return (tokens, diagnostics);
    }

    private Parser((IReadOnlyList<Token> Tokens, IEnumerable<Diagnostic> Diagnostics) input, bool allowSquareBracketSyntax)
    {
        _allowSquareBracketSyntax = allowSquareBracketSyntax;
        var (lexedTokens, lexerDiagnostics) = input;

        Diagnostics = new DiagnosticBag();
        Diagnostics.AddRange(lexerDiagnostics);

        if (!allowSquareBracketSyntax)
        {
            foreach (var token in lexedTokens.Where(static token => token.Kind is TokenKind.OpenBracketToken or TokenKind.CloseBracketToken))
            {
                Diagnostics.Report(DiagnosticCodes.InvalidCharacter, $"Недопустимый символ: '{token.Text}'.", token.Location);
            }
        }

        _tokens = lexedTokens
            .Where(token => token.Kind is not TokenKind.CommentToken and not TokenKind.BadToken
                && (allowSquareBracketSyntax || token.Kind is not (TokenKind.OpenBracketToken or TokenKind.CloseBracketToken)))
            .Select(static token => new SyntaxToken(
                MapTokenKind(token.Kind),
                token.Text,
                token.Location,
                token.Value))
            .ToArray();
    }

    public DiagnosticBag Diagnostics { get; }

    public static ProgramSyntax Parse(string text, out DiagnosticBag diagnostics)
    {
        return Parse(text, out diagnostics, document: null);
    }

    public static ProgramSyntax Parse(string text, out DiagnosticBag diagnostics, string? document)
    {
        var parser = new Parser(text, document);
        var program = parser.ParseProgram();
        diagnostics = parser.Diagnostics;
        return program;
    }

    // The editor can reuse the lexed snapshot, including its original diagnostics.
    // The token stream must be produced by Lexer.Lex for the exact document.
    internal static ProgramSyntax ParseLexed(IReadOnlyList<Token> tokens, IEnumerable<Diagnostic> lexerDiagnostics, out DiagnosticBag diagnostics)
    {
        var parser = new Parser((tokens, lexerDiagnostics), allowSquareBracketSyntax: true);
        var program = parser.ParseProgram();
        diagnostics = parser.Diagnostics;
        return program;
    }

    internal static ProgramSyntax ParseSquareBracketSyntax(string text, out DiagnosticBag diagnostics, string? document = null)
    {
        var parser = new Parser(text, document, allowSquareBracketSyntax: true);
        var program = parser.ParseProgram();
        diagnostics = parser.Diagnostics;
        return program;
    }

    internal static ProgramSyntax ParseLegacySyntax(string text, out DiagnosticBag diagnostics, string? document = null)
    {
        var parser = new Parser(text, document, allowSquareBracketSyntax: false);
        var program = parser.ParseProgram();
        diagnostics = parser.Diagnostics;
        return program;
    }

    public ProgramSyntax ParseProgram()
    {
        var members = new List<MemberSyntax>();
        var importsClosed = false;

        SkipNewLines();

        while (Current.Kind != SyntaxKind.EndOfFileToken)
        {
            if (IsUnexpectedBoundaryToken())
            {
                ReportUnexpectedToken(Current, "Неожиданный маркер конца блока");
                NextToken();
                SkipNewLines();
                continue;
            }

            if (Current.Kind == SyntaxKind.ImportKeyword)
            {
                if (importsClosed)
                {
                    ReportUnexpectedToken(Current, "оператор IMPORT должен находиться в начале файла до других объявлений");
                }

                members.Add(ParseImportStatement());
                SkipNewLines();
                continue;
            }

            importsClosed = true;
            var start = _position;
            members.Add(ParseMember(allowVisibility: true));

            if (_position == start)
            {
                ReportUnexpectedToken(Current, "Неожиданный токен");
                NextToken();
            }

            SkipNewLines();
        }

        return new ProgramSyntax(members, Match(SyntaxKind.EndOfFileToken, "конец файла"), usesSquareArraySyntax: _allowSquareBracketSyntax);
    }
}
