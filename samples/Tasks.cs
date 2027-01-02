// Test: async/await and Task on fibers (lib/Tasks.cs). An async method runs
// on its caller's stack until it awaits something not done, then carries on
// on a fiber of its own while the caller continues; awaiting in Main runs
// the fibers until the task is done. Not on WebAssembly, which has no fibers.
// Exit code = number of failed checks.
//
// `Tasks canceled` awaits a canceled task plainly, `Tasks throw` calls
// ThrowIfCancellationRequested on a canceled token, `Tasks closed` awaits
// Reader.ReadAsync on a closed channel, and `Tasks twice` awaits a timer's
// ValueTask after the timer has reused it, `Tasks void-throw` throws in an
// async void method and `Tasks main-throw` in async Main after an await:
// each must end the program with a message. `Tasks unobserved` leaves one
// faulted task unawaited and awaits another only after it faulted: the
// first must be reported when Main returns, the second not, and the exit
// code stays 0; `Tasks unobserved-exit` does the same but ends with
// Environment.Exit(3), which must report it too. `Tasks full` releases a
// semaphore past its maximum, `Tasks crossthread` completes a plain
// TaskCompletionSource on another thread (where there are threads), as
// `Tasks crossthread-fault` and `crossthread-tryfault` do with SetException
// and TrySetException, and `Tasks delay-in-scope` leaves a Task.Delay
// pending as the object scope that made it ends (Arena.DebugChecks).
// The await/all/any/wait/again-in-scope cases leave an observer on an
// outside task. `Tasks thread-call-in-scope` does a Task.RunOnThread call (and `Tasks
// thread-target-in-scope` one on an object in the arena it resets) and `Tasks
// file-in-scope` an async file operation (where there are threads): each must
// end the program with a message. `Tasks forwarded` awaits faults
// that Task.Run and WaitAsync passed on: nothing may be reported. test.sh
// checks them.
// Build: ./build.sh Tasks

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;

namespace TasksSample;

// Counts turns until told to stop: whether others ran while a file was read.
public sealed class Ticker
{
    public static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                return false;
        return true;
    }

    public int Ticks;
    public bool Stop;

    public async Task RunAsync()
    {
        while (!Stop)
        {
            await Task.Yield();
            Ticks++;
        }
    }
}

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;
    static string s_log = "";

    static void End(string section)
    {
        Out.Write(s_sectionFailures == 0 ? "PASS " : "FAIL ");
        Out.Write(section);
        Out.Write(" (");
        Out.Write(s_sectionChecks);
        Out.Line(" checks)");
        s_failures += s_sectionFailures;
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_sectionFailures++;
            Out.Line($"  failed: {name}");
        }
    }

    static long Milliseconds(long since) => (Clock.Monotonic - since) / 1_000_000;

    // docs:order
    static async Task<int> Twice(string name, int value, int delay)
    {
        s_log += name + "1 ";
        await Task.Delay(delay);
        s_log += name + "2 ";
        return value * 2;
    }
    // docs:end

    // When a delay was over, by the clock.
    // When a delay started, by the clock (s_started, one slot per call).
    static long[] s_started = new long[3];

    static async Task<long> DoneAt(int delay, int slot)
    {
        s_started[slot] = Clock.Monotonic;
        await Task.Delay(delay);
        return Clock.Monotonic;
    }

    static async Task<int> NoWait(int value)
    {

        return value + 1;
    }

    static async Task Steps(string name, int count)
    {
        for (int i = 0; i < count; i++)
        {
            s_log += name;
            await Task.Yield();
        }
    }

    static async Task<int> Sum(int n) => n == 0 ? 0 : n + await Sum(n - 1);

    static async Task<int> SumWaiting(int n)
    {
        if (n == 0)
            return 0;
        await Task.Yield();
        return n + await SumWaiting(n - 1);
    }

    static async Task<string> Echo(TaskCompletionSource<string> source) => "got " + await source.Task;

    // docs:blocking-receiver
    // Blocks on a channel after its first await: the dispatcher running it
    // hands its other continuations to a new dispatcher.
    static async Task<int> Receiver(Channel<int> channel)
    {
        await Task.Yield();
        int total = 0;
        while (channel.Reader.Read(out int value))
            total += value;
        return total;
    }
    // docs:end

    // docs:own-fiber
    // A fiber of its own from the first await to the end, for a method
    // that mostly blocks.
    [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder<>))]
    static async Task<int> Sleeper(int times)
    {
        await Task.Yield();
        for (int i = 0; i < times; i++)
            Fiber.Sleep(1);
        return times;
    }
    // docs:end

    [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder))]
    static async Task OwnFiberSteps(string name, int count)
    {
        for (int i = 0; i < count; i++)
        {
            s_log += name;
            await Task.Yield();
        }
    }

    static async Task<int> One(int i)
    {
        await Task.Delay(20);
        return i;
    }

    static int s_voidCount;

    // Waits, then takes what a cancel callback sends.
    static async Task<int> TakeAfter(Channel<int> channel)
    {
        await Task.Delay(30);
        channel.Reader.Read(out int value);
        return value;
    }

    static async void Fire(int delay)
    {
        await Task.Delay(delay);
        s_voidCount++;
    }

    // docs:cancel-loop
    // Works until canceled, checking the token between steps; returns how
    // many steps it did.
    static async Task<int> Work(CancellationToken token)
    {
        int steps = 0;
        while (!token.IsCancellationRequested)
        {
            await Task.Delay(5);
            steps++;
        }
        return steps;
    }
    // docs:end

    static async ValueTask<int> Quick(int i) => i + 1;

    static async ValueTask<int> Slow(int i)
    {
        await Task.Delay(1);
        return i + 1;
    }

    static async ValueTask Pause() => await Task.Delay(1);

    // docs:run-on-thread
    // Busy for `ms` milliseconds without waiting: on a fiber this would
    // stop every other fiber; on another thread it doesn't.
    static int Spin(int ms)
    {
        long end = Clock.Monotonic + ms * 1_000_000L;
        int turns = 0;
        while (Clock.Monotonic < end)
            turns++;
        return turns;
    }

    static async Task<int> SpinElsewhere()
    {
        int turns = await Task.RunOnThread(() => Spin(50));
        return turns;
    }
    // docs:end

    // Uses 2 MB of its stack, if it's on another thread than the one that
    // set Caller.t_here (where RunOnThread has no threads, it runs there, on
    // a smaller stack). In a class of its own: a [ThreadStatic] next to other
    // statics makes ILC's Windows debug info fail ("Failed to load type
    // TypeManagerSlot"), as zerocore's FiberExecution notes.
    static class Caller
    {
        [ThreadStatic] internal static bool t_here;
    }

    static int BigStack()
    {
        if (Caller.t_here)
            return 2;
        Span<byte> big = stackalloc byte[2 << 20];
        big.Fill(1);
        return big[0] + big[big.Length - 1];
    }

    // Another system thread, as a C library's callback thread would be: it
    // completes sources made on the fibers' thread.
    [DllImport("libc")]
    static unsafe extern int pthread_create(nint* thread, void* attributes, delegate* unmanaged<void*, void*> start, void* argument);

    static ThreadCompletionSource<int>? s_one;
    static ThreadCompletionSource<int>[]? s_many;
    static ThreadCompletionSource? s_canceled;
    static ThreadCompletionSource<int>? s_raced;
    static int s_wins, s_tried;
    static TaskCompletionSource<int>? s_plain;
    static TaskCompletionSource? s_plainNoResult;

    static void BusyFor(int ms)
    {
        long end = Clock.Monotonic + ms * 1_000_000L;
        while (Clock.Monotonic < end) { }
    }

    // docs:thread-completion
    // Runs on another thread: completes the source made on this one.
    static void CompleteElsewhere()
    {
        BusyFor(20);
        s_one!.SetResult(42);
    }
    // docs:end

    static void CompleteMany()
    {
        for (int i = 0; i < s_many!.Length; i++)
            s_many[i].SetResult(i * 2);
        s_canceled!.SetCanceled();
    }

    static void Race()
    {
        if (s_raced!.TrySetResult(1))
            Interlocked.Increment(ref s_wins);
        Interlocked.Increment(ref s_tried);
    }

    [UnmanagedCallersOnly]
    static unsafe void* OnThread(void* which)
    {
        switch ((int)(nint)which)
        {
            case 0: CompleteElsewhere(); break;
            case 1: CompleteMany(); break;
            case 3: s_plain!.SetResult(1); break;
            case 4: s_plain!.SetException(new IOException("set elsewhere")); break;
            case 5: s_plainNoResult!.TrySetException(new IOException("set elsewhere")); break;
            default: Race(); break;
        }
        return null;
    }

    // Starts `which` on a new thread, or runs it here where there are none.
    static void StartThread(int which)
    {
        unsafe
        {
            // SAFETY: the thread gets a number, not a pointer.
            nint thread = 0;
            if (pthread_create(&thread, null, &OnThread, (void*)which) == 0)
                return;
        }
        switch (which)
        {
            case 0: CompleteElsewhere(); break;
            case 1: CompleteMany(); break;
            case 3: s_plain!.SetResult(1); break;
            case 4: s_plain!.SetException(new IOException("set elsewhere")); break;
            case 5: s_plainNoResult!.TrySetException(new IOException("set elsewhere")); break;
            default: Race(); break;
        }
    }

    // docs:channel-async
    // Sends 1..10 and closes; the reader's await foreach ends there.
    static async Task Produce(Channel<int> channel)
    {
        for (int i = 1; i <= 10; i++)
            await channel.Writer.WriteAsync(i);
        channel.Writer.Complete();
    }

    static async Task<int> Consume(Channel<int> channel)
    {
        int sum = 0;
        await foreach (int value in channel.Reader.ReadAllAsync())
            sum += value;
        return sum;
    }
    // docs:end

    // ---- exceptions ----------------------------------------------------------

    // Throws after waiting: on the dispatcher, not on the caller's stack.
    // docs:fail-late
    static async Task FailLate(string message)
    {
        await Task.Yield();
        throw new IOException(message);
    }
    // docs:end

    static async Task<int> FailLateWith(int value)
    {
        await Task.Delay(1);
        if (value > 0)
            throw new InvalidOperationException("no result for " + value);
        return value;
    }

#pragma warning disable CS1998 // no await: throws in the first step, on the caller's stack
    static async Task<int> FailNow() => throw new InvalidOperationException("now");
#pragma warning restore CS1998

    // Awaits a method that faults: its own task faults with the same exception.
    static async Task<int> Outer(int value) => await FailLateWith(value) + 1;

    static async Task CancelLate(CancellationToken token)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
    }

    static async ValueTask<int> SlowFail()
    {
        await Task.Delay(1);
        throw new FormatException("from a ValueTask");
    }

    sealed class Holder
    {
        public FileStream? File;
    }

    // Opens a file in a step that then throws: the step's Catch.Run closes it.
    static async Task OpenAndFail(Holder holder)
    {
        await Task.Yield();
        holder.File = new FileStream("TASKSX.TMP", FileMode.Create);
        throw new IOException("with a file open");
    }

    static async Task UsingAcrossYield(Holder holder)
    {
        using var file = new FileStream("TASKSX.TMP", FileMode.Create);
        holder.File = file;
        await Task.Yield();
        throw new IOException("after yielding");
    }

    static async Task OpenAndWait(Holder holder, string path, Task gate)
    {
        holder.File = new FileStream(path, FileMode.Create);
        await gate;
        await Task.Yield();
        throw new IOException("after two waits");
    }

    [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder))]
    static async Task OpenAndCancel(Holder holder)
    {
        holder.File = new FileStream("TASKSX.TMP", FileMode.Create);
        await Task.Yield();
        await Task.Yield();
        throw new OperationCanceledException();
    }

    static async ValueTask<int> OpenAndRethrow(Holder holder)
    {
        await Task.Yield();
        // A successful nested Run hands this file to the current step.
        Exception? error = Catch.Run(() => holder.File = new FileStream("TASKSX.TMP", FileMode.Create));
        if (error != null)
            throw error;
        await FailLate("nested");
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("libc")] static unsafe extern int pipe(int* fds);
    [System.Runtime.InteropServices.DllImport("libc")] static unsafe extern nint write(int fd, void* buffer, nuint count);
    [System.Runtime.InteropServices.DllImport("libc")] static unsafe extern int mkfifo(byte* path, int mode);
    [System.Runtime.InteropServices.DllImport("libc")] static unsafe extern int close(int fd);
    [System.Runtime.InteropServices.DllImport("libc")] static unsafe extern int dup(int fd);
    [System.Runtime.InteropServices.DllImport("libc")] static unsafe extern int dup2(int from, int to);

    // A pipe, by its name in /dev/fd: a file that isn't on a disk. Its writer
    // stays open until CloseWriter, so a read waits for something to be written.
    sealed class Pipe : IDisposable
    {
        readonly int[] _ends = new int[2];
        public readonly bool Made;

        // SAFETY (here and below): room for two; then the pipe's own ends, each closed once.
        public Pipe()
        {
            unsafe { fixed (int* fds = _ends) Made = pipe(fds) == 0; }
            if (!Made)
                _ends[0] = _ends[1] = -1;
        }

        public FileStream Open(int bufferSize)
            => new FileStream("/dev/fd/" + _ends[0], FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize);

        // The letters a, b, c...
        public void Send(int count)
        {
            unsafe
            {
                byte* bytes = stackalloc byte[8];
                for (int i = 0; i < count; i++)
                    bytes[i] = (byte)('a' + i);
                write(_ends[1], bytes, (nuint)count);
            }
        }

        // What still reads gets the end of the file.
        public void CloseWriter()
        {
            if (_ends[1] >= 0)
                Close(_ends[1]);
            _ends[1] = -1;
        }

        public bool WriterClosed => _ends[1] < 0;

        // A stream whose reads fail: its number becomes the writing end's.
        public FileStream OpenBroken()
        {
            int number = Dup(_ends[0]); // the lowest free one, so the stream's in a moment
            Close(number);
            FileStream stream = Open(0);
            Dup(_ends[1], number);
            return stream;
        }

        static int Dup(int from, int to = -1)
        {
            // At build time, as in Close.
            if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
                return -1;
            unsafe { return to < 0 ? dup(from) : dup2(from, to); }
        }

        public void Dispose()
        {
            CloseWriter();
            if (_ends[0] >= 0)
                Close(_ends[0]);
        }

        static void Close(int end)
        {
            // At build time: UEFI has no close to link.
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                unsafe { close(end); }
        }
    }

    static async Task<bool> EndsSoon(Task task) => await Task.WhenAny(task, Task.Delay(10_000)) == task;

    // What the read returned, or -1 if it didn't end by itself: then unblock
    // makes it, so that the test goes on and says what failed.
    static async Task<int> Soon(Task<int> read, Action unblock)
    {
        if (await EndsSoon(read))
            return read.Result;
        unblock();
        await read;
        return -1;
    }

    static async Task FilesOnPipes()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || !File.Exists("/dev/fd/0"))
            return;
        using var pipe = new Pipe();
        Check("pipe", pipe.Made);
        if (!pipe.Made)
            return;
        using FileStream input = pipe.Open(0), gate1 = pipe.Open(0), gate2 = pipe.Open(0);

        // Four operations queued while the I/O thread waits in the first, or
        // before it has looked. Each that is done must say so, whatever comes
        // after it: the first read while the second waits, then the write
        // while the last read does.
        using (var file = new FileStream("TASKSA.TMP", FileMode.Create))
        {
            byte[] one = new byte[1];
            Task first = gate1.ReadAsync(new byte[1]).AsTask(), second = gate2.ReadAsync(new byte[1]).AsTask();
            Task wrote = file.WriteAsync(new byte[10_000]).AsTask();
            Task<int> last = input.ReadAsync(one).AsTask();
            pipe.Send(1);
            bool said = await EndsSoon(first);
            Check("a read is done while the next waits", said && !second.IsCompleted);
            pipe.Send(1);
            said = await EndsSoon(wrote);
            Check("a write is done while a later read waits", said && !last.IsCompleted);
            pipe.Send(1);
            Check("the last read got its byte", await last == 1 && one[0] == 'a');
        }
        File.Delete("TASKSA.TMP");

        // A read returns what has arrived, and doesn't wait for a full buffer:
        // async, and then blocking.
        byte[] big = new byte[100];
        pipe.Send(5);
        Check("ReadAsync returns what there is", await Soon(input.ReadAsync(big).AsTask(), pipe.CloseWriter) == 5 && big[4] == 'e');
        pipe.Send(4);
        Check("so does Read", await Soon(Task.RunOnThread(() => input.Read(big, 0, 100)), pipe.CloseWriter) == 4 && big[3] == 'd');

        // A stream with a buffer takes no more from a pipe than it was asked
        // for: the rest is there for another reader.
        using FileStream buffered = pipe.Open(4096);
        pipe.Send(3);
        Check("a buffered stream reads one byte", await Soon(Task.RunOnThread(() => buffered.Read(big, 0, 1)), pipe.CloseWriter) == 1 && big[0] == 'a');
        Check("and leaves the next", await Soon(buffered.ReadAsync(big.AsMemory(0, 1)).AsTask(), pipe.CloseWriter) == 1 && big[0] == 'b');
        Check("for another reader", await Soon(input.ReadAsync(big).AsTask(), pipe.CloseWriter) == 1 && big[0] == 'c');
        if (pipe.WriterClosed)
            return; // one of them failed, and there is nothing more to read

        // A read that fails isn't the end of the file.
        using (FileStream broken = pipe.OpenBroken())
        {
            Check("a failed Read throws", Catch.Run(() => broken.Read(big, 0, 1)) is IOException);
            Task<int> failed = broken.ReadAsync(big).AsTask();
            await Task.WhenAny(failed);
            Check("so does ReadAsync", failed.IsFaulted && (failed.Exception!.InnerException ?? failed.Exception) is IOException);
            Check("and the stream can be used after", Catch.Run(() => broken.Flush()) == null);
        }

        // It has no position, and says so.
        Check("a pipe can't seek", !input.CanSeek && !buffered.CanSeek);
        Check("no Position", Catch.Run(() => _ = buffered.Position) is NotSupportedException);
        Check("no Length", Catch.Run(() => _ = buffered.Length) is NotSupportedException);
        Check("no Seek", Catch.Run(() => buffered.Seek(0, SeekOrigin.Begin)) is NotSupportedException);
        pipe.Send(2);
        using (var reader = new BinaryReader(buffered))
            Check("PeekChar takes nothing", reader.PeekChar() == -1 && reader.ReadByte() == 'a' && reader.ReadByte() == 'b');

        // A whole file, to its end, without a length to start from.
        pipe.Send(6);
        Task<byte[]> all = File.ReadAllBytesAsync(input.Name);
        pipe.CloseWriter();
        Check("ReadAllBytesAsync", (await all).Length == 6);

        // Read from and written to, as a terminal is. What the first read
        // left is still there for the next, and the write needs no position.
        bool made = MakePipe("TASKSP.TMP\0"u8);
        Check("mkfifo", made);
        if (!made)
            return; // perhaps a file of that name, which isn't this test's
        Action fill = static () =>
        {
            using var more = new FileStream("TASKSP.TMP", FileMode.Open, FileAccess.Write, FileShare.Read, 0);
            more.Write(new byte[8192]);
        };
        using (var both = new FileStream("TASKSP.TMP", FileMode.Open, FileAccess.ReadWrite))
        {
            both.Write("abcde"u8);
            bool started = await Soon(Task.RunOnThread(() => both.Read(big, 0, 2)), fill) == 2 && big[1] == 'b';
            both.Write("z"u8);
            Check("a read, a write, a read", await Soon(Task.RunOnThread(() => both.Read(big, 0, 100)), fill) == 4 && started && big[0] == 'c' && big[3] == 'z');
            await both.WriteAsync(new byte[] { 1, 2 });
            Check("and async", await Soon(both.ReadAsync(big).AsTask(), fill) == 2 && big[1] == 2);
        }
        File.Delete("TASKSP.TMP");
    }

    static bool MakePipe(ReadOnlySpan<byte> name)
    {
        // At build time: DOS and UEFI have no mkfifo to link.
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            return false;
        unsafe { fixed (byte* path = name) return mkfifo(path, 0x180) == 0; } // SAFETY: ends in a zero
    }

    static async Task<FileStream> OpenAndReturn()
    {
        var file = new FileStream("TASKSX.TMP", FileMode.Create);
        await Task.Yield();
        return file;
    }

    static async Task HandlesAcrossWaits()
    {
        var a = new Holder();
        var b = new Holder();
        Exception? error = await Catch.RunAsync(() => UsingAcrossYield(a));
        Check("using across a wait", error is IOException && a.File != null && !a.File.CanWrite);

        var first = new TaskCompletionSource<int>();
        var second = new TaskCompletionSource<int>();
        Task one = OpenAndWait(a, "TASKSX.TMP", first.Task);
        Task two = OpenAndWait(b, "TASKSY.TMP", second.Task);
        first.SetResult(1);
        error = await Catch.RunAsync(() => one);
        Check("only the failed method closes its file", error is IOException && !a.File!.CanWrite && b.File!.CanWrite);
        Catch.Keep(b.File!);
        second.SetResult(2);
        error = await Catch.RunAsync(() => two);
        Check("Keep while suspended", error is IOException && b.File!.CanWrite);
        b.File!.Dispose();

        var gate = new TaskCompletionSource<int>();
        Task waiting = OpenAndWait(a, "TASKSX.TMP", gate.Task);
        a.File!.Dispose();
        using (var replacement = new FileStream("TASKSY.TMP", FileMode.Create))
        {
            gate.SetResult(3);
            error = await Catch.RunAsync(() => waiting);
            Check("close while suspended and reuse the ticket", error is IOException && replacement.CanWrite);
        }

        error = await Catch.RunAsync(() => OpenAndCancel(a));
        Check("cancellation on a dedicated fiber", error is OperationCanceledException && !a.File.CanWrite);
        error = await Catch.RunAsync(async () => await OpenAndRethrow(a));
        Check("a failing await in a ValueTask", error is IOException && error.Message == "nested" && !a.File.CanWrite);
        using (FileStream returned = await OpenAndReturn())
            Check("success leaves the returned file open", returned.CanWrite);
        File.Delete("TASKSX.TMP");
        File.Delete("TASKSY.TMP");
    }

    [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder))]
    static async Task DeferredOnFiber(Action release)
    {
        Catch.Defer(release);
        await Task.Yield();
        await Task.Yield();
        throw new OperationCanceledException();
    }

    static async ValueTask<int> DeferredValue(Action release)
    {
        Catch.Defer(release);
        await Task.Yield();
        throw new IOException("deferred value");
    }

    static async Task DeferredAcrossWaits()
    {
        int order = 0;
        var gate = new TaskCompletionSource<int>();
        Catch.Deferred pending = default;
        Task<Exception?> failed = Catch.RunAsync(async () =>
        {
            Catch.Defer(() => order = order * 10 + 1);
            pending = Catch.Defer(() => order += 100);
            await gate.Task;
            // Publishing another task must leave this step's cleanup intact.
            new TaskCompletionSource().SetResult();
            Catch.Defer(() => order = order * 10 + 2);
            await Task.Yield();
            throw new IOException("deferred");
        });
        Check("cancel a registration while suspended", pending.Cancel() && order == 0);
        gate.SetResult(1);
        Check("one cleanup list across two waits", await failed is IOException && order == 21);

        order = 0;
        Exception? error = await Catch.RunAsync(async () =>
        {
            pending = Catch.Defer(() => order++);
            await Task.Yield();
        });
        Check("async success forgets callbacks", error == null && order == 0 && !pending.Cancel());

        // Completion observers run inline and may immediately release the
        // memory that held a successful method's callbacks.
        var finish = new TaskCompletionSource();
        Task<Exception?> factory = Catch.RunAsync(() =>
        {
            pending = Catch.Defer(() => order++);
            return finish.Task;
        });
        bool expired = false;
        factory.GetAwaiter().OnCompleted(() => expired = !pending.Cancel());
        finish.SetResult();
        Check("cleanup expires before success is published",
            await factory == null && expired && order == 0);

        // A worker canceling at the same time must not leave an arena
        // watch visible after the method has forgotten its callbacks.
        bool checks = Arena.DebugChecks;
        Arena.DebugChecks = true;
        Arena callbacks = Arena.Create(4096);
        Arena.DebugChecks = checks;
        finish = new TaskCompletionSource();
        factory = Catch.RunAsync(() =>
        {
            unsafe
            {
                // SAFETY: the delegate expires before the observer runs.
                using (callbacks.AllocateObjectsHere())
                    pending = Catch.Defer(() => order++);
            }
            return finish.Task;
        });
        bool reset = false;
        factory.GetAwaiter().OnCompleted(() =>
        {
            unsafe { callbacks.Reset(); } // SAFETY: the task has succeeded.
            reset = true;
        });
        Task<bool> worker = Task.RunOnThread(() => pending.Cancel());
        finish.SetResult();
        error = await factory;
        await worker;
        unsafe { callbacks.Destroy(); } // SAFETY: both operations finished.
        Check("an observer can reset the callback's arena during cancellation",
            error == null && reset && order == 0 && !pending.Cancel());

        error = await Catch.RunAsync(() => DeferredOnFiber(() => order++));
        Check("cancellation unwinds on a dedicated fiber", error is OperationCanceledException && order == 1);
        error = await Catch.RunAsync(async () => await DeferredValue(() => order++));
        Check("a ValueTask unwinds once", error is IOException && order == 2);
    }

    static async void FireAndThrow()
    {
        await Task.Yield();
        throw new InvalidOperationException("thrown in an async void method");
    }

    static async Task ThrowLater(string message)
    {
        await Task.Yield();
        throw new IOException(message);
    }

    // docs:semaphore
    // Reads the total, waits, writes it back: without the gate, another
    // call could run in the wait and its update would be lost.
    static readonly SemaphoreSlim s_gate = new(1);
    static int s_total;

    static async Task AddOne()
    {
        await s_gate.WaitAsync();
        try
        {
            int seen = s_total;
            await Task.Yield(); // others run here
            s_total = seen + 1;
        }
        finally
        {
            s_gate.Release();
        }
    }
    // docs:end

    // The same, without the gate.
    static async Task AddOneUnguarded()
    {
        int seen = s_total;
        await Task.Yield();
        s_total = seen + 1;
    }

    // Enters, logs its name, leaves after a delay.
    static async Task Enter(SemaphoreSlim semaphore, string name, int delay)
    {
        await semaphore.WaitAsync();
        s_log += name;
        await Task.Delay(delay);
        semaphore.Release();
    }

    // Restoring the inner scope must allow a wait from before its mark.
    // Both the inner await and WhenAll must have left the observer list.
    static bool NestedObserverScopes()
    {
        var outer = new TaskCompletionSource<string>();
        var inner = new TaskCompletionSource<string>();
        Arena frame = Arena.Create(4096, "nested observers");
        bool ok;
        unsafe
        {
            // SAFETY: each wait finishes before its own scope closes.
            using (frame.OpenObjectScope())
            {
                Task<string> first = Echo(outer);
                using (frame.OpenObjectScope())
                {
                    Task<string[]> both = Task.WhenAll(inner.Task, Echo(inner));
                    inner.SetResult("two");
                    ok = both.Result[1] == "got two";
                }
                outer.SetResult("one");
                ok &= first.Result == "got one";
            }
            frame.Destroy();
        }
        return ok;
    }

    // Complete the oldest registration first on every step. This grows
    // the observer table several times and exercises removal after collisions.
    static bool CompleteInOrder(int count)
    {
        Arena frame = Arena.Create(4096, "many observers");
        bool ok;
        unsafe
        {
            // SAFETY: the combined task and all its inputs finish here.
            using (frame.OpenObjectScope())
            {
                var sources = new TaskCompletionSource[count];
                var tasks = new Task[count];
                for (int i = 0; i < count; i++)
                {
                    sources[i] = new TaskCompletionSource();
                    tasks[i] = sources[i].Task;
                }
                Task all = Task.WhenAll(tasks);
                for (int i = 0; i < count; i++)
                    sources[i].SetResult();
                ok = all.IsCompletedSuccessfully;
            }
            frame.Destroy();
        }
        return ok;
    }

    static nint AllocatorContext()
    {
        unsafe
        {
            // SAFETY: compare only, without dereferencing the context.
            System.Runtime.ObjectAllocator.Get(out _, out void* context);
            return (nint)context;
        }
    }

    static async Task<bool> ResumeIn(nint expected, bool fail = false)
    {
        await Task.Yield();
        if (fail) throw new InvalidOperationException("scoped failure");
        if (AllocatorContext() != expected) return false;
        await Task.Delay(1);
        return AllocatorContext() == expected;
    }

    [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder<>))]
    static async Task<bool> OwnResumeIn(nint expected)
    {
        await Task.Yield();
        return AllocatorContext() == expected;
    }

    static bool ScopedSteps()
    {
        Arena frame = Arena.Create(4096);
        nint previous = AllocatorContext();
        bool ok;
        unsafe
        {
            // SAFETY: every continuation finishes before the arena is freed.
            using (frame.OpenObjectScope())
            {
                nint context = AllocatorContext();
                Task<bool> first = ResumeIn(context);
                Task<bool> second = OwnResumeIn(context);
                Task<bool> fault = ResumeIn(context, fail: true);
                // The next step on the dispatcher after the fault must
                // see its original allocator even before the scope closes.
                Task<bool> next;
                using (System.Runtime.ObjectAllocator.Lasting())
                    next = ResumeIn(0);
                ok = first.Result & second.Result & next.Result & fault.IsFaulted;
            }
            frame.Destroy();
        }
        return ok && AllocatorContext() == previous && ResumeIn(previous).Result;
    }

    // docs:wait-in-scope
    static async Task<string> LoadPage(string name)
    {
        await Task.Delay(5);
        return $"{name} page";
    }

    static int CountLetters(Arena work, string name)
    {
        Arena.ObjectScope scope;
        // SAFETY: the task ends in the block; only a number leaves it.
        unsafe { scope = work.OpenObjectScope(); }
        using (scope)
        {
            Task<string> page = LoadPage(name);
            page.Wait();
            return page.Result.Length;
        }   // the task, its delay and the page are freed here
    }
    // docs:end

    // Every object of the call is in its arena, so the heap doesn't grow.
    static bool WaitInScopeLeavesNothing()
    {
        Arena work = Arena.Create(4096, "wait in a scope");
        bool ok = CountLetters(work, "news") == 9;
        long before = GC.GetTotalAllocatedBytes(true);
        for (int i = 0; i < 20; i++)
            ok &= CountLetters(work, "weather") == 12;
        ok &= GC.GetTotalAllocatedBytes(true) == before && work.Used == 0;
        unsafe { work.Destroy(); } // SAFETY: every call has ended
        return ok;
    }

    // Two calls that overlap, each with an arena of its own.
    static async Task<bool> WaitInTwoScopes()
    {
        // docs:two-arenas
        Arena first = Arena.Create(4096);
        Arena second = Arena.Create(4096);
        int[] letters = await Task.WhenAll(
            Task.Run(() => CountLetters(first, "news")),
            Task.Run(() => CountLetters(second, "weather")));
        // docs:end
        bool ok = letters[0] == 9 && letters[1] == 12 && first.Used == 0 && second.Used == 0;
        unsafe { first.Destroy(); second.Destroy(); } // SAFETY: both calls have ended
        return ok;
    }

    // A WhenAny and a WaitAsync made in an object scope, on tasks from outside
    // it that complete only after the scope has ended: those tasks must not
    // keep the observers the scope made, which it frees. The memory is
    // handed out again at once, filled with 0xFF, so completing a task that
    // still had one would call through garbage.
    static bool ObserversLeaveWithTheirScope()
    {
        var pending = new TaskCompletionSource();
        var pendingResult = new TaskCompletionSource<int>();
        var pendingSwapped = new TaskCompletionSource();
        Arena frame = Arena.Create(4096, "observers");
        Arena.ObjectScope objects;
        bool lost;
        unsafe { objects = frame.OpenObjectScope(); } // SAFETY: what's made inside is done with before the block ends
        using (objects)
        {
            Task winner = Task.WhenAny(pending.Task, Task.Delay(1)).Result;
            var tokens = new CancellationTokenSource();
            Task<int> gaveUp = pendingResult.Task.WaitAsync(tokens.Token);
            tokens.Cancel();
            // The caller's array changes after WhenAny: WhenAny still leaves
            // the task that was in it.
            Task[] watched = { pendingSwapped.Task, Task.Delay(1) };
            Task<Task> any = Task.WhenAny(watched);
            watched[0] = Task.CompletedTask;
            lost = winner != pending.Task && gaveUp.IsCanceled && any.Result != pendingSwapped.Task;
        }
        byte[] filler;
        unsafe { objects = frame.AllocateObjectsHere(); } // SAFETY: filler is used only until Destroy
        using (objects)
            filler = new byte[2048];
        filler.AsSpan().Fill(0xFF);
        pending.SetResult();
        pendingResult.SetResult(1);
        pendingSwapped.SetResult();
        bool untouched = true;
        foreach (byte b in filler)
            untouched &= b == 0xFF;
        unsafe { frame.Destroy(); } // SAFETY: filler isn't used after
        return lost && untouched;
    }

    // An arena that a completion callback empties and fills again with 0xFF,
    // while the task it observes is being completed: the memory of what was
    // made in it is then garbage.
    static Arena s_reused;
    static byte[]? s_reusedFiller;
    static CancellationTokenSource? s_reusedTokens;

    // Made before Main: a lambda written inside an object scope would be
    // made there the first time it runs, and cached in a static field the
    // compiler adds, which the arena's Reset leaves pointing at freed memory.
    static readonly Action s_emptyTheArena = static () => EmptyTheArena();

    static void EmptyTheArena()
    {
        s_reusedTokens?.Cancel();
        // Made in the arena: no static may point there when it is reset.
        s_reusedTokens = null;
        unsafe { s_reused.Reset(); } // SAFETY: what was made in it isn't used after, by the program
        Arena.ObjectScope objects;
        unsafe { objects = s_reused.AllocateObjectsHere(); } // SAFETY: the filler lives until Destroy
        using (objects)
            s_reusedFiller = new byte[2048];
        s_reusedFiller.AsSpan().Fill(0xFF);
    }

    static bool ReusedArenaUntouched()
    {
        bool untouched = true;
        foreach (byte b in s_reusedFiller!)
            untouched &= b == 0xFF;
        s_reusedFiller = null;
        s_reusedTokens = null;
        unsafe { s_reused.Destroy(); } // SAFETY: nothing in it is used after
        return untouched;
    }

    // A WaitAsync made in an arena on a task from outside, whose other
    // observer, called first, cancels the WaitAsync and empties the arena:
    // completing the task must not call the WaitAsync's freed observer.
    static bool CallbackEndsAnotherObserversScope()
    {
        var pending = new TaskCompletionSource();
        s_reused = Arena.Create(4096, "observers2");
        Arena.ObjectScope objects;
        unsafe { objects = s_reused.AllocateObjectsHere(); } // SAFETY: freed by EmptyTheArena, then unused
        using (objects)
        {
            s_reusedTokens = new CancellationTokenSource();
            _ = pending.Task.WaitAsync(s_reusedTokens.Token);
        }
        // Registered last, so called first.
        pending.Task.GetAwaiter().OnCompleted(static () => EmptyTheArena());
        pending.SetResult();
        return ReusedArenaUntouched();
    }

    // A WhenAny made in an arena, whose own completion callback empties the
    // arena: WhenAny must have detached every observer before telling
    // anyone, even when the winning task appears twice and the callback
    // also frees the winner itself.
    static bool WhenAnyCallbackEndsItsScope()
    {
        var pending = new TaskCompletionSource();
        TaskCompletionSource gate;
        s_reused = Arena.Create(4096, "whenany2");
        Arena.ObjectScope objects;
        unsafe { objects = s_reused.AllocateObjectsHere(); } // SAFETY: freed by EmptyTheArena, then unused
        using (objects)
        {
            gate = new TaskCompletionSource();
            Task.WhenAny(gate.Task, pending.Task, gate.Task, pending.Task)
                .GetAwaiter().OnCompleted(s_emptyTheArena);
        }
        gate.SetResult();
        pending.SetResult(); // must find no observer of the freed WhenAny
        return ReusedArenaUntouched();
    }

    // CancelAfter's cancel runs a turn later, on its own fiber. TryReset in
    // that turn stops it, as before the timer fired; and a source whose scope
    // ended in that turn isn't touched. Both delays are due by the time
    // Task.Delay's fiber runs again (BusyFor), the gate's first, so the
    // waiting fiber runs before the cancel's.
    static bool ResetBeforeTheCancelRuns()
    {
        Task gate = Task.Delay(10);
        var source = new CancellationTokenSource();
        source.CancelAfter(10);
        BusyFor(30);
        gate.Wait();
        bool reset = source.TryReset();
        Task.Delay(20).Wait(); // the cancel's fiber has had its turn
        return reset && !source.IsCancellationRequested;
    }

    static bool SourceFreedBeforeTheCancelRuns()
    {
        Task gate = Task.Delay(10);
        Arena frame = Arena.Create(4096, "cancel");
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); } // SAFETY: nothing made inside is used after the block
        using (objects)
        {
            var source = new CancellationTokenSource();
            source.CancelAfter(10);
            BusyFor(30);
            gate.Wait();
            source.Dispose();
        }
        byte[] filler; // zeros, where the source was: a Cancel would set its flag
        unsafe { objects = frame.AllocateObjectsHere(); } // SAFETY: filler is used only until Destroy
        using (objects)
            filler = new byte[1024];
        Task.Delay(20).Wait();
        bool untouched = true;
        foreach (byte b in filler)
            untouched &= b == 0;
        unsafe { frame.Destroy(); } // SAFETY: filler isn't used after
        return untouched;
    }

    static async Task WaitTwice(Task first, Task second)
    {
        await first;
        await second;
    }

    // The source survives the arena. No timer or ready queue points to
    // the wait yet, but completing the source would call freed memory.
    static void ObserverInScope(string kind)
    {
        Arena.DebugChecks = true;
        var source = new TaskCompletionSource<string>();
        var other = new TaskCompletionSource<string>();
        Arena frame = Arena.Create(4096, "observers");
        Arena.ObjectScope objects;
        unsafe
        {
            objects = kind == "await-in-scope" ? frame.OpenObjectScope() : frame.AllocateObjectsHere();
        }
        using (objects)
        {
            switch (kind)
            {
                case "await-in-scope": _ = Echo(source); break;
                case "all-in-scope": _ = Task.WhenAll(source.Task, other.Task); break;
                case "any-in-scope": _ = Task.WhenAny(source.Task, other.Task); break;
                case "wait-in-scope": _ = source.Task.WaitAsync(new CancellationTokenSource().Token); break;
                case "again-in-scope": _ = WaitTwice(other.Task, source.Task); break;
            }
        }
        if (kind == "again-in-scope")
        {
            // The same box registers on source from outside the object scope.
            Arena.DebugChecks = false; // the existing arena is still checked
            other.SetResult("first");
            Fiber.Run();
        }
        unsafe
        {
            if (kind == "any-in-scope")
                frame.Destroy();
            else
                frame.Reset();
        }
    }

    // Under Arena.DebugChecks, a Task.Delay made in an object scope and still
    // pending when the scope ends stops the program: the timer fiber would
    // complete freed memory.
    static void DelayInScope()
    {
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(4096, "frame");
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
        {
            // Made in the scope's arena, and still on the timer list when the
            // scope frees it: the timer fiber would complete freed memory.
            _ = System.Threading.Tasks.Task.Delay(1000);
        }
    }

    // The same with a call on another thread, or a file read there: the
    // worker would run the freed lambda, the I/O thread read into a freed
    // buffer, and Fiber.Run then complete a freed task.
    static void ThreadWorkInScope(bool file)
    {
        // Its own file to read: the program's path can be gone (a rebuild
        // replaced it), and then the read fails before it starts. test.sh
        // removes it after; where it runs elsewhere (a device), Tasks' own
        // run removes it, as it does after its FileStream checks.
        if (file)
            File.WriteAllBytes("TASKSX.TMP", new byte[64 * 1024]);
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(4096, "frame");
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
        {
            // (The lambda captures a local: one that captures nothing would
            // be cached in a static field, which the check finds first.)
            int milliseconds = 200;
            if (file)
                _ = File.ReadAllBytesAsync("TASKSX.TMP");
            else
                _ = System.Threading.Tasks.Task.RunOnThread(() => Spin(milliseconds));
        }
    }

    sealed class Spinner
    {
        internal int Milliseconds = 200;
        internal int Run() => Spin(Milliseconds);
    }

    // A call on another thread whose delegate is made outside the arena but
    // whose receiver is in it: resetting the arena would free the object
    // the worker is using.
    static void ThreadTargetInScope()
    {
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(4096, "frame");
        Spinner spinner;
        Arena.ObjectScope objects;
        unsafe { objects = frame.AllocateObjectsHere(); }
        using (objects)
            spinner = new Spinner();
        _ = System.Threading.Tasks.Task.RunOnThread(spinner.Run);
        unsafe { frame.Reset(); } // SAFETY: the check under test stops it
    }

    static async Task RendezvousCallbacks()
    {
        var queue = Channel.CreateBounded<int>(0);
        var writable = queue.Writer.WaitToWriteAsync();
        writable.GetAwaiter().OnCompleted(() => queue.Writer.TryWrite(31));
        int result = await Task.Run(() => queue.Reader.Read(out int n) ? n : -1);
        Check("inline writer wakes parked reader", await writable && result == 31);

        int received = 0;
        var readable = queue.Reader.WaitToReadAsync();
        readable.GetAwaiter().OnCompleted(() => queue.Reader.TryRead(out received));
        await Task.Run(() => queue.Writer.Write(32));
        Check("inline reader wakes parked writer", await readable && received == 32);
    }

    static async Task ChannelChecks()
    {
        var bounded = Channel.CreateBounded<int>(2);
        ChannelWriter<int> writer = bounded;
        ChannelReader<int> reader = bounded;
        Task completion = reader.Completion;
        Check("bounded writes", writer.TryWrite(1) && writer.TryWrite(2) && !writer.TryWrite(3));
        Check("peek keeps the head", reader.CanCount && reader.CanPeek && reader.Count == 2
            && reader.TryPeek(out int head) && head == 1 && reader.Count == 2);
        ValueTask<bool> room = writer.WaitToWriteAsync();
        ValueTask third = writer.WriteAsync(3);
        Check("full waits", !room.IsCompleted && !third.IsCompleted);
        Check("oldest first", await reader.ReadAsync() == 1);
        await third;
        Check("refilled from writer", reader.Count == 2 && await reader.ReadAsync() == 2 && await room);
        Check("complete once", writer.TryComplete() && !writer.TryComplete() && !writer.TryWrite(4));
        Check("drain", !completion.IsCompleted && !await writer.WaitToWriteAsync()
            && await reader.WaitToReadAsync() && await reader.ReadAsync() == 3);
        await completion;
        Check("drained", !await reader.WaitToReadAsync() && !reader.TryRead(out _));
        Check("late read", await Catch.RunAsync(async () => { await reader.ReadAsync(); }) is ChannelClosedException);
        Check("late write", await Catch.RunAsync(async () => await writer.WriteAsync(0)) is ChannelClosedException);
        Check("repeat complete", Catch.Run(() => writer.Complete()) is ChannelClosedException);

        var handoff = Channel.CreateBounded<int>(0);
        Check("no receiver", !handoff.Writer.TryWrite(1));
        ValueTask<bool> ready = handoff.Writer.WaitToWriteAsync();
        ValueTask<int> read = handoff.Reader.ReadAsync();
        Check("direct handoff", await ready && handoff.Writer.TryWrite(7) && await read == 7);
        ValueTask offered = handoff.Writer.WriteAsync(8);
        Check("peek at pending writer", handoff.Reader.Count == 0 && handoff.Reader.TryPeek(out int peek)
            && peek == 8 && !offered.IsCompleted && await handoff.Reader.ReadAsync() == 8);
        await offered;
        ValueTask<int> blocked = handoff.Reader.ReadAsync();
        ValueTask<bool> waiting = handoff.Reader.WaitToReadAsync();
        handoff.Writer.Complete();
        Check("wake empty", !await waiting && await Catch.RunAsync(async () => { await blocked; }) is ChannelClosedException);

        var full = Channel.CreateBounded<int>(1);
        full.Writer.TryWrite(42);
        ValueTask write = full.Writer.WriteAsync(43);
        var cancel = new CancellationTokenSource();
        ValueTask<bool> canceled = full.Writer.WaitToWriteAsync(cancel.Token);
        ValueTask<bool> pending = full.Writer.WaitToWriteAsync();
        cancel.Cancel();
        Check("cancel just one", canceled.IsCanceled && !pending.IsCompleted);
        await Catch.RunAsync(async () => { await canceled; });
        full.Writer.Complete();
        Check("wake full", !await pending && await Catch.RunAsync(async () => await write) is ChannelClosedException);
        Check("keep accepted items only", await full.Reader.ReadAsync() == 42 && !full.Reader.TryRead(out _));

        var growing = Channel.CreateUnbounded<int>();
        bool fifo = true;
        for (int i = 0; i < 300; i++)
            fifo &= growing.Writer.TryWrite(i);
        growing.Writer.Complete();
        Check("unbounded buffer", growing.Reader.Count == 300 && growing.Reader.TryPeek(out int first) && first == 0);
        int n = 0;
        await foreach (int i in growing.Reader.ReadAllAsync())
            fifo &= i == n++;
        Check("unbounded FIFO", fifo && n == 300 && growing.Reader.Completion.IsCompletedSuccessfully);

        var faults = Channel.CreateUnbounded<int>();
        var failure = new Exception("producer failed");
        var stream = faults.Reader.ReadAllAsync().GetAsyncEnumerator();
        ValueTask<bool> next = stream.MoveNextAsync();
        faults.Writer.Complete(failure);
        Check("stream forwards failure", await Catch.RunAsync(async () => { await next; }) == failure);
        await stream.DisposeAsync();
        Check("completion forwards failure", await Catch.RunAsync(async () => await faults.Reader.Completion) == failure);
        Exception? closed = await Catch.RunAsync(async () => { await faults.Reader.ReadAsync(); });
        Check("read wraps failure", closed is ChannelClosedException && closed.InnerException == failure);
    }

    // Make the first waiter, registration and completion task inside a
    // shorter scope, then reuse them after the arena has gone away.
    static void ChannelScope()
    {
        var channel = Channel.CreateBounded<int>(1);
        var cancel = new CancellationTokenSource();
        var empty = Channel.CreateBounded<int>(1);
        var full = Channel.CreateBounded<int>(1);
        full.Writer.TryWrite(1);
        var read = empty.Reader.ReadAsync();
        var write = full.Writer.WriteAsync(2);
        Arena frame = Arena.Create(4096);
        unsafe
        {
            // SAFETY: the channels own the pending tasks and their errors.
            using (frame.AllocateObjectsHere())
            {
                empty.Writer.Complete();
                full.Writer.Complete();
                _ = channel.Reader.Completion;
                var first = channel.Reader.ReadAsync(cancel.Token);
                channel.Writer.TryWrite(10);
                Check("first read in a scope", first.Result == 10);
            }
            frame.Destroy();
        }
        Check("reader error outlives completing scope",
            Catch.Run(() => read.Result, out int _) is ChannelClosedException);
        Check("writer error outlives completing scope",
            Catch.Run(() => write.GetAwaiter().GetResult()) is ChannelClosedException);
        var second = channel.Reader.ReadAsync(cancel.Token);
        channel.Writer.TryWrite(11);
        channel.Writer.Complete();
        Check("reuse outside the scope", second.Result == 11 && channel.Reader.Completion.IsCompletedSuccessfully);
    }

    // The task and its state machine live outside the arena. Only the
    // suspended flow still points inside it when the parent resets it.
    static void LocalInScope()
    {
        Arena.DebugChecks = true;
        var local = new AsyncLocal<object?>();
        var source = new TaskCompletionSource<string>();
        Arena frame = Arena.Create(1024, "suspended local");
        Arena.ObjectScope objects;
        unsafe { objects = frame.AllocateObjectsHere(); }
        using (objects)
            local.Value = new object();
        _ = Echo(source);
        local.Value = null;
        unsafe { frame.Reset(); } // SAFETY: the guard under test stops it
    }

    static void CheckCanceledFactories()
    {
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        var token = stopped.Token;
        Task plain = Task.FromCanceled(token);
        Task<int> typed = Task.FromCanceled<int>(token);
        Check("FromCanceled keeps the token", plain.IsCanceled && !plain.IsFaulted &&
            Catch.Run(() => plain.GetAwaiter().GetResult()) is TaskCanceledException a &&
            a.CancellationToken == token);
        Check("FromCanceled<int> keeps the token", typed.IsCanceled && !typed.IsFaulted &&
            Catch.Run(() => { _ = typed.GetAwaiter().GetResult(); }) is TaskCanceledException b &&
            b.CancellationToken == token);
    }

    static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "local-in-scope")
        {
            LocalInScope();
            return 0;
        }
        if (args.Length > 0 && args[0] == "hog")
        {
            // Busy for 200 ms between two awaits: the dispatcher's watchdog
            // checks each step of an async method.
            Fiber.WatchdogMilliseconds = 50;
            await Task.Yield();
            long until = Clock.Monotonic + 200 * 1_000_000L;
            while (Clock.Monotonic < until) { }
            await Task.Yield();
            return 0;
        }

        if (args.Length > 0 && args[0] == "canceled")
        {
            await Task.FromCanceled(new CancellationToken(true));
            return 0;
        }
        if (args.Length > 0 && args[0] == "closed")
        {
            var closed = Channel.CreateBounded<int>(0);
            closed.Writer.Complete();
            await closed.Reader.ReadAsync();
            return 0;
        }
        if (args.Length > 0 && args[0] == "twice")
        {
            // Long enough that the second wait never finds a tick already
            // come (slow emulators): it has to wait, so it reuses the task.
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            ValueTask<bool> once = timer.WaitForNextTickAsync();
            await once;
            await timer.WaitForNextTickAsync();
            await once; // its task has been reused
            return 0;
        }
        if (args.Length > 0 && args[0] is "await-in-scope" or "all-in-scope"
            or "any-in-scope" or "wait-in-scope" or "again-in-scope")
        {
            ObserverInScope(args[0]);
            return 0;
        }
        if (args.Length > 0 && args[0] == "delay-in-scope")
        {
            DelayInScope();
            return 0;
        }
        if (args.Length > 0 && args[0] == "thread-target-in-scope")
        {
            ThreadTargetInScope();
            return 0;
        }
        if (args.Length > 0 && args[0] is "thread-call-in-scope" or "file-in-scope")
        {
            ThreadWorkInScope(args[0] == "file-in-scope");
            return 0;
        }
        if (args.Length > 0 && args[0] == "full")
        {
            new SemaphoreSlim(1, 1).Release();
            return 0;
        }
        if (args.Length > 0 && args[0] == "crossthread")
        {
            // A plain TaskCompletionSource completed on another thread.
            s_plain = new TaskCompletionSource<int>();
            StartThread(3);
            BusyFor(5000); // the other thread stops the program meanwhile
            return 0;
        }
        if (args.Length > 0 && (args[0] == "crossthread-fault" || args[0] == "crossthread-tryfault"))
        {
            // The same with SetException, and with the plain source's
            // TrySetException.
            s_plain = new TaskCompletionSource<int>();
            s_plainNoResult = new TaskCompletionSource();
            StartThread(args[0] == "crossthread-fault" ? 4 : 5);
            BusyFor(5000); // the other thread stops the program meanwhile
            return 0;
        }
        if (args.Length > 0 && args[0] == "forwarded")
        {
            // Faults that Task.Run of an async lambda and WaitAsync pass on
            // from a task the program can't reach: awaiting the outer task
            // observes them, so nothing is reported when Main returns.
            Exception? e1 = await Catch.RunAsync(() => Task.Run(async () =>
            {
                await Task.Yield();
                throw new InvalidOperationException("from Task.Run");
            }));
            Exception? e2 = await Catch.RunAsync(() => Task.Run<int>(async () =>
            {
                await Task.Yield();
                throw new InvalidOperationException("from Task.Run<int>");
            }));
            var forwardedSource = new TaskCompletionSource();
            Task forwardedWait = forwardedSource.Task.WaitAsync(new CancellationTokenSource().Token);
            forwardedSource.SetException(new InvalidOperationException("from WaitAsync"));
            Exception? e3 = await Catch.RunAsync(() => forwardedWait);
            return e1 is InvalidOperationException && e2 is InvalidOperationException
                && e3 is InvalidOperationException ? 0 : 1;
        }
        if (args.Length > 0 && args[0] == "throw")
        {
            new CancellationToken(true).ThrowIfCancellationRequested();
            return 0;
        }
        if (args.Length > 0 && args[0] == "void-throw")
        {
            FireAndThrow();
            await Task.Delay(50);
            return 0;
        }
        if (args.Length > 0 && (args[0] == "unobserved" || args[0] == "unobserved-exit"))
        {
            _ = ThrowLater("never awaited");
            Task awaitedLate = ThrowLater("awaited late");
            await Task.Delay(50);
            await awaitedLate.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (args[0] == "unobserved-exit")
                Environment.Exit(3);
            return 0;
        }
        if (args.Length > 0 && args[0] == "main-throw")
        {
            await Task.Yield();
            throw new IOException("thrown in async Main");
        }

        // Main runs on the program's own stack until its first await that
        // waits (then on the dispatcher, like any async method): Fiber.Run
        // can be called here. A canceled delay leaves the timer, so Run
        // doesn't wait the 5 s for it. Checked in Cancellation.
        var early = new CancellationTokenSource();
        Task longDelay = Task.Delay(5_000, early.Token);
        early.Cancel();
        long runStart = Clock.Monotonic;
        Fiber.Run();
        // (Half the delay, not "at once": a busy machine or .NET's GC under
        // dotnet/test.sh --gc-stress can stop the program for a second.)
        bool runDidntWait = Milliseconds(runStart) < 2500 && longDelay.IsCanceled;

        s_log = "";
        long orderStart = Clock.Monotonic;
        // docs:await
        // Each call runs until its first await, then returns, and the
        // caller goes on: a and b wait at the same time, on fibers.
        Task<int> a = Twice("a", 1, 30), b = Twice("b", 2, 10);
        s_log += "main ";
        // docs:end
        // b is surely due first when the two calls took under 20 ms. After
        // a longer pause (a busy machine, or .NET's GC under --gc-stress)
        // either may be due first, so either order is right.
        bool bDueFirst = Milliseconds(orderStart) < 20;
        Check("caller goes on at the first await", s_log == "a1 b1 main ");
        Check("not done yet", !a.IsCompleted && !b.IsCompleted);
        int sum = await a + await b;
        Check("results", sum == 6);
        Check("b finishes first", s_log == "a1 b1 main b2 a2 "
            || (!bDueFirst && s_log == "a1 b1 main a2 b2 "));
        End("Order");

        // A method that doesn't wait completes before it returns, with no fiber.
        s_log = "";
        int fibers = Fiber.Count;
        Task<int> n = NoWait(41);
        Check("completed at once", n.IsCompleted && n.Result == 42);
        Check("no fiber", Fiber.Count == fibers);
        Check("await a completed task", await n == 42);
        Check("CompletedTask", Task.CompletedTask.IsCompleted && Task.FromResult(7).Result == 7);
        Check("Delay(0) is done", Task.Delay(0).IsCompleted);
        End("Synchronous");

        long start = Clock.Monotonic;
        // docs:when-all
        // Three delays of 50 ms side by side take about 50 ms, not 150.
        int[] all = await Task.WhenAll(
            Twice("x", 1, 50), Twice("y", 2, 50), Twice("z", 3, 50));
        // docs:end
        long ms = Milliseconds(start);
        Check("WhenAll results in order", all.Length == 3 && all[0] == 2 && all[1] == 4 && all[2] == 6);
        Check($"WhenAll took {ms} ms, at least 50", ms >= 49);
        // Side by side, not one after another: all three have started
        // before the first is done. (Not "in under 140 ms" or "done within
        // 40 ms of each other": a busy machine can deliver a timer 100 ms
        // late, as macOS does to a throttled process, and a pause between
        // the calls, such as .NET's GC under --gc-stress, spreads them out.
        // One after another, a delay would start only after the last ended.)
        long[] done = await Task.WhenAll(DoneAt(50, 0), DoneAt(50, 1), DoneAt(50, 2));
        long lastStart = Math.Max(s_started[0], Math.Max(s_started[1], s_started[2]));
        long firstDone = Math.Min(done[0], Math.Min(done[1], done[2]));
        Check("side by side: all three started before the first was done", lastStart < firstDone);
        Task first = await Task.WhenAny(Task.Delay(200), Task.Delay(20));
        Check("WhenAny", first.IsCompleted);
        Task<int> slow = Twice("s", 1, 200), fast = Twice("f", 5, 10);
        Check("WhenAny<T> gives the first", await await Task.WhenAny(slow, fast) == 10);
        // The slower one goes on, and writes to the log when it's done: wait
        // for it, so that doesn't land in the next section's log.
        Check("the slower one finishes too", await slow == 2);
        await Task.WhenAll(Task.Delay(1), Task.CompletedTask);
        Check("WhenAll()", (await Task.WhenAll(new Task<int>[0])).Length == 0);
        End("WhenAll and WhenAny");

        // Task.Yield lets the others run: two loops interleave.
        s_log = "";
        await Task.WhenAll(Steps("a", 3), Steps("b", 3));
        Check($"interleaved: {s_log}", s_log == "abababa" || s_log == "ababab");
        End("Yield");

        // docs:task-run
        // Task.Run starts a fiber.
        Task<int> run = Task.Run(() => 6 * 7);
        Check("Task.Run<T>", await run == 42);
        // docs:end
        int counter = 0;
        Task<int> runAsync = Task.Run(async () =>
        {
            await Task.Delay(5);
            return 9;
        });
        Check("Task.Run async", await runAsync == 9);
        await Task.Run(() => { counter++; });
        Check("Task.Run Action", counter == 1);
        End("Task.Run");

        // A task completed by hand wakes its awaiters.
        var source = new TaskCompletionSource<string>();
        Task<string> echo = Echo(source);
        Check("waiting", !echo.IsCompleted);
        _ = Task.Run(async () =>
        {
            await Task.Delay(5);
            source.SetResult("it");
        });
        Check("TaskCompletionSource", await echo == "got it");
        Check("TrySetResult after", !source.TrySetResult("again"));
        End("TaskCompletionSource");

        // Recursion: each level that waits has a box of its own.
        // Without waiting, the calls nest on this stack: fewer on a
        // microcontroller, whose stack is a few KB.
        bool small = Fiber.DefaultStackSize < 64 * 1024;
        Check("Sum without waiting", await Sum(small ? 10 : 100) == (small ? 55 : 5050));
        fibers = Fiber.Count;
        Task<int> deep = SumWaiting(1000);
        Check($"waiting at 1000 levels: {Fiber.Count - fibers} more fibers", Fiber.Count <= fibers + 1);
        Check("Sum waiting at every level", await deep == 500500);
        End("Recursion");

        // Many at once: a box and two tasks each, and two fibers in all
        // (the timer's and the dispatcher's). 100 on a small machine.
        int many = small ? 100 : 10_000;
        long before = GC.GetTotalAllocatedBytes();
        var waiting = new Task<int>[many];
        for (int i = 0; i < many; i++)
            waiting[i] = One(i);
        long perCall = (GC.GetTotalAllocatedBytes() - before) / many;
        Check($"{many} waiting: {Fiber.Count} fibers", Fiber.Count <= fibers + 2);
        Check($"{perCall} bytes each, under 400", perCall < 400);
        long manySum = 0;
        foreach (int r in await Task.WhenAll(waiting))
            manySum += r;
        Check("all done", manySum == (long)many * (many - 1) / 2);
        End("Many");

        // docs:wait
        // Wait and Result block the caller: in a fiber, only that fiber.
        Task<int> later = Twice("w", 4, 10);
        Check("Result waits", later.Result == 8);
        Task delay = Task.Delay(10);
        delay.Wait();
        Check("Wait", delay.IsCompleted);
        Task<int> inFiber = Task.Run(() => Twice("v", 3, 10).Result);
        Check("Result in a fiber", await inFiber == 6);
        // docs:end
        End("Wait");

        // docs:fiber-sender
        // Async code and channels mix: an async method on its fiber receives.
        var channel = Channel.CreateBounded<int>(0);
        Task<int> received = Receiver(channel);
        Fiber.Spawn(channel, static ch =>
        {
            for (int i = 1; i <= 10; i++)
                ch.Writer.Write(i);
            ch.Writer.Complete();
        });
        Check("channel total", await received == 55);
        // docs:end
        Task<int> sleeper = Sleeper(3);
        Check("own fiber", await sleeper == 3);
        s_log = "";
        await Task.WhenAll(OwnFiberSteps("a", 3), Steps("b", 3));
        Check($"own fiber and dispatcher interleave: {s_log}", s_log.Length == 6 && s_log.StartsWith("ab"));
        End("Blocking");

        // ConfigureAwait changes nothing; async void runs to its end.
        Check("ConfigureAwait", await Twice("c", 2, 1).ConfigureAwait(false) == 4);
        Fire(5);
        Fire(1);
        await Task.Delay(30);
        Check("async void", s_voidCount == 2);
        End("Odds and ends");

        // docs:cancel
        // A delay of 10 s, canceled after 20 ms: SuppressThrowing makes the
        // await return (a plain await would end the program).
        using (var cts = new CancellationTokenSource(20))
        {
            Task pause = Task.Delay(10_000, cts.Token);
            await pause.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Console.WriteLine($"canceled: {pause.IsCanceled}");
        }
        // docs:end
        start = Clock.Monotonic;
        using (var cts = new CancellationTokenSource(20))
        {
            Task pause = Task.Delay(10_000, cts.Token);
            await pause.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Check("delay canceled", pause.IsCanceled && pause.Status == TaskStatus.Canceled && !pause.IsCompletedSuccessfully);
        }
        // Half the 10 s, as for Run above: proves it didn't wait, and
        // allows for a program stopped for a second.
        Check($"canceled in {Milliseconds(start)} ms, under 5000", Milliseconds(start) < 5000);

        Check("Run doesn't wait for a canceled delay", runDidntWait);
        var tokens = new CancellationTokenSource();
        Check("Delay(-1) waits for the token", Task.Delay(-1, new CancellationToken(true)).IsCanceled);
        // Without a token, -1 (Timeout.Infinite) never completes, as in .NET:
        // a WhenAny with it is the other task's.
        Task forever = Task.Delay(-1), foreverSpan = Task.Delay(Timeout.InfiniteTimeSpan);
        Task soon = Task.Delay(10);
        Check("Delay(-1) never completes", await Task.WhenAny(forever, foreverSpan, soon) == soon
            && !forever.IsCompleted && !foreverSpan.IsCompleted);
        Check("Delay(-5) throws", Catch.Run(() => Task.Delay(-5)) is ArgumentOutOfRangeException
            && Catch.Run(() => Task.Delay(TimeSpan.FromMilliseconds(-5))) is ArgumentOutOfRangeException);

        // Callbacks: the last registered first; a removed one doesn't run.
        tokens = new CancellationTokenSource();
        string calls = "";
        tokens.Token.Register(() => calls += "a");
        var removed = tokens.Token.Register(() => calls += "x");
        tokens.Token.Register(s => calls += (string)s!, "b");
        removed.Dispose();
        Check("not yet", calls == "" && !tokens.IsCancellationRequested);
        tokens.Cancel();
        tokens.Cancel();
        Check($"callbacks: {calls}", calls == "ba" && tokens.Token.IsCancellationRequested);
        tokens.Token.Register(() => calls += "c");
        Check("registered after: runs at once", calls == "bac");
        Check("tokens", CancellationToken.None == default && !CancellationToken.None.CanBeCanceled && new CancellationToken(true).IsCancellationRequested);

        // A linked tokens is canceled with any of its parents.
        var parent1 = new CancellationTokenSource();
        var parent2 = new CancellationTokenSource();
        var linked = CancellationTokenSource.CreateLinkedTokenSource(parent1.Token, parent2.Token);
        parent2.Cancel();
        Check("linked", linked.IsCancellationRequested && !parent1.IsCancellationRequested);

        // A loop that checks its token.
        var stop = new CancellationTokenSource(30);
        int steps = await Work(stop.Token);
        Check($"worked {steps} steps", steps >= 1);

        // Canceled tasks: by hand, through WhenAll, and before Task.Run starts.
        var manual = new TaskCompletionSource<int>();
        manual.SetCanceled();
        Check("TrySetResult after cancel", !manual.TrySetResult(1) && manual.Task.IsCanceled);
        Task allOf = Task.WhenAll(Task.Delay(5), manual.Task);
        await allOf.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("WhenAll canceled", allOf.IsCanceled);
        bool ran = false;
        Task notRun = Task.Run(() => { ran = true; }, new CancellationToken(true));
        await notRun.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("Task.Run canceled first", notRun.IsCanceled && !ran);

        // WaitAsync gives up gaveUp; the task it waited for goes on.
        var never = new TaskCompletionSource<int>();
        tokens = new CancellationTokenSource(10);
        Task<int> gaveUp = never.Task.WaitAsync(tokens.Token);
        await ((Task)gaveUp).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("WaitAsync canceled", gaveUp.IsCanceled && !never.Task.IsCompleted);
        never.SetResult(5);
        Check("WaitAsync with time to spare", await Twice("q", 3, 1).WaitAsync(new CancellationTokenSource().Token) == 6);
        Check("ForceYielding a done task", await Task.FromResult(3).ConfigureAwait(ConfigureAwaitOptions.ForceYielding) == 3);
        bool checks = Arena.DebugChecks;
        Arena.DebugChecks = true;
        Check("object allocator follows a suspended method", ScopedSteps());
        Check("an outer await survives an inner WhenAll scope", NestedObserverScopes());
        Check("WhenAll completes in registration order", CompleteInOrder(small ? 64 : 2000));
        Check("a wait in an object scope leaves nothing on the heap", WaitInScopeLeavesNothing());
        Check("two waits at once, each in its own arena", await WaitInTwoScopes());
        Check("WhenAny and WaitAsync leave the tasks they gave up on", ObserversLeaveWithTheirScope());
        Check("an observer removed by an earlier one isn't called", CallbackEndsAnotherObserversScope());
        Check("WhenAny is done with its memory before its callbacks", WhenAnyCallbackEndsItsScope());
        Arena.DebugChecks = checks;
        Check("TryReset stops a CancelAfter that fired", ResetBeforeTheCancelRuns());
        Check("a CancelAfter that fired leaves a disposed source", SourceFreedBeforeTheCancelRuns());

        // CancelAfter's callbacks run on a fiber of their own: one that
        // blocks (until TakeAfter, which waits on a delay first, receives)
        // doesn't hold up the other delays.
        var handOff = Channel.CreateBounded<int>(0);
        var timeout = new CancellationTokenSource(10);
        timeout.Token.Register(() => handOff.Writer.Write(1));
        Check("a cancel callback that blocks", await TakeAfter(handOff) == 1);
        var options = new ParallelOptions();
        bool ranLoop = false;
        Check("invalid degree", Catch.Run(() => { options.MaxDegreeOfParallelism = 0; }) is ArgumentOutOfRangeException);
        options.CancellationToken = new CancellationToken(true);
        Check("canceled before start", Catch.Run(() => { Parallel.For(0, 10, options, i => ranLoop = true); })
            is OperationCanceledException && !ranLoop);
        var stopLoop = new CancellationTokenSource();
        options.MaxDegreeOfParallelism = 1;
        options.CancellationToken = stopLoop.Token;
        int loopCalls = 0;
        Exception? stopped = Catch.Run(() =>
        {
            Parallel.For(0, 1000, options, i =>
            {
                if (++loopCalls == 2)
                    stopLoop.Cancel();
            });
        });
        Check("cancel a running loop", stopped is OperationCanceledException && loopCalls == 2);
        End("Cancellation");

        // Fibers' own waits take a token too.
        tokens = new CancellationTokenSource(10);
        Task<bool> slept = Task.Run(() => Fiber.Sleep(5_000, tokens.Token));
        start = Clock.Monotonic;
        Check("Sleep canceled", !await slept && Milliseconds(start) < 1000);
        Check("Sleep not canceled", await Task.Run(() => Fiber.Sleep(1, new CancellationTokenSource().Token)));
        var ints = Channel.CreateBounded<int>(0);
        tokens = new CancellationTokenSource(10);
        Task<bool> gotOne = Task.Run(() => ints.Reader.Read(out _, tokens.Token));
        Check("Receive canceled", !await gotOne);
        Task<int> receiver = Task.Run(() => ints.Reader.Read(out int v, new CancellationTokenSource().Token) ? v : -1);
        Fiber.Spawn(ints, static ch => ch.Writer.Write(7));
        Check("the channel still works", await receiver == 7);
        End("Fibers and tokens");

        // ValueTask: a method that doesn't wait allocates nothing.
        // GetTotalAllocatedBytes counts every thread. On .NET, once anything
        // has used ArrayPool<T>.Shared, every full collection makes the
        // finalizer thread trim the pool, which allocates 336 bytes; under
        // dotnet/test.sh --gc-stress (a full collection every 2 ms) one can
        // land inside the loop. So a few tries: a loop that allocates never
        // reads 0, and one disturbed from outside reads 0 on the next try.
        long allocated, valueTaskBytes = 0;
        int quick = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            allocated = GC.GetTotalAllocatedBytes();
            quick = 0;
            for (int i = 0; i < 100; i++)
                quick += await Quick(i);
            valueTaskBytes = GC.GetTotalAllocatedBytes() - allocated;
            if (valueTaskBytes == 0)
                break;
        }
        Check($"ValueTask without waiting: {valueTaskBytes} bytes", valueTaskBytes == 0 && quick == 5050);
        Check("ValueTask<T> waiting", await Slow(41) == 42);
        ValueTask paused = Pause();
        await paused;
        Check("ValueTask waiting", paused.IsCompletedSuccessfully);
        Check("AsTask", await Slow(1).AsTask() == 2 && Quick(1).AsTask().Result == 2);
        Check("FromResult", await ValueTask.FromResult(3) == 3 && ValueTask.CompletedTask.IsCompleted);
        End("ValueTask");

        // docs:periodic-async
        // Ticks every 10 ms without a fiber of its own; Dispose ends the loop.
        using (var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10)))
        {
            int ticks = 0;
            while (await timer.WaitForNextTickAsync())
                if (++ticks == 3)
                    timer.Dispose();
            Console.WriteLine($"ticks: {ticks}");
        }
        // docs:end
        start = Clock.Monotonic;
        int ticked = 0;
        using (var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10)))
        {
            while (await timer.WaitForNextTickAsync())
                if (++ticked == 3)
                    timer.Dispose();
        }
        long tickMs = Milliseconds(start);
        Check($"3 ticks in {tickMs} ms", ticked == 3 && tickMs >= 29 && tickMs < 500);
        var slowTimer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        _ = Task.Run(async () =>
        {
            await Task.Delay(10);
            slowTimer.Dispose();
        });
        start = Clock.Monotonic;
        Check("Dispose ends a wait with false", !await slowTimer.WaitForNextTickAsync() && Milliseconds(start) < 1000);
        var canceledTimer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        Task<bool> tick = canceledTimer.WaitForNextTickAsync(new CancellationTokenSource(10).Token).AsTask();
        await ((Task)tick).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("a canceled wait", tick.IsCanceled);
        canceledTimer.Period = TimeSpan.FromMilliseconds(5);
        Check("waits again after a cancel", await canceledTimer.WaitForNextTickAsync());
        canceledTimer.Dispose();
        End("PeriodicTimer");

        // Channels, async on both sides, and mixed with fibers.
        var numbers = Channel.CreateBounded<int>(2);
        Task<int> consumed = Consume(numbers);
        await Produce(numbers);
        Check("Writer.WriteAsync and await foreach", await consumed == 55);
        var rendezvous = Channel.CreateBounded<int>(0);
        Task<int> pendingReceive = rendezvous.Reader.ReadAsync().AsTask();
        Check("Reader.ReadAsync waits", !pendingReceive.IsCompleted);
        await rendezvous.Writer.WriteAsync(7);
        Check("Reader.ReadAsync gets it", await pendingReceive == 7);
        ValueTask sending = rendezvous.Writer.WriteAsync(8);
        Check("Writer.WriteAsync waits for a receiver", !sending.IsCompleted);
        Check("a fiber's Receive takes it", rendezvous.Reader.TryRead(out int eight) && eight == 8);
        await sending;
        var fromFiber = Channel.CreateBounded<int>(0);
        Fiber.Spawn(fromFiber, static ch =>
        {
            for (int i = 1; i <= 5; i++)
                ch.Writer.Write(i);
            ch.Writer.Complete();
        });
        int total2 = 0;
        while (await fromFiber.Reader.WaitToReadAsync())
            while (fromFiber.Reader.TryRead(out int value))
                total2 += value;
        Check("a fiber sends, Reader.WaitToReadAsync reads", total2 == 15);
        var quiet = Channel.CreateBounded<int>(0);
        Task<int> gaveUp2 = quiet.Reader.ReadAsync(new CancellationTokenSource(10).Token).AsTask();
        await ((Task)gaveUp2).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("Reader.ReadAsync canceled", gaveUp2.IsCanceled);
        Fiber.Spawn(quiet, static ch => ch.Writer.Write(9));
        Check("the channel still works", await quiet.Reader.ReadAsync() == 9);

        // A canceled wait that throws when read frees its reused task: the
        // next wait gets it (so the old ValueTask sees it running again),
        // rather than a new one each time.
        var cancelReceive = new CancellationTokenSource();
        ValueTask<int> canceledReceive = quiet.Reader.ReadAsync(cancelReceive.Token);
        cancelReceive.Cancel();
        Exception? readCanceled = Catch.Run(() => canceledReceive.Result, out int _);
        ValueTask<int> nextReceive = quiet.Reader.ReadAsync();
        Check("a canceled receive's task is reused", readCanceled is TaskCanceledException && !canceledReceive.IsCompleted);
        Fiber.Spawn(quiet, static ch => ch.Writer.Write(10));
        Check("and the next receive works", await nextReceive == 10);
        var fullChannel = Channel.CreateBounded<int>(1);
        fullChannel.Writer.Write(1);
        var cancelSend = new CancellationTokenSource();
        ValueTask canceledSend = fullChannel.Writer.WriteAsync(2, cancelSend.Token);
        cancelSend.Cancel();
        Exception? sendCanceled = await Catch.RunAsync(async () => await canceledSend);
        ValueTask nextSend = fullChannel.Writer.WriteAsync(3);
        Check("a canceled send's task is reused", sendCanceled is TaskCanceledException && !canceledSend.IsCompleted);
        Check("and the next send works", fullChannel.Reader.Read(out int sent1) && sent1 == 1);
        await nextSend;
        Check("in order", fullChannel.Reader.Read(out int sent3) && sent3 == 3);
        // Manual continuations run inline. The accepted item must be in
        // the ring before the writer can observe success.
        var reentrant = Channel.CreateBounded<int>(1);
        reentrant.Writer.TryWrite(1);
        ValueTask queued = reentrant.Writer.WriteAsync(2);
        int seenInCallback = 0;
        queued.GetAwaiter().OnCompleted(() => reentrant.Reader.TryRead(out seenInCallback));
        Check("publish before waking writer", reentrant.Reader.TryRead(out int previous)
            && previous == 1 && seenInCallback == 2 && reentrant.Reader.Count == 0);
        await queued;
        await RendezvousCallbacks();
        await ChannelChecks();
        ChannelScope();
        End("Channels, async");

        // Waits that loop forever allocate nothing per round: the timer and
        // the channel reuse their tasks (a round first, which makes them).
        int rounds2 = small ? 20 : 200;
        var cancel = new CancellationTokenSource();
        using (var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1)))
        {
            await timer.WaitForNextTickAsync(cancel.Token);
            allocated = GC.GetTotalAllocatedBytes();
            for (int i = 0; i < rounds2 / 10; i++)
                await timer.WaitForNextTickAsync(cancel.Token);
            long timerBytes = GC.GetTotalAllocatedBytes() - allocated;
            Check($"timer loop: {timerBytes} bytes", timerBytes == 0);
        }
        var pipe = Channel.CreateBounded<int>(0);
        Fiber.Spawn((pipe, rounds2 + 1), static s =>
        {
            for (int i = 0; i <= s.Item2; i++)
            {
                Fiber.Yield();
                s.pipe.Writer.Write(i);
            }
            s.pipe.Writer.Complete();
        });
        await pipe.Reader.ReadAsync(cancel.Token);
        allocated = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < rounds2 / 2; i++)
            await pipe.Reader.ReadAsync(cancel.Token);
        long receiveBytes = GC.GetTotalAllocatedBytes() - allocated;
        Check($"Reader.ReadAsync loop: {receiveBytes} bytes", receiveBytes == 0);
        IAsyncEnumerator<int> each = pipe.Reader.ReadAllAsync(cancel.Token).GetAsyncEnumerator();
        await each.MoveNextAsync();
        allocated = GC.GetTotalAllocatedBytes();
        int left = 0;
        while (await each.MoveNextAsync())
            left++;
        long eachBytes = GC.GetTotalAllocatedBytes() - allocated;
        Check($"await foreach loop: {eachBytes} bytes, {left} values", eachBytes == 0 && left == rounds2 / 2);
        var sink = Channel.CreateBounded<int>(0);
        Fiber.Spawn((sink, rounds2), static s =>
        {
            for (int i = 0; i < s.Item2; i++)
            {
                Fiber.Yield();
                s.sink.Reader.Read(out _);
            }
        });
        await sink.Writer.WriteAsync(0, cancel.Token);
        allocated = GC.GetTotalAllocatedBytes();
        for (int i = 1; i < rounds2; i++)
            await sink.Writer.WriteAsync(i, cancel.Token);
        long sendBytes = GC.GetTotalAllocatedBytes() - allocated;
        Check($"Writer.WriteAsync loop: {sendBytes} bytes", sendBytes == 0);

        // A reused task's ValueTask is awaited once; AsTask and Preserve keep it.
        using (var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1)))
        {
            Task<bool> kept = timer.WaitForNextTickAsync().AsTask();
            Check("AsTask while waiting", await kept);
            ValueTask<bool> preserved = timer.WaitForNextTickAsync().Preserve();
            Check("Preserve: awaited twice", await preserved && await preserved);
            Check("AsTask of a reused task is a copy", await kept && await timer.WaitForNextTickAsync());
        }
        End("No allocation per wait");

        // A throw in an async method faults its task; awaiting throws it again.
        Task late = FailLate("late");
        Check("a throw after an await doesn't happen at the call", !late.IsCompleted);
        // docs:run-async
        Exception? error = await Catch.RunAsync(() => FailLate("late"));
        // error is the IOException the method threw after its await
        // docs:end
        Check("Catch.RunAsync gets a throw from after an await", error is IOException && error.Message == "late");
        await late.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("the task is faulted, with the exception",
            late.IsFaulted && late.Status == TaskStatus.Faulted && late.Exception is IOException && !late.IsCompletedSuccessfully);

        Task<int> now = FailNow();
        Check("a throw before any await faults the task too, not the caller", now.IsFaulted);

        // Through two awaits: the outer method's task gets the same exception.
        Task<int> outer = Outer(5);
        error = await Catch.RunAsync(() => outer);
        Check("a fault climbs the awaits", error is InvalidOperationException && error.Message == "no result for 5"
            && outer.IsFaulted && outer.Exception == error);
        Check("and a method that doesn't fail is untouched", await Outer(0) == 1);

        // Wait() and .Result throw it: Catch.Run around them, in code that isn't async.
        error = Catch.Run(() => FailLate("waited").Wait());
        Check("Wait() throws what the task threw", error is IOException && error.Message == "waited");
        error = Catch.Run(() => Outer(7).Result, out int noResult);
        Check(".Result throws it too", error is InvalidOperationException && noResult == 0);

        // WhenAll faults with the first exception.
        Task whenAllFaulted = Task.WhenAll(FailLate("first"), Task.Delay(1));
        await whenAllFaulted.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("WhenAll faults with the first exception", whenAllFaulted.IsFaulted && whenAllFaulted.Exception!.Message == "first");

        // Task.Run, a TaskCompletionSource, a ValueTask.
        Task runFaulted = Task.Run(() => throw new ArgumentException("in Task.Run"));
        await runFaulted.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("Task.Run faults its task", runFaulted.IsFaulted && runFaulted.Exception is ArgumentException);
        var handSet = new TaskCompletionSource<int>();
        handSet.SetException(new FormatException("set by hand"));
        Check("TaskCompletionSource.SetException", handSet.Task.IsFaulted && !handSet.TrySetException(new FormatException()));
        error = await Catch.RunAsync(async () => await SlowFail());
        Check("an async ValueTask method faults too", error is FormatException && error.Message == "from a ValueTask");

        CheckCanceledFactories();

        // An OperationCanceledException cancels the task, not faults it.
        Task canceledLate = CancelLate(new CancellationToken(true));
        await canceledLate.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("OperationCanceledException in an async method cancels it", canceledLate.IsCanceled && !canceledLate.IsFaulted);
        error = await Catch.RunAsync(() => CancelLate(new CancellationToken(true)));
        Check("and RunAsync gives that exception back", error is OperationCanceledException && error.Message == "The operation was canceled.");

        // A file opened in the step that threw is closed by that step's Catch.Run.
        var holder = new Holder();
        error = await Catch.RunAsync(() => OpenAndFail(holder));
        Check("a file opened in the step that threw is closed", error is IOException && holder.File != null && !holder.File.CanWrite);
        File.Delete("TASKSX.TMP");

        await HandlesAcrossWaits();
        await DeferredAcrossWaits();

        // An async write that fails (Linux's /dev/full: the disk is full)
        // leaves its stream usable: it can be disposed after the throw.
        if (File.Exists("/dev/full"))
        {
            var full = new FileStream("/dev/full", FileMode.Open, FileAccess.Write, FileShare.Read, 0);
            error = await Catch.RunAsync(async () => await full.WriteAsync(new byte[100]));
            Exception? disposing = Catch.Run(() => full.Dispose());
            Check("a failed async write throws, and the stream can still be disposed",
                error is IOException && disposing == null && !full.CanWrite);
        }
        End("Exceptions");
        // SemaphoreSlim (lib/SemaphoreSlim.cs).
        {
            // The gate keeps updates across an await; without it they're lost.
            s_total = 0;
            var adds = new Task[10];
            for (int i = 0; i < adds.Length; i++)
                adds[i] = AddOne();
            await Task.WhenAll(adds);
            Check($"guarded total {s_total}", s_total == 10);
            s_total = 0;
            for (int i = 0; i < adds.Length; i++)
                adds[i] = AddOneUnguarded();
            await Task.WhenAll(adds);
            Check($"unguarded total {s_total}: updates lost", s_total < 10);
            Check("gate free again", s_gate.CurrentCount == 1);

            // Counts, and the order waiters get in.
            var two = new SemaphoreSlim(2, 3);
            Task<bool> entered1 = two.WaitAsync(-1), entered2 = two.WaitAsync(-1);
            Check("free ones enter at once", entered1.IsCompleted && entered2.IsCompleted && entered1.Result && two.CurrentCount == 0);
            Task third = two.WaitAsync(), fourth = two.WaitAsync();
            Check("then they wait", !third.IsCompleted && !fourth.IsCompleted);
            Check("Release returns the count before", two.Release() == 0);
            await third;
            Check("oldest first", !fourth.IsCompleted && two.CurrentCount == 0);
            Check("Release(2)", two.Release(2) == 0 && two.CurrentCount == 1);
            await fourth;
            Check("WaitAsync(0) when free", await two.WaitAsync(0) && two.CurrentCount == 0);
            Check("WaitAsync(0) when taken", !await two.WaitAsync(0));

            // At most two inside at once, in the order they came.
            var limit = new SemaphoreSlim(2);
            s_log = "";
            await Task.WhenAll(Enter(limit, "a", 30), Enter(limit, "b", 10), Enter(limit, "c", 10), Enter(limit, "d", 10));
            Check($"two at a time: {s_log}", s_log == "abcd" && limit.CurrentCount == 2);

            // A timeout gives false, and leaves the list: the next Release
            // goes to the count, not to it.
            var one = new SemaphoreSlim(0);
            start = Clock.Monotonic;
            Task<bool> timing = one.WaitAsync(20);
            Check("waits for the timeout", !timing.IsCompleted);
            Check("timed out", !await timing);
            Check($"after {Milliseconds(start)} ms, 19 or more", Milliseconds(start) >= 19);
            one.Release();
            Check("count went up", one.CurrentCount == 1);
            Check("Wait(TimeSpan)", one.Wait(TimeSpan.FromMilliseconds(5)) && one.CurrentCount == 0);

            // A canceled wait leaves the list too.
            using (var cts = new CancellationTokenSource())
            {
                Task<bool> canceled = one.WaitAsync(-1, cts.Token);
                Task<bool> after = one.WaitAsync(-1);
                cts.Cancel();
                Check("canceled", canceled.IsCanceled);
                one.Release();
                Check("the next one gets in", await after && one.CurrentCount == 0);
                Check("canceled already", one.WaitAsync(new CancellationToken(true)).IsCanceled);
            }

            // A timeout with a token: whichever comes first.
            using (var cts = new CancellationTokenSource())
            {
                Task<bool> timed = one.WaitAsync(10, cts.Token);
                Check("timeout before the token", !await timed);
                cts.Cancel();
                Check("still timed out, not canceled", !timed.IsCanceled);
            }

            // Fibers wait with Wait() and are let in by an async method.
            var forFibers = new SemaphoreSlim(0);
            s_log = "";
            Task fiberDone = Task.Run(() => { forFibers.Wait(); s_log += "f"; });
            await Task.Delay(5);
            Check("fiber waits", s_log == "" && !fiberDone.IsCompleted);
            forFibers.Release();
            await fiberDone;
            Check("fiber let in", s_log == "f");
            Task<bool> fiberTimeout = Task.Run(() => forFibers.Wait(10));
            Check("fiber timeout", !await fiberTimeout);
        }
        End("SemaphoreSlim");

        // Files: reads and writes run on another thread (lib/FileAsync.cs),
        // or, where there are no threads, at once.
        {
            const string name = "TASKS.TMP"; // 8.3, for DOS
            byte[] data = new byte[small ? 3000 : 300_000];
            for (int i = 0; i < data.Length; i++)
                data[i] = (byte)(i * 7 + i / 251);
            var others = new Ticker();
            Task ticking = others.RunAsync();
            // docs:files
            // The write and the read run on another thread; this async
            // method waits, and the others run meanwhile.
            await File.WriteAllBytesAsync(name, data);
            byte[] back = await File.ReadAllBytesAsync(name);
            // docs:end
            others.Stop = true;
            await ticking;
            Check("bytes there and back", Ticker.Same(back, data));
            if (Parallel.ProcessorCount > 1 && !small)
                Check("others ran meanwhile", others.Ticks > 0);

            await File.WriteAllTextAsync(name, "h\u00e9llo, ");
            await File.AppendAllTextAsync(name, "w\u00f6rld \u2713");
            Check("text", await File.ReadAllTextAsync(name) == "h\u00e9llo, w\u00f6rld \u2713");

            // A FileStream: small writes gather in its buffer, big ones go
            // straight to the file; reads come back in pieces.
            var stream = new FileStream(name, FileMode.Create);
            for (int at = 0; at < data.Length;)
            {
                int piece = Math.Min(at % 3 == 0 ? 100 : 5000, data.Length - at);
                await stream.WriteAsync(data.AsMemory(at, piece));
                at += piece;
            }
            await stream.FlushAsync();
            stream.Position = 0;
            byte[] read = new byte[data.Length];
            int readTotal = 0, got;
            while ((got = await stream.ReadAsync(read.AsMemory(readTotal, Math.Min(700, read.Length - readTotal)))) > 0)
                readTotal += got;
            Check("stream there and back", readTotal == data.Length && Ticker.Same(read, data));
            // A write after reads goes where the reads stopped.
            stream.Position = 10;
            byte[] ten = new byte[10];
            await stream.ReadExactlyAsync(ten);
            await stream.WriteAsync(new byte[] { 1, 2, 3 });
            await stream.DisposeAsync();
            back = await File.ReadAllBytesAsync(name);
            Check("write after read", back.Length == data.Length && back[20] == 1 && back[22] == 3 && back[23] == data[23] && back[19] == data[19]);
            File.Remove(name);
            if (!small)
                await FilesOnPipes();
        }
        End("Files");

        // Task.RunOnThread (lib/ThreadTasks.cs): on another system thread,
        // or, where there are none, at once.
        {
            var others = new Ticker();
            Task ticking = others.RunAsync();
            int turns = await SpinElsewhere();
            others.Stop = true;
            await ticking;
            Check("result back", turns > 0);
            if (Parallel.ProcessorCount > 1 && !small)
                Check($"others ran meanwhile: {others.Ticks} ticks", others.Ticks > 0);

            // Several at once: the pool grows; each makes objects there.
            int threadCalls = small ? 8 : 100;
            var made = new Task<string>[threadCalls];
            for (int i = 0; i < threadCalls; i++)
            {
                int k = i;
                made[i] = Task.RunOnThread(() => "x" + k * 3);
            }
            string[] strings = await Task.WhenAll(made);
            bool allThere = true;
            for (int i = 0; i < threadCalls; i++)
                allThere &= strings[i] == "x" + i * 3;
            Check($"{threadCalls} calls, results in order", allThere);

            // Side by side: four 40 ms spins on four threads.
            if (Parallel.ProcessorCount >= 4 && !small)
            {
                start = Clock.Monotonic;
                await Task.WhenAll(Task.RunOnThread(() => Spin(40)), Task.RunOnThread(() => Spin(40)),
                    Task.RunOnThread(() => Spin(40)), Task.RunOnThread(() => Spin(40)));
                Check($"four 40 ms spins in {Milliseconds(start)} ms, under 120", Milliseconds(start) < 120);
            }

            int bumped = 0;
            await Task.RunOnThread(() => { Interlocked.Increment(ref bumped); });
            Check("Action", bumped == 1);
            Check("canceled before it starts", Task.RunOnThread(() => 1, new CancellationToken(true)).IsCanceled);

            // Fiber.Run (inside await here) waits for calls still out.
            Task<int> stillOut = Task.RunOnThread(() => { Spin(20); return 5; });
            Check("waits for the call", await stillOut == 5);

            // A throw there faults the task, as Task.Run's does in .NET.
            Task<int> bad = Task.RunOnThread<int>(() => throw new InvalidOperationException("on the worker"));
            await ((Task)bad).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Check("a throw faults the task", bad.IsFaulted && bad.Exception is InvalidOperationException);
            Exception? thrownThere = await Catch.RunAsync(() => Task.RunOnThread(() => { throw new FormatException("action"); }));
            Check("and an Action's", thrownThere is FormatException && thrownThere.Message == "action");
            Check("the pool still works", await Task.RunOnThread(() => 6) == 6);

            // A worker's stack is 8 MB, as the main thread's: left to the
            // system, it was 512 KB on macOS. (Only where there are threads;
            // elsewhere the call runs here, on a smaller stack.)
            if (!small && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows()
                || OperatingSystem.IsAndroid()))
            {
                Caller.t_here = true;
                Check("a 2 MB stackalloc there", await Task.RunOnThread(BigStack) == 2);
                Caller.t_here = false;
            }
        }
        End("RunOnThread");
        // ThreadCompletionSource (lib/ThreadCompletion.cs): completed on
        // another thread, awaited here.
        {
            var others = new Ticker();
            Task ticking = others.RunAsync();
            // docs:thread-completion-await
            s_one = new ThreadCompletionSource<int>();
            StartThread(0); // calls CompleteElsewhere there
            int answer = await s_one.Task;
            // docs:end
            others.Stop = true;
            await ticking;
            Check("result from the other thread", answer == 42);
            if (Parallel.ProcessorCount > 1 && !small)
                Check($"others ran meanwhile: {others.Ticks} ticks", others.Ticks > 0);

            int count = small ? 10 : 200;
            s_many = new ThreadCompletionSource<int>[count];
            var manyTasks = new Task<int>[count];
            for (int i = 0; i < count; i++)
            {
                s_many[i] = new ThreadCompletionSource<int>();
                manyTasks[i] = s_many[i].Task;
            }
            s_canceled = new ThreadCompletionSource();
            StartThread(1);
            int[] results = await Task.WhenAll(manyTasks);
            bool inOrder = true;
            for (int i = 0; i < count; i++)
                inOrder &= results[i] == i * 2;
            Check($"{count} completed by one thread", inOrder);
            await s_canceled.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Check("canceled from the other thread", s_canceled.Task.IsCanceled);
            Check("only once", !s_many[0].TrySetResult(7) && !s_canceled.TrySetCanceled());

            // Two threads and this one try: exactly one wins.
            s_raced = new ThreadCompletionSource<int>();
            s_wins = s_tried = 0;
            StartThread(2);
            StartThread(2);
            if (s_raced.TrySetResult(1))
                Interlocked.Increment(ref s_wins);
            Check("raced value", await s_raced.Task == 1);
            while (Volatile.Read(ref s_tried) < 2)
                await Task.Delay(1); // the other two have tried
            Check($"one winner of three: {Volatile.Read(ref s_wins)}", Volatile.Read(ref s_wins) == 1);

            // Set on this thread: also delivered (by Fiber.Run here).
            var own = new ThreadCompletionSource<string>();
            own.SetResult("here");
            Check("set on its own thread", await own.Task == "here");
        }
        End("ThreadCompletionSource");

        // Cost: awaits that wait, and ones that don't.
        start = Clock.Monotonic;
        // Each call that doesn't wait allocates its Task<int>.
        int rounds = small ? 500 : 10_000;
        await Steps("", rounds);
        long perYield = (Clock.Monotonic - start) / rounds;
        start = Clock.Monotonic;
        int total = 0;
        for (int i = 0; i < rounds; i++)
            total += await NoWait(i);
        long perSyncCall = (Clock.Monotonic - start) / rounds;
        Out.Line($"  {perYield} ns per await Task.Yield, {perSyncCall} ns per call of an async method that doesn't wait");
        Check("total", total == rounds * (rounds + 1) / 2);
        End("Cost");

        return s_failures;
    }
}
