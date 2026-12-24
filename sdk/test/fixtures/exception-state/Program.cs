using System;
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
