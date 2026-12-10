using Axiom.Semantics;

namespace Axiom.Runtime;

/// <summary>
/// Точный ключ коллекции в приведённом виде. Строки сравниваются точно, с
/// учётом регистра, без удаления пробелов и нормализации Unicode; числа
/// сравниваются по своему типу, поэтому INTEGER и LONG не смешиваются.
/// Один общий ключ используется словарём и множеством, чтобы правила
/// равенства и хеширования не расходились между коллекциями.
/// </summary>
internal readonly struct RuntimeCollectionKey : IEquatable<RuntimeCollectionKey>
{
    private RuntimeCollectionKey(string? text, int integer, long @long, TypeSymbol keyType)
    {
        Text = text;
        Integer = integer;
        Long = @long;
        KeyType = keyType;
    }

    public string? Text { get; }

    public int Integer { get; }

    public long Long { get; }

    public TypeSymbol KeyType { get; }

    public static RuntimeCollectionKey Create(RuntimeValue value, TypeSymbol keyType)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(keyType);

        if (keyType == TypeSymbol.String)
        {
            var text = value.AsString();
            // The INTEGER slot is unused for STRING keys. Cache the exact
            // ordinal hash once; copying a normalized key preserves it.
            return new RuntimeCollectionKey(text, StringComparer.Ordinal.GetHashCode(text), 0L, keyType);
        }

        if (keyType == TypeSymbol.Integer)
        {
            return new RuntimeCollectionKey(null, value.AsInteger(), 0L, keyType);
        }

        return new RuntimeCollectionKey(null, 0, value.AsLong(), keyType);
    }

    // VM уже располагает числовым ключом без упаковки. Несовпадающий
    // тег и строки сохраняют прежнюю проверку RuntimeValue.
    internal static RuntimeCollectionKey Create(VmValue value, TypeSymbol keyType)
    {
        if (keyType == TypeSymbol.Integer && value.Kind == VmValueKind.Integer)
            return new RuntimeCollectionKey(null, value.Integer, 0L, keyType);
        if (keyType == TypeSymbol.Long && value.Kind == VmValueKind.Long)
            return new RuntimeCollectionKey(null, 0, value.Long, keyType);
        return Create(value.Materialize(), keyType);
    }

    public RuntimeValue ToRuntimeValue(TypeSymbol keyType)
    {
        if (keyType == TypeSymbol.String)
        {
            return RuntimeValue.FromString(Text ?? string.Empty);
        }

        return keyType == TypeSymbol.Integer
            ? RuntimeValue.FromInteger(Integer)
            : RuntimeValue.FromLong(Long);
    }

    // Снимок коллекции уже имеет точный тип ключа и независимый массив.
    // Для числовых буферов не создаём RuntimeValue на каждый элемент.
    internal void WriteToArray(RuntimeArrayValue array, int index, TypeSymbol keyType)
    {
        if (keyType == TypeSymbol.String)
            array.TrySetValue1(index, RuntimeValue.FromString(Text ?? string.Empty));
        else if (keyType == TypeSymbol.Integer)
            array.TrySetInteger1(index, Integer);
        else if (keyType == TypeSymbol.Long)
            array.TrySetLong1(index, Long);
        else
            array.TrySetValue1(index, ToRuntimeValue(keyType));
    }

    public bool Equals(RuntimeCollectionKey other)
    {
        if (!ReferenceEquals(KeyType, other.KeyType))
        {
            return false;
        }

        if (KeyType == TypeSymbol.String)
        {
            return string.Equals(Text, other.Text, StringComparison.Ordinal);
        }

        return KeyType == TypeSymbol.Integer
            ? Integer == other.Integer
            : Long == other.Long;
    }

    public override bool Equals(object? obj) => obj is RuntimeCollectionKey other && Equals(other);

    public override int GetHashCode()
    {
        if (KeyType == TypeSymbol.String)
        {
            return Integer;
        }

        return KeyType == TypeSymbol.Integer
            ? Integer
            : Long.GetHashCode();
    }
}
