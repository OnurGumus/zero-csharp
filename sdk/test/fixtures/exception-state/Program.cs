using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

sealed class Box<T>(T value)
{
    public int Cleanups;

    public TResult Read<TResult>(Func<T, TResult> read, TResult fallback)
    {
        try { return read(value); }
        catch (FormatException) { return fallback; }
        finally { Cleanups++; }
    }
}

sealed class ManualEnumerator : System.Collections.IEnumerator, IDisposable
{
    public object Current => this;
    public bool MoveNext() => false;
    public void Reset() { }
    public bool Disposed;

    public void Dispose()
    {
        try { throw new FormatException(); }
        finally { Disposed = true; }
    }
}

static class Program
{
    static int order;
    static int deferred;

    static int CatchOutside(int i)
    {
        try
        {
            using var scope = Temporary.Open();
            return new int[] { 42 }[i];
        }
        catch (IndexOutOfRangeException) { return -1; }
    }

    static int CatchInside(int i)
    {
        using var scope = Temporary.Open();
        int[] cells = new int[] { 42 };
        int result;
        try { result = cells[i]; }
        catch (FormatException) { throw; }
        catch (IndexOutOfRangeException) { result = cells[0] + 1; }
        finally { cells[0] = 43; }
        return result + cells[0];
    }

    static int FailInHelper(string text) =>
        throw new InvalidOperationException(text.Trim());

    static object[] Allocate(bool fail)
    {
        if (fail) throw new InvalidOperationException();
        return new object[1];
    }

    static bool Fill(bool fail)
    {
        try
        {
            using var scope = Temporary.Open();
            var items = Allocate(fail);
            items[0] = new int[1];
            return items[0] != null;
        }
        catch (InvalidOperationException) { return false; }
    }

    static int ClearBeforeFinally(object[] output, long n)
    {
        using var scope = Temporary.Open();
        int[] cells = null;
        int result;
        // Allocation can fail before assignment. The local moves and
        // unchecked conversion cannot transfer control to the finally.
        try
        {
            cells = new int[1];
            result = unchecked((int)n);
            cells = null;
        }
        finally { output[0] = cells; }
        return result;
    }

    static void ClearDuringUnwind(object[] output, int i)
    {
        using var scope = Temporary.Open();
        int[] cells = null;
        try
        {
            try { cells = new int[1]; cells[i] = 42; }
            finally { cells = null; }
        }
        catch (IndexOutOfRangeException) { output[0] = cells; }
    }

    static string Promoted(string text)
    {
        try
        {
            using var scope = Temporary.Open();
            try
            {
                if (text.Length == 0) throw new InvalidOperationException("empty");
                _ = FailInHelper(text);
                return "missed";
            }
            catch (InvalidOperationException) { throw; }
        }
        catch (InvalidOperationException error) { return error.Message; }
    }

#if REJECT
    static object saved;

    static object[] Borrow(bool fail, object[] items)
    {
        if (fail) throw new InvalidOperationException();
        return items;
    }

    static void FillBorrowed(bool fail, object[] items)
    {
        using var scope = Temporary.Open();
        try { Borrow(fail, items)[0] = new int[1]; }
        catch (InvalidOperationException) { }
    }

    static void ClearSometimes(int i, bool clear)
    {
        using var scope = Temporary.Open();
        int[] cells = null;
        try
        {
            try { cells = new int[1]; cells[i] = 42; }
            finally { if (clear) cells = null; }
        }
        catch { saved = cells; }
    }

    static void ReadAfterDisposal(int i)
    {
        int[] cells = null;
        try
        {
            using var scope = Temporary.Open();
            cells = new int[1];
            cells[i] = 1;
        }
        catch { saved = cells; }
    }

    static void SaveError(int i)
    {
        using var scope = Temporary.Open();
        try { _ = new int[] { 42 }[i]; }
        catch (Exception error) { saved = error; }
    }

    static void RejectedFilter(int i)
    {
        // Check the IL before native lowering (which rejects C# filters).
        // Only the filter writes seen, and only the outer catch reads it.
        using var scope = Temporary.Open();
        Exception seen = null;
        try
        {
            try { _ = new int[] { 42 }[i]; }
            catch (Exception error) when ((seen = error) == null) { }
        }
        catch { saved = seen; }
    }

    static int ReadInCatch(int[] cells, int i)
    {
        using var scope = Temporary.Open();
        var counts = new Dictionary<string, int>();
        var keys = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(
            keys, "a".AsSpan(), out _);
        try { return cells[i]; }
        catch (IndexOutOfRangeException) { return slot; }
    }

    static void WriteInFinally(int[] cells, int i)
    {
        using var scope = Temporary.Open();
        var counts = new Dictionary<string, int>();
        var keys = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(
            keys, "a".AsSpan(), out _);
        try { _ = cells[i]; }
        finally { slot = 42; }
    }

    static void SaveBeforeClear(int i)
    {
        using var scope = Temporary.Open();
        int[] cells = null;
        try
        {
            cells = new int[1];
            cells[i] = 1;
            cells = null;
        }
        catch { saved = cells; }
    }

    static void SaveFromFinally(int i)
    {
        using var scope = Temporary.Open();
        int[] cells = null;
        try
        {
            try { _ = new int[] { 42 }[i]; }
            finally { cells = new int[1]; }
        }
        catch { saved = cells; }
    }
#endif

    static int InScope(int index)
    {
        using var scope = Temporary.Open();
        // Both user finally blocks can start at the same IL offset as
        // the compiler's disposal. All three must run on their own paths.
        try
        {
            try { return new int[] { 42 }[index]; }
            finally { order++; }
        }
        finally { order += 10; }
    }

    static async Task<int> Resume()
    {
        try
        {
            Catch.Defer(() => deferred++);
            await Task.Yield();
            throw new FormatException();
        }
        catch (FormatException) { order = 1; return 42; }
        finally { order = order * 10 + 2; }
    }

    static async Task Fail()
    {
        try
        {
            Catch.Defer(() => deferred++);
            await Task.Yield();
            throw new ArgumentException();
        }
        finally { order = order * 10 + 3; }
    }

    static bool MonitorFinally(bool attempt)
    {
        object gate = new object();
        bool taken = false;
        try
        {
            if (attempt) Monitor.TryEnter(gate, ref taken);
            else Monitor.Enter(gate, ref taken);
            throw new FormatException();
        }
        catch (FormatException)
        {
            if (!taken || !Monitor.IsEntered(gate)) return false;
        }
        finally
        {
            if (taken) Monitor.Exit(gate);
        }
        return !Monitor.IsEntered(gate);
    }

    static bool DirectMonitorFinally(object gate)
    {
        try
        {
            Monitor.Enter(gate);
            throw new FormatException();
        }
        catch (FormatException)
        {
            if (!Monitor.IsEntered(gate)) return false;
        }
        finally { Monitor.Exit(gate); }
        return !Monitor.IsEntered(gate);
    }

    static readonly object s_gate = new();

    static bool StaticMonitorFinally()
    {
        try
        {
            Monitor.Enter(s_gate);
            throw new FormatException();
        }
        catch (FormatException)
        {
            if (!Monitor.IsEntered(s_gate)) return false;
        }
        finally { Monitor.Exit(s_gate); }
        return !Monitor.IsEntered(s_gate);
    }

    static bool TryMonitorFinally(object gate, bool expected)
    {
        var abandoned = new Lock();
        bool taken = false;
        try
        {
            // On failure the newest entry still belongs to abandoned.
            abandoned.Enter();
            taken = Monitor.TryEnter(gate);
            throw new FormatException();
        }
        catch (FormatException)
        {
            if (taken != expected || Monitor.IsEntered(gate) != taken ||
                abandoned.IsHeldByCurrentThread) return false;
        }
        finally { if (taken) Monitor.Exit(gate); }
        return !Monitor.IsEntered(gate);
    }

    static bool ContendedMonitor()
    {
        bool passed = false;
        lock (s_gate)
        {
            Fiber.Spawn(0, _ => passed = TryMonitorFinally(s_gate, false));
            Fiber.Run();
        }
        return passed;
    }

    sealed class Holder
    {
        public readonly Lock Gate = new();
    }

    static bool LockFinally(Holder owner, Holder other, bool attempt)
    {
        bool taken = false;
        try
        {
            if (attempt) taken = owner.Gate.TryEnter(0);
            else { owner.Gate.Enter(); taken = true; }
            // Same field on a different instance, with no pending Exit.
            other.Gate.Enter();
            throw new FormatException();
        }
        catch (FormatException)
        {
            if (!taken || !owner.Gate.IsHeldByCurrentThread ||
                other.Gate.IsHeldByCurrentThread) return false;
        }
        finally { if (taken) owner.Gate.Exit(); }
        return !owner.Gate.IsHeldByCurrentThread;
    }

    static bool ScopedLock(bool rewind)
    {
        Arena arena = Arena.Create(1024);
        Arena.ObjectScope before;
        unsafe { before = arena.AllocateObjectsHere(); } // SAFETY: closed before Destroy.
        var outer = new Lock();
        outer.Enter();
        try
        {
            try
            {
                // SAFETY: the dictionary stays inside the object scope.
                unsafe
                {
                    if (rewind)
                    {
                        using var scope = arena.OpenObjectScope();
                        _ = new ConcurrentDictionary<int, int>()[1];
                    }
                    else
                    {
                        using var scope = arena.OpenScope();
                        _ = new ConcurrentDictionary<int, int>()[1];
                    }
                }
                return false;
            }
            finally { outer.Exit(); }
        }
        catch (KeyNotFoundException)
        {
            bool released = !outer.IsHeldByCurrentThread;
            before.Dispose();
            unsafe { arena.Destroy(); } // SAFETY: both scopes have closed.
            return released;
        }
    }


    static bool LockRecovery()
    {
        var gate = new Lock();
        var dictionary = new ConcurrentDictionary<int, int>();
        gate.Enter();
        try
        {
            // A successful nested try hands its acquisitions to this catch.
            // Exceed the inline list and leave the enclosing Enter intact.
            try { for (int i = 0; i < 6; i++) gate.Enter(); }
            catch (FormatException) { return false; }
            lock (new object()) { _ = dictionary[1]; }
            return false;
        }
        catch (KeyNotFoundException)
        {
            if (!gate.IsHeldByCurrentThread) return false;
        }
        gate.Exit();
        if (gate.IsHeldByCurrentThread) return false;

        // The current thread could re-enter a leaked dictionary lock.
        // A fiber has a different owner and cannot.
        int count = -1;
        Fiber.Spawn(0, _ => count = dictionary.Count);
        Fiber.Run();
        return count == 0;
    }

    static int index = 1;

    static void ScratchFailure(ScratchScope inner)
    {
        inner.AllocSpan<byte>(64);
        throw new FormatException();
    }

    static int NestedScratch(ScratchScope outer)
    {
        Span<int> saved = default;
        try
        {
            saved = outer.AllocSpan<int>(1);
            saved[0] = 42;
            Arena.Scratch(ScratchFailure);
            return 1;
        }
        catch (FormatException) { outer.AllocSpan<int>(1)[0] = 1; }
        try { Arena.ScratchOnStack(1024, ScratchFailure); return 2; }
        catch (FormatException) { outer.AllocSpan<int>(1)[0] = 2; }
        return saved[0] == 42 ? 0 : 3;
    }

    static bool WorkerHandlers()
    {
        // First entry on a new worker must not create a managed object.
        int[] values = new int[4096];
        Action<int[], int> work = static (items, i) =>
        {
            try { items[i] = i; }
            finally { items[i]++; }
        };
        long before = GC.GetTotalAllocatedBytes();
        Parallel.For(0, values.Length, values, work);
        if (GC.GetTotalAllocatedBytes() != before) return false;
        for (int i = 0; i < values.Length; i++)
            if (values[i] != i + 1) return false;
        return true;
    }

    static int Main()
    {
        // No Catch.Run or earlier throw may prime the temporary tracker.
        Temporary.Run(static () => new int[] { 42 }[0]);
        nuint capacity = Temporary.AsyncHandler.RetainedCapacity;
        try { Temporary.Run(static () => new int[] { 42 }[index]); return 9; }
        catch (IndexOutOfRangeException) { }
        if (Temporary.AsyncHandler.RetainedCapacity != capacity) return 10;
        if (capacity == 0 && !Arena.DebugChecks && Arena.PageProtection == PageProtection.None)
            return 11;

        if (CatchOutside(0) != 42 || CatchOutside(1) != -1 ||
            CatchInside(0) != 85 || CatchInside(1) != 86) return 22;
        string message = Promoted("  copied  ");
        if (Promoted("  reused  ") != "reused" || message != "copied" ||
            Promoted("") != "empty") return 23;
        if (!Fill(false) || Fill(true)) return 24;
        object[] output = new object[] { "unchanged" };
        if (ClearBeforeFinally(output, 0x10000002aL) != 42 ||
            output[0] != null) return 25;
        output[0] = "unchanged";
        ClearDuringUnwind(output, 1);
        if (output[0] != null) return 26;

        // The first scratch call can itself be the abandoned stack buffer.
        try { Arena.ScratchOnStack(1024, ScratchFailure); return 12; }
        catch (FormatException) { }
        if (Arena.Scratch(NestedScratch) != 0) return 13;

        // Check promotion of an exception that outlives its scope.
        try { InScope(1); return 1; }
        catch (IndexOutOfRangeException error)
        {
            if (order != 11 || InScope(0) != 42 || order != 22 || error.Message == null)
                return 2;
        }
        if (!LockRecovery()) return 17;
        if (!MonitorFinally(false) || !MonitorFinally(true) ||
            !DirectMonitorFinally(new object())) return 18;
        if (!StaticMonitorFinally() || !TryMonitorFinally(s_gate, true) ||
            !ContendedMonitor()) return 20;
        if (!LockFinally(new Holder(), new Holder(), false) ||
            !LockFinally(new Holder(), new Holder(), true)) return 21;
        if (!ScopedLock(true) || !ScopedLock(false)) return 19;
        var number = new Box<int>(42);
        if (number.Read(x => x + 1, 0) != 43 || number.Cleanups != 1) return 3;
        var text = new Box<string>("bad");
        if (text.Read(x => int.Parse(x), -1) != -1) return 4;
        if (text.Read(x => x, "") != "bad" || text.Cleanups != 2) return 5;
        if (Resume().Result != 42 || order != 12 || deferred != 0) return 6;
        if (Catch.RunAsync(Fail).Result is not ArgumentException) return 7;
        if (order != 123 || deferred != 1) return 8;
        var enumerator = new ManualEnumerator();
        try { enumerator.Dispose(); return 14; }
        catch (FormatException) { if (!enumerator.Disposed) return 15; }
        if (!WorkerHandlers()) return 16;
        Console.WriteLine("PASS");
        return 0;
    }
}
