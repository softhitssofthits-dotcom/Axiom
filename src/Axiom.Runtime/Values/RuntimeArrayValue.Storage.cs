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
        _shapeRevision = unchecked(_shapeRevision + 1);
        // Until a view or snapshot map has observed this token, only the root
        // owns it. Numeric revisions still invalidate all saved BYREF addresses.
        if (_storageLifetime is { Published: false, Invalidated: false } privateLifetime)
        {
            privateLifetime.Revision = _shapeRevision;
            return;
        }
        InvalidateStorageLifetime();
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
        public bool Published;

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
        private int[]? _integers;
        private long[]? _longs;
        private double[]? _doubles;
        // Reference arrays hold their RuntimeValue[] here. Native arrays
        // normally leave this slot empty; a published native buffer may
        // instead use it for a page table. The storage object does not grow.
        private object? _valuesOrPages;
        private RuntimeValue[] ReferenceValues => (RuntimeValue[])_valuesOrPages!;
        private bool _sharedSnapshotBuffer;
        private bool _referencePages;
        private const int MinimumPagedSnapshotLength = 16_384;

        // Only a debugger snapshot can share a physical buffer between two
        // independent storage objects. All views of one generation still
        // reference the same storage object, so detachment is visible to them.
        private const int MinimumSharedSnapshotLength = 1024;

        private ElementStorage(ElementStorage source)
        {
            _integers = source._integers;
            _longs = source._longs;
            _doubles = source._doubles;
            _valuesOrPages = source._valuesOrPages;
            _referencePages = source._referencePages;
            _sharedSnapshotBuffer = source._sharedSnapshotBuffer = true;
        }

        public ElementStorage? TryShareForSnapshot(int length)
        {
            if (length < MinimumSharedSnapshotLength || length != Length)
                return null;

            if (_integers is not null || _longs is not null || _doubles is not null)
                return new ElementStorage(this);

            if (this is LazyElementStorage lazy)
            {
                // An unchanged shared buffer has already been validated.
                // Otherwise validate actual non-null values (public setters need
                // not enforce the declared type). Shared defaults are published
                // only on observation or before a physical copy.
                // No type tracking is needed on the normal write path.
                if (!_sharedSnapshotBuffer && !_referencePages)
                {
                    var values = ReferenceValues;
                    var allMaterialized = true;
                    for (var index = 0; index < length; index++)
                    {
                        var value = values[index];
                        if (value is null)
                            allMaterialized = false;
                        else if (value.Type != lazy.DefaultType && value.Type != TypeSymbol.Void)
                            return null;
                    }
                    lazy.AllMaterialized = allMaterialized;
                }
                return new LazyElementStorage(lazy);
            }

            return null;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void EnsureWritable()
        {
            if (_sharedSnapshotBuffer)
                DetachSnapshotBuffer();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void DetachSnapshotBuffer()
        {
            try
            {
                // Bulk destinations must be contiguous, including overlapping
                // moves. Flatten only this generation, never a shared table.
                if (this is LazyElementStorage { AllMaterialized: false })
                    MaterializeRange(0, Length);
                if (_valuesOrPages is SnapshotPages<int> integers) _integers = integers.Flatten();
                else if (_valuesOrPages is SnapshotPages<long> longs) _longs = longs.Flatten();
                else if (_valuesOrPages is SnapshotPages<double> doubles) _doubles = doubles.Flatten();
                else if (_referencePages) _valuesOrPages = ((SnapshotPages<RuntimeValue>)_valuesOrPages!).Flatten();
                else if (_integers is not null) _integers = (int[])_integers.Clone();
                else if (_longs is not null) _longs = (long[])_longs.Clone();
                else if (_doubles is not null) _doubles = (double[])_doubles.Clone();
                else _valuesOrPages = ReferenceValues.Clone();
            }
            catch (OutOfMemoryException)
            {
                throw new ArrayAllocationFailureException(
                    $"Не удалось выделить массив из {Length} элементов: недостаточно памяти.");
            }
            if (_valuesOrPages is SnapshotPages) _valuesOrPages = null;
            _referencePages = false;
            _sharedSnapshotBuffer = false;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void WriteNative<T>(ref T[]? buffer, int index, T value)
        {
            try
            {
                if (_valuesOrPages is SnapshotPages<T> pages)
                {
                    if (_sharedSnapshotBuffer)
                        pages = new SnapshotPages<T>(pages);
                    else if (pages.ShouldFlatten)
                    {
                        // A broad write pass no longer benefits from sparse
                        // detachment. Resume contiguous writes for this generation.
                        var contiguous = pages.Flatten();
                        contiguous[index] = value;
                        buffer = contiguous;
                        _valuesOrPages = null;
                        return;
                    }
                    pages.Write(index, value);
                    _valuesOrPages = pages;
                    _sharedSnapshotBuffer = false;
                }
                else if (_sharedSnapshotBuffer && buffer!.Length >= MinimumPagedSnapshotLength)
                {
                    var next = new SnapshotPages<T>(buffer);
                    next.Write(index, value);
                    _valuesOrPages = next;
                    // Retain the native-kind marker without duplicating
                    // ownership of the old contiguous buffer.
                    buffer = Array.Empty<T>();
                    _sharedSnapshotBuffer = false;
                }
                else
                {
                    EnsureWritable();
                    buffer![index] = value;
                }
            }
            catch (OutOfMemoryException)
            {
                throw new ArrayAllocationFailureException(
                    $"Не удалось выделить массив из {Length} элементов: недостаточно памяти.");
            }
        }

        private abstract class SnapshotPages(int length)
        {
            public int Length { get; } = length;
        }

        // A sparse page table overlays an immutable base. Only the table and
        // touched pages are copied when a debugger generation is published.
        // No paged storage is allocated on an ordinary, unshared array.
        private sealed class SnapshotPages<T> : SnapshotPages
        {
            private const int PageShift = 10;
            public const int PageSize = 1 << PageShift;
            private const int PageMask = PageSize - 1;
            private T[]? _base;
            private readonly T[]?[] _pages;
            private readonly bool[] _privatePages;
            private int _populated;
            private int _privateCount;
            // Track only a complete sequential prefix of reference writes.
            // Sparse edits retain the existing four-page threshold.
            private int _sequentialPrefix;
            public bool ShouldFlatten => _privateCount >= 4 || _sequentialPrefix >= 2 * PageSize;

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
            private void TrackReferencePrefix(int index)
            {
                if (typeof(T) == typeof(RuntimeValue) && _sequentialPrefix >= 0)
                    _sequentialPrefix = index == _sequentialPrefix ? index + 1 : -1;
            }

            public SnapshotPages(T[] buffer) : base(buffer.Length)
            {
                _base = buffer;
                _pages = new T[]?[(buffer.Length + PageMask) / PageSize];
                _privatePages = new bool[_pages.Length];
            }

            public SnapshotPages(SnapshotPages<T> source) : base(source.Length)
            {
                _base = source._base;
                _pages = (T[]?[])source._pages.Clone();
                _privatePages = new bool[_pages.Length];
                _populated = source._populated;
            }

            public T Read(int index)
            {
                var page = _pages[index >> PageShift];
                return page is null ? _base![index] : page[index & PageMask];
            }

            public ref T GetCellReference(int index)
            {
                var page = _pages[index >> PageShift];
                if (page is null) return ref _base![index];
                return ref page[index & PageMask];
            }

            public Span<T> GetBlock(int index, int count)
            {
                var offset = index & PageMask;
                var length = Math.Min(count, PageSize - offset);
                var page = _pages[index >> PageShift];
                return page is null ? _base!.AsSpan(index, length) : page.AsSpan(offset, length);
            }

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
            public bool TryWritePrivate(int index, T value)
            {
                var number = index >> PageShift;
                if (!_privatePages[number]) return false;
                _pages[number]![index & PageMask] = value;
                TrackReferencePrefix(index);
                return true;
            }

            public void Write(int index, T value)
            {
                var number = index >> PageShift;
                var page = _pages[number];
                if (!_privatePages[number])
                    page = DetachPage(number, page);
                page![index & PageMask] = value;
                TrackReferencePrefix(index);
            }

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            private T[] DetachPage(int number, T[]? page)
            {
                try
                {
                    var start = number << PageShift;
                    var copy = new T[Math.Min(PageSize, Length - start)];
                    if (page is null)
                    {
                        Array.Copy(_base!, start, copy, 0, copy.Length);
                        _populated++;
                    }
                    else
                        Array.Copy(page, copy, copy.Length);
                    _pages[number] = copy;
                    _privatePages[number] = true;
                    _privateCount++;
                    if (_populated == _pages.Length)
                        _base = null;
                    return copy;
                }
                catch (OutOfMemoryException)
                {
                    throw new ArrayAllocationFailureException(
                        $"Не удалось выделить массив из {Length} элементов: недостаточно памяти.");
                }
            }

            public void CopyTo(int sourceIndex, T[] target, int targetIndex, int count)
            {
                while (count > 0)
                {
                    var offset = sourceIndex & PageMask;
                    var block = Math.Min(count, PageSize - offset);
                    var page = _pages[sourceIndex >> PageShift];
                    if (page is null) Array.Copy(_base!, sourceIndex, target, targetIndex, block);
                    else Array.Copy(page, offset, target, targetIndex, block);
                    sourceIndex += block;
                    targetIndex += block;
                    count -= block;
                }
            }

            public T[] Flatten()
            {
                var result = new T[Length];
                CopyTo(0, result, 0, Length);
                return result;
            }
        }

        public ElementStorage(int length, TypeSymbol elementType)
        {
            if (elementType == TypeSymbol.Integer) _integers = new int[length];
            else if (elementType == TypeSymbol.Long) _longs = new long[length];
            else if (elementType == TypeSymbol.Double) _doubles = new double[length];
            else _valuesOrPages = new RuntimeValue[length];
        }

        public static ElementStorage Create(int length, TypeSymbol elementType) =>
            HasLazyDefaults(elementType)
                ? new LazyElementStorage(length, elementType)
                : new ElementStorage(length, elementType);

        // Дополнительный тип по умолчанию нужен только этим пяти типам.
        // Размер обычного числового или ссылочного ElementStorage не растёт.
        private sealed class LazyElementStorage : ElementStorage
        {
            public LazyElementStorage(int length, TypeSymbol type) : base(length, type)
            {
                DefaultType = type;
            }

            public LazyElementStorage(LazyElementStorage source) : base(source)
            {
                DefaultType = source.DefaultType;
                AllMaterialized = source.AllMaterialized;
            }

            public TypeSymbol DefaultType { get; }
            public bool AllMaterialized;
        }

        public static bool HasLazyDefaults(TypeSymbol type) =>
            type == TypeSymbol.Decimal || type == TypeSymbol.Date || type == TypeSymbol.Time
            || type == TypeSymbol.DateTime || type == TypeSymbol.UtcDateTime;

        private RuntimeValue ReadReference(int index)
        {
            if (_referencePages)
                return ReadPagedReference(index);
            var values = ReferenceValues;
            var existing = values[index];
            if (existing is not null || this is not LazyElementStorage lazy) return existing!;
            var created = RuntimeValue.Default(lazy.DefaultType);
            return Interlocked.CompareExchange(ref values[index], created, null) ?? created;
        }

        // При переносе в другое хранилище сохраняем не только значение,
        // но и прежнее совместное владение уже созданной (или ещё не
        // наблюдавшейся) обёрткой. Это важно и при перекрывающихся копиях.
        private RuntimeValue ReadPagedReference(int index)
        {
            ref var cell = ref ((SnapshotPages<RuntimeValue>)_valuesOrPages!).GetCellReference(index);
            var existing = cell;
            if (existing is not null) return existing;
            var created = RuntimeValue.Default(((LazyElementStorage)this).DefaultType);
            return Interlocked.CompareExchange(ref cell, created, null!) ?? created;
        }

        private void MaterializeRange(int index, int count)
        {
            if (this is not LazyElementStorage lazy || lazy.AllMaterialized) return;
            if (_valuesOrPages is SnapshotPages<RuntimeValue> pages)
            {
                var end = index + count;
                for (var position = index; position < end;)
                {
                    var block = pages.GetBlock(position, end - position);
                    MaterializeDefaults(block, lazy.DefaultType);
                    position += block.Length;
                }
            }
            else
                MaterializeDefaults(ReferenceValues.AsSpan(index, count), lazy.DefaultType);
            if (index == 0 && count == Length) lazy.AllMaterialized = true;
        }

        private static void MaterializeDefaults(Span<RuntimeValue> cells, TypeSymbol type)
        {
            foreach (ref var cell in cells)
            {
                if (cell is null)
                    _ = Interlocked.CompareExchange(ref cell, RuntimeValue.Default(type), null!);
            }
        }

        private void MaterializePageForDetach(int index)
        {
            const int size = SnapshotPages<RuntimeValue>.PageSize;
            var start = index & ~(size - 1);
            MaterializeRange(start, Math.Min(size, Length - start));
        }

        // Numeric aggregate readers may observe the absent wrapper as the
        // scalar default, without publishing an otherwise invisible object.
        public RuntimeValue? ReadExistingReference(int index) =>
            _referencePages ? ((SnapshotPages<RuntimeValue>)_valuesOrPages!).Read(index) : ReferenceValues[index];

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void WriteReference(int index, RuntimeValue value)
        {
            if (!_sharedSnapshotBuffer && !_referencePages)
            {
                ReferenceValues[index] = value;
                return;
            }
            WriteSharedReference(index, value);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void WriteSharedReference(int index, RuntimeValue value)
        {
            // A reference page generation contains only validated scalar/void
            // wrappers and unobserved defaults. Before copying a page publish
            // its defaults into the shared origin, preserving reference identity.
            if (this is LazyElementStorage lazy &&
                (value.Type == lazy.DefaultType || value.Type == TypeSymbol.Void))
            {
                if (_valuesOrPages is SnapshotPages<RuntimeValue> pages)
                {
                    if (!_sharedSnapshotBuffer && pages.TryWritePrivate(index, value))
                        return;
                    if (!lazy.AllMaterialized && !_sharedSnapshotBuffer && pages.ShouldFlatten)
                        MaterializeRange(0, Length);
                    else if (!lazy.AllMaterialized)
                        MaterializePageForDetach(index);
                    RuntimeValue[]? buffer = null;
                    WriteNative(ref buffer, index, value);
                    if (_valuesOrPages is null)
                    {
                        _valuesOrPages = buffer;
                        _referencePages = false;
                    }
                    return;
                }
                if (_sharedSnapshotBuffer && ReferenceValues.Length >= MinimumPagedSnapshotLength)
                {
                    if (!lazy.AllMaterialized) MaterializePageForDetach(index);
                    RuntimeValue[]? buffer = ReferenceValues;
                    WriteNative(ref buffer, index, value);
                    _referencePages = true;
                    return;
                }
            }

            if (_valuesOrPages is SnapshotPages<RuntimeValue>)
                DetachSnapshotBuffer();
            else
                EnsureWritable();
            ReferenceValues[index] = value;
        }

        public int Length => _valuesOrPages is SnapshotPages pages ? pages.Length : _integers?.Length ?? _longs?.Length ?? _doubles?.Length ?? ReferenceValues.Length;
        public int ReadInteger(int index) => _valuesOrPages is null ? _integers![index] : ((SnapshotPages<int>)_valuesOrPages).Read(index);
        public long ReadLong(int index) => _valuesOrPages is null ? _longs![index] : ((SnapshotPages<long>)_valuesOrPages).Read(index);
        public double ReadDouble(int index) => _valuesOrPages is null ? _doubles![index] : ((SnapshotPages<double>)_valuesOrPages).Read(index);
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void WriteInteger(int index, int value)
        {
            if (_sharedSnapshotBuffer) WriteNative(ref _integers, index, value);
            else if (_valuesOrPages is null) _integers![index] = value;
            else if (!((SnapshotPages<int>)_valuesOrPages).TryWritePrivate(index, value)) WriteNative(ref _integers, index, value);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void WriteLong(int index, long value)
        {
            if (_sharedSnapshotBuffer) WriteNative(ref _longs, index, value);
            else if (_valuesOrPages is null) _longs![index] = value;
            else if (!((SnapshotPages<long>)_valuesOrPages).TryWritePrivate(index, value)) WriteNative(ref _longs, index, value);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void WriteDouble(int index, double value)
        {
            if (_sharedSnapshotBuffer) WriteNative(ref _doubles, index, value);
            else if (_valuesOrPages is null) _doubles![index] = value;
            else if (!((SnapshotPages<double>)_valuesOrPages).TryWritePrivate(index, value)) WriteNative(ref _doubles, index, value);
        }
        public void FillValue(RuntimeValue value)
        {
            if (_valuesOrPages is SnapshotPages<RuntimeValue>)
                DetachSnapshotBuffer();
            else
                EnsureWritable();
            Array.Fill(ReferenceValues, value);
        }

        public void Clear(int index)
        {
            if (_integers is not null) WriteInteger(index, 0);
            else if (_longs is not null) WriteLong(index, 0L);
            else if (_doubles is not null) WriteDouble(index, 0d);
            else WriteReference(index, RuntimeValue.Void);
        }

        public RuntimeValue this[int index]
        {
            get => _integers is not null ? RuntimeValue.FromInteger(ReadInteger(index))
                : _longs is not null ? RuntimeValue.FromLong(ReadLong(index))
                : _doubles is not null ? RuntimeValue.FromDouble(ReadDouble(index))
                : ReadReference(index);
            set
            {
                if (_integers is not null) WriteInteger(index, value.AsInteger());
                else if (_longs is not null) WriteLong(index, value.AsLong());
                else if (_doubles is not null) WriteDouble(index, value.AsDouble());
                else WriteReference(index, value);
            }
        }

        // Shape-copy target is a fresh, unpublished reference buffer.
        public void CopyReferenceCellTo(int sourceIndex, ElementStorage target, int targetIndex) =>
            target.ReferenceValues[targetIndex] = ReadReference(sourceIndex);

        // Called only for a fresh reference buffer after all visible source
        // cells have been read. Preserve actual (including foreign) types.
        public void NormalizeShapeCopyReferences()
        {
            var values = ReferenceValues;
            for (var index = 0; index < values.Length; index++)
                values[index] = values[index].CopyForStorage();
        }

        public void CopyTo(int sourceIndex, RuntimeValue[] target, int targetIndex, int count)
        {
            if (_valuesOrPages is RuntimeValue[] values)
            {
                MaterializeRange(sourceIndex, count);
                Array.Copy(values, sourceIndex, target, targetIndex, count);
            }
            else if (_valuesOrPages is SnapshotPages<RuntimeValue> referencePages)
            {
                MaterializeRange(sourceIndex, count);
                referencePages.CopyTo(sourceIndex, target, targetIndex, count);
            }
            else if (_integers is not null)
                for (var i = 0; i < count; i++) target[targetIndex + i] = RuntimeValue.FromInteger(ReadInteger(sourceIndex + i));
            else if (_doubles is not null)
                for (var i = 0; i < count; i++) target[targetIndex + i] = RuntimeValue.FromDouble(ReadDouble(sourceIndex + i));
            else
                for (var i = 0; i < count; i++) target[targetIndex + i] = RuntimeValue.FromLong(ReadLong(sourceIndex + i));
        }

        public static void Copy(ElementStorage source, int sourceIndex, ElementStorage target, int targetIndex, int count)
        {
            if (count == 0) return;
            if (target._valuesOrPages is SnapshotPages)
                target.DetachSnapshotBuffer();
            else
                target.EnsureWritable();
            if (source._integers is not null && target._integers is not null)
                CopyNative(source, source._integers, sourceIndex, target._integers, targetIndex, count);
            else if (source._longs is not null && target._longs is not null)
                CopyNative(source, source._longs, sourceIndex, target._longs, targetIndex, count);
            else if (source._doubles is not null && target._doubles is not null)
                CopyNative(source, source._doubles, sourceIndex, target._doubles, targetIndex, count);
            else if (source._valuesOrPages is RuntimeValue[] sourceValues && target._valuesOrPages is RuntimeValue[] targetValues)
            {
                source.MaterializeRange(sourceIndex, count);
                Array.Copy(sourceValues, sourceIndex, targetValues, targetIndex, count);
            }
            else if (source._valuesOrPages is SnapshotPages<RuntimeValue> referencePages && target._valuesOrPages is RuntimeValue[] referenceTarget)
            {
                source.MaterializeRange(sourceIndex, count);
                referencePages.CopyTo(sourceIndex, referenceTarget, targetIndex, count);
            }
            else
                for (var i = 0; i < count; i++) target[targetIndex + i] = source[sourceIndex + i];
        }

        private static void CopyNative<T>(ElementStorage source, T[] buffer, int sourceIndex,
            T[] target, int targetIndex, int count) where T : unmanaged
        {
            if (source._valuesOrPages is SnapshotPages<T> pages)
                pages.CopyTo(sourceIndex, target, targetIndex, count);
            else
                Array.Copy(buffer, sourceIndex, target, targetIndex, count);
        }
    }

}
