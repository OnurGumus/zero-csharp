using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace System.Collections.Concurrent;

#if !ZERO_DOTNET
public interface IProducerConsumerCollection<T> : IEnumerable<T>, ICollection
{
    bool TryAdd(T item);
    bool TryTake([MaybeNullWhen(false)] out T item);
    void CopyTo(T[] array, int index);
    T[] ToArray();
}
#endif

internal static class ConcurrentCopy
{
    // Use the typed path for the usual case. For boxing, take one snapshot
    // so a concurrent write cannot change the count between check and copy.
    internal static void CopyTo<T>(IProducerConsumerCollection<T> source, Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (array is T[] typed)
        {
            source.CopyTo(typed, index);
            return;
        }
        T[] snapshot = source.ToArray();
        if (array is object[] objects && array.GetType() == typeof(object[]))
        {
            if (index > array.Length - snapshot.Length) throw new ArgumentException();
            for (int i = 0; i < snapshot.Length; i++) objects[index + i] = snapshot[i]!;
            return;
        }
        ((ICollection)snapshot).CopyTo(array, index);
    }
}

// The same lock protects resizing and reads. Enumerate a snapshot so no
// caller can hold the lock across a yield or invalidate another reader.
public class ConcurrentQueue<T> : IProducerConsumerCollection<T>, IReadOnlyCollection<T>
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
    public void CopyTo(T[] array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        lock (_gate)
        {
            if (index > array.Length - _queue.Count) throw new ArgumentException();
            _queue.CopyTo(array, index);
        }
    }
    bool IProducerConsumerCollection<T>.TryAdd(T item) { Enqueue(item); return true; }
    bool IProducerConsumerCollection<T>.TryTake([MaybeNullWhen(false)] out T item) => TryDequeue(out item);
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => throw new NotSupportedException();
    void ICollection.CopyTo(Array array, int index) => ConcurrentCopy.CopyTo(this, array, index);
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)ToArray()).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public class ConcurrentStack<T> : IProducerConsumerCollection<T>, IReadOnlyCollection<T>
{
    private readonly Lock _gate = new();
    private readonly Stack<T> _stack;
    public ConcurrentStack() => _stack = new();
    public ConcurrentStack(IEnumerable<T> collection) => _stack = new(collection);
    public int Count { get { lock (_gate) return _stack.Count; } }
    public bool IsEmpty => Count == 0;
    public void Clear() { lock (_gate) _stack.Clear(); }
    public void Push(T item) { lock (_gate) _stack.Push(item); }
    public bool TryPop([MaybeNullWhen(false)] out T result) { lock (_gate) return _stack.TryPop(out result); }
    public bool TryPeek([MaybeNullWhen(false)] out T result) { lock (_gate) return _stack.TryPeek(out result); }

    // One lock per range. Reserve all storage before publishing any item.
    public void PushRange(T[] items) => PushRange(items, 0, items?.Length ?? 0);
    public void PushRange(T[] items, int startIndex, int count)
    {
        ArgumentNullException.ThrowIfNull(items);
        int end = WorkBounds.RangeEnd(items.Length, startIndex, count);
        if (count == 0) return;
        lock (_gate)
        {
            _stack.EnsureCapacity(checked(_stack.Count + count));
            for (int i = startIndex; i < end; i++) _stack.Push(items[i]);
        }
    }

    public int TryPopRange(T[] items) => TryPopRange(items, 0, items?.Length ?? 0);
    public int TryPopRange(T[] items, int startIndex, int count)
    {
        ArgumentNullException.ThrowIfNull(items);
        int end = WorkBounds.RangeEnd(items.Length, startIndex, count);
        lock (_gate)
        {
            int i = startIndex;
            while (i < end && _stack.TryPop(out var item)) items[i++] = item;
            return i - startIndex;
        }
    }

    public T[] ToArray() { lock (_gate) return _stack.ToArray(); }
    public void CopyTo(T[] array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        lock (_gate)
        {
            if (index > array.Length - _stack.Count) throw new ArgumentException();
            _stack.CopyTo(array, index);
        }
    }
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)ToArray()).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    bool IProducerConsumerCollection<T>.TryAdd(T item) { Push(item); return true; }
    bool IProducerConsumerCollection<T>.TryTake([MaybeNullWhen(false)] out T item) => TryPop(out item);
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => throw new NotSupportedException();
    void ICollection.CopyTo(Array array, int index) => ConcurrentCopy.CopyTo(this, array, index);
}

// A bag has no ordering guarantee. Reuse the stack's storage and lock.
public class ConcurrentBag<T> : IProducerConsumerCollection<T>, IReadOnlyCollection<T>
{
    private readonly ConcurrentStack<T> _items;
    public ConcurrentBag() => _items = new();
    public ConcurrentBag(IEnumerable<T> collection) => _items = new(collection);
    public int Count => _items.Count;
    public bool IsEmpty => _items.IsEmpty;
    public void Clear() => _items.Clear();
    public void Add(T item) => _items.Push(item);
    public bool TryTake([MaybeNullWhen(false)] out T result) => _items.TryPop(out result);
    public bool TryPeek([MaybeNullWhen(false)] out T result) => _items.TryPeek(out result);
    public T[] ToArray() => _items.ToArray();
    public void CopyTo(T[] array, int index) => _items.CopyTo(array, index);
    public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    bool IProducerConsumerCollection<T>.TryAdd(T item) { Add(item); return true; }
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => throw new NotSupportedException();
    void ICollection.CopyTo(Array array, int index) => ConcurrentCopy.CopyTo(this, array, index);
}

public class ConcurrentDictionary<TKey, TValue> : IDictionary<TKey, TValue>,
    IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TKey, TValue> _items;
    public ConcurrentDictionary() => _items = new();
    public ConcurrentDictionary(IEqualityComparer<TKey>? comparer) => _items = new(comparer);
    public ConcurrentDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection) : this(collection, null) { }
    public ConcurrentDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection,
        IEqualityComparer<TKey>? comparer) => _items = new(collection, comparer);
    public ConcurrentDictionary(int concurrencyLevel, int capacity) : this(concurrencyLevel, capacity, null) { }
    public ConcurrentDictionary(int concurrencyLevel, int capacity, IEqualityComparer<TKey>? comparer)
    {
        CheckConcurrency(concurrencyLevel);
        _items = new(capacity, comparer);
    }
    public ConcurrentDictionary(int concurrencyLevel, IEnumerable<KeyValuePair<TKey, TValue>> collection,
        IEqualityComparer<TKey>? comparer)
    {
        CheckConcurrency(concurrencyLevel);
        _items = new(collection, comparer);
    }

    // .NET accepts -1 for the default. This implementation always uses one lock.
    private static void CheckConcurrency(int concurrencyLevel)
    {
        if (concurrencyLevel != -1 && concurrencyLevel <= 0)
            throw new ArgumentOutOfRangeException(nameof(concurrencyLevel));
    }

    public IEqualityComparer<TKey> Comparer => _items.Comparer;

    public AlternateLookup<TAlternateKey> GetAlternateLookup<TAlternateKey>()
        where TAlternateKey : allows ref struct =>
        new(this, _items.GetAlternateLookup<TAlternateKey>());

    public bool TryGetAlternateLookup<TAlternateKey>(out AlternateLookup<TAlternateKey> lookup)
        where TAlternateKey : allows ref struct
    {
        if (_items.TryGetAlternateLookup<TAlternateKey>(out var inner))
        {
            lookup = new(this, inner);
            return true;
        }
        lookup = default;
        return false;
    }

    // The comparer is fixed at construction. Lock each operation on the
    // underlying table with the same gate as an ordinary key operation.
    public readonly struct AlternateLookup<TAlternateKey> where TAlternateKey : allows ref struct
    {
        public ConcurrentDictionary<TKey, TValue> Dictionary { get; }
        private readonly Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey> _inner;

        internal AlternateLookup(ConcurrentDictionary<TKey, TValue> owner,
            Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey> inner)
        {
            Dictionary = owner;
            _inner = inner;
        }

        public TValue this[TAlternateKey key]
        {
            get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
            set
            {
                if (key is null) throw new ArgumentNullException(nameof(key));
                lock (Dictionary._gate)
                {
                    var inner = _inner;
                    inner[key] = value;
                }
            }
        }

        public bool ContainsKey(TAlternateKey key) => TryGetValue(key, out _);

        public bool TryAdd(TAlternateKey key, TValue value)
        {
            if (key is null) throw new ArgumentNullException(nameof(key));
            lock (Dictionary._gate) return _inner.TryAdd(key, value);
        }

        public bool TryGetValue(TAlternateKey key, [MaybeNullWhen(false)] out TValue value) =>
            TryGetValue(key, out _, out value);

        public bool TryGetValue(TAlternateKey key, [MaybeNullWhen(false)] out TKey actualKey,
            [MaybeNullWhen(false)] out TValue value)
        {
            if (key is null) throw new ArgumentNullException(nameof(key));
            lock (Dictionary._gate) return _inner.TryGetValue(key, out actualKey, out value);
        }

        public bool TryRemove(TAlternateKey key, [MaybeNullWhen(false)] out TValue value) =>
            TryRemove(key, out _, out value);

        public bool TryRemove(TAlternateKey key, [MaybeNullWhen(false)] out TKey actualKey,
            [MaybeNullWhen(false)] out TValue value)
        {
            if (key is null) throw new ArgumentNullException(nameof(key));
            lock (Dictionary._gate) return _inner.Remove(key, out actualKey, out value);
        }
    }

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
    public bool TryRemove(KeyValuePair<TKey, TValue> item)
    {
        if (item.Key is null) throw new ArgumentNullException(nameof(item));
        lock (_gate) return ((ICollection<KeyValuePair<TKey, TValue>>)_items).Remove(item);
    }

    void IDictionary<TKey, TValue>.Add(TKey key, TValue value) { lock (_gate) _items.Add(key, value); }
    bool IDictionary<TKey, TValue>.Remove(TKey key) => TryRemove(key, out _);
    bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item)
    {
        lock (_gate) _items.Add(item.Key, item.Value);
    }
    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => TryRemove(item);
    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item)
    {
        lock (_gate) return ((ICollection<KeyValuePair<TKey, TValue>>)_items).Contains(item);
    }
    void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
    {
        lock (_gate) ((ICollection<KeyValuePair<TKey, TValue>>)_items).CopyTo(array, arrayIndex);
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
        if (key is null) throw new ArgumentNullException(nameof(key));
        ArgumentNullException.ThrowIfNull(valueFactory);
        return TryGetValue(key, out var value) ? value : GetOrAdd(key, valueFactory(key));
    }
    public TValue GetOrAdd<TArg>(TKey key, Func<TKey, TArg, TValue> valueFactory, TArg factoryArgument)
        where TArg : allows ref struct
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        ArgumentNullException.ThrowIfNull(valueFactory);
        return TryGetValue(key, out var value) ? value : GetOrAdd(key, valueFactory(key, factoryArgument));
    }

    // No user factory runs under the lock. A competing write requires
    // another read and possibly another factory call, as on .NET.
    public TValue AddOrUpdate(TKey key, TValue addValue, Func<TKey, TValue, TValue> updateValueFactory) =>
        Update(key, addValue, null, updateValueFactory);
    public TValue AddOrUpdate(TKey key, Func<TKey, TValue> addValueFactory, Func<TKey, TValue, TValue> updateValueFactory)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        ArgumentNullException.ThrowIfNull(addValueFactory);
        return Update(key, default!, addValueFactory, updateValueFactory);
    }
    public TValue AddOrUpdate<TArg>(TKey key, Func<TKey, TArg, TValue> addValueFactory,
        Func<TKey, TValue, TArg, TValue> updateValueFactory, TArg factoryArgument)
        where TArg : allows ref struct
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        ArgumentNullException.ThrowIfNull(addValueFactory);
        ArgumentNullException.ThrowIfNull(updateValueFactory);
        while (true)
        {
            if (TryGetValue(key, out var old))
            {
                var value = updateValueFactory(key, old, factoryArgument);
                if (TryUpdate(key, value, old)) return value;
            }
            else
            {
                var value = addValueFactory(key, factoryArgument);
                if (TryAdd(key, value)) return value;
            }
        }
    }

    private TValue Update(TKey key, TValue initial, Func<TKey, TValue>? add, Func<TKey, TValue, TValue> update)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        ArgumentNullException.ThrowIfNull(update, "updateValueFactory");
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
