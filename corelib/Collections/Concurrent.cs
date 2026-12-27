using System.Collections.Generic;
using System.Threading;

namespace System.Collections.Concurrent
{
    public class ConcurrentQueue<T>
    {
        private readonly object _gate = new object();
        private readonly Queue<T> _items = new Queue<T>();

        public int Count
        {
            get
            {
                Monitor.Enter(_gate);
                int count = _items.Count;
                Monitor.Exit(_gate);
                return count;
            }
        }

        public bool IsEmpty => Count == 0;

        public void Enqueue(T item)
        {
            Monitor.Enter(_gate);
            _items.Enqueue(item);
            Monitor.Exit(_gate);
        }

        public bool TryDequeue(out T result)
        {
            Monitor.Enter(_gate);
            if (_items.Count == 0)
            {
                result = default(T);
                Monitor.Exit(_gate);
                return false;
            }

            result = _items.Dequeue();
            Monitor.Exit(_gate);
            return true;
        }

        public bool TryPeek(out T result)
        {
            Monitor.Enter(_gate);
            if (_items.Count == 0)
            {
                result = default(T);
                Monitor.Exit(_gate);
                return false;
            }

            result = _items.Peek();
            Monitor.Exit(_gate);
            return true;
        }
    }

    public class ConcurrentStack<T>
    {
        private readonly object _gate = new object();
        private readonly Stack<T> _items = new Stack<T>();

        public int Count
        {
            get
            {
                Monitor.Enter(_gate);
                int count = _items.Count;
                Monitor.Exit(_gate);
                return count;
            }
        }

        public bool IsEmpty => Count == 0;

        public void Push(T item)
        {
            Monitor.Enter(_gate);
            _items.Push(item);
            Monitor.Exit(_gate);
        }

        public bool TryPop(out T result)
        {
            Monitor.Enter(_gate);
            if (_items.Count == 0)
            {
                result = default(T);
                Monitor.Exit(_gate);
                return false;
            }

            result = _items.Pop();
            Monitor.Exit(_gate);
            return true;
        }

        public bool TryPeek(out T result)
        {
            Monitor.Enter(_gate);
            if (_items.Count == 0)
            {
                result = default(T);
                Monitor.Exit(_gate);
                return false;
            }

            result = _items.Peek();
            Monitor.Exit(_gate);
            return true;
        }
    }

    public class ConcurrentDictionary<TKey, TValue>
    {
        private readonly object _gate = new object();
        private readonly Dictionary<TKey, TValue> _items = new Dictionary<TKey, TValue>();

        public int Count
        {
            get
            {
                Monitor.Enter(_gate);
                int count = _items.Count;
                Monitor.Exit(_gate);
                return count;
            }
        }

        public bool TryAdd(TKey key, TValue value)
        {
            Monitor.Enter(_gate);
            bool added = _items.TryAdd(key, value);
            Monitor.Exit(_gate);
            return added;
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            Monitor.Enter(_gate);
            bool found = _items.TryGetValue(key, out value);
            Monitor.Exit(_gate);
            return found;
        }

        public bool TryRemove(TKey key, out TValue value)
        {
            Monitor.Enter(_gate);
            if (!_items.TryGetValue(key, out value))
            {
                Monitor.Exit(_gate);
                return false;
            }

            _items.Remove(key);
            Monitor.Exit(_gate);
            return true;
        }

        public TValue GetOrAdd(TKey key, Func<TKey, TValue> valueFactory)
        {
            if (valueFactory == null)
            {
                throw new ArgumentNullException("valueFactory");
            }

            Monitor.Enter(_gate);
            if (_items.TryGetValue(key, out TValue existing))
            {
                Monitor.Exit(_gate);
                return existing;
            }

            Monitor.Exit(_gate);
            TValue created = valueFactory(key);
            Monitor.Enter(_gate);
            if (_items.TryGetValue(key, out existing))
            {
                Monitor.Exit(_gate);
                return existing;
            }

            _items.TryAdd(key, created);
            Monitor.Exit(_gate);
            return created;
        }

        public TValue this[TKey key]
        {
            get
            {
                if (!TryGetValue(key, out TValue value))
                {
                    throw new KeyNotFoundException();
                }

                return value;
            }
            set
            {
                Monitor.Enter(_gate);
                _items[key] = value;
                Monitor.Exit(_gate);
            }
        }
    }
}
