using System;

sealed class NativeFailure() : System.ComponentModel.Win32Exception(2, "missing")
{
    public override int ErrorCode => -1;
}

sealed class Program
{
    static int order;
    static readonly Exception original = new ArgumentNullException("x");
    string trace;
    int offset = 3;

    static void Step(int n) => order = order * 10 + n;

    struct Token(int id) : IDisposable
    {
        public void Dispose() => Step(id);
    }

    static void Fail() => throw original;

    int Load(ref int count, bool fail)
    {
        using var token = new Token(4);
        try
        {
            count += offset;
            Step(1);
            if (fail) Fail();
            return count;
        }
        catch (FormatException) { return -1; }
        catch (ArgumentException e)
        {
            if (e != original) return -2;
            Step(2);
            trace = e.StackTrace;
            throw;
        }
        finally { Step(3); }
    }

    static void Loop()
    {
        for (int i = 0; i < 3; i++)
        {
            try
            {
                if (i == 0) continue;
                if (i == 1) break;
                Step(9);
            }
            finally { Step(i + 1); }
        }
    }

    static void Siblings()
    {
        try { Fail(); }
        catch (ArgumentNullException) { Step(1); throw new FormatException(); }
        catch (FormatException) { Step(2); }
        finally { Step(3); }
    }

    static void Rethrow()
    {
        try { Fail(); }
        catch (ArgumentException)
        {
            try { throw; }
            finally { Step(1); }
        }
    }

    static void NestedLoop()
    {
        for (int i = 0; i < 3; i++)
        {
            try
            {
                using var token = new Token(1);
                if (i == 0) continue;
                if (i == 1) break;
                Step(9);
            }
            finally { Step(2); }
        }
    }

    // docs:parse
    static int Parse(string text)
    {
        try { return int.Parse(text); }
        catch (FormatException) { return -1; }
    }
    // docs:end

    static void Replace()
    {
        try { throw original; }
        finally { throw new InvalidOperationException(); }
    }

    static void Registered()
    {
        try
        {
            Catch.Defer(() => Step(3));
            Step(1);
            Fail();
        }
        finally { Step(2); }
    }

    static void Handled()
    {
        try { Registered(); }
        catch (ArgumentException) { Step(4); }
    }

#if ITERATOR
    static System.Collections.Generic.IEnumerable<int> Iterator()
    {
        try { yield return 42; }
        finally { Step(1); }
    }
#endif

#if STACK_BUFFER
    static int StackBuffer()
    {
        try
        {
            Span<byte> bytes = stackalloc byte[16];
            return bytes.Length;
        }
        finally { Step(1); }
    }
#endif

#if FILTER
    static bool Match() => order == 0;
    static void Filter()
    {
        try { Fail(); }
        catch (ArgumentException) when (Match()) { }
    }
#endif

    public static int Main()
    {
        // Run both groups by default. On a C64 each fits on its own.
#if !CATCH_API_ONLY
        var job = new Program();
        int n = 0;
        if (job.Load(ref n, false) != 3 || n != 3 || order != 134) return 1;
        order = 0;
        try
        {
            job.Load(ref n, true);
            return 2;
        }
        catch (ArgumentNullException ex)
        {
            // .NET appends the caller on rethrow. Zero captures the full
            // trace at the original throw, on targets with trace support.
            if (ex != original) return 3;
            if (job.trace != null && (ex.StackTrace == null ||
                !ex.StackTrace.StartsWith(job.trace, StringComparison.Ordinal)))
                return 3;
        }
        if (n != 6 || order != 1234) return 4;
        order = 0;
        Loop();
        if (order != 12) return 5;
        order = 0;
        NestedLoop();
        if (order != 1212) return 13;
        if (Parse("bad") != -1 || Parse("42") != 42) return 14;
#endif
#if !HANDLERS_ONLY
        if (Catch.Run(Replace) is not InvalidOperationException) return 6;
        order = 0;
        if (Catch.Run(Registered) != original || order != 123) return 7;
        order = 0;
        if (Catch.Run(Handled) != null || order != 124) return 8;
        try
        {
            if (Catch.Run(Fail) != original) return 9;
        }
        catch { return 10; }
        order = 0;
        if (Catch.Run(Siblings) is not FormatException || order != 13) return 11;
        order = 0;
        if (Catch.Run(Rethrow) != original || order != 1) return 12;
#endif
#if !HANDLERS_ONLY && !CATCH_API_ONLY
        var failure = new NativeFailure();
        if (failure.NativeErrorCode != 2 || failure.ErrorCode != -1) return 15;
#endif
        Console.WriteLine("PASS");
        return 0;
    }
}
