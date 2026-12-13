using Axiom.Semantics;

namespace Axiom.Bytecode;

public enum BytecodeDataType
{
    Integer, Long, Double, Decimal, String, Boolean, Date, Time, DateTime, UtcDateTime
}

internal static class BytecodeDataTypes
{
    public static TypeSymbol Resolve(BytecodeDataType type) => type switch
    {
        BytecodeDataType.Integer => TypeSymbol.Integer,
        BytecodeDataType.Long => TypeSymbol.Long,
        BytecodeDataType.Double => TypeSymbol.Double,
        BytecodeDataType.Decimal => TypeSymbol.Decimal,
        BytecodeDataType.String => TypeSymbol.String,
        BytecodeDataType.Boolean => TypeSymbol.Boolean,
        BytecodeDataType.Date => TypeSymbol.Date,
        BytecodeDataType.Time => TypeSymbol.Time,
        BytecodeDataType.DateTime => TypeSymbol.DateTime,
        BytecodeDataType.UtcDateTime => TypeSymbol.UtcDateTime,
        _ => TypeSymbol.Error
    };

    public static BytecodeDataType Encode(TypeSymbol type)
    {
        foreach (var candidate in Enum.GetValues<BytecodeDataType>())
            if (Resolve(candidate) == type) return candidate;
        throw new ArgumentOutOfRangeException(nameof(type));
    }
}
