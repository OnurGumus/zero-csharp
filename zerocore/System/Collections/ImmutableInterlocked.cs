#nullable enable annotations
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;

namespace System.Collections.Immutable;

// ImmutableArray has one field. Exchange the array reference itself, never
// the elements. Only the caller's writable location is modified.
public readonly partial struct ImmutableArray<T>
{
    internal static ImmutableArray<T> Exchange(ref ImmutableArray<T> location, ImmutableArray<T> value) =>
        new(Interlocked.Exchange(ref Unsafe.AsRef(in location._items), value._items));

    internal static ImmutableArray<T> CompareExchange(ref ImmutableArray<T> location,
        ImmutableArray<T> value, ImmutableArray<T> comparand) =>
        new(Interlocked.CompareExchange(ref Unsafe.AsRef(in location._items), value._items, comparand._items));
}

/// <summary>Atomically replaces a shared snapshot. A competing writer can
/// cause an update function to run more than once.</summary>
public static class ImmutableInterlocked
{
    // Zerocore's Volatile.Read only takes integer and primitive locations.
    // Comparing with null gives an atomic reference read even on a miss.
    private static T Read<T>(ref T location) where T : class? =>
        Interlocked.CompareExchange(ref location, default!, default!);

    private static T Snapshot<T>(ref T location) where T : class =>
        Read(ref location) ?? throw new ArgumentNullException(nameof(location));

    private static bool Publish<T>(ref T location, T expected, T next) where T : class? =>
        ReferenceEquals(Interlocked.CompareExchange(ref location, next, expected), expected);

    public static bool Update<T>(ref T location, Func<T, T> transformer) where T : class?
    {
        ArgumentNullException.ThrowIfNull(transformer);
        while (true)
        {
            T before = Read(ref location);
            T next = transformer(before);
            if (ReferenceEquals(before, next)) return false;
            if (Publish(ref location, before, next)) return true;
        }
    }

    public static bool Update<T, TArg>(ref T location, Func<T, TArg, T> transformer,
        TArg transformerArgument) where T : class? where TArg : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(transformer);
        while (true)
        {
            T before = Read(ref location);
            T next = transformer(before, transformerArgument);
            if (ReferenceEquals(before, next)) return false;
            if (Publish(ref location, before, next)) return true;
        }
    }

    public static ImmutableArray<T> InterlockedExchange<T>(ref ImmutableArray<T> location,
        ImmutableArray<T> value) => ImmutableArray<T>.Exchange(ref location, value);

    public static ImmutableArray<T> InterlockedCompareExchange<T>(ref ImmutableArray<T> location,
        ImmutableArray<T> value, ImmutableArray<T> comparand) =>
        ImmutableArray<T>.CompareExchange(ref location, value, comparand);

    public static bool InterlockedInitialize<T>(ref ImmutableArray<T> location, ImmutableArray<T> value) =>
        InterlockedCompareExchange(ref location, value, default).IsDefault;

    public static bool Update<T>(ref ImmutableArray<T> location,
        Func<ImmutableArray<T>, ImmutableArray<T>> transformer)
    {
        ArgumentNullException.ThrowIfNull(transformer);
        var before = InterlockedCompareExchange(ref location, default, default);
        while (true)
        {
            var next = transformer(before);
            if (next == before) return false;
            var observed = InterlockedCompareExchange(ref location, next, before);
            if (observed == before) return true;
            before = observed;
        }
    }

    public static bool Update<T, TArg>(ref ImmutableArray<T> location,
        Func<ImmutableArray<T>, TArg, ImmutableArray<T>> transformer, TArg transformerArgument)
        where TArg : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(transformer);
        var before = InterlockedCompareExchange(ref location, default, default);
        while (true)
        {
            var next = transformer(before, transformerArgument);
            if (next == before) return false;
            var observed = InterlockedCompareExchange(ref location, next, before);
            if (observed == before) return true;
            before = observed;
        }
    }

    // GetOrAdd computes one candidate and reuses it across lost races.
    // Another writer can install a different value while the factory runs.
    public static TValue GetOrAdd<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, Func<TKey, TValue> valueFactory) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(valueFactory);
        if (Snapshot(ref location).TryGetValue(key, out var found)) return found;
        return GetOrAdd(ref location, key, valueFactory(key));
    }

    public static TValue GetOrAdd<TKey, TValue, TArg>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, Func<TKey, TArg, TValue> valueFactory, TArg factoryArgument)
        where TKey : notnull where TArg : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(valueFactory);
        if (Snapshot(ref location).TryGetValue(key, out var found)) return found;
        return GetOrAdd(ref location, key, valueFactory(key, factoryArgument));
    }

    public static TValue GetOrAdd<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, TValue value) where TKey : notnull
    {
        while (true)
        {
            var before = Snapshot(ref location);
            if (before.TryGetValue(key, out var found)) return found;
            if (Publish(ref location, before, before.Add(key, value))) return value;
        }
    }

    public static TValue AddOrUpdate<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, Func<TKey, TValue> addValueFactory, Func<TKey, TValue, TValue> updateValueFactory)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(addValueFactory);
        return AddOrUpdateCore(ref location, key, default!, addValueFactory, updateValueFactory);
    }

    public static TValue AddOrUpdate<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, TValue addValue, Func<TKey, TValue, TValue> updateValueFactory) where TKey : notnull =>
        AddOrUpdateCore(ref location, key, addValue, null, updateValueFactory);

    private static TValue AddOrUpdateCore<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, TValue addValue, Func<TKey, TValue>? addValueFactory,
        Func<TKey, TValue, TValue> updateValueFactory) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(updateValueFactory);
        while (true)
        {
            var before = Snapshot(ref location);
            TValue value = before.TryGetValue(key, out var old)
                ? updateValueFactory(key, old)
                : addValueFactory == null ? addValue : addValueFactory(key);
            var next = before.SetItem(key, value);
            // A custom value comparer can keep the original instance.
            if (Publish(ref location, before, next)) return next == before ? old : value;
        }
    }

    public static bool TryAdd<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, TValue value) where TKey : notnull
    {
        while (true)
        {
            var before = Snapshot(ref location);
            if (before.ContainsKey(key)) return false;
            if (Publish(ref location, before, before.Add(key, value))) return true;
        }
    }

    public static bool TryUpdate<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, TValue newValue, TValue comparisonValue) where TKey : notnull
    {
        while (true)
        {
            var before = Snapshot(ref location);
            // The condition uses default equality even when SetItem has a custom comparer.
            if (!before.TryGetValue(key, out var old) ||
                !EqualityComparer<TValue>.Default.Equals(old, comparisonValue)) return false;
            if (Publish(ref location, before, before.SetItem(key, newValue))) return true;
        }
    }

    public static bool TryRemove<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location,
        TKey key, [MaybeNullWhen(false)] out TValue value) where TKey : notnull
    {
        while (true)
        {
            var before = Snapshot(ref location);
            if (!before.TryGetValue(key, out var old)) { value = default; return false; }
            if (Publish(ref location, before, before.Remove(key))) { value = old; return true; }
        }
    }

    public static void Push<T>(ref ImmutableStack<T> location, T value)
    {
        while (true)
        {
            var before = Snapshot(ref location);
            if (Publish(ref location, before, before.Push(value))) return;
        }
    }

    public static bool TryPop<T>(ref ImmutableStack<T> location, [MaybeNullWhen(false)] out T value)
    {
        while (true)
        {
            var before = Snapshot(ref location);
            if (before.IsEmpty) { value = default; return false; }
            var next = before.Pop(out var item);
            if (Publish(ref location, before, next)) { value = item; return true; }
        }
    }

    public static void Enqueue<T>(ref ImmutableQueue<T> location, T value)
    {
        while (true)
        {
            var before = Snapshot(ref location);
            if (Publish(ref location, before, before.Enqueue(value))) return;
        }
    }

    public static bool TryDequeue<T>(ref ImmutableQueue<T> location, [MaybeNullWhen(false)] out T value)
    {
        while (true)
        {
            var before = Snapshot(ref location);
            if (before.IsEmpty) { value = default; return false; }
            var next = before.Dequeue(out var item);
            if (Publish(ref location, before, next)) { value = item; return true; }
        }
    }
}
