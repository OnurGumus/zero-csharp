// NativeAOT-LLVM emits unboxing stubs for the boxed struct enumerators
// and the two implementations of ITransform. Keep both possible receivers
// at each call site so a direct call cannot hide a broken stub.
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace UnboxingSample;

interface ITransform
{
    long Apply(double x, long y, float z);
}

struct Add : ITransform
{
    public long Bias;
    public long Apply(double x, long y, float z) => Bias + (long)(x * 4) + y + (long)(z * 2);
}

struct Subtract : ITransform
{
    public long Apply(double x, long y, float z) => y - (long)(x * 4) - (long)(z * 2);
}

public static class Program
{
    static IEnumerable<T> Single<T>(T value) { yield return value; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static T? Read<T>(IEnumerable<T> source)
    {
        using IEnumerator<T> e = source.GetEnumerator();
        return e.MoveNext() ? e.Current : default;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static long Call(ITransform transform) => transform.Apply(1.25, 0x100000001L, -1.5f);

    public static int Main()
    {
        if (Read(new List<double> { -2.75 }) != -2.75 || Read(Single(1.5)) != 1.5) return 1;
        if (Read(new List<long> { 0x100000001L }) != 0x100000001L || Read(Single(-1L)) != -1L) return 2;
        if (Read(new List<float> { 1.25f }) != 1.25f || Read(Single(-2.5f)) != -2.5f) return 3;
        if (Read(new List<decimal> { 1.25m }) != 1.25m || Read(Single(-2m)) != -2m) return 4;
        if (Call(new Add { Bias = 7 }) != 0x10000000aL || Call(new Subtract()) != 0xffffffffL) return 5;
        return 0;
    }
}
