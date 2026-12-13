namespace Axiom.Runtime;

/// <summary>Extracts integer bits from the existing Random stream without scaling a DOUBLE.</summary>
public static class RuntimeRandomBits
{
    public static ulong NextUInt64(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        // Random.Next() has int.MaxValue possible outcomes. Reject the partial
        // final bucket before masking, rather than taking a biased remainder.
        return ((ulong)NextBits(random, 22) << 42)
            | ((ulong)NextBits(random, 21) << 21)
            | NextBits(random, 21);
    }

    private static uint NextBits(Random random, int count)
    {
        var size = 1 << count;
        var limit = int.MaxValue - int.MaxValue % size;
        int value;
        do { value = random.Next(); } while (value >= limit);
        return (uint)(value & (size - 1));
    }
}
