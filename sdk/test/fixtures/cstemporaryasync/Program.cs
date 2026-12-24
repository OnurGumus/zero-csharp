using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
#if LEAK || HELPER_LEAK
    static List<int> saved;
#endif
    static readonly TaskCompletionSource<int> Resume = new();

#if MACHINE_CTOR || MACHINE_STEP
    // The checker must verify how the builder actually constructs and
    // invokes the machine, even when both compiler attributes are present.
    [CompilerGenerated]
    sealed class Manual : IAsyncStateMachine
    {
        public AsyncTaskMethodBuilder<int> Builder;

#if MACHINE_CTOR
        public Manual() { _ = Task.Run(Work); }
#endif
        public void MoveNext() { }
#if MACHINE_STEP
        void IAsyncStateMachine.MoveNext() { _ = Task.Run(Work); }
#endif
        public void SetStateMachine(IAsyncStateMachine machine) { }
    }

    [AsyncStateMachine(typeof(Manual))]
    static Task<int> ManualHandler(int id)
    {
        var machine = new Manual();
        machine.Builder = AsyncTaskMethodBuilder<int>.Create();
        machine.Builder.Start(ref machine);
        return machine.Builder.Task;
    }
#endif

    // A single request owns all three state machines. Exercise faults
    // and a suspended cancellation at the innermost wait.
    static async Task<int> ReadAsync(int id)
    {
        var values = new List<int> { id };
        await Task.Yield();
#if HELPER_LEAK
        saved = values;
#elif HELPER_DETACH
        _ = Task.Run(Work);
#elif HELPER_CYCLE
        return await ReadAsync(id);
#endif
        if (id == -9) values.Add(await Resume.Task);
        if (id == -2) throw new InvalidOperationException(string.Concat("af", "ter"));
        return values[0];
    }

    static async Task<int> OffsetAsync()
    {
        await Task.Yield();
        return 0;
    }

    static async Task<int> LoadAsync(int id)
    {
        int offset = await OffsetAsync();
        return await ReadAsync(id + offset);
    }

    static async Task<int> Handle(int id)
    {
        var items = new List<int> { id };
        if (id == -1) throw new InvalidOperationException("before");
        if (id == 0) return 0;
        await Task.Yield();
        items.Add(await LoadAsync(id));
#if HELPER_DROP
        _ = LoadAsync(id);
#elif HELPER_AWAITER
        _ = LoadAsync(id).GetAwaiter().IsCompleted;
#elif HELPER_LATER
        var pending = LoadAsync(id);
        await Task.Yield();
        items.Add(await pending);
#endif
#if LEAK
        saved = items;
#elif DETACH
        _ = Task.Run(Work);
#elif FIBER
        Fiber.Spawn(1, static _ => Work());
#elif THREAD
        _ = Task.RunOnThread(Work);
#elif OPAQUE
        // The object overload can invoke arbitrary ToString implementations.
        Console.WriteLine(items);
#elif REGISTER
        Temporary.Delay(1, Provider).GetAwaiter().OnCompleted(null);
#elif IGNORE
        _ = Task.Delay(10);
#endif
        await Task.Yield();
        var copy = new List<int> { items[0] };
        return copy[0] + items.Count;
    }

    sealed class ManualClock : ITimeProvider
    {
        // Prepared outside the handlers. One outstanding wait at a time.
        readonly TaskCompletionSource[] _ticks = [new(), new(), new(), new()];
        int _left;
        public int Started, Fired;
        public Task Schedule(int milliseconds)
        {
            if (_left != 0 || milliseconds != 10) throw new InvalidOperationException();
            _left = milliseconds;
            return _ticks[Started++].Task;
        }
        public void Advance(int milliseconds)
        {
            if (_left == 0) return;
            _left -= milliseconds;
            if (_left <= 0)
            {
                _left = 0;
                _ticks[Fired++].SetResult();
            }
        }
    }

    static readonly ITimeProvider Provider = new ManualClock();

    static async Task<int> Twice(int id)
    {
        _ = Temporary.Delay(10, Provider).GetAwaiter();
        await Temporary.Delay(0, Provider);
        var delay = Temporary.Delay(10, Provider);
        await delay;
        await delay;
        return id;
    }

    static int VirtualTime()
    {
        var clock = (ManualClock)Provider;
        var handler = new Temporary.AsyncHandler(Twice);
        var pending = handler.RunAsync(47);
        for (int i = 0; i < 2; i++)
        {
            clock.Advance(9);
            Fiber.Run();
            if (pending.IsCompleted || clock.Started != i + 1 || clock.Fired != i) return 41;
            clock.Advance(1);
            Fiber.Run();
        }
        if (pending.Result != 47 || clock.Fired != 2) return 42;
        var parent = new Temporary.AsyncHandler(Parent, Child);
        var cancel = new CancellationTokenSource();
        var waiting = parent.RunAsync(-7, cancel.Token);
        cancel.Cancel();
        Fiber.Run();
        if (waiting.IsCompleted || clock.Started != 3) return 43;
        clock.Advance(10);
        if (!(Catch.Run(() => { _ = waiting.Result; }) is OperationCanceledException)) return 44;
        clock.Advance(100);
        Fiber.Run();
#if NATIVE_TEST || MEASURE
        if (parent.Outstanding != 0 || parent.ChildrenCompleted != 1 || parent.Completed != 1) return 45;
#endif
        if (clock.Fired != 3 || !(Catch.Run(() => { _ = Temporary.Delay(-1, Provider); }) is ArgumentOutOfRangeException)) return 46;
        return 0;
    }

    static async Task<int> Timed(int id)
    {
        // Neither construction nor GetAwaiter may put a timer on the queue.
        _ = Temporary.Delay(int.MaxValue).GetAwaiter();
        var items = new List<int> { id };
        await Temporary.Delay(0);
        if (id == 0) return items[0];
        await Temporary.Delay(1);
        if (id < 0) throw new InvalidOperationException("timer");
        items.Add(3);
        return items[0] + items[1];
    }

    static int Timers()
    {
        var a = new Temporary.AsyncHandler(Timed);
        var b = new Temporary.AsyncHandler(Timed);
        if (a.RunAsync(0).Result != 0) return 21;
        var source = new CancellationTokenSource();
        long start = Clock.Monotonic;
        var first = a.RunAsync(7, source.Token);
        var second = b.RunAsync(8);
        source.Cancel();
#if NATIVE_TEST || MEASURE
        if (first.IsCompleted || second.IsCompleted || a.Outstanding != 1) return 22;
#endif
        if (second.Result != 11 || Clock.Monotonic - start < 1_000_000) return 23;
        var canceled = Catch.Run(() => { _ = first.Result; });
        if (!(canceled is OperationCanceledException)) return 24;
        var fault = Catch.Run(() => { _ = a.RunAsync(-1).Result; });
        if (a.RunAsync(9).Result != 12 || fault?.Message != "timer") return 25;
        var invalid = Catch.Run(() => { _ = Temporary.Delay(-1); });
        if (!(invalid is ArgumentOutOfRangeException)) return 26;
#if NATIVE_TEST || MEASURE
        if (a.Outstanding != 0 || a.Completed != 4 || b.Completed != 1) return 27;
#endif
#if MEASURE
        int size = Environment.GetEnvironmentVariable("ZERO_TIMER_STRESS") == "1" ? 10000 : 32;
        if (!Stable(a, 3, size).Result) return 28;
#endif
        return 0;
    }

    // docs:await-helper
    static async Task<int> LoadDishAsync(int dish)
    {
        await Task.Yield();
        return dish;
    }

    static async Task<int> CountOrderAsync(int dish)
    {
        var order = new List<int> { dish };
        order.Add(await LoadDishAsync(dish));
        return order.Count;
    }
    // docs:end

    // docs:async-order
    static async Task<int> CountAsync(int dish)
    {
        var order = new List<int> { dish };
        await Task.Yield();
        order.Add(dish);
        return order.Count;
    }
    // docs:end

#if NATIVE_TEST || MEASURE
    static async Task<int> Unrelated()
    {
        await Task.Yield();
        long heap = GC.GetTotalAllocatedBytes();
        var items = new List<int> { 1 };
        return GC.GetTotalAllocatedBytes() > heap ? items.Count : -1;
    }
#endif

    static void Work() { }

    static readonly TaskCompletionSource<int> Gate = new();

    static async Task<int> Child(int id, CancellationToken token)
    {
        var items = new List<int> { id };
        if (id == -4) throw new InvalidOperationException("launch");
        if (id == -7)
        {
            await Temporary.Delay(10, Provider);
            return id;
        }
        if (id == -6)
        {
            await Temporary.Delay(1);
            return items[0];
        }
        if (id < 0) return await Gate.Task + items[0];
        await Task.Yield();
        if (id == 0) throw new InvalidOperationException("child");
        token.ThrowIfCancellationRequested();
        return items[0];
    }

    static async Task<int> Parent(Temporary.Group group, int id)
    {
        var first = group.Run(id);
        if (id == -2) throw new InvalidOperationException("parent");
        if (id == -3) _ = group.Run(0);
        if (id == -5)
        {
            _ = group.Run(-4);
            _ = group.Run(2); // refused once the first launch fails
        }
        if (id < 0) return 42;
        var second = group.Run(1);
        return await first + await second;
    }

    static int Groups()
    {
        // The parent returns without awaiting this child.
        var timed = new Temporary.AsyncHandler(Parent, Child);
        var early = timed.RunAsync(-6);
#if NATIVE_TEST || MEASURE
        if (early.IsCompleted || timed.Outstanding != 2) return 29;
#endif
        if (early.Result != 42) return 30;
#if NATIVE_TEST || MEASURE
        if (timed.Outstanding != 0 || timed.ChildrenCompleted != 1) return 31;
#endif
        var success = new Temporary.AsyncHandler(Parent, Child);
        var fault = new Temporary.AsyncHandler(Parent, Child);
        var sibling = new Temporary.AsyncHandler(Parent, Child);
        var launch = new Temporary.AsyncHandler(Parent, Child);
        var stop = new Temporary.AsyncHandler(Parent, Child);
        var source = new CancellationTokenSource();
        var a = success.RunAsync(-1);
        var b = fault.RunAsync(-2);
        var c = sibling.RunAsync(-3);
        var e = launch.RunAsync(-5);
        var d = stop.RunAsync(-1, source.Token);
        source.Cancel();
        // Drain all runnable steps. Only the five blocked children remain.
        Fiber.Run();
        if (a.IsCompleted || b.IsCompleted || c.IsCompleted || d.IsCompleted || e.IsCompleted) return 10;
#if NATIVE_TEST || MEASURE
        if (success.Outstanding != 2 || success.Completed != 0 ||
            success.LiveCapacity == 0 || sibling.ChildrenCompleted != 1) return 15;
#endif
        Gate.SetResult(5);
        if (a.Result != 42) return 11;
        var launchError = Catch.Run(() => { _ = e.Result; });
        if (launchError?.Message != "launch") return 16;
        var parentError = Catch.Run(() => { _ = b.Result; });
        var childError = Catch.Run(() => { _ = c.Result; });
        var canceled = Catch.Run(() => { _ = d.Result; });
        if (parentError?.Message != "parent" || childError?.Message != "child"
            || !(canceled is OperationCanceledException)) return 12;
        var reused = success.RunAsync(12);
        if (Gate.TrySetResult(123) || reused.Result != 13) return 13;
#if MEASURE
        if (!Stable(success, 1).Result) return 14;
#endif
        return 0;
    }

#if MEASURE
    static async Task<bool> Stable(Temporary.AsyncHandler handler, int delta, int size = 10000)
    {
        if (await handler.RunAsync(1) != 1 + delta) return false;
        long completed = handler.Completed, children = handler.ChildrenCompleted;
        long created = Temporary.AsyncHandler.ArenasCreated;
        nuint retained = Temporary.AsyncHandler.RetainedCapacity;
        nuint used = handler.PeakUsed, capacity = handler.PeakCapacity;
        long heap = GC.GetTotalAllocatedBytes();
        for (int batch = 0; batch < 2; batch++)
        {
            for (int i = 1; i <= size; ++i)
                if (await handler.RunAsync(i) != i + delta) return false;
            completed += size;
            if (delta == 1) children += 2 * size;
            if (created == 0 || Temporary.AsyncHandler.ArenasCreated != created) return false;
            if (handler.ChildrenCompleted != children || handler.Outstanding != 0 ||
                retained == 0 || Temporary.AsyncHandler.RetainedCapacity != retained) return false;
            long growth = GC.GetTotalAllocatedBytes() - heap;
            if (growth != 0) Console.WriteLine(growth);
            if (growth != 0 || handler.Completed != completed ||
                handler.LiveCapacity != 0 || used == 0 || handler.PeakUsed != used ||
                handler.PeakCapacity != capacity) return false;
        }
        return true;
    }
#endif

#if HELPER_OOM
    static async Task<int> Suspended(int id)
    {
        var items = new List<int> { id };
        int n = await Resume.Task;
        return items[0] + n;
    }

    static async Task<int> JoinAsync(int id) => await Suspended(id);
#endif

    static int Main()
    {
#if HELPER_OOM
        var handler = new Temporary.AsyncHandler(JoinAsync);
        var waiting = handler.RunAsync(7);
        Fiber.Run();
        if (waiting.IsCompleted || handler.Outstanding != 1) return 33;
        Resume.SetResult(5);
        var failure = Catch.Run(() => { _ = waiting.Result; });
        if (!(failure is OutOfMemoryException) || handler.Outstanding != 0 ||
            handler.LiveCapacity != 0) return 34;
        return handler.RunAsync(7).Result == 12 ? 0 : 35;
#else
#if MACHINE_CTOR || MACHINE_STEP
        _ = new Temporary.AsyncHandler(ManualHandler);
#endif
        int manual = VirtualTime();
        if (manual != 0) return manual;
        int timers = Timers();
        if (timers != 0) return timers;
        var order = new Temporary.AsyncHandler(CountOrderAsync);
        if (order.RunAsync(7).Result != 2) return 32;
        var count = new Temporary.AsyncHandler(CountAsync);
        if (count.RunAsync(7).Result != 2) return 18;
        var a = new Temporary.AsyncHandler(Handle);
        var b = new Temporary.AsyncHandler(Handle);
        if (a.RunAsync(0).Result != 0) return 1;
        var first = a.RunAsync(7);
        var second = b.RunAsync(13);
#if NATIVE_TEST || MEASURE
        if (first.IsCompleted || second.IsCompleted) return 2;
        if (Unrelated().Result != 1) return 19;
#endif
        if (second.Result != 15 || first.Result != 9) return 3;
#if NATIVE_TEST || MEASURE
        var busy = a.RunAsync(3);
        var rejected = Catch.Run(() => { _ = a.RunAsync(4); });
        if (!(rejected is InvalidOperationException) || busy.Result != 5) return 17;
#endif
        var before = Catch.Run(() => { _ = a.RunAsync(-1).Result; });
        var after = Catch.Run(() => { _ = a.RunAsync(-2).Result; });
        var source = new CancellationTokenSource();
        var pending = a.RunAsync(-9, source.Token);
#if NATIVE_TEST || MEASURE
        Fiber.Run();
        long completed = a.Completed;
#endif
        source.Cancel();
        if (pending.IsCompleted) return 4;
        Resume.SetResult(1);
        var canceled = Catch.Run(() => { _ = pending.Result; });
        if (!(canceled is OperationCanceledException)) return 5;
#if NATIVE_TEST || MEASURE
        if (a.Completed != completed + 1 || a.Outstanding != 0) return 20;
#endif
        var next = a.RunAsync(1);
        if (Resume.TrySetResult(2) || next.Result != 3 || before?.Message != "before" ||
            after?.Message != "after") return 6;
#if MEASURE
        if (!Stable(a, 2).Result) return 8;
#endif
        return Groups();
#endif
    }
}
