// The same checks with zerocore's AsyncLocal and .NET's, on both schedulers.
using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace AsyncLocalsSample;

public static class Program
{
    static readonly AsyncLocal<int> s_id = new();
    static readonly AsyncLocal<int> s_other = new();
    static readonly AsyncLocal<string?> s_name = new();
    static readonly AsyncLocal<(long, string)> s_pair = new();
    static int s_failures;

    static void Check(bool ok, string name)
    {
        if (!ok)
        {
            Out.Line("  failed: " + name);
            s_failures++;
        }
    }

    static async ValueTask<int> Child(int id, CultureInfo parent)
    {
        bool inherited = s_id.Value == 1 && s_name.Value == "parent"
            && ReferenceEquals(CultureInfo.CurrentCulture, parent);
        s_id.Value = id;
        s_name.Value = null;
        s_pair.Value = (id, "child");
        var mine = (CultureInfo)parent.Clone();
        var ui = (CultureInfo)parent.Clone();
        CultureInfo.CurrentCulture = mine;
        CultureInfo.CurrentUICulture = ui;
        await Task.Yield();
        bool isolated = s_id.Value == id && s_name.Value == null
            && s_pair.Value.Item1 == id && s_pair.Value.Item2 == "child"
            && ReferenceEquals(CultureInfo.CurrentCulture, mine)
            && ReferenceEquals(CultureInfo.CurrentUICulture, ui);
        s_id.Value += 10;
        await Task.Delay(1).ConfigureAwait(false);
        return inherited && isolated && s_other.Value == 42 ? s_id.Value : -1;
    }

    // OnCompleted is arbitrary user code. The async method should resume
    // with the values it had before registration, even on a dedicated fiber.
    readonly struct ChangesDuringRegistration : INotifyCompletion
    {
        public ChangesDuringRegistration GetAwaiter() => this;
        public bool IsCompleted => false;
        public void OnCompleted(Action resume)
        {
            s_id.Value = 55;
            resume();
        }
        public void GetResult() { }
    }

    static async Task<int> Custom()
    {
        s_id.Value = 6;
        await new ChangesDuringRegistration();
        return s_id.Value;
    }

    static async Task Change(bool fail)
    {
        s_id.Value = 99;
        if (fail)
        {
            await Task.Yield();
            throw new InvalidOperationException("child");
        }
        await Task.CompletedTask;
    }

#if !ZERO_DOTNET_BCL
    [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder<>))]
    static async Task<int> Dedicated()
    {
        s_id.Value = 5;
        await Task.Yield();
        s_id.Value++;
        await new ChangesDuringRegistration();
        return s_id.Value;
    }
#endif

#if ZERO_DOTNET
    static async Task<int> SuppressedChild(Task gate, int id)
    {
        bool suppressed = ExecutionContext.IsFlowSuppressed();
        s_id.Value = id;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        await gate.ConfigureAwait(false);
        int before = s_id.Value;
        s_id.Value = id;
        return suppressed && !ExecutionContext.IsFlowSuppressed() ? before : -1;
    }

    static async Task Suppressed()
    {
        // Exercise queued resumptions on both schedulers. BCL SetResult
        // can otherwise run the first child inline in the caller's context.
#if ZERO_DOTNET_BCL
        var source = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
#else
        var source = new TaskCompletionSource<int>();
#endif
        var parent = CultureInfo.CurrentCulture;
        Task<int> a, b;
        using (ExecutionContext.SuppressFlow())
        {
            a = SuppressedChild(source.Task, 10);
            b = SuppressedChild(source.Task, 20);
            Check(ExecutionContext.IsFlowSuppressed() && s_id.Value == 8
                && ReferenceEquals(CultureInfo.CurrentCulture, parent), "suppressed caller");
        }
        source.SetResult(0);
        int first = await a, second = await b;
        Check(first == 0 && second == 0 && s_id.Value == 8, "suppressed siblings");
    }
#endif

    // An invalid callback must not retain a captured map after the caller
    // clears its local. DebugChecks catches even an unreachable share.
    static void NullContinuation()
    {
        bool before = Arena.DebugChecks;
        Arena.DebugChecks = true;
        var local = new AsyncLocal<object?>();
        Arena arena = Arena.Create(1024, "null continuation");
        Arena.ObjectScope objects;
        unsafe { objects = arena.AllocateObjectsHere(); }
        using (objects)
            local.Value = new object();
        var pending = new TaskCompletionSource<int>();
        Check(Catch.Run(() => Task.CompletedTask.GetAwaiter().OnCompleted(null!))
            is ArgumentNullException, "null callback on completed task");
        Check(Catch.Run(() => pending.Task.GetAwaiter().OnCompleted(null!))
            is ArgumentNullException, "null callback on pending task");
        Check(Catch.Run(() => Task.Yield().GetAwaiter().UnsafeOnCompleted(null!))
            is ArgumentNullException, "null yield callback");
        local.Value = null;
        unsafe { arena.Destroy(); } // SAFETY: no callback was registered
        Arena.DebugChecks = before;
    }

    public static async Task<int> Main()
    {
        Check(s_id.Value == 0 && s_name.Value == null, "defaults");
        s_id.Value = 1;
        s_name.Value = "parent";
        s_other.Value = 42;
        var parent = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        CultureInfo.CurrentCulture = parent;
        CultureInfo.CurrentUICulture = parent;
        var a = Child(2, parent);
        var b = Child(3, parent);
        Check(s_id.Value == 1 && s_name.Value == "parent", "caller before await");
        s_id.Value = 4;
        s_other.Value = 43;
        Check(await a == 12 && await b == 13, "siblings and repeated waits");
        Check(s_id.Value == 4 && s_other.Value == 43 && s_pair.Value.Item2 == null
            && ReferenceEquals(CultureInfo.CurrentCulture, parent)
            && ReferenceEquals(CultureInfo.CurrentUICulture, parent), "caller after await");
        await Change(false);
        Check(s_id.Value == 4, "synchronous completion");
        Exception? error = await Catch.RunAsync(() => Change(true));
        Check(error is InvalidOperationException && s_id.Value == 4, "fault");
        var source = new TaskCompletionSource<int>();
        var observed = new TaskCompletionSource<int>();
        source.Task.GetAwaiter().OnCompleted(() =>
        {
            int id = s_id.Value;
            s_id.Value = 100;
            observed.SetResult(id);
        });
        s_id.Value = 9;
        source.SetResult(0);
        Check(await observed.Task == 4 && s_id.Value == 9, "manual continuation");
        s_id.Value = 4;
        Task<int> work = Task.Run(async () =>
        {
            int before = s_id.Value;
            s_id.Value = 7;
            await Task.Yield();
            return before * 10 + s_id.Value;
        });
        s_id.Value = 8;
        Check(await Custom() == 6 && s_id.Value == 8, "custom awaiter");
        Check(await work == 47 && s_id.Value == 8, "Task.Run captures at submission");
#if !ZERO_DOTNET_BCL
        Check(await Dedicated() == 6 && s_id.Value == 8, "dedicated fiber");
#endif
#if ZERO_DOTNET
        await Suppressed();
#endif
        NullContinuation();
        Out.Line(s_failures == 0 ? "async locals ok" : "async locals failed");
        return s_failures;
    }
}
