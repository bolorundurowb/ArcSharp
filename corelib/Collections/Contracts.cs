using System.Collections;
using System.Collections.Generic;

namespace System.Collections.Generic
{
    public interface ICollection<T> : IEnumerable<T>
    {
        int Count { get; }

        bool IsReadOnly { get; }

        void Add(T item);

        void Clear();

        bool Contains(T item);

        void CopyTo(T[] array, int arrayIndex);

        bool Remove(T item);
    }

    public interface IList<T> : ICollection<T>
    {
        T this[int index] { get; set; }

        int IndexOf(T item);

        void Insert(int index, T item);

        void RemoveAt(int index);
    }

    public interface IReadOnlyCollection<T> : IEnumerable<T>
    {
        int Count { get; }
    }

    public interface IReadOnlyList<T> : IReadOnlyCollection<T>
    {
        T this[int index] { get; }
    }

    public interface IDictionary<TKey, TValue> : ICollection<KeyValuePair<TKey, TValue>>
    {
        TValue this[TKey key] { get; set; }

        ICollection<TKey> Keys { get; }

        ICollection<TValue> Values { get; }

        bool ContainsKey(TKey key);

        void Add(TKey key, TValue value);

        bool Remove(TKey key);

        bool TryGetValue(TKey key, out TValue value);
    }

    public interface IReadOnlyDictionary<TKey, TValue> : IReadOnlyCollection<KeyValuePair<TKey, TValue>>
    {
        TValue this[TKey key] { get; }

        IEnumerable<TKey> Keys { get; }

        IEnumerable<TValue> Values { get; }

        bool ContainsKey(TKey key);

        bool TryGetValue(TKey key, out TValue value);
    }

    public interface IEqualityComparer<T>
    {
        bool Equals(T left, T right);

        int GetHashCode(T value);
    }
}

namespace System.Collections.Generic
{
    public abstract class EqualityComparer<T> : IEqualityComparer<T>
    {
        public static EqualityComparer<T> Default => new DefaultEqualityComparer<T>();

        public abstract bool Equals(T left, T right);

        public abstract int GetHashCode(T value);
    }

    internal sealed class DefaultEqualityComparer<T> : EqualityComparer<T>
    {
        public override bool Equals(T left, T right) => ElementEquality.AreEqual(left, right);

        public override int GetHashCode(T value) => ElementEquality.GetHash(value);
    }

    public abstract class Comparer<T> : IComparer<T>
    {
        public static Comparer<T> Default => new DefaultComparer<T>();

        public abstract int Compare(T left, T right);
    }

    internal sealed class DefaultComparer<T> : Comparer<T>
    {
        public override int Compare(T left, T right) => ElementComparison.Compare(left, right);
    }
}
