namespace Axiom.Runtime;

public interface IRuntimeRandom
{
    double NextRandomDouble();

    // Existing double-only hosts remain usable for RND(). Integer sampling
    // requires an explicit bit source; never manufacture bits from a DOUBLE.
    ulong NextRandomUInt64() => throw new NotSupportedException("Random bit source is not available.");

    // Оператор RANDOMIZE сеет источник заново: последующая последовательность
    // NextRandomDouble становится воспроизводимой для одного и того же seed.
    void Reseed(int seed);
}
