using System.Collections;

namespace System.Collections.Generic;

internal sealed class DictionaryKeyCollection<TKey, TValue> : ICollection<TKey>
{
    private readonly Dictionary<TKey, TValue> _dictionary;

    internal DictionaryKeyCollection(Dictionary<TKey, TValue> dictionary)
    {
        _dictionary = dictionary;
    }

    public int Count => _dictionary.Count;

    public bool IsReadOnly => true;

    public void Add(TKey item)
    {
        throw new NotSupportedException();
    }

    public void Clear()
    {
        throw new NotSupportedException();
    }

    public bool Remove(TKey item)
    {
        throw new NotSupportedException();
    }

    public bool Contains(TKey item) => _dictionary.ContainsKey(item);

    public void CopyTo(TKey[] array, int arrayIndex)
    {
        if (array == null)
        {
            throw new ArgumentNullException("array");
        }

        if (arrayIndex < 0 || arrayIndex > array.Length - Count)
        {
            throw new ArgumentException("The range is outside the array.");
        }

        for (int entry = 0; entry < _dictionary.Used; entry++)
        {
            if (_dictionary.LiveAt(entry))
            {
                array[arrayIndex] = _dictionary.KeyAt(entry);
                arrayIndex++;
            }
        }
    }

    public IEnumerator<TKey> GetEnumerator() => new DictionaryKeyEnumerator<TKey, TValue>(_dictionary);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class DictionaryValueCollection<TKey, TValue> : ICollection<TValue>
{
    private readonly Dictionary<TKey, TValue> _dictionary;

    internal DictionaryValueCollection(Dictionary<TKey, TValue> dictionary)
    {
        _dictionary = dictionary;
    }

    public int Count => _dictionary.Count;

    public bool IsReadOnly => true;

    public void Add(TValue item)
    {
        throw new NotSupportedException();
    }

    public void Clear()
    {
        throw new NotSupportedException();
    }

    public bool Remove(TValue item)
    {
        throw new NotSupportedException();
    }

    public bool Contains(TValue item)
    {
        for (int entry = 0; entry < _dictionary.Used; entry++)
        {
            if (_dictionary.LiveAt(entry) && ElementEquality.AreEqual(_dictionary.ValueAt(entry), item))
            {
                return true;
            }
        }

        return false;
    }

    public void CopyTo(TValue[] array, int arrayIndex)
    {
        if (array == null)
        {
            throw new ArgumentNullException("array");
        }

        if (arrayIndex < 0 || arrayIndex > array.Length - Count)
        {
            throw new ArgumentException("The range is outside the array.");
        }

        for (int entry = 0; entry < _dictionary.Used; entry++)
        {
            if (_dictionary.LiveAt(entry))
            {
                array[arrayIndex] = _dictionary.ValueAt(entry);
                arrayIndex++;
            }
        }
    }

    public IEnumerator<TValue> GetEnumerator() => new DictionaryValueEnumerator<TKey, TValue>(_dictionary);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class DictionaryKeyEnumerator<TKey, TValue> : IEnumerator<TKey>
{
    private readonly Dictionary<TKey, TValue> _dictionary;
    private int _index;
    private TKey _current;

    internal DictionaryKeyEnumerator(Dictionary<TKey, TValue> dictionary)
    {
        _dictionary = dictionary;
        _current = default(TKey);
    }

    public TKey Current => _current;

    object IEnumerator.Current
    {
        get
        {
            throw new NotSupportedException();
        }
    }

    public bool MoveNext()
    {
        while (_index < _dictionary.Used)
        {
            if (_dictionary.LiveAt(_index))
            {
                _current = _dictionary.KeyAt(_index);
                _index++;
                return true;
            }

            _index++;
        }

        _current = default(TKey);
        return false;
    }

    public void Reset()
    {
        _index = 0;
        _current = default(TKey);
    }

    public void Dispose()
    {
    }
}

internal sealed class DictionaryValueEnumerator<TKey, TValue> : IEnumerator<TValue>
{
    private readonly Dictionary<TKey, TValue> _dictionary;
    private int _index;
    private TValue _current;

    internal DictionaryValueEnumerator(Dictionary<TKey, TValue> dictionary)
    {
        _dictionary = dictionary;
        _current = default(TValue);
    }

    public TValue Current => _current;

    object IEnumerator.Current
    {
        get
        {
            throw new NotSupportedException();
        }
    }

    public bool MoveNext()
    {
        while (_index < _dictionary.Used)
        {
            if (_dictionary.LiveAt(_index))
            {
                _current = _dictionary.ValueAt(_index);
                _index++;
                return true;
            }

            _index++;
        }

        _current = default(TValue);
        return false;
    }

    public void Reset()
    {
        _index = 0;
        _current = default(TValue);
    }

    public void Dispose()
    {
    }
}
