// Parallel.For: a loop whose iterations run on several threads at once, on
// the system's threads (pthreads; win/runtime.c maps them to Windows threads).
//
//   Parallel.For(0, rows, matrix, static (m, row) => m.ScaleRow(row));
//
// The calling thread works too, and For returns when every iteration is done.
// A throw in an iteration ends the program, whichever thread it's on and
// even inside a Catch.Run; a Catch.Run inside the iteration catches as usual.
// Iterations are handed out in chunks from a shared counter, so a thread that
// finishes early takes more. Starting the workers allocates nothing: the job
// lives on the caller's stack, which outlives them because For waits.
//
// Where there are no threads (WebAssembly, DOS), only one processor (UEFI), or
// a thread can't be started, the loop simply runs on the calling thread.
//
// What runs in parallel must be safe to: iterations may only write what no
// other iteration touches, or use Interlocked. Arenas and lib's collections
// aren't thread-safe: to give each thread its own, split the work into
// ProcessorCount parts, For(0, Parallel.ProcessorCount, ...), and let each
// part create its arena. Objects allocated with new are fine:
// zerocore's allocator is thread-safe, and an arena's AllocateObjectsHere
// applies only to the thread that opened it. A static constructor runs
// once, even when two threads reach it together.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

#if ZERO_DOTNET_BCL
using System.Threading.Tasks;
#else
namespace System.Threading.Tasks
{
/// <summary>Limits the number of workers and requests cancellation of a loop.</summary>
public sealed class ParallelOptions
{
    int _degree = -1;
    /// <summary>The maximum worker count including the caller, or -1 for the default.</summary>
    public int MaxDegreeOfParallelism
    {
        get => _degree;
        set
        {
            if (value == 0 || value < -1)
                throw new ArgumentOutOfRangeException(nameof(value));
            _degree = value;
        }
    }
    /// <summary>A request to stop scheduling further iterations.</summary>
    public CancellationToken CancellationToken { get; set; }
}

/// <summary>The result of a completed loop. Loop-state overloads are not supported.</summary>
public readonly struct ParallelLoopResult
{
    internal ParallelLoopResult(bool completed) => IsCompleted = completed;
    /// <summary>True when every iteration ran.</summary>
    public bool IsCompleted { get; }
    /// <summary>Always null for these overloads, which have no Break operation.</summary>
    public long? LowestBreakIteration => null;
}
#endif

/// <summary>Loops whose iterations run on several threads.</summary>
public static partial class Parallel
{
    [DllImport("libc")]
    static unsafe extern int pthread_join(nint thread, void** result);

    [DllImport("libc")]
    static safe extern int get_nprocs();

    // The most threads one For uses, the calling thread included.
    const int MaxThreads = 64;

    /// <summary>The number of processors, and so of threads For uses: at least 1.</summary>
    public static int ProcessorCount
    {
        get
        {
            int count = get_nprocs();
            return count < 1 ? 1 : count > MaxThreads ? MaxThreads : count;
        }
    }

#if !ZERO_DOTNET_BCL
    // Keep cached delegates out of the first caller's arena and out of
    // programs using only the explicit-state overload.
    static class Loops
    {
        internal static readonly Action<Action<int>, int> Index = static (body, i) => body(i);
        internal static readonly Action<Action[], int> Invoke = static (actions, i) => actions[i]();
    }

    static class Each<T>
    {
        internal static readonly Action<(IList<T> Items, Action<T> Body), int> Run =
            static (s, i) => s.Body(s.Items[i]);
    }

    /// <summary>Runs each index from fromInclusive up to but excluding toExclusive.</summary>
    public static ParallelLoopResult For(int fromInclusive, int toExclusive, Action<int> body) =>
        Run(fromInclusive, toExclusive, body ?? throw new ArgumentNullException(nameof(body)), Loops.Index, null);

    /// <summary>Runs the index range with a worker limit and cancellation token.</summary>
    public static ParallelLoopResult For(int fromInclusive, int toExclusive, ParallelOptions parallelOptions, Action<int> body) =>
        Run(fromInclusive, toExclusive, body ?? throw new ArgumentNullException(nameof(body)), Loops.Index,
            parallelOptions ?? throw new ArgumentNullException(nameof(parallelOptions)));

    /// <summary>Runs one action per element, in any order.</summary>
    public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, Action<TSource> body) =>
        ForEachCore(source, null, body);

    /// <summary>Runs one action per element with the supplied options.</summary>
    public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, ParallelOptions parallelOptions, Action<TSource> body) =>
        ForEachCore(source, parallelOptions ?? throw new ArgumentNullException(nameof(parallelOptions)), body);

    static ParallelLoopResult ForEachCore<T>(IEnumerable<T> source, ParallelOptions? options, Action<T> body)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));
        if (body == null)
            throw new ArgumentNullException(nameof(body));
        if (source is IList<T> list)
            return Run(0, list.Count, (list, body), Each<T>.Run, options);

        CancellationToken token = options?.CancellationToken ?? default;
        token.ThrowIfCancellationRequested();
        using IEnumerator<T> items = source.GetEnumerator();
        var job = new StreamJob<T>(items, body, token);
        return Run(0, ProcessorCount, job, StreamJob<T>.Pull, options);
    }

    // One set of workers for the whole sequence. As in SeqParallel, only
    // advancing the enumerator is serialized. A worker that couldn't start
    // has no share reserved for it: the remaining workers drain the stream.
    sealed class StreamJob<T>(IEnumerator<T> items, Action<T> body, CancellationToken token)
    {
        [System.Runtime.CompilerServices.InlineArray(16)]
        struct Buffer
        {
            T _first;
        }

        int _busy;
        bool _ended;
        internal static readonly Action<StreamJob<T>, int> Pull = static (job, _) => job.Drain();

        void Drain()
        {
            Buffer buffer = default;
            Span<T> batch = buffer;
            while (!token.IsCancellationRequested)
            {
                int count = 0;
                while (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
                {
                }
                while (!_ended && count < batch.Length && !token.IsCancellationRequested)
                {
                    if (items.MoveNext())
                        batch[count++] = items.Current;
                    else
                        _ended = true;
                }
                Volatile.Write(ref _busy, 0);
                if (count == 0)
                    return;
                for (int i = 0; i < count && !token.IsCancellationRequested; i++)
                    body(batch[i]);
            }
        }
    }

    /// <summary>Runs the actions in any order and waits for all of them.</summary>
    public static void Invoke(params Action[] actions) => InvokeCore(null, actions);

    /// <summary>Runs the actions with a worker limit and cancellation token.</summary>
    public static void Invoke(ParallelOptions parallelOptions, params Action[] actions) =>
        InvokeCore(parallelOptions ?? throw new ArgumentNullException(nameof(parallelOptions)), actions);

    static void InvokeCore(ParallelOptions? options, Action[] actions)
    {
        if (actions == null)
            throw new ArgumentNullException(nameof(actions));
        foreach (Action action in actions)
            if (action == null)
                throw new ArgumentException("One of the actions was null.", nameof(actions));
        Run(0, actions.Length, actions, Loops.Invoke, options);
    }

    static ParallelLoopResult Run<T>(int from, int to, T state, Action<T, int> body, ParallelOptions? options)
    {
        CancellationToken token = options?.CancellationToken ?? default;
        token.ThrowIfCancellationRequested();
        int limit = options?.MaxDegreeOfParallelism ?? -1;
        ForCore(from, to, state, body, limit, token);
        // No exception may leave the calling thread before all workers join.
        token.ThrowIfCancellationRequested();
        return new ParallelLoopResult(true);
    }

#endif

    // Shared by the threads of one For. Lives on the caller's stack.
    struct Job
    {
        public int Next;      // the first iteration not yet handed out
        public int End;
        public int Chunk;
        public CancellationToken Token;
        public delegate*<Job*, int, int, void> RunRange; // For<TState>'s instantiation
        public void* State;   // the caller's TState, by address
        public object Body;   // the caller's Action<TState, int>
    }

    /// <summary>
    /// Runs <paramref name="body"/>(state, i) for every i from
    /// <paramref name="from"/> up to but not including <paramref name="to"/>,
    /// on up to ProcessorCount threads, and returns when all have run. Pass
    /// what the iterations need as <paramref name="state"/> and use a static
    /// lambda, so nothing is captured or allocated. A throw in an iteration
    /// ends the program, also inside a Catch.Run; a Catch.Run inside the
    /// iteration works.
    /// </summary>
    public static void For<TState>(int from, int to, TState state, Action<TState, int> body)
        => ForCore(from, to, state, body, -1);

    static void ForCore<TState>(int from, int to, TState state, Action<TState, int> body, int limit, CancellationToken token = default)
    {
        if (to <= from)
            return;
        long count = (long)to - from;
        int threads = ProcessorCount;
        if (limit > 0 && threads > limit)
            threads = limit;
        if (threads > count)
            threads = (int)count;

        Job job = default;
        job.Next = from;
        job.End = to;
        // Several chunks per thread, so uneven iterations even out.
        job.Chunk = (int)Math.Max(1L, count / (threads * 8));
        job.Body = body;
        job.Token = token;
        unsafe
        {
            // SAFETY: job and state live until every worker has been joined
            // below, and For's callers can't see the pointers.
            job.RunRange = &RunRange<TState>;
            job.State = &state;
            Job* shared = &job;

            nint* workers = stackalloc nint[MaxThreads];
            int started = 0;
            for (int i = 1; i < threads; i++)
            {
                if (NativeThread.Start(&workers[started], &Worker, shared) != 0)
                    break; // no threads here, or no more: the rest runs below
                started++;
            }

            // A throw in an iteration ends the program, also on this thread
            // and also inside a Catch.Run (Catch.cs), whose marks are put
            // away while the loop runs: a jump out of here would leave the
            // workers with a job and a state on a stack that has moved on.
            // (The pointer is null in a program that never calls Catch.Run.)
            delegate*<void*, void*> swapMarks = System.Runtime.CatchFrames.s_swap;
            void* marks = swapMarks != null ? swapMarks(null) : null;

            Work(shared);

            for (int i = 0; i < started; i++)
                pthread_join(workers[i], null);
            if (swapMarks != null)
                swapMarks(marks);
        }
    }

    // Takes chunks until none are left.
    static unsafe void Work(Job* job)
    {
        // SAFETY (this method and the two below): job points at For's Job,
        // which For keeps alive until every worker has been joined.
        unsafe
        {
            int end = job->End;
            int chunk = job->Chunk;
            while (true)
            {
                int start = Volatile.Read(ref job->Next);
                if (start >= end)
                    return;
                // Cap the claim before publishing it, so Next never wraps.
                int stop = WorkBounds.Stop(start, chunk, end);
                if (Interlocked.CompareExchange(ref job->Next, stop, start) == start)
                    job->RunRange(job, start, stop);
            }
        }
    }

    [UnmanagedCallersOnly]
    static unsafe void* Worker(void* job)
    {
        System.Runtime.OutThreads.Enter();
        unsafe { Work((Job*)job); }
#if ZERO_DOTNET
        System.Runtime.Platform.EndThread(); // the scratch arena, as the thread's end does in zero mode
#endif
        return null;
    }

    static unsafe void RunRange<TState>(Job* job, int start, int end)
    {
        Action<TState, int> body;
        TState state;
        unsafe
        {
            body = System.Runtime.CompilerServices.Unsafe.As<Action<TState, int>>(job->Body);
            state = *(TState*)job->State;
        }
        CancellationToken token;
        unsafe { token = job->Token; }
        if (!token.CanBeCanceled)
        {
            for (int i = start; i < end; i++)
                body(state, i);
            return;
        }
        for (int i = start; i < end; i++)
        {
            if (token.IsCancellationRequested)
            {
                // Stop new claims too. Skipping each remaining index could
                // otherwise take billions of iterations for a canceled loop.
                unsafe { Interlocked.Exchange(ref job->Next, job->End); }
                return;
            }
            body(state, i);
        }
    }
}

#if !ZERO_DOTNET_BCL
}
#endif

// Starts the threads lib/ runs the program's code on (Parallel.For's
// workers, RunOnThread's) with at least an 8 MB stack: the main thread's on
// Linux, macOS and Android, unless `ulimit -s` says more (then the system's
// default for a thread, which glibc takes from it, is kept). Left to the
// system, a thread gets 512 KB on macOS and about 1 MB on Android, so a body that recursed deep or stackalloc'd a lot passed on
// the main thread and on Linux, and overflowed on a worker, only when it ran
// there. (Windows programs are linked with an 8 MB main stack too: build.sh,
// the SDK's Sdk.targets.) The memory
// is reserved, not used, until the stack grows into it.
static class NativeThread
{
    [DllImport("libc")]
    static unsafe extern int pthread_create(nint* thread, void* attributes, delegate* unmanaged<void*, void*> start, void* argument);

    [DllImport("libc")]
    static unsafe extern int pthread_attr_init(void* attributes);

    [DllImport("libc")]
    static unsafe extern int pthread_attr_setstacksize(void* attributes, nuint size);

    [DllImport("libc")]
    static unsafe extern int pthread_attr_getstacksize(void* attributes, nuint* size);

    [DllImport("libc")]
    static unsafe extern int pthread_attr_destroy(void* attributes);

    internal const nuint StackSize = 8 * 1024 * 1024;

    // pthread_create's answer: 0 once the thread is started.
    internal static unsafe int Start(nint* thread, delegate* unmanaged<void*, void*> start, void* argument)
    {
        unsafe
        {
            // SAFETY: pthread_attr_t is 56 or 64 bytes on the systems here
            // (win/runtime.c's, 8); 128 leaves room. The thread doesn't keep
            // the attributes past pthread_create.
            // Only where there are threads: on the other targets (the
            // bitcode ones, where OperatingSystem answers at build time)
            // pthread_create fails as it did, without the attribute calls
            // (472 bytes on an Uno R4).
            if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()
                && !OperatingSystem.IsAndroid() && !OperatingSystem.IsWindows())
                return pthread_create(thread, null, start, argument);
            Out.StartingThread();
            ulong* attributes = stackalloc ulong[16];
            if (pthread_attr_init(attributes) != 0)
                return pthread_create(thread, null, start, argument);
            nuint size = 0;
            if (pthread_attr_getstacksize(attributes, &size) != 0 || size < StackSize)
                pthread_attr_setstacksize(attributes, StackSize);
            int result = pthread_create(thread, attributes, start, argument);
            pthread_attr_destroy(attributes);
            return result;
        }
    }
}
