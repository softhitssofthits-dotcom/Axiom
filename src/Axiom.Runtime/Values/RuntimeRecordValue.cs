using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed class RuntimeRecordValue : IRuntimeStoredValue
{
    private RuntimeValue[] _fields;
    private static readonly object SharedSnapshotFields = new();
    // Состояние числовых записей занимает одну ссылку: null, общий
    // неизменяемый счётчик прогрева или принадлежащий записи буфер.
    private static readonly object[] NumericWriteMarkers =
        Enumerable.Range(1, 1024).Select(static n => (object)n).ToArray();
    private object? _numericStorage;

    private RuntimeRecordValue(UserDefinedTypeSymbol type)
    {
        ArgumentNullException.ThrowIfNull(type);
        Type = type;
        _fields = new RuntimeValue[type.Fields.Count];
    }

    private RuntimeRecordValue(RuntimeRecordValue source)
    {
        Type = source.Type;
        _fields = source._fields;
        _numericStorage = source._numericStorage = SharedSnapshotFields;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal RuntimeRecordValue? TryShareAtomicFieldsForSnapshot() =>
        _fields.Length >= 4 ? ShareWideAtomicFields() : null;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private RuntimeRecordValue? ShareWideAtomicFields()
    {
        // Do not interfere with numeric warm-up markers or packed fields.
        if (_numericStorage is not null && !ReferenceEquals(_numericStorage, SharedSnapshotFields))
            return null;
        if (!ReferenceEquals(_numericStorage, SharedSnapshotFields))
        {
            var fields = Type.Fields;
            var fieldArray = fields as TypeFieldSymbol[];
            for (int fieldIndex = 0, fieldCount = fields.Count; fieldIndex < fieldCount; fieldIndex++)
            {
                var field = fieldArray is not null ? fieldArray[fieldIndex] : fields[fieldIndex];
                var value = _fields[field.Ordinal];
                if (field.FixedStringLength is not null || value is null || value.RequiresCopyForStorage)
                    return null;
                var type = value.Type;
                if (type != TypeSymbol.Integer && type != TypeSymbol.Long && type != TypeSymbol.Double
                    && type != TypeSymbol.Decimal && type != TypeSymbol.Boolean && type != TypeSymbol.String
                    && type != TypeSymbol.Date && type != TypeSymbol.Time && type != TypeSymbol.DateTime
                    && type != TypeSymbol.UtcDateTime && type != TypeSymbol.RuntimeError && type != TypeSymbol.Void)
                    return null;
            }
        }
        return new RuntimeRecordValue(this);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void DetachSnapshotFields()
    {
        _fields = (RuntimeValue[])_fields.Clone();
        _numericStorage = null;
    }

    public UserDefinedTypeSymbol Type { get; }

    public static RuntimeRecordValue CreateDefault(UserDefinedTypeSymbol type)
    {
        ArgumentNullException.ThrowIfNull(type);

        // Если вложенных записей нет, рекурсивный обход невозможен и набор
        // активных типов не нужен. Для остальных случаев сохраняется общий путь.
        var fields = type.Fields;
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Type is UserDefinedTypeSymbol)
            {
                return CreateDefault(type, []);
            }
        }

        var record = new RuntimeRecordValue(type);
        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            record._fields[field.Ordinal] = CreateDefaultFieldValue(field, null);
        }

        return record;
    }

    private static RuntimeRecordValue CreateDefault(UserDefinedTypeSymbol type, HashSet<UserDefinedTypeSymbol> activeTypes)
    {
        if (!activeTypes.Add(type))
        {
            throw new InvalidOperationException($"Cannot create recursive default value for TYPE '{type.Name}'.");
        }

        var record = new RuntimeRecordValue(type);

        foreach (var field in type.Fields)
        {
            record._fields[field.Ordinal] = CreateDefaultFieldValue(field, activeTypes);
        }

        activeTypes.Remove(type);
        return record;
    }

    /// <summary>
    /// Сбрасывает все поля записи к значениям по умолчанию на месте. Вызывается
    /// для слота переменной, объявленной в цикле, пока запись не ушла за
    /// пределы слота: копии, сделанные при присваиваниях, остаются независимыми.
    /// </summary>
    internal void ResetToDefaults()
    {
        foreach (var field in Type.Fields)
        {
            SetSnapshotField(field, CreateDefaultFieldValue(field, null));
        }
    }

    /// <summary>
    /// Создаёт запись для снимка состояния. Поля заполняются отдельно методом
    /// <see cref="SetSnapshotField"/> без правил присваивания: вызывающая сторона
    /// сама строит независимый граф значений.
    /// </summary>
    internal static RuntimeRecordValue CreateForSnapshot(UserDefinedTypeSymbol type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new RuntimeRecordValue(type);
    }

    internal void SetSnapshotField(TypeFieldSymbol field, RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(value);
        var state = _numericStorage;
        if (state is null)
        {
            _fields[field.Ordinal] = value;
            return;
        }
        if (ReferenceEquals(state, SharedSnapshotFields)) DetachSnapshotFields();
        _fields[field.Ordinal] = value;
        if (state is VmValue[] numericFields) numericFields[field.Ordinal] = default;
    }

    public RuntimeValue GetField(TypeFieldSymbol field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var ordinal = field.Ordinal;
        var stored = _fields[ordinal];
        if (stored is null && _numericStorage is VmValue[] numericFields && numericFields[ordinal].Kind != VmValueKind.Empty)
            stored = _fields[ordinal] = numericFields[ordinal].Materialize();
        return stored!;
    }

    public void SetField(TypeFieldSymbol field, RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(value);
        SetSnapshotField(field, CloneFieldValue(field, value));
    }

    // Только поля, реально изменённые числовой инструкцией, требуют
    // дополнительного буфера. Обычные записи и копии остаются ссылочными.
    internal bool TrySetNumericField(TypeFieldSymbol field, VmValue value)
    {
        if (value.Object is not null || !(value.Kind == VmValueKind.Integer && field.Type == TypeSymbol.Integer
            || value.Kind == VmValueKind.Long && field.Type == TypeSymbol.Long
            || value.Kind == VmValueKind.Double && field.Type == TypeSymbol.Double
            || value.Kind == VmValueKind.Decimal && field.Type == TypeSymbol.Decimal))
            return false;

        // Не выделяем буфер для одноразовой записи в холодный объект.
        // Широкая запись должна сначала накопить число числовых записей,
        // сравнимое с размером её буфера.
        if (ReferenceEquals(_numericStorage, SharedSnapshotFields)) DetachSnapshotFields();
        if (_numericStorage is not VmValue[] numericFields)
        {
            var writes = _numericStorage is int previous ? previous : 0;
            if (writes < Math.Min(_fields.Length, NumericWriteMarkers.Length))
            {
                _numericStorage = NumericWriteMarkers[writes];
                return false;
            }
            _numericStorage = numericFields = new VmValue[_fields.Length];
        }

        var ordinal = field.Ordinal;
        numericFields[ordinal] = value;
        _fields[ordinal] = null!;
        return true;
    }

    internal bool TryGetNumericField(TypeFieldSymbol field, out VmValue value)
    {
        if (_numericStorage is VmValue[] numericFields && _fields[field.Ordinal] is null)
        {
            value = numericFields[field.Ordinal];
            return value.Kind != VmValueKind.Empty;
        }
        value = default;
        return false;
    }

    public RuntimeRecordValue Clone()
    {
        return RuntimeValueCopier.Copy(RuntimeValue.FromRecord(Type, this)).AsRecord();
    }

    private static RuntimeValue CreateDefaultFieldValue(TypeFieldSymbol field, HashSet<UserDefinedTypeSymbol>? activeTypes)
    {
        ArgumentNullException.ThrowIfNull(field);

        if (field.HasDefaultValue)
        {
            return CreateConfiguredDefaultFieldValue(field);
        }

        if (field.Type is UserDefinedTypeSymbol nestedType)
        {
            ArgumentNullException.ThrowIfNull(activeTypes);
            return RuntimeValue.FromRecord(nestedType, CreateDefault(nestedType, activeTypes));
        }

        if (field is
            {
                IsFixedArray: true,
                Type: ArrayTypeSymbol arrayType,
                FixedArrayLowerBounds: { } lowerBounds,
                FixedArrayUpperBounds: { } upperBounds
            })
        {
            return RuntimeValue.FromArray(
                arrayType,
                new RuntimeArrayValue(arrayType.ElementType, field.FixedStringLength, lowerBounds, upperBounds));
        }

        return RuntimeValue.Default(field.Type, field.FixedStringLength);
    }

    private static RuntimeValue CreateConfiguredDefaultFieldValue(TypeFieldSymbol field)
    {
        ArgumentNullException.ThrowIfNull(field);

        if (field.Type == TypeSymbol.Integer)
        {
            return RuntimeValue.FromInteger((int)field.DefaultValue!);
        }

        if (field.Type == TypeSymbol.Long)
        {
            return RuntimeValue.FromLong((long)field.DefaultValue!);
        }

        if (field.Type == TypeSymbol.Double)
        {
            return RuntimeValue.FromDouble((double)field.DefaultValue!);
        }

        if (field.Type == TypeSymbol.Decimal)
        {
            return RuntimeValue.FromDecimal((decimal)field.DefaultValue!);
        }

        if (field.Type == TypeSymbol.String)
        {
            var text = (string)field.DefaultValue!;
            return RuntimeValue.FromString(
                field.FixedStringLength is { } length
                    ? RuntimeValue.NormalizeFixedString(text, length)
                    : text);
        }

        if (field.Type == TypeSymbol.Boolean)
        {
            return RuntimeValue.FromBoolean((bool)field.DefaultValue!);
        }

        if (field.Type == TypeSymbol.Date)
        {
            return RuntimeValue.FromDate((DateOnly)field.DefaultValue!);
        }

        if (field.Type == TypeSymbol.Time)
        {
            return RuntimeValue.FromTime((TimeOnly)field.DefaultValue!);
        }

        if (field.Type == TypeSymbol.DateTime)
        {
            return RuntimeValue.FromDateTime((DateTime)field.DefaultValue!);
        }

        if (field.Type == TypeSymbol.UtcDateTime)
        {
            return RuntimeValue.FromUtcDateTime((DateTime)field.DefaultValue!);
        }

        throw new InvalidOperationException($"TYPE field '{field.Name}' has unsupported default value type '{field.Type.Name}'.");
    }

    private static RuntimeValue CloneFieldValue(TypeFieldSymbol field, RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(value);

        if (field.Type is ArrayTypeSymbol stringArrayType && field.FixedStringLength is not null)
        {
            return RuntimeValue.FromArray(stringArrayType, value.AsArray().Clone(field.FixedStringLength));
        }

        if (field.IsFixedArray && field.Type is ArrayTypeSymbol arrayType)
        {
            return RuntimeValue.FromArray(arrayType, value.AsArray().Clone());
        }

        return value.CopyForStorage(field.FixedStringLength);
    }
}
