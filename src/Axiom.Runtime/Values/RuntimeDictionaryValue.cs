using System.Collections;
using System.Runtime.CompilerServices;
using Axiom.Semantics;

namespace Axiom.Runtime;

/// <summary>
/// Типизированный словарь времени выполнения: ключ однозначно определяет
/// запись, а записи хранятся в порядке добавления. Замена значения сохраняет
/// место записи, удаление и повторное добавление помещают ключ в конец.
/// </summary>
public sealed class RuntimeDictionaryValue
{
    /// <summary>
    /// Предел числа записей следует общему пределу элементов коллекции, чтобы
    /// рост словаря не превращался в необратимый отказ процесса.
    /// </summary>
    internal const int MaxEntryCount = RuntimeArrayValue.MaxElementCount;

    private List<Entry?> _entries;
    private Dictionary<RuntimeCollectionKey, int> _indexByKey;
    // Flat lists use the published prefix and a lazy private-entry bitmap.
    // A dense atomic generation can instead share the list and use a
    // bounded overlay. Reuse the same reference slot to keep small copies
    // at their existing object size.
    private int _revision;
    private object? _privateState;
    private const int MaxOverlayEntries = 64;
    private bool _indexShared;
    private int _liveCount;
    private int _removedCount;
    private int VisibleSlotCount => _liveCount + _removedCount;

    public RuntimeDictionaryValue(DictionaryTypeSymbol type)
    {
        ArgumentNullException.ThrowIfNull(type);
        Type = type;
        _entries = [];
        _indexByKey = [];
    }

    private RuntimeDictionaryValue(RuntimeDictionaryValue source)
    {
        Type = source.Type;
        _entries = source._entries;
        _indexByKey = source._indexByKey;
        _liveCount = source._liveCount;
        _removedCount = source._removedCount;
        _indexShared = source._indexShared = true;

        var overlay = source._privateState as SnapshotOverlay ?? new SnapshotOverlay
        {
            AppendBounds = (source._privateState as FlatPublication)?.AppendBounds
        };
        if (Type.KeyType == TypeSymbol.String || Type.ValueType == TypeSymbol.String
            || Type.ValueType == TypeSymbol.RuntimeError)
            overlay.AppendBounds ??= new SharedAppendBounds();
        overlay.Published = true;
        overlay.PrivateEntries = null;
        _privateState = source._privateState = overlay;
    }

    // Only the scalar types accepted by RuntimeSnapshotFactory may share
    // entries. Actual values matter, not the declared value type.
    internal RuntimeDictionaryValue? TryShareAtomicStorage(int minimumCount = 1024, bool allowSparse = false)
    {
        if (_liveCount < minimumCount || (_removedCount != 0 &&
            (!allowSparse || _privateState is FlatPublication { SuppressSparseSharing: true }))
            || HasDisproportionateHiddenSuffix())
            return null;

        // A published overlay was validated already. Only new replacement
        // values can invalidate that fact; the base is never written.
        if (_privateState is SnapshotOverlay { Atomic: true })
            return new RuntimeDictionaryValue(this);

        if (_privateState is SnapshotOverlay overlay)
        {
            var entries = GetRawEntriesEnumerator();
            while (entries.MoveNext())
            {
                var entry = entries.Current;
                if (entry is not null && !IsShareableValue(entry.Value))
                    return null;
            }
            overlay.Atomic = true;
        }
        else
        {
            foreach (var entry in _entries)
                if (entry is not null && !IsShareableValue(entry.Value))
                    return null;
        }
        return new RuntimeDictionaryValue(this);
    }

    private bool HasDisproportionateHiddenSuffix()
    {
        if (!_indexShared)
            return false;
        var visible = (_privateState as SnapshotOverlay)?.Structure?.BaseSlots ?? VisibleSlotCount;
        var hidden = _entries.Count - visible;
        if (hidden >= 1024 && hidden > visible)
            return true;
        // A flattened generation can still share an index with a longer
        // sibling. That index alone may retain large hidden string keys.
        // Compare with physical slots, not live count: structural deltas
        // and tombstones must not look like a large abandoned suffix.
        var hiddenKeys = _indexByKey.Count - visible;
        // A budget-triggered private append stops the shared tail growing.
        // The already-published tail may still retain text that the old
        // full-tail heuristic would have released when copying a prefix.
        // Do not republish a hidden text-bearing prefix of a closed base.
        if ((hidden > 0 || hiddenKeys > 0)
            && ((_privateState as FlatPublication)?.AppendBounds
                ?? (_privateState as SnapshotOverlay)?.AppendBounds) is { Closed: true })
            return true;
        if (hiddenKeys >= 1024 && hiddenKeys > visible)
            return true;
        // Also check a moderate hidden suffix comparable to the visible prefix.
        return (hidden > 0 && hidden <= 2048 || hidden <= 0 && hiddenKeys > 0
            && hiddenKeys <= 2048 && visible <= 8192 && Type.KeyType == TypeSymbol.String)
            && HasHeavyHiddenStrings(visible, hidden);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool HasHeavyHiddenStrings(int visible, int hidden)
    {
        // Bounded heuristic: estimate UTF-16 payload, not object-graph size.
        // Copying a visible prefix also costs memory, so scale with its size.
        var remaining = Math.Max(131072L, (long)visible * 32);
        if (hidden > 0)
        {
            for (var i = visible; i < _entries.Count; i++)
            {
                if (_entries[i] is not { } entry) continue;
                var key = entry.Key.Text;
                remaining -= key?.Length ?? 0;
                remaining -= ValueTextLength(entry.Value, key);
                if (remaining <= 0) return true;
            }
        }
        else
        {
            // All future physical keys were appended to the shared index.
            // Account for tombstones as well as the count beyond the prefix:
            // Count - visible alone can underestimate the actual suffix.
            var bounds = (_privateState as FlatPublication)?.AppendBounds
                ?? (_privateState as SnapshotOverlay)?.AppendBounds;
            if (bounds is not null &&
                ((long)_indexByKey.Count - visible + _removedCount) * bounds.MaxAppendedLength < remaining)
                return false;

            // A flattened prefix can retain only the sibling's index. Its
            // positions still identify future keys; scan only modest indexes.
            foreach (var pair in _indexByKey)
            {
                if (pair.Value >= visible)
                    remaining -= pair.Key.Text?.Length ?? 0;
                if (remaining <= 0) return true;
            }
        }
        return false;
    }

    private static bool IsShareableValue(RuntimeValue value)
    {
        var type = value.Type;
        return type == TypeSymbol.String ? !value.RequiresCopyForStorage
            : type == TypeSymbol.Integer || type == TypeSymbol.Long
                || type == TypeSymbol.Double || type == TypeSymbol.Decimal
                || type == TypeSymbol.Boolean || type == TypeSymbol.Date
                || type == TypeSymbol.Time || type == TypeSymbol.DateTime
                || type == TypeSymbol.UtcDateTime || type == TypeSymbol.RuntimeError
                || type == TypeSymbol.Void;
    }

    // One monotonically increasing summary per published append-only base.
    // A flat owner that keeps the index also keeps its conservative budget.
    private sealed class SharedAppendBounds
    {
        public int MaxAppendedLength;
        public int AppendedTextLength;
        public bool Closed;
    }

    private sealed class SnapshotOverlay
    {
        public SharedAppendBounds? AppendBounds;
        public Dictionary<int, Entry?>? Changes;
        public StructuralDelta? Structure;
        public HashSet<int>? PrivateEntries;
        public bool Published;
        public bool Atomic = true;


        public SnapshotOverlay() { }

        public SnapshotOverlay(SnapshotOverlay source)
        {
            Changes = source.Changes is null ? null : new Dictionary<int, Entry?>(source.Changes);
            Structure = source.Structure is null ? null : new StructuralDelta(source.Structure);
            Atomic = source.Atomic;
            AppendBounds = source.AppendBounds;

        }
    }

    // The base index and list remain append-only for sibling generations.
    // Once a key is removed, positions in this generation are resolved by
    // this bounded map; -1 means absent, and new slots follow BaseSlots.
    private sealed class StructuralDelta(int baseSlots)
    {
        public readonly int BaseSlots = baseSlots;
        public readonly Dictionary<RuntimeCollectionKey, int> Keys = [];

        public StructuralDelta(StructuralDelta source) : this(source.BaseSlots)
        {
            Keys = new Dictionary<RuntimeCollectionKey, int>(source.Keys);
        }
    }

    // Allocated only when a published overlay must become a flat list.
    // New entries beyond Count are private; old positions use the bitmap.
    private sealed class FlatPublication(int count)
    {
        public SharedAppendBounds? AppendBounds;
        public int Count = count;
        public BitArray? PrivateEntries;
        public bool SuppressSparseSharing;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Entry? ReadEntry(int index)
    {
        if (_privateState is SnapshotOverlay { Changes: { } changes }
            && changes.TryGetValue(index, out var replacement))
            return replacement;
        return _entries[index];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryWriteOverlay(int index, RuntimeCollectionKey key, RuntimeValue value)
    {
        if (_privateState is not SnapshotOverlay overlay)
            return false;
        if ((overlay.Structure is not null && !IsShareableValue(value))
            || (overlay.Changes is { Count: >= MaxOverlayEntries } changes && !changes.ContainsKey(index)))
        {
            FlattenOverlay();
            return false;
        }
        if (overlay.Published)
            overlay = new SnapshotOverlay(overlay);
        if (overlay.PrivateEntries?.Contains(index) == true)
        {
            var entry = overlay.Changes![index]!;
            entry.Key = key;
            entry.Value = value;
        }
        else
        {
            var replacement = new Entry(key, value);
            (overlay.Changes ??= [])[index] = replacement;
            (overlay.PrivateEntries ??= []).Add(index);
        }
        overlay.Atomic &= IsShareableValue(value);

        _privateState = overlay;
        return true;
    }

    // Structural operations need an ordinary list with stable positions.
    // Entries from either layer are still published and must be replaced
    // on their first subsequent write.
    private void FlattenOverlay()
    {
        if (_privateState is not SnapshotOverlay overlay) return;
        // A shared base may have grown beyond this generation. Copy only
        // visible positions, including any replacements from this overlay.
        var structure = overlay.Structure;
        var list = _entries.GetRange(0, structure?.BaseSlots ?? VisibleSlotCount);
        if (structure is not null)
        {
            while (list.Count < VisibleSlotCount)
                list.Add(null);
        }
        if (overlay.Changes is { } changes)
            foreach (var change in changes)
                list[change.Key] = change.Value;
        var publication = new FlatPublication(list.Count)
        {
            AppendBounds = structure is null ? overlay.AppendBounds : null
        };
        if (structure is not null)
        {
            // Equal live counts do not imply equal membership after
            // removal and insertion. Rebuild the index from visible slots.
            var index = new Dictionary<RuntimeCollectionKey, int>(_liveCount, _indexByKey.Comparer);
            for (var i = 0; i < list.Count; i++)
                if (list[i] is { } entry)
                    index.Add(entry.Key, i);
            _indexByKey = index;
            _indexShared = false;
            publication.SuppressSparseSharing = true;
        }
        _entries = list;
        _privateState = publication;
    }

    private void EnsureWritableIndex()
    {
        if (!_indexShared) return;
        if (_indexByKey.Count == _liveCount)
            _indexByKey = new Dictionary<RuntimeCollectionKey, int>(_indexByKey, _indexByKey.Comparer);
        else
        {
            // A flat generation may still share an index with a sibling
            // whose list has grown independently. Rebuild only visible keys.
            var index = new Dictionary<RuntimeCollectionKey, int>(_liveCount, _indexByKey.Comparer);
            for (var i = 0; i < _entries.Count; i++)
                if (_entries[i] is { } entry)
                    index.Add(entry.Key, i);
            _indexByKey = index;
        }
        _indexShared = false;
        if (_privateState is FlatPublication publication)
            publication.AppendBounds = null;
    }

    public DictionaryTypeSymbol Type { get; }

    public int Count => _liveCount;

    public bool ContainsKey(RuntimeValue key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return ContainsKey(NormalizeKey(key));
    }

    internal bool ContainsKey(RuntimeCollectionKey key) => TryGetVisibleIndex(key, out _);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetVisibleIndex(RuntimeCollectionKey key, out int index)
    {
        var found = _indexByKey.TryGetValue(key, out index);
        if (_privateState is SnapshotOverlay { Structure: { } structure })
            return TryResolveStructuralIndex(structure, key, found, ref index);
        return found && (index < _liveCount || !_indexShared || index < VisibleSlotCount);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryResolveStructuralIndex(StructuralDelta structure,
        RuntimeCollectionKey key, bool found, ref int index)
    {
        if (structure.Keys.TryGetValue(key, out var changed))
        {
            index = changed;
            return index >= 0;
        }
        return found && index < structure.BaseSlots;
    }

    /// <summary>
    /// Добавляет новую запись. Повторный ключ не создаёт вторую запись и
    /// сообщается вызывающему коду отдельным признаком.
    /// </summary>
    public bool TryAdd(RuntimeValue key, RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);

        return TryAdd(NormalizeKey(key), value);
    }

    internal bool TryAdd(RuntimeCollectionKey normalizedKey, RuntimeValue value)
    {
        if (ContainsKey(normalizedKey))
        {
            return false;
        }

        Append(normalizedKey, value);
        return true;
    }

    /// <summary>
    /// Заменяет существующую запись либо добавляет отсутствующую. Замена
    /// сохраняет место в порядке добавления.
    /// </summary>
    public void Set(RuntimeValue key, RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);

        Set(NormalizeKey(key), value);
    }

    internal void Set(RuntimeCollectionKey normalizedKey, RuntimeValue value)
    {
        if (TryGetVisibleIndex(normalizedKey, out var index))
        {
            var prepared = PrepareValue(value);
            if (_privateState is SnapshotOverlay && TryWriteOverlay(index, normalizedKey, prepared))
            {
                _revision = unchecked(_revision + 1);
                return;
            }
            var publication = _privateState as FlatPublication;
            if (_entries[index] is not { } entry
                || (publication is not null && index < publication.Count && publication.PrivateEntries?[index] != true))
            {
                var replacement = new Entry(normalizedKey, prepared);
                if (publication is not null && index < publication.Count)
                    (publication.PrivateEntries ??= new BitArray(publication.Count))[index] = true;
                _entries[index] = replacement;
            }
            else
            {
                entry.Key = normalizedKey;
                entry.Value = prepared;
            }
            _revision = unchecked(_revision + 1);
            return;
        }

        Append(normalizedKey, value);
    }

    public bool TryGetValue(RuntimeValue key, out RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(key);

        return TryGetValue(NormalizeKey(key), out value);
    }

    internal bool TryGetValue(RuntimeCollectionKey key, out RuntimeValue value)
    {
        if (TryGetVisibleIndex(key, out var index))
        {
            value = ReadEntry(index)!.Value;
            return true;
        }

        value = RuntimeValue.Void;
        return false;
    }

    /// <summary>
    /// Удаляет запись по ключу. Отсутствующий ключ не является ошибкой:
    /// вызывающий код получает FALSE и продолжает работу.
    /// </summary>
    public bool Remove(RuntimeValue key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return Remove(NormalizeKey(key));
    }

    internal bool Remove(RuntimeCollectionKey normalizedKey)
    {
        if (_indexShared && !ContainsKey(normalizedKey))
            return false;
        if (_privateState is SnapshotOverlay { Atomic: true } overlay
            && TryRemoveOverlay(overlay, normalizedKey))
            return true;
        var wasShared = _indexShared;
        FlattenOverlay();
        EnsureWritableIndex();
        if (!_indexByKey.Remove(normalizedKey, out var index))
        {
            return false;
        }

        if (wasShared && _privateState is FlatPublication publication)
            publication.SuppressSparseSharing = true;
        _entries[index] = null;
        _revision = unchecked(_revision + 1);
        _liveCount--;
        _removedCount++;

        // Освободившиеся места убираются, когда их становится больше половины:
        // порядок оставшихся записей при этом не меняется.
        if (_removedCount > _liveCount)
        {
            Compact();
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryRemoveOverlay(SnapshotOverlay overlay, RuntimeCollectionKey key)
    {
        if (!TryGetVisibleIndex(key, out var index))
            return false;
        if (overlay.Changes is { Count: >= MaxOverlayEntries } changes && !changes.ContainsKey(index))
            return false;
        if (overlay.Published)
            overlay = new SnapshotOverlay(overlay);
        var structure = overlay.Structure ??= new StructuralDelta(VisibleSlotCount);
        structure.Keys[key] = -1;
        (overlay.Changes ??= [])[index] = null;
        overlay.PrivateEntries?.Remove(index);
        _privateState = overlay;
        _liveCount--;
        _removedCount++;
        _revision = unchecked(_revision + 1);
        if (_removedCount > _liveCount)
        {
            FlattenOverlay();
            Compact();
        }
        return true;
    }

    /// <summary>
    /// Ключи в порядке добавления как самостоятельный одномерный массив с
    /// границами 1..Count. Изменение словаря после вызова не меняет результат.
    /// </summary>
    public RuntimeValue CreateKeysArray()
    {
        var keyType = Type.KeyType;
        var array = new RuntimeArrayValue(keyType, fixedStringLength: null, rank: 1);
        array.Allocate([1], [_liveCount]);

        var position = 1;
        var entries = GetRawEntriesEnumerator();
        while (entries.MoveNext())
        {
            var entry = entries.Current;
            if (entry is null)
            {
                continue;
            }

            entry.Key.WriteToArray(array, position, keyType);
            position++;
        }

        return RuntimeValue.FromArray((ArrayTypeSymbol)ArrayTypeSymbol.Create(keyType), array);
    }

    /// <summary>
    /// Копия для снимка состояния отладчика: записи сохраняют порядок, а
    /// значения копируются отдельным обходом, чтобы общие ссылки не терялись.
    /// </summary>
    public RuntimeDictionaryValue CreateEmptyForSnapshot()
    {
        return new RuntimeDictionaryValue(Type);
    }

    /// <summary>
    /// Добавляет запись при восстановлении снимка без проверки повторного
    /// ключа: снимок уже содержит согласованный набор записей.
    /// </summary>
    public void AppendForSnapshot(RuntimeValue key, RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);

        AppendForSnapshotRaw(NormalizeKey(key), value);
    }

    /// <summary>
    /// Добавление по уже приведённому ключу: путь независимого копирования
    /// без повторной нормализации и без промежуточных обёрток.
    /// </summary>
    internal void AppendForSnapshotRaw(RuntimeCollectionKey key, RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // A private target already contains normalized, copied values.
        // TryAdd combines duplicate detection and index insertion.
        // Shared targets and the limit boundary retain the general path.
        if (_privateState is null && !_indexShared && _liveCount < MaxEntryCount)
        {
            if (_indexByKey.TryAdd(key, _entries.Count))
            {
                _entries.Add(new Entry(key, value));
                _liveCount++;
                _revision = unchecked(_revision + 1);
            }
            return;
        }

        if (ContainsKey(key))
        {
            return;
        }

        // Снимок уже содержит согласованные значения: повторное копирование
        // разорвало бы общие ссылки, сохранённые обходом графа.
        Append(key, value, prepareValue: false);
    }

    internal int DebugSlotCount => _indexShared ? VisibleSlotCount : _entries.Count;

    internal bool TryReadDebugEntry(int index, out RuntimeValue key, out RuntimeValue value)
    {
        key = value = RuntimeValue.Void;
        if ((uint)index >= (uint)DebugSlotCount || ReadEntry(index) is not { } entry)
            return false;
        key = entry.Key.ToRuntimeValue(Type.KeyType);
        value = entry.Value;
        return true;
    }

    public IEnumerable<(RuntimeValue Key, RuntimeValue Value)> Entries()
    {
        var entries = GetRawEntriesEnumerator();
        while (entries.MoveNext())
        {
            var entry = entries.Current;
            if (entry is null)
            {
                continue;
            }

            yield return (entry.Key.ToRuntimeValue(Type.KeyType), entry.Value);
        }
    }

    /// <summary>
    /// Записи в порядке добавления без обёрток ключей: путь независимого
    /// копирования, где ключ уже хранится в приведённом виде.
    /// </summary>
    internal RawEntriesEnumerator GetRawEntriesEnumerator() => new(this);

    internal struct RawEntriesEnumerator
    {
        private readonly RuntimeDictionaryValue _owner;
        private readonly List<Entry?> _original;
        private readonly int _revision;
        private readonly int _count;
        private readonly Dictionary<int, Entry?>? _changes;
        private int _index;
        private Entry? _current;

        internal RawEntriesEnumerator(RuntimeDictionaryValue owner)
        {
            _owner = owner;
            _original = owner._entries;
            _revision = owner._revision;
            _count = owner._indexShared ? owner.VisibleSlotCount : _original.Count;
            _changes = (owner._privateState as SnapshotOverlay)?.Changes;
            _index = 0;
            _current = null;
        }

        public readonly Entry? Current => _current;
        public readonly void Dispose() { }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext()
        {
            if (_owner._revision != _revision)
                ThrowModified();
            if ((uint)_index >= (uint)_count)
            {
                _current = null;
                return false;
            }
            _current = _changes is not null && _changes.TryGetValue(_index, out var replacement)
                ? replacement : _original[_index];
            _index++;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowModified() =>
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
    }

    /// <summary>
    /// Предвыделяет место под известное число записей при независимом
    /// копировании: рост списка записей и индекса с нуля не выполняется
    /// (приём PyDict_Copy — копия под размер источника).
    /// </summary>
    internal void ReserveForSnapshot(int count)
    {
        if (_privateState is SnapshotOverlay) return;
        _entries.EnsureCapacity(count);
        EnsureWritableIndex();
        _indexByKey.EnsureCapacity(count);
    }

    /// <summary>
    /// Значение приводится к виду хранения по действующим правилам Axiom:
    /// запись TYPE копируется, массив сохраняет обычную общую ссылку, а
    /// накопитель строки превращается в готовую строку.
    /// </summary>
    private static RuntimeValue PrepareValue(RuntimeValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.CopyForStorage();
    }

    private void Append(RuntimeCollectionKey key, RuntimeValue value, bool prepareValue = true)
    {
        if (_liveCount >= MaxEntryCount)
        {
            throw new DictionaryEntryLimitException(
                $"Не удалось добавить запись в словарь: число записей превышает предел {MaxEntryCount}.");
        }

        var stored = prepareValue ? PrepareValue(value) : value;
        if (_privateState is SnapshotOverlay { Structure: not null } overlay)
        {
            if (overlay.Atomic && IsShareableValue(stored) && TryAppendOverlay(overlay, key, stored))
                return;
            FlattenOverlay();
        }
        // Atomic append at the newest prefix changes no existing entry.
        // Old generations hide the suffix by their own count. Never put
        // composite values in a shared base, or grow an index that belongs
        // to a longer sibling list.
        if (_privateState is not SnapshotOverlay { Atomic: true }
            || _entries.Count != VisibleSlotCount || _indexByKey.Count != _liveCount
            || !IsShareableValue(stored))
        {
            FlattenOverlay();
            EnsureWritableIndex();
        }
        else if (ShouldUsePrivateAppend((SnapshotOverlay)_privateState, key, stored))
        {
            // An over-budget future payload must not become reachable through
            // older published prefixes. Reuse the bounded structural delta.
            if (TryAppendPrivateShared((SnapshotOverlay)_privateState, key, stored))
                return;
            FlattenOverlay();
            EnsureWritableIndex();
        }
        _entries.Add(new Entry(key, stored));
        _indexByKey[key] = _entries.Count - 1;
        if (_indexShared && key.Text is { } text
            && _privateState is SnapshotOverlay { AppendBounds: { } bounds }
            && text.Length > bounds.MaxAppendedLength)
            bounds.MaxAppendedLength = text.Length;
        _liveCount++;
        _revision = unchecked(_revision + 1);
    }

    private const int SharedTextBudget = 131072;

    private static long ValueTextLength(RuntimeValue value, string? key) =>
        value.Value switch
        {
            string text when !ReferenceEquals(key, text) => text.Length,
            RuntimeErrorValue error => (long)error.Code.Length + error.Message.Length
                + (error.Document?.Length ?? 0),
            _ => 0
        };

    private static bool ShouldUsePrivateAppend(SnapshotOverlay overlay, RuntimeCollectionKey key, RuntimeValue stored)
    {
        var length = (long)(key.Text?.Length ?? 0) + ValueTextLength(stored, key.Text);
        if (length == 0)
            return false;
        // Unexpected actual text in a non-text dictionary is conservative:
        // do not publish it into an untracked base.
        if (overlay.AppendBounds is not { } bounds)
            return true;
        if (bounds.Closed || length >= SharedTextBudget - bounds.AppendedTextLength)
        {
            bounds.Closed = true;
            return true;
        }
        bounds.AppendedTextLength += (int)length;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryAppendPrivateShared(SnapshotOverlay overlay, RuntimeCollectionKey key, RuntimeValue stored)
    {
        if (overlay.Changes is { Count: >= MaxOverlayEntries })
            return false;
        if (overlay.Published)
            overlay = new SnapshotOverlay(overlay);
        overlay.Structure = new StructuralDelta(VisibleSlotCount);
        return TryAppendOverlay(overlay, key, stored);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryAppendOverlay(SnapshotOverlay overlay, RuntimeCollectionKey key, RuntimeValue stored)
    {
        if (overlay.Changes is { Count: >= MaxOverlayEntries })
            return false;
        if (overlay.Published)
            overlay = new SnapshotOverlay(overlay);
        var position = VisibleSlotCount;
        overlay.Structure!.Keys[key] = position;
        (overlay.Changes ??= [])[position] = new Entry(key, stored);
        (overlay.PrivateEntries ??= []).Add(position);
        _privateState = overlay;
        _liveCount++;
        _revision = unchecked(_revision + 1);
        return true;
    }

    private void Compact()
    {
        // This list has already been detached from published generations.
        // Stable in-place compaction preserves order and clears the old tail.
        var write = 0;
        // If the entire live prefix is dense, all remaining slots are
        // tombstones and the existing index is already correct.
        // Leave the original compaction loop for every other layout.
        while (write < _liveCount && _entries[write] is not null)
            write++;
        if (write != _liveCount)
        {
            write = 0;
            for (var read = 0; read < _entries.Count; read++)
            {
                if (_entries[read] is not { } entry)
                    continue;
                if (write != read)
                    _entries[write] = entry;
                _indexByKey[entry.Key] = write++;
            }
        }
        _entries.RemoveRange(write, _entries.Count - write);
        _removedCount = 0;
        // Indices changed: discard private markers rather than accidentally
        // treating another generation's entry as writable.
        if (_privateState is FlatPublication publication)
        {
            publication.Count = _entries.Count;
            publication.PrivateEntries = null;
            publication.SuppressSparseSharing = false;
        }
    }

    private RuntimeCollectionKey NormalizeKey(RuntimeValue key)
    {
        return RuntimeCollectionKey.Create(key, Type.KeyType);
    }

    /// <summary>
    /// Запись словаря. Класс, а не struct: рост списка ссылок при заполнении
    /// измеренно дешевле роста массива структур (struct-вариант давал +14 %
    /// выделений на добавление ради сокращения копии — отклонён).
    /// </summary>
    internal sealed class Entry
    {
        public Entry(RuntimeCollectionKey key, RuntimeValue value)
        {
            Key = key;
            Value = value;
        }

        public RuntimeCollectionKey Key { get; set; }

        public RuntimeValue Value { get; set; }

    }
}

/// <summary>
/// Число записей словаря превысило предел коллекции. Отказ перехватывается
/// обычным TRY/CATCH как ошибка времени выполнения.
/// </summary>
public sealed class DictionaryEntryLimitException : Exception
{
    public DictionaryEntryLimitException(string message)
        : base(message)
    {
    }
}
