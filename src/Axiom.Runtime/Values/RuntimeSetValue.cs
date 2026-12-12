using Axiom.Semantics;

namespace Axiom.Runtime;

/// <summary>
/// Типизированное множество уникальных значений времени выполнения. Элементы
/// хранятся в порядке первого добавления: повторное добавление не меняет место,
/// удаление и повторное добавление переносят элемент в конец. Наличие элемента
/// определяется точным ключом коллекции, общим со словарём.
/// </summary>
public sealed class RuntimeSetValue
{
    /// <summary>
    /// Предел числа элементов следует общему пределу элементов коллекции, чтобы
    /// рост множества не превращался в необратимый отказ процесса.
    /// </summary>
    internal const int MaxEntryCount = RuntimeArrayValue.MaxElementCount;

    /// <summary>
    /// Шаг опроса отмены в собственных обходах множества. Достаточно редкий,
    /// чтобы не удорожать обход, и достаточно частый, чтобы отмена не ждала
    /// конца многомиллионной операции.
    /// </summary>
    private const int CancellationCheckInterval = 4096;

    /// <summary>
    /// Явный предел для проверок отказа. Достичь общего предела в проверке
    /// нельзя: он требует десятков миллионов добавлений, поэтому проверка
    /// подставляет малый предел в своём контексте выполнения. Значение живёт в
    /// AsyncLocal, чтобы параллельные проверки не влияли друг на друга.
    /// </summary>
    private static readonly AsyncLocal<int?> EntryLimitOverride = new();

    internal static IDisposable UseEntryLimitForTesting(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        var previous = EntryLimitOverride.Value;
        EntryLimitOverride.Value = limit;
        return new EntryLimitScope(previous);
    }

    private sealed class EntryLimitScope(int? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            EntryLimitOverride.Value = previous;
        }
    }

    private List<RuntimeCollectionKey?> _entries;
    private Dictionary<RuntimeCollectionKey, int> _indexByKey;
    // Small structural deltas are private until published. The base list
    // and index are append-only for all owners of that generation.
    private RemovalOverlay? _overlay;
    private SharedAppendBudget? _sharedAppendBudget;
    private const int SharedTextBudget = 131072;

    private sealed class SharedAppendBudget
    {
        public int AppendedTextLength;
        public bool Closed;
    }
    private const int MaxOverlaySlots = 64;

    private sealed class RemovalOverlay(int baseSlots)
    {
        public readonly int BaseSlots = baseSlots;
        public readonly Dictionary<RuntimeCollectionKey, int> Changes = [];
        public readonly List<int> Removed = [];
        public readonly List<RuntimeCollectionKey> Added = [];
        public bool Published;

        private RemovalOverlay(RemovalOverlay source) : this(source.BaseSlots)
        {
            Changes = new Dictionary<RuntimeCollectionKey, int>(source.Changes);
            Removed.AddRange(source.Removed);
            Added.AddRange(source.Added);
        }

        public RemovalOverlay Clone() => new(this);
    }

    private RemovalOverlay WritableOverlay()
    {
        var overlay = _overlay;
        if (overlay is null)
            return _overlay = new RemovalOverlay(VisibleSlotCount);
        if (overlay.Published)
            return _overlay = overlay.Clone();
        return overlay;
    }

    private bool OverlayHasRoom => _overlay is null ||
        _overlay.Removed.Count + _overlay.Added.Count < MaxOverlaySlots;
    // The two low bits are publication and sparse-sharing suppression.
    // The remaining bits form the local enumeration revision.
    // Publication never changes that revision.
    private int _snapshotState;
    private bool SnapshotBuffersShared
    {
        get => (_snapshotState & 1) != 0;
        set => _snapshotState = value ? _snapshotState | 1 : _snapshotState & ~1;
    }

    private int Revision => _snapshotState & ~3;
    private bool SuppressSparseSharing => (_snapshotState & 2) != 0;
    // Tombstones belong to the visible prefix too: index positions are
    // physical positions, not ranks among live keys.
    private int VisibleSlotCount => _liveCount + _removedCount;
    private bool HasHiddenSuffix => SnapshotBuffersShared && _entries.Count != VisibleSlotCount;

    private void AdvanceRevision() => _snapshotState = unchecked(_snapshotState + 4);
    private readonly int _maxEntryCount;
    private int _liveCount;
    private int _removedCount;

    public RuntimeSetValue(SetTypeSymbol type)
        : this(type, EntryLimitOverride.Value ?? MaxEntryCount)
    {
    }

    /// <summary>
    /// Конструктор с явным пределом нужен проверкам: отказ по пределу
    /// проверяется на малом числе без выделения коллекции предельного размера.
    /// </summary>
    internal RuntimeSetValue(SetTypeSymbol type, int maxEntryCount)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (maxEntryCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntryCount), maxEntryCount, "Set entry limit must be non-negative.");
        }

        Type = type;
        _maxEntryCount = maxEntryCount;
        _entries = [];
        _indexByKey = [];
    }

    private RuntimeSetValue(RuntimeSetValue source, int maxEntryCount, bool shareSnapshotBuffers = false)
    {
        Type = source.Type;
        _maxEntryCount = maxEntryCount;
        if (shareSnapshotBuffers)
        {
            _entries = source._entries;
            _indexByKey = source._indexByKey;
            SnapshotBuffersShared = source.SnapshotBuffersShared = true;
            if (Type.ElementType == TypeSymbol.String)
                _sharedAppendBudget = source._sharedAppendBudget ??= new SharedAppendBudget();
            _overlay = source._overlay;
            if (_overlay is not null)
                _overlay.Published = true;
        }
        else
        {
            source.CopyVisibleBuffers(out _entries, out _indexByKey);
        }
        _liveCount = source._liveCount;
        _removedCount = source._removedCount;
    }

    // Only compact lists can reuse the index positions verbatim. Keep
    // small sets on the existing path and preserve the applicable limit.
    private RuntimeSetValue? TryCopyDense(int limit) =>
        _removedCount == 0 && _liveCount >= 32 && _liveCount <= limit
            ? new RuntimeSetValue(this, limit) : null;

    internal RuntimeSetValue? TryCopyDenseForValueCopy() => TryCopyDense(_maxEntryCount);
    internal RuntimeSetValue? TryShareForSnapshot()
    {
        var limit = EntryLimitOverride.Value ?? MaxEntryCount;
        return _liveCount >= 32 && _liveCount <= limit
            && (_removedCount == 0 || !SuppressSparseSharing)
            && !HasDisproportionateHiddenSuffix()
            ? new RuntimeSetValue(this, limit, shareSnapshotBuffers: true)
            : null;
    }

    private bool HasDisproportionateHiddenSuffix()
    {
        if (!SnapshotBuffersShared)
            return false;
        var visible = _overlay?.BaseSlots ?? VisibleSlotCount;
        var hidden = _entries.Count - visible;
        if (hidden > 0 && _sharedAppendBudget is { Closed: true })
            return true;
        // Do not propagate an oversized, potentially abandoned suffix
        // into a new owner. Existing owners remain completely untouched.
        if (hidden >= 1024 && hidden > visible)
            return true;
        return hidden > 0 && hidden <= 2048 && Type.ElementType == TypeSymbol.String
            && HasHeavyHiddenStrings(visible);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private bool HasHeavyHiddenStrings(int visible)
    {
        // A short suffix can still retain a very large UTF-16 payload.
        var remaining = Math.Max(131072L, (long)visible * 32);
        for (var i = visible; i < _entries.Count; i++)
        {
            remaining -= _entries[i]?.Text?.Length ?? 0;
            if (remaining <= 0) return true;
        }
        return false;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void EnsureWritableSnapshotBuffers()
    {
        if (!SnapshotBuffersShared) return;
        CopyVisibleBuffers(out var entries, out var index);
        _entries = entries;
        _indexByKey = index;
        SnapshotBuffersShared = false;
        _sharedAppendBudget = null;
        if (_overlay is not null)
        {
            _overlay = null;
            _snapshotState |= 2;
        }
    }

    private void CopyVisibleBuffers(out List<RuntimeCollectionKey?> entries,
        out Dictionary<RuntimeCollectionKey, int> index)
    {
        if (_overlay is not null)
        {
            entries = new List<RuntimeCollectionKey?>(VisibleSlotCount);
            index = new Dictionary<RuntimeCollectionKey, int>(_liveCount, _indexByKey.Comparer);
            var cursor = GetRawEntriesEnumerator();
            while (cursor.MoveNext())
            {
                var entry = cursor.Current;
                if (entry is { } key)
                    index.Add(key, entries.Count);
                entries.Add(entry);
            }
            return;
        }

        if (!HasHiddenSuffix)
        {
            entries = new List<RuntimeCollectionKey?>(_entries);
            index = new Dictionary<RuntimeCollectionKey, int>(_indexByKey, _indexByKey.Comparer);
            return;
        }

        // A historical prefix must never expose or copy future keys.
        entries = _entries.GetRange(0, VisibleSlotCount);
        index = new Dictionary<RuntimeCollectionKey, int>(_liveCount, _indexByKey.Comparer);
        for (var i = 0; i < entries.Count; i++)
            if (entries[i] is { } key)
                index.Add(key, i);
    }

    public SetTypeSymbol Type { get; }

    public int Count => _liveCount;

    public bool Contains(RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Contains(NormalizeElement(value));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal bool Contains(RuntimeCollectionKey key)
    {
        var found = _indexByKey.TryGetValue(key, out var index);
        if (_overlay is null)
            return found && (index < _liveCount || !SnapshotBuffersShared || index < VisibleSlotCount);
        return ContainsOverlay(key, found, index);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private bool ContainsOverlay(RuntimeCollectionKey key, bool found, int index)
    {
        var overlay = _overlay!;
        if (overlay.Changes.TryGetValue(key, out var changed))
            return changed >= 0;
        return found && index < overlay.BaseSlots;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private bool TryGetOverlayIndex(RuntimeCollectionKey key, out int index)
    {
        var overlay = _overlay!;
        if (overlay.Changes.TryGetValue(key, out index))
            return index >= 0;
        return _indexByKey.TryGetValue(key, out index) && index < overlay.BaseSlots;
    }

    /// <summary>
    /// Добавляет элемент. Повторный элемент не создаёт второй записи и не
    /// меняет порядок: вызывающий код получает FALSE.
    /// </summary>
    public bool TryAdd(RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return TryAdd(NormalizeElement(value));
    }

    internal bool TryAdd(RuntimeCollectionKey normalized)
    {
        if (Contains(normalized))
        {
            return false;
        }

        Append(normalized);
        return true;
    }

    /// <summary>
    /// Удаляет элемент. Отсутствующий элемент не является ошибкой: вызывающий
    /// код получает FALSE и продолжает работу.
    /// </summary>
    public bool Remove(RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return Remove(NormalizeElement(value));
    }

    internal bool Remove(RuntimeCollectionKey normalized)
    {
        if (SnapshotBuffersShared && TryRemoveShared(normalized, out var removed))
            return removed;
        if (SnapshotBuffersShared)
        {
            EnsureWritableSnapshotBuffers();
            // Repeated removals between snapshots otherwise copy full
            // sparse buffers every time. Prefer compact copies until
            // this generation reaches its next compaction.
            _snapshotState |= 2;
        }
        if (!_indexByKey.Remove(normalized, out var index))
        {
            return false;
        }

        _entries[index] = null;
        AdvanceRevision();
        _liveCount--;
        _removedCount++;

        // Освободившиеся места убираются, когда их становится больше половины:
        // порядок оставшихся элементов при этом не меняется.
        if (_removedCount > _liveCount)
        {
            Compact();
        }

        return true;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private bool TryRemoveShared(RuntimeCollectionKey key, out bool removed)
    {
        removed = false;
        int position;
        if (_overlay is null)
        {
            if (!_indexByKey.TryGetValue(key, out position) || position >= VisibleSlotCount)
                return true;
        }
        else if (!TryGetOverlayIndex(key, out position))
            return true;
        if (!OverlayHasRoom)
            return false;

        var overlay = WritableOverlay();
        overlay.Changes[key] = -1;
        // A sorted cursor avoids hashing each position during enumeration.
        overlay.Removed.Insert(~overlay.Removed.BinarySearch(position), position);
        _liveCount--;
        _removedCount++;
        AdvanceRevision();
        if (_removedCount > _liveCount)
        {
            EnsureWritableSnapshotBuffers();
            Compact();
        }
        removed = true;
        return true;
    }

    /// <summary>
    /// Элементы в порядке добавления как самостоятельный одномерный массив с
    /// границами 1..Count; для пустого множества границы 1 TO 0. Изменение
    /// множества после вызова не меняет результат.
    /// </summary>
    public RuntimeValue CreateElementsArray(IRuntimeCancellationProvider? cancellation = null)
    {
        var elementType = Type.ElementType;
        var array = new RuntimeArrayValue(elementType, fixedStringLength: null, rank: 1);
        array.Allocate([1], [_liveCount]);

        var position = 1;
        var inspected = 0;
        var entries = GetRawEntriesEnumerator();
        while (entries.MoveNext())
        {
            var entry = entries.Current;
            if (entry is null)
            {
                continue;
            }

            // Снимок только читает множество: прерывание оставляет вызывающий
            // код без результата, но не меняет исходные данные.
            CheckCancellation(cancellation, ++inspected);

            entry.Value.WriteToArray(array, position, elementType);
            position++;
        }

        return RuntimeValue.FromArray((ArrayTypeSymbol)ArrayTypeSymbol.Create(elementType), array);
    }

    /// <summary>
    /// Добавляет в получателя элементы другого множества, которых в нём ещё
    /// нет, сохраняя порядок обхода другого множества. Правый операнд не
    /// изменяется. При логическом превышении предела получатель остаётся
    /// прежним.
    /// </summary>
    public void UnionWith(RuntimeSetValue other, IRuntimeCancellationProvider? cancellation = null)
    {
        ArgumentNullException.ThrowIfNull(other);
        EnsureSameType(other);

        // Самооперация не меняет ни состав, ни порядок.
        if (ReferenceEquals(this, other))
        {
            return;
        }

        // Первая фаза: только расчёт недостающих элементов без изменения
        // получателя. Предел и отмена проверяются до первого изменения,
        // поэтому отказ не оставляет получателя частично изменённым.
        var missing = new List<RuntimeCollectionKey>();
        var inspected = 0;
        var entries = other.GetRawEntriesEnumerator();
        while (entries.MoveNext())
        {
            var entry = entries.Current;
            if (entry is null)
            {
                continue;
            }

            CheckCancellation(cancellation, ++inspected);

            if (Contains(entry.Value))
            {
                continue;
            }

            missing.Add(entry.Value);
        }

        if (missing.Count == 0)
        {
            return;
        }

        if (_liveCount + missing.Count > _maxEntryCount)
        {
            throw new SetEntryLimitException(
                $"Не удалось объединить множества: число элементов превышает предел {_maxEntryCount}.");
        }

        // Вторая фаза: изменение получателя после успешной проверки. Отмена
        // здесь не опрашивается: иначе получатель остался бы изменённым
        // частично, а договор требует отказа без частичного изменения.
        // A broad union already has the exact missing count. Avoid repeated
        // growth of both containers. A structural overlay cannot absorb
        // more than MaxOverlaySlots keys; a hidden branch must detach before
        // its first append anyway. Keep small unions on the existing path.
        if (missing.Count >= 128)
        {
            if (_overlay is not null || HasHiddenSuffix || WouldExceedSharedTextBudget(missing))
                EnsureWritableSnapshotBuffers();
            _entries.EnsureCapacity(_entries.Count + missing.Count);
            _indexByKey.EnsureCapacity(_liveCount + missing.Count);
        }
        foreach (var key in missing)
        {
            Append(key);
        }
    }

    /// <summary>
    /// Оставляет в получателе только элементы, которые есть в другом
    /// множестве, сохраняя прежний порядок получателя. Правый операнд не
    /// изменяется.
    /// </summary>
    public void IntersectWith(RuntimeSetValue other, IRuntimeCancellationProvider? cancellation = null)
    {
        ArgumentNullException.ThrowIfNull(other);
        EnsureSameType(other);

        // Самооперация не меняет ни состав, ни порядок.
        if (ReferenceEquals(this, other))
        {
            return;
        }

        // Первая фаза: чистый расчёт. Пересечение не расширяет получателя,
        // поэтому предел здесь недостижим, но расчёт отделён от изменения.
        // Отмена опрашивается только здесь: получатель ещё не изменён.
        // Without a cancellation callback, the existing right-hand index
        // is sufficient. A receiver below the first polling boundary
        // cannot invoke that callback either. Otherwise preserve the
        // initial right-hand membership across arbitrary callbacks.
        List<RuntimeCollectionKey> removed;
        if (cancellation is null || _liveCount < CancellationCheckInterval)
            removed = FindMissingWithoutCallback(other);
        else
        {
            HashSet<RuntimeCollectionKey> keep;
            if (other._overlay is not null || other.HasHiddenSuffix)
            {
                keep = new HashSet<RuntimeCollectionKey>(other._liveCount);
                var visible = other.GetRawEntriesEnumerator();
                while (visible.MoveNext())
                    if (visible.Current is { } key)
                        keep.Add(key);
            }
            else
                keep = new HashSet<RuntimeCollectionKey>(other._indexByKey.Keys);
            removed = new List<RuntimeCollectionKey>();
            var inspected = 0;
            var entries = GetRawEntriesEnumerator();
            while (entries.MoveNext())
            {
                var entry = entries.Current;
                if (entry is null)
                    continue;

                CheckCancellation(cancellation, ++inspected);
                if (!keep.Contains(entry.Value))
                    removed.Add(entry.Value);
            }
        }

        // Вторая фаза: удаление после полного расчёта. Отмена здесь не
        // опрашивается, чтобы получатель не остался изменённым частично.
        if (removed.Count != 0 && SnapshotBuffersShared)
        {
            EnsureWritableSnapshotBuffers();
            _snapshotState |= 2;
        }
        foreach (var key in removed)
        {
            _indexByKey.Remove(key, out var index);
            _entries[index] = null;
            AdvanceRevision();
            _liveCount--;
            _removedCount++;
        }

        if (_removedCount > _liveCount)
        {
            Compact();
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private List<RuntimeCollectionKey> FindMissingWithoutCallback(RuntimeSetValue other)
    {
        var removed = new List<RuntimeCollectionKey>();
        var entries = GetRawEntriesEnumerator();
        while (entries.MoveNext())
            if (entries.Current is { } key && !other.Contains(key))
                removed.Add(key);
        return removed;
    }

    /// <summary>
    /// Копия для снимка состояния отладчика: элементы сохраняют порядок, а
    /// значения копируются отдельным обходом, чтобы общие ссылки не терялись.
    /// </summary>
    public RuntimeSetValue CreateEmptyForSnapshot()
    {
        return new RuntimeSetValue(Type);
    }

    internal RuntimeSetValue CreateEmptyForValueCopy() => new(Type, _maxEntryCount);

    /// <summary>
    /// Добавляет элемент при восстановлении снимка без проверки повтора:
    /// снимок уже содержит согласованный набор элементов.
    /// </summary>
    public void AppendForSnapshot(RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(value);

        AppendForSnapshotRaw(NormalizeElement(value));
    }

    /// <summary>
    /// Добавление по уже приведённому ключу: путь независимого копирования
    /// без повторной нормализации и без промежуточных обёрток.
    /// </summary>
    internal void AppendForSnapshotRaw(RuntimeCollectionKey key)
    {
        // Private targets can combine the duplicate check and insertion.
        // At the limit, a repeated key is still a no-op, not an error.
        if (!SnapshotBuffersShared && _liveCount < _maxEntryCount)
        {
            if (_indexByKey.TryAdd(key, _entries.Count))
            {
                _entries.Add(key);
                _liveCount++;
                AdvanceRevision();
            }
            return;
        }

        if (Contains(key))
        {
            return;
        }

        // Снимок уже содержит согласованный набор элементов, поэтому повторное
        // копирование значений не выполняется: общие ссылки сохраняет обход графа.
        Append(key);
    }

    /// <summary>
    /// Предвыделяет место под известное число элементов при независимом
    /// копировании: рост списка и индекса с нуля не выполняется.
    /// </summary>
    internal void ReserveForSnapshot(int count)
    {
        // A reserve is only a capacity hint. Do not detach published
        // buffers or invalidate an existing enumerator for that hint.
        if (SnapshotBuffersShared) return;
        _entries.EnsureCapacity(count);
        _indexByKey.EnsureCapacity(count);
    }

    /// <summary>
    /// Перечислитель исходного списка сохраняет порядок и проверку изменения
    /// коллекции во время обхода; null обозначает удалённый элемент.
    /// </summary>
    internal RawEntriesEnumerator GetRawEntriesEnumerator() => new(this);

    internal struct RawEntriesEnumerator
    {
        private readonly RuntimeSetValue _owner;
        private readonly List<RuntimeCollectionKey?> _original;
        private readonly int _revision;
        private readonly int _count;
        private readonly RemovalOverlay? _overlay;
        private int _next;
        private int _nextRemoved;
        private RuntimeCollectionKey? _current;

        internal RawEntriesEnumerator(RuntimeSetValue owner)
        {
            _owner = owner;
            _original = owner._entries;
            _revision = owner.Revision;
            _overlay = owner._overlay;
            _count = owner.SnapshotBuffersShared ? owner.VisibleSlotCount : _original.Count;
            _next = 0;
            _nextRemoved = 0;
            _current = null;
        }

        public readonly RuntimeCollectionKey? Current => _current;
        public readonly void Dispose() { }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public bool MoveNext()
        {
            if (_owner.Revision != _revision)
                ThrowModified();
            if ((uint)_next >= (uint)_count)
            {
                _current = null;
                return false;
            }
            var position = _next++;
            if (_overlay is null)
                _current = _original[position];
            else
                ReadOverlayPosition(position);
            return true;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void ReadOverlayPosition(int position)
        {
            var overlay = _overlay!;
            if (_nextRemoved < overlay.Removed.Count && overlay.Removed[_nextRemoved] == position)
            {
                _nextRemoved++;
                _current = null;
            }
            else
                _current = position < overlay.BaseSlots ? _original[position]
                    : overlay.Added[position - overlay.BaseSlots];
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ThrowModified() =>
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
    }

    internal int DebugSlotCount => SnapshotBuffersShared ? VisibleSlotCount : _entries.Count;

    internal bool TryReadDebugEntry(int index, out RuntimeValue value)
    {
        value = RuntimeValue.Void;
        if ((uint)index >= (uint)DebugSlotCount)
            return false;
        RuntimeCollectionKey? key;
        if (_overlay is { } overlay)
        {
            if (overlay.Removed.BinarySearch(index) >= 0)
                return false;
            key = index < overlay.BaseSlots ? _entries[index] : overlay.Added[index - overlay.BaseSlots];
        }
        else key = _entries[index];
        if (key is null)
            return false;
        value = key.Value.ToRuntimeValue(Type.ElementType);
        return true;
    }

    public IEnumerable<RuntimeValue> Entries()
    {
        var entries = GetRawEntriesEnumerator();
        while (entries.MoveNext())
        {
            var entry = entries.Current;
            if (entry is null)
            {
                continue;
            }

            yield return entry.Value.ToRuntimeValue(Type.ElementType);
        }
    }

    private void EnsureSameType(RuntimeSetValue other)
    {
        if (Type != other.Type)
        {
            throw new ArgumentException(
                $"Операция над множествами требует совпадения типов: получатель {Type.Name}, аргумент {other.Type.Name}.",
                nameof(other));
        }
    }

    /// <summary>
    /// Опрос отмены внутри собственного обхода. Проверка выполняется не на
    /// каждой итерации, а раз в <see cref="CancellationCheckInterval"/> элементов:
    /// частый опрос дороже самого обхода.
    /// </summary>
    private static void CheckCancellation(IRuntimeCancellationProvider? cancellation, int inspected)
    {
        if (cancellation is null || inspected % CancellationCheckInterval != 0)
        {
            return;
        }

        if (cancellation.IsCancellationRequested)
        {
            throw new SetOperationCancelledException();
        }
    }

    private bool WouldExceedSharedTextBudget(List<RuntimeCollectionKey> missing)
    {
        if (!SnapshotBuffersShared || Type.ElementType != TypeSymbol.String)
            return false;
        int remaining = _sharedAppendBudget is { Closed: false } budget
            ? SharedTextBudget - budget.AppendedTextLength : 0;
        foreach (var key in missing)
        {
            if (key.Text is not { Length: > 0 } text)
                continue;
            remaining -= text.Length;
            if (remaining <= 0)
                return true;
        }
        return false;
    }

    private bool ShouldUsePrivateAppend(int length)
    {
        if (_sharedAppendBudget is not { } budget)
            return true;
        if (budget.Closed || length >= SharedTextBudget - budget.AppendedTextLength)
        {
            budget.Closed = true;
            return true;
        }
        budget.AppendedTextLength += length;
        return false;
    }

    private void Append(RuntimeCollectionKey key)
    {
        if (_liveCount >= _maxEntryCount)
        {
            throw new SetEntryLimitException(
                $"Не удалось добавить элемент в множество: число элементов превышает предел {_maxEntryCount}.");
        }

        // Keep future keys beyond the shared text budget out of the base.
        if (_overlay is not null || (SnapshotBuffersShared && !HasHiddenSuffix
            && key.Text is { Length: > 0 } text && ShouldUsePrivateAppend(text.Length)))
        {
            if (OverlayHasRoom)
            {
                var overlay = WritableOverlay();
                overlay.Changes[key] = overlay.BaseSlots + overlay.Added.Count;
                overlay.Added.Add(key);
                _liveCount++;
                AdvanceRevision();
                return;
            }
            EnsureWritableSnapshotBuffers();
        }
        // At the newest prefix, appending never changes an existing
        // key or its index. Older snapshots stop at their own visible count.
        // Appending on an older branch must first discard the hidden suffix.
        if (HasHiddenSuffix)
            EnsureWritableSnapshotBuffers();
        _entries.Add(key);
        _indexByKey[key] = _entries.Count - 1;
        _liveCount++;
        AdvanceRevision();
    }

    private void Compact()
    {
        // This list has already been detached from published generations.
        // Stable in-place compaction preserves order and clears the old tail.
        var write = 0;
        for (var read = 0; read < _entries.Count; read++)
        {
            if (_entries[read] is not { } entry)
                continue;
            if (write != read)
                _entries[write] = entry;
            _indexByKey[entry] = write++;
        }
        _entries.RemoveRange(write, _entries.Count - write);
        _removedCount = 0;
        _snapshotState &= ~2;
    }

    private RuntimeCollectionKey NormalizeElement(RuntimeValue value)
    {
        return RuntimeCollectionKey.Create(value, Type.ElementType);
    }
}

/// <summary>
/// Число элементов множества превысило предел коллекции. Отказ перехватывается
/// обычным TRY/CATCH как ошибка времени выполнения.
/// </summary>
public sealed class SetEntryLimitException : Exception
{
    public SetEntryLimitException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Длительная операция множества прервана запросом отмены. Исключение
/// возникает только в чистой фазе, поэтому получатель не изменён: вызывающий
/// код прекращает выполнение, как при обычной отмене VM.
/// </summary>
public sealed class SetOperationCancelledException : Exception
{
    public SetOperationCancelledException()
        : base("Операция над множеством прервана запросом отмены.")
    {
    }
}
