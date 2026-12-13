using Axiom.Lexing;

namespace Axiom.Formatting;

/// <summary>Physical lines intersecting a multiline literal are not safe for line-only edits.</summary>
public static class MultilineStringLines
{
    public static HashSet<int> Find(string source)
    {
        var lines = new HashSet<int>();
        if (!source.Contains("@\"", StringComparison.Ordinal))
            return lines;

        foreach (var token in Lexer.Lex(source, out _))
        {
            if (token.Kind != TokenKind.StringLiteralToken ||
                !token.Text.StartsWith("@\"", StringComparison.Ordinal) ||
                token.Text.IndexOfAny(['\r', '\n']) < 0)
                continue;

            var line = token.Location.Line;
            lines.Add(line);
            for (var index = 0; index < token.Text.Length; index++)
            {
                if (token.Text[index] == '\r')
                {
                    if (index + 1 < token.Text.Length && token.Text[index + 1] == '\n')
                        index++;
                    lines.Add(++line);
                }
                else if (token.Text[index] == '\n')
                    lines.Add(++line);
            }
        }

        return lines;
    }
}
