using System.Text;
using System.Text.RegularExpressions;
using Axiom.Core;
using Axiom.Semantics;

namespace Axiom.Runtime.Builtins;

internal static class BuiltinStringHelpers
{
    public static RuntimeValue EvaluateLeft(string text, int count)
    {
        if (count <= 0) return RuntimeValue.FromString(string.Empty);
        if (count >= text.Length) return RuntimeValue.FromString(text);
        return RuntimeValue.FromString(text[..count]);
    }

    public static RuntimeValue EvaluateRight(string text, int count)
    {
        if (count <= 0) return RuntimeValue.FromString(string.Empty);
        if (count >= text.Length) return RuntimeValue.FromString(text);
        return RuntimeValue.FromString(text[^count..]);
    }

    public static RuntimeValue EvaluateMid(string text, int start, int count)
    {
        if (start < 1 || start > text.Length || count <= 0)
            return RuntimeValue.FromString(string.Empty);

        var startIndex = start - 1;
        var available = text.Length - startIndex;
        var length = Math.Min(count, available);
        return RuntimeValue.FromString(text.Substring(startIndex, length));
    }

    public static RuntimeValue EvaluateReverse(string text)
    {
        return RuntimeValue.FromString(string.Create(RuntimeStringLimits.Check(text.Length), text,
            static (destination, source) =>
            {
                var offset = 0;
                for (var index = source.Length - 1; index >= 0; index--)
                {
                    if (char.IsLowSurrogate(source[index]) && index > 0 && char.IsHighSurrogate(source[index - 1]))
                    {
                        destination[offset++] = source[index - 1];
                        destination[offset++] = source[index];
                        index--;
                    }
                    else
                    {
                        // Изолированные единицы UTF-16 сохраняются без подмены U+FFFD.
                        destination[offset++] = source[index];
                    }
                }
            }));
    }

    public static RuntimeValue EvaluateInsert(string text, int start, string insert)
    {
        if (start < 0) start = 0;
        if (start > text.Length) start = text.Length;
        RuntimeStringLimits.Check((long)text.Length + insert.Length);
        return RuntimeValue.FromString(text.Insert(start, insert));
    }

    public static RuntimeValue EvaluateRemove(string text, int start, int count)
    {
        if (start < 0 || start >= text.Length || count <= 0)
            return RuntimeValue.FromString(text);

        var length = Math.Min(count, text.Length - start);
        return RuntimeValue.FromString(text.Remove(start, length));
    }

    public static RuntimeValue EvaluateRepeat(string text, int count)
    {
        if (count <= 0 || text.Length == 0)
            return RuntimeValue.FromString(string.Empty);

        var length = RuntimeStringLimits.Check((long)text.Length * count);
        if (text.Length == 1)
            return RuntimeValue.FromString(new string(text[0], length));

        return RuntimeValue.FromString(string.Create(length, text, static (destination, fragment) =>
        {
            // Copy the original fragment once, then double the filled
            // prefix. The final partial copy stays within the exact length.
            fragment.AsSpan().CopyTo(destination);
            var copied = fragment.Length;
            while (copied < destination.Length)
            {
                var next = Math.Min(copied, destination.Length - copied);
                destination[..next].CopyTo(destination.Slice(copied, next));
                copied += next;
            }
        }));
    }

    public static RuntimeValue EvaluateSpace(int count)
    {
        if (count <= 0) return RuntimeValue.FromString(string.Empty);
        return RuntimeValue.FromString(new string(' ', RuntimeStringLimits.Check(count)));
    }

    public static int EvaluateInStr(int start, string text, string fragment)
    {
        if (start < 1 || start > text.Length + 1) return 0;
        if (fragment.Length == 0) return start;
        var index = text.IndexOf(fragment, start - 1, StringComparison.Ordinal);
        return index >= 0 ? index + 1 : 0;
    }

    public static int EvaluateInStrRev(int start, string text, string fragment)
    {
        if (start < 1) return 0;
        if (fragment.Length == 0) return Math.Min(start, text.Length) + 1;
        if (text.Length == 0) return 0;
        var clampedStart = Math.Min(start, text.Length);
        var index = text.LastIndexOf(fragment, clampedStart - 1, StringComparison.Ordinal);
        return index >= 0 ? index + 1 : 0;
    }

    public static int EvaluateSubStrCount(string text, string fragment, Action? checkCancellation = null)
    {
        if (fragment.Length == 0) return 0;
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(fragment, index, StringComparison.Ordinal)) >= 0)
        {
            if ((count & 1023) == 0) checkCancellation?.Invoke();
            count++;
            index += fragment.Length;
        }
        return count;
    }

    public static string TrimByCharacters(string text, string characters, bool trimStart, bool trimEnd)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(characters))
            return text;

        // For small sets a span scan avoids allocating a hash table.
        // The empty-set case above must retain Axiom's no-op semantics.
        if (characters.Length <= 8)
        {
            var span = text.AsSpan();
            var trimChars = characters.AsSpan();
            if (trimStart) span = span.TrimStart(trimChars);
            if (trimEnd) span = span.TrimEnd(trimChars);
            return span.Length == text.Length ? text : span.ToString();
        }

        // A non-matching boundary cannot be trimmed. Avoid constructing
        // a membership table merely to discover an unchanged string.
        var candidates = characters.AsSpan();
        if ((!trimStart || !candidates.Contains(text[0])) &&
            (!trimEnd || !candidates.Contains(text[^1])))
            return text;

        if (text.Length <= 16)
        {
            var span = text.AsSpan();
            if (trimStart) span = span.TrimStart(candidates);
            if (trimEnd) span = span.TrimEnd(candidates);
            return span.Length == text.Length ? text : span.ToString();
        }

        var charSet = new HashSet<char>(characters);
        var start = 0;
        var end = text.Length - 1;

        if (trimStart)
        {
            while (start <= end && charSet.Contains(text[start])) start++;
        }

        if (trimEnd)
        {
            while (end >= start && charSet.Contains(text[end])) end--;
        }

        if (start > end) return string.Empty;
        if (start == 0 && end == text.Length - 1) return text;
        return text.Substring(start, end - start + 1);
    }

    public static RuntimeValue EvaluateContains(string text, string fragment)
    {
        return RuntimeValue.FromBoolean(text.Contains(fragment, StringComparison.Ordinal));
    }

    public static RuntimeValue EvaluateStartsWith(string text, string fragment)
    {
        return RuntimeValue.FromBoolean(text.StartsWith(fragment, StringComparison.Ordinal));
    }

    public static RuntimeValue EvaluateEndsWith(string text, string fragment)
    {
        return RuntimeValue.FromBoolean(text.EndsWith(fragment, StringComparison.Ordinal));
    }

    public static string EvaluateReplace(string text, string oldValue, string newValue, Action? checkCancellation = null)
    {
        if (newValue.Length > oldValue.Length)
            RuntimeStringLimits.Check(text.Length + (long)EvaluateSubStrCount(text, oldValue, checkCancellation) * (newValue.Length - oldValue.Length));
        return text.Replace(oldValue, newValue, StringComparison.Ordinal);
    }

    public static string TrimWhitespace(string text) => text.Trim();

    public static string LeftTrimWhitespace(string text) => text.TrimStart();

    public static string RightTrimWhitespace(string text) => text.TrimEnd();

    public static bool IsNumeric(string text) =>
        text.IndexOf('\0') < 0 && double.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var value) && double.IsFinite(value);

    public static double ParseVal(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0d;

        var trimmed = text.AsSpan().Trim();

        if (double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
            return double.IsFinite(value) ? value : 0d;

        var i = 0;
        var hasDigits = false;

        if (i < trimmed.Length && (trimmed[i] == '+' || trimmed[i] == '-'))
            i++;

        while (i < trimmed.Length && char.IsAsciiDigit(trimmed[i]))
        {
            hasDigits = true;
            i++;
        }

        if (i < trimmed.Length && trimmed[i] == '.')
        {
            i++;
            while (i < trimmed.Length && char.IsAsciiDigit(trimmed[i]))
            {
                hasDigits = true;
                i++;
            }
        }

        if (!hasDigits) return 0d;

        if (i < trimmed.Length && (trimmed[i] == 'e' || trimmed[i] == 'E'))
        {
            var exponentStart = i;
            i++;
            if (i < trimmed.Length && (trimmed[i] == '+' || trimmed[i] == '-'))
                i++;

            var exponentDigitsStart = i;
            while (i < trimmed.Length && char.IsAsciiDigit(trimmed[i]))
                i++;
            if (i == exponentDigitsStart) i = exponentStart;
        }

        if (i < trimmed.Length)
            trimmed = trimmed[..i];

        return double.TryParse(trimmed, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed) ? parsed : 0d;
    }
}
