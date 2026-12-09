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
    // The low bit marks shared buffers; all other bits form the local
    // enumeration revision. Publication never changes the revision.
    private int _snapshotState;
    private bool SnapshotBuffersShared
    {
        get => (_snapshotState & 1) != 0;
        set => _snapshotState = value ? _snapshotState | 1 : _snapshotState & ~1;
    }

    private int Revision => _snapshotState & ~1;
    private bool HasHiddenSuffix => SnapshotBuffersShared && _entries.Count != _liveCount;

    private void AdvanceRevision() => _snapshotState = unchecked(_snapshotState + 2);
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
        }
        else
        {
            source.CopyVisibleBuffers(out _entries, out _indexByKey);
        }
        _liveCount = source._liveCount;
    }

    // Only compact lists can reuse the index positions verbatim. Keep
    // small sets on the existing path and preserve the applicable limit.
    private RuntimeSetValue? TryCopyDense(int limit) =>
        _removedCount == 0 && _liveCount >= 32 && _liveCount <= limit
            ? new RuntimeSetValue(this, limit) : null;

    internal RuntimeSetValue? TryCopyDenseForValueCopy() => TryCopyDense(_maxEntryCount);
    internal RuntimeSetValue? TryCopyDenseForSnapshot()
    {
        var limit = EntryLimitOverride.Value ?? MaxEntryCount;
        return _removedCount == 0 && _liveCount >= 32 && _liveCount <= limit
            ? new RuntimeSetValue(this, limit, shareSnapshotBuffers: true)
            : null;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void EnsureWritableSnapshotBuffers()
    {
        if (!SnapshotBuffersShared) return;
        CopyVisibleBuffers(out var entries, out var index);
        _entries = entries;
        _indexByKey = index;
        SnapshotBuffersShared = false;
    }

    private void CopyVisibleBuffers(out List<RuntimeCollectionKey?> entries,
        out Dictionary<RuntimeCollectionKey, int> index)
    {
        if (!HasHiddenSuffix)
        {
            entries = new List<RuntimeCollectionKey?>(_entries);
            index = new Dictionary<RuntimeCollectionKey, int>(_indexByKey, _indexByKey.Comparer);
            return;
        }

        // A historical prefix must never expose or copy future keys.
        entries = _entries.GetRange(0, _liveCount);
        index = new Dictionary<RuntimeCollectionKey, int>(_liveCount, _indexByKey.Comparer);
        for (var i = 0; i < entries.Count; i++)
            index.Add(entries[i]!.Value, i);
    }

    public SetTypeSymbol Type { get; }

    public int Count => _liveCount;

    public bool Contains(RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Contains(NormalizeElement(value));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal bool Contains(RuntimeCollectionKey key) =>
        _indexByKey.TryGetValue(key, out var index)
            && (index < _liveCount || !SnapshotBuffersShared);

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
        if (SnapshotBuffersShared && !Contains(normalized))
            return false;
        if (SnapshotBuffersShared)
            EnsureWritableSnapshotBuffers();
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
        HashSet<RuntimeCollectionKey> keep;
        if (other.HasHiddenSuffix)
        {
            keep = new HashSet<RuntimeCollectionKey>(other._liveCount);
            for (var i = 0; i < other._liveCount; i++)
                keep.Add(other._entries[i]!.Value);
        }
        else
            keep = new HashSet<RuntimeCollectionKey>(other._indexByKey.Keys);
        var removed = new List<RuntimeCollectionKey>();
        var inspected = 0;
        var entries = GetRawEntriesEnumerator();
        while (entries.MoveNext())
        {
            var entry = entries.Current;
            if (entry is null)
            {
                continue;
            }

            CheckCancellation(cancellation, ++inspected);

            if (keep.Contains(entry.Value))
            {
                continue;
            }

            removed.Add(entry.Value);
        }

        // Вторая фаза: удаление после полного расчёта. Отмена здесь не
        // опрашивается, чтобы получатель не остался изменённым частично.
        if (removed.Count != 0 && SnapshotBuffersShared)
            EnsureWritableSnapshotBuffers();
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
        private int _next;
        private RuntimeCollectionKey? _current;

        internal RawEntriesEnumerator(RuntimeSetValue owner)
        {
            _owner = owner;
            _original = owner._entries;
            _revision = owner.Revision;
            _count = owner.SnapshotBuffersShared ? owner._liveCount : _original.Count;
            _next = 0;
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
            _current = _original[_next++];
            return true;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ThrowModified() =>
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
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

    private void Append(RuntimeCollectionKey key)
    {
        if (_liveCount >= _maxEntryCount)
        {
            throw new SetEntryLimitException(
                $"Не удалось добавить элемент в множество: число элементов превышает предел {_maxEntryCount}.");
        }

        // At the newest dense prefix, appending never changes an existing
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
        var compacted = new List<RuntimeCollectionKey?>(_liveCount);
        foreach (var entry in _entries)
        {
            if (entry is null)
            {
                continue;
            }

            _indexByKey[entry.Value] = compacted.Count;
            compacted.Add(entry);
        }

        _entries.Clear();
        _entries.AddRange(compacted);
        _removedCount = 0;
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
