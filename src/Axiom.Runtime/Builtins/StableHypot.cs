namespace Axiom.Runtime.Builtins;

/// <summary>Евклидова норма двух конечных DOUBLE. Масштабирование и
/// дифференциальная поправка следуют идее CPython vector_norm;
/// для двух слагаемых используется FMA и компенсированная сумма.</summary>
internal static class StableHypot
{
    internal static double Compute(double x, double y)
    {
        x = Math.Abs(x);
        y = Math.Abs(y);
        if (x < y) (x, y) = (y, x);
        if (y == 0) return x;
        int e = Math.ILogB(x);
        // ScaleB avoids an overflowing reciprocal, including subnormal inputs.
        double a = Math.ScaleB(x, -e - 1), b = Math.ScaleB(y, -e - 1);
        double aa = a * a, bb = b * b;
        double sum = aa + bb;
        double correction = (aa - sum) + bb + Math.FusedMultiplyAdd(a, a, -aa) + Math.FusedMultiplyAdd(b, b, -bb);
        double h = Math.Sqrt(sum);
        double residual = Math.FusedMultiplyAdd(-h, h, sum) + correction;
        return Math.ScaleB(h + residual / (2 * h), e + 1);
    }
}
