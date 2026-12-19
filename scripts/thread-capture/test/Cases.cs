// What scripts/thread-capture must report, and what it must let through:
// `check.sh --self-test` checks this file's reports against expected.txt.
// Each method is one case; the bad ones are bugs on purpose.

using System;
using System.Threading;
using System.Threading.Tasks;

sealed class Holder
{
    public ArenaList<int> List;
    public Task[] Tasks = { Task.CompletedTask };
    public object Gate = new object();
    public SemaphoreSlim Semaphore = new SemaphoreSlim(1, 1);
}

struct AddsToList : ISeqPredicate<int>
{
    public ArenaList<int> Seen;
    public bool Invoke(int item) => Seen.Add(item);
}

struct ReadsList : ISeqPredicate<int>
{
    public ArenaList<int> Seen;
    public bool Invoke(int item) => item < Seen.Count;
}

public sealed class Cases
{
    // A generic type's statics are named through member references.
    static class Cache<T>
    {
        static ArenaList<int> s_list;

        public static void ForAddsToGenericStatic()
        {
            Parallel.For(0, 100, 0, static (_, i) => s_list.Add(i));
        }
    }

    static Arena s_arena = Arena.Create(4096);
    static ArenaList<int> s_list = ArenaList<int>.Create(s_arena);
    [ThreadStatic] static ArenaList<int> t_list;
    ArenaList<int> _list;
    Task? _pending;

    // ---- RunOnThread: used again before the wait ----

    public static void AddsAfterHandOff()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        list.Add(2);
        t.Wait();
    }

    public static int ReadsAfterHandOff()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        int n = list.Count;
        t.Wait();
        return n;
    }

    public static void TwoThreads()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task a = Task.RunOnThread(() => { list.Add(1); });
        Task b = Task.RunOnThread(() => { list.Add(2); });
        a.Wait();
        b.Wait();
    }

    public void FieldOfThis()
    {
        Task t = Task.RunOnThread(() => { _list.Add(1); });
        _list.Add(2);
        t.Wait();
    }

    public static async Task AwaitsTooLate()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        list.Add(2);
        await t;
    }

    public static int ResultTooLate()
    {
        Dict<int, int> map = Dict<int, int>.Create(s_arena);
        Task<int> t = Task.RunOnThread(() => { map.Set(1, 1); return 1; });
        map.Set(2, 2);
        return t.Result;
    }

    public static void InLoop()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        for (int i = 0; i < 2; i++)
        {
            int j = i;
            Task t = Task.RunOnThread(() => { list.Add(j); });
            list.Add(-j);
            t.Wait();
        }
    }

    public void ThisAndLocal()
    {
        int k = 3;
        Task t = Task.RunOnThread(() => { _list.Add(k); });
        _list.Add(4);
        t.Wait();
    }

    public static int AssignedInThread()
    {
        ArenaList<int> list = default;
        Task t = Task.RunOnThread(() => { list = ArenaList<int>.Create(s_arena); });
        int n = list.Count;
        t.Wait();
        return n;
    }

    public static void AwaiterTakenEarly()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        var awaiter = t.GetAwaiter();
        list.Add(2);
        awaiter.GetResult();
    }

    public static void OnlyLooks()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        if (!t.IsCompleted)
            list.Add(2);
        t.Wait();
    }

    public static void LockedOnOneSide()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        object gate = new object();
        Task t = Task.RunOnThread(() => { list.Add(1); });
        lock (gate)
            list.Add(2);
        t.Wait();
    }

    public void PendingReplaced()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        _pending = Task.RunOnThread(() => { list.Add(1); });
        _pending = Task.CompletedTask;
        _pending.Wait(); // not the thread's task
        list.Add(2);
    }

    public static void BeforeWaitAll()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        ArenaList<int> other = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }),
                         Task.RunOnThread(() => { other.Add(1); }) };
        list.Add(2);
        Task.WaitAll(tasks);
        other.Add(2);
    }

    public static void BeforeWhenAllWait()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        Task all = Task.WhenAll(t);
        list.Add(2);
        all.Wait();
    }

    public static void WhenAllSnapshot()
    {
        ArenaList<int> first = ArenaList<int>.Create(s_arena);
        ArenaList<int> second = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { first.Add(1); }) };
        Task all = Task.WhenAll(tasks);
        tasks[0] = Task.RunOnThread(() => { second.Add(1); });
        all.Wait();
        first.Add(2);
        second.Add(2); // only the second thread may still be running
        Task.WaitAll(tasks);
    }

    public static void WaitAllReplaced(bool replace)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }) };
        if (replace)
            tasks[0] = Task.CompletedTask;
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void WaitForOneElement()
    {
        ArenaList<int> first = ArenaList<int>.Create(s_arena);
        ArenaList<int> second = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { first.Add(1); }),
                         Task.RunOnThread(() => { second.Add(1); }) };
        tasks[0].Wait();
        first.Add(2);
        second.Add(2);
        Task.WaitAll(tasks);
    }

    public static void WhenAllReplaced(bool replace)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        Task all = Task.WhenAll(t);
        if (replace)
            all = Task.CompletedTask;
        all.Wait();
        list.Add(2);
    }

    public static void WaitAllOtherParameter(Task[] tasks, Task[] other)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        tasks[0] = Task.RunOnThread(() => { list.Add(1); });
        Task.WaitAll(other);
        list.Add(2);
        Task.WaitAll(tasks);
    }

    public static void WaitOneEitherSlot(bool left)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        Task[] tasks = { Task.CompletedTask, Task.CompletedTask };
        if (left)
            tasks[0] = t;
        else
            tasks[1] = t;
        tasks[0].Wait();
        list.Add(2);
    }

    public static void WaitAllAfterRefWrite()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }) };
        ref Task slot = ref tasks[0];
        slot = Task.CompletedTask;
        Task.WaitAll(tasks);
        list.Add(2);
    }

    static void Replace(Task[] tasks) => tasks[0] = Task.CompletedTask;
    static void Replace(ref Task task) => task = Task.CompletedTask;

    public static void WaitAllAfterHelper()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }) };
        Replace(tasks);
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void WaitAllAfterRefHelper()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }) };
        Replace(ref tasks[0]);
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void WaitAllAfterMergedRef(bool flag)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }) };
        ArenaList<int> second = ArenaList<int>.Create(s_arena);
        Task[] other = { Task.RunOnThread(() => { second.Add(1); }) };
        ref Task slot = ref (flag ? ref tasks[0] : ref other[0]);
        slot = Task.CompletedTask;
        Task.WaitAll(tasks);
        Task.WaitAll(other);
        list.Add(2);
        second.Add(2);
    }

    public static void WaitAllAfterConditionalHelper(bool flag)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }) };
        ArenaList<int> second = ArenaList<int>.Create(s_arena);
        Task[] other = { Task.RunOnThread(() => { second.Add(1); }) };
        Replace(flag ? tasks : other);
        Task.WaitAll(tasks);
        Task.WaitAll(other);
        list.Add(2);
        second.Add(2);
    }

    static void Reassign(ref Task[] tasks) => tasks = new[] { Task.CompletedTask };

    public static void WaitAllAfterReassignment()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.CompletedTask };
        Task[] alias = tasks;
        Reassign(ref tasks);
        tasks[0] = Task.RunOnThread(() => { list.Add(1); });
        Task.WaitAll(alias);
        list.Add(2);
    }

    public static void WaitAllAfterPossibleOverwrite(bool left)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        Task[] tasks = { Task.CompletedTask, Task.CompletedTask };
        if (left)
            tasks[0] = t;
        else
            tasks[1] = t;
        tasks[0] = Task.CompletedTask;
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void ConditionalArrayReassignment(bool flag)
    {
        ArenaList<int> first = ArenaList<int>.Create(s_arena);
        ArenaList<int> second = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { first.Add(1); }) };
        Task[] other = { Task.RunOnThread(() => { second.Add(1); }) };
        Reassign(ref (flag ? ref tasks : ref other));
        Task.WaitAll(tasks);
        Task.WaitAll(other);
        first.Add(2);
        second.Add(2);
    }

    public static void ParameterOverwrite(Task[] tasks, Task[] other)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        tasks[0] = Task.RunOnThread(() => { list.Add(1); });
        other[0] = Task.CompletedTask; // tasks and other may be the same array
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void ParameterHelper(Task[] tasks, Task[] other)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        tasks[0] = Task.RunOnThread(() => { list.Add(1); });
        Replace(other);
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void FieldArrayReassignment()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        var holder = new Holder();
        Task[] old = holder.Tasks;
        Reassign(ref holder.Tasks);
        holder.Tasks[0] = Task.RunOnThread(() => { list.Add(1); });
        Task.WaitAll(old);
        list.Add(2);
    }

    public static void OptionalBackup(bool copy)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        Task[] tasks = { t, Task.CompletedTask };
        if (copy)
            tasks[1] = t;
        tasks[0] = Task.CompletedTask;
        Task.WaitAll(tasks);
        list.Add(2);
    }

    // These fields may refer to the same caller-provided array.
    public Task[] Tasks = { Task.CompletedTask };
    public Task[] Other = { Task.CompletedTask };

    public void AliasedFields()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Tasks[0] = Task.RunOnThread(() => { list.Add(1); });
        Other[0] = Task.CompletedTask;
        Task.WaitAll(Tasks);
        list.Add(2);
    }

    public static void ConditionalHolderWrite(bool flag)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        var first = new Holder { Tasks = new[] { Task.RunOnThread(() => { list.Add(1); }) } };
        var second = new Holder();
        (flag ? second : first).Tasks[0] = Task.CompletedTask;
        Task.WaitAll(first.Tasks);
        list.Add(2);
    }

    public static void ConditionalHolderReplace(bool flag)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        var first = new Holder { Tasks = new[] { Task.RunOnThread(() => { list.Add(1); }) } };
        var second = new Holder();
        (flag ? second : first).Tasks = new[] { Task.CompletedTask };
        Task.WaitAll(first.Tasks);
        list.Add(2);
    }

    static void Replace(Holder holder) => holder.Tasks[0] = Task.CompletedTask;

    public static void HolderHelper()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        var holder = new Holder { Tasks = new[] { Task.RunOnThread(() => { list.Add(1); }) } };
        Replace(holder);
        Task.WaitAll(holder.Tasks);
        list.Add(2);
    }

    public static void RefBeforeAssignment()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = null!;
        ref Task[] slot = ref tasks;
        tasks = new[] { Task.RunOnThread(() => { list.Add(1); }) };
        slot = new[] { Task.CompletedTask };
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public void PendingAggregate(bool replace)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        _pending = Task.WhenAll(t);
        if (replace)
            _pending = Task.CompletedTask;
        _pending.Wait();
        list.Add(2);
    }

    // ---- RunOnThread: fine ----

    public void WaitForAggregateField()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        var holder = new Holder { Tasks = new[] { Task.RunOnThread(() => { list.Add(1); }) } };
        _pending = Task.WhenAll(holder.Tasks);
        Replace(holder);
        _pending.Wait();
        list.Add(2);
    }

    public static void GuaranteedBackup(bool left)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        Task[] tasks = { t, Task.CompletedTask, Task.CompletedTask };
        if (left)
            tasks[1] = t;
        else
            tasks[2] = t;
        tasks[0] = Task.CompletedTask;
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void LockedOnBothSides()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        object gate = new object();
        Task t = Task.RunOnThread(() => { lock (gate) list.Add(1); });
        lock (gate)
            list.Add(2);
        t.Wait();
    }

    public static async Task AwaitsAfterYield()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        await Task.Yield();
        await t;
        list.Add(2);
    }

    // t is used after an await, so the state machine keeps it in a field.
    public static async Task<bool> WaitsForKeptTask()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        t.Wait();
        list.Add(2);
        await Task.Yield();
        return t.IsCompleted;
    }

    public static void WaitAllFirst()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task a = Task.RunOnThread(() => { list.Add(1); });
        Task.WaitAll(a);
        list.Add(2);
    }

    public static void WaitAllParameter(Task[] tasks)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        tasks[0] = Task.RunOnThread(() => { list.Add(1); });
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void WaitAlias(bool flag, Task[] tasks)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] alias = tasks;
        tasks[0] = Task.RunOnThread(() => { list.Add(1); });
        Task.WaitAll(flag ? tasks : alias);
        list.Add(2);
    }

    public static void WhenAllBeforeHelper()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }) };
        Task all = Task.WhenAll(tasks);
        Replace(tasks);
        all.Wait();
        list.Add(2);
    }

    public static void WaitRefElement()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] tasks = { Task.RunOnThread(() => { list.Add(1); }) };
        ref Task slot = ref tasks[0];
        slot.Wait();
        list.Add(2);
    }

    public static void WhenAllParameter(Task[] tasks)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task[] alias = tasks;
        alias[0] = Task.RunOnThread(() => { list.Add(1); });
        Task.WhenAll(tasks).Wait();
        list.Add(2);
    }

    public static void WaitAllEitherSlot(bool left)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        Task[] tasks = { Task.CompletedTask, Task.CompletedTask, Task.CompletedTask };
        if (left)
            tasks[0] = t;
        else
            tasks[1] = t;
        tasks[2] = Task.CompletedTask; // neither branch stored t here
        Task.WaitAll(tasks);
        list.Add(2);
    }

    public static void WhenAllMaybeStarted(bool start)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        ArenaList<int> other = ArenaList<int>.Create(s_arena);
        Task unrelated = Task.RunOnThread(() => { other.Add(1); });
        Task all = Task.CompletedTask;
        if (start)
            all = Task.WhenAll(Task.RunOnThread(() => { list.Add(1); }));
        all.Wait();
        list.Add(2);
        unrelated.Wait();
    }

    public static async Task AwaitsWhenAll()
    {
        ArenaList<int> first = ArenaList<int>.Create(s_arena);
        ArenaList<int> second = ArenaList<int>.Create(s_arena);
        Task a = Task.RunOnThread(() => { first.Add(1); });
        Task b = Task.RunOnThread(() => { second.Add(1); });
        Task all = Task.WhenAll(a, b);
        await all;
        first.Add(2);
        second.Add(2);
    }

    public static void WhenAllResult()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task<int> t = Task.RunOnThread(() => { list.Add(1); return 1; });
        int[] results = Task.WhenAll(t).Result;
        list.Add(results[0]);
    }

    public static void WaitAllNested()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        Task.WaitAll(Task.WhenAll(t));
        list.Add(2);
    }

    public static void WaitsFirst()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        t.Wait();
        list.Add(2);
    }

    public static async Task AwaitsFirst()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        await Task.RunOnThread(() => { list.Add(1); });
        list.Add(2);
    }

    public static void NewListEachRound()
    {
        for (int i = 0; i < 2; i++)
        {
            ArenaList<int> list = ArenaList<int>.Create(s_arena);
            Task.RunOnThread(() => { list.Add(1); });
        }
    }

    public static void NotUsedAgain()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task.RunOnThread(() => { list.Add(1); }).Wait();
    }

    public static void OtherCaptureUsed()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        int count = 0;
        Task t = Task.RunOnThread(() => { list.Add(1); });
        count++;
        t.Wait();
        Console.WriteLine(count);
    }

    // ---- Parallel.For: changed on every thread ----

    public static void ForAddsToState()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, list, static (l, i) => l.Add(i));
    }

    public static void ForAllocatesInState()
    {
        Arena arena = Arena.Create(4096);
        Parallel.For(0, 100, arena, static (a, i) => a.Alloc(16));
    }

    public static void ForSetsDict()
    {
        Dict<int, int> map = Dict<int, int>.Create(s_arena);
        Parallel.For(0, 100, map, static (m, i) => m.Set(i, i));
    }

    public static void ForAddsToCaptured()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, 0, (_, i) => list.Add(i));
    }

    public static void ForCapturesList()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, i => list.Add(i));
    }

    public static void ForEachCapturesList()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.ForEach(new[] { 1, 2 }, i => list.Add(i));
    }

    public static void InvokeCapturesList()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.Invoke(() => list.Add(1), () => list.Add(2));
    }

    public static void InvokeStoredActions()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Action[] actions = { () => _ = list.Count, () => list.Add(2) };
        Parallel.Invoke(new ParallelOptions(), actions);
    }

    public static void InvokeSeparateLists()
    {
        ArenaList<int> left = ArenaList<int>.Create(s_arena);
        ArenaList<int> right = ArenaList<int>.Create(s_arena);
        Parallel.Invoke(() => left.Add(1));
        Parallel.Invoke(() => left.Add(1), () => right.Add(2));
    }

    public static void InvokeReplaced()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Action[] actions = { () => list.Add(1), () => _ = list.Count };
        actions[0] = () => _ = list.Count;
        Parallel.Invoke(actions);
    }

    public static void InvokeConditional(bool replace)
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Action[] actions = { () => list.Add(1), () => _ = list.Count };
        if (replace)
            actions[0] = () => _ = list.Count;
        Parallel.Invoke(actions);
    }

    public static void InvokeReadsOnly()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Action[] writes = { () => list.Add(1) };
        Parallel.Invoke(() => _ = list.Count, () => _ = list.Count);
        writes[0]();
    }

    public static void ForAddsToTupleItem()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, (list, 7), static (s, i) => s.list.Add(i + s.Item2));
    }

    public static void ForAddsThroughHelper()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, list, static (l, i) => Fill(l, i));
    }

    static void Fill(ArenaList<int> into, int i) => into.Add(i);

    public static void ForAddsToClassField()
    {
        var holder = new Holder { List = ArenaList<int>.Create(s_arena) };
        Parallel.For(0, 100, holder, static (h, i) => h.List.Add(i));
    }

    public static long WhereAddsToCaptured(ArenaList<int> items)
    {
        ArenaList<int> seen = ArenaList<int>.Create(s_arena);
        return items.AsParallel().Where(x => seen.Add(x)).Count();
    }

    public static long WhereStructAdds(ArenaList<int> items)
    {
        var p = new AddsToList { Seen = ArenaList<int>.Create(s_arena) };
        return items.AsParallel().Where(p).Count();
    }

    public static void ForCreatesInState()
    {
        Arena arena = Arena.Create(4096);
        Parallel.For(0, 100, arena, static (a, i) => ArenaList<int>.Create(a));
    }

    public static void ForCopiesIntoState()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, (list, s_arena), static (s, i) => s.list.Clone(s.Item2));
    }

    public static void ForTryEnterMisses()
    {
        var holder = new Holder { List = ArenaList<int>.Create(s_arena) };
        Parallel.For(0, 100, holder, static (h, i) =>
        {
            if (!Monitor.TryEnter(h.Gate))
                h.List.Add(i);
            else
                Monitor.Exit(h.Gate);
        });
    }

    public static void ForAddsToStatic()
    {
        Parallel.For(0, 100, 0, static (_, i) => s_list.Add(i));
    }

    // Two methods that call each other: the first body works out A, and B
    // while A is still being worked out; the second must still see B add.
    public static void ForCallsA()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, list, static (l, i) => A(l, i));
    }

    public static void ForCallsB()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, list, static (l, i) => B(l, i));
    }

    static void A(ArenaList<int> into, int i)
    {
        B(into, i - 1);
        into.Add(i);
    }

    static void B(ArenaList<int> into, int i)
    {
        if (i > 0)
            A(into, i);
    }

    public static void ForSemaphoreIsNoLock()
    {
        var holder = new Holder { List = ArenaList<int>.Create(s_arena) };
        Parallel.For(0, 100, holder, static (h, i) =>
        {
            h.Semaphore.Wait();
            h.List.Add(i);
            h.Semaphore.Release();
        });
    }

    public static void ForCastsState()
    {
        var holder = new Holder { List = ArenaList<int>.Create(s_arena) };
        Parallel.For(0, 100, (object)holder, static (s, i) => ((Holder)s).List.Add(i));
    }

    public static void ForArrayElement()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, new[] { list }, static (s, i) => s[0].Add(i));
    }

    // A parameter after a rectangular array or a function pointer is
    // still read as what it is.
    static void Fill(int[,] data, ArenaList<int> list) => list.Add(data[0, 0]);
    static unsafe void Apply(delegate*<int, int> f, ArenaList<int> list) { unsafe { list.Add(f(1)); } } // SAFETY: a test case; never run.
    static int Twice(int x) => 2 * x;

    public static void ForFillsAfterMatrix()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, list, static (s, i) => Fill(new int[1, 1], s));
    }

    public static void ForAppliesAfterFunctionPointer()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, list, static (s, i) => { unsafe { Apply(&Twice, s); } }); // SAFETY: a test case; never run.
    }

    // ---- Parallel.For: fine ----

    public static void ForSizeAsState()
    {
        Parallel.For(0, 100, (nuint)4096, static (size, i) =>
        {
            Arena own = Arena.Create(size);
            own.Alloc(16);
            unsafe { own.Destroy(); } // SAFETY: nothing of it is used after.
        });
    }

    public static void ForReplacesState()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, list, static (l, i) =>
        {
            Arena own = Arena.Create(4096);
            l = ArenaList<int>.Create(own);
            l.Add(i);
            unsafe { own.Destroy(); } // SAFETY: nothing of it is used after.
        });
    }

    public static void ForClonesIntoOwn()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, list, static (l, i) =>
        {
            Arena own = Arena.Create(4096);
            ArenaList<int> mine = l.Clone(own);
            mine.Add(i);
            unsafe { own.Destroy(); } // SAFETY: nothing of it is used after.
        });
    }

    public static void ForArenaOfStateSize()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Parallel.For(0, 100, (list, (nuint)4096), static (s, i) =>
        {
            Arena own = Arena.Create(s.Item2);
            own.Alloc(16);
            unsafe { own.Destroy(); } // SAFETY: nothing of it is used after.
        });
    }

    public static void ForAddsToThreadStatic()
    {
        Parallel.For(0, 100, 0, static (_, i) =>
        {
            t_list = ArenaList<int>.Create(Arena.Create(4096));
            t_list.Add(i);
        });
    }

    public static void ForReads()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        list.Add(1);
        int[] counts = new int[100];
        Parallel.For(0, 100, (list, counts), static (s, i) => s.counts[i] = s.list.Count + s.list.Get(0));
    }

    public static void ForWritesOwnItem()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        for (int i = 0; i < 100; i++)
            list.Add(0);
        Parallel.For(0, 100, list, static (l, i) => l.Set(i, i));
    }

    public static void ForUnderLock()
    {
        var holder = new Holder { List = ArenaList<int>.Create(s_arena) };
        Parallel.For(0, 100, holder, static (h, i) =>
        {
            lock (h.Gate)
                h.List.Add(i);
        });
    }

    public static void ForOwnArena()
    {
        Parallel.For(0, 100, 0, static (_, i) =>
        {
            Arena own = Arena.Create(4096);
            ArenaList<int> mine = ArenaList<int>.Create(own);
            mine.Add(i);
            unsafe { own.Destroy(); } // SAFETY: nothing of it is used after.
        });
    }

    public static long WhereStructReads(ArenaList<int> items)
    {
        var p = new ReadsList { Seen = ArenaList<int>.Create(s_arena) };
        return items.AsParallel().Where(p).Count();
    }
}
