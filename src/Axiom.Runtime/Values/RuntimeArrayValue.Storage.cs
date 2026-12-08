using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class RuntimeArrayValue
{
    private ElementStorage CreateDefaultElements(IReadOnlyList<int> lowerBounds, IReadOnlyList<int> upperBounds)
    {
        var length = CalculateLength(lowerBounds, upperBounds);
        var elements = CreateElementStorage(length);

        // Числовые буферы ElementStorage создаются как int[]/long[]/double[].
        // CLR уже инициализирует их нулями, совпадающими со значением Axiom;
        // повторный обход для DOUBLE ещё и создавал обёртку на каждый элемент.
        if (ReferenceEquals(ElementType, TypeSymbol.Integer)
            || ReferenceEquals(ElementType, TypeSymbol.Long)
            || ReferenceEquals(ElementType, TypeSymbol.Double))
        {
            return elements;
        }

        // DECIMAL и календарные значения остаются ссылочными: отдельная
        // обёртка создаётся лишь при первом чтении конкретной ячейки.
        if (ElementStorage.HasLazyDefaults(ElementType))
            return elements;

        if (length > 0 && ElementType == TypeSymbol.String && FixedStringLength is not null)
        {
            // Строка и её RuntimeValue здесь неизменяемы; последующая запись
            // заменяет значение ячейки, не меняя соседние элементы.
            elements.FillValue(RuntimeValue.Default(ElementType, FixedStringLength));
            return elements;
        }

        for (var index = 0; index < elements.Length; index++)
        {
            elements[index] = RuntimeValue.Default(ElementType, FixedStringLength);
        }

        return elements;
    }

    private ElementStorage CreateElementStorage(int length)
    {
        try
        {
            return ElementStorage.Create(length, ElementType);
        }
        catch (OutOfMemoryException)
        {
            throw new ArrayAllocationFailureException(
                $"Не удалось выделить массив из {length} элементов: недостаточно памяти.");
        }
    }

    private static int ValidateElementCount(long length)
    {
        if (length > MaxElementCount)
        {
            throw new ArrayAllocationFailureException(
                $"Не удалось выделить массив: число элементов превышает предел {MaxElementCount}.");
        }

        return (int)length;
    }

    private int GrowCapacity(int minimum)
    {
        var grown = _capacity <= 0 ? 4L : (long)_capacity * 2;

        if (grown < minimum)
        {
            grown = minimum;
        }

        if (grown > MaxElementCount)
        {
            grown = MaxElementCount;
        }

        return (int)grown;
    }

    private void AttachStorage(ElementStorage elements)
    {
        InvalidateStorageLifetime();
        _elements = elements;
        _capacity = elements.Length;
        _shapeRevision = unchecked(_shapeRevision + 1);
        _storageLifetime = new StorageLifetime(_shapeRevision);
    }

    private void InvalidateStorageLifetime()
    {
        if (_storageLifetime is { } lifetime)
        {
            lifetime.Invalidated = true;
        }
    }

    private void RenewStorageLifetime()
    {
        InvalidateStorageLifetime();
        _shapeRevision = unchecked(_shapeRevision + 1);
        _storageLifetime = new StorageLifetime(_shapeRevision);
    }

    private void EnsureAllocated()
    {
        if (!IsAllocated)
        {
            throw new InvalidOperationException("Array is not allocated.");
        }

        if (_storageLifetime is { Invalidated: true })
        {
            throw new ExpiredArrayViewException();
        }
    }

    /// <summary>
    /// Общий признак жизни хранилища: корень заменяет его при выделении,
    /// перевыделении и освобождении, а представления сохраняют ссылку на прежний.
    /// </summary>
    private sealed class StorageLifetime
    {
        public StorageLifetime(long revision = 0)
        {
            Revision = revision;
        }

        public bool Invalidated;

        public long Revision;
    }

    private void EnsureResizableRoot()
    {
        if (IsView)
        {
            throw new InvalidOperationException("Array view cannot be resized or deallocated.");
        }
    }
    private class ElementStorage
    {
        private readonly int[]? _integers;
        private readonly long[]? _longs;
        private readonly double[]? _doubles;
        private readonly RuntimeValue[]? _values;

        public ElementStorage(int length, TypeSymbol elementType)
        {
            if (elementType == TypeSymbol.Integer) _integers = new int[length];
            else if (elementType == TypeSymbol.Long) _longs = new long[length];
            else if (elementType == TypeSymbol.Double) _doubles = new double[length];
            else _values = new RuntimeValue[length];
        }

        public static ElementStorage Create(int length, TypeSymbol elementType) =>
            HasLazyDefaults(elementType)
                ? new LazyElementStorage(length, elementType)
                : new ElementStorage(length, elementType);

        // Дополнительный тип по умолчанию нужен только этим пяти типам.
        // Размер обычного числового или ссылочного ElementStorage не растёт.
        private sealed class LazyElementStorage(int length, TypeSymbol type) : ElementStorage(length, type)
        {
            public TypeSymbol DefaultType { get; } = type;
        }

        public static bool HasLazyDefaults(TypeSymbol type) =>
            type == TypeSymbol.Decimal || type == TypeSymbol.Date || type == TypeSymbol.Time
            || type == TypeSymbol.DateTime || type == TypeSymbol.UtcDateTime;

        private RuntimeValue ReadReference(int index)
        {
            var existing = _values![index];
            if (existing is not null || this is not LazyElementStorage lazy) return existing!;
            var created = RuntimeValue.Default(lazy.DefaultType);
            return Interlocked.CompareExchange(ref _values[index], created, null) ?? created;
        }

        // При переносе в другое хранилище сохраняем не только значение,
        // но и прежнее совместное владение уже созданной (или ещё не
        // наблюдавшейся) обёрткой. Это важно и при перекрывающихся копиях.
        private void MaterializeRange(int index, int count)
        {
            if (this is not LazyElementStorage) return;
            for (var i = 0; i < count; i++)
                _ = ReadReference(index + i);
        }

        public int Length => _integers?.Length ?? _longs?.Length ?? _doubles?.Length ?? _values!.Length;
        public int ReadInteger(int index) => _integers![index];
        public long ReadLong(int index) => _longs![index];
        public double ReadDouble(int index) => _doubles![index];
        public void WriteInteger(int index, int value) => _integers![index] = value;
        public void WriteLong(int index, long value) => _longs![index] = value;
        public void WriteDouble(int index, double value) => _doubles![index] = value;
        public void FillValue(RuntimeValue value) => Array.Fill(_values!, value);

        public void Clear(int index)
        {
            if (_integers is not null) _integers[index] = 0;
            else if (_longs is not null) _longs[index] = 0L;
            else if (_doubles is not null) _doubles[index] = 0d;
            else _values![index] = RuntimeValue.Void;
        }

        public RuntimeValue this[int index]
        {
            get => _integers is not null ? RuntimeValue.FromInteger(_integers[index])
                : _longs is not null ? RuntimeValue.FromLong(_longs[index])
                : _doubles is not null ? RuntimeValue.FromDouble(_doubles[index])
                : ReadReference(index);
            set
            {
                if (_integers is not null) _integers[index] = value.AsInteger();
                else if (_longs is not null) _longs[index] = value.AsLong();
                else if (_doubles is not null) _doubles[index] = value.AsDouble();
                else _values![index] = value;
            }
        }

        public void CopyTo(int sourceIndex, RuntimeValue[] target, int targetIndex, int count)
        {
            if (_values is not null)
            {
                MaterializeRange(sourceIndex, count);
                Array.Copy(_values, sourceIndex, target, targetIndex, count);
            }
            else if (_integers is not null)
                for (var i = 0; i < count; i++) target[targetIndex + i] = RuntimeValue.FromInteger(_integers[sourceIndex + i]);
            else if (_doubles is not null)
                for (var i = 0; i < count; i++) target[targetIndex + i] = RuntimeValue.FromDouble(_doubles[sourceIndex + i]);
            else
                for (var i = 0; i < count; i++) target[targetIndex + i] = RuntimeValue.FromLong(_longs![sourceIndex + i]);
        }

        public static void Copy(ElementStorage source, int sourceIndex, ElementStorage target, int targetIndex, int count)
        {
            if (source._integers is not null && target._integers is not null)
                Array.Copy(source._integers, sourceIndex, target._integers, targetIndex, count);
            else if (source._longs is not null && target._longs is not null)
                Array.Copy(source._longs, sourceIndex, target._longs, targetIndex, count);
            else if (source._doubles is not null && target._doubles is not null)
                Array.Copy(source._doubles, sourceIndex, target._doubles, targetIndex, count);
            else if (source._values is not null && target._values is not null)
            {
                source.MaterializeRange(sourceIndex, count);
                Array.Copy(source._values, sourceIndex, target._values, targetIndex, count);
            }
            else
                for (var i = 0; i < count; i++) target[targetIndex + i] = source[sourceIndex + i];
        }
    }

}
