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

    private readonly List<Entry?> _entries = [];
    private readonly Dictionary<RuntimeCollectionKey, int> _indexByKey = [];
    private int _liveCount;
    private int _removedCount;

    public RuntimeDictionaryValue(DictionaryTypeSymbol type)
    {
        ArgumentNullException.ThrowIfNull(type);
        Type = type;
    }

    public DictionaryTypeSymbol Type { get; }

    public int Count => _liveCount;

    public bool ContainsKey(RuntimeValue key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return ContainsKey(NormalizeKey(key));
    }

    internal bool ContainsKey(RuntimeCollectionKey key) => _indexByKey.ContainsKey(key);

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
        if (_indexByKey.ContainsKey(normalizedKey))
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
        if (_indexByKey.TryGetValue(normalizedKey, out var index))
        {
            var prepared = PrepareValue(value);
            if (_entries[index] is not { } entry)
            {
                _entries[index] = new Entry(normalizedKey, prepared);
                return;
            }
            entry.Key = normalizedKey;
            entry.Value = prepared;
            // Запись в List повышает его версию, как и прежняя замена
            // экземпляра: перечислитель по-прежнему замечает изменение.
            _entries[index] = entry;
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
        if (_indexByKey.TryGetValue(key, out var index))
        {
            value = _entries[index]!.Value;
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
        if (!_indexByKey.Remove(normalizedKey, out var index))
        {
            return false;
        }

        _entries[index] = null;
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
        foreach (var entry in _entries)
        {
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

        if (_indexByKey.ContainsKey(key))
        {
            return;
        }

        // Снимок уже содержит согласованные значения: повторное копирование
        // разорвало бы общие ссылки, сохранённые обходом графа.
        Append(key, value, prepareValue: false);
    }

    public IEnumerable<(RuntimeValue Key, RuntimeValue Value)> Entries()
    {
        foreach (var entry in _entries)
        {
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
    internal List<Entry?>.Enumerator GetRawEntriesEnumerator() => _entries.GetEnumerator();

    /// <summary>
    /// Предвыделяет место под известное число записей при независимом
    /// копировании: рост списка записей и индекса с нуля не выполняется
    /// (приём PyDict_Copy — копия под размер источника).
    /// </summary>
    internal void ReserveForSnapshot(int count)
    {
        _entries.EnsureCapacity(count);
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

        _entries.Add(new Entry(key, prepareValue ? PrepareValue(value) : value));
        _indexByKey[key] = _entries.Count - 1;
        _liveCount++;
    }

    private void Compact()
    {
        var compacted = new List<Entry?>(_liveCount);
        foreach (var entry in _entries)
        {
            if (entry is null)
            {
                continue;
            }

            _indexByKey[entry.Key] = compacted.Count;
            compacted.Add(entry);
        }

        _entries.Clear();
        _entries.AddRange(compacted);
        _removedCount = 0;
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
