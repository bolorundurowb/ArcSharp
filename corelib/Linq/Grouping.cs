using System.Collections;
using System.Collections.Generic;

namespace System.Linq;

internal sealed class Grouping<TKey, TElement> : IGrouping<TKey, TElement>
{
    private readonly TKey _key;
    private readonly List<TElement> _items;

    public Grouping(TKey key)
    {
        _key = key;
        _items = new List<TElement>();
    }

    public TKey Key => _key;

    public void Add(TElement element)
    {
        _items.Add(element);
    }

    public IEnumerator<TElement> GetEnumerator()
    {
        return _items.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

// Groups are kept in the order their keys first appeared, which is the order
// LINQ promises. The dictionary maps a key to the position of its group.
internal sealed class Lookup<TKey, TElement> : ILookup<TKey, TElement>
{
    private readonly Dictionary<TKey, int> _positions;
    private readonly List<Grouping<TKey, TElement>> _groups;

    public Lookup()
    {
        _positions = new Dictionary<TKey, int>();
        _groups = new List<Grouping<TKey, TElement>>();
    }

    public int Count => _groups.Count;

    public IEnumerable<TElement> this[TKey key]
    {
        get
        {
            int position;
            if (_positions.TryGetValue(key, out position))
            {
                return _groups[position];
            }

            return Enumerable.Empty<TElement>();
        }
    }

    public bool Contains(TKey key)
    {
        return _positions.ContainsKey(key);
    }

    public void Add(TKey key, TElement element)
    {
        int position;
        if (_positions.TryGetValue(key, out position))
        {
            _groups[position].Add(element);
            return;
        }

        Grouping<TKey, TElement> group = new Grouping<TKey, TElement>(key);
        group.Add(element);
        _positions.Add(key, _groups.Count);
        _groups.Add(group);
    }

    public Grouping<TKey, TElement> GroupAt(int position)
    {
        return _groups[position];
    }

    public IEnumerator<IGrouping<TKey, TElement>> GetEnumerator()
    {
        return Groups();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private IEnumerator<IGrouping<TKey, TElement>> Groups()
    {
        for (int i = 0; i < _groups.Count; i++)
        {
            yield return _groups[i];
        }
    }
}
