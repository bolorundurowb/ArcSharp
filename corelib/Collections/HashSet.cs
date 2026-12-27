using System.Collections;

namespace System.Collections.Generic;

public sealed class HashSet<T> : ICollection<T>
{
    private readonly Dictionary<T, bool> _items;

    public HashSet()
    {
        _items = new Dictionary<T, bool>();
    }

    public int Count => _items.Count;

    public bool IsReadOnly => false;

    void ICollection<T>.Add(T item)
    {
        Add(item);
    }

    public void CopyTo(T[] array, int arrayIndex)
    {
        if (array == null)
        {
            throw new ArgumentNullException("array");
        }

        if (arrayIndex < 0 || arrayIndex > array.Length - Count)
        {
            throw new ArgumentException("The range is outside the array.");
        }

        foreach (T item in this)
        {
            array[arrayIndex] = item;
            arrayIndex++;
        }
    }

    public void UnionWith(IEnumerable<T> other)
    {
        if (other == null)
        {
            throw new ArgumentNullException("other");
        }

        foreach (T item in other)
        {
            Add(item);
        }
    }

    public void IntersectWith(IEnumerable<T> other)
    {
        if (other == null)
        {
            throw new ArgumentNullException("other");
        }

        var keep = new HashSet<T>();
        foreach (T item in other)
        {
            if (Contains(item))
            {
                keep.Add(item);
            }
        }

        var drop = new List<T>();
        foreach (T item in this)
        {
            if (!keep.Contains(item))
            {
                drop.Add(item);
            }
        }

        for (int i = 0; i < drop.Count; i++)
        {
            Remove(drop[i]);
        }
    }

    public void ExceptWith(IEnumerable<T> other)
    {
        if (other == null)
        {
            throw new ArgumentNullException("other");
        }

        foreach (T item in other)
        {
            Remove(item);
        }
    }

    public bool SetEquals(IEnumerable<T> other)
    {
        if (other == null)
        {
            throw new ArgumentNullException("other");
        }

        var copy = new HashSet<T>();
        foreach (T item in other)
        {
            copy.Add(item);
        }

        if (copy.Count != Count)
        {
            return false;
        }

        foreach (T item in this)
        {
            if (!copy.Contains(item))
            {
                return false;
            }
        }

        return true;
    }

    public IEnumerator<T> GetEnumerator()
    {
        return new HashSetEnumerator<T>(_items.GetEnumerator());
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public bool Add(T item)
    {
        if (_items.ContainsKey(item))
        {
            return false;
        }

        _items.Add(item, true);
        return true;
    }

    public bool Contains(T item)
    {
        return _items.ContainsKey(item);
    }

    public bool Remove(T item)
    {
        return _items.Remove(item);
    }

    public void Clear()
    {
        _items.Clear();
    }
}

internal sealed class HashSetEnumerator<T> : IEnumerator<T>
{
    private readonly IEnumerator<KeyValuePair<T, bool>> _entries;

    public HashSetEnumerator(IEnumerator<KeyValuePair<T, bool>> entries)
    {
        _entries = entries;
    }

    public T Current => _entries.Current.Key;

    object IEnumerator.Current
    {
        get
        {
            throw new NotSupportedException("Non-generic enumeration is not supported.");
        }
    }

    public bool MoveNext()
    {
        return _entries.MoveNext();
    }

    public void Reset()
    {
        _entries.Reset();
    }

    public void Dispose()
    {
        _entries.Dispose();
    }
}
