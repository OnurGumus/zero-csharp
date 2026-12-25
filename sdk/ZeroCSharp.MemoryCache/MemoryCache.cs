using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Extensions.Caching.Memory;

public enum CacheItemPriority { Low, Normal, High, NeverRemove }

public sealed class MemoryCacheOptions
{
    /// <summary>
    /// Own a copy of each string key and string (or null) value until eviction.
    /// Reads copy strings into the caller's current allocation scope.
    /// Dispose the cache to release any remaining entries.
    /// </summary>
    public bool CopyStrings
    {
        get => Storage != null;
        set => Storage = value ? StringStorage.Instance : null;
    }
    internal CacheStorage Storage { get; private set; }

    long? _limit;
    public long? SizeLimit
    {
        get => _limit;
        set => _limit = value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : value;
    }

    // Expiration runs on access, without a timer or background thread.
    public TimeSpan ExpirationScanFrequency { get; set; } = TimeSpan.FromMinutes(1);
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;
}

public interface IMemoryCache : IDisposable
{
    bool TryGetValue(object key, out object value);
    ICacheEntry CreateEntry(object key);
    void Remove(object key);
}

public interface ICacheEntry : IDisposable
{
    object Key { get; }
    object Value { get; set; }
    DateTimeOffset? AbsoluteExpiration { get; set; }
    TimeSpan? AbsoluteExpirationRelativeToNow { get; set; }
    TimeSpan? SlidingExpiration { get; set; }
    long? Size { get; set; }
    CacheItemPriority Priority { get; set; }
}

public class MemoryCacheEntryOptions
{
    TimeSpan? _relative, _sliding;
    long? _size;
    public DateTimeOffset? AbsoluteExpiration { get; set; }
    public TimeSpan? AbsoluteExpirationRelativeToNow
    {
        get => _relative;
        set => _relative = Positive(value);
    }
    public TimeSpan? SlidingExpiration
    {
        get => _sliding;
        set => _sliding = Positive(value);
    }
    public long? Size
    {
        get => _size;
        set => _size = value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : value;
    }
    public CacheItemPriority Priority { get; set; } = CacheItemPriority.Normal;

    static TimeSpan? Positive(TimeSpan? value) =>
        value <= TimeSpan.Zero ? throw new ArgumentOutOfRangeException(nameof(value)) : value;

    public MemoryCacheEntryOptions SetAbsoluteExpiration(DateTimeOffset value) { AbsoluteExpiration = value; return this; }
    public MemoryCacheEntryOptions SetAbsoluteExpiration(TimeSpan value) { AbsoluteExpirationRelativeToNow = value; return this; }
    public MemoryCacheEntryOptions SetSlidingExpiration(TimeSpan value) { SlidingExpiration = value; return this; }
    public MemoryCacheEntryOptions SetSize(long size) { Size = size; return this; }
    public MemoryCacheEntryOptions SetPriority(CacheItemPriority value) { Priority = value; return this; }
}

public sealed class MemoryCache : IMemoryCache
{
    // The dictionary owns its slots. Updating a hit or replacing an entry
    // doesn't allocate a new node, even when the cache lives on the heap.
    struct Item
    {
        internal object Value;
        internal long Deadline, Sliding, Accessed, Size, Order;
        internal CacheItemPriority Priority;

        internal bool Expired(long now) =>
            now >= Deadline || (Sliding != 0 && now - Accessed >= Sliding);
    }

    sealed class Entry(MemoryCache owner, object key) : MemoryCacheEntryOptions, ICacheEntry
    {
        object _value;
        bool _assigned, _closed;
        public object Key => key;
        public object Value
        {
            get => _value;
            set { _value = value; _assigned = true; }
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            if (_assigned) owner.Store(key, _value, this);
        }
    }

    readonly Dictionary<object, Item> _items = new();
    readonly Lock _gate = new();
    readonly TimeProvider _time;
    readonly long _frequency;
    readonly long? _limit;
    readonly CacheStorage _storage;
    long _lastScan, _size, _order;
    volatile bool _disposed;

    public MemoryCache(MemoryCacheOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _time = options.TimeProvider ?? TimeProvider.System;
        _frequency = options.ExpirationScanFrequency.Ticks;
        _lastScan = _time.GetUtcNow().UtcTicks;
        _limit = options.SizeLimit;
        _storage = options.Storage;
    }

    // WebAssembly has one stack and cannot link a fiber scheduler.
    Lock.Scope Enter() => OperatingSystem.IsWasi() ? default : _gate.EnterScope();

    public int Count { get { using var held = Enter(); return _items.Count; } }

    void Check(object key)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MemoryCache));
        ArgumentNullException.ThrowIfNull(key);
        _storage?.CheckKey(key);
    }

    public ICacheEntry CreateEntry(object key)
    {
        Check(key);
        return new Entry(this, key);
    }

    /// <summary>
    /// Verify that a read cannot invoke a custom clock or key comparison.
    /// Use this inside a checked temporary scope before reading a string.
    /// </summary>
    public MemoryCache CheckedStrings
    {
        get
        {
            // Both fields are immutable. CopyStrings checks every key on
            // insertion, including keys visited by an expiration scan.
            if (_storage == null || !ReferenceEquals(_time, TimeProvider.System))
                throw new InvalidOperationException("CheckedStrings requires CopyStrings and the system clock.");
            return this;
        }
    }
    public T Get<T>(string key) => CacheExtensions.Get<T>(this, key);

    public bool TryGetValue<T>(string key, out T value) =>
        CacheExtensions.TryGetValue(this, key, out value);

    public bool TryGetValue(object key, out object value)
    {
        Check(key);
        long now = _time.GetUtcNow().UtcTicks;
        using var held = Enter();
        Scan(now);
        if (_items.TryGetValue(key, out Item item))
        {
            if (!item.Expired(now))
            {
                item.Accessed = now;
                item.Order = ++_order;
                _items[key] = item;
                // Copy before releasing the lock. Another request can evict
                // the entry immediately, even before this response is sent.
                value = _storage == null ? item.Value : _storage.Read(item.Value);
                return true;
            }
            Delete(key);
        }
        value = null;
        return false;
    }

    internal void Store(object key, object value, MemoryCacheEntryOptions options)
    {
        Check(key);
        _storage?.CheckValue(value);
        if (_limit.HasValue && options?.Size == null)
            throw new InvalidOperationException("An entry must specify a size when a size limit is set.");
        DateTimeOffset now = _time.GetUtcNow();
        long deadline = options?.AbsoluteExpiration?.UtcTicks ?? long.MaxValue;
        if (options?.AbsoluteExpirationRelativeToNow is TimeSpan relative)
            deadline = Math.Min(deadline, (now + relative).UtcTicks);
        var item = new Item
        {
            Value = value,
            Accessed = now.UtcTicks,
            Deadline = deadline,
            Sliding = options?.SlidingExpiration?.Ticks ?? 0,
            Size = _limit.HasValue ? options.Size.Value : 0,
            Priority = options?.Priority ?? CacheItemPriority.Normal
        };
        using var held = Enter();
        // Dispose may have run while we were getting the time or waiting.
        if (_disposed) throw new ObjectDisposedException(nameof(MemoryCache));
        Scan(now.UtcTicks);
        Delete(key);
        if (item.Expired(now.UtcTicks)) return;
        if (_limit.HasValue && !CacheCapacity.FitsCacheLimit(_size, item.Size, _limit.Value))
        {
            Scan(now.UtcTicks, true);
            if (!CacheCapacity.FitsCacheLimit(_size, item.Size, _limit.Value)) return;
        }
        // Delete above removes the old key, which an overwrite would retain.
        if (_storage != null) item.Value = _storage.Copy(this, ref key, value);
        item.Order = ++_order;
        _items[key] = item;
        _size += item.Size;
    }

    internal void ReserveSlot()
    {
        int count = _items.Count;
        if (count < _items.Capacity) return;
        if (count >= CacheCapacity.MaxPrime) throw new OutOfMemoryException();
        _items.EnsureCapacity(CacheCapacity.GrowthTarget(count));
    }

    void Delete(object key)
    {
        if (!_items.Remove(key, out Item old)) return;
        _size -= old.Size;
        _storage?.Release(old.Value);
    }

    void Scan(long now, bool force = false)
    {
        if (!force && now - _lastScan < _frequency) return;
        _lastScan = now;
        // Dictionary.Remove, unlike insertion, preserves an enumerator.
        foreach (var pair in _items)
            if (pair.Value.Expired(now)) Delete(pair.Key);
    }

    public void Remove(object key)
    {
        Check(key);
        using var held = Enter();
        Delete(key);
    }

    public void Clear()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MemoryCache));
        using var held = Enter();
        ClearEntries();
    }

    void ClearEntries()
    {
        if (_storage != null)
            foreach (var pair in _items) Delete(pair.Key);
        _items.Clear();
        _size = 0;
    }

    // Compact explicitly, in increasing priority and then LRU order.
    readonly record struct Candidate(object Key, CacheItemPriority Priority, long Order)
        : IComparable<Candidate>
    {
        public int CompareTo(Candidate other) => Priority == other.Priority
            ? Order.CompareTo(other.Order) : (int)Priority - (int)other.Priority;
    }

    public void Compact(double percentage)
    {
        long now = _time.GetUtcNow().UtcTicks;
        using var held = Enter();
        int target = _items.Count - (int)(_items.Count * percentage);
        Scan(now, true);
        if (_items.Count <= target) return;
        var candidates = new List<Candidate>();
        foreach (var pair in _items)
            if (pair.Value.Priority != CacheItemPriority.NeverRemove)
                candidates.Add(new Candidate(pair.Key, pair.Value.Priority, pair.Value.Order));
        candidates.Sort();
        foreach (Candidate candidate in candidates)
        {
            if (_items.Count <= target) break;
            Delete(candidate.Key);
        }
    }

    public void Dispose()
    {
        using var held = Enter();
        _disposed = true;
        if (_storage != null) ClearEntries();
    }
}

public static class CacheExtensions
{
    public static object Get(this IMemoryCache cache, object key) =>
        cache.TryGetValue(key, out object value) ? value : null;

    public static T Get<T>(this IMemoryCache cache, object key)
    {
        object value = cache.Get(key);
        return value == null ? default : (T)value;
    }

    public static bool TryGetValue<T>(this IMemoryCache cache, object key, out T value)
    {
        bool found = cache.TryGetValue(key, out object item);
        if (item is T typed)
        {
            value = typed;
            return true;
        }
        value = default;
        return found && item == null;
    }

    public static T Set<T>(this IMemoryCache cache, object key, T value) =>
        cache.Set(key, value, (MemoryCacheEntryOptions)null);

    public static T Set<T>(this IMemoryCache cache, object key, T value, TimeSpan absoluteExpirationRelativeToNow) =>
        cache.Set(key, value, new MemoryCacheEntryOptions().SetAbsoluteExpiration(absoluteExpirationRelativeToNow));

    public static T Set<T>(this IMemoryCache cache, object key, T value, DateTimeOffset absoluteExpiration) =>
        cache.Set(key, value, new MemoryCacheEntryOptions().SetAbsoluteExpiration(absoluteExpiration));

    public static T Set<T>(this IMemoryCache cache, object key, T value, MemoryCacheEntryOptions options)
    {
        if (cache is MemoryCache memory) memory.Store(key, value, options);
        else
        {
            using ICacheEntry entry = cache.CreateEntry(key);
            if (options != null) entry.SetOptions(options);
            entry.Value = value;
        }
        return value;
    }

    public static T GetOrCreate<T>(this IMemoryCache cache, object key, Func<ICacheEntry, T> factory,
        MemoryCacheEntryOptions createOptions = null)
    {
        if (cache.TryGetValue(key, out object item)) return item == null ? default : (T)item;
        using ICacheEntry entry = cache.CreateEntry(key);
        if (createOptions != null) entry.SetOptions(createOptions);
        T value = factory(entry);
        entry.Value = value;
        return value;
    }

    public static async Task<T> GetOrCreateAsync<T>(this IMemoryCache cache, object key,
        Func<ICacheEntry, Task<T>> factory, MemoryCacheEntryOptions createOptions = null)
    {
        if (cache.TryGetValue(key, out object item)) return item == null ? default : (T)item;
        using ICacheEntry entry = cache.CreateEntry(key);
        if (createOptions != null) entry.SetOptions(createOptions);
        T value = await factory(entry);
        entry.Value = value;
        return value;
    }

    public static ICacheEntry SetOptions(this ICacheEntry entry, MemoryCacheEntryOptions options)
    {
        entry.AbsoluteExpiration = options.AbsoluteExpiration;
        entry.AbsoluteExpirationRelativeToNow = options.AbsoluteExpirationRelativeToNow;
        entry.SlidingExpiration = options.SlidingExpiration;
        entry.Size = options.Size;
        entry.Priority = options.Priority;
        return entry;
    }

    public static ICacheEntry SetSlidingExpiration(this ICacheEntry entry, TimeSpan value) { entry.SlidingExpiration = value; return entry; }
    public static ICacheEntry SetAbsoluteExpiration(this ICacheEntry entry, TimeSpan value) { entry.AbsoluteExpirationRelativeToNow = value; return entry; }
    public static ICacheEntry SetAbsoluteExpiration(this ICacheEntry entry, DateTimeOffset value) { entry.AbsoluteExpiration = value; return entry; }
    public static ICacheEntry SetSize(this ICacheEntry entry, long size) { entry.Size = size; return entry; }
    public static ICacheEntry SetPriority(this ICacheEntry entry, CacheItemPriority value) { entry.Priority = value; return entry; }
}
