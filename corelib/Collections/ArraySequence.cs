using System.Collections;

namespace System.Collections.Generic;

// An array is not a class with an interface table, so the compiler wraps it in
// this class where a program converts a T[] to IEnumerable<T>. The wrapper keeps
// the array alive and reads it as it is enumerated, so later writes to the
// array are visible, as they are in .NET.
internal sealed class ArraySequence<T> : IEnumerable<T>
{
    private readonly T[] _items;

    public ArraySequence(T[] items)
    {
        _items = items;
    }

    internal int Count => _items.Length;

    internal T this[int index] => _items[index];

    internal T[] Snapshot()
    {
        T[] result = new T[_items.Length];
        ArrayOps.Copy(_items, result, _items.Length);
        return result;
    }

    public IEnumerator<T> GetEnumerator()
    {
        return new ArraySequenceEnumerator<T>(_items);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

internal sealed class ArraySequenceEnumerator<T> : IEnumerator<T>
{
    private readonly T[] _items;
    private int _index;
    private T _current;

    public ArraySequenceEnumerator(T[] items)
    {
        _items = items;
        _current = default(T);
    }

    public T Current => _current;

    object IEnumerator.Current
    {
        get
        {
            throw new NotSupportedException("Non-generic enumeration of an array is not supported.");
        }
    }

    public bool MoveNext()
    {
        if (_index < _items.Length)
        {
            _current = _items[_index];
            _index++;
            return true;
        }

        _current = default(T);
        return false;
    }

    public void Reset()
    {
        _index = 0;
        _current = default(T);
    }

    public void Dispose()
    {
    }
}
