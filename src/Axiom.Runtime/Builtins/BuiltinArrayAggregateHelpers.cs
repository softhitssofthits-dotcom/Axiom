using System.Numerics;
using Axiom.Core;
using Axiom.Semantics;

namespace Axiom.Runtime.Builtins;

/// <summary>
/// Реализация агрегатов ARRAYSUM/ARRAYMIN/ARRAYMAX/ARRAYAVERAGE для BytecodeVm.
/// Вызывающий код передаёт два способа сообщения об ошибках:
/// reportArgumentError оборачивает detail в стандартную диагностику аргумента
/// (MB3007 с именем функции), reportResultError получает готовый полный текст
/// для диагностики результата (MB3008).
/// </summary>
internal static class BuiltinArrayAggregateHelpers
{
    public static RuntimeValue Sum(
        RuntimeArrayValue array,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError,
        Action<string, TextLocation> reportResultError)
    {
        try
        {
            if (array.TrySumNative(out var result))
            {
                if (result.Type == TypeSymbol.Double)
                    RequireFinite("ARRAYSUM", result.AsDouble(), location, reportResultError);
                return result;
            }
            if (array.ElementType == TypeSymbol.Decimal && array.TrySumDecimal(out result))
                return result;
        }
        catch (OverflowException)
        {
            reportResultError($"Результат функции ARRAYSUM выходит за диапазон типа {array.ElementType.Name}.", location);
            throw new RuntimeFailureException();
        }
        return SumByCoordinates(array, location, reportArgumentError, reportResultError);
    }

    private static RuntimeValue SumByCoordinates(
        RuntimeArrayValue array,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError,
        Action<string, TextLocation> reportResultError)
    {
        var first = FirstValue(array, "ARRAYSUM", location, reportArgumentError);
        RequireNumeric("ARRAYSUM", first, location, reportArgumentError);

        try
        {
            switch (first.Type)
            {
                case var t when t == TypeSymbol.Integer:
                {
                    var acc = 0;
                    BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array, indices =>
                    {
                        acc = checked(acc + array.GetIntegerDirect(indices));
                    });
                    return RuntimeValue.FromInteger(acc);
                }
                case var t when t == TypeSymbol.Long:
                {
                    var acc = first.AsLong();
                    if (array.ElementType == TypeSymbol.Long)
                    {
                        ForEachIndexAfterFirst(array, indices =>
                            acc = checked(acc + array.GetLongDirect(indices)));
                        return RuntimeValue.FromLong(acc);
                    }
                    ForEachAfterFirst(array, v =>
                    {
                        RequireNumeric("ARRAYSUM", v, location, reportArgumentError);
                        acc = checked(acc + v.AsLong());
                    });
                    return RuntimeValue.FromLong(acc);
                }
                case var t when t == TypeSymbol.Decimal:
                {
                    var acc = first.AsDecimal();
                    if (array.ElementType == TypeSymbol.Decimal)
                    {
                        ForEachIndexAfterFirst(array, indices =>
                        {
                            var value = array.ReadExistingDecimalCell(indices);
                            if (value is null)
                            {
                                // Keep the addition and its exact DECIMAL
                                // representation, rather than skipping zeros.
                                acc += 0m;
                            }
                            else
                            {
                                RequireNumeric("ARRAYSUM", value, location, reportArgumentError);
                                acc += value.AsDecimal();
                            }
                        });
                        return RuntimeValue.FromDecimal(acc);
                    }
                    ForEachAfterFirst(array, v =>
                    {
                        RequireNumeric("ARRAYSUM", v, location, reportArgumentError);
                        acc += v.AsDecimal();
                    });
                    return RuntimeValue.FromDecimal(acc);
                }
                default:
                {
                    var acc = first.AsDouble();
                    if (array.ElementType == TypeSymbol.Double)
                    {
                        ForEachIndexAfterFirst(array, indices => acc += array.GetDoubleDirect(indices));
                        RequireFinite("ARRAYSUM", acc, location, reportResultError);
                        return RuntimeValue.FromDouble(acc);
                    }
                    ForEachAfterFirst(array, v =>
                    {
                        RequireNumeric("ARRAYSUM", v, location, reportArgumentError);
                        acc += v.AsDouble();
                    });
                    RequireFinite("ARRAYSUM", acc, location, reportResultError);
                    return RuntimeValue.FromDouble(acc);
                }
            }
        }
        catch (OverflowException)
        {
            reportResultError($"Результат функции ARRAYSUM выходит за диапазон типа {first.Type.Name}.", location);
            throw new RuntimeFailureException();
        }
    }

    public static RuntimeValue Average(
        RuntimeArrayValue array,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError,
        Action<string, TextLocation> reportResultError)
    {
        if (array.ElementType == TypeSymbol.Integer || array.ElementType == TypeSymbol.Long)
            return AverageIntegral(array, location, reportArgumentError, reportResultError);
        return AverageGrouped(array, location, reportArgumentError, reportResultError);
    }

    private static RuntimeValue AverageGrouped(
        RuntimeArrayValue array,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError,
        Action<string, TextLocation> reportResultError)
    {
        var count = 0L;
        Int128 lowestUnits = 0;
        var primaryShift = 0;
        Int128 primarySum = 0;
        Int128[]? exponentSums = null;
        Dictionary<int, Int128>? smallExponentSums = null;
        var useSmallGroups = array.Length < 128;
        var firstShift = 2046;
        var lastShift = 0;
        void Accumulate(double value)
        {
            RequireFinite("ARRAYAVERAGE", value, location, reportResultError);
            // Каждый конечный DOUBLE точно представим целым числом единиц 2^-1074.
            var bits = BitConverter.DoubleToUInt64Bits(value);
            var exponent = (int)((bits >> 52) & 0x7ff);
            var significand = bits & 0x000fffffffffffffUL;
            if (exponent != 0)
                significand |= 1UL << 52;
            if (significand != 0)
            {
                var signedMantissa = (bits >> 63) == 0 ? (Int128)significand : -(Int128)significand;
                var binaryShift = Math.Max(0, exponent - 1);
                // Мантисса меньше 2^53, число элементов не больше LONG.MaxValue:
                // модуль суммы группы меньше 2^116 и точно помещается в Int128.
                if (binaryShift == 0)
                    lowestUnits += signedMantissa;
                else if (primaryShift == 0 || primaryShift == binaryShift)
                {
                    // Основная группа не требует таблицы из 2046 Int128
                    // или словаря. Остальные группы складываются точно.
                    primaryShift = binaryShift;
                    primarySum += signedMantissa;
                }
                else if (useSmallGroups)
                {
                    smallExponentSums ??= new Dictionary<int, Int128>();
                    smallExponentSums.TryGetValue(binaryShift, out var previous);
                    smallExponentSums[binaryShift] = previous + signedMantissa;
                }
                else
                {
                    exponentSums ??= new Int128[2046];
                    exponentSums[binaryShift] += signedMantissa;
                    firstShift = Math.Min(firstShift, binaryShift);
                    lastShift = Math.Max(lastShift, binaryShift);
                }
            }
            count++;
        }

        if (array.ElementType == TypeSymbol.Double)
        {
            BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array, indices => Accumulate(array.GetDoubleDirect(indices)));
        }
        else if (array.ElementType == TypeSymbol.Decimal)
        {
            BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array, indices =>
            {
                var value = array.ReadExistingDecimalCell(indices);
                if (value is null)
                    Accumulate(0d);
                else
                {
                    RequireNumeric("ARRAYAVERAGE", value, location, reportArgumentError);
                    Accumulate(value.Type == TypeSymbol.Decimal ? (double)value.AsDecimal() : value.AsDouble());
                }
            });
        }
        else
        {
            ForEach(array, v =>
            {
                RequireNumeric("ARRAYAVERAGE", v, location, reportArgumentError);
                Accumulate(v.Type == TypeSymbol.Decimal ? (double)v.AsDecimal() : v.AsDouble());
            });
        }
        if (count == 0)
        {
            reportArgumentError("не может быть пустым выделенным массивом.", location);
            throw new RuntimeFailureException();
        }
        var exactSum = (BigInteger)lowestUnits;
        if (primarySum != 0)
            exactSum += (BigInteger)primarySum << primaryShift;
        if (smallExponentSums is not null)
        {
            foreach (var group in smallExponentSums)
            {
                if (group.Value != 0)
                    exactSum += (BigInteger)group.Value << group.Key;
            }
        }
        if (exponentSums is not null)
        {
            for (var binaryShift = firstShift; binaryShift <= lastShift; binaryShift++)
            {
                if (exponentSums[binaryShift] != 0)
                    exactSum += (BigInteger)exponentSums[binaryShift] << binaryShift;
            }
        }
        return FinishAverage(exactSum, count, location, reportResultError);
    }

    private static RuntimeValue AverageIntegral(
        RuntimeArrayValue array,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError,
        Action<string, TextLocation> reportResultError)
    {
        var count = array.Length;
        if (count == 0)
        {
            // Use the existing traversal to preserve invalid-view checks.
            BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array, static _ => { });
            reportArgumentError("не может быть пустым выделенным массивом.", location);
            throw new RuntimeFailureException();
        }

        // Even int.MaxValue elements of INTEGER fit in a signed long.
        // LONG keeps the documented per-element conversion to DOUBLE,
        // including rounding long.MaxValue to 2^63. Converted values
        // remain integral and their entire sum fits in Int128.
        if (!array.TryAccumulateIntegralAverage(out var sum))
            sum = AccumulateIntegralView(array);

        // A single IEEE division is correctly rounded when both operands
        // are exactly representable. Otherwise use the existing exact
        // rounding path; avoid rounding the integer sum twice.
        const long ExactDoubleInteger = 1L << 53;
        if (sum >= -ExactDoubleInteger && sum <= ExactDoubleInteger)
            return RuntimeValue.FromDouble((double)(long)sum / count);

        return FinishAverage((BigInteger)sum << 1074, count, location, reportResultError);
    }

    private static Int128 AccumulateIntegralView(RuntimeArrayValue array)
    {
        if (array.ElementType == TypeSymbol.Integer)
        {
            long sum = 0;
            BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array,
                indices => sum += array.GetIntegerDirect(indices));
            return sum;
        }

        Int128 longSum = 0;
        BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array,
            indices => longSum += (Int128)(double)array.GetLongDirect(indices));
        return longSum;
    }

    private static RuntimeValue FinishAverage(
        BigInteger exactSum,
        long count,
        TextLocation location,
        Action<string, TextLocation> reportResultError)
    {
        var magnitude = BigInteger.Abs(exactSum);
        var divisor = new BigInteger(count);
        // Выбираем шаг DOUBLE и округляем частное один раз, к ближайшему чётному.
        var power = (int)(magnitude.GetBitLength() - divisor.GetBitLength());
        if (power >= 0 && magnitude < (divisor << power))
            power--;
        var shift = Math.Max(0, power - 52);
        var denominator = divisor << shift;
        var rounded = BigInteger.DivRem(magnitude, denominator, out var remainder);
        var halfway = (remainder << 1).CompareTo(denominator);
        if (halfway > 0 || (halfway == 0 && !rounded.IsEven))
            rounded++;
        var result = Math.ScaleB((double)rounded, shift - 1074);
        if (exactSum.Sign < 0)
            result = -result;
        RequireFinite("ARRAYAVERAGE", result, location, reportResultError);
        return RuntimeValue.FromDouble(result);
    }

    public static RuntimeValue Min(
        RuntimeArrayValue array,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError) =>
        Extreme(array, "ARRAYMIN", location, reportArgumentError, preferLarger: false);

    public static RuntimeValue Max(
        RuntimeArrayValue array,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError) =>
        Extreme(array, "ARRAYMAX", location, reportArgumentError, preferLarger: true);

    private static RuntimeValue Extreme(
        RuntimeArrayValue array,
        string functionName,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError,
        bool preferLarger)
    {
        if (array.TryExtremeNative(preferLarger, out var result))
            return result;
        if (array.TryExtremeReferenceScalar(preferLarger, out result))
            return result;
        return ExtremeByCoordinates(array, functionName, location, reportArgumentError, preferLarger);
    }

    private static RuntimeValue ExtremeByCoordinates(
        RuntimeArrayValue array,
        string functionName,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError,
        bool preferLarger)
    {
        var best = FirstValue(array, functionName, location, reportArgumentError);
        var comparisonKind = ResolveExtremeComparisonKind(functionName, best, location, reportArgumentError);

        if (array.ElementType == TypeSymbol.Integer && best.Type == TypeSymbol.Integer)
        {
            var extreme = best.AsInteger();
            BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array, indices =>
            {
                var value = array.GetIntegerDirect(indices);
                if (preferLarger ? value > extreme : value < extreme)
                    extreme = value;
            });
            return RuntimeValue.FromInteger(extreme);
        }

        if (array.ElementType == TypeSymbol.Long && best.Type == TypeSymbol.Long)
        {
            var extreme = best.AsLong();
            ForEachIndexAfterFirst(array, indices =>
            {
                var value = array.GetLongDirect(indices);
                if (preferLarger ? value > extreme : value < extreme)
                    extreme = value;
            });
            return RuntimeValue.FromLong(extreme);
        }

        if (array.ElementType == TypeSymbol.Double && best.Type == TypeSymbol.Double)
        {
            var extreme = best.AsDouble();
            ForEachIndexAfterFirst(array, indices =>
            {
                var value = array.GetDoubleDirect(indices);
                // CompareTo, not relational operators: retain NaN ordering
                // and the first value's bits on equality (including zero).
                var comparison = extreme.CompareTo(value);
                if (preferLarger ? comparison < 0 : comparison > 0)
                    extreme = value;
            });
            return RuntimeValue.FromDouble(extreme);
        }

        int ReportInvalidComparison(string message, TextLocation errorLocation)
        {
            reportArgumentError(message, errorLocation);
            throw new RuntimeFailureException();
        }
        // Construct the diagnostic adapter once, not for each comparison.
        Func<string, TextLocation, int> invalidComparison = ReportInvalidComparison;
        ForEachAfterFirst(array, v =>
        {
            var comparison = Compare(functionName, best, v, comparisonKind, location, reportArgumentError, invalidComparison);
            if ((preferLarger && comparison < 0) || (!preferLarger && comparison > 0))
            {
                best = v;
            }
        });

        return best;
    }

    /// <summary>
    /// Порядковое сравнение уже поддержано для DATE, TIME и DATETIME обычными
    /// операторами, поэтому агрегаты используют тот же порядок и не переводят
    /// значения в строки. Смешение видов внутри массива невозможно: тип элементов
    /// задаётся объявлением.
    /// </summary>
    private static ExtremeComparisonKind ResolveExtremeComparisonKind(
        string functionName,
        RuntimeValue first,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError)
    {
        if (first.Type == TypeSymbol.String)
        {
            return ExtremeComparisonKind.String;
        }

        if (first.Type == TypeSymbol.Date || first.Type == TypeSymbol.Time
            || first.Type == TypeSymbol.DateTime || first.Type == TypeSymbol.UtcDateTime)
        {
            return ExtremeComparisonKind.Temporal;
        }

        RequireNumeric(functionName, first, location, reportArgumentError);
        return ExtremeComparisonKind.Numeric;
    }

    private enum ExtremeComparisonKind
    {
        Numeric,
        String,
        Temporal
    }

    private static int Compare(
        string functionName,
        RuntimeValue left,
        RuntimeValue right,
        ExtremeComparisonKind comparisonKind,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError,
        Func<string, TextLocation, int> reportInvalidComparison)
    {
        if (comparisonKind == ExtremeComparisonKind.String)
        {
            if (right.Type != TypeSymbol.String)
            {
                ReportUnsupportedElement(functionName, right, location, reportArgumentError);
            }

            return string.CompareOrdinal(left.AsString(), right.AsString());
        }

        if (comparisonKind == ExtremeComparisonKind.Temporal)
        {
            if (right.Type != left.Type)
            {
                ReportUnsupportedElement(functionName, right, location, reportArgumentError);
            }

            return RuntimeValueHelpers.Compare(left, right);
        }

        if (left.Type == TypeSymbol.String || right.Type == TypeSymbol.String)
        {
            ReportUnsupportedElement(functionName, left.Type == TypeSymbol.String ? left : right, location, reportArgumentError);
        }

        return BuiltinNumericHelpers.CompareNumericValues(left, right, location, reportInvalidComparison);
    }

    private static RuntimeValue FirstValue(
        RuntimeArrayValue array,
        string functionName,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError)
    {
        if (array.Length == 0)
        {
            reportArgumentError("не может быть пустым выделенным массивом.", location);
            throw new RuntimeFailureException();
        }

        // The first visible coordinate is the vector of lower bounds.
        // GetValue also validates the storage lifetime of a view.
        return array.GetValue(array.LowerBounds);
    }

    private static void ForEach(RuntimeArrayValue array, Action<RuntimeValue> action)
    {
        BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array, indices => action(array.GetValue(indices)));
    }

    private static void ForEachIndexAfterFirst(RuntimeArrayValue array, Action<IReadOnlyList<int>> action)
    {
        var skippedFirst = false;
        BuiltinArrayHelpers.ForEachArrayIndexSetAscending(array, indices =>
        {
            if (!skippedFirst)
            {
                skippedFirst = true;
                return;
            }
            action(indices);
        });
    }

    private static void ForEachAfterFirst(RuntimeArrayValue array, Action<RuntimeValue> action)
    {
        var skippedFirst = false;
        ForEach(array, v =>
        {
            if (!skippedFirst)
            {
                skippedFirst = true;
                return;
            }

            action(v);
        });
    }

    private static void RequireNumeric(
        string functionName,
        RuntimeValue value,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError)
    {
        var type = value.Type;
        if (type != TypeSymbol.Integer && type != TypeSymbol.Long && type != TypeSymbol.Double && type != TypeSymbol.Decimal)
        {
            ReportUnsupportedElement(functionName, value, location, reportArgumentError);
        }
    }

    private static void RequireFinite(
        string functionName,
        double value,
        TextLocation location,
        Action<string, TextLocation> reportResultError)
    {
        if (!double.IsFinite(value))
        {
            reportResultError($"Результат {functionName} выходит за диапазон DOUBLE.", location);
            throw new RuntimeFailureException();
        }
    }

    private static void ReportUnsupportedElement(
        string functionName,
        RuntimeValue value,
        TextLocation location,
        Action<string, TextLocation> reportArgumentError)
    {
        reportArgumentError(
            $"поддерживает только числовые элементы, получен {value.Type.Name}.",
            location);
        throw new RuntimeFailureException();
    }
}
