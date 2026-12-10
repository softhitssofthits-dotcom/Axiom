using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class RuntimeArrayValue
{
    // Представление при копировании материализуется в независимый корень
    // с теми же видимыми границами; служебный снимок сохраняет представления.
    internal RuntimeArrayValue CreateEmptyForValueCopy(int? fixedStringLength)
    {
        var copy = new RuntimeArrayValue(ElementType, fixedStringLength ?? FixedStringLength, Rank);
        if (IsAllocated)
        {
            EnsureAllocated();
            // Составные значения будут полностью заполнены очередью копировщика.
            // Их временные значения по умолчанию иначе создаются и выбрасываются.
            copy.AllocateCore(_lowerBounds!, _upperBounds!, initializeElements: !HasCompositeElements);
        }
        return copy;
    }

    private bool HasCompositeElements =>
        ElementType is UserDefinedTypeSymbol or ArrayTypeSymbol or DictionaryTypeSymbol or SetTypeSymbol;

    // A root can retain its physical buffer after a length change while older
    // views still point at that buffer with an invalidated lifetime. Snapshot
    // identity follows the lifetime generation, not only the array buffer.
    internal object SnapshotStorageIdentity
    {
        get
        {
            if (_storageLifetime is { } lifetime)
            {
                lifetime.Published = true;
                return lifetime;
            }
            return (object?)_elements ?? this;
        }
    }

    /// <summary>
    /// Создаёт корневое хранилище снимка для массива или его представления.
    /// Представления одного массива используют общую физическую область.
    /// </summary>
    internal RuntimeArrayValue CreateStorageForSnapshot(out bool storageCopied)
    {
        storageCopied = false;
        if (!IsAllocated)
        {
            return CreateEmptyForSnapshot();
        }

        var lowerBounds = _storageLowerBounds!.ToArray();
        var upperBounds = _storageUpperBounds!.ToArray();
        var length = CalculateLength(lowerBounds, upperBounds);
        var sharedStorage = _elements!.TryShareForSnapshot(length);
        storageCopied = sharedStorage is not null;
        var clone = new RuntimeArrayValue(ElementType, FixedStringLength, lowerBounds.Length)
        {
            _lowerBounds = lowerBounds,
            _upperBounds = upperBounds,
            _storageLowerBounds = lowerBounds,
            _storageUpperBounds = upperBounds,
            _fixedStorageIndices = CreateEmptyFixedStorageIndices(lowerBounds.Length),
            _visibleStorageDimensions = CreateIdentityStorageDimensions(lowerBounds.Length),
            _elements = sharedStorage ?? CreateElementStorage(length),
            _capacity = length,
            _isView = false,
            _shapeRevision = _storageLifetime?.Revision ?? _shapeRevision,
            _storageLifetime = new StorageLifetime(_storageLifetime?.Revision ?? _shapeRevision)
        };
        clone._storageLifetime!.Invalidated = _storageLifetime is { Invalidated: true };
        clone.RefreshShapeMetadata();
        return clone;
    }

    internal RuntimeArrayValue CreateViewForSnapshot(RuntimeArrayValue snapshotStorage)
    {
        ArgumentNullException.ThrowIfNull(snapshotStorage);
        if (!IsAllocated || !_isView || !snapshotStorage.IsAllocated)
        {
            throw new InvalidOperationException("A valid array view and allocated snapshot storage are required.");
        }

        return new RuntimeArrayValue(
            ElementType,
            FixedStringLength,
            _lowerBounds!,
            _upperBounds!,
            snapshotStorage._elements!,
            snapshotStorage._storageLowerBounds!,
            snapshotStorage._storageUpperBounds!,
            _fixedStorageIndices!,
            _visibleStorageDimensions!,
            snapshotStorage._storageLifetime!);
    }

    internal void FillStorageSnapshotInto(RuntimeArrayValue target, Func<RuntimeValue, RuntimeValue> snapshotElement, bool copyNativeDouble = false)
    {
        ArgumentNullException.ThrowIfNull(snapshotElement);
        _ = FillStorageSnapshotCore(target, null, snapshotElement, copyNativeDouble);
    }

    internal bool TryFillStorageSnapshotInto(RuntimeArrayValue target, Dictionary<object, object> visited)
    {
        ArgumentNullException.ThrowIfNull(visited);
        return FillStorageSnapshotCore(target, visited, null, copyNativeDouble: true);
    }

    private bool FillStorageSnapshotCore(RuntimeArrayValue target, Dictionary<object, object>? visited,
        Func<RuntimeValue, RuntimeValue>? snapshotElement, bool copyNativeDouble)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_elements is null || target._elements is null)
            return true;

        // Copy physical backing storage even for stale views. Preserve their
        // invalidated lifetime and the same error on subsequent reads.
        var length = Math.Min(_elements.Length, target._elements.Length);
        if ((ElementType == TypeSymbol.Integer || ElementType == TypeSymbol.Long || (copyNativeDouble && ElementType == TypeSymbol.Double))
            && target.ElementType == ElementType)
        {
            ElementStorage.Copy(_elements, 0, target._elements, 0, length);
            return true;
        }

        if (snapshotElement is not null)
        {
            for (var index = 0; index < length; index++)
                target._elements[index] = snapshotElement(_elements[index]);
            return true;
        }

        // Keep processing subsequent elements on failure, as before.
        var succeeded = true;
        for (var index = 0; index < length; index++)
        {
            if (RuntimeSnapshotFactory.TryCreateValueSnapshot(_elements[index], FixedStringLength, visited!, out var elementSnapshot))
                target._elements[index] = elementSnapshot;
            else
            {
                succeeded = false;
                target._elements[index] = RuntimeValue.Void;
            }
        }
        return succeeded;
    }

    public RuntimeArrayValue Clone(int? fixedStringLengthOverride = null)
    {
        if (ElementType is UserDefinedTypeSymbol or ArrayTypeSymbol or DictionaryTypeSymbol or SetTypeSymbol)
        {
            var type = (ArrayTypeSymbol)ArrayTypeSymbol.Create(ElementType, Rank);
            return RuntimeValueCopier.Copy(RuntimeValue.FromArray(type, this), fixedStringLengthOverride).AsArray();
        }

        var clone = new RuntimeArrayValue(ElementType, fixedStringLengthOverride ?? FixedStringLength, Rank);

        if (!IsAllocated)
        {
            return clone;
        }

        clone._lowerBounds = _lowerBounds!.ToArray();
        clone._upperBounds = _upperBounds!.ToArray();
        clone._storageLowerBounds = clone._lowerBounds;
        clone._storageUpperBounds = clone._upperBounds;
        clone._fixedStorageIndices = CreateEmptyFixedStorageIndices(clone.Rank);
        clone._visibleStorageDimensions = CreateIdentityStorageDimensions(clone.Rank);
        // A nonempty one-dimensional root is dense. The whole visible
        // buffer is overwritten below, so defaults would only be discarded.
        var directRootCopy = Rank == 1 && !IsView && Length > 0
            && !RequiresElementCopy(clone.FixedStringLength);
        clone.AttachStorage(directRootCopy
            ? clone.CreateElementStorage(Length)
            : clone.CreateDefaultElements(clone._storageLowerBounds, clone._storageUpperBounds));
        clone.RefreshShapeMetadata();

        if (directRootCopy)
        {
            ElementStorage.Copy(_elements!, 0, clone._elements!, 0, Length);
            return clone;
        }

        if (RequiresElementCopy(clone.FixedStringLength) || !TryCopyVisibleValuesToClone(clone))
        {
            clone.CopyVisibleValuesFrom(this);
        }

        return clone;
    }

    /// <summary>
    /// Готовит пустой массив той же формы для снимка состояния. Заполнение
    /// выполняется отдельно через <see cref="FillForSnapshot"/>, чтобы
    /// вызывающая сторона успела зарегистрировать объект до обхода элементов.
    /// </summary>
    internal RuntimeArrayValue CreateEmptyForSnapshot()
    {
        var clone = new RuntimeArrayValue(ElementType, FixedStringLength, Rank);
        clone._shapeRevision = _storageLifetime?.Revision ?? _shapeRevision;

        if (!IsAllocated)
        {
            return clone;
        }

        clone._lowerBounds = _lowerBounds!.ToArray();
        clone._upperBounds = _upperBounds!.ToArray();
        clone._storageLowerBounds = clone._lowerBounds;
        clone._storageUpperBounds = clone._upperBounds;
        clone._fixedStorageIndices = CreateEmptyFixedStorageIndices(clone.Rank);
        clone._visibleStorageDimensions = CreateIdentityStorageDimensions(clone.Rank);
        clone.AttachStorage(clone.CreateDefaultElements(clone._storageLowerBounds, clone._storageUpperBounds));
        clone.RefreshShapeMetadata();
        clone._shapeRevision = _storageLifetime?.Revision ?? _shapeRevision;
        clone._storageLifetime!.Revision = clone._shapeRevision;
        clone._storageLifetime.Invalidated = _storageLifetime is { Invalidated: true };
        return clone;
    }

    /// <summary>
    /// Заполняет заготовку снимка независимыми значениями элементов этого массива
    /// без правил присваивания.
    /// </summary>
    internal void FillSnapshotInto(RuntimeArrayValue target, RuntimeValueCopier copier, int? fixedStringLength)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(copier);

        if (!IsAllocated
            || _storageLifetime is { Invalidated: true }
            || !target.IsAllocated
            || target.Length != Length)
        {
            // Источник мог быть инвалидирован между созданием и заполнением
            // заготовки (например, из внешнего провайдера отмены).
            // Сохраняем прежний результат: заполненные defaults, а не null.
            if (target.IsAllocated && target.HasCompositeElements)
                target._elements = target.CreateDefaultElements(target._lowerBounds!, target._upperBounds!);
            return;
        }

        if (TryCopyNumericValuesTo(target, copier))
        {
            return;
        }

        if (Rank == 1)
        {
            // Ранг 1: линейный обход без энумераторов и замыканий.
            if (TryGetLinearIndex1(LowerBound, out var first)
                && TryGetLinearIndex1(UpperBound, out var last)
                && last - first + 1 == Length
                && target.TryGetLinearIndex1(target.LowerBound, out var targetFirstLinear))
            {
                for (var offset = 0; offset < Length; offset++)
                {
                    var sourceValue = _elements![first + offset];
                    target._elements![targetFirstLinear + offset] =
                        copier.PrepareValueForFill(sourceValue, fixedStringLength);
                }

                return;
            }
        }

        // Обход с замыканием вынесен в отдельный метод: захват параметров поднимает
        // создание display-класса в начало метода, и оно происходило на каждом
        // вызове даже при прохождении быстрых путей выше (образец — вынос O07-5).
        FillSnapshotIntoByVisit(target, copier, fixedStringLength);
    }

    private void FillSnapshotIntoByVisit(RuntimeArrayValue target, RuntimeValueCopier copier, int? fixedStringLength)
    {
        ForEachVisibleIndexSetAscending(indices =>
        {
            target._elements![target.GetLinearIndex(indices)] =
                copier.PrepareValueForFill(GetValue(indices), fixedStringLength);
        });
    }

    /// <summary>
    /// Прямое копирование числового буфера в независимую заготовку копии.
    /// Применимо к одинаковым INTEGER, LONG и DOUBLE массивам
    /// с непрерывной видимой областью ранга 1 или корневым буфером любого ранга;
    /// цель должна быть независимым корнем. Преобразователь элементов для
    /// этих типов не меняет скалярное значение, поэтому буфер переносится
    /// как есть; прочие случаи остаются поэлементному обходу.
    /// </summary>
    private bool TryCopyNumericValuesTo(RuntimeArrayValue target, RuntimeValueCopier copier)
    {
        if ((ElementType != TypeSymbol.Integer && ElementType != TypeSymbol.Long && ElementType != TypeSymbol.Double)
            || target.ElementType != ElementType
            || Rank != target.Rank
            || target.IsView
            || !IsAllocated
            || !target.IsAllocated
            || target.Length != Length
            || Length == 0)
        {
            return false;
        }

        // Корневые массивы любого ранга имеют непрерывный физический буфер.
        // Представления могут быть с шагом: для них оставляем прежнюю проверку.
        if (Rank > 1)
        {
            if (IsView) return TryCopyVisibleBlocksTo(target, copier);
            if (!_lowerBounds!.AsSpan().SequenceEqual(target._lowerBounds)
                || !_upperBounds!.AsSpan().SequenceEqual(target._upperBounds))
                return false;

            copier.CheckCancellationForBulkFill(Length);
            ElementStorage.Copy(_elements!, 0, target._elements!, 0, Length);
            return true;
        }

        if (!TryGetLinearIndex1(LowerBound, out var first)
            || !TryGetLinearIndex1(UpperBound, out var last)
            || last - first + 1 != Length)
        {
            return IsView && TryCopyVisibleBlocksTo(target, copier);
        }

        if (!target.TryGetLinearIndex1(target.LowerBound, out var targetFirst))
        {
            return false;
        }

        copier.CheckCancellationForBulkFill(Length);
        ElementStorage.Copy(_elements!, first, target._elements!, targetFirst, Length);
        return true;
    }

    private bool RequiresElementCopy(int? fixedStringLength)
    {
        return fixedStringLength is not null || ElementType is UserDefinedTypeSymbol or ArrayTypeSymbol or DictionaryTypeSymbol or SetTypeSymbol;
    }

    private void CopyVisibleValuesFrom(RuntimeArrayValue source)
    {
        if (!source.IsAllocated || !IsAllocated || source.Length == 0)
        {
            return;
        }

        source.ForEachVisibleIndexSetAscending(indices => SetValue(indices, source.GetValue(indices)));
    }

    // Flatten/reshape preserve the visible row-major sequence and allocate
    // independent storage. Reference cells retain the CopyForStorage contract.
    internal RuntimeArrayValue? TryCreateScalarShapeCopy(TypeSymbol elementType, RuntimeArrayValue? template)
    {
        if (Length == 0 || ElementType != elementType) return null;
        var native = elementType == TypeSymbol.Integer || elementType == TypeSymbol.Long || elementType == TypeSymbol.Double;
        if (!native && !ElementStorage.HasLazyDefaults(elementType) && elementType != TypeSymbol.String)
            return null;

        EnsureAllocated();
        var result = CreateVisibleShape(elementType, fixedStringLength: null,
            template?.LowerBounds ?? [1], template?.UpperBounds ?? [Length]);
        if (IsView)
        {
            if (!TryCopyVisibleBlocksTo(result, null, referenceCells: !native)) return null;
        }
        else
        {
            ElementStorage.Copy(_elements!, 0, result._elements!, 0, Length);
        }
        if (!native)
            result._elements!.NormalizeShapeCopyReferences();
        return result;
    }

    private bool TryCopyVisibleValuesToClone(RuntimeArrayValue clone)
    {
        if (!IsAllocated
            || !clone.IsAllocated
            || Length == 0
            || clone.Length != Length)
        {
            return false;
        }

        if (Rank > 1)
        {
            if (_storageLifetime is { Invalidated: true }
                || ElementType != TypeSymbol.Integer && ElementType != TypeSymbol.Long && ElementType != TypeSymbol.Double)
                return false;
            if (IsView) return TryCopyVisibleBlocksTo(clone, null);
            ElementStorage.Copy(_elements!, 0, clone._elements!, 0, Length);
            return true;
        }

        if (!TryGetLinearIndex1(LowerBound, out var first)
            || !TryGetLinearIndex1(UpperBound, out var last)
            || last - first + 1 != Length)
        {
            return IsView && (ElementType == TypeSymbol.Integer || ElementType == TypeSymbol.Long || ElementType == TypeSymbol.Double)
                && TryCopyVisibleBlocksTo(clone, null);
        }

        ElementStorage.Copy(_elements!, first, clone._elements!, 0, Length);
        return true;
    }

    /// <summary>
    /// Копирует только видимые элементы в плотный корень. Непрерывный хвост
    /// размерностей переносится блоками; остальные размерности — счётчиком
    /// смещений. Обёртки RuntimeValue и повторный поиск координат не нужны.
    /// </summary>
    private bool TryCopyVisibleBlocksTo(RuntimeArrayValue target, RuntimeValueCopier? copier, bool referenceCells = false)
    {
        if (_storageLifetime is { Invalidated: true } || target.IsView
            || !TryGetLinearIndex(_lowerBounds!.AsSpan(), out var sourceIndex))
            return false;

        var dimensions = GetVisibleStorageDimensions();
        var strides = _storageStrides!;
        var lower = _lowerBounds!;
        var upper = _upperBounds!;
        var block = 1;
        var outer = Rank;
        while (outer > 0 && strides[dimensions[outer - 1]] == block)
        {
            outer--;
            block *= upper[outer] - lower[outer] + 1;
        }

        // Для полностью непрерывного среза достаточно одного переноса.
        if (outer == 0)
        {
            copier?.CheckCancellationForBulkFill(Length);
            EnsureAllocated();
            ElementStorage.Copy(_elements!, sourceIndex, target._elements!, 0, Length);
            return true;
        }

        Span<int> offsets = outer <= 16 ? stackalloc int[outer] : new int[outer];
        offsets.Clear();
        for (var destination = 0; destination < Length; destination += block)
        {
            copier?.CheckCancellationForBulkFill(block);
            EnsureAllocated();
            if (referenceCells && block == 1)
                _elements!.CopyReferenceCellTo(sourceIndex, target._elements!, destination);
            else
                ElementStorage.Copy(_elements!, sourceIndex, target._elements!, destination, block);
            // Не вычислять следующий индекс после последнего блока.
            if (destination + block == Length) break;
            for (var d = outer - 1; d >= 0; d--)
            {
                var stride = strides[dimensions[d]];
                var extent = upper[d] - lower[d] + 1;
                if (++offsets[d] < extent)
                {
                    sourceIndex += stride;
                    break;
                }
                offsets[d] = 0;
                sourceIndex -= (extent - 1) * stride;
            }
        }
        return true;
    }

    private void CopyIntersection(
        ElementStorage sourceElements,
        IReadOnlyList<int> sourceLowerBounds,
        IReadOnlyList<int> sourceUpperBounds,
        ElementStorage targetElements,
        IReadOnlyList<int> targetLowerBounds,
        IReadOnlyList<int> targetUpperBounds)
    {
        if (sourceElements.Length == 0 || targetElements.Length == 0)
        {
            return;
        }

        if (Rank == 1)
        {
            var copyLowerBound = Math.Max(sourceLowerBounds[0], targetLowerBounds[0]);
            var copyUpperBound = Math.Min(sourceUpperBounds[0], targetUpperBounds[0]);

            if (copyUpperBound < copyLowerBound)
            {
                return;
            }

            var copyCount = copyUpperBound - copyLowerBound + 1;
            var sourceOffset = copyLowerBound - sourceLowerBounds[0];
            var targetOffset = copyLowerBound - targetLowerBounds[0];
            ElementStorage.Copy(sourceElements, sourceOffset, targetElements, targetOffset, copyCount);
            return;
        }

        var copyLowerBounds = new int[Rank];
        var copyUpperBounds = new int[Rank];

        for (var dimension = 0; dimension < Rank; dimension++)
        {
            copyLowerBounds[dimension] = Math.Max(sourceLowerBounds[dimension], targetLowerBounds[dimension]);
            copyUpperBounds[dimension] = Math.Min(sourceUpperBounds[dimension], targetUpperBounds[dimension]);

            if (copyUpperBounds[dimension] < copyLowerBounds[dimension])
            {
                return;
            }
        }

        var sourceStrides = CalculateStrides(sourceLowerBounds, sourceUpperBounds);
        var targetStrides = CalculateStrides(targetLowerBounds, targetUpperBounds);
        CopyIntersectionRecursive(
            dimension: 0,
            sourceOffset: 0,
            targetOffset: 0,
            sourceElements,
            sourceLowerBounds,
            sourceStrides,
            targetElements,
            targetLowerBounds,
            targetStrides,
            copyLowerBounds,
            copyUpperBounds);
    }

    private void CopyIntersectionRecursive(
        int dimension,
        int sourceOffset,
        int targetOffset,
        ElementStorage sourceElements,
        IReadOnlyList<int> sourceLowerBounds,
        IReadOnlyList<int> sourceStrides,
        ElementStorage targetElements,
        IReadOnlyList<int> targetLowerBounds,
        IReadOnlyList<int> targetStrides,
        IReadOnlyList<int> copyLowerBounds,
        IReadOnlyList<int> copyUpperBounds)
    {
        // Последнее измерение непрерывно в обоих корневых буферах.
        // Переносим весь пересекающийся ряд без упаковки скаляров.
        if (dimension == Rank - 1)
        {
            var sourceIndex = checked(sourceOffset + (copyLowerBounds[dimension] - sourceLowerBounds[dimension]));
            var targetIndex = checked(targetOffset + (copyLowerBounds[dimension] - targetLowerBounds[dimension]));
            var count = checked(copyUpperBounds[dimension] - copyLowerBounds[dimension] + 1);
            ElementStorage.Copy(sourceElements, sourceIndex, targetElements, targetIndex, count);
            return;
        }
        var index = copyLowerBounds[dimension];
        while (true)
        {
            CopyIntersectionRecursive(
                dimension + 1,
                checked(sourceOffset + (index - sourceLowerBounds[dimension]) * sourceStrides[dimension]),
                checked(targetOffset + (index - targetLowerBounds[dimension]) * targetStrides[dimension]),
                sourceElements,
                sourceLowerBounds,
                sourceStrides,
                targetElements,
                targetLowerBounds,
                targetStrides,
                copyLowerBounds,
                copyUpperBounds);

            if (index == copyUpperBounds[dimension])
            {
                break;
            }

            index++;
        }
    }
}
