using System.Collections;
using System.Collections.Generic;

namespace System.Linq;

// One ordering level. The keys are computed once for the buffered elements, so
// each key selector runs once per element, and are dropped as soon as the sort
// is done so that a key is released at the same point the sort finishes.
internal abstract class Sorter<T>
{
    public abstract void ComputeKeys(T[] items, int count);

    public abstract int CompareKeys(int left, int right);

    public abstract void ClearKeys();
}

internal sealed class KeySorter<T, TKey> : Sorter<T>
{
    private readonly Func<T, TKey> _selector;
    private readonly IComparer<TKey> _comparer;
    private readonly bool _descending;
    private TKey[] _keys;

    public KeySorter(Func<T, TKey> selector, IComparer<TKey> comparer, bool descending)
    {
        _selector = selector;
        _comparer = comparer;
        _descending = descending;
    }

    public override void ComputeKeys(T[] items, int count)
    {
        TKey[] keys = new TKey[count];
        for (int i = 0; i < count; i++)
        {
            keys[i] = _selector(items[i]);
        }

        _keys = keys;
    }

    public override int CompareKeys(int left, int right)
    {
        TKey first = _keys[left];
        TKey second = _keys[right];
        if (_descending)
        {
            TKey swap = first;
            first = second;
            second = swap;
        }

        if (_comparer == null)
        {
            return ElementComparison.Compare(first, second);
        }

        return _comparer.Compare(first, second);
    }

    public override void ClearKeys()
    {
        _keys = null;
    }
}

// The levels live in an array, not in a chain of parents, so the class has no
// field of its own type and ARC3100 has nothing to report. A merge sort over an
// index map keeps equal elements in their original order, as LINQ requires.
internal sealed class OrderedEnumerable<T> : IOrderedEnumerable<T>
{
    private readonly IEnumerable<T> _source;
    private readonly Sorter<T>[] _sorters;

    public OrderedEnumerable(IEnumerable<T> source, Sorter<T>[] sorters)
    {
        _source = source;
        _sorters = sorters;
    }

    public OrderedEnumerable<T> ThenWith(Sorter<T> sorter)
    {
        Sorter<T>[] sorters = new Sorter<T>[_sorters.Length + 1];
        for (int i = 0; i < _sorters.Length; i++)
        {
            sorters[i] = _sorters[i];
        }

        sorters[_sorters.Length] = sorter;
        return new OrderedEnumerable<T>(_source, sorters);
    }

    public IEnumerator<T> GetEnumerator()
    {
        return Iterate().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private IEnumerable<T> Iterate()
    {
        List<T> buffer = new List<T>();
        foreach (T item in _source)
        {
            buffer.Add(item);
        }

        T[] items = buffer.ToArray();
        int count = items.Length;
        int[] map = new int[count];
        for (int i = 0; i < count; i++)
        {
            map[i] = i;
        }

        for (int level = 0; level < _sorters.Length; level++)
        {
            _sorters[level].ComputeKeys(items, count);
        }

        int[] scratch = new int[count];
        MergeSort(map, scratch, 0, count);
        for (int level = 0; level < _sorters.Length; level++)
        {
            _sorters[level].ClearKeys();
        }

        for (int i = 0; i < count; i++)
        {
            yield return items[map[i]];
        }
    }

    private void MergeSort(int[] map, int[] scratch, int low, int high)
    {
        if (high - low < 2)
        {
            return;
        }

        int middle = low + (high - low) / 2;
        MergeSort(map, scratch, low, middle);
        MergeSort(map, scratch, middle, high);

        int left = low;
        int right = middle;
        int target = low;
        while (left < middle && right < high)
        {
            if (CompareIndices(map[right], map[left]) < 0)
            {
                scratch[target] = map[right];
                right++;
            }
            else
            {
                scratch[target] = map[left];
                left++;
            }

            target++;
        }

        while (left < middle)
        {
            scratch[target] = map[left];
            left++;
            target++;
        }

        while (right < high)
        {
            scratch[target] = map[right];
            right++;
            target++;
        }

        for (int i = low; i < high; i++)
        {
            map[i] = scratch[i];
        }
    }

    private int CompareIndices(int left, int right)
    {
        for (int level = 0; level < _sorters.Length; level++)
        {
            int order = _sorters[level].CompareKeys(left, right);
            if (order != 0)
            {
                return order;
            }
        }

        return 0;
    }
}
