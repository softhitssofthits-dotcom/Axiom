using Axiom.Core;
using Axiom.Lexing;
using Axiom.Parsing;
using Axiom.Syntax;

namespace Axiom.Execution;

/// <summary>Bounded, opt-in editor cache. Only exact source text and document
/// name identify a syntax snapshot. Consumers must treat trees as read-only.
/// No bound symbols, file-read results, or compiled code are reused; callers
/// supply freshly read source text.</summary>
public sealed class EditorSyntaxCache
{
    private sealed class Entry
    {
        public readonly Lazy<(ProgramSyntax Tree, Diagnostic[] Diagnostics)> Syntax;
        public readonly Lazy<(IReadOnlyList<Token> Tokens, Diagnostic[] Diagnostics)> Lexed;

        public Entry(string text, string? name)
        {
            Lexed = new(() =>
            {
                var tokens = Lexer.Lex(text, out var diagnostics, name);
                return (Array.AsReadOnly(tokens.ToArray()), diagnostics.ToArray());
            });
            Syntax = new(() =>
            {
                var input = Lexed.Value;
                var tree = Parser.ParseLexed(input.Tokens, input.Diagnostics, out var diagnostics);
                return (tree, diagnostics.ToArray());
            });
        }
    }

    private readonly object _gate = new();
    private readonly Dictionary<(string Text, string? Name), LinkedListNode<((string Text, string? Name) Key, Entry Value)>> _entries = new();
    private readonly LinkedList<((string Text, string? Name) Key, Entry Value)> _lru = new();
    private readonly int _maxEntries, _maxTotalChars, _maxEntryChars;
    private long _totalChars;

    public EditorSyntaxCache(int maxEntries = 16, int maxTotalChars = 1_048_576, int maxEntryChars = 262_144)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTotalChars);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntryChars);
        _maxEntries = maxEntries;
        _maxTotalChars = maxTotalChars;
        _maxEntryChars = Math.Min(maxEntryChars, maxTotalChars);
    }

    public ProgramSyntax Parse(string text, out DiagnosticBag diagnostics, string? name = null)
        => ParseWithTokens(text, out diagnostics, out _, name);

    public ProgramSyntax ParseWithTokens(string text, out DiagnosticBag diagnostics, out IReadOnlyList<Token> tokens, string? name = null)
    {
        var entry = Get(text, name);
        try
        {
            var result = entry.Syntax.Value;
            tokens = entry.Lexed.Value.Tokens;
            diagnostics = new DiagnosticBag();
            diagnostics.AddRange(result.Diagnostics);
            return result.Tree;
        }
        catch
        {
            RemoveFailed(text, name, entry);
            throw;
        }
    }

    public IReadOnlyList<Token> Lex(string text, string? name = null)
    {
        var entry = Get(text, name);
        try { return entry.Lexed.Value.Tokens; }
        catch { RemoveFailed(text, name, entry); throw; }
    }

    private static long Size((string Text, string? Name) key) => (long)key.Text.Length + (key.Name?.Length ?? 0);

    private Entry Get(string text, string? name)
    {
        ArgumentNullException.ThrowIfNull(text);
        var key = (text, name);
        var size = Size(key);
        if (size > _maxEntryChars) return new Entry(text, name);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return existing.Value.Value;
            }
            while (_lru.Last is { } last &&
                   (_entries.Count >= _maxEntries || _totalChars + size > _maxTotalChars))
                Remove(last);
            var entry = new Entry(text, name);
            _entries.Add(key, _lru.AddFirst((key, entry)));
            _totalChars += size;
            return entry;
        }
    }

    private void RemoveFailed(string text, string? name, Entry entry)
    {
        lock (_gate)
            if (_entries.TryGetValue((text, name), out var node) && ReferenceEquals(node.Value.Value, entry))
                Remove(node);
    }

    private void Remove(LinkedListNode<((string Text, string? Name) Key, Entry Value)> node)
    {
        _entries.Remove(node.Value.Key);
        _lru.Remove(node);
        _totalChars -= Size(node.Value.Key);
    }
}
