// Test: the cross-thread close races in lib/Sockets.cs and lib/Catch.cs, and
// Arena.PageProtection's setup (lib/ArenaGuard.cs) and object scopes' records
// (lib/Arena.cs), each
// forced to happen by a hook (lib/TestHooks.cs) instead of waited for.
// Only built with ZERO_TEST_HOOKS=1 (./build.sh sets it up; test.sh passes it
// on): without it the hooks aren't in lib/, and this prints that it did
// nothing. Exit code = number of failed checks.
// Build: ZERO_TEST_HOOKS=1 ./build.sh NetworkRaces

#if ZERO_TEST_HOOKS
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkRacesSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Out.Line($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Out.Line($"  failed: {name}");
        }
    }

    // Flags between threads.
    static int s_reached, s_go, s_armed, s_closed;
    static Socket? s_socket;
    static Socket? s_other;
    static TcpClient? s_peer;
    static int s_old, s_new, s_otherNumber;

    static bool Flag(ref int flag) => Volatile.Read(ref flag) != 0;
    static void Raise(ref int flag) => Volatile.Write(ref flag, 1);

    static bool WaitFor(ref int flag, int milliseconds)
    {
        for (int i = 0; i < milliseconds && !Flag(ref flag); i++)
            Fiber.Sleep(1);
        return Flag(ref flag);
    }

    // The workers of RunOnThread's pool stay, and each makes its wake pipe
    // once. A test about a thread's first wait needs a thread that has none:
    // hold every worker there is, so the next call starts a new one.
    static int s_workers;
    static int s_release;

    static Task[] HoldWorkers()
    {
        Volatile.Write(ref s_release, 0);
        var holds = new Task[s_workers];
        for (int i = 0; i < holds.Length; i++)
            holds[i] = Task.RunOnThread(() => WaitFor(ref s_release, 20000));
        Fiber.Sleep(50); // they're all busy now
        s_workers++;
        return holds;
    }

    static void ReleaseWorkers(Task[] holds)
    {
        Raise(ref s_release);
        foreach (Task hold in holds)
            hold.Wait();
    }

    static TcpClient Connected(TcpListener listener, out TcpClient other)
    {
        var client = new TcpClient();
        client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        other = listener.AcceptTcpClient();
        return client;
    }

    // ---- 0. Arena.PageProtection: set up once, whichever threads turn it on ----

    static int s_setUps, s_otherWaiting, s_otherWaitedInSetUp;
    static Task? s_otherThread;

    // In the setup, on the thread running it: a second thread turns guard
    // pages on now. It must wait for this setup, not run one of its own: two
    // at once each made a list of freed ranges, and the slower one put its
    // empty list in place of the one the other threads had filled and grown
    // (#482: Threads' arena per part, under ZERO_GUARD_OVERRUNS). The setup
    // goes on only once the other thread says it's waiting (or after 5
    // seconds, which fails the check).
    static void InGuardSetUp()
    {
        if (Interlocked.Increment(ref s_setUps) != 1)
            return;
        s_otherThread = Task.RunOnThread(static () => Arena.PageProtection = PageProtection.UseAfterFree);
        if (WaitFor(ref s_otherWaiting, 5000))
            Raise(ref s_otherWaitedInSetUp);
    }

    static void WaitingForSetUp() => Raise(ref s_otherWaiting);

    static void GuardPagesSetUpOnce()
    {
        unsafe
        {
            // SAFETY: static methods
            ArenaTestHooks.InGuardSetUp = &InGuardSetUp;
            ArenaTestHooks.WaitingForSetUp = &WaitingForSetUp;
        }
        Arena.PageProtection = PageProtection.UseAfterFree;
        s_otherThread!.Wait();
        unsafe
        {
            ArenaTestHooks.InGuardSetUp = null;
            ArenaTestHooks.WaitingForSetUp = null;
        }
        Check("the setup ran once", Volatile.Read(ref s_setUps) == 1);
        Check("the other thread waited for it", Flag(ref s_otherWaitedInSetUp));
        Check("guard pages are on", Arena.PageProtection != PageProtection.None);
        Arena.PageProtection = PageProtection.None;
        Section("Guard pages set up once, two threads turning them on");
    }

    // ---- 0b. Object scopes opened by several threads at once ----

    static int s_takeArmed, s_listTaken, s_listBusy, s_scopeOpened;

    // On the first thread to open a scope once armed.
    static void ScopeListTaken()
    {
        if (Interlocked.Exchange(ref s_takeArmed, 0) == 0)
            return;
        Raise(ref s_listTaken);
        WaitFor(ref s_listBusy, 2000);
    }

    static void ScopeListBusy()
    {
        if (Interlocked.Exchange(ref s_listBusy, 1) == 0)
            WaitFor(ref s_scopeOpened, 2000);
    }

    static void OpenAndClose(int times)
    {
        var arena = Arena.Create();
        unsafe
        {
            // SAFETY: nothing is allocated in the scopes
            for (int i = 0; i < times; i++)
                using (arena.OpenObjectScope()) { }
            arena.Destroy();
        }
    }

    // A thread that found the list of records empty, because another had it
    // at that moment, made a record. They are never freed: the list grew for
    // as long as the program ran, and each scope took longer to open.
    static void ScopeRecordsReused()
    {
        var arena = Arena.Create();
        var other = Task.RunOnThread(static () =>
        {
            if (WaitFor(ref s_listTaken, 5000))
                OpenAndClose(1);
        });
        unsafe
        {
            // SAFETY: nothing is allocated in the scopes; static methods
            using (arena.OpenObjectScope())
            using (arena.OpenObjectScope())
            using (arena.OpenObjectScope()) { } // three records for the list
            int made = Volatile.Read(ref ArenaTestHooks.ScopeRecordsMade);
            ArenaTestHooks.ScopeListTaken = &ScopeListTaken;
            ArenaTestHooks.ScopeListBusy = &ScopeListBusy;
            Raise(ref s_takeArmed);
            using (arena.OpenObjectScope())
            {
                Raise(ref s_scopeOpened);
                other.Wait();
            }
            ArenaTestHooks.ScopeListTaken = null;
            ArenaTestHooks.ScopeListBusy = null;
            Check("the other thread found the list taken", Flag(ref s_listBusy));
            Check("and reused a record", Volatile.Read(ref ArenaTestHooks.ScopeRecordsMade) == made);

            // Not forced: threads that give up waiting may make a few.
            Parallel.For(0, 8, static _ => OpenAndClose(20000));
            Check("160,000 scopes on 8 threads share their records",
                Volatile.Read(ref ArenaTestHooks.ScopeRecordsMade) - made < 200);
            arena.Destroy();
        }
        Section("Object scopes on several threads reuse their records");
    }

    // ---- 1. Wakes.Woken: a byte written between its read and its clear ----

    static void WriteBetween() => SocketTestHooks.WakeAll(); // a Close on another thread, at that moment

    // Woken read the pipe, then cleared Pending. Cleared first, a byte that
    // All wrote in between was read with Pending left at 1, and every later
    // All saw Pending and wrote nothing: the thread was never woken again.
    static void WokenLosesNoWake()
    {
        SocketTestHooks.WakeFd();
        SocketTestHooks.WakeAll();          // a byte in the pipe, Pending 1
        unsafe { SocketTestHooks.BetweenReadAndClear = &WriteBetween; } // SAFETY: a static method
        SocketTestHooks.WakeWoken();
        SocketTestHooks.BetweenReadAndClear = null;
        SocketTestHooks.WakeAll();          // the next Close
        Check("a Close after a woken wait still writes to the pipe", SocketTestHooks.WakeReadable());
        if (SocketTestHooks.WakeReadable())
            SocketTestHooks.WakeWoken(); // (a read of an empty pipe would wait)
        Section("Wake pipe: byte between read and clear");
    }

    // ---- 2. a thread's first wait: Close before its pipe exists ----

    static void CloseBeforePipe()
    {
        if (Interlocked.Exchange(ref s_armed, 0) != 1)
            return;
        Raise(ref s_reached);               // this thread has no wake pipe yet
        WaitFor(ref s_go, 10000);           // the other thread closes the socket now
    }

    static void ReadBeforeWriteError()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Check("write reset after read timeout",
            SocketTestHooks.KeepWriteError(new NetworkStream(socket), SocketError.TimedOut));
        Check("write reset after read cancellation",
            SocketTestHooks.KeepWriteError(new NetworkStream(socket), SocketError.OperationAborted));
    }

    // Use the real blocking and fiber waits without relying on a remote
    // host to ignore packets or a local listen backlog to fill.
    static void PendingConnect()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var address = new IPEndPoint(IPAddress.Loopback, 0);
        socket.Bind(address);
        socket.Listen();
        SocketTestHooks.HoldConnect = true;
        long start = Environment.TickCount64;
        bool connected = socket.TryConnect(address, 50, out SocketError error);
        long elapsed = Environment.TickCount64 - start;
        SocketTestHooks.HoldConnect = false;
        Check("pending connect times out", !connected && !socket.Connected && error == SocketError.TimedOut);
        Check("waited for the connect deadline", elapsed >= 45 && elapsed < 5000);
    }

    static void PermanentPollError()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var near = Connected(listener, out TcpClient far);
        listener.Stop();
        using (far)
        {
            // Both wait forever for input. A failed poll must complete each
            // once, without treating stale bits as permission to retry I/O.
            var stream = far.GetStream();
            var pending = stream.ReadAsync(new byte[1]);
            SocketTestHooks.FailPoll(true);
            Fiber.Spawn(near.Client!, static socket =>
            {
                int n = socket.Receive(new byte[1], SocketFlags.None, out SocketError error);
                Check("sync poll failure", n == 0 && error == SocketError.InvalidArgument);
            });
            Fiber.Run();
            SocketTestHooks.FailPoll(false);
            Check("async poll failure", pending.IsCompleted && pending.Result == 0 &&
                stream.Error == SocketError.InvalidArgument);
        }
    }

    static void ClosedBeforeFirstWait()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient near = Connected(listener, out TcpClient far);
        near.Client!.ReceiveTimeout = 3000;  // not forever, where the wait isn't woken
        var waiter = new CrossThread { Socket = near.Client };
        Volatile.Write(ref s_reached, 0);
        Volatile.Write(ref s_go, 0);
        Volatile.Write(ref s_armed, 1);
        unsafe { SocketTestHooks.BeforeWakePipe = &CloseBeforePipe; } // SAFETY: a static method
        Task[] holds = HoldWorkers();
        Task waiting = Task.RunOnThread(() =>
        {
            Span<byte> one = stackalloc byte[1];
            waiter.Received = waiter.Socket!.Receive(one, SocketFlags.None, out waiter.Error);
        });
        Check("the waiter reached its first wait", WaitFor(ref s_reached, 5000));
        long start = Clock.Monotonic;
        near.Client!.Close();                // wakes the pipes there are: none is this thread's
        Raise(ref s_go);
        waiting.Wait();
        ReleaseWorkers(holds);
        SocketTestHooks.BeforeWakePipe = null;
        Check($"the wait ends as closed, not timed out ({waiter.Error})", waiter.Error == SocketError.OperationAborted);
        Check("it ended at once", (Clock.Monotonic - start) / 1_000_000 < 2000);
        far.Dispose();
        listener.Stop();
        Section("First wait of a thread, closed before its pipe");
    }

    // ---- 3. the same in a fiber: PollIO ----

    static void ClosedBeforeFirstPoll()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient near = Connected(listener, out TcpClient far);
        near.Client!.ReceiveTimeout = 3000;
        var waiter = new CrossThread { Socket = near.Client };
        Volatile.Write(ref s_reached, 0);
        Volatile.Write(ref s_go, 0);
        Volatile.Write(ref s_armed, 1);
        unsafe { SocketTestHooks.BeforeWakePipe = &CloseBeforePipe; } // SAFETY: a static method
        Task[] holds = HoldWorkers();
        Task waiting = Task.RunOnThread(() =>
        {
            Fiber.Spawn(waiter, static c =>
            {
                Span<byte> one = stackalloc byte[1];
                c.Received = c.Socket!.Receive(one, SocketFlags.None, out c.Error);
            });
            Fiber.Run();
        });
        Check("a fiber's thread reached its first poll", WaitFor(ref s_reached, 5000));
        long start = Clock.Monotonic;
        near.Client!.Close();
        Raise(ref s_go);
        waiting.Wait();
        ReleaseWorkers(holds);
        SocketTestHooks.BeforeWakePipe = null;
        Check($"the fiber's wait ends as closed, not timed out ({waiter.Error})", waiter.Error == SocketError.OperationAborted);
        Check("it ended at once", (Clock.Monotonic - start) / 1_000_000 < 2000);
        far.Dispose();
        listener.Stop();
        Section("First poll of a fiber's thread, closed before its pipe");
    }

    // ---- 4. Catch.CloseAll: a call finishes between taking and deciding ----

    static void SendAndLetItFinish()
    {
        if (Interlocked.Exchange(ref s_armed, 0) != 1)
            return;
        s_peer!.Client!.Send("y"u8, SocketFlags.None, out _);
        Fiber.Sleep(300);                   // the receiver returns and leaves
    }

    static bool SeesClose(TcpClient far)
    {
        far.Client!.ReceiveTimeout = 3000;
        Span<byte> rest = stackalloc byte[16];
        int n;
        SocketError error;
        while ((n = far.Client!.Receive(rest, SocketFlags.None, out error)) > 0) { }
        return n == 0 && error == SocketError.Success; // the end of the stream, not a timeout
    }

    // CloseAll takes a record (Uses++) in one locked step and decides who
    // closes it in another. A call on another thread that finished between
    // took the record for its owner's closed one and skipped Busy--: CloseAll
    // then saw Busy 1, left the closing to a call that never came, and the
    // socket stayed open.
    static void TakenWhileACallFinishes()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        s_peer = new TcpClient();
        s_peer.Connect(IPAddress.Loopback, port);
        var caught = new CrossThread();
        Task? receiving = null;
        Volatile.Write(ref s_armed, 1);
        Exception? error = Catch.Run(() =>
        {
            TcpClient inside = listener.AcceptTcpClient();
            caught.Socket = inside.Client;
            receiving = Task.RunOnThread(() =>
            {
                Span<byte> one = stackalloc byte[1];
                caught.Received = caught.Socket!.Receive(one, SocketFlags.None, out caught.Error);
            });
            for (int i = 0; i < 5000 && SocketTestHooks.Busy(caught.Socket!) == 0; i++)
                Fiber.Sleep(1);
            unsafe { SocketTestHooks.AfterTake = &SendAndLetItFinish; } // SAFETY: a static method
            throw new IOException("closes inside");
        });
        SocketTestHooks.AfterTake = null;
        receiving!.Wait();
        Check("the Catch.Run caught the throw", error is IOException);
        Check($"the call finished with the byte ({caught.Error}, {caught.Received})", caught.Error == SocketError.Success && caught.Received == 1);
        Check("the socket really closed", SeesClose(s_peer));
        s_peer.Dispose();
        listener.Stop();
        Section("Catch.Run takes a socket as a call finishes");
    }

    // ---- 5. Socket.Renew: a Catch.Run takes the old socket meanwhile ----

    // Renew made a new socket, then put it in place of the old one and closed
    // the old number, without asking whether a Catch.Run on another thread
    // had taken the old one meanwhile. It had: the number was closed already,
    // and by then another socket had it. Renew closed that one, and kept the
    // new socket, which nothing would ever close. Now the old number stays
    // open until Renew is done with it, and both are closed.
    static void RenewWhileTaken()
    {
        Volatile.Write(ref s_reached, 0);
        Volatile.Write(ref s_go, 0);
        Volatile.Write(ref s_armed, 1);
        Volatile.Write(ref s_closed, 0);
        s_socket = null;
        Task closing = Task.RunOnThread(() =>
        {
            Catch.Run(() =>
            {
                s_socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                Raise(ref s_go); // (made)
                WaitFor(ref s_reached, 10000);
                throw new IOException("closes the socket");
            });
            Raise(ref s_closed);
        });
        Check("the socket was made", WaitFor(ref s_go, 5000));
        s_old = (int)s_socket!.Handle;
        Volatile.Write(ref s_go, 0);
        unsafe { SocketTestHooks.AfterRenewCreate = &TakeAndMakeAnother; } // SAFETY: a static method
        Exception? failed = Catch.Run(() =>
        {
            SocketError error = SocketTestHooks.Renew(s_socket);
            SocketTestHooks.AfterRenewCreate = null;
            closing.Wait();
            Check($"Renew went on ({error})", error == SocketError.Success);
            Check($"the old number was still open ({s_old}, {s_otherNumber})", s_otherNumber != s_old);
            Exception? bind = Catch.Run(() => s_other!.Bind(new IPEndPoint(IPAddress.Loopback, 0)));
            Check($"the other socket is still open ({bind?.Message})", bind == null);
            s_socket.Dispose(); // closed by the Catch.Run: nothing more to close
            using var first = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            using var second = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Check($"the old number was closed after it ({s_old}, next {first.Handle})", (int)first.Handle == s_old);
            Check($"Renew's new socket was closed ({s_new}, next {second.Handle})", (int)second.Handle == s_new);
            s_other!.Dispose();
        });
        Check($"no call failed ({failed?.Message})", failed == null);
        Section("Renew while a Catch.Run takes the socket");
    }

    static void TakeAndMakeAnother(int fd)
    {
        if (Interlocked.Exchange(ref s_armed, 0) != 1)
            return;
        s_new = fd;
        Raise(ref s_reached);               // the Catch.Run on the other thread throws
        WaitFor(ref s_closed, 10000);       // and has given up the old socket
        s_other = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        s_otherNumber = (int)s_other.Handle;
    }

    // ---- 6. Renew against a Close on another thread ----

    static int s_atClose, s_renewDone;
    static Task? s_closing;

    static void PauseInClose()
    {
        if (Interlocked.Exchange(ref s_armed, 0) != 1)
            return;
        Raise(ref s_atClose);               // the socket reads as closed here
        WaitFor(ref s_renewDone, 10000);
    }

    static void CloseOnAnotherThread(int fd)
    {
        s_new = fd;
        s_closing = Task.RunOnThread(() => s_socket!.Close());
        WaitFor(ref s_atClose, 10000);      // it has taken the number, not yet the record
    }

    // Close takes the number (the socket reads as closed), then the
    // Catch.Run's record. Renew in between put its new socket in place of
    // the number Close had taken: the socket was open again, and nothing
    // closed it (Close closed the old number, Renew closed it too).
    static void RenewWhileClosing()
    {
        Volatile.Write(ref s_atClose, 0);
        Volatile.Write(ref s_renewDone, 0);
        s_socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        s_old = (int)s_socket.Handle;
        unsafe
        {
            SocketTestHooks.AfterRenewCreate = &CloseOnAnotherThread; // SAFETY: a static method
            SocketTestHooks.BetweenCloseSteps = &PauseInClose; // SAFETY: a static method
        }
        Volatile.Write(ref s_armed, 1);
        SocketTestHooks.Renew(s_socket);
        Raise(ref s_renewDone);
        s_closing!.Wait();
        SocketTestHooks.AfterRenewCreate = null;
        SocketTestHooks.BetweenCloseSteps = null;
        Check($"the socket stays closed ({s_socket.Handle})", s_socket.Handle < 0);
        using var first = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        using var second = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Check($"the old number was closed once ({s_old}, next {first.Handle})", (int)first.Handle == s_old);
        Check($"the new socket was closed ({s_new}, next {second.Handle})", (int)second.Handle == s_new);
        Section("Renew while another thread closes the socket");
    }

    static void CloseAndMakeAnother(int fd)
    {
        SocketTestHooks.AfterRenewCreate = null;
        s_new = fd;
        s_socket!.Close();
        s_other = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        s_otherNumber = (int)s_other.Handle;
    }

    // A Close that is over before Renew copies the old socket's options
    // closed the number, and Renew read those of whatever had it next.
    static void CloseBeforeOptions()
    {
        s_socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        s_old = (int)s_socket.Handle;
        unsafe { SocketTestHooks.AfterRenewCreate = &CloseAndMakeAnother; } // SAFETY: a static method
        SocketError error = SocketTestHooks.Renew(s_socket);
        Check($"Renew went on ({error})", error == SocketError.Success);
        Check($"the socket stays closed ({s_socket.Handle})", s_socket.Handle < 0);
        Check($"the old number was still open ({s_old}, {s_otherNumber})", s_otherNumber != s_old);
        using var first = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        using var second = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Check($"it was closed after Renew ({s_old}, next {first.Handle})", (int)first.Handle == s_old);
        Check($"the new socket was closed ({s_new}, next {second.Handle})", (int)second.Handle == s_new);
        s_other!.Dispose();
        Section("Close before Renew copies the options");
    }

    static void BindAndLeave(int fd)
    {
        SocketTestHooks.AfterRenewCreate = null;
        s_new = fd;
        s_socket!.Bind(new IPEndPoint(IPAddress.Loopback, 0));
    }

    // A Bind that began and ended while Renew made its new socket: no call
    // used the old number any more, so Renew replaced it, and the socket had
    // lost its address.
    static void BindDuringRenew()
    {
        s_socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        s_old = (int)s_socket.Handle;
        unsafe { SocketTestHooks.AfterRenewCreate = &BindAndLeave; } // SAFETY: a static method
        SocketError error = SocketTestHooks.Renew(s_socket);
        Check($"Renew went on ({error})", error == SocketError.Success);
        Check($"the socket kept its number ({s_old}, now {s_socket.Handle})", (int)s_socket.Handle == s_old);
        Check("and its address", ((IPEndPoint)s_socket.LocalEndPoint!).Port != 0);
        Check("no call is counted any more", SocketTestHooks.Busy(s_socket) == 0);
        using var next = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Check($"the new socket was closed ({s_new}, next {next.Handle})", (int)next.Handle == s_new);
        s_socket.Dispose();
        Section("Bind while Renew makes its socket");
    }

    static void CloseAfterCount()
    {
        SocketTestHooks.AfterCount = null;
        s_socket!.Close();
        s_other = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s_otherNumber = (int)s_other.Handle;
    }

    // The address and the options are read from a number that stays open,
    // too: another socket could have it after a Close.
    static void CloseDuringLookup()
    {
        s_socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s_socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)s_socket.LocalEndPoint!).Port;
        s_old = s_otherNumber = (int)s_socket.Handle;
        unsafe { SocketTestHooks.AfterCount = &CloseAfterCount; } // SAFETY: a static method
        int read = ((IPEndPoint?)s_socket.LocalEndPoint)?.Port ?? -1;
        SocketTestHooks.AfterCount = null;
        Check($"the address is the socket's own ({port}, {read})", read == port);
        Check($"its number was still open ({s_old}, {s_otherNumber})", s_otherNumber != s_old);
        using var next = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        Check($"and was closed after it ({s_old}, next {next.Handle})", (int)next.Handle == s_old);
        s_other?.Dispose();
        Section("Close while the address is read");
    }

    static void CloseOnceCounted()
    {
        SocketTestHooks.AfterCount = null;
        s_socket!.Close();
    }

    static void TakenDuringClose()
    {
        SocketTestHooks.BetweenCloseSteps = null;
        Raise(ref s_reached);               // the Catch.Run on the other thread throws
        WaitFor(ref s_closed, 10000);       // and has closed the socket
        s_other = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s_otherNumber = (int)s_other.Handle;
    }

    // A call is counted, then a Close finds that a Catch.Run has just taken
    // the socket, and closed it. Close then forgot the record, so the call
    // couldn't see that, and used the number: another socket's by now.
    static void TakenOnceCounted()
    {
        Volatile.Write(ref s_reached, 0);
        Volatile.Write(ref s_go, 0);
        Volatile.Write(ref s_closed, 0);
        Task closing = Task.RunOnThread(() =>
        {
            Catch.Run(() =>
            {
                s_socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                Raise(ref s_go);
                WaitFor(ref s_reached, 10000);
                throw new IOException("closes the socket");
            });
            Raise(ref s_closed);
        });
        Check("the socket was made", WaitFor(ref s_go, 5000));
        unsafe
        {
            SocketTestHooks.AfterCount = &CloseOnceCounted; // SAFETY: a static method
            SocketTestHooks.BetweenCloseSteps = &TakenDuringClose; // SAFETY: a static method
        }
        s_old = (int)s_socket!.Handle;
        int sent = s_socket.Send("x"u8, SocketFlags.None, out SocketError error);
        closing.Wait();
        Check($"another socket has the number ({s_old}, {s_otherNumber})", s_otherNumber == s_old);
        Check($"the call says it's closed ({error}, {sent})", error == SocketError.OperationAborted && sent == 0);
        Check("no call is counted any more", SocketTestHooks.Busy(s_socket) == 0);
        s_other!.Dispose();
        Section("Close and a Catch.Run as a call begins");
    }

    // ---- 7. Renew keeps the socket where it was in Catch.Run's lists ----

    // A socket made outside a Catch.Run, or kept (Catch.Keep), isn't closed
    // by it when it throws, renewed or not.
    static void RenewKeepsOwnership()
    {
        var outside = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Socket? kept = null;
        Exception? error = Catch.Run(() =>
        {
            kept = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Catch.Keep(kept);
            SocketTestHooks.Renew(outside);
            SocketTestHooks.Renew(kept);
            throw new IOException("closes what it made");
        });
        Check("the Catch.Run caught the throw", error is IOException);
        Exception? bound = Catch.Run(() =>
        {
            outside.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            kept!.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        });
        Check($"both sockets are still open ({bound?.Message})", bound == null);
        outside.Dispose();
        kept!.Dispose();
        Section("Renew and Catch.Run's ownership");
    }

    // ---- 8. Calls that begin while the number is being given up ----

    static SocketError s_received;
    static int s_left; // a call under test has left the socket

    // Returns once the receive has the socket's number.
    static void ReceiveOnAnotherThread()
    {
        Volatile.Write(ref s_closed, 0);
        int others = SocketTestHooks.Busy(s_socket!); // a Renew under test
        _ = Task.RunOnThread(() =>
        {
            Span<byte> buffer = stackalloc byte[16];
            s_socket!.Receive(buffer, SocketFlags.None, out s_received);
            Raise(ref s_closed);
        });
        for (int i = 0; i < 5000 && SocketTestHooks.Busy(s_socket!) == others; i++)
            Fiber.Sleep(1);
    }

    static void ReceiveDuringRenew(int fd)
    {
        SocketTestHooks.AfterRenewCreate = null;
        ReceiveOnAnotherThread();
    }

    // Renew looked once whether a call used the socket, then closed the old
    // number. A call that began in between went on with it: a number the
    // system could have given to another socket by then. Renew leaves the
    // socket as it is now, and the call gets what is sent to it.
    static void RenewWhileReceiving()
    {
        var peer = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        peer.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        s_socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 5000 };
        // Sending gives it a port (Windows receives on no socket without one);
        // Bind would too, but Renew leaves a bound socket alone.
        s_socket.SendTo("x"u8, peer.LocalEndPoint!);
        int port = ((IPEndPoint)s_socket.LocalEndPoint!).Port;
        s_old = (int)s_socket.Handle;
        unsafe { SocketTestHooks.AfterRenewCreate = &ReceiveDuringRenew; } // SAFETY: a static method
        SocketError renewed = SocketTestHooks.Renew(s_socket);
        Check($"Renew went on ({renewed})", renewed == SocketError.Success);
        Check($"the socket kept its number ({s_old}, now {s_socket.Handle})", (int)s_socket.Handle == s_old);
        peer.SendTo("y"u8, new IPEndPoint(IPAddress.Loopback, port));
        bool ended = WaitFor(ref s_closed, 10000);
        Check($"the call got the datagram ({s_received})", ended && s_received == SocketError.Success);
        s_socket.Dispose();
        peer.Dispose();
        Section("Renew while another thread receives");
    }

    // In the receive, before it leaves: a new socket gets the lowest number
    // that is free, which the receive's own mustn't be.
    static void TakeTheOldNumber()
    {
        SocketTestHooks.BeforeLeave = null;
        WaitFor(ref s_left, 5000);
        s_other = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s_otherNumber = (int)s_other.Handle;
    }

    static void ReceiveThenClose()
    {
        SocketTestHooks.AfterLeave = null;
        unsafe { SocketTestHooks.BeforeLeave = &TakeTheOldNumber; } // SAFETY: a static method
        ReceiveOnAnotherThread();
        s_socket!.Close();
    }

    // Three calls: Bind was the only one when it left, and stops there. Then
    // a receive begins, and a Close leaves it the number to close. Bind took
    // that for its own to close when it went on, under the receive.
    static void CloseBetweenCalls()
    {
        s_socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 5000 };
        s_old = (int)s_socket.Handle;
        Volatile.Write(ref s_left, 0);
        unsafe { SocketTestHooks.AfterLeave = &ReceiveThenClose; } // SAFETY: a static method
        s_socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        Raise(ref s_left);
        bool ended = WaitFor(ref s_closed, 10000);
        Check($"the receive was woken ({s_received})", ended && s_received == SocketError.OperationAborted);
        Check($"its number was still open ({s_old}, next {s_otherNumber})", s_otherNumber != s_old);
        using var next = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        Check($"the number was closed after it ({s_old}, next {next.Handle})", (int)next.Handle == s_old);
        s_other?.Dispose();
        Section("Close while one call leaves and another receives");
    }

    // ---- 9. Renew keeps a disabled linger's time ----

    static void RenewKeepsLinger()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.LingerState = new LingerOption(false, 30);
        // What the system keeps: macOS the 30, Linux only a time that's on.
        LingerOption before = socket.LingerState;
        SocketTestHooks.Renew(socket);
        LingerOption after = socket.LingerState;
        Check($"the linger state is kept ({before.Enabled}, {before.LingerTime}; then {after.Enabled}, {after.LingerTime})",
            after.Enabled == before.Enabled && after.LingerTime == before.LingerTime);
        socket.LingerState = new LingerOption(true, 7);
        SocketTestHooks.Renew(socket);
        after = socket.LingerState;
        Check($"an enabled one too ({after.Enabled}, {after.LingerTime})", after.Enabled && after.LingerTime == 7);
        Section("Renew and the linger time");
    }

    // ---- 10. Closed while it looks at an address of the other family ----

    static Socket? s_looking;

    static void CloseLooking() => s_looking!.Close();

    // Without IPv6 in the system, the socket is an IPv4 one.
    static IPEndPoint OtherFamily(Socket socket) => new IPEndPoint(
        socket.AddressFamily == AddressFamily.InterNetwork ? IPAddress.IPv6Loopback : IPAddress.Loopback, 9);

    static void ClosedBeforeDualMode()
    {
        s_looking = new Socket(SocketType.Stream, ProtocolType.Tcp);
        IPEndPoint address = OtherFamily(s_looking);
        unsafe { SocketTestHooks.OtherFamily = &CloseLooking; } // SAFETY: a static method, taken out again below
        bool connected = true;
        SocketError error = SocketError.Success;
        Exception? thrown = Catch.Run(() => connected = s_looking.TryConnect(address, out error));
        Check($"TryConnect says it's closed ({thrown?.Message}, {(int)error})", thrown == null && !connected && error == SocketError.OperationAborted);
        // By name, an address that the socket can't use: here IPv6's.
        s_looking = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        thrown = Catch.Run(() => connected = s_looking.TryConnect("::1", 9, out error));
        Check($"and so by name ({thrown?.Message}, {(int)error})", thrown == null && !connected && error == SocketError.OperationAborted);
        s_looking = new Socket(SocketType.Dgram, ProtocolType.Udp);
        address = OtherFamily(s_looking);
        thrown = Catch.Run(() => { s_looking.SendTo(new byte[1], address); });
        Check($"SendTo throws that ({thrown?.Message})", thrown is ObjectDisposedException);
        unsafe { SocketTestHooks.OtherFamily = null; } // SAFETY: no address is being looked at
        Section("Closed as it looks at an address of the other family");
    }

    static void CancelLookup()
    {
        Arena.PageProtection = PageProtection.UseAfterFree;
        var arena = Arena.Create();
        SocketTestHooks.HoldLookup = true;
        unsafe
        {
            // SAFETY: the canceled operation must release all managed state
            // before its native lookup is allowed to finish.
            using (arena.OpenObjectScope())
            {
                using var source = new CancellationTokenSource();
                var pending = Dns.GetHostAddressesAsync("localhost", source.Token);
                Check("lookup pending", !pending.IsCompleted);
                source.Cancel();
                ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
                Check("lookup canceled before the answer", pending.IsCanceled);
            }
            arena.Destroy();
        }
        SocketTestHooks.HoldLookup = false;
        Fiber.Run();
        Arena.PageProtection = PageProtection.None;
        Section("Cancel lookup before releasing its scope");
    }

    public static int Main()
    {
        GuardPagesSetUpOnce(); // first: before anything sets guard pages up
        ScopeRecordsReused();
        WokenLosesNoWake();
        ClosedBeforeFirstWait();
        ClosedBeforeFirstPoll();
        Fiber.Spawn(0, static _ =>
        {
            Check("failed poll never completes a connect", SocketTestHooks.RetryFailedPoll(false));
            Check("deadline survives failed poll", SocketTestHooks.RetryFailedPoll(true));
        });
        Fiber.Run();
        PermanentPollError();
        ReadBeforeWriteError();
        Check("only an empty send may return zero", SocketTestHooks.RejectZeroSend());
        Section("Socket progress");
        PendingConnect();
        Fiber.Spawn(0, static _ => PendingConnect());
        Fiber.Run();
        Section("Pending connect deadline");
        TakenWhileACallFinishes();
        RenewWhileTaken();
        RenewWhileClosing();
        CloseBeforeOptions();
        BindDuringRenew();
        CloseDuringLookup();
        TakenOnceCounted();
        RenewKeepsOwnership();
        RenewWhileReceiving();
        CloseBetweenCalls();
        RenewKeepsLinger();
        ClosedBeforeDualMode();
        CancelLookup();
        return s_failures;
    }
}

// A socket used on another thread while this one closes it.
public sealed class CrossThread
{
    public Socket? Socket;
    public SocketError Error;
    public int Received = -1;
}
#else
namespace NetworkRacesSample;

public static class Program
{
    public static int Main()
    {
        Out.Line("NetworkRaces needs ZERO_TEST_HOOKS=1: nothing checked");
        return 0;
    }
}
#endif
