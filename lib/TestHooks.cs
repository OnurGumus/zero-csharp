// Test-only hooks (build with ZERO_TEST_HOOKS=1, see build.sh): each is a
// point in lib/'s cross-thread close code where a test can run something, to
// force one interleaving of two threads that a stress test only hits now and
// then. Without the define this file and every call of a hook are compiled
// out, so no program grows. samples/NetworkRaces.cs uses them. lib/ArenaGuard.cs
// has one more, ArenaTestHooks.
#if ZERO_TEST_HOOKS
namespace System.Net.Sockets;

public static class SocketTestHooks
{
    // SocketNative.Wait (outside a fiber) and Fiber.PollIO (with fibers
    // waiting), on a thread, just before it makes its wake pipe: a Close from
    // another thread can come now, and writes to no pipe of this thread.
    public static delegate*<void> BeforeWakePipe;

    // Wakes.Woken, between reading the pipe and clearing its Pending flag.
    public static delegate*<void> BetweenReadAndClear;

    // Catch.CloseAll, after it has taken the records (their Uses went up,
    // Taken is set) and before it decides who closes each.
    public static delegate*<void> AfterTake;

    // Socket.Renew, once the new socket (its number is the argument) exists
    // and before the old one is replaced.
    public static delegate*<int, void> AfterRenewCreate;

    // Socket.Close, once it has taken the number (the socket reads as closed)
    // and before it takes the Catch.Run's record.
    public static delegate*<void> BetweenCloseSteps;

    // Socket, once a call on it is counted and before it reads the
    // Catch.Run's record.
    public static delegate*<void> AfterCount;

    // Socket, at the end of a call on it, before it gives up the number.
    public static delegate*<void> BeforeLeave;

    // Socket, once a call on it has given up the number, before it closes the
    // number if that is left to it.
    public static delegate*<void> AfterLeave;

    // Socket, given an address of another family than its own, before it looks
    // whether it's in dual mode: a Close from another thread can come now.
    public static delegate*<void> OtherFamily;

    // Simulate an in-progress connect using an idle listening socket.
    public static bool HoldConnect;

    // Keep the resolver pending even if the system answers immediately.
    public static bool HoldLookup;

    // A pending connect needs POLLOUT. Leave stale event bits on the
    // failed poll, then report a genuine write event on the next one.
    static int s_polls;
    static unsafe int FailThenWrite(void* fds, nuint count, int timeout)
    {
        // SAFETY: PollIO supplies at least the waiting fiber's pollfd.
        unsafe
        {
            *((short*)fds + 3) = 4;
            *FileSystem.__errno_location() = 4; // EINTR
        }
        return ++s_polls == 1 ? -1 : 1;
    }

    public static bool RetryFailedPoll(bool expired)
    {
        unsafe
        {
            // SAFETY: the test runs one scheduler with a single waiter.
            var saved = Fiber.Poll;
            Fiber.Poll = &FailThenWrite;
            s_polls = 0;
            short result = Fiber.WaitForIO(-1, 4, expired ? 1 : 0);
            Fiber.Poll = saved;
            return expired ? result == Fiber.TimedOut && s_polls == 1 : result == 4 && s_polls == 2;
        }
    }

    static unsafe int InvalidPoll(void* fds, nuint count, int timeout)
    {
        unsafe
        {
            // SAFETY: one waiter and the calling thread's errno.
            *((short*)fds + 3) = 4;
            *FileSystem.__errno_location() = 22; // EINVAL
        }
        if (++s_polls > 1) Environment.FailFast("poll retried after EINVAL");
        return -1;
    }

    public static void FailPoll(bool start)
    {
        unsafe
        {
            // SAFETY: a single test scheduler and static methods.
            if (start)
            {
                s_polls = 0;
                s_saved = Fiber.Poll;
                Fiber.Poll = &InvalidPoll;
            }
            else Fiber.Poll = s_saved;
        }
    }

    static delegate*<void*, nuint, int, int> s_saved;

    public static void FailedCompletionPipe() => Fiber.CheckCompletionPipe(Fiber.PollFailure(22));

    // The read finishes first, then a pending write fails before sending
    // a byte. A later read completion must not hide the reset either.
    public static bool KeepWriteError(NetworkStream stream, SocketError read)
    {
        stream.ReportError(read);
        stream.ReportWrite(SocketError.ConnectionReset, 0, 1);
        if (stream.TryClearTimeout() || stream.Usable() || stream.Writable()) return false;
        stream.ReportError(SocketError.TimedOut);
        return stream.Error == SocketError.ConnectionReset &&
            stream.LastWriteError == SocketError.ConnectionReset;
    }

    public static bool RejectZeroSend() =>
        SocketProgress.Stalled(1, 0) && !SocketProgress.Stalled(0, 0);

    // What a test may ask of lib/'s internals.
    public static void WakeAll() => Wakes.All();
    public static int WakeFd() => Wakes.Fd();
    public static void WakeWoken() => Wakes.Woken();
    public static bool WakeReadable() => SocketNative.Readable(Wakes.Fd());
    public static int Busy(Socket socket) => socket.BusyCalls;
    public static SocketError Renew(Socket socket) => socket.Renew();
}

public partial class Socket
{
    internal int BusyCalls => Calls;
}
#endif
