// Example: Catch.Run (lib/Catch.cs), getting back what a `throw` threw.
// Exit code = number of failed checks.
// Build: ./build.sh Catches
//
// A throw inside Catch.Run jumps straight back to it: no catch or finally
// block on the way runs. Run then closes the files and sockets opened inside
// and left open, frees the Arena.Scratch memory of the calls jumped out of,
// runs registered cleanup and puts the object allocator back.

using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Numerics.Tensors;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace CatchesSample;

// Memory<T>'s fields, in its order: a Memory torn by two threads writing it
// at once can hold one value's array with another's start and length.
public struct TornMemory
{
    public byte[] Array;
    public int Index;
    public int Length;
}

// A Dictionary and a HashSet made in an arena with a budget, kept across
// Catch.Runs.
public struct HalfMade
{
    public Arena TableMemory, SetMemory;
    public Dictionary<int, int> Table;
    public HashSet<int> Set;
}

public struct Counter
{
    public int Calls;
    public int Result;
}

// An object scope opened inside a Catch.Run, and kept where the code after
// it can see it.
public ref struct Abandoned
{
    public Arena Frame;
    public Arena.ObjectScope Scope;
}

public static class Program
{
    static int s_failed;

    // Takes many[index..] one inside the other, each left by a finally
    // block, and throws (or returns) inside the last.
    static void HoldAll(object[] many, int index, bool throwAtEnd)
    {
        if (index == many.Length)
        {
            if (throwAtEnd)
                throw new IOException("all held");
            return;
        }
        System.Threading.Monitor.Enter(many[index]);
        try
        {
            HoldAll(many, index + 1, throwAtEnd);
        }
        finally
        {
            System.Threading.Monitor.Exit(many[index]);
        }
    }

    static void Check(bool ok, string what)
    {
        if (ok)
        {
            Console.WriteLine("ok   " + what);
        }
        else
        {
            Console.WriteLine("FAIL " + what);
            s_failed++;
        }
    }

    static readonly int[] Numbers = [1, 2, 3];
    static readonly string[] Words = ["a"];

    // Opaque to the compiler, so the checks happen when the program runs.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Opaque(int value) => value;

    static Exception Make(Func<string, Exception> make) => make("refused");

    static void Refuse(Arena frame)
    {
        Arena.ObjectScope scope;
        unsafe { scope = frame.OpenObjectScope(); } // SAFETY: the exception is used before the Reset
        using (scope)
            throw Make(static text => new InvalidOperationException(text));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static object Boxed(object value) => value;
    [MethodImpl(MethodImplOptions.NoInlining)]
    static object[] Objects() => Words;
    static readonly object[] Things = [null!];
    static readonly string[] NullText = [null!];
    static readonly byte[][] NullBytes = [null!];
    [MethodImpl(MethodImplOptions.NoInlining)]
    static object[] RealObjects() => Things;
    static readonly string[][] WordRows = [null!];
    [MethodImpl(MethodImplOptions.NoInlining)]
    static object[][] Rows() => WordRows;
    static readonly string[] TwoWords = ["a", "b"];
    [MethodImpl(MethodImplOptions.NoInlining)]
    static object[] Pair() => TwoWords;
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int[]? NoNumbers() => null;
    [MethodImpl(MethodImplOptions.NoInlining)]
    static string? NoText() => null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int[] NoItems() => [];
    [MethodImpl(MethodImplOptions.NoInlining)]
    static long[] Longs() => [long.MaxValue, 1, -2];
    static readonly int[] s_amounts = [120, 40];
    static readonly Arena s_arena = Arena.Create();

    static bool IsNoElements(Exception? e) => e is InvalidOperationException && e.Message == "Sequence contains no elements";

    static bool SyntaxError(string pattern, RegexParseError error, int offset)
        => Catch.Run(() => Regex.Create(s_arena, pattern)) is RegexParseException ex
            && ex.Error == error && ex.Offset == offset;

    static bool UnsupportedPattern(string pattern)
        => Catch.Run(() => Regex.Create(s_arena, pattern)) is ArgumentException and not RegexParseException;

    static int s_after;

    // A request that runs over its arena's budget: what it threw.
    static Exception? OverBudget(Arena request)
    {
        Exception? error = Catch.Run(ref request, static (ref Arena a) =>
        {
            // SAFETY: nothing made in the scope is used after the Reset
            unsafe
            {
                using (a.AllocateObjectsHere())
                    Collect(100_000);
            }
        });
        unsafe { request.Reset(); } // SAFETY: nothing from the arena is kept
        return error;
    }

    // A list of count numbers: count * 4 bytes, and more while it grows.
    static int Collect(int count)
    {
        var numbers = new List<int>();
        for (int i = 0; i < count; i++)
            numbers.Add(i);
        return numbers.Count;
    }

    // A throw three calls down: nothing after it, at any level, runs.
    static int Deep(int level, string message)
    {
        if (level == 0)
            throw new InvalidOperationException(message);
        int result = Deep(level - 1, message);
        s_after++;
        return result;
    }

    // docs:copy
    // Copies a file. A failure is one to report and go on from.
    static Exception? Copy(string from, string to) => Catch.Run(() =>
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read);
        using var target = new FileStream(to, FileMode.Create);
        source.CopyTo(target);
    });
    // docs:end

    // docs:retry
    static void Connect(string host)
        => throw new IOException(string.Concat("no answer from ", host));

    // Tries up to limit times. What a failed attempt news, the exception
    // and its message included, goes to the arena, and the Reset after the
    // attempt frees it: nothing else ever would.
    static int Retry(Arena attempts, int limit)
    {
        int failed = 0;
        while (failed < limit)
        {
            Exception? error = Catch.Run(ref attempts, static (ref Arena a) =>
            {
                // SAFETY: nothing made in the scope is used after the Reset
                unsafe
                {
                    using (a.AllocateObjectsHere())
                        Connect("example.org");
                }
            });
            if (error == null)
                break;
            failed++; // error and its Message are the arena's: use them here
            unsafe { attempts.Reset(); } // SAFETY: nothing from it is kept
        }
        return failed;
    }
    // docs:end

    // docs:defer
    static Exception? WithSlot(SemaphoreSlim slots, Action work) =>
        Catch.Run(() =>
        {
            slots.Wait();
            var release = Catch.Defer(() => slots.Release());
            work();
            slots.Release();
            release.Cancel(); // a later throw must not release it again
        });
    // docs:end

    // A callback registered in a Lazy's factory is the Catch.Run's around it.
    static void DeferredInLazy()
    {
        int order = 0;
        object gate = new();
        Exception? error = Catch.Run(() =>
        {
            Catch.Defer(() => order = order * 10 + 1);
            var ready = new Lazy<int>(() =>
            {
                Catch.Defer(() => order = order * 10 + 2);
                return 5;
            });
            order = ready.Value - 5;
            var failing = new Lazy<int>(() =>
            {
                Catch.Defer(() => order = order * 10 + 3);
                lock (gate) throw new InvalidOperationException("no value");
            });
            order += failing.Value;
        });
        Check(error?.Message == "no value" && order == 321, "callbacks from Lazy factories run once, newest first");
        // Locks taken in the factory are left first, as finally would.
        bool held = true, outer = false;
        object kept = new();
        error = Catch.Run(() =>
        {
            Monitor.Enter(kept);
            var failing = new Lazy<int>(() =>
            {
                Catch.Defer(() =>
                {
                    held = Monitor.IsEntered(gate);
                    outer = Monitor.IsEntered(kept);
                });
                lock (gate) throw new InvalidOperationException("no value");
            });
            order = failing.Value;
        });
        Check(error?.Message == "no value" && !held && outer, "a factory's callback runs without the factory's lock");
        if (Monitor.IsEntered(kept)) Monitor.Exit(kept);
        // A file opened by a Catch.Run in a factory, with none around it.
        string path = "catches-lazy.txt";
        var opened = new Lazy<FileStream>(() =>
        {
            FileStream? file = null;
            Catch.Run(() => file = new FileStream(path, FileMode.Create));
            return file!;
        });
        opened.Value.WriteByte(1);
        opened.Value.Dispose();
        Check(File.ReadAllBytes(path).Length == 1, "a file opened in a factory is its owner's");
        File.Delete(path);
        order = 0;
        error = Catch.Run(() =>
        {
            order = new Lazy<int>(() =>
            {
                Catch.Defer(() => order = 100);
                return 7;
            }).Value;
        });
        bool free = Monitor.TryEnter(gate);
        if (free) Monitor.Exit(gate);
        Check(error == null && order == 7 && free, "they are forgotten if nothing fails, and the lock is free");
    }

    static void DeferredCleanup()
    {
        DeferredInLazy();
        var slots = new SemaphoreSlim(1, 1);
        Exception? failure = WithSlot(slots, static () => throw new IOException("send"));
        Check(failure is IOException && slots.CurrentCount == 1
            && WithSlot(slots, static () => { }) == null && slots.CurrentCount == 1,
            "a semaphore slot comes back once after failure or success");
        slots.Dispose();

        if (Catch.TryDefer(static () => { }, out var outside) || outside.Cancel())
            throw new Exception("registration outside a recovery scope");
        int order = 0;
        var original = new IOException("original");
        Catch.Deferred expired = default;
        Exception? error = Catch.Run(() =>
        {
            if (!Catch.TryDefer(() => order = order * 10 + 1, out expired))
                throw new Exception("missing recovery scope");
            Catch.Defer(() =>
            {
                order = order * 10 + 2;
                throw new FormatException("cleanup");
            });
            Catch.Defer(() => order = order * 10 + 3);
            throw original;
        });
        Check(error == original && order == 321 && !expired.Cancel(),
            "deferred cleanup runs newest first and preserves the original throw");

        order = 0;
        bool canceled = false;
        error = Catch.Run(() =>
        {
            Catch.Deferred ticket = Catch.Defer(() => order += 10);
            Catch.Deferred copy = ticket;
            canceled = ticket.Cancel();
            Catch.Defer(() => order++);
            canceled &= !copy.Cancel() && !expired.Cancel();
            throw original;
        });
        Check(error == original && canceled && order == 1 && !default(Catch.Deferred).Cancel(),
            "cancellation is once only even after record reuse");

        order = 0;
        error = Catch.Run(() =>
        {
            Catch.Defer(() => order++);
            Catch.Run(() => expired = Catch.Defer(() => order += 10));
            Catch.Run(() =>
            {
                Catch.Defer(() => order += 100);
                throw original;
            });
            throw original;
        });
        Check(error == original && order == 101 && !expired.Cancel(),
            "nested calls forget successful registrations and unwind only their own");
        Check(Catch.Run(() => Catch.Defer(null!)) is ArgumentNullException
            && Catch.Run(() => Catch.TryDefer(null!, out _))
                is ArgumentNullException { ParamName: "cleanup" },
            "Defer rejects a null callback");

        // A checked arena may be reset as soon as the last registration
        // using it expires, even while the surrounding Run is still active.
        bool checks = Arena.DebugChecks;
        Arena.DebugChecks = true;
        Arena callbacks = Arena.Create(4096);
        Arena.DebugChecks = checks;
        order = 0;
        error = Catch.Run(() =>
        {
            Catch.Deferred ticket;
            unsafe
            {
                // SAFETY: each callback expires before its arena is reset.
                using (callbacks.AllocateObjectsHere())
                    ticket = Catch.Defer(() => order += 100);
                ticket.Cancel();
                callbacks.Reset();
                using (callbacks.AllocateObjectsHere())
                    Catch.Run(() => Catch.Defer(() => order += 10));
                callbacks.Reset();
                using (callbacks.AllocateObjectsHere())
                    Catch.Defer(() => order++);
            }
            throw original;
        });
        unsafe { callbacks.Destroy(); } // SAFETY: the last callback ran.
        Check(error == original && order == 1,
            "cancellation, success and failure let a callback's arena go");

        order = 0;
        error = Catch.RunAsync(async () =>
        {
            Catch.Defer(() => order = order * 10 + 1);
            await Task.Yield();
            Catch.Run(() => Catch.Defer(() => order += 100));
            var registration = Catch.Defer(() => order += 200);
            await Task.Yield();
            registration.Cancel();
            Catch.Defer(() => order = order * 10 + 2);
            throw original;
        }).Result;
        Check(error == original && order == 21,
            "RunAsync keeps registrations across waits and nested calls");

        order = 0;
        var source = new TaskCompletionSource<int>();
        Task<Exception?> pending = Catch.RunAsync(() =>
        {
            Catch.Defer(() => order++);
            return source.Task;
        });
        source.SetException(original);
        Check(pending.Result == original && order == 1,
            "a task factory keeps its cleanup until the returned task finishes");

        // A BCL continuation may run inline on the thread that completes
        // the first task, inside that thread's unrelated Catch.Run.
        order = 0;
        var first = new TaskCompletionSource<int>();
        var second = new TaskCompletionSource<int>();
        pending = Catch.RunAsync(async () =>
        {
            await first.Task.ConfigureAwait(false);
            Catch.Defer(() => order++);
            Catch.Run(() => Catch.Defer(() => order += 10));
            await second.Task.ConfigureAwait(false);
            throw original;
        });
        Exception? other = Task.Run(() => Catch.Run(() => first.SetResult(1))).Result;
        second.SetResult(2);
        Check(other == null && pending.Result == original && order == 1,
            "an inline continuation keeps its own cleanup across two waits");
    }

    public static int Main()
    {
        // The first scratch allocation must release its arena if the
        // thread record doesn't fit. A later attempt can try again.
        Arena.LeakChecks = true;
        Arena.ScratchMaxCapacity = 1;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Exception? failure = Catch.Run(static () => Arena.Scratch(static s => { }));
            if (!(failure is OutOfMemoryException))
                Environment.FailFast("expected scratch initialization to fail");
            Arena.AssertNoLeaks();
        }
        Arena.ScratchMaxCapacity = 0;
        Arena.LeakChecks = false;

        // Nothing thrown: null.
        int ran = 0;
        Check(Catch.Run(() => ran++) == null && ran == 1, "a callback that returns gives null");
        DeferredCleanup();

        // A throw deep down comes back here, and nothing in between runs.
        s_after = 0;
        Exception? e = Catch.Run(() => Deep(3, "deep"));
        Check(e is InvalidOperationException && e.Message == "deep" && s_after == 0,
            "a throw three calls down comes back, skipping the rest of each call");

        // Rethrown, it goes to the next Catch.Run out.
        Exception? inner = null;
        Exception? outer = Catch.Run(() =>
        {
            inner = Catch.Run(() => throw new ArgumentException("first"));
            throw inner!;
        });
        Check(inner is ArgumentException && outer == inner, "rethrown, an exception goes to the Catch.Run around");

        // The inner one catches; the outer sees nothing.
        outer = Catch.Run(() => { inner = Catch.Run(() => throw new FormatException("x")); });
        Check(inner is FormatException && outer == null, "an inner Catch.Run keeps its exception from the outer");

        // A comparison that moves the list to a bigger array, then throws:
        // the throw comes back here, and the list sorts again afterwards.
        var list = new List<int> { 4, 3, 2, 1 };
        e = Catch.Run(() => list.Sort((x, y) =>
        {
            if (list.Count == list.Capacity)
            {
                list.Add(0);
                throw new FormatException("no order");
            }
            return x.CompareTo(y);
        }));
        list.Sort();
        Check(e != null && list.Count == 5 && list[0] == 0 && list[4] == 4, "a throw out of a Sort's comparison leaves the list usable");

        // throw null throws a NullReferenceException, as in .NET.
        e = Catch.Run(static () => throw null!);
        Check(e is NullReferenceException, "throw null throws a NullReferenceException");

        // .NET's argument checks, with its messages.
        string empty = "";
        e = Catch.Run(() => ArgumentException.ThrowIfNullOrEmpty(empty));
        Check(e is ArgumentException && e is not ArgumentNullException && e.Message == "The value cannot be an empty string. (Parameter 'empty')",
            "ArgumentException.ThrowIfNullOrEmpty");
        int big = 5;
        e = Catch.Run(() => ArgumentOutOfRangeException.ThrowIfGreaterThan(big, 3));
        Check(e is ArgumentOutOfRangeException && e.Message == "big ('5') must be less than or equal to '3'. (Parameter 'big')" + Environment.NewLine + "Actual value was 5.",
            "ArgumentOutOfRangeException.ThrowIfGreaterThan");

        // What the compiler's own checks throw: .NET's exception types. (The
        // message is zero mode's short line, not .NET's wording.)
        e = Catch.Run(static () => Numbers[Opaque(3)]++);
        Check(e is IndexOutOfRangeException, "an index past an array's end throws IndexOutOfRangeException");
        e = Catch.Run(static () => { Words[Opaque(-1)] = "x"; });
        Check(e is IndexOutOfRangeException, "and so does one before a string[]'s start");
        e = Catch.Run(static () => { Span<int> span = Numbers; span[Opaque(3)]++; });
        Check(e is IndexOutOfRangeException, "and one past a Span's end");
        e = Catch.Run(static () => { ReadOnlySpan<int> span = Numbers; Numbers[0] = span[Opaque(-1)]; });
        Check(e is IndexOutOfRangeException, "and one before a ReadOnlySpan's start");
        e = Catch.Run(static () => { Span<int> span = Numbers; Numbers[0] = span.Slice(Opaque(2), 2)[0]; });
        Check(e is ArgumentOutOfRangeException, "a slice past a Span's end throws ArgumentOutOfRangeException");
        e = Catch.Run(static () => { ReadOnlySpan<int> span = Numbers; Numbers[0] = span[Opaque(4)..][0]; });
        Check(e is ArgumentOutOfRangeException, "and so does a range past a ReadOnlySpan's end");
        e = Catch.Run(static () => { Numbers[0] = new Span<int>(Numbers, Opaque(1), 3)[0]; });
        Check(e is ArgumentOutOfRangeException, "and a Span made over more than its array");
        e = Catch.Run(static () =>
        {
            TornMemory torn = new() { Array = new byte[Opaque(10)], Index = 900, Length = 100 };
            // SAFETY: TornMemory has Memory<byte>'s layout; the span is only measured.
            unsafe { Numbers[0] = Unsafe.As<TornMemory, Memory<byte>>(ref torn).Span.Length; }
        });
        Check(e is ArgumentOutOfRangeException, "and the Span of a torn Memory whose range is past its array");
        e = Catch.Run(static () => { Numbers[0] = Numbers[1..Opaque(4)][0]; });
        Check(e is ArgumentOutOfRangeException, "and a range past an array's end");
        e = Catch.Run(static () => { ReadOnlySpan<int> all = Numbers; all.CopyTo(stackalloc int[Opaque(2)]); });
        Check(e is ArgumentException, "a CopyTo into a shorter span throws ArgumentException");
        e = Catch.Run(static () => { Numbers[0] = NoNumbers()![0..1].Length; });
        Check(e is ArgumentNullException, "a range of a null array throws ArgumentNullException");

        e = Catch.Run(static () => { Numbers[0] = "abc"[Opaque(3)]; });
        Check(e is IndexOutOfRangeException, "string index past the end throws IndexOutOfRangeException");
        e = Catch.Run(static () => { Numbers[0] = "abc"[Opaque(-1)]; });
        Check(e is IndexOutOfRangeException, "string index before the start throws IndexOutOfRangeException");
        e = Catch.Run(static () => { Numbers[0] = "abc".Substring(Opaque(4)).Length; });
        Check(e is ArgumentOutOfRangeException, "Substring start past the end throws ArgumentOutOfRangeException");
        e = Catch.Run(static () => { Numbers[0] = "abc"[Opaque(2)..1].Length; });
        Check(e is ArgumentOutOfRangeException, "a reversed string range throws ArgumentOutOfRangeException");
        e = Catch.Run(static () => { Numbers[0] = new string((char[])null!, 0, 0).Length; });
        Check(e is ArgumentNullException, "new string with a range on a null array throws ArgumentNullException");
        e = Catch.Run(static () => { Numbers[0] = new string(new[] { 'a' }, Opaque(1), 1).Length; });
        Check(e is ArgumentOutOfRangeException, "new string with an array range past the end throws ArgumentOutOfRangeException");
        e = Catch.Run(static () => { Numbers[0] = new string('a', Opaque(-1)).Length; });
        Check(e is ArgumentOutOfRangeException, "new string with a negative count throws ArgumentOutOfRangeException");
        e = Catch.Run(static () => { Numbers[0] = new Index(Opaque(-1)).Value; });
        Check(e is ArgumentOutOfRangeException, "Index with a negative value throws ArgumentOutOfRangeException");
        // Interlocked's generic methods take a reference type, a primitive type
        // or an enum, as .NET 9 and later: another struct throws.
        e = Catch.Run(static () => { Counter c = default; Interlocked.Exchange(ref c, new Counter { Calls = 1 }); });
        Check(e is NotSupportedException, "Interlocked.Exchange of a plain struct throws NotSupportedException");
        e = Catch.Run(static () => { (string, int) p = default; Interlocked.CompareExchange(ref p, ("a", 1), p); });
        Check(e is NotSupportedException, "and so does CompareExchange of a struct holding a reference");
        e = Catch.Run(static () => { (string, int)? n = default; Interlocked.Exchange(ref n, ("a", 1)); });
        Check(e is NotSupportedException, "and Exchange of a Nullable of one");
        e = Catch.Run(static () => { (string, int)? n = default; Interlocked.CompareExchange(ref n, ("a", 1), null); });
        Check(e is NotSupportedException, "and CompareExchange of a Nullable of one");
        e = Catch.Run(static () => { float f = 1; Interlocked.And(ref f, 2f); });
        Check(e is NotSupportedException, "Interlocked.And of a float throws NotSupportedException");
#if !ZERO_DOTNET
        // A short at 7 past an 8-byte boundary: no CompareExchange here can
        // reach both its bytes at once (#459). Not on .NET, whose answer
        // depends on the processor: x64 changes it with one split-locked
        // instruction, ARM64 throws as zero mode does.
        e = Catch.Run(static () =>
        {
            unsafe
            {
                // An 8-aligned spot made by hand: a 32-bit target's stack may
                // only be 4-aligned.
                byte* bytes = stackalloc byte[24];
                byte* aligned = (byte*)(((nuint)bytes + 7) & ~(nuint)7);
                // SAFETY: bytes 7 and 8 past aligned, inside the 24 above.
                Interlocked.Exchange(ref *(short*)(aligned + 7), 1);
            }
        });
        Check(e is DataMisalignedException, "Interlocked on a short across 8-byte words throws DataMisalignedException");
#endif

        InvalidInputs();

        // Null arguments, as .NET.
        e = Catch.Run(static () => { Numbers[0] = Convert.FromHexString(NoText()!).Length; });
        Check(e is ArgumentNullException, "Convert.FromHexString(null) throws ArgumentNullException");
        e = Catch.Run(static () => { Numbers[0] = Convert.FromBase64String(NoText()!).Length; });
        Check(e is ArgumentNullException, "and so does Convert.FromBase64String(null)");
        e = Catch.Run(static () => { Words[0] = Environment.GetEnvironmentVariable(NoText()!)!; });
        Check(e is ArgumentNullException, "and Environment.GetEnvironmentVariable(null)");
        e = Catch.Run(static () => { Numbers[0] = Comparer<int>.Create(null!).Compare(1, 2); });
        Check(e is ArgumentNullException, "and Comparer.Create(null)");
        e = Catch.Run(static () => { Numbers[0] = Comparer<object>.Default.Compare(Boxed(new object()), new object()); });
        Check(e is ArgumentException && e.Message == "At least one object must implement IComparable.",
            "Comparer<object> on two objects without IComparable throws ArgumentException");
        e = Catch.Run(static () => { Numbers[0] = new ValueTuple<int, int, int, int, int, int, int, int>(1, 2, 3, 4, 5, 6, 7, Opaque(8)).Item1; });
        Check(e is ArgumentException, "an eight-item ValueTuple whose Rest isn't a tuple throws ArgumentException");
        e = Catch.Run(static () => { Numbers[0] = ((IComparable)(object)(1, Opaque(2))).CompareTo(Boxed("x")); });
        Check(e is ArgumentException, "and so does comparing a tuple with something else");
        e = Catch.Run(static () => { Objects()[0] = Opaque(1); });
        Check(e is ArrayTypeMismatchException, "an int stored in a string[] seen as object[] throws ArrayTypeMismatchException");
        e = Catch.Run(static () => { IList<object> list = Objects(); list[0] = Opaque(1); });
        Check(e is ArrayTypeMismatchException, "an int stored through IList<object> into a string[] throws ArrayTypeMismatchException");
        e = Catch.Run(static () => { ICollection<object> source = new string[1]; source.CopyTo(new Exception[1], 0); });
        Check(e is ArrayTypeMismatchException, "copying unrelated array types through ICollection<object> rejects even null elements");
        e = Catch.Run(static () => { Rows()[0] = (object[])Boxed(Things); });
        Check(e is ArrayTypeMismatchException, "and so does an object[] stored in a string[][] seen as object[][]");

        // A Span or Memory over an array can store into it with no check
        // per element, so making one over a string[] seen as object[] throws
        // at once, as .NET does. A ReadOnlySpan can't store: it's fine.
        e = Catch.Run(static () => { Span<object> s = Objects(); s[0] = Boxed(1); });
        Check(e is ArrayTypeMismatchException, "a Span<object> over a string[] throws ArrayTypeMismatchException");
        e = Catch.Run(static () => { new Span<object>(Objects(), 0, 1)[0] = Boxed(1); });
        Check(e is ArrayTypeMismatchException, "and so does one over part of it");
        e = Catch.Run(static () => { new Memory<object>(Objects()).Span[0] = Boxed(1); });
        Check(e is ArrayTypeMismatchException, "and a Memory<object> over it");
        e = Catch.Run(static () => { new Memory<object>(Objects(), 0, 1).Span[0] = Boxed(1); });
        Check(e is ArrayTypeMismatchException, "and a Memory<object> over part of it");
        e = Catch.Run(static () => { new TensorSpan<object>(Objects()).Fill(Boxed(1)); });
        Check(e is ArrayTypeMismatchException, "and a TensorSpan<object> over it");
        e = Catch.Run(static () => { Objects().AsTensorSpan([1]).Fill(Boxed(1)); });
        Check(e is ArrayTypeMismatchException, "and AsTensorSpan");
        e = Catch.Run(static () => { Tensor.Create(Objects()).Fill(Boxed(1)); });
        Check(e is ArrayTypeMismatchException, "and Tensor.Create");
        e = Catch.Run(static () => { Tensor.Create(Objects(), 0, [1], []).Fill(Boxed(1)); });
        Check(e is ArrayTypeMismatchException, "and Tensor.Create over part of it");
        e = Catch.Run(static () => { ReadOnlySpan<object> r = Objects(); Words[0] = (string)r[0]; });
        Check(e == null, "a ReadOnlySpan<object> over it is fine");
        e = Catch.Run(static () => { Span<object> s = RealObjects(); s[0] = Boxed(Numbers); });
        Check(e == null && Things[0] == (object)Numbers, "and so is a Span<object> over an object[]");
        System.Collections.ICollection copied = new object[] { "b" };
        copied.CopyTo(Objects(), 0);
        Check(Words[0] == "b", "copying an object[] of strings into a string[] works, as in .NET");
        Words[0] = "a";
        e = Catch.Run(static () => { ((ICollection<object>)RealObjects()).CopyTo(Objects(), 0); });
        Check(e is InvalidCastException, "and copying an int[] into it throws InvalidCastException");

        e = Catch.Run(static () => { new List<object> { Boxed("c") }.CopyTo(Objects(), 0); });
        Check(e == null && Words[0] == "c", "and so is a List<object>'s CopyTo into it");
        e = Catch.Run(static () => { new List<object> { Boxed(Numbers) }.CopyTo(0, Objects(), 0, 1); });
        Check(e is InvalidCastException, "which throws InvalidCastException for an item that isn't a string");
        Queue<object> queue = new Queue<object>();
        queue.Enqueue("d");
        e = Catch.Run(() => queue.CopyTo(Objects(), 0));
        Check(e == null && Words[0] == "d", "and a Queue<object>'s CopyTo into it");
        queue.Enqueue(Numbers);
        e = Catch.Run(() => queue.CopyTo(Pair(), 0));
        Check(e is InvalidCastException, "which throws InvalidCastException for an item that isn't a string");
        Words[0] = "a";
        e = Catch.Run(static () => { ((System.Collections.ICollection)new string[] { "e" }).CopyTo(RealObjects(), 0); });
        Check(e == null && (string)Things[0] == "e", "copying a string[] into an object[] works, as in .NET");
        e = Catch.Run(static () => { ((System.Collections.ICollection)RealObjects()).CopyTo(new IComparable[1], 0); });
        Check(e == null, "and an object[] of strings into an IComparable[]");
        e = Catch.Run(static () => { ((System.Collections.ICollection)new string[] { "e" }).CopyTo(new int[1], 0); });
        Check(e is ArrayTypeMismatchException, "but a string[] into an int[] throws ArrayTypeMismatchException");

        var strict = new UTF8Encoding(false, true);
        byte[] truncated = [0x41, 0xE2, 0x82];
        e = Catch.Run(() => strict.GetString(truncated));
        truncated[1] = 0;
        Check(e is DecoderFallbackException decoder && decoder.Index == 1
            && decoder.BytesUnknown is [0xE2, 0x82]
            && e.Message == "Unable to translate bytes [E2][82] at index 1 from specified code page to Unicode.",
            "strict UTF-8 reports the truncated sequence and keeps a copy");
        e = Catch.Run(() => strict.GetCharCount([0x41, 0xE0, 0x80]));
        Check(e is DecoderFallbackException bad && bad.Index == 1 && bad.BytesUnknown is [0xE0],
            "strict UTF-8 stops before an invalid continuation byte");
        e = Catch.Run(() => strict.GetBytes("A\uD800"));
        Check(e is EncoderFallbackException encoder && encoder.CharUnknown == '\uD800'
            && encoder.Index == 1 && !encoder.IsUnknownSurrogate()
            && e.Message == @"Unable to translate Unicode character \\uD800 at index 1 to specified code page.",
            "strict UTF-8 reports a lone surrogate");
        var utf16 = new UnicodeEncoding(true, false, true);
        e = Catch.Run(() => utf16.GetString([0, 65, 0xD8, 0]));
        Check(e is DecoderFallbackException pair && pair.Index == 2 && pair.BytesUnknown is [0xD8, 0],
            "strict big-endian UTF-16 reports a lone surrogate in byte order");
        e = Catch.Run(() => utf16.GetString([0xD8, 0, 0, 65]));
        Check(e is DecoderFallbackException high && high.Index == 2 && high.BytesUnknown is [0xD8, 0]
            && high.Message == "Unable to translate bytes [D8][00] at index 2 from specified code page to Unicode.",
            "strict UTF-16 keeps the high surrogate bytes after looking ahead");
        e = Catch.Run(() => new UnicodeEncoding(false, false, true).GetCharCount([0, 0xD8, 65]));
        Check(e is DecoderFallbackException partial && partial.Index == 1 && partial.BytesUnknown is [0, 0xD8],
            "strict UTF-16 counts a partial code unit in the fallback index");
        e = Catch.Run(() => utf16.GetString([0, 65, 0xFF]));
        Check(e is DecoderFallbackException odd && odd.Index == 2 && odd.BytesUnknown is [0xFF],
            "strict UTF-16 reports the odd byte");
        var utf32 = new UTF32Encoding(false, false, true);
        e = Catch.Run(() => utf32.GetString([65, 0, 0, 0, 0, 0, 17, 0]));
        Check(e is DecoderFallbackException scalar && scalar.Index == 4 && scalar.BytesUnknown is [0, 0, 17, 0],
            "strict UTF-32 reports all four bytes of an invalid scalar");
        e = Catch.Run(() => utf32.GetByteCount("a\uDC00"));
        Check(e is EncoderFallbackException low && low.Index == 1 && low.CharUnknown == '\uDC00',
            "strict UTF-32 counting rejects a lone low surrogate");

        // Wrong arguments: a server must be able to go on after a null text.
        e = Catch.Run(static () => { Numbers[0] = Encoding.UTF8.GetBytes(NullText[Opaque(0)]).Length; });
        Check(e is ArgumentNullException && e.Message == "Value cannot be null. (Parameter 's')",
            "Encoding.GetBytes of a null string throws ArgumentNullException");
        e = Catch.Run(static () => { Words[0] = Encoding.UTF8.GetString(NullBytes[Opaque(0)]); });
        Check(e is ArgumentNullException && e.Message == "Value cannot be null. (Parameter 'bytes')",
            "and GetString of a null array");
        e = Catch.Run(static () => { Words[0] = Encoding.UTF8.GetString(new byte[2], Opaque(1), 2); });
        Check(e is ArgumentOutOfRangeException && e.Message
            == "Index and count must refer to a location within the buffer. (Parameter 'bytes')",
            "a range past the end of the bytes throws ArgumentOutOfRangeException");
        e = Catch.Run(static () => { Numbers[0] = Encoding.UTF8.GetBytes("abc", 0, 3, new byte[Opaque(1)], 0); });
        Check(e is ArgumentException && e is not ArgumentOutOfRangeException,
            "a destination that is too small throws ArgumentException");

        // The same for char's members that read from a string.
        e = Catch.Run(static () => { Numbers[0] = char.IsDigit(NullText[Opaque(0)], 0) ? 1 : 0; });
        Check(e is ArgumentNullException && e.Message == "Value cannot be null. (Parameter 's')",
            "char.IsDigit of a null string throws ArgumentNullException");
        e = Catch.Run(static () => { Numbers[0] = char.IsDigit("ab", Opaque(2)) ? 1 : 0; });
        Check(e is ArgumentOutOfRangeException, "and an index past the end ArgumentOutOfRangeException");
        e = Catch.Run(static () => { Numbers[0] = char.Parse("ab".Substring(Opaque(0))); });
        Check(e is FormatException && e.Message == "String must be exactly one character long.",
            "char.Parse of two characters throws FormatException");
        e = Catch.Run(static () => { Numbers[0] = char.ConvertToUtf32("a\uD800b", Opaque(1)); });
        Check(e is ArgumentException && e.Message == "Found a high surrogate char without a following low surrogate at index: 1."
            + " The input may not be in this encoding, or may not contain valid Unicode (UTF-16) characters. (Parameter 's')",
            "char.ConvertToUtf32 of a lone surrogate throws ArgumentException");
        e = Catch.Run(static () => { Numbers[0] = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(new byte[Opaque(2)]); });
        Check(e is ArgumentOutOfRangeException, "reading a number from too few bytes throws ArgumentOutOfRangeException");

        // Checked conversions and multiplication, where the compiler calls
        // a helper instead of testing a flag.
        e = Catch.Run(static () => { Numbers[0] = checked((int)(Opaque(3) * 1e9)); });
        Check(e is OverflowException, "a checked conversion of a double that is too big throws OverflowException");
        e = Catch.Run(static () => { Numbers[0] = checked((int)(double.NaN * Opaque(1))); });
        Check(e is OverflowException, "and of NaN");
        e = Catch.Run(static () => { Numbers[0] = (int)checked((ulong)(Opaque(-3) * 1.0)); });
        Check(e is OverflowException, "and of a negative one to ulong");
        e = Catch.Run(static () => { Numbers[0] = (int)checked(long.MaxValue * (long)Opaque(2)); });
        Check(e is OverflowException, "a checked multiplication of longs throws it too");

        // What .NET throws for encodings it has no data for, without an
        // encoding provider.
        e = Catch.Run(static () => { Words[0] = Encoding.GetEncoding(Words[0] + "windows-1252").WebName; });
        Check(e is ArgumentException && e.Message == "'awindows-1252' is not a supported encoding name."
            + " For information on defining a custom encoding, see the documentation for the"
            + " Encoding.RegisterProvider method. (Parameter 'name')",
            "Encoding.GetEncoding with a name it doesn't know throws ArgumentException");
        e = Catch.Run(static () => { Numbers[0] = Encoding.GetEncoding("utf-7".Substring(Opaque(0))).CodePage; });
        Check(e is NotSupportedException && e.Message == "Support for UTF-7 is disabled."
            + " See https://aka.ms/dotnet-warnings/SYSLIB0001 for more information.",
            "with \"utf-7\", NotSupportedException");
        e = Catch.Run(static () => { Numbers[0] = Encoding.GetEncoding("x-unicode-2-0-utf-7".Substring(Opaque(0))).CodePage; });
        Check(e is NotSupportedException, "and with its alias \"x-unicode-2-0-utf-7\"");
        e = Catch.Run(static () => { Numbers[0] = Encoding.GetEncoding("ucs-4".Substring(Opaque(0))).CodePage; });
        Check(e is ArgumentException && e is not ArgumentOutOfRangeException,
            "\"ucs-4\" isn't a name .NET's GetEncoding knows: ArgumentException");
        Check(Encoding.GetEncoding("x-unicode-1-1-utf-8".Substring(Opaque(0))) == Encoding.UTF8,
            "but \"x-unicode-1-1-utf-8\" is UTF-8");
        e = Catch.Run(static () => { Numbers[0] = Encoding.GetEncoding(Opaque(1252)).CodePage; });
        Check(e is NotSupportedException && e.Message == "No data is available for encoding 1252."
            + " For information on defining a custom encoding, see the documentation for the"
            + " Encoding.RegisterProvider method.",
            "with a code page it has no data for, NotSupportedException");
        e = Catch.Run(static () => { Numbers[0] = Encoding.GetEncoding(Opaque(65000)).CodePage; });
        Check(e is NotSupportedException && e.Message.StartsWith("Support for UTF-7 is disabled."),
            "with UTF-7's code page, NotSupportedException");
        e = Catch.Run(static () => { Numbers[0] = Encoding.GetEncoding(Opaque(42)).CodePage; });
        Check(e is ArgumentException && e.Message == "42 is not a supported code page. (Parameter 'codepage')",
            "with code page 42, ArgumentException");
        e = Catch.Run(static () => { Numbers[0] = Encoding.GetEncoding(Opaque(-1)).CodePage; });
        Check(e is ArgumentOutOfRangeException, "with one outside 0 to 65535, ArgumentOutOfRangeException");
        Check(Encoding.GetEncoding(Opaque(0)) == Encoding.Default, "and code page 0 is Encoding.Default");

        // A tensor shape whose element count doesn't fit in an nint.
        e = Catch.Run(static () => { Tensor.Create(Words, 0, [Opaque(int.MaxValue), int.MaxValue, int.MaxValue], []); });
        Check(e is ArgumentOutOfRangeException, "a tensor shape whose size overflows throws ArgumentOutOfRangeException");

        // An array of pointers is no object[], as in .NET.
        e = Catch.Run(static () => { unsafe { Things[0] = Boxed(new int*[1]) is object[] ? "yes" : "no"; } });
        Check(e == null && (string)Things[0] == "no", "an int*[] isn't an object[]");
        e = Catch.Run(static () => { unsafe { ((object[])Boxed(new object[1][]))[0] = Boxed(new int*[1]); } });
        Check(e is ArrayTypeMismatchException, "and storing one in an object[][] throws ArrayTypeMismatchException");

        // Generic variance isn't supported and stops the program, but only
        // where it could change the answer: here no variance could.
        e = Catch.Run(static () => { ((object[])Boxed(new IEnumerable<int>[1]))[0] = Boxed("x"); });
        Check(e is ArrayTypeMismatchException, "a string stored in an IEnumerable<int>[] throws ArrayTypeMismatchException");
        e = Catch.Run(static () => { Things[0] = Boxed(new Exception[1]) is IComparable<string>[] ? "yes" : "no"; });
        Check(e == null && (string)Things[0] == "no", "an Exception[] isn't an IComparable<string>[]");
        e = Catch.Run(static () => { Things[0] = Boxed(new Exception("x")) is IComparable<string> ? "yes" : "no"; });
        Check(e == null && (string)Things[0] == "no", "nor is an Exception an IComparable<string>");
        e = Catch.Run(static () => { checked { Numbers[0] += int.MaxValue + Opaque(0); } });
        Check(e is OverflowException, "checked arithmetic that overflows throws OverflowException");
        e = Catch.Run(static () => { Numbers[0] = Math.Abs(int.MinValue + Opaque(0)); });
        Check(e is OverflowException, "and so does Math.Abs of int.MinValue, as on .NET");
        Exception? e64 = Catch.Run(static () => { Numbers[0] = (int)Math.Abs(long.MinValue + Opaque(0)); });
        Exception? e16 = Catch.Run(static () => { Numbers[0] = Math.Abs((short)(short.MinValue + Opaque(0))); });
        Exception? e8 = Catch.Run(static () => { Numbers[0] = Math.Abs((sbyte)(sbyte.MinValue + Opaque(0))); });
        Check(e64 is OverflowException && e16 is OverflowException && e8 is OverflowException,
            "and of long, short and sbyte MinValue");
        nint native = Math.Abs(nint.MinValue + 1 + Opaque(0));
        Check(native == nint.MaxValue && nint.Abs(native) == native && int.Abs(Opaque(0)) == 0
            && long.Abs(-7L) == 7 && short.Abs((short)-7) == 7 && sbyte.Abs((sbyte)-7) == 7,
            "native and signed integer Abs return the magnitude in the original type");
        Check(Catch.Run(static () => Numbers[0] = (int)Math.Abs(nint.MinValue + Opaque(0))) is OverflowException
            && Catch.Run(static () => Numbers[0] = (int)nint.Abs(nint.MinValue + Opaque(0))) is OverflowException
            && Catch.Run(static () => Numbers[0] = int.Abs(int.MinValue + Opaque(0))) is OverflowException
            && Catch.Run(static () => Numbers[0] = (int)long.Abs(long.MinValue + Opaque(0))) is OverflowException
            && Catch.Run(static () => Numbers[0] = short.Abs((short)(short.MinValue + Opaque(0)))) is OverflowException
            && Catch.Run(static () => Numbers[0] = sbyte.Abs((sbyte)(sbyte.MinValue + Opaque(0)))) is OverflowException,
            "native and signed integer Abs throw for MinValue");
        Check(Math.Abs(int.MinValue + 1 + Opaque(0)) == int.MaxValue
            && Math.Abs(long.MinValue + 1 + Opaque(0)) == long.MaxValue
            && Math.Abs((short)(short.MinValue + 1 + Opaque(0))) == short.MaxValue
            && Math.Abs((sbyte)(sbyte.MinValue + 1 + Opaque(0))) == sbyte.MaxValue,
            "while MinValue + 1 gives MaxValue");
        e = Catch.Run(static () => Words[0] = (string)Boxed(1));
        Check(e is InvalidCastException, "a cast to the wrong type throws InvalidCastException");
        e = Catch.Run(static () => { Numbers[0] = ((int?)(object)(DayOfWeek)Opaque(1)).Value; });
        Check(e is InvalidCastException, "and so does an enum cast to int?");
        e = Catch.Run(static () => { Numbers[0] = (int)Boxed(1u); });
        Check(e is InvalidCastException, "unboxing uint as int throws InvalidCastException");
        e = Catch.Run(static () => { Numbers[0] = (int)(DayOfWeek)Boxed(1L); });
        Check(e is InvalidCastException, "unboxing long as an int enum throws InvalidCastException");
        e = Catch.Run(static () => { Numbers[0] = (int)Boxed(new int[1]); });
        Check(e is InvalidCastException, "unboxing an array as int throws InvalidCastException");
        Check(Numbers[0] == 1 && Numbers[1] == 2 && Words[0] == "a", "and none of them changed what they would have");

        // A closed StringWriter refuses writes, as .NET's, and keeps its text.
        var closed = new StringWriter();
        closed.Write("kept");
        closed.Dispose();
        e = Catch.Run(() => closed.Write('x'));
        Check(e is ObjectDisposedException, "a closed StringWriter throws ObjectDisposedException");
        Check(closed.ToString() == "kept" && closed.GetStringBuilder().Length == 4, "and keeps its text");

        // A function: its result, or default when it throws.
        e = Catch.Run(() => 6 * 7, out int answer);
        Check(e == null && answer == 42, "a function's result comes back");
        e = Catch.Run(() => Deep(1, "no result"), out answer);
        Check(e != null && answer == 0, "a function that throws gives default");

        // What the library throws is .NET's exception, with .NET's message.
        byte[] four = { 1, 2, 3, 4 };
        e = Catch.Run(() => Convert.ToHexString(four, 3, 2));
        Check(e is ArgumentOutOfRangeException && e.Message == "offset ('3') must be less than or equal to '2'. (Parameter 'offset')" + Environment.NewLine + "Actual value was 3.",
            "Convert.ToHexString past the end names offset, as .NET does");
        e = Catch.Run(() => Convert.ToHexStringLower(four, 0, -1));
        Check(e is ArgumentOutOfRangeException && e.Message == "length ('-1') must be a non-negative value. (Parameter 'length')" + Environment.NewLine + "Actual value was -1.",
            "and a negative length");
        e = Catch.Run(() => Convert.ToHexString((byte[])null!));
        Check(e is ArgumentNullException && e.Message == "Value cannot be null. (Parameter 'inArray')",
            "and a null array");

        // The first read's scope can end before the next read.
        int tries = 0;
        var lazy = new Lazy<int>(() => ++tries == 1 ? throw new IOException("not yet") : 42);
        Arena reader = Arena.Create();
        unsafe
        {
            // SAFETY: the factory makes its exception in the Lazy's own storage.
            using (reader.AllocateObjectsHere())
                e = Catch.Run(() => lazy.Value, out int early);
            reader.Destroy();
        }
        Check(e is IOException && !lazy.IsValueCreated, "a Lazy whose factory threw has no value");
        Exception? again = Catch.Run(() => lazy.Value, out int ignored);
        Check(ReferenceEquals(e, again) && again?.Message == "not yet" && tries == 1,
            "and its next read rethrows the same exception");

        // State by ref, without a closure; what changed before the throw stays.
        // docs:state
        var counter = new Counter();
        e = Catch.Run(ref counter, static (ref Counter c) =>
        {
            c.Calls++;
            c.Result = 7;
            throw new InvalidOperationException("after the changes");
        });
        // counter.Calls is 1 and counter.Result 7: they stay as they were
        // docs:end
        Check(e != null && counter.Calls == 1 && counter.Result == 7, "changes to a ref state before the throw stay");

        // Many in a row: the stack doesn't drift.
        int caught = 0;
        for (int i = 0; i < 10000; i++)
            if (Catch.Run(ref caught, static (ref int n) => { n++; throw new InvalidOperationException("again"); }) != null)
                caught += 0;
        Check(caught == 10000, "10000 throws in a row, each caught");

        // I/O: a file that isn't there.
        e = Catch.Run(() => new FileStream("no-such-dir/no-such-file", FileMode.Open, FileAccess.Read));
        Check(e is IOException, "opening a missing file throws an IOException");

        // File's whole-file calls throw what .NET's do. Where the system says
        // why (Linux, macOS, Windows), the exact type; elsewhere an IOException.
        bool says = OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();
        e = Catch.Run(() => File.ReadAllText("no-such-file.tmp"));
        Check(e is FileNotFoundException f && f.FileName?.EndsWith("no-such-file.tmp") == true
            && e.Message.StartsWith("Could not find file '") && e.Message.EndsWith("no-such-file.tmp'."),
            "File.ReadAllText of a missing file throws FileNotFoundException");
        e = Catch.Run(() => File.ReadAllBytes("no-such-dir/x.tmp"));
        Check(says ? e is DirectoryNotFoundException : e is IOException,
            "File.ReadAllBytes in a missing directory throws DirectoryNotFoundException");
        e = Catch.Run(() => File.ReadAllLines("no-such-file.tmp"));
        Check(e is FileNotFoundException, "File.ReadAllLines of a missing file throws FileNotFoundException");
        e = Catch.Run(() => File.WriteAllText("no-such-dir/x.tmp", "x"));
        Check((says ? e is DirectoryNotFoundException : e is IOException)
            && (!says || e.Message.StartsWith("Could not find a part of the path '")),
            "File.WriteAllText into a missing directory throws DirectoryNotFoundException");
        e = Catch.Run(() => File.AppendAllText("no-such-dir/x.tmp", "x"));
        Check(says ? e is DirectoryNotFoundException : e is IOException, "so does File.AppendAllText");
        e = Catch.Run(() => File.WriteAllBytes("no-such-dir/x.tmp", new byte[1]));
        Check(says ? e is DirectoryNotFoundException : e is IOException, "and File.WriteAllBytes");
        if (says)
        {
            e = Catch.Run(() => File.ReadAllText("."));
            Check(e is UnauthorizedAccessException && e.Message.StartsWith("Access to the path '"),
                "File.ReadAllText of a directory throws UnauthorizedAccessException");
        }
        else
        {
            Check(true, "File.ReadAllText of a directory throws UnauthorizedAccessException");
        }
        e = Catch.Run(() => File.ReadAllText(""));
        Check(e is ArgumentException && e.Message == "The value cannot be an empty string. (Parameter 'path')",
            "an empty path throws ArgumentException");
        e = Catch.Run(() => File.WriteAllBytes("x.tmp", (byte[])null!));
        Check(e is ArgumentNullException, "null bytes throw ArgumentNullException");

        // MemoryMarshal refuses types with references, and too few bytes.
        unsafe
        {
            // SAFETY: each call is refused before it touches memory.
            e = Catch.Run(() => System.Runtime.InteropServices.MemoryMarshal.Cast<TornMemory, byte>(new TornMemory[1]));
            Check(e is ArgumentException && e is not ArgumentOutOfRangeException, "MemoryMarshal.Cast of a type with references throws");
            e = Catch.Run(() => System.Runtime.InteropServices.MemoryMarshal.Read<int>(new byte[3]));
            Check(e is ArgumentOutOfRangeException && e.Message.EndsWith("(Parameter 'length')"), "MemoryMarshal.Read from too few bytes throws");
            e = Catch.Run(() => System.Runtime.InteropServices.MemoryMarshal.Write(new byte[3].AsSpan(), 5));
            Check(e is ArgumentOutOfRangeException, "MemoryMarshal.Write into too few bytes throws");
            e = Catch.Run(() => System.Runtime.InteropServices.MemoryMarshal.AsRef<long>(new byte[7].AsSpan()));
            Check(e is ArgumentOutOfRangeException, "MemoryMarshal.AsRef of too few bytes throws");
        }

        // A file opened inside and left open (the using block was jumped
        // over) is closed: the file, not the FileStream, whose Dispose never
        // runs. The object finds itself closed at its next use, and what it
        // held in its buffer is lost, as when a stream is never disposed.
        const string Path = "catches.tmp";
        FileStream? kept = null;
        e = Catch.Run(() =>
        {
            using var file = new FileStream(Path, FileMode.Create, FileAccess.Write);
            kept = file;
            file.Write(new byte[] { 1, 2, 3 }, 0, 3);
            file.Flush(); // these three are in the file
            file.Write(new byte[] { 4, 5 }, 0, 2);
            throw new IOException("halfway");
        });
        Check(e is IOException && kept != null && !kept.CanWrite, "a file opened inside is closed after a throw");
        Check(Length(Path) == 3, "what was flushed is in it; what was still buffered isn't");
        e = Catch.Run(() => kept!.WriteByte(6));
        Check(e is ObjectDisposedException, "using the stream afterwards throws, as for a disposed one");
        kept!.Dispose();
        Check(Length(Path) == 3, "and disposing it then does nothing");

        // Catch.Keep: a file opened inside that should outlive a failure.
        // docs:keep
        // A log opened at its first line, wherever that is written from:
        // kept, it stays open when the work around it fails.
        FileStream? log = null;
        e = Catch.Run(() =>
        {
            log = new FileStream("catches.log", FileMode.Create);
            Catch.Keep(log); // stored above: closing it is ours now
            log.WriteByte((byte)'1');
            throw new IOException("the work failed");
        });
        log!.WriteByte((byte)'2'); // still open
        log.Dispose();
        // docs:end
        Check(e is IOException && Length("catches.log") == 2, "a kept file stays open after a throw, buffer and all");
        File.Delete("catches.log");

        // A throw while a write still runs on the I/O thread (lib/FileAsync.cs):
        // Catch.Run leaves the closing to the write, which closes the file
        // when it's done, rather than pull it from under that thread.
        FileStream? writing = null;
        System.Threading.Tasks.Task? pending = null;
        e = Catch.Run(() =>
        {
            writing = new FileStream("catches-async.tmp", FileMode.Create, FileAccess.Write, FileShare.Read, 0);
            pending = writing.WriteAsync(new byte[AsyncWriteSize]).AsTask();
            throw new IOException("while writing");
        });
        pending!.Wait();
        Check(e is IOException && pending.IsCompletedSuccessfully && !writing!.CanWrite && Length("catches-async.tmp") == AsyncWriteSize,
            "a file in use on the I/O thread is closed once its write is done");
        writing!.Dispose(); // .NET's own is still open, and Windows deletes no open file
        File.Delete("catches-async.tmp");

        // A plain File handle is closed too, and every copy of it knows.
        // (The C library holds its buffer, and writes it out on closing.)
        File plain = default;
        e = Catch.Run(() =>
        {
            plain = File.Create("catches.txt".AsSpan());
            plain.Write("abc");
            throw new IOException("with a File open");
        });
        File copy = plain;
        Check(e is IOException && !plain.IsOpen && !copy.IsOpen && !copy.Write("d"),
            "a File opened inside is closed after a throw, for every copy");
        Check(Length("catches.txt") == 3, "and what the C library held for it is written");

        // Kept, it stays open, and closing it is the program's again.
        e = Catch.Run(() =>
        {
            plain = File.OpenAppend("catches.txt".AsSpan());
            Catch.Keep(plain);
            throw new IOException("with a kept File open");
        });
        Check(e is IOException && plain.IsOpen && plain.Write("de"), "a kept File stays open after a throw");
        unsafe { plain.Close(); } // SAFETY: plain isn't used after this
        Check(Length("catches.txt") == 5, "and takes what is written to it afterwards");
        File.Delete("catches.txt");

        // Files opened inside one Catch.Run and closed by other threads: the
        // list they are in is changed from several threads at once. Round
        // after round, and then with half of them left for Run to close.
        // (Few at a time: DOS has a small limit on open files.)
        File[] shared = new File[8];
        int rounds = Parallel.ProcessorCount > 1 ? 2000 : 20;
        e = Catch.Run(() =>
        {
            for (int round = 0; round < rounds; round++)
            {
                for (int i = 0; i < shared.Length; i++)
                    shared[i] = File.OpenRead(Path.AsSpan());
                Parallel.For(0, shared.Length, shared, static (files, i) =>
                {
                    unsafe { files[i].Close(); } // SAFETY: each thread closes its own, once
                });
            }
            for (int i = 0; i < shared.Length; i++)
                shared[i] = File.OpenRead(Path.AsSpan());
            Parallel.For(0, shared.Length / 2, shared, static (files, i) =>
            {
                unsafe { files[2 * i].Close(); } // SAFETY: as above
            });
            throw new IOException("with half of them open");
        });
        bool allClosed = true;
        foreach (File file in shared)
            allClosed &= !file.IsOpen;
        Check(e is IOException && allClosed, "files closed by other threads, and the rest by Run, are each closed once");

        // The same with the stream's memory gone: objects went to an arena
        // that was reset before the throw. Run closes the file without
        // touching the stream.
        Arena frame = Arena.Create();
        e = Catch.Run(() =>
        {
            // SAFETY: the stream made in the scope isn't used after the Reset
            unsafe
            {
                using (frame.AllocateObjectsHere())
                {
                    var lost = new FileStream(Path, FileMode.Open, FileAccess.Read);
                    lost.ReadByte();
                }
                frame.Reset();
            }
            throw new IOException("after the reset");
        });
        Check(e is IOException, "a stream whose arena was reset is closed too, by its file alone");
        unsafe { frame.Destroy(); } // SAFETY: nothing from it is used after this

        // Opened inside and disposed inside: nothing left for Run to do.
        e = Catch.Run(() =>
        {
            using (var file = new FileStream(Path, FileMode.Open, FileAccess.Read)) { }
            throw new IOException("after closing");
        });
        Check(e is IOException, "a file closed before the throw is left alone");

        // Opened inside a callback that returns, kept: still open.
        e = Catch.Run(() => new FileStream(Path, FileMode.Open, FileAccess.Read), out FileStream? open);
        Check(e == null && open!.CanRead, "a file a callback returns stays open");
        open!.Dispose();

        // The example: a copy that fails is reported, not fatal.
        int failedCopies = 0;
        // docs:report
        Exception? error = Copy("no-such-file", "copy.tmp");
        if (error is IOException)
            failedCopies++;  // count it, report it, and go on
        else if (error != null)
            throw error;     // not an I/O failure: pass it on
        // docs:end
        Check(error is IOException && failedCopies == 1, "Copy reports a missing source");
        e = Copy(Path, "copy.tmp");
        Check(e == null && Length("copy.tmp") == 3, "Copy copies");
#if ZERO_DOTNET_BCL
        // .NET's own stream above ("lost") is open until the GC finds it, and
        // Windows deletes no open file.
        GC.Collect();
        GC.WaitForPendingFinalizers();
#endif
        File.Delete(Path);
        File.Delete("copy.tmp");

        // Arena.Scratch calls jumped out of free their memory.
        nint before = ScratchStart();
        e = Catch.Run(static () => Arena.Scratch(static s =>
        {
            s.AllocSpan<byte>(1000);
            Arena.Scratch(static t =>
            {
                t.AllocSpan<byte>(100000); // more than the first block: malloc
                throw new InvalidOperationException("in scratch");
            });
        }));
        // (Not with Arena.PageProtection on, which never hands an address out twice.)
        Check(e != null && (ScratchStart() == before || Arena.PageProtection != PageProtection.None), "scratch memory from the calls jumped out of is freed");

        // Arena.CopyOut keeps a caught exception's stack trace (crash
        // tracing keeps it after the exception's fields).
        Arena copySource = Arena.Create();
        Arena copyTarget = Arena.Create();
        Exception? caughtError, copiedError;
        // The compiler caches this delegate. Only the exception and its
        // message should be allocated in the source arena.
        Action fail = static () => throw new InvalidOperationException(new string('m', 6));
        Arena.ObjectScope copyScope;
        // SAFETY: what is made in copySource is copied out before any Reset.
        unsafe { copyScope = copySource.AllocateObjectsHere(); }
        using (copyScope)
            caughtError = Catch.Run(fail);
        string? trace = caughtError!.StackTrace;
        // SAFETY: the copy lives in copyTarget, which outlives this method's use.
        unsafe { copyScope = copyTarget.AllocateObjectsHere(); }
        using (copyScope)
            copiedError = copySource.CopyOut(caughtError);
        unsafe { copySource.Reset(); } // SAFETY: only the copy and the saved trace are read below.
        Check(copiedError is InvalidOperationException && copiedError.Message == "mmmmmm" && copiedError.StackTrace == trace,
            "Arena.CopyOut keeps an exception's message and stack trace after Reset");

        // A copy that runs out of memory under Catch.Run is reported; Run
        // frees the copy's own bookkeeping, which the throw jumped past.
        List<int>[] copyLists;
        // SAFETY: as above.
        unsafe { copyScope = copySource.AllocateObjectsHere(); }
        using (copyScope)
        {
            copyLists = new List<int>[200];
            for (int i = 0; i < copyLists.Length; i++)
                copyLists[i] = new List<int> { i };
        }
        Arena copySmall = Arena.Create(256, "small", throwOnOutOfMemory: true, maxCapacity: 512);
        int copyFailures = 0;
        for (int round = 0; round < 100; round++)
        {
            e = Catch.Run(() =>
            {
                Arena.ObjectScope copyInto;
                // SAFETY: nothing made in copySmall is kept; it is reset below.
                unsafe { copyInto = copySmall.AllocateObjectsHere(); }
                using (copyInto)
                    copySource.CopyOut(copyLists);
            });
            if (e is OutOfMemoryException)
                copyFailures++;
            unsafe { copySmall.Reset(); } // SAFETY: as above.
        }
#if ZERO_DOTNET
        copyFailures = 100; // CopyOut returns the value itself on .NET: nothing to run out of
#endif
        Check(copyFailures == 100, "a CopyOut that runs out of memory under Catch.Run is reported, every time");
        unsafe { copySource.Destroy(); copyTarget.Destroy(); copySmall.Destroy(); } // SAFETY: nothing from them is used after this

#if !ZERO_DOTNET
        // A zero-mode throw skips Dispose. A heap guard opened inside
        // the callback must not block the next allocation outside it.
        Exception ready = new InvalidOperationException("inside a heap guard");
        e = Catch.Run(ref ready, static (ref Exception saved) =>
        {
            using var guard = Arena.GuardHeapAllocations();
            throw saved;
        });
        if (e != ready)
            Environment.FailFast("Catch.Run lost the guarded exception");
#endif

        // The object allocator is put back.
        // (The exception itself was made inside the scope, so it's in the arena.)
        Arena arena = Arena.Create();
        e = Catch.Run(() =>
        {
            // SAFETY: nothing allocated in the scope is used after it
            unsafe { using var scope = arena.AllocateObjectsHere(); throw new InvalidOperationException("in an object scope"); }
        });
        nuint used = arena.Used;
        int[] after = new int[16];
        Check(e != null && after.Length == 16 && arena.Used == used, "objects go where they went before the scope, not to its arena");
        unsafe { arena.Destroy(); } // SAFETY: nothing from it is used after this

        // Arena memory is the code around's to free: Catch.Run leaves it.
        // docs:arena
        // The Reset comes after Catch.Run, so it runs whether the work
        // returned or threw, and frees what either left in the arena.
        Arena work = Arena.Create();
        int failures = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Exception? failure = Catch.Run(ref work, static (ref Arena a) =>
            {
                Span<int> numbers;
                // SAFETY: not used after the Reset below
                unsafe { numbers = a.AllocSpan<int>(1000); }
                numbers.Fill(1);
                throw new IOException("the disk is full");
            });
            if (failure != null)
                failures++; // look at the exception here, before the Reset
            unsafe { work.Reset(); } // SAFETY: nothing from the arena is kept
        }
        // docs:end
        Check(failures == 3 && work.Used == 0, "a Reset after Catch.Run frees what the callback allocated");
        unsafe { work.Destroy(); } // SAFETY: nothing from it is used after this

        // A loop that keeps failing: with the attempts' objects in an arena,
        // nothing is left behind. (One attempt first: it makes what is made
        // once, such as the lambda's delegate.)
        Arena attempts = Arena.Create();
        Retry(attempts, 1);
        long bytesBefore = GC.GetTotalAllocatedBytes();
        int failedAttempts = Retry(attempts, 1000);
        long left = GC.GetTotalAllocatedBytes() - bytesBefore;
        Check(failedAttempts == 1000 && left == 0, "1000 failed attempts in an arena leave nothing behind");

        // Out of memory. An arena with a budget holds one request's objects;
        // past the budget, the request's next `new` throws an
        // OutOfMemoryException, and the Reset after Catch.Run frees what it
        // made. (Opening the scope inside the callback matters: Catch.Run puts
        // back the allocator from before it, and with the full arena still
        // that, the code after it couldn't make anything.)
        // docs:budget
        Arena request = Arena.Create(1024, maxCapacity: 4096);
        Exception? tooBig = Catch.Run(ref request, static (ref Arena a) =>
        {
            // SAFETY: nothing made in the scope is used after the Reset
            unsafe
            {
                using (a.AllocateObjectsHere())
                    Collect(100_000);   // a List<int> of 400 KB
            }
        });
        unsafe { request.Reset(); } // SAFETY: nothing from the arena is kept
        // docs:end
        Check(tooBig is OutOfMemoryException && request.Used == 0, "an object scope past its arena's maxCapacity throws OutOfMemoryException");

        // A Dictionary or HashSet that runs out between its first two arrays
        // keeps neither: empty and usable after, not half made. Each has an
        // arena of its own: 1,103 buckets (4.4 KB) fit its budget; 1,103
        // entries (13-18 KB) don't.
        var half = new HalfMade
        {
            TableMemory = Arena.Create(1024, maxCapacity: 8192),
            SetMemory = Arena.Create(1024, maxCapacity: 8192),
        };
        unsafe
        {
            // SAFETY: the collections are used only until the Destroys below
            using (half.TableMemory.AllocateObjectsHere())
                half.Table = new Dictionary<int, int>();
            using (half.SetMemory.AllocateObjectsHere())
                half.Set = new HashSet<int>();
        }
        Exception? tableOut = Catch.Run(ref half, static (ref HalfMade h) => h.Table.EnsureCapacity(1000));
        Exception? setOut = Catch.Run(ref half, static (ref HalfMade h) => h.Set.EnsureCapacity(1000));
        bool halfUsable = false;
        Exception? afterHalf = Catch.Run(ref half, (ref HalfMade h) =>
        {
            bool empty = h.Table.Count == 0 && !h.Table.ContainsKey(1) && h.Set.Count == 0 && !h.Set.Contains(1);
            h.Table.Add(1, 2);
            h.Set.Add(3);
            halfUsable = empty && h.Table[1] == 2 && h.Set.Contains(3);
        });
        unsafe { half.TableMemory.Destroy(); half.SetMemory.Destroy(); } // SAFETY: the collections aren't used after this
        Check(tableOut is OutOfMemoryException && setOut is OutOfMemoryException && afterHalf == null && halfUsable,
            "a Dictionary or HashSet out of memory between its first arrays is empty and usable after");
        // (One request first: it makes the lambda's delegate.)
        OverBudget(request);
        bytesBefore = GC.GetTotalAllocatedBytes();
        int outOfMemory = 0;
        for (int i = 0; i < 100; i++)
            if (OverBudget(request) == tooBig)
                outOfMemory++;
        left = GC.GetTotalAllocatedBytes() - bytesBefore;
        Check(outOfMemory == 100 && left == 0, "100 requests over budget throw the same exception and leave nothing behind");
        unsafe { request.Destroy(); } // SAFETY: nothing from it is used after this

        // An arena made with throwOnOutOfMemory throws too, and is unchanged.
        Arena budget = Arena.Create(256, throwOnOutOfMemory: true, maxCapacity: 1024);
        e = Catch.Run(ref budget, static (ref Arena a) => { unsafe { a.Alloc(2048); } });
        bool usable;
        unsafe { usable = budget.Alloc(16) != null; }
        Check(e is OutOfMemoryException && usable, "an arena made with throwOnOutOfMemory throws OutOfMemoryException, and stays usable");
        unsafe { budget.Destroy(); } // SAFETY: nothing from it is used after this

        // Under DebugChecks an allocation claims its arena; a throw out of
        // one gives the claim back, or another thread's use would look like
        // two threads at once.
        Arena.DebugChecks = true;
        Arena claimed = Arena.Create(256, throwOnOutOfMemory: true, maxCapacity: 1024);
        Arena.DebugChecks = false;
        e = Catch.Run(ref claimed, static (ref Arena a) => { unsafe { a.Alloc(2048); } });
        bool fromThread = System.Threading.Tasks.Task.RunOnThread(() => { unsafe { return claimed.Alloc(16) != null; } }).Result;
        Check(e is OutOfMemoryException && fromThread, "and under DebugChecks another thread can use it after");
        unsafe { claimed.Destroy(); } // SAFETY: nothing from it is used after this

        // The same for a collection, which claims itself around a grow while
        // Arena.DebugChecks is on.
        Arena.DebugChecks = true;
        Arena listArena = Arena.Create(256, throwOnOutOfMemory: true, maxCapacity: 1024);
        ArenaList<int> numbers = ArenaList<int>.Create(listArena, 4);
        e = Catch.Run(ref numbers, static (ref ArenaList<int> list) =>
        {
            for (int i = 0; i < 1000; i++)
                list.Add(i);
        });
        int countBefore = numbers.Count;
        bool added = System.Threading.Tasks.Task.RunOnThread(() => numbers.RemoveAt(0)).Result;
        Arena.DebugChecks = false; // on while the list claims itself
        Check(e is OutOfMemoryException && added && numbers.Count == countBefore - 1,
            "and an ArenaList that grew past it is unchanged, and usable from another thread");
        unsafe { listArena.Destroy(); } // SAFETY: nothing from it is used after this

        // Destroy under DebugChecks claims the arena and frees the claim with
        // it: off the list of held claims, or a throw later in the same
        // Catch.Run would give back a busy word in freed memory (a crash
        // with guard pages), and 17 of them would fill the list.
        Arena.DebugChecks = true;
        e = Catch.Run(static () =>
        {
            for (int i = 0; i < 20; i++)
            {
                Arena brief = Arena.Create(256);
                unsafe { brief.Destroy(); } // SAFETY: nothing from it is used
            }
            throw new InvalidOperationException("after the arenas");
        });
        Arena.DebugChecks = false;
        Check(e is InvalidOperationException, "20 arenas destroyed in a Catch.Run under DebugChecks, then a throw");

        // What .NET throws OutOfMemoryException for without running out:
        // an array or a string longer than any can be.
        e = Catch.Run(() => Opaque(new byte[Opaque(0x7FFFFFFA)].Length));
        Check(e is OutOfMemoryException, "an array longer than Array.MaxLength throws OutOfMemoryException");
        e = Catch.Run(() => Opaque("x".PadLeft(Opaque(int.MaxValue)).Length));
        // .NET 11 itself differs here: OutOfMemoryException on x64, as zero
        // mode on every target, and OverflowException on arm64.
        Check(e is OutOfMemoryException || e is OverflowException, "and so does a string longer than the longest (arm64 .NET: OverflowException)");
        e = Catch.Run(() => Opaque(new int[Opaque(-1)].Length));
        Check(e is OverflowException, "but a negative length is a bug: OverflowException, as .NET");

        // A throw out of an object scope: Catch.Run puts back the allocator
        // from before and closes the scope, giving its record back for the
        // next one (a loop of failing requests doesn't lose one each time).
        // A Dispose of a copy kept outside then does nothing: what the scope
        // made stays until the arena is reset, as above.
        var gone = new Abandoned { Frame = Arena.Create(1024) };
        Exception? abandoned = Catch.Run(ref gone, static (ref Abandoned g) =>
        {
            unsafe { g.Scope = g.Frame.OpenObjectScope(); } // SAFETY: nothing from it is kept
            Opaque(new int[4].Length);
            throw new InvalidOperationException("abandoned");
        });
        nuint usedAfter = gone.Frame.Used;
        gone.Scope.Dispose();
        Check(abandoned != null && gone.Frame.Used == usedAfter, "a throw out of an object scope closes it");
        // The lambda in Refuse first runs in a scope that ends by a throw.
        bool refused = true;
        for (int i = 0; i < 3; i++)
        {
            Exception? refusal = Catch.Run(ref gone.Frame, static (ref Arena frame) => Refuse(frame));
            refused &= refusal is InvalidOperationException && refusal.Message == "refused";
            unsafe
            {
                // SAFETY: nothing from the arena is used after this. The fill
                // is where the scope's objects were.
                gone.Frame.Reset();
                gone.Frame.AllocSpan<byte>(900).Fill(0xDD);
            }
        }
        Check(refused, "a lambda first run in a scope that ends by a throw works after it");
        unsafe { gone.Frame.Destroy(); } // SAFETY: nothing from it is used after this
        unsafe { attempts.Destroy(); } // SAFETY: nothing from it is used after this

        // Locks: a throw skips lock's finally block, so Catch.Run leaves what
        // its callback took and didn't. Without that, the next Enter, on
        // any thread, would wait forever.
        // docs:locks
        var gate = new System.Threading.Lock();
        e = Catch.Run(() =>
        {
            lock (gate)
                throw new IOException("while holding the lock");
        });
        // gate is free again: another thread can take it
        // docs:end
        bool takenThere = System.Threading.Tasks.Task.RunOnThread(() =>
        {
            bool taken = gate.TryEnter();
            if (taken)
                gate.Exit();
            return taken;
        }).Result;
        Check(e is IOException && !gate.IsHeldByCurrentThread && takenThere, "a throw inside lock (a Lock) leaves the lock");

        object monitored = new object();
        e = Catch.Run(() =>
        {
            lock (monitored)
                throw new IOException("while holding the monitor");
        });
        Check(e is IOException && !System.Threading.Monitor.IsEntered(monitored), "and inside lock on an object (Monitor)");

        // Taken before Catch.Run and again inside: back to held once.
        gate.Enter();
        e = Catch.Run(() =>
        {
            lock (gate)
            {
                lock (gate)
                    throw new IOException("twice inside");
            }
        });
        bool stillHeld = gate.IsHeldByCurrentThread;
        gate.Exit();
        Check(e is IOException && stillHeld && !gate.IsHeldByCurrentThread, "a lock held before Catch.Run stays held, once");

        // Taken inside a nested Catch.Run that returned, to be left by a
        // finally block the throw skips: the outer Catch.Run leaves it (on
        // .NET, the finally block does).
        e = Catch.Run(() =>
        {
            try
            {
                Catch.Run(() => System.Threading.Monitor.Enter(monitored));
                throw new IOException("after the inner Run");
            }
            finally
            {
                System.Threading.Monitor.Exit(monitored);
            }
        });
        Check(e is IOException && !System.Threading.Monitor.IsEntered(monitored), "what a returned Catch.Run still held is left by the one around it");

        // A lock left normally inside is off the list: a later throw doesn't
        // leave it again.
        e = Catch.Run(() =>
        {
            lock (gate) { }
            gate.Enter();
            gate.Exit();
            throw new IOException("after leaving");
        });
        gate.Enter();
        bool mine = gate.IsHeldByCurrentThread;
        gate.Exit();
        Check(e is IOException && mine && !gate.IsHeldByCurrentThread, "a lock left inside isn't left again after the throw");

        // More locks than a Catch.Run keeps in its own frame (four).
        object[] many = [new object(), new object(), new object(), new object(), new object(), new object()];
        e = Catch.Run(() => HoldAll(many, 0, throwAtEnd: true));
        bool anyHeld = false;
        foreach (object o in many)
            anyHeld |= System.Threading.Monitor.IsEntered(o);
        Check(e is IOException && !anyHeld, "six locks held at the throw are all left");
        // Six taken and left, 100 times: the list past the four is freed
        // each time, not only after a throw.
        int clean = 0;
        for (int i = 0; i < 100; i++)
            if (Catch.Run(() => HoldAll(many, 0, throwAtEnd: false)) == null)
                clean++;
        anyHeld = false;
        foreach (object o in many)
            anyHeld |= System.Threading.Monitor.IsEntered(o);
        Check(clean == 100 && !anyHeld, "and six taken and left in a Catch.Run that returns, 100 times");

        // Fibers: each has its own Catch.Run, even across a yield.
        string? first = null, second = null;
        Fiber.Spawn(0, _ => { first = Catch.Run(() => { Fiber.Yield(); throw new IOException("one"); })?.Message; });
        Fiber.Spawn(0, _ => { second = Catch.Run(() => { Fiber.Yield(); Fiber.Yield(); throw new IOException("two"); })?.Message; });
        Fiber.Run();
        Check(first == "one" && second == "two", "each fiber's throw comes back to its own Catch.Run");

        // A fiber's throw leaves only its own locks: another fiber's Catch.Run
        // holding one across a yield still holds it.
        var fiberGate = new System.Threading.Lock();
        object fiberLock = new object();
        bool heldAcross = false, sharedFree = false;
        Fiber.Spawn(0, _ => Catch.Run(() =>
        {
            System.Threading.Monitor.Enter(fiberLock);
            Fiber.Yield();
            heldAcross = System.Threading.Monitor.IsEntered(fiberLock);
            System.Threading.Monitor.Exit(fiberLock);
        }));
        Fiber.Spawn(0, _ => sharedFree = Catch.Run(() =>
        {
            lock (fiberGate)
                throw new IOException("the other fiber");
        }) is IOException && !fiberGate.IsHeldByCurrentThread);
        Fiber.Run();
        Check(heldAcross && sharedFree, "a fiber's throw leaves its own locks, not another fiber's");

        e = Catch.Run(static () => Regex.Create(s_arena, "(abc"));
        Check(e is RegexParseException parens && parens.Error == RegexParseError.InsufficientClosingParentheses
            && parens.Offset == 4 && e.Message == "Invalid pattern '(abc' at offset 4. Not enough )'s.",
            "Regex.Create reports the end of an unclosed group");
        e = Catch.Run(static () => Regex.Create(s_arena, "[z-a]"));
        Check(e is RegexParseException reversed && reversed.Error == RegexParseError.ReversedCharacterRange
            && reversed.Offset == 4 && e.Message == "Invalid pattern '[z-a]' at offset 4. [x-y] range in reverse order.",
            "Regex.Create reports a reversed range");
        e = Catch.Run(static () => Regex.Create(s_arena, @"\q"));
        Check(e is RegexParseException escape && escape.Error == RegexParseError.UnrecognizedEscape
            && e.Message == @"Invalid pattern '\q' at offset 2. Unrecognized escape sequence \q.",
            "Regex.Create names the invalid escape");
        e = Catch.Run(static () => Regex.Create(s_arena, "a**"));
        Check(e is RegexParseException nested && nested.Error == RegexParseError.NestedQuantifiersNotParenthesized
            && e.Message == "Invalid pattern 'a**' at offset 3. Nested quantifier '*'.",
            "Regex.Create names the nested quantifier");
        Check(SyntaxError("*a", RegexParseError.QuantifierAfterNothing, 1)
            && SyntaxError("a{2,1}?", RegexParseError.ReversedQuantifierRange, 7)
            && SyntaxError("a)", RegexParseError.InsufficientOpeningParentheses, 2)
            && SyntaxError("a[", RegexParseError.UnterminatedBracket, 2),
            "Regex.Create reports quantifier, parenthesis and bracket offsets");
        Check(SyntaxError(@"\xF", RegexParseError.InsufficientOrInvalidHexDigits, 2)
            && SyntaxError(@"\u1zzz", RegexParseError.InsufficientOrInvalidHexDigits, 4)
            && SyntaxError(@"\", RegexParseError.UnescapedEndingBackslash, 1)
            && SyntaxError("(?<>a)", RegexParseError.CaptureGroupNameInvalid, 3)
            && SyntaxError("(?P<n>a)", RegexParseError.InvalidGroupingConstruct, 3),
            "Regex.Create reports escape and group offsets");
        Check(SyntaxError(@"\k", RegexParseError.MalformedNamedReference, 1)
            && SyntaxError(@"\p", RegexParseError.InvalidUnicodePropertyEscape, 2)
            && SyntaxError(@"\Pabc", RegexParseError.MalformedUnicodePropertyEscape, 3)
            && SyntaxError(@"\c", RegexParseError.MissingControlCharacter, 2)
            && SyntaxError(@"\c1", RegexParseError.UnrecognizedControlCharacter, 3)
            && SyntaxError(@"[a-\d]", RegexParseError.ShorthandClassInCharacterRange, 5)
            && SyntaxError("a{2147483648}", RegexParseError.QuantifierOrCaptureGroupOutOfRange, 12),
            "Regex.Create identifies incomplete escapes, invalid ranges and overflowing counts");
        Check(SyntaxError("a*{2147483648}", RegexParseError.NestedQuantifiersNotParenthesized, 3)
            && SyntaxError("a*{100001}", RegexParseError.NestedQuantifiersNotParenthesized, 3)
            && SyntaxError("a{100001,2}", RegexParseError.ReversedQuantifierRange, 11)
            && SyntaxError("{3,}", RegexParseError.QuantifierAfterNothing, 1)
            && Regex.Create(s_arena, "a{2147483648x}").IsMatch("a{2147483648x}"),
            "Regex.Create checks quantifier placement before count limits and keeps literal braces");
        e = Catch.Run(static () => Regex.Create(s_arena, "(?)"));
        Check(e is RegexParseException question && question.Error == RegexParseError.QuantifierAfterNothing
            && question.Offset == 2 && question.Message == "Invalid pattern '(?)' at offset 2. Quantifier '?' following nothing.",
            "Regex.Create identifies the misplaced question mark in (?)");
        Check(SyntaxError(@"[a-\pXabc]", RegexParseError.MalformedUnicodePropertyEscape, 6)
            && SyntaxError(@"[a-\p{Lu]", RegexParseError.InvalidUnicodePropertyEscape, 9)
            && SyntaxError(@"[a-\p{Lu}]", RegexParseError.ShorthandClassInCharacterRange, 5),
            "Regex.Create checks the property escape before the range endpoint");
        Check(UnsupportedPattern(@"(?<µ>abc)") && UnsupportedPattern(@"\p{Lu}")
            && UnsupportedPattern(@"\cX") && UnsupportedPattern("a{100001}")
            && UnsupportedPattern("(?<a-a>)")
            && UnsupportedPattern(@"\G") && UnsupportedPattern(@"[\cA]") && UnsupportedPattern(@"[\1]")
            && SyntaxError(@"[\G]", RegexParseError.UnrecognizedEscape, 3)
            && SyntaxError(@"[\8]", RegexParseError.UnrecognizedEscape, 3),
            "valid patterns outside the regex subset are not syntax errors");
        e = Catch.Run(static () => Regex.Create(s_arena, "(?=a)"));
        Check(e is ArgumentException && !(e is RegexParseException) && Regex.Create(s_arena, "a").IsMatch("a"),
            "an unsupported pattern leaves the arena usable");

        // Seq's aggregates throw what .NET 11's LINQ throws.
        Check(IsNoElements(Catch.Run(static () => NoItems().AsQuery().Average())), "Average of no items throws");
        Check(IsNoElements(Catch.Run(static () => s_amounts.AsQuery().Take(0).Average(static n => n))), "Average of a selector over no items throws");
        Check(IsNoElements(Catch.Run(static () => NoItems().AsQuery().MinBy(static n => n))), "MinBy of no ints throws");
        Check(IsNoElements(Catch.Run(static () => NoItems().AsQuery().Aggregate(static (a, b) => a * b))), "Aggregate without a seed over no items throws");
        Check(Catch.Run(static () => Longs().AsQuery().Average()) is OverflowException, "Average of longs whose sum overflows throws");
        Check(Catch.Run(static () => Longs().AsQuery().Where(static x => true).Average()) is OverflowException, "and so does it after a Where, one item at a time");
        Exception? duplicate = Catch.Run(static () => s_amounts.AsQuery().ToDictionary(s_arena, static n => n % 2));
        Check(duplicate is ArgumentException && duplicate.Message == "An item with the same key has already been added. Key: 0", "ToDictionary throws on a key that comes twice");
        // A key selector that throws while the query sorts: the query is left
        // with no items, not half-made ones.
        var sorted = s_amounts.AsQuery().OrderBy(s_arena, static n => n > 100 ? throw new InvalidOperationException("no key") : n);
        Exception? noKey = Catch.Run(ref sorted, static (ref q) => q.MoveNext());
        Check(noKey is InvalidOperationException && !sorted.MoveNext(), "an OrderBy whose key selector threw has no items left");

        // string's argument checks (zerocore's ThrowHelpers.Fail) throw .NET's
        // exceptions, with .NET's messages, under Catch.Run.
        string? abc = Opaque(1) == 1 ? "abc" : null;
        e = Catch.Run(() => abc!.LastIndexOf('c', 3, 4, StringComparison.OrdinalIgnoreCase));
        Check(e is ArgumentOutOfRangeException, "string.LastIndexOf ignoring case refuses startIndex == Length");
        Check(abc!.LastIndexOf('c', 3, 4, StringComparison.CurrentCulture) == 2, "string.LastIndexOf in a culture takes startIndex == Length");
        e = Catch.Run(() => abc.IndexOf('a', 4));
        Check(e is ArgumentOutOfRangeException && e.Message.StartsWith("Index was out of range."), "string.IndexOf refuses a start past the end");
        e = Catch.Run(() => abc.Contains((string)null!));
        Check(e is ArgumentNullException && e.Message == "Value cannot be null. (Parameter 'value')", "string.Contains(null) throws ArgumentNullException");
        // .NET 11's messages for these checks, with the value that was wrong.
        e = Catch.Run(() => abc.IndexOf(new System.Text.Rune('a'), -1));
        Check(e?.Message == "startIndex ('-1') must be a non-negative value. (Parameter 'startIndex')" + Environment.NewLine + "Actual value was -1.",
            "string.IndexOf(Rune) names a negative start as .NET does");
        e = Catch.Run(() => abc.IndexOf(new System.Text.Rune('a'), 4));
        Check(e?.Message == "startIndex ('4') must be less than or equal to '3'. (Parameter 'startIndex')" + Environment.NewLine + "Actual value was 4.",
            "string.IndexOf(Rune) names a start past the end as .NET does");
        e = Catch.Run(() => abc.LastIndexOf(new System.Text.Rune('a'), 3));
        Check(e?.Message == "startIndex ('3') must be less than '3'. (Parameter 'startIndex')" + Environment.NewLine + "Actual value was 3.",
            "string.LastIndexOf(Rune) names a start at the end as .NET does");
        e = Catch.Run(() => abc.LastIndexOf('c', 3, 4, StringComparison.OrdinalIgnoreCase));
        Check(e?.Message == "startIndex ('3') must be less than '3'. (Parameter 'startIndex')" + Environment.NewLine + "Actual value was 3.",
            "string.LastIndexOf(char) ignoring case names its start as .NET does");
        e = Catch.Run(() => abc.CopyTo(1, new char[5], 0, 3));
        Check(e?.Message == "sourceIndex ('3') must be less than or equal to '2'. (Parameter 'sourceIndex')" + Environment.NewLine + "Actual value was 3.",
            "string.CopyTo names a count past the end as .NET does");
        e = Catch.Run(() => abc.ToCharArray(-1, 1));
        Check(e?.Message == "startIndex ('4294967295') must be less than or equal to '3'. (Parameter 'startIndex')" + Environment.NewLine + "Actual value was 4294967295.",
            "string.ToCharArray compares a negative start as uint, as .NET does");
        // A throw from inside string.Join's enumerator, after the text has
        // outgrown its stack buffer: Join's native buffer is freed by this mark.
        e = Catch.Run(() => string.Join(",", Parts()));
        Check(e is IOException && string.Join(",", ShortParts()) == "x,y", "a throw inside string.Join comes back, and Join still works");
        Check((object)"".ToCharArray() == (object)Array.Empty<char>() && (object)abc.ToCharArray(1, 0) == (object)Array.Empty<char>(),
            "an empty ToCharArray is the shared empty array");

        // The parameter an argument exception names, and the value that was
        // out of range, as .NET keeps them.
        string? badArgument = null;
        e = Catch.Run(() => ArgumentNullException.ThrowIfNull(NoText()));
        Check(e is ArgumentNullException { ParamName: "NoText()" }, "ArgumentNullException.ParamName is the argument's expression");
        // docs:param-name
        e = Catch.Run(() =>
            ArgumentOutOfRangeException.ThrowIfNegative(Opaque(-3)));
        if (e is ArgumentOutOfRangeException range)
            badArgument = $"{range.ParamName} was {range.ActualValue}";
        // badArgument is "Opaque(-3) was -3", as on .NET
        // docs:end
        Check(e is ArgumentOutOfRangeException { ParamName: "Opaque(-3)", ActualValue: -3 }
            && badArgument == "Opaque(-3) was -3",
            "ArgumentOutOfRangeException keeps ParamName and ActualValue");
        e = Catch.Run(() => abc.IndexOf('a', 5));
        Check(e is ArgumentOutOfRangeException { ParamName: "startIndex" }, "string.IndexOf names startIndex in ParamName");
        Check(new ArgumentException("m").ParamName == null && new ArgumentException("m", "p").ParamName == "p"
            && new ArgumentOutOfRangeException("p").ActualValue == null,
            "ArgumentException without a parameter has no ParamName");
        e = Catch.Run(() => abc.IndexOf('a', Opaque(5), StringComparison.OrdinalIgnoreCase));
        Check(e is ArgumentOutOfRangeException { ParamName: "startIndex", ActualValue: int and 5 },
            "string.IndexOf ignoring case keeps an int ActualValue, as .NET does");
        e = Catch.Run(() => Convert.FromHexString(NoText()!));
        Check(e is ArgumentNullException { ParamName: "s" } && e.Message == "Value cannot be null. (Parameter 's')",
            "Convert.FromHexString(null) names s, as .NET does");
        e = Catch.Run(() => abc.ToCharArray(Opaque(5), 0));
        Check(e is ArgumentOutOfRangeException { ActualValue: uint and 5 }, "string.ToCharArray compares as uint, so ActualValue is a uint");
        Check(new ArgumentNullException("items[\"')\"]").ParamName == "items[\"')\"]"
            && new ArgumentOutOfRangeException("f('x')", 3, "m").ParamName == "f('x')"
            && new ArgumentException("m", "").ParamName == ""
            && new ArgumentOutOfRangeException("p", "\nActual value was x", "m").ParamName == "p",
            "ParamName reads a name with \"')\" in it whole, as .NET keeps it");
        bool allNames = true;
        for (int i = 0; i < 40; i++)
            allNames &= new ArgumentException("m", "p" + i.ToString()).ParamName == "p" + i.ToString();
        Check(allNames, "ParamName past the names it keeps is still the name");

        // Contract.ForAll and Exists: results, stopping at the first answer,
        // and the argument checks in .NET's order (a reversed range before a
        // null predicate).
        int asked = 0;
        Check(Contract.ForAll(0, 0, _ => false) && !Contract.Exists(0, 0, _ => true)
            && Contract.ForAll(Numbers, _ => false) == false && Contract.ForAll(NoItems(), _ => false)
            && !Contract.Exists(NoItems(), _ => true),
            "Contract.ForAll/Exists over nothing: true and false");
        Check(Contract.ForAll(1, 4, i => i > 0) && !Contract.ForAll(1, 4, i => i != 2)
            && Contract.Exists(1, 4, i => i == 3) && !Contract.Exists(1, 4, i => i == 4)
            && Contract.ForAll(Numbers, n => n < 4) && Contract.Exists(Numbers, n => n == 2),
            "Contract.ForAll/Exists answer over ranges and collections");
        Check(!Contract.ForAll(0, 10, i => { asked++; return i < 2; }) && asked == 3
            && Contract.Exists(0, 10, i => { asked++; return i == 1; }) && asked == 5,
            "Contract.ForAll/Exists stop at the first answer");
        s_partsLeft = false;
        Check(Contract.Exists(Counted(), n => n == 1) && s_partsLeft,
            "Contract.Exists disposes the enumerator it stopped early");
        e = Catch.Run(() => Contract.ForAll(5, 1, null!));
        Check(e is ArgumentException and not ArgumentNullException
            && e.Message == "fromInclusive must be less than or equal to toExclusive.",
            "Contract.ForAll checks a reversed range before a null predicate, as .NET does");
        e = Catch.Run(() => Contract.Exists(1, 1, null!));
        Check(e is ArgumentNullException && e.Message == "Value cannot be null. (Parameter 'predicate')",
            "Contract.Exists names a null predicate");
        e = Catch.Run(() => Contract.ForAll<int>(null!, null!));
        Check(e is ArgumentNullException && e.Message == "Value cannot be null. (Parameter 'collection')",
            "Contract.ForAll checks the collection first");
        e = Catch.Run(() => Contract.Exists(Numbers, null!));
        Check(e is ArgumentNullException
            && e.Message == "Value cannot be null. (Parameter 'predicate')",
            "Contract.Exists over a collection names a null predicate");

        Console.WriteLine(s_failed == 0 ? "All checks passed." : s_failed + " checks failed.");
        return s_failed;
    }

    static void InvalidInputs()
    {
        Exception? e = Catch.Run(static () => Convert.FromHexString("abc"));
        Check(e is FormatException && e.Message == "The input is not a valid hex string as its length is not a multiple of 2.",
            "FromHexString rejects an odd length");
        e = Catch.Run(static () => Convert.FromHexString("xz"));
        Check(e is FormatException && e.Message == "The input is not a valid hex string as it contains a non-hex character.",
            "FromHexString rejects non-hex digits");
        const string BadBase64 = "The input is not a valid Base-64 string as it contains a non-base 64 character, "
            + "more than two padding characters, or an illegal character among the padding characters.";
        e = Catch.Run(static () => Convert.FromBase64String("not base64!"));
        Check(e is FormatException && e.Message == BadBase64, "FromBase64String rejects a bad length");
        e = Catch.Run(static () => Convert.FromBase64String("ab!d"));
        Check(e is FormatException && e.Message == BadBase64, "FromBase64String rejects a bad character");

        Arena arena = Arena.Create(1024);
        ArenaList<int> list = ArenaList<int>.Create(arena);
        list.Add(1);
        e = Catch.Run(() => list.Get(1));
        Check(e is ArgumentOutOfRangeException a && a.ParamName == "index"
            && e.Message == "Index was out of range. Must be non-negative and less than the size of the collection. (Parameter 'index')",
            "ArenaList.Get past the end names index");
        e = Catch.Run(() => list.Set(-1, 2));
        Check(e is ArgumentOutOfRangeException && list.Get(0) == 1, "ArenaList.Set rejects a negative index without writing");
        RefList<string> names = RefList<string>.Create(arena);
        e = Catch.Run(() => names.Set(0, "name"));
        Check(e is ArgumentOutOfRangeException && names.Count == 0, "RefList.Set checks the index before storing a handle");
        unsafe { arena.Destroy(); } // SAFETY: no collection is used again.

        const string NoMemory = "Insufficient memory to continue the execution of the program.";
        unsafe
        {
            e = Catch.Run(static () => { NativeMemory.Alloc(~(nuint)0 / 2, 4); });
            Check(e is OutOfMemoryException && e.Message == NoMemory, "NativeMemory.Alloc throws on size overflow");
            e = Catch.Run(static () => { NativeMemory.AllocZeroed(3, ~(nuint)0 / 2); });
            Check(e is OutOfMemoryException && e.Message == NoMemory, "NativeMemory.AllocZeroed throws on size overflow");
            e = Catch.Run(static () => { NativeMemory.AlignedAlloc(~(nuint)0 - 8, 64); });
            Check(e is OutOfMemoryException && e.Message == NoMemory, "NativeMemory.AlignedAlloc throws on size overflow");
            e = Catch.Run(static () => { NativeMemory.AlignedAlloc(16, 24); });
            Check(e is ArgumentException && e.Message == "The alignment must be a power of two.",
                "NativeMemory.AlignedAlloc rejects an invalid alignment");
            e = Catch.Run(static () => { NativeMemory.AlignedAlloc(16, 0); });
            Check(e is ArgumentException && e.Message == "The alignment must be a power of two.",
                "NativeMemory.AlignedAlloc rejects zero alignment");

            // SAFETY: only replace the owning pointer on success. Whichever
            // block we own still has at least one byte, and is freed once.
            nint block = (nint)NativeMemory.AlignedAlloc(16, 64);
            *(byte*)block = 42;
            e = Catch.Run(() => { block = (nint)NativeMemory.AlignedRealloc((void*)block, ~(nuint)0 - 8, 64); });
            Check(e is OutOfMemoryException && e.Message == NoMemory && *(byte*)block == 42,
                "NativeMemory.AlignedRealloc leaves the old block intact on overflow");
            NativeMemory.AlignedFree((void*)block);
        }
    }

    // Big enough to be still running on the I/O thread when the throw comes;
    // where there are no threads the write runs at once, and a small one
    // leaves a microcontroller's heap for the tests after it.
    static IEnumerable<string> Parts()
    {
        for (int i = 0; i < 100; i++)
            yield return "part";
        throw new IOException("enumerator failed");
    }

    static bool s_partsLeft;

    // 0, 1, 2; notes when the caller leaves it (Dispose runs the finally).
    static IEnumerable<int> Counted()
    {
        try
        {
            for (int i = 0; i < 3; i++)
                yield return i;
        }
        finally
        {
            s_partsLeft = true;
        }
    }

    static IEnumerable<string> ShortParts()
    {
        yield return "x";
        yield return "y";
    }

    static int AsyncWriteSize => Parallel.ProcessorCount > 1 ? 200_000 : 2_000;

    static long Length(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read);
        return file.Length;
    }

    // Where the next Arena.Scratch call's memory starts.
    static nint ScratchStart()
    {
        nint start = 0;
        Arena.Scratch(ref start, static (scoped ScratchScope s, ref nint where) =>
        {
            Span<byte> span = s.AllocSpan<byte>(1);
            unsafe { where = (nint)Unsafe.AsPointer(ref span[0]); } // SAFETY: only the address is kept, as a number
        });
        return start;
    }
}
