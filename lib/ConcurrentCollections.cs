using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace System.Collections.Concurrent;

// The same lock protects resizing and reads. Enumerate a snapshot so no
// caller can hold the lock across a yield or invalidate another reader.
public class ConcurrentQueue<T> : IReadOnlyCollection<T>
{
    private readonly Lock _gate = new();
    private readonly Queue<T> _queue;
    public ConcurrentQueue() => _queue = new();
    public ConcurrentQueue(IEnumerable<T> collection) => _queue = new(collection);
    public int Count { get { lock (_gate) return _queue.Count; } }
    public bool IsEmpty => Count == 0;
    public void Clear() { lock (_gate) _queue.Clear(); }
    public void Enqueue(T item) { lock (_gate) _queue.Enqueue(item); }
    public bool TryDequeue([MaybeNullWhen(false)] out T result) { lock (_gate) return _queue.TryDequeue(out result); }
    public bool TryPeek([MaybeNullWhen(false)] out T result) { lock (_gate) return _queue.TryPeek(out result); }
    public T[] ToArray() { lock (_gate) return _queue.ToArray(); }
    public void CopyTo(T[] array, int index) { lock (_gate) _queue.CopyTo(array, index); }
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)ToArray()).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public class ConcurrentDictionary<TKey, TValue> : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TKey, TValue> _items;
    public ConcurrentDictionary() => _items = new();
    public ConcurrentDictionary(IEqualityComparer<TKey>? comparer) => _items = new(comparer);
    public ConcurrentDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection,
        IEqualityComparer<TKey>? comparer = null) => _items = new(collection, comparer);
    public int Count { get { lock (_gate) return _items.Count; } }
    public bool IsEmpty => Count == 0;
    public ICollection<TKey> Keys { get { lock (_gate) return new Snapshot<TKey>(_items.Keys); } }
    public ICollection<TValue> Values { get { lock (_gate) return new Snapshot<TValue>(_items.Values); } }

    // Keep the copy private so callers cannot mutate it through a list cast.
    private sealed class Snapshot<T>(ICollection<T> source) : ICollection<T>, IReadOnlyCollection<T>
    {
        private readonly List<T> _copy = new(source);
        public int Count => _copy.Count;
        public bool IsReadOnly => true;
        public bool Contains(T item) => _copy.Contains(item);
        public void CopyTo(T[] array, int index) => _copy.CopyTo(array, index);
        public IEnumerator<T> GetEnumerator() => _copy.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Add(T item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Remove(T item) => throw new NotSupportedException();
    }

    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
    public TValue this[TKey key]
    {
        get { lock (_gate) return _items[key]; }
        set { lock (_gate) _items[key] = value; }
    }
    public bool ContainsKey(TKey key) { lock (_gate) return _items.ContainsKey(key); }
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        lock (_gate) return _items.TryGetValue(key, out value);
    }
    public bool TryAdd(TKey key, TValue value) { lock (_gate) return _items.TryAdd(key, value); }
    public bool TryRemove(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        lock (_gate) return _items.Remove(key, out value);
    }
    public bool TryUpdate(TKey key, TValue newValue, TValue comparisonValue)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue(key, out var old) ||
                !EqualityComparer<TValue>.Default.Equals(old, comparisonValue)) return false;
            _items[key] = newValue;
            return true;
        }
    }
    public TValue GetOrAdd(TKey key, TValue value)
    {
        lock (_gate)
        {
            if (_items.TryGetValue(key, out var current)) return current;
            _items.Add(key, value);
            return value;
        }
    }
    public TValue GetOrAdd(TKey key, Func<TKey, TValue> valueFactory)
    {
        ArgumentNullException.ThrowIfNull(valueFactory);
        return TryGetValue(key, out var value) ? value : GetOrAdd(key, valueFactory(key));
    }
    // No user factory runs under the lock. A competing write requires
    // another read and possibly another factory call, as on .NET.
    public TValue AddOrUpdate(TKey key, TValue addValue, Func<TKey, TValue, TValue> updateValueFactory) =>
        Update(key, addValue, null, updateValueFactory);
    public TValue AddOrUpdate(TKey key, Func<TKey, TValue> addValueFactory, Func<TKey, TValue, TValue> updateValueFactory)
    {
        ArgumentNullException.ThrowIfNull(addValueFactory);
        return Update(key, default!, addValueFactory, updateValueFactory);
    }
    private TValue Update(TKey key, TValue initial, Func<TKey, TValue>? add, Func<TKey, TValue, TValue> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        while (true)
        {
            if (TryGetValue(key, out var old))
            {
                var value = update(key, old);
                if (TryUpdate(key, value, old)) return value;
            }
            else
            {
                var value = add == null ? initial : add(key);
                if (TryAdd(key, value)) return value;
            }
        }
    }
    public void Clear() { lock (_gate) _items.Clear(); }
    public KeyValuePair<TKey, TValue>[] ToArray()
    {
        lock (_gate)
        {
            var array = new KeyValuePair<TKey, TValue>[_items.Count];
            int i = 0;
            foreach (var pair in _items) array[i++] = pair;
            return array;
        }
    }
    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() =>
        ((IEnumerable<KeyValuePair<TKey, TValue>>)ToArray()).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
