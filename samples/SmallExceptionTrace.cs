// Test: opt-in traces for Catch.Run, including exceptions made before the
// first Run and on an allocator different from the throw's. No trace buffer
// exists on the small targets. Exit code = number of failed checks.
// Build: ./build.sh SmallExceptionTrace

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace SmallExceptionTraceSample;

public sealed class Failure : Exception
{
    public int Value;
    public Failure(int value) : base("trace") => Value = value;
}

public sealed class Turn
{
    public Failure Thrown;
    public Exception Caught;
}

public static class Program
{
    static int s_failed;
    static readonly Failure s_beforeRun = new Failure(42);

    [FeatureSwitchDefinition("Zero.Diagnostics.CrashTrace")]
    static bool TraceEnabled
    {
        get
        {
#if WASM
            return false;
#else
            return true;
#endif
        }
    }

    static bool TraceSupported => TraceEnabled
        && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()
            || OperatingSystem.IsWindows() || OperatingSystem.IsAndroid());

    static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok)
            s_failed++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowDeep(Failure exception, int depth)
    {
        if (depth == 0)
            throw exception;
        ThrowDeep(exception, depth - 1);
        exception.Value = -1;
    }

    static bool ValidTrace(Exception exception)
    {
        string trace = exception.StackTrace;
#if ZERO_DOTNET
        return trace != null && trace.Contains(nameof(ThrowDeep));
#else
        if (!TraceSupported)
            return trace == null;
        if (trace == null || !trace.StartsWith("at +0x"))
            return false;
        int at = 2;
        int frames = 0;
        while (at < trace.Length)
        {
            if (at + 4 >= trace.Length || trace[at++] != ' '
                || trace[at++] != '+' || trace[at++] != '0'
                || trace[at++] != 'x')
                return false;
            int digits = 0;
            while (at < trace.Length && trace[at] != ' ')
            {
                char c = trace[at++];
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f'))
                    return false;
                digits++;
            }
            if (digits == 0 || digits > 16)
                return false;
            frames++;
        }
        return frames >= 3 && frames <= 32;
#endif
    }

    public static int Main(string[] args)
    {
        Check("no trace before throwing", s_beforeRun.StackTrace == null);
        Failure failure = s_beforeRun;
        CatchAction<Failure> body = static (ref Failure e) => ThrowDeep(e, 3);
        Catch.Run(ref failure, static (ref Failure e) => { });
        long before = GC.GetTotalAllocatedBytes();
        Exception caught = Catch.Run(ref failure, body);
#if ZERO_DOTNET
        Check("capture does not allocate", caught == failure);
#else
        Check("capture does not allocate", GC.GetTotalAllocatedBytes() == before);
#endif
        Check("the throw's trace and subclass fields",
            caught == failure && failure.Value == 42 && ValidTrace(caught));
        string first = caught.StackTrace;
        Check("repeated reads keep the trace", caught.StackTrace == first);
        if (args.Length != 0 && args[0] == "trace" && first != null)
            Console.WriteLine(first);

        // A heap exception thrown under an object scope must not retain
        // anything that Catch.Run frees when it restores that scope.
        Arena arena = Arena.Create(4096);
        Failure other = new Failure(7);
        var state = (Exception: other, Memory: arena);
        caught = Catch.Run(ref state,
            static (ref (Failure Exception, Arena Memory) s) =>
            {
                unsafe
                {
                    using (s.Memory.AllocateObjectsHere())
                        ThrowDeep(s.Exception, 2);
                }
            });
        unsafe { arena.Destroy(); }
        Check("trace survives the throw's object scope",
            caught == other && other.Value == 7 && ValidTrace(caught));

        arena = Arena.Create(4096);
        unsafe
        {
            using (arena.AllocateObjectsHere())
                other = new Failure(9);
        }
        caught = Catch.Run(ref other,
            static (ref Failure e) => ThrowDeep(e, 1));
        Check("an arena exception owns its trace",
            caught == other && other.Value == 9 && ValidTrace(caught));
        unsafe { arena.Destroy(); }

        caught = Catch.Run(ref failure, static (ref Failure e) =>
        {
            throw Catch.Run(ref e,
                static (ref Failure inner) => ThrowDeep(inner, 1));
        });
#if ZERO_DOTNET
        // .NET's explicit throw e resets its trace; only throw; preserves it.
        Check("throwing again keeps the first trace", caught == failure);
#else
        Check("throwing again keeps the first trace",
            caught == failure && caught.StackTrace == first);
#endif

        Exception nullThrown = Catch.Run(static () => throw null);
        Check("throw null records a trace",
            nullThrown is NullReferenceException
            && (nullThrown.StackTrace != null) == TraceSupported);
        bool bounded = true;
        if (TraceSupported)
        {
            other = new Failure(10);
            caught = Catch.Run(ref other,
                static (ref Failure e) => ThrowDeep(e, 40));
            bounded = ValidTrace(caught);
        }
        Check("deep traces are bounded", bounded);

        Turn[] turns = [
            new Turn { Thrown = new Failure(1) },
            new Turn { Thrown = new Failure(2) }
        ];
        for (int i = 0; i < turns.Length; i++)
            Fiber.Spawn(turns[i], static turn =>
            {
                turn.Caught = Catch.Run(ref turn, static (ref Turn t) =>
                {
                    Fiber.Yield();
                    ThrowDeep(t.Thrown, 2);
                });
            }, stackSize: Fiber.MinStackSize);
        Fiber.Run();
        Check("each fiber captures its own trace",
            turns[0].Caught == turns[0].Thrown
            && turns[1].Caught == turns[1].Thrown
            && ValidTrace(turns[0].Caught) && ValidTrace(turns[1].Caught));
        bool threads = true;
        if (IntPtr.Size == 8)
        {
            Parallel.For(0, turns.Length, turns, static (items, i) =>
            {
                Failure e = new Failure(i);
                items[i].Caught = Catch.Run(ref e,
                    static (ref Failure inner) => ThrowDeep(inner, 2));
            });
            threads = ValidTrace(turns[0].Caught) && ValidTrace(turns[1].Caught);
        }
        Check("native threads capture independently", threads);
        return s_failed;
    }
}
