// System.Random for zero mode. An int seed selects the subtractive sequence
// used by .NET for compatibility. The original xoshiro stream lives in
// SeededRandom and is also available through the ulong constructor.
#nullable enable
using System.Numerics;
using System.Threading;

namespace System;

/// <summary>A generator of pseudorandom numbers. Use Shared when several threads draw from one generator.</summary>
public sealed class Random
{
    SeededRandom _stream;
    readonly int[]? _table;
    int _left, _right;
    readonly bool _shared;
    int _gate;

    // Read the clocks once. A counter keeps consecutive constructions apart
    // even when the clock has coarse resolution or doesn't advance at all.
    static class Seeds
    {
        internal static readonly ulong Start = (ulong)Clock.UnixMilliseconds * 0x9E3779B97F4A7C15UL ^ (ulong)Clock.Monotonic;
        internal static int Count;
    }

    static ulong NewSeed() => Seeds.Start + (uint)Interlocked.Increment(ref Seeds.Count) * 0x9E3779B97F4A7C15UL;

    /// <summary>Creates a generator with a fresh seed.</summary>
    public Random() : this(NewSeed()) { }

    /// <summary>Creates a generator with a fresh seed, as with new Random().</summary>
    public static Random FromClock() => new Random();

    /// <summary>Uses the original, target-independent xoshiro256** sequence.</summary>
    public Random(ulong seed) => _stream = new SeededRandom(seed);

    /// <summary>Uses the same signed-seed sequence as .NET.</summary>
    public Random(int seed)
    {
        // The subtractive generator uses 55 slots, with taps 21 apart.
        // Work modulo int.MaxValue. MinValue maps to MaxValue before Abs.
        int previous = 161803398 - (seed == int.MinValue ? int.MaxValue : Math.Abs(seed));
        int current = 1;
        _table = new int[55];
        _table[54] = previous;
        for (int i = 1; i < 55; i++)
        {
            int slot = i * 21 % 55 - 1;
            _table[slot] = current;
            int difference = Subtract(previous, current);
            previous = current;
            current = difference;
        }
        for (int pass = 0; pass < 4; pass++)
            for (int i = 0; i < 55; i++)
                _table[i] = Subtract(_table[i], _table[(i + 31) % 55]);
        _right = 21;
    }

    static int Subtract(int a, int b)
    {
        int value = unchecked(a - b);
        return value < 0 ? value + int.MaxValue : value;
    }

    // Only Shared needs synchronization. Its constructor runs once outside
    // callers' arenas. The critical section has no allocation or callbacks.
    Random(bool shared) : this((int)NewSeed()) => _shared = shared;

    static class Holder
    {
        internal static readonly Random Instance = new Random(shared: true);
    }

    /// <summary>One thread-safe generator shared by the program.</summary>
    public static Random Shared => Holder.Instance;

    /// <summary>A nonnegative number below int.MaxValue.</summary>
    public int Next()
    {
        if (_table == null)
            return _stream.Next();
        if (_shared)
            while (Interlocked.CompareExchange(ref _gate, 1, 0) != 0) { }
        int value = Subtract(_table[_left], _table[_right]);
        if (value == int.MaxValue)
            value--;
        _table[_left] = value;
        if (++_left == 55) _left = 0;
        if (++_right == 55) _right = 0;
        if (_shared)
            Volatile.Write(ref _gate, 0);
        return value;
    }

    /// <summary>A number from zero up to (but excluding) maxValue.</summary>
    public int Next(int maxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxValue);
        return Next(0, maxValue);
    }

    /// <summary>A number in [minValue, maxValue), or minValue for an empty range.</summary>
    public int Next(int minValue, int maxValue)
    {
        if (minValue > maxValue)
            throw new ArgumentOutOfRangeException(nameof(minValue));
        if (_table == null)
            return _stream.Next(minValue, maxValue);
        long range = (long)maxValue - minValue;
        if (range <= int.MaxValue)
            return minValue + (int)(NextDouble() * range);
        // .NET uses a second draw for the sign when the range needs 32 bits.
        int sample = Next();
        if ((Next() & 1) == 0)
            sample = -sample;
        double fraction = ((double)sample + (int.MaxValue - 1)) / (2.0 * int.MaxValue - 1);
        return (int)((long)(fraction * range) + minValue);
    }

    /// <summary>A number between zero (inclusive) and one (exclusive).</summary>
    public double NextDouble() => _table == null ? _stream.NextDouble() : Next() * (1.0 / int.MaxValue);

    /// <summary>A number between zero (inclusive) and one (exclusive).</summary>
    public float NextSingle()
    {
        if (_table == null)
            return _stream.NextSingle();
        float value;
        do value = (float)NextDouble(); while (value == 1);
        return value;
    }

    /// <summary>64 random bits.</summary>
    public ulong NextUInt64() => _table == null ? _stream.NextUInt64()
        : (uint)Next(1 << 22) | ((ulong)Next(1 << 22) << 22) | ((ulong)Next(1 << 20) << 44);

    /// <summary>A nonnegative number below long.MaxValue.</summary>
    public long NextInt64() => NextInt64(0, long.MaxValue);

    /// <summary>A number from zero up to (but excluding) maxValue.</summary>
    public long NextInt64(long maxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxValue);
        return NextInt64(0, maxValue);
    }

    /// <summary>A number in [minValue, maxValue), or minValue for an empty range.</summary>
    public long NextInt64(long minValue, long maxValue)
    {
        if (minValue > maxValue)
            throw new ArgumentOutOfRangeException(nameof(minValue));
        if (_table == null)
            return _stream.NextInt64(minValue, maxValue);
        ulong range = (ulong)(maxValue - minValue);
        if (range <= 1)
            return minValue;
        int shift = BitOperations.LeadingZeroCount(range - 1);
        ulong value;
        do value = NextUInt64() >> shift; while (value >= range);
        return (long)value + minValue;
    }

    /// <summary>Fills the array with random bytes.</summary>
    public void NextBytes(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        NextBytes(buffer.AsSpan());
    }

    /// <summary>Fills the span with random bytes.</summary>
    public void NextBytes(Span<byte> buffer)
    {
        if (_table == null)
            _stream.NextBytes(buffer);
        else
            for (int i = 0; i < buffer.Length; i++)
                buffer[i] = (byte)Next();
    }

    /// <summary>Shuffles the array in place.</summary>
    public void Shuffle<T>(T[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        Shuffle(values.AsSpan());
    }

    /// <summary>Shuffles the span in place.</summary>
    public void Shuffle<T>(Span<T> values)
    {
        if (_table == null)
        {
            _stream.Shuffle(values);
            return;
        }
        for (int i = 0; i < values.Length - 1; i++)
        {
            int j = Next(i, values.Length);
            (values[i], values[j]) = (values[j], values[i]);
        }
    }
}
