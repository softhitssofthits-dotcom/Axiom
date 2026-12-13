namespace Axiom.Runtime.Builtins;

internal static class ExactDecimalParser
{
    internal enum Status { Success, InvalidSyntax, OutOfRange }

    // decimal stores an unsigned 96-bit coefficient, a sign and a scale 0..28.
    private static readonly UInt128 MaxCoefficient = ((UInt128)1 << 96) - 1;

    public static Status Parse(string text, Action checkCancellation, out decimal value)
    {
        value = 0m;
        var s = text.AsSpan().Trim();
        if (s.IsEmpty) return Status.InvalidSyntax;

        int i = 0;
        var negative = s[0] == '-';
        if (s[0] is '+' or '-') i++;
        int digits = 0, fractionDigits = 0, trailingZeros = 0;
        int first = -1, last = -1;
        bool point = false;

        // Scan the whole grammar first; malformed input must not become overflow.
        for (; i < s.Length; i++)
        {
            if ((i & 4095) == 0) checkCancellation();
            var c = s[i];
            if (c is 'e' or 'E') break;
            if (c == '.' && !point)
            {
                point = true;
                continue;
            }
            if (!char.IsAsciiDigit(c)) return Status.InvalidSyntax;
            digits++;
            if (point) fractionDigits++;
            if (c == '0')
            {
                trailingZeros++;
            }
            else
            {
                if (first < 0) first = i;
                last = i;
                trailingZeros = 0;
            }
        }
        if (digits == 0) return Status.InvalidSyntax;

        long exponent = 0;
        if (i < s.Length)
        {
            i++;
            var exponentNegative = i < s.Length && s[i] == '-';
            if (i < s.Length && s[i] is '+' or '-') i++;
            if (i == s.Length) return Status.InvalidSyntax;
            // Saturation is beyond any possible string length plus decimal scale.
            // It avoids overflow on arbitrary exponent text without allocating.
            const long exponentLimit = 4_000_000_000L;
            for (; i < s.Length; i++)
            {
                if ((i & 4095) == 0) checkCancellation();
                if (!char.IsAsciiDigit(s[i])) return Status.InvalidSyntax;
                exponent = Math.Min(exponentLimit, exponent * 10 + s[i] - '0');
            }
            if (exponentNegative) exponent = -exponent;
        }

        // Exact zero has a canonical representation regardless of its exponent.
        if (first < 0) return Status.Success;
        long scale = (long)fractionDigits - trailingZeros - exponent;
        if (scale is > 28 or < -28 || last - first + 1 > 30)
            return Status.OutOfRange;

        // Strip only insignificant zero digits. The bounded coefficient fits
        // UInt128 during accumulation, before the explicit 96-bit check.
        UInt128 coefficient = 0;
        for (i = first; i <= last; i++)
        {
            if (s[i] == '.') continue;
            coefficient = coefficient * 10 + (uint)(s[i] - '0');
            if (coefficient > MaxCoefficient) return Status.OutOfRange;
        }
        while (scale < 0)
        {
            coefficient *= 10;
            if (coefficient > MaxCoefficient) return Status.OutOfRange;
            scale++;
        }

        value = new decimal(
            unchecked((int)coefficient),
            unchecked((int)(coefficient >> 32)),
            unchecked((int)(coefficient >> 64)),
            negative, (byte)scale);
        return Status.Success;
    }
}
