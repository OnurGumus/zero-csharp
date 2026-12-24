// The system calls under Process (lib/Process.cs) and the pipes and handles
// of lib/SafeHandles.cs: starting a program, the pipes to it, waiting for it
// to end, and signals.
//
// Linux, macOS and Android start a child as .NET does there: fork, then in
// the child dup2 for the standard streams, chdir, closing what it mustn't
// inherit, and execve. The child runs nothing but those calls: everything it
// needs (paths, arguments, environment, as C strings) is made before the
// fork, so it allocates nothing and takes no lock another thread could hold.
// A pipe with close-on-exec tells the parent whether execve worked: it
// closes on success, and carries errno on failure.
//
// Windows (win/runtime.c's ZeroSpawn) starts it with CreateProcessW, its
// pipes being real anonymous pipes. They and the process show up here as
// numbers from win/runtime.c's table, which read, write, poll and close
// know, so the code below waits on them as on Linux's.
//
// Waiting never stops the other fibers: a pipe or a process waits in
// Fiber.WaitForIO, as a socket does (lib/Sockets.cs). On Linux a process
// is a pidfd, which poll says is readable once it has ended; on Windows
// its handle in win/runtime.c's table; on macOS (and Linux without pidfds)
// the fiber looks every few milliseconds, sleeping between. Outside a fiber
// the thread waits by itself.
//
// On .NET (ZERO_DOTNET) fork isn't safe: the runtime's other threads could
// hold locks the child would need. There posix_spawn starts the child, with
// the C library's own chdir action.

using System;
using System.Runtime.InteropServices;
using System.Threading;

static class ProcessNative
{
    // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
    static readonly Action<object?> s_cancelIO = static state => Fiber.CancelIO((int)state!);

    [DllImport("libc")] static unsafe extern int pipe2(int* fds, int flags);
    [DllImport("libc")] static unsafe extern nint read(int fd, void* buffer, nuint count);
    [DllImport("libc")] static unsafe extern nint write(int fd, void* buffer, nuint count);
    [DllImport("libc")] static unsafe extern int close(int fd);
    [DllImport("libc")] static unsafe extern int poll(void* fds, nuint count, int timeout);
    [DllImport("libc")] static unsafe extern int waitpid(int pid, int* status, int options);
    [DllImport("libc")] static unsafe extern int kill(int pid, int signal);
    [DllImport("libc")] static unsafe extern int open(byte* path, int flags);
    [DllImport("libc")] static unsafe extern int access(byte* path, int mode);
    [DllImport("libc")] static unsafe extern nint signal(int signal, nint handler);
    [DllImport("libc")] static unsafe extern int* __errno_location();
#if ZERO_DOTNET
    [DllImport("libc")] static unsafe extern int posix_spawn(int* pid, byte* path, void* actions, void* attributes, byte** argv, byte** envp);
    [DllImport("libc")] static unsafe extern int posix_spawn_file_actions_init(void* actions);
    [DllImport("libc")] static unsafe extern int posix_spawn_file_actions_destroy(void* actions);
    [DllImport("libc")] static unsafe extern int posix_spawn_file_actions_adddup2(void* actions, int fd, int newFd);
    [DllImport("libc")] static unsafe extern int posix_spawn_file_actions_addchdir_np(void* actions, byte* path);
    [DllImport("libc")] static unsafe extern int posix_spawnattr_init(void* attributes);
    [DllImport("libc")] static unsafe extern int posix_spawnattr_destroy(void* attributes);
    [DllImport("libc")] static unsafe extern int posix_spawnattr_setflags(void* attributes, short flags);
    [DllImport("libc")] static unsafe extern int posix_spawnattr_setsigdefault(void* attributes, void* signals);
    [DllImport("libc")] static unsafe extern int sigemptyset(void* set);
    [DllImport("libc")] static unsafe extern int sigaddset(void* set, int signal);
    [DllImport("libc", EntryPoint = "fcntl")] static unsafe extern int LinuxFcntl(int fd, int command, int argument);
    // The helper library's own functions, through NativeResolver as "libc":
    // NativeAOT links a "*" import into the program, where they aren't.
    [DllImport("libc", EntryPoint = "ZeroFcntl")] static unsafe extern int NativeFcntl(int fd, int command, int argument);
    static unsafe int ZeroFcntl(int fd, int command, int argument)
    {
        unsafe { return OperatingSystem.IsLinux() ? LinuxFcntl(fd, command, argument) : NativeFcntl(fd, command, argument); } // SAFETY: plain numbers
    }
    // libzerocompat.dll's: only called where Windows is true.
    [DllImport("libc")] static unsafe extern int ZeroSpawn(byte* commandLine, byte* environment, byte* directory, int* stdio, int flags, int* exitFd, int* windowsError);
    [DllImport("libc")] static unsafe extern int ZeroExitCode(int exitFd, int* code);
    [DllImport("libc")] static unsafe extern int ZeroTerminate(int exitFd, int code);
#else
    [DllImport("libc")] static unsafe extern int fork();
    [DllImport("libc")] static unsafe extern int execve(byte* path, byte** argv, byte** envp);
    [DllImport("libc")] static unsafe extern void _exit(int code);
    [DllImport("libc")] static unsafe extern int dup2(int fd, int newFd);
    [DllImport("libc")] static unsafe extern int chdir(byte* path);
    [DllImport("libc")] static unsafe extern int setsid();
    [DllImport("libc")] static unsafe extern int getrlimit(int resource, long* limits);
    [DllImport("libc")] static unsafe extern nint syscall(nint number, nint a, nint b, nint c);
    [DllImport("*")] static unsafe extern int ZeroFcntl(int fd, int command, int argument);
    // The environment, as execve takes it: Linux's environ, macOS's
    // _NSGetEnviron(), win/runtime.c's UTF-8 copy of Windows'.
    [DllImport("*")] static unsafe extern byte** ZeroEnviron();
    // Windows only (win/runtime.c); elsewhere they fail (the assembly files).
    [DllImport("*")] static unsafe extern int ZeroSpawn(byte* commandLine, byte* environment, byte* directory, int* stdio, int flags, int* exitFd, int* windowsError);
    [DllImport("*")] static unsafe extern int ZeroExitCode(int exitFd, int* code);
    [DllImport("*")] static unsafe extern int ZeroTerminate(int exitFd, int code);
#endif

    internal const short POLLIN = 1, POLLOUT = 4;

    static SystemKind System => FileSystem.System;
    internal static bool Windows => System == SystemKind.Windows;
    static bool Mac => System == SystemKind.MacOS;
    static bool Linux => System == SystemKind.LinuxX64 || System == SystemKind.LinuxArm64 || System == SystemKind.Android;

    // Whether this system can start programs at all.
    internal static bool Supported => Linux || Mac || Windows;

    static int O_CLOEXEC => Mac ? 0x1000000 : 0x80000;
    static int O_NONBLOCK => Mac ? 4 : 0x800;
    const int O_RDWR = 2, F_SETFD = 2, F_GETFL = 3, F_SETFL = 4, WNOHANG = 1, X_OK = 1;
    const int SIGKILL = 9, SIGPIPE = 13, SIGTERM = 15;

    internal static int Errno
    {
        get { unsafe { return *__errno_location(); } } // SAFETY: the thread's errno
    }

    static bool WouldBlock(int e) => e == (Mac ? 35 : 11);       // EAGAIN
    const int EINTR = 4, ENOENT = 2;

    // ---- pipes and handles ----------------------------------------------------

    // A pipe whose ends the program keeps to itself (close-on-exec): a child
    // gets an end only as one of its standard streams. Its reading end is
    // fds[0]. 0, or errno.
    internal static int CreatePipe(out int readFd, out int writeFd)
    {
        unsafe
        {
            // SAFETY: room for the two numbers pipe2 writes.
            int* fds = stackalloc int[2];
            IgnoreBrokenPipes();
            if (pipe2(fds, O_CLOEXEC) != 0)
            {
                readFd = writeFd = -1;
                return Errno;
            }
            readFd = fds[0];
            writeFd = fds[1];
            return 0;
        }
    }

    // The null device (/dev/null, Windows' NUL) for reading and writing.
    internal static int OpenNull(out int fd)
    {
        unsafe
        {
            // SAFETY: a C string on this stack.
            byte* path = stackalloc byte[] { (byte)'/', (byte)'d', (byte)'e', (byte)'v', (byte)'/', (byte)'n', (byte)'u', (byte)'l', (byte)'l', 0 };
            fd = open(path, O_RDWR | O_CLOEXEC);
            return fd < 0 ? Errno : 0;
        }
    }

    internal static void Close(int fd)
    {
        if (fd < 0)
            return;
        Fiber.CancelIO(fd); // a waiter left on the list would wake for the next fd with this number
        unsafe { close(fd); } // SAFETY: the caller's own fd, not used after this
    }

    // Reads and writes never block the thread: the end the program keeps is
    // non-blocking, and a call that would wait waits in Wait. (On Windows a
    // writing end becomes PIPE_NOWAIT, win/runtime.c's ZeroFcntl; a read
    // waits until poll says the pipe has something.)
    internal static void MakeNonBlocking(int fd)
    {
        unsafe
        {
            // SAFETY: plain numbers.
            int flags = ZeroFcntl(fd, F_GETFL, 0);
            ZeroFcntl(fd, F_SETFL, flags | O_NONBLOCK);
        }
    }

    // A child writing to a pipe the program has closed would otherwise kill
    // the program with SIGPIPE; write fails with EPIPE instead. Children get
    // the default back (see StartChild), as .NET does.
    static bool s_brokenPipesIgnored;

    static void IgnoreBrokenPipes()
    {
        if (s_brokenPipesIgnored || Windows)
            return;
        s_brokenPipesIgnored = true;
        unsafe { signal(SIGPIPE, 1); } // SAFETY: SIG_IGN, a plain number
    }

    // Bytes read into buffer: 0 at the end, -1 on an error (errno), -2 once
    // the deadline (Clock.Monotonic; 0: none) has passed, -3 if canceled.
    internal static int Read(int fd, Span<byte> buffer, long deadline, CancellationToken token)
    {
        if (buffer.Length == 0)
            return 0;
        for (;;)
        {
            if (Windows)
            {
                // A Windows pipe read blocks: wait until poll says it won't.
                int waited = Wait(fd, POLLIN, deadline, token);
                if (waited < 0)
                    return waited;
            }
            nint n;
            unsafe
            {
                // SAFETY: the span's own memory, of its length.
                fixed (byte* p = buffer)
                    n = read(fd, p, (nuint)buffer.Length);
            }
            if (n >= 0)
                return (int)n;
            int e = Errno;
            if (e == EINTR)
                continue;
            if (!WouldBlock(e))
                return -1;
            int result = Wait(fd, POLLIN, deadline, token);
            if (result < 0)
                return result;
        }
    }

    // One read of a pipe poll said is ready, without waiting: bytes read, 0 at
    // the end, -1 on an error, -4 if there was nothing after all.
    internal static int ReadReady(int fd, Span<byte> buffer)
    {
        for (;;)
        {
            nint n;
            unsafe
            {
                // SAFETY: the span's own memory, of its length.
                fixed (byte* p = buffer)
                    n = read(fd, p, (nuint)buffer.Length);
            }
            if (n >= 0)
                return (int)n;
            int e = Errno;
            if (e == EINTR)
                continue;
            return WouldBlock(e) ? -4 : -1;
        }
    }

    // Writes all of data: 0, -1 on an error (errno; EPIPE when the reader
    // has gone), -2 at the deadline, -3 if canceled.
    internal static int Write(int fd, ReadOnlySpan<byte> data, long deadline, CancellationToken token)
    {
        while (data.Length > 0)
        {
            nint n;
            unsafe
            {
                // SAFETY: the span's own memory, of its length.
                fixed (byte* p = data)
                    n = write(fd, p, (nuint)data.Length);
            }
            if (n > 0)
            {
                data = data.Slice((int)n);
                continue;
            }
            int e = Errno;
            if (n < 0 && e == EINTR)
                continue;
            if (n < 0 && !WouldBlock(e))
                return -1;
            int result = Wait(fd, POLLOUT, deadline, token);
            if (result < 0)
                return result;
        }
        return 0;
    }

    // Waits until fd is ready for events: 0, -1 on error, -2 at the deadline, -3 if the
    // token was canceled. In a fiber the others run meanwhile.
    internal static int Wait(int fd, short events, long deadline, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return -3;
        global::System.Net.Sockets.SocketNative.UsePoll();
        if (Fiber.CurrentRecord != null)
        {
            CancellationTokenRegistration registration = default;
            if (token.CanBeCanceled)
                registration = token.Register(s_cancelIO, fd);
            short revents = Fiber.WaitForIO(fd, events, deadline);
            registration.Dispose();
            if (revents == Fiber.Cancelled || token.IsCancellationRequested)
                return -3;
            if (revents < 0)
                return PollError(revents);
            return revents == Fiber.TimedOut ? -2 : 0;
        }
        int ready = PollHere(fd, -1, events, deadline, token);
        return ready < 0 ? ready : ready == 0 ? -2 : 0;
    }

    static int PollError(short result)
    {
        unsafe { *__errno_location() = -result; } // SAFETY: the calling thread's errno
        return -1;
    }

    // Outside a fiber: poll on one or two fds (b may be -1) until one is
    // ready (1 for a, 2 for b, 3 both), the deadline (0) or a cancel (-3),
    // in slices of 100 ms when there's a token to look at.
    static int PollHere(int a, int b, short events, long deadline, CancellationToken token)
    {
        unsafe
        {
            // SAFETY: two struct pollfd on this stack.
            long* fds = stackalloc long[2];
            int count = b < 0 ? 1 : 2;
            for (;;)
            {
                *(int*)&fds[0] = a;
                ((short*)&fds[0])[2] = events;
                ((short*)&fds[0])[3] = 0;
                *(int*)&fds[1] = b;
                ((short*)&fds[1])[2] = events;
                ((short*)&fds[1])[3] = 0;
                int timeout = -1;
                if (deadline != 0)
                {
                    timeout = Fiber.MillisecondsUntil(deadline);
                    if (timeout == 0)
                        return 0;
                }
                if (token.CanBeCanceled && (timeout < 0 || timeout > 100))
                    timeout = 100;
                int ready = poll(fds, (nuint)count, timeout);
                if (token.IsCancellationRequested)
                    return -3;
                if (ready < 0 && Errno != EINTR)
                    return -1;
                if (ready > 0)
                    return (((short*)&fds[0])[3] != 0 ? 1 : 0) | (count == 2 && ((short*)&fds[1])[3] != 0 ? 2 : 0);
            }
        }
    }

    // A fiber waiting on two pipes at once (a child's output and its
    // errors): it waits in WaitForIO on the first, and this, an async waiter
    // on the second, wakes it (CancelIO on the first) when that one is ready.
    sealed class SecondWaiter : Fiber.IoWaiter
    {
#if ZERO_DOTNET
        readonly nint _recordMemory = Fiber.NewRecord();
        internal Fiber.Record* Record => (Fiber.Record*)_recordMemory;
        ~SecondWaiter() => Fiber.FreeRecord(_recordMemory); // off the list by then, or this object would still be referenced
#else
        Fiber.Record _record;
        internal Fiber.Record* Record { get { unsafe { return (Fiber.Record*)global::System.Runtime.CompilerServices.Unsafe.AsPointer(ref _record); } } } // SAFETY: zero mode's objects don't move
#endif
        internal int First;
        internal short Revents;
        internal bool Waiting;

        internal override void Ready(short revents)
        {
            Waiting = false;
            Revents = revents;
            Fiber.CancelIO(First);
        }
    }

    // Waits until a or b (b may be -1) has something to read: 1 for a, 2 for
    // b, 3 both; -2 at the deadline, -3 if canceled.
    internal static int WaitEither(int a, int b, long deadline, CancellationToken token)
    {
        if (b < 0)
            return Wait(a, POLLIN, deadline, token) is int r && r < 0 ? r : 1;
        if (a < 0)
            return Wait(b, POLLIN, deadline, token) is int r2 && r2 < 0 ? r2 : 2;
        if (token.IsCancellationRequested)
            return -3;
        global::System.Net.Sockets.SocketNative.UsePoll();
        if (Fiber.CurrentRecord == null)
        {
            int ready = PollHere(a, b, POLLIN, deadline, token);
            return ready == 0 ? -2 : ready;
        }
        var second = new SecondWaiter { First = a, Waiting = true };
        unsafe
        {
            // SAFETY: the record lives as long as `second`, which stays
            // referenced until it's off the list.
            second.Record->Body = second;
            Fiber.WaitForIOAsync(second.Record, b, POLLIN, deadline);
        }
        CancellationTokenRegistration registration = default;
        if (token.CanBeCanceled)
            registration = token.Register(s_cancelIO, a);
        short first = Fiber.WaitForIO(a, POLLIN, deadline);
        registration.Dispose();
        if (second.Waiting)
        {
            unsafe { Fiber.StopWaitingForIO(second.Record); } // SAFETY: as above
            second.Waiting = false;
        }
        if (token.IsCancellationRequested)
            return -3;
        if (first < 0 || second.Revents < 0)
            return PollError(first < 0 ? first : second.Revents);
        bool aReady = first != 0 && first != Fiber.Cancelled && first != Fiber.TimedOut;
        bool bReady = second.Revents != 0 && second.Revents != Fiber.Cancelled && second.Revents != Fiber.TimedOut;
        if (!aReady && !bReady)
            return first == Fiber.TimedOut || second.Revents == Fiber.TimedOut ? -2 : -3;
        return (aReady ? 1 : 0) | (bReady ? 2 : 0);
    }

    // ---- starting a program ---------------------------------------------------

    // What to start. FileName is resolved already on Linux and macOS (a
    // path); Windows' CreateProcessW searches for it itself.
    internal struct Request
    {
        public string FileName;
        public string[] Arguments;      // argv after argv[0]
        public string? CommandLine;     // Windows: the whole command line, quoted
        public string[]? Environment;   // "NAME=value"; null: the program's own
        public string? WorkingDirectory;
        public int Input, Output, Error; // fds the child gets; -1: the program's own
        public bool Detached;           // a session of its own (Unix); no console (Windows)
        public bool NoWindow;           // Windows: no console window
    }

    // Starts it: 0 and the child's pid and exitFd (a pidfd, a Windows handle
    // number, or -1 when there's none to wait on), or errno.
    // windowsError: on Windows, the error CreateProcessW gave (GetLastError)
    // when it couldn't start the program, as .NET's Win32Exception carries
    // it there; 0 otherwise.
    internal static int Start(in Request request, out int pid, out int exitFd, out int windowsError)
    {
        pid = 0;
        exitFd = -1;
        windowsError = 0;
        if (Windows)
            return StartWindows(request, out pid, out exitFd, out windowsError);
        IgnoreBrokenPipes();
        // Everything as C strings, in one block from calloc: the path, then
        // argv's and envp's pointer arrays, then their strings.
        int argc = request.Arguments.Length + 1;
        string[]? env = request.Environment;
        int envc = env == null ? 0 : env.Length;
        nuint bytes = (nuint)(Utf8Size(request.FileName) + Utf8Size(request.WorkingDirectory));
        for (int i = 0; i < request.Arguments.Length; i++)
            bytes += (nuint)Utf8Size(request.Arguments[i]);
        for (int i = 0; i < envc; i++)
            bytes += (nuint)Utf8Size(env![i]);
        bytes += (nuint)((argc + 1 + envc + 1) * sizeof(nint));
        unsafe
        {
            // SAFETY: the block holds exactly what's counted above; it's
            // freed below, after the child has its own copy (fork) or was
            // started (posix_spawn).
            byte* block = (byte*)NativeMemory.AllocZeroed(bytes);
            byte** argv = (byte**)block;
            byte** envp = argv + argc + 1;
            byte* text = (byte*)(envp + envc + 1);
            byte* path = text;
            text = PutC(request.FileName, text);
            argv[0] = path;
            for (int i = 0; i < request.Arguments.Length; i++)
            {
                argv[i + 1] = text;
                text = PutC(request.Arguments[i], text);
            }
            for (int i = 0; i < envc; i++)
            {
                envp[i] = text;
                text = PutC(env![i], text);
            }
            byte* directory = null;
            if (request.WorkingDirectory != null)
            {
                directory = text;
                text = PutC(request.WorkingDirectory, text);
            }
            int* stdio = stackalloc int[3];
            stdio[0] = request.Input;
            stdio[1] = request.Output;
            stdio[2] = request.Error;
#if ZERO_DOTNET
            int error = SpawnDotnet(path, argv, env == null ? null : envp, directory, stdio, request.Detached, out pid);
#else
            int error = Fork(path, argv, env == null ? ZeroEnviron() : envp, directory, stdio, request.Detached, out pid);
#endif
            NativeMemory.Free(block);
            if (error != 0)
                return error;
        }
        if (Linux)
        {
            // pidfd_open (434 on every Linux architecture): poll says it's
            // readable once the child has ended. Older kernels say ENOSYS.
            nint fd;
            unsafe { fd = Syscall(434, pid, 0, 0); } // SAFETY: plain numbers
            exitFd = fd >= 0 ? (int)fd : -1;
        }
        return 0;
    }

#if ZERO_DOTNET
    static nint Syscall(nint number, nint a, nint b, nint c) => -1; // poll for the child's end instead
#else
    static nint Syscall(nint number, nint a, nint b, nint c)
    {
        unsafe { return syscall(number, a, b, c); } // SAFETY: the callers pass plain numbers
    }
#endif

    static int Utf8Size(string? s) => s == null ? 0 : FileSystem.Utf8Length(s) + 1;

    // s as UTF-8 and a '\0' at text, which has room (Utf8Size); after it.
    static byte* PutC(string s, byte* text)
    {
        unsafe
        {
            // SAFETY: the caller counted Utf8Size(s) bytes at text.
            int size = FileSystem.Utf8Length(s);
            int next = 0;
            int length = Utf8.Encode(s, ref next, new Span<byte>(text, size));
            text[length] = 0;
            return text + length + 1;
        }
    }

#if !ZERO_DOTNET
    // fork and execve; the child's errno comes back through a pipe if execve
    // fails.
    static int Fork(byte* path, byte** argv, byte** envp, byte* directory, int* stdio, bool detached, out int pid)
    {
        pid = 0;
        unsafe
        {
            // SAFETY: the pointers are the caller's block and stack, valid
            // in the child too (its memory is a copy).
            int* report = stackalloc int[2];
            if (pipe2(report, O_CLOEXEC) != 0)
                return Errno;
            int child = fork();
            if (child < 0)
            {
                int e = Errno;
                close(report[0]);
                close(report[1]);
                return e;
            }
            if (child == 0)
                StartChild(path, argv, envp, directory, stdio, detached, report[1]);
            close(report[1]);
            int failure = 0;
            nint got;
            do
                got = read(report[0], &failure, 4);
            while (got < 0 && Errno == EINTR);
            close(report[0]);
            if (got == 4)
            {
                int status;
                while (waitpid(child, &status, 0) < 0 && Errno == EINTR) { }
                return failure;
            }
            pid = child;
            return 0;
        }
    }

    // In the child, after fork: nothing here allocates or takes a lock.
    static void StartChild(byte* path, byte** argv, byte** envp, byte* directory, int* stdio, bool detached, int report)
    {
        unsafe
        {
            // SAFETY: the parent's block and stack, copied into this process.
            for (int i = 0; i < 3; i++)
            {
                int fd = stdio[i];
                if (fd < 0)
                    continue;
                if (fd == i)
                    ZeroFcntl(fd, F_SETFD, 0); // the program's own: keep it across execve
                else if (dup2(fd, i) < 0)
                    Fail(report);
            }
            if (detached)
                setsid();
            if (directory != null && chdir(directory) != 0)
                Fail(report);
            signal(SIGPIPE, 0); // SIG_DFL: an ignored signal would stay ignored in the new program
            CloseInherited(report);
            execve(path, argv, envp);
            Fail(report);
        }
    }

    // Closes what the child would otherwise inherit, as .NET 11 does: the
    // program's sockets and files. Only the standard streams and the report
    // pipe (close-on-exec) stay. close_range (436) on Linux, else one by one
    // up to the limit on open files (at most 65536 of them).
    static void CloseInherited(int report)
    {
        unsafe
        {
            // SAFETY: plain numbers.
            if (Linux && Syscall(436, 3, report - 1, 0) == 0 && Syscall(436, report + 1, int.MaxValue, 0) == 0)
                return;
            // RLIMIT_NOFILE (7 on Linux and Android, 8 on macOS): its current
            // limit. (Android's C library has no getdtablesize.)
            long* limits = stackalloc long[2];
            long open = getrlimit(Mac ? 8 : 7, limits) == 0 ? limits[0] : 65536;
            int limit = open <= 0 || open > 65536 ? 65536 : (int)open;
            for (int fd = 3; fd < limit; fd++)
                if (fd != report)
                    close(fd);
        }
    }

    static void Fail(int report)
    {
        unsafe
        {
            // SAFETY: errno, on this stack, written to the parent's pipe.
            int e = Errno;
            write(report, &e, 4);
            _exit(127);
        }
    }
#endif

#if ZERO_DOTNET
    // posix_spawn, on .NET's own glibc or macOS, with their file actions.
    static int SpawnDotnet(byte* path, byte** argv, byte** envp, byte* directory, int* stdio, bool detached, out int pid)
    {
        unsafe
        {
            // SAFETY: room for posix_spawn_file_actions_t (80 bytes in glibc,
            // a pointer on macOS), posix_spawnattr_t (336, a pointer) and
            // sigset_t (128, 4), on this stack.
            byte* actions = stackalloc byte[256];
            byte* attributes = stackalloc byte[512];
            byte* signals = stackalloc byte[256];
            posix_spawn_file_actions_init(actions);
            posix_spawnattr_init(attributes);
            for (int i = 0; i < 3; i++)
                if (stdio[i] >= 0 && stdio[i] != i)
                    posix_spawn_file_actions_adddup2(actions, stdio[i], i);
            if (directory != null)
                posix_spawn_file_actions_addchdir_np(actions, directory);
            sigemptyset(signals);
            sigaddset(signals, SIGPIPE);
            posix_spawnattr_setsigdefault(attributes, signals);
            short flags = 0x04; // POSIX_SPAWN_SETSIGDEF
            if (detached)
                flags |= (short)(Mac ? 0x400 : 0x80); // POSIX_SPAWN_SETSID
            posix_spawnattr_setflags(attributes, flags);
            int child;
            nint memory = 0;
            byte** environment = envp != null ? envp : EnvironNow(out memory);
            int error = posix_spawn(&child, path, actions, attributes, argv, environment);
            if (envp == null)
                NativeMemory.Free((void*)memory);
            posix_spawn_file_actions_destroy(actions);
            posix_spawnattr_destroy(attributes);
            pid = error == 0 ? child : 0;
            return error;
        }
    }

    // .NET's environment as a C array; memory is the block to free.
    static byte** EnvironNow(out nint memory)
    {
        var list = new System.Collections.Generic.List<string>();
        foreach (System.Collections.DictionaryEntry e in global::System.Environment.GetEnvironmentVariables())
            list.Add((string)e.Key + "=" + (string?)e.Value);
        nuint bytes = (nuint)((list.Count + 1) * sizeof(nint));
        foreach (string s in list)
            bytes += (nuint)Utf8Size(s);
        unsafe
        {
            // SAFETY: the block holds what's counted above.
            byte* block = (byte*)NativeMemory.AllocZeroed(bytes);
            byte** envp = (byte**)block;
            byte* text = (byte*)(envp + list.Count + 1);
            for (int i = 0; i < list.Count; i++)
            {
                envp[i] = text;
                text = PutC(list[i], text);
            }
            memory = (nint)block;
            return envp;
        }
    }
#endif

    // Windows: win/runtime.c's ZeroSpawn takes the command line, an
    // environment block ("NAME=value\0...\0\0"), all UTF-8.
    static int StartWindows(in Request request, out int pid, out int exitFd, out int windowsError)
    {
        pid = 0;
        exitFd = -1;
        windowsError = 0;
        string commandLine = request.CommandLine ?? "";
        string? block = null;
        if (request.Environment != null)
        {
            var builder = new global::System.Text.StringBuilder();
            foreach (string entry in request.Environment)
            {
                builder.Append(entry);
                builder.Append('\0');
            }
            builder.Append('\0');
            block = builder.ToString();
        }
        nuint bytes = (nuint)(Utf8Size(commandLine) + Utf8Size(block) + Utf8Size(request.WorkingDirectory));
        unsafe
        {
            // SAFETY: the block holds what's counted above, freed below.
            byte* memory = (byte*)NativeMemory.AllocZeroed(bytes);
            byte* text = memory;
            byte* line = text;
            text = PutC(commandLine, text);
            byte* environment = null;
            if (block != null)
            {
                environment = text;
                text = PutC(block, text);
            }
            byte* directory = null;
            if (request.WorkingDirectory != null)
            {
                directory = text;
                text = PutC(request.WorkingDirectory, text);
            }
            int* stdio = stackalloc int[3];
            stdio[0] = request.Input;
            stdio[1] = request.Output;
            stdio[2] = request.Error;
            int handle, error = 0;
            int flags = (request.Detached ? 1 : 0) | (request.NoWindow ? 2 : 0);
            int result = ZeroSpawn(line, environment, directory, stdio, flags, &handle, &error);
            NativeMemory.Free(memory);
            if (result < 0)
            {
                windowsError = error;
                return Errno;
            }
            pid = result;
            exitFd = handle;
            return 0;
        }
    }

    // The environment the program started with, as "NAME=value" strings.
    internal static string[] CurrentEnvironment()
    {
#if ZERO_DOTNET
        var list = new System.Collections.Generic.List<string>();
        foreach (System.Collections.DictionaryEntry e in global::System.Environment.GetEnvironmentVariables())
            list.Add((string)e.Key + "=" + (string?)e.Value);
        return list.ToArray();
#else
        unsafe
        {
            // SAFETY: a null-terminated array of C strings, the system's.
            byte** environ = ZeroEnviron();
            int count = 0;
            if (environ != null)
                while (environ[count] != null)
                    count++;
            string[] result = new string[count];
            for (int i = 0; i < count; i++)
                result[i] = FileSystem.ToString(new ReadOnlySpan<byte>(environ[i], FileSystem.Length(environ[i])));
            return result;
        }
#endif
    }

    // Finds a program the way .NET does on Unix: a path is taken as it is;
    // a bare name is looked for next to this program, in the current
    // directory, then in each directory of PATH. Null if it isn't anywhere.
    internal static string? Resolve(string fileName)
    {
        if (fileName.Length == 0)
            return null;
        if (fileName.IndexOf('/') >= 0)
        {
            // Relative to this program's directory, not the child's
            // WorkingDirectory, which execve would look in after chdir.
            if (fileName[0] == '/')
                return fileName;
            string current = Directory.GetCurrentDirectory();
            return current.Length == 0 ? fileName : current + "/" + fileName;
        }
        string? self = global::System.Environment.ProcessPath;
        if (self != null)
        {
            int slash = self.LastIndexOf('/');
            if (slash >= 0 && IsFile(self.Substring(0, slash + 1) + fileName, executable: false))
                return self.Substring(0, slash + 1) + fileName;
        }
        if (IsFile(fileName, executable: false))
        {
            string here = Directory.GetCurrentDirectory();
            return here.Length == 0 ? fileName : here + "/" + fileName;
        }
        string? paths = global::System.Environment.GetEnvironmentVariable("PATH");
        if (paths == null)
            return null;
        int start = 0;
        while (start <= paths.Length)
        {
            int end = start;
            while (end < paths.Length && paths[end] != ':')
                end++;
            string folder = end == start ? "." : paths.Substring(start, end - start);
            string candidate = folder[folder.Length - 1] == '/' ? folder + fileName : folder + "/" + fileName;
            if (IsFile(candidate, executable: true))
                return candidate;
            start = end + 1;
        }
        return null;
    }

    static bool IsFile(string path, bool executable)
    {
        if (File.GetInfo(path, out FileStatus info) != FileError.None || info.IsDirectory)
            return false;
        if (!executable)
            return true;
        unsafe
        {
            // SAFETY: a C string on this stack, of the room counted.
            int room = FileSystem.PathRoom(path);
            byte* c = stackalloc byte[room];
            if (FileSystem.ToC(path, new Span<byte>(c, room)) < 0)
                return false;
            return access(c, X_OK) == 0;
        }
    }

    // ---- waiting and signals --------------------------------------------------

    // Whether the child has ended, and if so its status, as Process
    // reports it: the exit code, or the signal that killed it (code 128 + n).
    // The child is reaped then, and exitFd closed.
    internal static bool TryReap(int pid, ref int exitFd, out int exitCode, out int signalNumber)
    {
        exitCode = 0;
        signalNumber = 0;
        unsafe
        {
            // SAFETY: an int on this stack.
            if (Windows)
            {
                int code;
                int state = ZeroExitCode(exitFd, &code);
                if (state == 0)
                    return false;
                exitCode = state < 0 ? -1 : code;
                // Taken out first: two threads that both see the end (one in
                // WaitForExit, one asking HasExited) close it once.
                Close(Interlocked.Exchange(ref exitFd, -1));
                return true;
            }
            int status;
            int got;
            do
                got = waitpid(pid, &status, WNOHANG);
            while (got < 0 && Errno == EINTR);
            if (got == 0)
                return false;
            if (got < 0)
                exitCode = -1; // reaped already, or not ours (ECHILD)
            else if ((status & 0x7F) == 0)
                exitCode = (status >> 8) & 0xFF;
            else
            {
                signalNumber = status & 0x7F;
                exitCode = 128 + signalNumber;
            }
            Close(Interlocked.Exchange(ref exitFd, -1));
            return true;
        }
    }

    // Waits for the child to end: true once it has (reaped by handle.Poll),
    // false at the deadline or when the token is canceled.
    internal static bool WaitForExit(Microsoft.Win32.SafeHandles.SafeProcessHandle handle, long deadline, CancellationToken token)
    {
        for (int nap = 1; ; nap = nap < 50 ? nap * 2 : 50)
        {
            if (handle.Poll() != null)
                return true;
            if (token.IsCancellationRequested)
                return false;
            int exitFd = handle.ExitFd;
            if (exitFd >= 0)
            {
                // A pidfd or a Windows process handle: poll says when.
                if (Wait(exitFd, POLLIN, deadline, token) < 0)
                    return handle.Poll() != null;
                continue;
            }
            // Nothing to wait on (macOS, an old Linux): look again soon.
            long sleep = nap;
            if (deadline != 0)
            {
                int left = Fiber.MillisecondsUntil(deadline);
                if (left == 0)
                    return false;
                if (left < sleep)
                    sleep = left;
            }
            if (!Fiber.Sleep(sleep, token))
                return handle.Poll() != null;
        }
    }

    // Sends a signal: Linux's number, or the system's own if native (Windows:
    // any kills); 0, or errno.
    internal static int Signal(int pid, int exitFd, int signal, bool native = false)
    {
        unsafe
        {
            // SAFETY: plain numbers.
            if (Windows)
                return ZeroTerminate(exitFd, -1) == 0 ? 0 : Errno; // as .NET's Kill there
            return kill(pid, native ? signal : ToNative(signal)) == 0 ? 0 : Errno;
        }
    }

    // Linux's signal numbers to macOS's, where they differ.
    static int ToNative(int linuxSignal)
    {
        if (!Mac)
            return linuxSignal;
        return linuxSignal switch
        {
            17 => 20,   // SIGCHLD
            18 => 19,   // SIGCONT
            19 => 17,   // SIGSTOP
            20 => 18,   // SIGTSTP
            _ => linuxSignal,
        };
    }

    // The other way, for a signal waitpid reported.
    internal static int ToLinux(int nativeSignal) => Mac ? ToNative(nativeSignal) : nativeSignal;

    internal static int SigKill => SIGKILL;
    internal static int SigTerm => SIGTERM;

    internal static bool IsBrokenPipe(int e) => e == 32;
    internal static bool NotFound(int e) => e == ENOENT;
}
