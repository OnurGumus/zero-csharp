// A queue between exactly one writer and one reader that never waits and
// never locks: an interrupt handler filling it and the main program
// emptying it, or one core and the other. Bytes from a UART, samples from
// the ADC, events from a pin.
//
//   static readonly RingBuffer<byte> s_received = new(64);   // in a static field
//   // in the handler:   s_received.TryWrite(b);             // false: full, dropped
//   // in the program:   while (s_received.TryRead(out byte b)) ...
//
// Plain C#, so it runs on every target, but its point is the
// microcontrollers. One writer, one reader: two of either at once lose
// items (use a CriticalSection around them, or FiberChannel<T> between fibers).
// The capacity is a power of two; the storage is one array, allocated when
// it is made (make it in a static field's initializer, so it lasts).
//
// The writer writes the item, then moves the write index with a release;
// the reader sees the index with an acquire, and so the item, then moves the
// read index with a release, so the writer may use the slot again.

using System;
using System.Threading;

namespace Hardware;

/// <summary>A lock-free queue for one writer and one reader.</summary>
public sealed class RingBuffer<T>
{
    readonly T[] _items;
    readonly int _mask;
    // Counts of items ever written and read; their difference is the count.
    // They wrap past int.MaxValue harmlessly: only the difference is used.
    int _written, _read;

    /// <summary>A buffer for <paramref name="capacity"/> items, a power of two.</summary>
    public RingBuffer(int capacity)
    {
        if (capacity <= 0 || (capacity & (capacity - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "The capacity must be a power of two.");
        _items = new T[capacity];
        _mask = capacity - 1;
    }

    /// <summary>How many items it holds at most.</summary>
    public int Capacity => _items.Length;

    /// <summary>How many it holds now (already old by the time it is read, if the other side is busy).</summary>
    public int Count => Volatile.Read(ref _written) - Volatile.Read(ref _read);

    /// <summary>The writer: adds <paramref name="item"/>, or returns false if full.</summary>
    public bool TryWrite(T item)
    {
        int written = _written;
        if (written - Volatile.Read(ref _read) == _items.Length)
            return false;
        _items[written & _mask] = item;
        Volatile.Write(ref _written, written + 1);
        return true;
    }

    /// <summary>The writer: adds as many of <paramref name="items"/> as fit; returns how many.</summary>
    public int TryWrite(ReadOnlySpan<T> items)
    {
        int written = _written;
        int room = _items.Length - (written - Volatile.Read(ref _read));
        int n = Math.Min(room, items.Length);
        for (int i = 0; i < n; i++)
            _items[(written + i) & _mask] = items[i];
        Volatile.Write(ref _written, written + n);
        return n;
    }

    /// <summary>The reader: takes the oldest item, or returns false if empty.</summary>
    public bool TryRead(out T item)
    {
        int read = _read;
        if (Volatile.Read(ref _written) == read)
        {
            item = default!;
            return false;
        }
        item = _items[read & _mask];
        Volatile.Write(ref _read, read + 1);
        return true;
    }

    /// <summary>The reader: takes up to <paramref name="destination"/>'s length, oldest first; returns how many.</summary>
    public int TryRead(Span<T> destination)
    {
        int read = _read;
        int n = Math.Min(Volatile.Read(ref _written) - read, destination.Length);
        for (int i = 0; i < n; i++)
            destination[i] = _items[(read + i) & _mask];
        Volatile.Write(ref _read, read + n);
        return n;
    }
}
