// Example: equality, hash codes, order and printing as .NET 11 has them:
// NaN hash codes, Nullable<T>'s methods, tuples, structs compared field by
// field, and Comparer<object>.Default.
// Exit code = number of failed checks.
// Build: ./build.sh Equality

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace EqualitySample;

// Structs compared field by field: their bytes don't decide equality.
public struct WithDouble { public double V; }
public struct WithName { public string Name; public int N; }
public struct WithInner { public WithName Inner; public float X; }
public struct Gapped { public byte B; public int I; }
public struct ByLastDigit
{
    public int A;
    public override bool Equals(object? obj) => obj is ByLastDigit other && other.A % 10 == A % 10;
    public override int GetHashCode() => A % 10;
}

public struct WithNullable { public double? X; }
public struct Pair { public int A, B; }
public struct OwnHashOnly
{
    public int A;
    public override int GetHashCode() => 42;
}

// Too big to copy onto a small stack: its own Equals is called on a copy
// made elsewhere.
public struct Wide
{
    public long A0, A1, A2, A3, A4, A5, A6, A7, A8, A9, A10, A11, A12, A13, A14, A15;
    public string Name;
    public override bool Equals(object? obj) => obj is Wide other && other.Name == Name && other.A15 == A15;
    public override int GetHashCode() => Name.Length;
}

public class Unordered { }

public sealed class EqualKey
{
    public int Calls;
    public override bool Equals(object? obj) { Calls++; return obj is EqualKey; }
    public override int GetHashCode() { Calls++; return 42; }
}

// Keys whose fields are zerocore's and lib's own structs with their own
// Equals(object), which keep nothing: compared without allocating.
public struct Body { public System.Numerics.Vector2 Pos; public int Id; }
public struct Node { public int Number; }
public struct Edge { public Ptr<Node> A; public Ptr<Node> B; }

// Fields of zerocore's own types that override Equals(object).
public struct Stamped { public decimal Amount; public DateTime At; public string Note; }

// Keeps what its Equals is handed: that must be a real object, not a copy on
// a stack frame that's gone when Equals returns.
public struct Keeper
{
    public int A;
    public static object? Kept;

    public override bool Equals(object? obj)
    {
        Kept = obj;
        return obj is Keeper other && other.A == A;
    }

    public override int GetHashCode() => A;
}

// A long and a double, read by its own methods from its boxed copies (8-byte
// aligned on 32-bit targets too).
public struct Measured
{
    public double V;
    public long L;
    public override bool Equals(object? obj) => obj is Measured other && other.V == V && other.L == L;
    public override int GetHashCode() => (int)L ^ (int)V;
}

// Ordered only through the non-generic IComparable.
public class Rank : IComparable
{
    public int V;
    public int CompareTo(object? obj) => obj is null ? 1 : V.CompareTo(((Rank)obj).V);
}

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Console.WriteLine((s_sectionFailures == 0 ? "PASS " : "FAIL ") + section + " (" + s_sectionChecks + " checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine("  FAIL: " + name);
        }
    }

    // Hide values from the optimizer, which would otherwise work the checks
    // out at build time and never run the code being tested.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static double Opaque(double value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static float Opaque(float value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Opaque(int value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string Opaque(string value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int? Opaque(int? value) => value;

    static string Show<T>(T value) => value?.ToString() ?? "";

    // Fills the stack below the caller with junk, as later calls would.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Clobber(int depth)
    {
        Span<byte> junk = stackalloc byte[256];
        junk.Fill(0xA5);
        return depth == 0 ? junk[3] : Clobber(depth - 1) + junk[depth];
    }

    static int Main()
    {
        double positiveNaN = BitConverter.Int64BitsToDouble(Opaque(0x7FF8) * 0x1000000000000L);
        float positiveNaNf = BitConverter.Int32BitsToSingle(Opaque(0x7FC0) << 16);
        Check("every NaN hashes alike",
            double.NaN.GetHashCode() == 2146435072
            && positiveNaN.GetHashCode() == 2146435072
            && float.NaN.GetHashCode() == 2139095040
            && positiveNaNf.GetHashCode() == 2139095040);
        Check("and so do 0 and -0",
            Opaque(0.0).GetHashCode() == 0 && (-Opaque(0.0)).GetHashCode() == 0
            && (-Opaque(0f)).GetHashCode() == 0
            && Opaque(1.5).GetHashCode() == 1073217536
            && Opaque(1.5f).GetHashCode() == 1069547520);
        var byDouble = new Dictionary<double, int> { { double.NaN, 1 } };
        Check("a NaN key finds a NaN with other bits", byDouble.ContainsKey(positiveNaN));
        Section("NaN hash codes");

        var identity = ReferenceEqualityComparer.Instance;
        var key1 = new EqualKey();
        var key2 = new EqualKey();
        Check("singleton", ReferenceEquals(identity, ReferenceEqualityComparer.Instance));
        Check("null identity", identity.Equals(null, null) && !identity.Equals(new object(), null)
            && identity.GetHashCode(null!) == 0 && RuntimeHelpers.GetHashCode(null) == 0);
        Check("identity", identity.Equals(key1, key1) && !identity.Equals(key1, key2));
        System.Collections.IEqualityComparer untyped = identity;
        Check("untyped comparer", !untyped.Equals(key1, key2)
            && untyped.GetHashCode(key1) == RuntimeHelpers.GetHashCode(key1));
        var keys = new Dictionary<EqualKey, int>(identity) { { key1, 1 }, { key2, 2 } };
        Check("distinct dictionary keys", keys.Count == 2 && keys[key1] == 1 && keys[key2] == 2);
        Check("no virtual equality or hash calls", key1.Calls == 0 && key2.Calls == 0);
        Section("reference equality");

        int? some = Opaque((int?)5), none = Opaque((int?)null);
        Check("Nullable.ToString", some.ToString() == "5" && none.ToString() == "");
        Check("Nullable.GetHashCode",
            none.GetHashCode() == 0 && some.GetHashCode() == 5.GetHashCode());
        Check("Nullable.Equals",
            none.Equals(null) && some.Equals(5) && !some.Equals(null) && !some.Equals(5L));
        Check("and in generic code", Show(some) == "5" && Show(none) == "");
        Pair? pair = new Pair { A = Opaque(1), B = 2 };
        object samePair = new Pair { A = 1, B = 2 };
        long before = GC.GetTotalAllocatedBytes();
        bool nullableCalls = pair.Equals(samePair) && pair.GetHashCode() == pair.GetHashCode();
        bool nullableAllocated = GC.GetTotalAllocatedBytes() != before;
#if ZERO_DOTNET
        nullableAllocated = false; // .NET boxes the value here
#endif
        Check("Equals and GetHashCode without allocating", nullableCalls && !nullableAllocated);
        Section("Nullable methods");

        string a = new string('a', Opaque(3)), b = new string('a', Opaque(3));
        var byTuple = new Dictionary<(string, int), int> { { (a, 1), 5 } };
        Check("a tuple key with an equal string at another address",
            byTuple.ContainsKey((b, 1)) && new HashSet<(string, int)> { (a, 1) }.Contains((b, 1)));
        Check("tuple equality and hash",
            EqualityComparer<(string, int)>.Default.Equals((a, 1), (b, 1))
            && (a, 1).GetHashCode() == (b, 1).GetHashCode()
            && (a, 1).Equals((object)(b, 1)) && !(a, 1).Equals((object)1));
        Check("tuples print as in .NET",
            (1, Opaque(2)).ToString() == "(1, 2)"
            && (1, "x", (string?)null).ToString() == "(1, x, )"
            && (1, 2, 3, 4, 5, 6, 7, 8, Opaque(9)).ToString() == "(1, 2, 3, 4, 5, 6, 7, 8, 9)"
            && new ValueTuple<int>(Opaque(1)).ToString() == "(1)");
        var eight = (1, 2, 3, 4, 5, 6, 7, a);
        Check("eight items and more", eight.Equals((1, 2, 3, 4, 5, 6, 7, b)) && !eight.Equals((1, 2, 3, 4, 5, 6, 7, "b")));
        Check("tuples order item by item",
            (1, Opaque(2)).CompareTo((1, 3)) < 0
            && Comparer<(int, string)>.Default.Compare((1, "b"), (1, Opaque("a"))) > 0);
        var pairs = new List<(int, string)> { (2, "b"), (1, "z"), (2, "a") };
        pairs.Sort();
        Check("and sort", pairs[0] == (1, "z") && pairs[1] == (2, "a") && pairs[2] == (2, "b"));
        var odd = new ValueTuple<int, int, int, int, int, int, int, int>();
        odd.Item1 = Opaque(1);
        odd.Rest = 9;
        Check("an eighth item that isn't a tuple prints whole", odd.ToString() == "(1, 0, 0, 0, 0, 0, 0, 9)");
        Check("boxed tuples order, through IComparable",
            Comparer<object>.Default.Compare((1, 2), (1, Opaque(3))) < 0
            && ((IComparable)(object)(1, Opaque(2))).CompareTo(null) > 0);
        before = GC.GetTotalAllocatedBytes();
        int eightLength = 0;
        for (int i = 0; i < 100; i++)
        {
            var eightStrings = (a, b, a, b, a, b, a, Opaque("z"));
            eightLength += eightStrings.Rest.Item1.Length;
        }
        Check("eight strings in a tuple, without allocating",
            eightLength == 100 && GC.GetTotalAllocatedBytes() == before);
        Section("tuples");

        var doubles = EqualityComparer<WithDouble>.Default;
        var zero = new WithDouble { V = 0.0 };
        var negativeZero = new WithDouble { V = -Opaque(0.0) };
        Check("a double field: 0.0 equals -0.0",
            doubles.Equals(zero, negativeZero) && zero.Equals(negativeZero)
            && doubles.GetHashCode(zero) == doubles.GetHashCode(negativeZero)
            && new HashSet<WithDouble> { zero, negativeZero }.Count == 1);
        Check("and NaN equals NaN",
            new WithDouble { V = double.NaN }.Equals(new WithDouble { V = positiveNaN })
            && doubles.Equals(new WithDouble { V = double.NaN }, new WithDouble { V = positiveNaN }));
        var named = EqualityComparer<WithName>.Default;
        Check("a string field compares by Equals",
            named.Equals(new WithName { Name = a, N = 1 }, new WithName { Name = b, N = 1 })
            && !named.Equals(new WithName { Name = a, N = 1 }, new WithName { Name = b, N = 2 })
            && named.GetHashCode(new WithName { Name = a }) == named.GetHashCode(new WithName { Name = b })
            && new WithName { Name = a }.Equals(new WithName { Name = b }));
        Check("and in a nested struct",
            EqualityComparer<WithInner>.Default.Equals(
                new WithInner { Inner = new WithName { Name = a } },
                new WithInner { Inner = new WithName { Name = b }, X = -Opaque(0f) }));
        Check("a gap between fields doesn't count",
            EqualityComparer<Gapped>.Default.Equals(new Gapped { B = 1, I = 2 }, new Gapped { B = 1, I = Opaque(2) }));
        var nullables = EqualityComparer<WithNullable>.Default;
        Check("a Nullable field compares its value by its rules",
            nullables.Equals(new WithNullable { X = 0.0 }, new WithNullable { X = -Opaque(0.0) })
            && nullables.GetHashCode(new WithNullable { X = 0.0 }) == nullables.GetHashCode(new WithNullable { X = -Opaque(0.0) })
            && nullables.Equals(new WithNullable(), new WithNullable { X = null })
            && !nullables.Equals(new WithNullable(), new WithNullable { X = Opaque(0.0) }));
        Check("a struct's own GetHashCode, without its own Equals",
            EqualityComparer<OwnHashOnly>.Default.GetHashCode(new OwnHashOnly { A = Opaque(1) }) == 42);
        var wide = EqualityComparer<Wide>.Default;
        Check("a big struct's own Equals and GetHashCode",
            wide.Equals(new Wide { Name = a, A15 = 1 }, new Wide { Name = b, A15 = Opaque(1) })
            && !wide.Equals(new Wide { Name = a, A15 = 1 }, new Wide { Name = b, A15 = Opaque(2) })
            && wide.GetHashCode(new Wide { Name = a }) == 3);
        var kept = new Dictionary<Keeper, int> { { new Keeper { A = 1 }, 1 } };
        bool found = kept.ContainsKey(new Keeper { A = Opaque(1) });
        Clobber(Opaque(8));
        Check("what a struct's Equals keeps outlives the call",
            found && Keeper.Kept is Keeper keeper && keeper.A == 1);
        var measured = new Dictionary<Measured, int> { { new Measured { V = 1.5, L = 1L << 40 }, 7 } };
        Check("a struct with a long and a double, by its own methods",
            measured.TryGetValue(new Measured { V = Opaque(1.5), L = 1L << 40 }, out int seven) && seven == 7);
        var stamps = EqualityComparer<Stamped>.Default;
        var stamp = new Stamped { Amount = 1.5m, At = new DateTime(2026, 12, 2), Note = a };
        var sameStamp = new Stamped { Amount = 1.50m, At = new DateTime(2026, 12, Opaque(2)), Note = b };
        before = GC.GetTotalAllocatedBytes();
        bool stampsEqual = true;
        for (int i = 0; i < 1000; i++)
            stampsEqual &= stamps.Equals(stamp, sameStamp) && stamps.GetHashCode(stamp) == stamps.GetHashCode(sameStamp);
        bool stampsAllocated = GC.GetTotalAllocatedBytes() != before;
#if ZERO_DOTNET
        stampsAllocated = false; // .NET boxes the decimal and the DateTime
#endif
        Check("decimal and DateTime fields, 1000 times without allocating", stampsEqual && !stampsAllocated);
        var bodies = new Dictionary<Body, int> { { new Body { Pos = new System.Numerics.Vector2(1, 2), Id = 3 }, 4 } };
        Arena nodes = Arena.Create(256);
        Ptr<Node> from = nodes.New(new Node { Number = 1 }), to = nodes.New(new Node { Number = 2 });
        var edges = new Dictionary<Edge, int> { { new Edge { A = from, B = to }, 5 } };
        var body = new Body { Pos = new System.Numerics.Vector2(Opaque(1f), 2), Id = 3 };
        var edge = new Edge { A = from, B = to };
        before = GC.GetTotalAllocatedBytes();
        int foundKeys = 0;
        for (int i = 0; i < 1000; i++)
        {
            if (bodies.ContainsKey(body) && edges.ContainsKey(edge))
                foundKeys++;
        }
        bool keysAllocated = GC.GetTotalAllocatedBytes() != before;
#if ZERO_DOTNET
        keysAllocated = false; // .NET boxes the fields
#endif
        Check("Vector2 and Ptr<T> fields in keys, 1000 lookups without allocating", foundKeys == 1000 && !keysAllocated);
        unsafe { nodes.Destroy(); } // SAFETY: the Ptrs into it aren't used after this
        before = GC.GetTotalAllocatedBytes();
        bool compared = doubles.Equals(zero, negativeZero)
            && named.Equals(new WithName { Name = a }, new WithName { Name = b })
            && named.GetHashCode(new WithName { Name = a }) != 0;
        bool allocated = GC.GetTotalAllocatedBytes() != before;
#if ZERO_DOTNET
        allocated = false; // .NET boxes both sides here
#endif
        Check("field by field without allocating", compared && !allocated);
        Check("KeyValuePair compares its key and value by their Equals",
            EqualityComparer<KeyValuePair<string, int>>.Default.Equals(new(a, 1), new(b, 1))
            && !EqualityComparer<KeyValuePair<string, int>>.Default.Equals(new(a, 1), new(b, 2))
            && new KeyValuePair<string, int>(a, 1).Equals(new KeyValuePair<string, int>(b, 1)));
        Check("a struct's own Equals and GetHashCode are used",
            EqualityComparer<ByLastDigit>.Default.Equals(new ByLastDigit { A = 1 }, new ByLastDigit { A = Opaque(11) })
            && EqualityComparer<ByLastDigit>.Default.GetHashCode(new ByLastDigit { A = Opaque(11) }) == 1);
        Section("struct equality");

        var objects = Comparer<object>.Default;
        Check("Comparer<object> uses IComparable",
            objects.Compare(1, Opaque(2)) < 0 && objects.Compare("b", Opaque("a")) > 0
            && objects.Compare(null, 1) < 0 && objects.Compare(1, null) > 0);
        var boxed = new List<object> { 3, 1, Opaque(2) };
        boxed.Sort();
        Check("a List<object> of numbers sorts", (int)boxed[0] == 1 && (int)boxed[1] == 2 && (int)boxed[2] == 3);
        var ranks = new List<Rank> { new Rank { V = 2 }, new Rank { V = Opaque(1) } };
        ranks.Sort();
        Check("a class with only IComparable sorts", ranks[0].V == 1);
        var unordered = new Unordered();
        Check("an object without IComparable equals itself", objects.Compare(unordered, unordered) == 0);
        Section("Comparer<object>");

        Console.WriteLine(s_failures == 0 ? "All checks passed." : s_failures + " checks failed.");
        return s_failures;
    }
}
