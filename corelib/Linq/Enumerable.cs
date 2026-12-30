using System.Collections;
using System.Collections.Generic;

namespace System.Linq;

// LINQ to objects. Each operator checks its arguments when it is called and
// returns an iterator, so the work waits until the result is enumerated, as it
// does in .NET. The comparison and equality of elements go through
// ElementComparison and ElementEquality, which the compiler lowers for the
// closed element type.
public static class Enumerable
{
    private static void Require(object value, string name)
    {
        if (value == null)
        {
            throw new ArgumentNullException("Value cannot be null. (Parameter '" + name + "')");
        }
    }

    private static InvalidOperationException NoElements()
    {
        return new InvalidOperationException("Sequence contains no elements");
    }

    private static InvalidOperationException NoMatch()
    {
        return new InvalidOperationException("Sequence contains no matching element");
    }

    // ---- Sources

    public static IEnumerable<int> Range(int start, int count)
    {
        if (count < 0 || (long)start + (long)count - 1L > 2147483647L)
        {
            throw new ArgumentOutOfRangeException("Specified argument was out of the range of valid values. (Parameter 'count')");
        }

        return RangeIterator(start, count);
    }

    private static IEnumerable<int> RangeIterator(int start, int count)
    {
        for (int i = 0; i < count; i++)
        {
            yield return start + i;
        }
    }

    public static IEnumerable<T> Repeat<T>(T element, int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException("Specified argument was out of the range of valid values. (Parameter 'count')");
        }

        return RepeatIterator(element, count);
    }

    private static IEnumerable<T> RepeatIterator<T>(T element, int count)
    {
        for (int i = 0; i < count; i++)
        {
            yield return element;
        }
    }

    public static IEnumerable<T> Empty<T>()
    {
        return EmptyIterator<T>();
    }

    private static IEnumerable<T> EmptyIterator<T>()
    {
        yield break;
    }

    public static IEnumerable<T> AsEnumerable<T>(this IEnumerable<T> source)
    {
        return source;
    }

    public static IEnumerable<TResult> Cast<TResult>(this IEnumerable source)
    {
        Require(source, "source");
        return CastIterator<TResult>(source);
    }

    private static IEnumerable<TResult> CastIterator<TResult>(IEnumerable source)
    {
        foreach (object item in source)
        {
            if (item is TResult)
            {
                yield return (TResult)item;
            }
            else
            {
                throw new InvalidCastException();
            }
        }
    }

    public static IEnumerable<TResult> OfType<TResult>(this IEnumerable source)
    {
        Require(source, "source");
        return OfTypeIterator<TResult>(source);
    }

    private static IEnumerable<TResult> OfTypeIterator<TResult>(IEnumerable source)
    {
        foreach (object item in source)
        {
            if (item is TResult)
            {
                yield return (TResult)item;
            }
        }
    }

    // ---- Filtering

    public static IEnumerable<T> Where<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        return WhereIterator(source, predicate);
    }

    private static IEnumerable<T> WhereIterator<T>(IEnumerable<T> source, Func<T, bool> predicate)
    {
        foreach (T item in source)
        {
            if (predicate(item))
            {
                yield return item;
            }
        }
    }

    public static IEnumerable<T> Where<T>(this IEnumerable<T> source, Func<T, int, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        return WhereIndexIterator(source, predicate);
    }

    private static IEnumerable<T> WhereIndexIterator<T>(IEnumerable<T> source, Func<T, int, bool> predicate)
    {
        int index = 0;
        foreach (T item in source)
        {
            if (predicate(item, index))
            {
                yield return item;
            }

            index++;
        }
    }

    public static IEnumerable<T> Take<T>(this IEnumerable<T> source, int count)
    {
        Require(source, "source");
        return TakeIterator(source, count);
    }

    private static IEnumerable<T> TakeIterator<T>(IEnumerable<T> source, int count)
    {
        if (count <= 0)
        {
            yield break;
        }

        int taken = 0;
        foreach (T item in source)
        {
            yield return item;
            taken++;
            if (taken >= count)
            {
                yield break;
            }
        }
    }

    public static IEnumerable<T> TakeWhile<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        return TakeWhileIterator(source, predicate);
    }

    private static IEnumerable<T> TakeWhileIterator<T>(IEnumerable<T> source, Func<T, bool> predicate)
    {
        foreach (T item in source)
        {
            if (!predicate(item))
            {
                yield break;
            }

            yield return item;
        }
    }

    public static IEnumerable<T> TakeWhile<T>(this IEnumerable<T> source, Func<T, int, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        return TakeWhileIndexIterator(source, predicate);
    }

    private static IEnumerable<T> TakeWhileIndexIterator<T>(IEnumerable<T> source, Func<T, int, bool> predicate)
    {
        int index = 0;
        foreach (T item in source)
        {
            if (!predicate(item, index))
            {
                yield break;
            }

            yield return item;
            index++;
        }
    }

    public static IEnumerable<T> Skip<T>(this IEnumerable<T> source, int count)
    {
        Require(source, "source");
        return SkipIterator(source, count);
    }

    private static IEnumerable<T> SkipIterator<T>(IEnumerable<T> source, int count)
    {
        int index = 0;
        foreach (T item in source)
        {
            if (index >= count)
            {
                yield return item;
            }
            else
            {
                index++;
            }
        }
    }

    public static IEnumerable<T> SkipWhile<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        return SkipWhileIterator(source, predicate);
    }

    private static IEnumerable<T> SkipWhileIterator<T>(IEnumerable<T> source, Func<T, bool> predicate)
    {
        bool skipping = true;
        foreach (T item in source)
        {
            if (skipping && !predicate(item))
            {
                skipping = false;
            }

            if (!skipping)
            {
                yield return item;
            }
        }
    }

    public static IEnumerable<T> SkipWhile<T>(this IEnumerable<T> source, Func<T, int, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        return SkipWhileIndexIterator(source, predicate);
    }

    private static IEnumerable<T> SkipWhileIndexIterator<T>(IEnumerable<T> source, Func<T, int, bool> predicate)
    {
        bool skipping = true;
        int index = 0;
        foreach (T item in source)
        {
            if (skipping && !predicate(item, index))
            {
                skipping = false;
            }

            if (!skipping)
            {
                yield return item;
            }

            index++;
        }
    }

    public static IEnumerable<T> TakeLast<T>(this IEnumerable<T> source, int count)
    {
        Require(source, "source");
        return TakeLastIterator(source, count);
    }

    private static IEnumerable<T> TakeLastIterator<T>(IEnumerable<T> source, int count)
    {
        if (count <= 0)
        {
            yield break;
        }

        Queue<T> window = new Queue<T>();
        foreach (T item in source)
        {
            if (window.Count == count)
            {
                window.Dequeue();
            }

            window.Enqueue(item);
        }

        foreach (T item in window)
        {
            yield return item;
        }
    }

    public static IEnumerable<T> SkipLast<T>(this IEnumerable<T> source, int count)
    {
        Require(source, "source");
        return SkipLastIterator(source, count);
    }

    private static IEnumerable<T> SkipLastIterator<T>(IEnumerable<T> source, int count)
    {
        if (count <= 0)
        {
            foreach (T item in source)
            {
                yield return item;
            }

            yield break;
        }

        Queue<T> window = new Queue<T>();
        foreach (T item in source)
        {
            if (window.Count == count)
            {
                yield return window.Dequeue();
            }

            window.Enqueue(item);
        }
    }

    public static IEnumerable<T> Distinct<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        return DistinctIterator(source, null);
    }

    public static IEnumerable<T> Distinct<T>(this IEnumerable<T> source, IEqualityComparer<T> comparer)
    {
        Require(source, "source");
        return DistinctIterator(source, comparer);
    }

    private static IEnumerable<T> DistinctIterator<T>(IEnumerable<T> source, IEqualityComparer<T> comparer)
    {
        var seen = new List<T>();
        foreach (T item in source)
        {
            bool found = false;
            for (int i = 0; i < seen.Count; i++)
            {
                bool equal = comparer == null
                    ? ElementEquality.AreEqual(seen[i], item)
                    : comparer.Equals(seen[i], item);
                if (equal)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                seen.Add(item);
                yield return item;
            }
        }
    }

    // ---- Projection

    public static IEnumerable<TResult> Select<T, TResult>(this IEnumerable<T> source, Func<T, TResult> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        return SelectIterator(source, selector);
    }

    private static IEnumerable<TResult> SelectIterator<T, TResult>(IEnumerable<T> source, Func<T, TResult> selector)
    {
        foreach (T item in source)
        {
            yield return selector(item);
        }
    }

    public static IEnumerable<TResult> Select<T, TResult>(this IEnumerable<T> source, Func<T, int, TResult> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        return SelectIndexIterator(source, selector);
    }

    private static IEnumerable<TResult> SelectIndexIterator<T, TResult>(IEnumerable<T> source, Func<T, int, TResult> selector)
    {
        int index = 0;
        foreach (T item in source)
        {
            yield return selector(item, index);
            index++;
        }
    }

    public static IEnumerable<TResult> SelectMany<T, TResult>(this IEnumerable<T> source, Func<T, IEnumerable<TResult>> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        return SelectManyIterator(source, selector);
    }

    private static IEnumerable<TResult> SelectManyIterator<T, TResult>(IEnumerable<T> source, Func<T, IEnumerable<TResult>> selector)
    {
        foreach (T item in source)
        {
            foreach (TResult inner in selector(item))
            {
                yield return inner;
            }
        }
    }

    public static IEnumerable<TResult> SelectMany<T, TResult>(this IEnumerable<T> source, Func<T, int, IEnumerable<TResult>> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        return SelectManyIndexIterator(source, selector);
    }

    private static IEnumerable<TResult> SelectManyIndexIterator<T, TResult>(IEnumerable<T> source, Func<T, int, IEnumerable<TResult>> selector)
    {
        int index = 0;
        foreach (T item in source)
        {
            foreach (TResult inner in selector(item, index))
            {
                yield return inner;
            }

            index++;
        }
    }

    public static IEnumerable<TResult> SelectMany<T, TCollection, TResult>(this IEnumerable<T> source,
        Func<T, IEnumerable<TCollection>> collectionSelector, Func<T, TCollection, TResult> resultSelector)
    {
        Require(source, "source");
        Require(collectionSelector, "collectionSelector");
        Require(resultSelector, "resultSelector");
        return SelectManyResultIterator(source, collectionSelector, resultSelector);
    }

    private static IEnumerable<TResult> SelectManyResultIterator<T, TCollection, TResult>(IEnumerable<T> source,
        Func<T, IEnumerable<TCollection>> collectionSelector, Func<T, TCollection, TResult> resultSelector)
    {
        foreach (T item in source)
        {
            foreach (TCollection inner in collectionSelector(item))
            {
                yield return resultSelector(item, inner);
            }
        }
    }

    public static IEnumerable<TResult> SelectMany<T, TCollection, TResult>(this IEnumerable<T> source,
        Func<T, int, IEnumerable<TCollection>> collectionSelector, Func<T, TCollection, TResult> resultSelector)
    {
        Require(source, "source");
        Require(collectionSelector, "collectionSelector");
        Require(resultSelector, "resultSelector");
        return SelectManyIndexResultIterator(source, collectionSelector, resultSelector);
    }

    private static IEnumerable<TResult> SelectManyIndexResultIterator<T, TCollection, TResult>(IEnumerable<T> source,
        Func<T, int, IEnumerable<TCollection>> collectionSelector, Func<T, TCollection, TResult> resultSelector)
    {
        int index = 0;
        foreach (T item in source)
        {
            foreach (TCollection inner in collectionSelector(item, index))
            {
                yield return resultSelector(item, inner);
            }

            index++;
        }
    }

    public static IEnumerable<TResult> Zip<T, TOther, TResult>(this IEnumerable<T> first, IEnumerable<TOther> second,
        Func<T, TOther, TResult> resultSelector)
    {
        Require(first, "first");
        Require(second, "second");
        Require(resultSelector, "resultSelector");
        return ZipIterator(first, second, resultSelector);
    }

    private static IEnumerable<TResult> ZipIterator<T, TOther, TResult>(IEnumerable<T> first, IEnumerable<TOther> second,
        Func<T, TOther, TResult> resultSelector)
    {
        using (IEnumerator<T> left = first.GetEnumerator())
        {
            using (IEnumerator<TOther> right = second.GetEnumerator())
            {
                while (left.MoveNext() && right.MoveNext())
                {
                    yield return resultSelector(left.Current, right.Current);
                }
            }
        }
    }

    // ---- Combining

    public static IEnumerable<T> Concat<T>(this IEnumerable<T> first, IEnumerable<T> second)
    {
        Require(first, "first");
        Require(second, "second");
        return ConcatIterator(first, second);
    }

    private static IEnumerable<T> ConcatIterator<T>(IEnumerable<T> first, IEnumerable<T> second)
    {
        foreach (T item in first)
        {
            yield return item;
        }

        foreach (T item in second)
        {
            yield return item;
        }
    }

    public static IEnumerable<T> Append<T>(this IEnumerable<T> source, T element)
    {
        Require(source, "source");
        return AppendIterator(source, element);
    }

    private static IEnumerable<T> AppendIterator<T>(IEnumerable<T> source, T element)
    {
        foreach (T item in source)
        {
            yield return item;
        }

        yield return element;
    }

    public static IEnumerable<T> Prepend<T>(this IEnumerable<T> source, T element)
    {
        Require(source, "source");
        return PrependIterator(source, element);
    }

    private static IEnumerable<T> PrependIterator<T>(IEnumerable<T> source, T element)
    {
        yield return element;
        foreach (T item in source)
        {
            yield return item;
        }
    }

    public static IEnumerable<T> Union<T>(this IEnumerable<T> first, IEnumerable<T> second)
    {
        Require(first, "first");
        Require(second, "second");
        return UnionIterator(first, second);
    }

    private static IEnumerable<T> UnionIterator<T>(IEnumerable<T> first, IEnumerable<T> second)
    {
        HashSet<T> seen = new HashSet<T>();
        foreach (T item in first)
        {
            if (seen.Add(item))
            {
                yield return item;
            }
        }

        foreach (T item in second)
        {
            if (seen.Add(item))
            {
                yield return item;
            }
        }
    }

    public static IEnumerable<T> Intersect<T>(this IEnumerable<T> first, IEnumerable<T> second)
    {
        Require(first, "first");
        Require(second, "second");
        return IntersectIterator(first, second);
    }

    private static IEnumerable<T> IntersectIterator<T>(IEnumerable<T> first, IEnumerable<T> second)
    {
        HashSet<T> remaining = new HashSet<T>();
        foreach (T item in second)
        {
            remaining.Add(item);
        }

        foreach (T item in first)
        {
            if (remaining.Remove(item))
            {
                yield return item;
            }
        }
    }

    public static IEnumerable<T> Except<T>(this IEnumerable<T> first, IEnumerable<T> second)
    {
        Require(first, "first");
        Require(second, "second");
        return ExceptIterator(first, second);
    }

    private static IEnumerable<T> ExceptIterator<T>(IEnumerable<T> first, IEnumerable<T> second)
    {
        HashSet<T> excluded = new HashSet<T>();
        foreach (T item in second)
        {
            excluded.Add(item);
        }

        foreach (T item in first)
        {
            if (excluded.Add(item))
            {
                yield return item;
            }
        }
    }

    public static IEnumerable<T> Reverse<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        return ReverseIterator(source);
    }

    private static IEnumerable<T> ReverseIterator<T>(IEnumerable<T> source)
    {
        T[] items = ToArray(source);
        for (int i = items.Length - 1; i >= 0; i--)
        {
            yield return items[i];
        }
    }

    public static IEnumerable<T> DefaultIfEmpty<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        return DefaultIfEmptyIterator(source, default(T));
    }

    public static IEnumerable<T> DefaultIfEmpty<T>(this IEnumerable<T> source, T defaultValue)
    {
        Require(source, "source");
        return DefaultIfEmptyIterator(source, defaultValue);
    }

    private static IEnumerable<T> DefaultIfEmptyIterator<T>(IEnumerable<T> source, T defaultValue)
    {
        bool any = false;
        foreach (T item in source)
        {
            any = true;
            yield return item;
        }

        if (!any)
        {
            yield return defaultValue;
        }
    }

    // ---- Ordering

    public static IOrderedEnumerable<T> OrderBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        return StartOrder(source, keySelector, null, false);
    }

    public static IOrderedEnumerable<T> OrderBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey> comparer)
    {
        return StartOrder(source, keySelector, comparer, false);
    }

    public static IOrderedEnumerable<T> OrderByDescending<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        return StartOrder(source, keySelector, null, true);
    }

    public static IOrderedEnumerable<T> OrderByDescending<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey> comparer)
    {
        return StartOrder(source, keySelector, comparer, true);
    }

    public static IOrderedEnumerable<T> ThenBy<T, TKey>(this IOrderedEnumerable<T> source, Func<T, TKey> keySelector)
    {
        return ContinueOrder(source, keySelector, null, false);
    }

    public static IOrderedEnumerable<T> ThenBy<T, TKey>(this IOrderedEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey> comparer)
    {
        return ContinueOrder(source, keySelector, comparer, false);
    }

    public static IOrderedEnumerable<T> ThenByDescending<T, TKey>(this IOrderedEnumerable<T> source, Func<T, TKey> keySelector)
    {
        return ContinueOrder(source, keySelector, null, true);
    }

    public static IOrderedEnumerable<T> ThenByDescending<T, TKey>(this IOrderedEnumerable<T> source, Func<T, TKey> keySelector, IComparer<TKey> comparer)
    {
        return ContinueOrder(source, keySelector, comparer, true);
    }

    private static IOrderedEnumerable<T> StartOrder<T, TKey>(IEnumerable<T> source, Func<T, TKey> keySelector,
        IComparer<TKey> comparer, bool descending)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        Sorter<T>[] sorters = new Sorter<T>[1];
        sorters[0] = new KeySorter<T, TKey>(keySelector, comparer, descending);
        return new OrderedEnumerable<T>(source, sorters);
    }

    private static IOrderedEnumerable<T> ContinueOrder<T, TKey>(IOrderedEnumerable<T> source, Func<T, TKey> keySelector,
        IComparer<TKey> comparer, bool descending)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        OrderedEnumerable<T> ordered = source as OrderedEnumerable<T>;
        if (ordered == null)
        {
            throw new NotSupportedException("ThenBy needs a sequence returned by OrderBy or ThenBy.");
        }

        return ordered.ThenWith(new KeySorter<T, TKey>(keySelector, comparer, descending));
    }

    // ---- Grouping and joining

    public static IEnumerable<IGrouping<TKey, T>> GroupBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        return GroupByIterator(source, keySelector);
    }

    private static IEnumerable<IGrouping<TKey, T>> GroupByIterator<T, TKey>(IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        Lookup<TKey, T> lookup = new Lookup<TKey, T>();
        foreach (T item in source)
        {
            lookup.Add(keySelector(item), item);
        }

        for (int i = 0; i < lookup.Count; i++)
        {
            yield return lookup.GroupAt(i);
        }
    }

    public static IEnumerable<IGrouping<TKey, TElement>> GroupBy<T, TKey, TElement>(this IEnumerable<T> source,
        Func<T, TKey> keySelector, Func<T, TElement> elementSelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        Require(elementSelector, "elementSelector");
        return GroupByElementIterator(source, keySelector, elementSelector);
    }

    private static IEnumerable<IGrouping<TKey, TElement>> GroupByElementIterator<T, TKey, TElement>(IEnumerable<T> source,
        Func<T, TKey> keySelector, Func<T, TElement> elementSelector)
    {
        Lookup<TKey, TElement> lookup = new Lookup<TKey, TElement>();
        foreach (T item in source)
        {
            lookup.Add(keySelector(item), elementSelector(item));
        }

        for (int i = 0; i < lookup.Count; i++)
        {
            yield return lookup.GroupAt(i);
        }
    }

    public static IEnumerable<TResult> GroupBy<T, TKey, TResult>(this IEnumerable<T> source,
        Func<T, TKey> keySelector, Func<TKey, IEnumerable<T>, TResult> resultSelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        Require(resultSelector, "resultSelector");
        return GroupByResultIterator(source, keySelector, resultSelector);
    }

    private static IEnumerable<TResult> GroupByResultIterator<T, TKey, TResult>(IEnumerable<T> source,
        Func<T, TKey> keySelector, Func<TKey, IEnumerable<T>, TResult> resultSelector)
    {
        Lookup<TKey, T> lookup = new Lookup<TKey, T>();
        foreach (T item in source)
        {
            lookup.Add(keySelector(item), item);
        }

        for (int i = 0; i < lookup.Count; i++)
        {
            Grouping<TKey, T> group = lookup.GroupAt(i);
            yield return resultSelector(group.Key, group);
        }
    }

    public static IEnumerable<TResult> GroupBy<T, TKey, TElement, TResult>(this IEnumerable<T> source,
        Func<T, TKey> keySelector, Func<T, TElement> elementSelector, Func<TKey, IEnumerable<TElement>, TResult> resultSelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        Require(elementSelector, "elementSelector");
        Require(resultSelector, "resultSelector");
        return GroupByElementResultIterator(source, keySelector, elementSelector, resultSelector);
    }

    private static IEnumerable<TResult> GroupByElementResultIterator<T, TKey, TElement, TResult>(IEnumerable<T> source,
        Func<T, TKey> keySelector, Func<T, TElement> elementSelector, Func<TKey, IEnumerable<TElement>, TResult> resultSelector)
    {
        Lookup<TKey, TElement> lookup = new Lookup<TKey, TElement>();
        foreach (T item in source)
        {
            lookup.Add(keySelector(item), elementSelector(item));
        }

        for (int i = 0; i < lookup.Count; i++)
        {
            Grouping<TKey, TElement> group = lookup.GroupAt(i);
            yield return resultSelector(group.Key, group);
        }
    }

    public static ILookup<TKey, T> ToLookup<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        Lookup<TKey, T> lookup = new Lookup<TKey, T>();
        foreach (T item in source)
        {
            lookup.Add(keySelector(item), item);
        }

        return lookup;
    }

    public static ILookup<TKey, TElement> ToLookup<T, TKey, TElement>(this IEnumerable<T> source,
        Func<T, TKey> keySelector, Func<T, TElement> elementSelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        Require(elementSelector, "elementSelector");
        Lookup<TKey, TElement> lookup = new Lookup<TKey, TElement>();
        foreach (T item in source)
        {
            lookup.Add(keySelector(item), elementSelector(item));
        }

        return lookup;
    }

    public static IEnumerable<TResult> Join<TOuter, TInner, TKey, TResult>(this IEnumerable<TOuter> outer,
        IEnumerable<TInner> inner, Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector,
        Func<TOuter, TInner, TResult> resultSelector)
    {
        Require(outer, "outer");
        Require(inner, "inner");
        Require(outerKeySelector, "outerKeySelector");
        Require(innerKeySelector, "innerKeySelector");
        Require(resultSelector, "resultSelector");
        return JoinIterator(outer, inner, outerKeySelector, innerKeySelector, resultSelector);
    }

    private static IEnumerable<TResult> JoinIterator<TOuter, TInner, TKey, TResult>(IEnumerable<TOuter> outer,
        IEnumerable<TInner> inner, Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector,
        Func<TOuter, TInner, TResult> resultSelector)
    {
        Lookup<TKey, TInner> lookup = new Lookup<TKey, TInner>();
        foreach (TInner item in inner)
        {
            lookup.Add(innerKeySelector(item), item);
        }

        foreach (TOuter item in outer)
        {
            foreach (TInner match in lookup[outerKeySelector(item)])
            {
                yield return resultSelector(item, match);
            }
        }
    }

    public static IEnumerable<TResult> GroupJoin<TOuter, TInner, TKey, TResult>(this IEnumerable<TOuter> outer,
        IEnumerable<TInner> inner, Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector,
        Func<TOuter, IEnumerable<TInner>, TResult> resultSelector)
    {
        Require(outer, "outer");
        Require(inner, "inner");
        Require(outerKeySelector, "outerKeySelector");
        Require(innerKeySelector, "innerKeySelector");
        Require(resultSelector, "resultSelector");
        return GroupJoinIterator(outer, inner, outerKeySelector, innerKeySelector, resultSelector);
    }

    private static IEnumerable<TResult> GroupJoinIterator<TOuter, TInner, TKey, TResult>(IEnumerable<TOuter> outer,
        IEnumerable<TInner> inner, Func<TOuter, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector,
        Func<TOuter, IEnumerable<TInner>, TResult> resultSelector)
    {
        Lookup<TKey, TInner> lookup = new Lookup<TKey, TInner>();
        foreach (TInner item in inner)
        {
            lookup.Add(innerKeySelector(item), item);
        }

        foreach (TOuter item in outer)
        {
            yield return resultSelector(item, lookup[outerKeySelector(item)]);
        }
    }

    private static bool TryGetCount<T>(IEnumerable<T> source, out int count)
    {
        if (source is ICollection<T> collection)
        {
            count = collection.Count;
            return true;
        }

        if (source is IReadOnlyCollection<T> readOnly)
        {
            count = readOnly.Count;
            return true;
        }

        if (source is ArraySequence<T> array)
        {
            count = array.Count;
            return true;
        }

        count = 0;
        return false;
    }

    private static bool TryReadIndexed<T>(IEnumerable<T> source, int index, bool last, out bool found, out T value)
    {
        if (source is IList<T> list)
        {
            int count = list.Count;
            int position = last ? count - 1 : index;
            found = position >= 0 && position < count;
            value = found ? list[position] : default(T);
            return true;
        }

        if (source is IReadOnlyList<T> readOnly)
        {
            int count = readOnly.Count;
            int position = last ? count - 1 : index;
            found = position >= 0 && position < count;
            value = found ? readOnly[position] : default(T);
            return true;
        }

        if (source is ArraySequence<T> array)
        {
            int count = array.Count;
            int position = last ? count - 1 : index;
            found = position >= 0 && position < count;
            value = found ? array[position] : default(T);
            return true;
        }

        found = false;
        value = default(T);
        return false;
    }

    // ---- Quantifiers and counting

    public static bool Any<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryGetCount(source, out int count))
        {
            return count != 0;
        }

        foreach (T item in source)
        {
            return true;
        }

        return false;
    }

    public static bool Any<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        foreach (T item in source)
        {
            if (predicate(item))
            {
                return true;
            }
        }

        return false;
    }

    public static bool All<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        foreach (T item in source)
        {
            if (!predicate(item))
            {
                return false;
            }
        }

        return true;
    }

    public static bool Contains<T>(this IEnumerable<T> source, T value)
    {
        if (source is ICollection<T> collection)
        {
            return collection.Contains(value);
        }

        return Contains(source, value, null);
    }

    public static bool Contains<T>(this IEnumerable<T> source, T value, IEqualityComparer<T> comparer)
    {
        Require(source, "source");
        foreach (T item in source)
        {
            bool equal = comparer == null ? ElementEquality.AreEqual(item, value) : comparer.Equals(item, value);
            if (equal)
            {
                return true;
            }
        }

        return false;
    }

    public static bool SequenceEqual<T>(this IEnumerable<T> first, IEnumerable<T> second) => SequenceEqual(first, second, null);

    public static bool SequenceEqual<T>(this IEnumerable<T> first, IEnumerable<T> second, IEqualityComparer<T> comparer)
    {
        Require(first, "first");
        Require(second, "second");
        using (IEnumerator<T> left = first.GetEnumerator())
        {
            using (IEnumerator<T> right = second.GetEnumerator())
            {
                while (true)
                {
                    bool hasLeft = left.MoveNext();
                    bool hasRight = right.MoveNext();
                    if (hasLeft != hasRight)
                    {
                        return false;
                    }

                    if (!hasLeft)
                    {
                        return true;
                    }

                    bool equal = comparer == null
                        ? ElementEquality.AreEqual(left.Current, right.Current)
                        : comparer.Equals(left.Current, right.Current);
                    if (!equal)
                    {
                        return false;
                    }
                }
            }
        }
    }

    public static int Count<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryGetCount(source, out int knownCount))
        {
            return knownCount;
        }

        int count = 0;
        foreach (T item in source)
        {
            count = checked(count + 1);
        }

        return count;
    }

    public static int Count<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        int count = 0;
        foreach (T item in source)
        {
            if (predicate(item))
            {
                count = checked(count + 1);
            }
        }

        return count;
    }

    public static long LongCount<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryGetCount(source, out int knownCount))
        {
            return knownCount;
        }

        long count = 0;
        foreach (T item in source)
        {
            count = checked(count + 1L);
        }

        return count;
    }

    public static long LongCount<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        long count = 0;
        foreach (T item in source)
        {
            if (predicate(item))
            {
                count = checked(count + 1L);
            }
        }

        return count;
    }

    // ---- Single elements

    public static T First<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryReadIndexed(source, 0, false, out bool found, out T value))
        {
            if (found)
            {
                return value;
            }

            throw NoElements();
        }

        foreach (T item in source)
        {
            return item;
        }

        throw NoElements();
    }

    public static T First<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        foreach (T item in source)
        {
            if (predicate(item))
            {
                return item;
            }
        }

        throw NoMatch();
    }

    public static T FirstOrDefault<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryReadIndexed(source, 0, false, out bool found, out T value))
        {
            return value;
        }

        foreach (T item in source)
        {
            return item;
        }

        return default(T);
    }

    public static T FirstOrDefault<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        foreach (T item in source)
        {
            if (predicate(item))
            {
                return item;
            }
        }

        return default(T);
    }

    public static T Last<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryReadIndexed(source, 0, true, out bool indexedFound, out T value))
        {
            if (indexedFound)
            {
                return value;
            }

            throw NoElements();
        }

        bool found = false;
        T last = default(T);
        foreach (T item in source)
        {
            last = item;
            found = true;
        }

        if (!found)
        {
            throw NoElements();
        }

        return last;
    }

    public static T Last<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        bool found = false;
        T last = default(T);
        foreach (T item in source)
        {
            if (predicate(item))
            {
                last = item;
                found = true;
            }
        }

        if (!found)
        {
            throw NoMatch();
        }

        return last;
    }

    public static T LastOrDefault<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryReadIndexed(source, 0, true, out bool found, out T value))
        {
            return value;
        }

        T last = default(T);
        foreach (T item in source)
        {
            last = item;
        }

        return last;
    }

    public static T LastOrDefault<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        T last = default(T);
        foreach (T item in source)
        {
            if (predicate(item))
            {
                last = item;
            }
        }

        return last;
    }

    public static T Single<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        bool found = false;
        T single = default(T);
        foreach (T item in source)
        {
            if (found)
            {
                throw new InvalidOperationException("Sequence contains more than one element");
            }

            single = item;
            found = true;
        }

        if (!found)
        {
            throw NoElements();
        }

        return single;
    }

    public static T Single<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        bool found = false;
        T single = default(T);
        foreach (T item in source)
        {
            if (!predicate(item))
            {
                continue;
            }

            if (found)
            {
                throw new InvalidOperationException("Sequence contains more than one matching element");
            }

            single = item;
            found = true;
        }

        if (!found)
        {
            throw NoMatch();
        }

        return single;
    }

    public static T SingleOrDefault<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        bool found = false;
        T single = default(T);
        foreach (T item in source)
        {
            if (found)
            {
                throw new InvalidOperationException("Sequence contains more than one element");
            }

            single = item;
            found = true;
        }

        return single;
    }

    public static T SingleOrDefault<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        Require(source, "source");
        Require(predicate, "predicate");
        bool found = false;
        T single = default(T);
        foreach (T item in source)
        {
            if (!predicate(item))
            {
                continue;
            }

            if (found)
            {
                throw new InvalidOperationException("Sequence contains more than one matching element");
            }

            single = item;
            found = true;
        }

        return single;
    }

    public static T ElementAt<T>(this IEnumerable<T> source, int index)
    {
        Require(source, "source");
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException("Specified argument was out of the range of valid values. (Parameter 'index')");
        }

        if (TryReadIndexed(source, index, false, out bool found, out T value))
        {
            if (found)
            {
                return value;
            }

            throw new ArgumentOutOfRangeException("Specified argument was out of the range of valid values. (Parameter 'index')");
        }

        int position = 0;
        foreach (T item in source)
        {
            if (position == index)
            {
                return item;
            }

            position++;
        }

        throw new ArgumentOutOfRangeException("Specified argument was out of the range of valid values. (Parameter 'index')");
    }

    public static T ElementAtOrDefault<T>(this IEnumerable<T> source, int index)
    {
        Require(source, "source");
        if (index < 0)
        {
            return default(T);
        }

        if (TryReadIndexed(source, index, false, out bool found, out T value))
        {
            return value;
        }

        int position = 0;
        foreach (T item in source)
        {
            if (position == index)
            {
                return item;
            }

            position++;
        }

        return default(T);
    }

    // ---- Aggregation

    public static T Aggregate<T>(this IEnumerable<T> source, Func<T, T, T> func)
    {
        Require(source, "source");
        Require(func, "func");
        bool first = true;
        T accumulator = default(T);
        foreach (T item in source)
        {
            if (first)
            {
                accumulator = item;
                first = false;
            }
            else
            {
                accumulator = func(accumulator, item);
            }
        }

        if (first)
        {
            throw NoElements();
        }

        return accumulator;
    }

    public static TAccumulate Aggregate<T, TAccumulate>(this IEnumerable<T> source, TAccumulate seed, Func<TAccumulate, T, TAccumulate> func)
    {
        Require(source, "source");
        Require(func, "func");
        TAccumulate accumulator = seed;
        foreach (T item in source)
        {
            accumulator = func(accumulator, item);
        }

        return accumulator;
    }

    public static TResult Aggregate<T, TAccumulate, TResult>(this IEnumerable<T> source, TAccumulate seed,
        Func<TAccumulate, T, TAccumulate> func, Func<TAccumulate, TResult> resultSelector)
    {
        Require(source, "source");
        Require(func, "func");
        Require(resultSelector, "resultSelector");
        TAccumulate accumulator = seed;
        foreach (T item in source)
        {
            accumulator = func(accumulator, item);
        }

        return resultSelector(accumulator);
    }

    public static T Min<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        bool first = true;
        T best = default(T);
        foreach (T item in source)
        {
            if (first || ElementComparison.Compare(item, best) < 0)
            {
                best = item;
                first = false;
            }
        }

        if (first)
        {
            throw NoElements();
        }

        return best;
    }

    public static TResult Min<T, TResult>(this IEnumerable<T> source, Func<T, TResult> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        bool first = true;
        TResult best = default(TResult);
        foreach (T item in source)
        {
            TResult value = selector(item);
            if (first || ElementComparison.Compare(value, best) < 0)
            {
                best = value;
                first = false;
            }
        }

        if (first)
        {
            throw NoElements();
        }

        return best;
    }

    public static T Max<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        bool first = true;
        T best = default(T);
        foreach (T item in source)
        {
            if (first || ElementComparison.Compare(item, best) > 0)
            {
                best = item;
                first = false;
            }
        }

        if (first)
        {
            throw NoElements();
        }

        return best;
    }

    public static TResult Max<T, TResult>(this IEnumerable<T> source, Func<T, TResult> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        bool first = true;
        TResult best = default(TResult);
        foreach (T item in source)
        {
            TResult value = selector(item);
            if (first || ElementComparison.Compare(value, best) > 0)
            {
                best = value;
                first = false;
            }
        }

        if (first)
        {
            throw NoElements();
        }

        return best;
    }

    public static T MinBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        bool first = true;
        T best = default(T);
        TKey bestKey = default(TKey);
        foreach (T item in source)
        {
            TKey key = keySelector(item);
            if (first || ElementComparison.Compare(key, bestKey) < 0)
            {
                best = item;
                bestKey = key;
                first = false;
            }
        }

        if (first)
        {
            throw NoElements();
        }

        return best;
    }

    public static T MaxBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        bool first = true;
        T best = default(T);
        TKey bestKey = default(TKey);
        foreach (T item in source)
        {
            TKey key = keySelector(item);
            if (first || ElementComparison.Compare(key, bestKey) > 0)
            {
                best = item;
                bestKey = key;
                first = false;
            }
        }

        if (first)
        {
            throw NoElements();
        }

        return best;
    }

    // Sum and Average are written out for each numeric type, because C# has no
    // arithmetic on an open type parameter. Integer sums are checked, so an
    // overflow throws OverflowException, as it does in .NET.

    public static int Sum(this IEnumerable<int> source)
    {
        Require(source, "source");
        int sum = 0;
        foreach (int item in source)
        {
            sum = checked(sum + item);
        }

        return sum;
    }

    public static int Sum<T>(this IEnumerable<T> source, Func<T, int> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        int sum = 0;
        foreach (T item in source)
        {
            sum = checked(sum + selector(item));
        }

        return sum;
    }

    public static long Sum(this IEnumerable<long> source)
    {
        Require(source, "source");
        long sum = 0;
        foreach (long item in source)
        {
            sum = checked(sum + item);
        }

        return sum;
    }

    public static long Sum<T>(this IEnumerable<T> source, Func<T, long> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        long sum = 0;
        foreach (T item in source)
        {
            sum = checked(sum + selector(item));
        }

        return sum;
    }

    public static float Sum(this IEnumerable<float> source)
    {
        Require(source, "source");
        float sum = 0;
        foreach (float item in source)
        {
            sum += item;
        }

        return sum;
    }

    public static float Sum<T>(this IEnumerable<T> source, Func<T, float> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        float sum = 0;
        foreach (T item in source)
        {
            sum += selector(item);
        }

        return sum;
    }

    public static double Sum(this IEnumerable<double> source)
    {
        Require(source, "source");
        double sum = 0;
        foreach (double item in source)
        {
            sum += item;
        }

        return sum;
    }

    public static double Sum<T>(this IEnumerable<T> source, Func<T, double> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        double sum = 0;
        foreach (T item in source)
        {
            sum += selector(item);
        }

        return sum;
    }

    public static decimal Sum(this IEnumerable<decimal> source)
    {
        Require(source, "source");
        decimal sum = 0m;
        foreach (decimal item in source)
        {
            sum += item;
        }

        return sum;
    }

    public static decimal Sum<T>(this IEnumerable<T> source, Func<T, decimal> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        decimal sum = 0m;
        foreach (T item in source)
        {
            sum += selector(item);
        }

        return sum;
    }

    public static double Average(this IEnumerable<int> source)
    {
        Require(source, "source");
        long sum = 0;
        long count = 0;
        foreach (int item in source)
        {
            sum += item;
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return (double)sum / (double)count;
    }

    public static double Average<T>(this IEnumerable<T> source, Func<T, int> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        long sum = 0;
        long count = 0;
        foreach (T item in source)
        {
            sum += selector(item);
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return (double)sum / (double)count;
    }

    public static double Average(this IEnumerable<long> source)
    {
        Require(source, "source");
        long sum = 0;
        long count = 0;
        foreach (long item in source)
        {
            sum = checked(sum + item);
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return (double)sum / (double)count;
    }

    public static double Average<T>(this IEnumerable<T> source, Func<T, long> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        long sum = 0;
        long count = 0;
        foreach (T item in source)
        {
            sum = checked(sum + selector(item));
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return (double)sum / (double)count;
    }

    public static float Average(this IEnumerable<float> source)
    {
        Require(source, "source");
        double sum = 0;
        long count = 0;
        foreach (float item in source)
        {
            sum += item;
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return (float)(sum / (double)count);
    }

    public static float Average<T>(this IEnumerable<T> source, Func<T, float> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        double sum = 0;
        long count = 0;
        foreach (T item in source)
        {
            sum += selector(item);
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return (float)(sum / (double)count);
    }

    public static double Average(this IEnumerable<double> source)
    {
        Require(source, "source");
        double sum = 0;
        long count = 0;
        foreach (double item in source)
        {
            sum += item;
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return sum / (double)count;
    }

    public static double Average<T>(this IEnumerable<T> source, Func<T, double> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        double sum = 0;
        long count = 0;
        foreach (T item in source)
        {
            sum += selector(item);
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return sum / (double)count;
    }

    public static decimal Average(this IEnumerable<decimal> source)
    {
        Require(source, "source");
        decimal sum = 0m;
        long count = 0;
        foreach (decimal item in source)
        {
            sum += item;
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return sum / (decimal)count;
    }

    public static decimal Average<T>(this IEnumerable<T> source, Func<T, decimal> selector)
    {
        Require(source, "source");
        Require(selector, "selector");
        decimal sum = 0m;
        long count = 0;
        foreach (T item in source)
        {
            sum += selector(item);
            count++;
        }

        if (count == 0)
        {
            throw NoElements();
        }

        return sum / (decimal)count;
    }

    private static bool TryMaterialise<T>(IEnumerable<T> source, out T[] result)
    {
        if (source is ArraySequence<T> array)
        {
            result = array.Snapshot();
            return true;
        }

        if (source is ICollection<T> collection)
        {
            T[] items = new T[collection.Count];
            if (items.Length != 0)
            {
                collection.CopyTo(items, 0);
            }

            result = items;
            return true;
        }

        if (source is IReadOnlyList<T> readOnly)
        {
            T[] items = new T[readOnly.Count];
            for (int i = 0; i < items.Length; i++)
            {
                items[i] = readOnly[i];
            }

            result = items;
            return true;
        }

        result = null;
        return false;
    }

    // ---- Conversion to collections

    public static List<T> ToList<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryMaterialise(source, out T[] items))
        {
            return List<T>.FromArray(items);
        }

        List<T> list = new List<T>();
        foreach (T item in source)
        {
            list.Add(item);
        }

        return list;
    }

    public static T[] ToArray<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        if (TryMaterialise(source, out T[] items))
        {
            return items;
        }

        List<T> list = new List<T>();
        foreach (T item in source)
        {
            list.Add(item);
        }

        return list.ToArray();
    }

    public static HashSet<T> ToHashSet<T>(this IEnumerable<T> source)
    {
        Require(source, "source");
        HashSet<T> set = new HashSet<T>();
        foreach (T item in source)
        {
            set.Add(item);
        }

        return set;
    }

    public static Dictionary<TKey, T> ToDictionary<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        Dictionary<TKey, T> result = new Dictionary<TKey, T>();
        foreach (T item in source)
        {
            result.Add(keySelector(item), item);
        }

        return result;
    }

    public static Dictionary<TKey, TElement> ToDictionary<T, TKey, TElement>(this IEnumerable<T> source,
        Func<T, TKey> keySelector, Func<T, TElement> elementSelector)
    {
        Require(source, "source");
        Require(keySelector, "keySelector");
        Require(elementSelector, "elementSelector");
        Dictionary<TKey, TElement> result = new Dictionary<TKey, TElement>();
        foreach (T item in source)
        {
            result.Add(keySelector(item), elementSelector(item));
        }

        return result;
    }
}
