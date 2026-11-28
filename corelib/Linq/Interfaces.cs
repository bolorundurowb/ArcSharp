using System.Collections.Generic;

namespace System.Linq;

// Returned by OrderBy and ThenBy. ThenBy needs the concrete class that the
// library built, so a program cannot supply its own implementation.
public interface IOrderedEnumerable<TElement> : IEnumerable<TElement>
{
}

public interface IGrouping<TKey, TElement> : IEnumerable<TElement>
{
    TKey Key { get; }
}

public interface ILookup<TKey, TElement> : IEnumerable<IGrouping<TKey, TElement>>
{
    int Count { get; }

    IEnumerable<TElement> this[TKey key] { get; }

    bool Contains(TKey key);
}
