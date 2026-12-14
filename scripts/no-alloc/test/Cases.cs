// What scripts/no-alloc must report, and what it must let through:
// `check.sh --self-test` checks this file's reports against expected.txt.
// Each method is one case; the bad ones are bugs on purpose.

using System;
using System.Threading;
using Hardware;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
sealed class NoAllocAttribute : Attribute { }

[AttributeUsage(AttributeTargets.Method)]
sealed class NoLockAttribute : Attribute { }

[AttributeUsage(AttributeTargets.Method)]
sealed class AllocatesOnceAttribute : Attribute { }

public class Base { public int Id() => 1; }

enum Line { First }

struct Pair
{
    public int A, B;
    public Pair(int a, int b) { A = a; B = b; }
}

public static class Cases
{
    static object? s_gate; // (no initializer: no static constructor of Cases)
    static int s_count;

    // ---- Precision: what looks like an allocation and isn't ----

    // Fine: `default(T) is int` boxes only to test, which is folded away.
    [NoAlloc] public static int TestsType<T>() => default(T) is int ? 1 : 0;

    // Bad: the box is kept and used.
    [NoAlloc] public static int KeepsBox<T>(T value) where T : struct => value is IComparable c ? c.CompareTo(null) : 0;

    // Fine: boxing a T that is always a class is the reference itself.
    [NoAlloc] public static int CallsOnClass<T>(T value) where T : Base => value.Id();

    // Fine: the message is built over several blocks, all of them on the
    // way to the throw.
    [NoAlloc] public static void ThrowsWithMessage(int x)
    {
        if (x == 0)
            return;
        string m = "bad " + x.ToString();
        throw new InvalidOperationException(x > 5 ? m : "small");
    }

    // Fine: unboxing what was just boxed, and testing without keeping.
    [NoAlloc] public static int Unboxes<T>(T value) where T : struct => value is int i ? i : (int)(object)value;
    [NoAlloc] public static bool TestsOnly<T>(T value) where T : struct { bool b = value is int; return b; }

    // Bad: unbox.any to a T that may be a class (object) keeps the box.
    [NoAlloc] public static T BoxAs<T>(int x) => (T)(object)x;

    // Fine: a T constrained to a class from another assembly.
    [NoAlloc] public static object ExceptionAsObject<T>(T value) where T : Exception => value;

    // Fine: a T that is a class (the class constraint).
    [NoAlloc] public static bool IsNull<T>(T value) where T : class => value is null;

    // Bad: this block reaches a throw and a return, so it runs on the way
    // to a return too.
    [NoAlloc] public static int AllocatesBeforeBranch(int x)
    {
        var a = new int[x];
        if (a.Length > 3)
            throw new InvalidOperationException();
        return a.Length;
    }

    // Bad: a never-returning call that is a loop, not a throw.
    [NoAlloc] public static void AllocatesBeforeLoop(int x)
    {
        var a = new int[x];
        if (x > 1)
            s_count = a.Length;
        Spin();
    }
    static void Spin() { while (true) s_count++; }

    // Bad: the block ends in a throw, but the call before it may loop
    // forever, so the allocation runs on the way to the loop.
    [NoAlloc] public static void AllocatesBeforeLoopThenThrow(int x)
    {
        var a = new int[x];
        if (x > 1)
            s_count = a.Length;
        Spin();
        throw new InvalidOperationException();
    }

    // Bad: the blocks before the try only lead to a throw the method
    // catches, and then it goes on.
    [NoAlloc] public static int AllocatesBeforeCaughtThrow(int x)
    {
        s_gate = new object();
        if (x > 1)
            s_count = x;
        try
        {
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException)
        {
            return 1;
        }
    }

    // Bad: the method catches its own throw and goes on.
    [NoAlloc] public static int AllocatesInCatchingTry(int x)
    {
        try
        {
            if (x > 0)
                s_gate = new object();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException)
        {
            return 1;
        }
    }

    // Bad: the same in one block, the try's start being no block's.
    [NoAlloc] public static int AllocatesJustBeforeCaughtThrow()
    {
        s_gate = new object();
        try
        {
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException)
        {
            return 1;
        }
    }

    // Allocates on its first use only: a cache, and a static constructor.
    static object? s_cache;
    [AllocatesOnce] static object Cached() => s_cache ??= new object();
    [NoAlloc] public static int UsesCache() => Cached() != null ? 1 : 0;

    // Bad: the mark doesn't cover a delegate it calls, which may allocate
    // each time.
    static Func<object>? s_factory;
    [AllocatesOnce] static object CachedThrough() => s_cache ??= s_factory!();
    [NoAlloc] public static int UsesCacheThrough() => CachedThrough() != null ? 1 : 0;

    [NoAlloc] public static object MakesObject() => new object();

    [NoAlloc] public static int MakesArrayInHelper() => Helper().Length;
    static int[] Helper() => new int[4];

    [NoAlloc] public static object Boxes(int x) => x;

    [NoLock] public static void TakesLock() { lock (s_gate!) s_count++; }

    [NoAlloc] public static int CallsDelegate(Func<int> f) => f();

    // Fine: a struct, Interlocked, Volatile, and a span's bounds check,
    // whose failure in a handler makes no exception (issue #450).
    [NoAlloc, NoLock]
    public static int Fine(int x)
    {
        var pair = new Pair(x, 2);
        Interlocked.Increment(ref s_count);
        ReadOnlySpan<byte> table = [1, 2, 3];
        return pair.A + pair.B + Volatile.Read(ref s_count) + table[x & 3];
    }

    // An interrupt handler: checked as if marked with both.
    public static void Attach()
    {
        unsafe { Interrupts.Attach(Line.First, &OnLine); } // SAFETY: a test case; never run.
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static void OnLine() => s_gate = new object();

    // Attached, and marked with only one of the two: still checked for both.
    public static void AttachMarked()
    {
        unsafe { Interrupts.Attach(Line.First, &OnMarked); } // SAFETY: a test case; never run.
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly, NoAlloc]
    static void OnMarked() { lock (s_gate!) s_count++; }

    // Catch.Run calls a delegate: what it runs can't be seen.
    [NoAlloc] public static bool CatchesThrow() => Catch.Run(Throws) is null;

    static void Throws() => throw new InvalidOperationException();

    // A static constructor runs at the first use of its type.
    [NoAlloc] public static int ReadsTable() => Table.Entries.Length;

    // A throw's path may allocate, but not wait: the program would hang
    // instead of ending.
    [NoLock] public static void FailsLocked(int x)
    {
        if (x < 0)
            FailLocked();
    }

    static void FailLocked()
    {
        lock (s_gate!)
            s_count++;
        throw new InvalidOperationException();
    }

    [System.Runtime.InteropServices.DllImport("libc")]
    static safe extern int usleep(uint microseconds);

    [NoLock] public static int Sleeps() => usleep(10);

    // Bad: Windows' allocators take the heap's lock as malloc does.
    [System.Runtime.InteropServices.DllImport("kernel32")]
    static safe extern nint LocalAlloc(uint flags, nuint bytes);

    [NoAlloc] public static nint AllocatesLocal() => LocalAlloc(0, 16);

    static int s_spin;

    [NoLock] public static void Spins()
    {
        while (Interlocked.CompareExchange(ref s_spin, 1, 0) != 0)
        {
        }
        Volatile.Write(ref s_spin, 0);
    }
}

// A throw's path doesn't count as allocating, but its allocation counts
// as a wait (malloc may hold a lock the interrupted code took).
static class Throwing
{
    [NoAlloc] public static int ThrowsAllocFine(int x) => x >= 0 ? x : throw new ArgumentOutOfRangeException(nameof(x));

    [NoLock] public static int ThrowsMayWait(int x) => x >= 0 ? x : throw new ArgumentOutOfRangeException(nameof(x));

    // The whole block that ends in the throw is its path: the message's
    // string too, not only the exception.
    [NoAlloc] public static int ThrowsWithMessageFine(int x) => x >= 0 ? x : throw new ArgumentOutOfRangeException(nameof(x), "bad " + x.ToString());
}

static class Table
{
    public static readonly int[] Entries = MakeEntries();
    static int[] MakeEntries() => new int[64];
}
