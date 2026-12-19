// Seq's Sum, Min and Max over a span (an array or an ArenaList), with vector
// instructions where the machine has them.
//
// Sum gives the answer .NET 11's System.Linq gives, which depends on how it
// adds. Item by item, a running total that overflows throws, even when the
// items after it would bring it back. Over a span of ints or longs .NET adds
// in vector lanes instead, when a Vector<T> holds more than two of them and
// the span is at least four vectors long: each lane checks its own running
// total, then the lanes are added in order, then the items after the last
// whole vector. [int.MaxValue, 1, 0, 0, -1, 0, ...] throws item by item, but
// not in four lanes once there are 16 items: 1 and -1 meet in lane 1 first.
// SumInts and SumLongs do exactly that, with the same Vector<T> as .NET on
// the same machine: 32 bytes with AVX2 (8 ints, 4 longs), 16 with NEON or
// SSE2 (4 ints; 2 longs, so longs are added item by item there, as on .NET).
// Without vectors (WebAssembly, DOS, the C64) every Sum is item by item, as
// .NET's is without hardware acceleration.
//
//   lanes:   [ a0 a1 a2 a3 ] + [ a4 a5 a6 a7 ] + ...   each lane checked
//   then:    ((l0 + l1) + l2) + l3, checked, then + the tail items, checked
//
// Min and Max give the same answer however they're computed, so they use
// the widest vectors there are, from the first whole vector.
//
// Only Seq calls these, and only for a query straight over a span: a program
// that never sums or compares a span gets none of this. The methods that take
// a pointer are unsafe: their callers pass one that covers n items.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

internal static class SeqSimd
{
    // .NET's Vector<T>: 32 bytes with AVX2, else 16 with NEON or SSE2.
    static bool Wide => Avx2.IsSupported;
    static bool Narrow => !Avx2.IsSupported && (AdvSimd.Arm64.IsSupported || Sse2.IsSupported);
    static bool Neon => AdvSimd.Arm64.IsSupported;

    public static int SumInts(ReadOnlySpan<int> span)
    {
        int n = span.Length;
        unsafe
        {
            // SAFETY (this method and those it calls): p covers n ints,
            // and the span stays put while fixed.
            fixed (int* p = span)
            {
                if (Wide && n >= 8 * 4)
                    return SumInts8(p, n);
                if (Narrow && n >= 4 * 4)
                    return SumInts4(p, n);
                return AddInts(0, p, 0, n);
            }
        }
    }

    public static long SumLongs(ReadOnlySpan<long> span)
    {
        int n = span.Length;
        unsafe
        {
            // SAFETY: p covers n longs. Only AVX2 holds more than two longs.
            fixed (long* p = span)
            {
                if (Wide && n >= 4 * 4)
                    return SumLongs4(p, n);
                return AddLongs(0, p, 0, n);
            }
        }
    }

    // sum + p[from..to], checked after each item.
    static unsafe int AddInts(int sum, int* p, int from, int to)
    {
        unsafe
        {
            for (int i = from; i < to; i++)
                sum = AddChecked(sum, p[i]);
            return sum;
        }
    }

    static unsafe long AddLongs(long sum, long* p, int from, int to)
    {
        unsafe
        {
            for (int i = from; i < to; i++)
                sum = AddChecked(sum, p[i]);
            return sum;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int AddChecked(int sum, int item)
    {
        int next = sum + item;
        // Overflow: both inputs have the same sign and the result doesn't.
        if (((sum ^ next) & (item ^ next)) < 0)
            Seq.ThrowOverflow();
        return next;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static long AddChecked(long sum, long item)
    {
        long next = sum + item;
        if (((sum ^ next) & (item ^ next)) < 0)
            Seq.ThrowOverflow();
        return next;
    }

    // 4 lanes: NEON or SSE2.
    static unsafe int SumInts4(int* p, int n)
    {
        unsafe
        {
            Vector128<int> sum = default, overflow = default;
            int i = 0;
            for (; i <= n - 4; i += 4)
            {
                Vector128<int> item = Load(p + i);
                Vector128<int> next = Add(sum, item);
                overflow = Or(overflow, And(Xor(next, sum), Xor(next, item)));
                sum = next;
            }
            int* o = stackalloc int[4];
            Spill(overflow, o);
            if ((o[0] | o[1] | o[2] | o[3]) < 0)
                Seq.ThrowOverflow();
            Spill(sum, o);
            return AddInts(AddInts(0, o, 0, 4), p, i, n);
        }
    }

    // 8 lanes: AVX2.
    static unsafe int SumInts8(int* p, int n)
    {
        unsafe
        {
            Vector256<int> sum = default, overflow = default;
            int i = 0;
            for (; i <= n - 8; i += 8)
            {
                Vector256<int> item = Avx.LoadVector256(p + i);
                Vector256<int> next = Avx2.Add(sum, item);
                overflow = Avx2.Or(overflow, Avx2.And(Avx2.Xor(next, sum), Avx2.Xor(next, item)));
                sum = next;
            }
            int* o = stackalloc int[8];
            Spill(overflow, o);
            if ((o[0] | o[1] | o[2] | o[3] | o[4] | o[5] | o[6] | o[7]) < 0)
                Seq.ThrowOverflow();
            Spill(sum, o);
            return AddInts(AddInts(0, o, 0, 8), p, i, n);
        }
    }

    // 4 lanes of longs: AVX2.
    static unsafe long SumLongs4(long* p, int n)
    {
        unsafe
        {
            Vector256<long> sum = default, overflow = default;
            int i = 0;
            for (; i <= n - 4; i += 4)
            {
                Vector256<long> item = Avx.LoadVector256(p + i);
                Vector256<long> next = Avx2.Add(sum, item);
                overflow = Avx2.Or(overflow, Avx2.And(Avx2.Xor(next, sum), Avx2.Xor(next, item)));
                sum = next;
            }
            long* o = stackalloc long[4];
            Spill(overflow, o);
            if ((o[0] | o[1] | o[2] | o[3]) < 0)
                Seq.ThrowOverflow();
            Spill(sum, o);
            return AddLongs(AddLongs(0, o, 0, 4), p, i, n);
        }
    }

    // .NET 11 ends the empty span Min/Max message with a period.
    // Its iterator path, like Seq.ThrowNoElements, omits it.
    static void ThrowEmptySpan() => throw new InvalidOperationException("Sequence contains no elements.");

    public static int MinInts(ReadOnlySpan<int> span) => MinMaxInts(span, max: false);

    public static int MaxInts(ReadOnlySpan<int> span) => MinMaxInts(span, max: true);

    public static long MinLongs(ReadOnlySpan<long> span) => MinMaxLongs(span, max: false);

    public static long MaxLongs(ReadOnlySpan<long> span) => MinMaxLongs(span, max: true);

    // `max` is a constant at each call, so each copy keeps one side.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int MinMaxInts(ReadOnlySpan<int> span, bool max)
    {
        int n = span.Length;
        if (n == 0)
            ThrowEmptySpan();
        unsafe
        {
            fixed (int* p = span)
            {
                // SAFETY: p covers n ints, n > 0.
                int i = 0;
                int best = p[0];
                if (Wide && n >= 8)
                {
                    Vector256<int> v = Avx.LoadVector256(p);
                    for (i = 8; i <= n - 8; i += 8)
                    {
                        Vector256<int> item = Avx.LoadVector256(p + i);
                        v = max ? Avx2.Max(v, item) : Avx2.Min(v, item);
                    }
                    int* l = stackalloc int[8];
                    Spill(v, l);
                    for (int k = 0; k < 8; k++)
                        best = max ? Math.Max(best, l[k]) : Math.Min(best, l[k]);
                }
                else if (Narrow && n >= 4)
                {
                    Vector128<int> v = Load(p);
                    for (i = 4; i <= n - 4; i += 4)
                    {
                        Vector128<int> item = Load(p + i);
                        v = max ? Max(v, item) : Min(v, item);
                    }
                    if (Neon)
                    {
                        best = max ? AdvSimd.Arm64.MaxAcross(v).ToScalar() : AdvSimd.Arm64.MinAcross(v).ToScalar();
                    }
                    else
                    {
                        int* l = stackalloc int[4];
                        Spill(v, l);
                        for (int k = 0; k < 4; k++)
                            best = max ? Math.Max(best, l[k]) : Math.Min(best, l[k]);
                    }
                }
                for (; i < n; i++)
                    best = max ? Math.Max(best, p[i]) : Math.Min(best, p[i]);
                return best;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static long MinMaxLongs(ReadOnlySpan<long> span, bool max)
    {
        int n = span.Length;
        if (n == 0)
            ThrowEmptySpan();
        unsafe
        {
            fixed (long* p = span)
            {
                // SAFETY: p covers n longs, n > 0. SSE2 can't compare longs, so
                // there they go one at a time.
                int i = 0;
                long best = p[0];
                if (Wide && n >= 4)
                {
                    Vector256<long> v = Avx.LoadVector256(p);
                    for (i = 4; i <= n - 4; i += 4)
                    {
                        Vector256<long> item = Avx.LoadVector256(p + i);
                        // Where v > item: v for Max, item for Min.
                        Vector256<long> greater = Avx2.CompareGreaterThan(v, item);
                        v = max ? Avx2.Or(Avx2.And(greater, v), Avx2.AndNot(greater, item))
                                : Avx2.Or(Avx2.And(greater, item), Avx2.AndNot(greater, v));
                    }
                    long* l = stackalloc long[4];
                    Spill(v, l);
                    for (int k = 0; k < 4; k++)
                        best = max ? Math.Max(best, l[k]) : Math.Min(best, l[k]);
                }
                else if (Neon && n >= 2)
                {
                    Vector128<long> v = AdvSimd.LoadVector128(p);
                    for (i = 2; i <= n - 2; i += 2)
                    {
                        Vector128<long> item = AdvSimd.LoadVector128(p + i);
                        Vector128<long> greater = AdvSimd.Arm64.CompareGreaterThan(v, item);
                        v = max ? AdvSimd.BitwiseSelect(greater, v, item) : AdvSimd.BitwiseSelect(greater, item, v);
                    }
                    long* l = stackalloc long[2];
                    Spill(v, l);
                    best = max ? Math.Max(l[0], l[1]) : Math.Min(l[0], l[1]);
                }
                for (; i < n; i++)
                    best = max ? Math.Max(best, p[i]) : Math.Min(best, p[i]);
                return best;
            }
        }
    }

    // Copies a vector's lanes to `to`. Out of line on purpose: a vector
    // whose address is taken stays in memory for the whole method, so the
    // loops' vectors, which must stay in registers, are only passed here.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static unsafe void Spill(Vector128<int> v, int* to)
    {
        unsafe
        {
            int* lanes = (int*)&v;
            for (int k = 0; k < 4; k++)
                to[k] = lanes[k];
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static unsafe void Spill(Vector256<int> v, int* to)
    {
        unsafe
        {
            int* lanes = (int*)&v;
            for (int k = 0; k < 8; k++)
                to[k] = lanes[k];
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static unsafe void Spill(Vector128<long> v, long* to)
    {
        unsafe
        {
            long* lanes = (long*)&v;
            to[0] = lanes[0];
            to[1] = lanes[1];
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static unsafe void Spill(Vector256<long> v, long* to)
    {
        unsafe
        {
            long* lanes = (long*)&v;
            for (int k = 0; k < 4; k++)
                to[k] = lanes[k];
        }
    }

    // 4 ints, with NEON or SSE2; IsSupported is a constant, so each is one
    // instruction, or a few for SSE2's Min and Max (no PMINSD before SSE4.1).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static unsafe Vector128<int> Load(int* p)
    {
        unsafe
        {
            return Neon ? AdvSimd.LoadVector128(p) : Sse2.LoadVector128(p);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<int> Add(Vector128<int> x, Vector128<int> y) => Neon ? AdvSimd.Add(x, y) : Sse2.Add(x, y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<int> Xor(Vector128<int> x, Vector128<int> y) => Neon ? AdvSimd.Xor(x, y) : Sse2.Xor(x, y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<int> And(Vector128<int> x, Vector128<int> y) => Neon ? AdvSimd.And(x, y) : Sse2.And(x, y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<int> Or(Vector128<int> x, Vector128<int> y) => Neon ? AdvSimd.Or(x, y) : Sse2.Or(x, y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<int> Min(Vector128<int> x, Vector128<int> y)
    {
        if (Neon)
            return AdvSimd.Min(x, y);
        Vector128<int> greater = Sse2.CompareGreaterThan(x, y); // where x > y, take y
        return Sse2.Or(Sse2.And(greater, y), Sse2.AndNot(greater, x));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<int> Max(Vector128<int> x, Vector128<int> y)
    {
        if (Neon)
            return AdvSimd.Max(x, y);
        Vector128<int> greater = Sse2.CompareGreaterThan(x, y); // where x > y, keep x
        return Sse2.Or(Sse2.And(greater, x), Sse2.AndNot(greater, y));
    }
}
