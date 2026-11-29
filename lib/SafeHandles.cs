// SafeFileHandle and SafeProcessHandle, as .NET 11 has them for starting
// programs: a pipe's two ends (SafeFileHandle.CreateAnonymousPipe), the null
// device (File.OpenNullHandle), and a started program you can wait for,
// signal and kill without a Process object.
//
//   SafeFileHandle.CreateAnonymousPipe(out var read, out var write);
//   var producer = new ProcessStartInfo("ls") { StandardOutputHandle = write };
//   var consumer = new ProcessStartInfo("wc", new[] { "-l" }) { StandardInputHandle = read };
//   using var first = SafeProcessHandle.Start(producer);
//   using var second = SafeProcessHandle.Start(consumer);
//   write.Dispose(); read.Dispose();   // the children have their own copies
//   second.WaitForExit();
//
// What differs from .NET:
// - These aren't SafeHandles (zero mode has no finalizers to close them):
//   dispose them. Neither has DangerousAddRef or SetHandleAsInvalid.
// - SafeProcessHandle.Open and TryOpen aren't here: a program can only wait
//   for its own children. StartSuspended and Resume aren't either.
// - On Windows the only signal is SIGKILL (Kill), as in .NET.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Win32.SafeHandles;

/// <summary>
/// An open file, pipe end or device, as the system numbers it: what
/// <see cref="ProcessStartInfo"/>'s StandardInputHandle, StandardOutputHandle and
/// StandardErrorHandle take.
/// </summary>
public sealed class SafeFileHandle : IDisposable
{
    int _fd;
    readonly bool _owns;

    /// <summary>An invalid handle.</summary>
    public SafeFileHandle() => _fd = -1;

    /// <summary>
    /// A handle for a number the system gave (a file descriptor; on Windows one of
    /// lib's own pipe or file numbers). ownsHandle closes it when this is disposed.
    /// </summary>
    public SafeFileHandle(nint preexistingHandle, bool ownsHandle)
    {
        _fd = (int)preexistingHandle;
        _owns = ownsHandle;
    }

    internal SafeFileHandle(int fd) : this(fd, true) { }

    /// <summary>Whether this names nothing.</summary>
    public bool IsInvalid => _fd < 0;

    /// <summary>Whether it was disposed.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>The number, which stays the handle's: don't close it.</summary>
    public nint DangerousGetHandle() => _fd;

    internal int Fd => IsClosed ? -1 : _fd;

    /// <summary>
    /// A new pipe: what's written to writeHandle can be read from readHandle. The
    /// program keeps both to itself; a child gets an end only as one of its
    /// standard streams. asyncRead and asyncWrite change nothing here: every pipe
    /// read and write lets the other fibers run.
    /// </summary>
    public static void CreateAnonymousPipe(out SafeFileHandle readHandle, out SafeFileHandle writeHandle, bool asyncRead = false, bool asyncWrite = false)
    {
        if (!ProcessNative.Supported)
            throw new PlatformNotSupportedException("Pipes need Linux, macOS, Android or Windows.");
        int error = ProcessNative.CreatePipe(out int read, out int write);
        if (error != 0)
            throw new System.IO.IOException("CreateAnonymousPipe: the system made no pipe (errno " + error.ToString() + ")");
        readHandle = new SafeFileHandle(read);
        writeHandle = new SafeFileHandle(write);
    }

    /// <summary>Closes it, if it was its own.</summary>
    public void Close() => Dispose();

    /// <summary>Closes it, if it was its own.</summary>
    public void Dispose()
    {
        if (IsClosed)
            return;
        IsClosed = true;
        if (_owns)
            ProcessNative.Close(_fd);
    }
}

/// <summary>
/// A started program: its id, and waiting for it, signaling and killing it. Process
/// has one (Process.SafeHandle); SafeProcessHandle.Start makes one without a Process,
/// for programs whose standard streams are handles of your choosing.
/// </summary>
public sealed class SafeProcessHandle : IDisposable
{
    int _pid;
    int _exitFd = -1;           // a pidfd or a Windows process number; -1: none (or reaped)
    ProcessExitStatus? _status;
    bool _killed;               // by a timeout or a canceled token: the status says Canceled
    bool _disposed;

    /// <summary>An invalid handle.</summary>
    public SafeProcessHandle() { }

    internal SafeProcessHandle(int pid, int exitFd)
    {
        _pid = pid;
        _exitFd = exitFd;
    }

    /// <summary>Whether this names no program.</summary>
    public bool IsInvalid => _pid <= 0;

    /// <summary>The program's id, which the system may give another program once it has ended and been waited for.</summary>
    public int ProcessId => _pid;

    /// <summary>
    /// Starts the program startInfo describes. Its standard streams are the
    /// program's own, or the handles given (StandardInputHandle...): Redirect*
    /// needs Process.Start. The handles given can be disposed once it has started.
    /// </summary>
    public static SafeProcessHandle Start(ProcessStartInfo startInfo)
    {
        if (startInfo == null)
            throw new ArgumentNullException(nameof(startInfo));
        Process.ThrowIfRedirected(startInfo);
        return Process.StartChild(startInfo, false, out _, out _, out _);
    }

    // The status once it's known: reaped now if it has ended.
    internal ProcessExitStatus? Poll()
    {
        if (_status == null && _pid > 0 && ProcessNative.TryReap(_pid, ref _exitFd, out int code, out int signal))
            _status = MakeStatus(code, signal);
        return _status;
    }

    internal bool HasExited => Poll() != null;

    // signal: the system's own number, or 0.
    ProcessExitStatus MakeStatus(int code, int signal)
        => new ProcessExitStatus(code, _killed, signal == 0 ? null : ToPosixSignal(signal));

    // Waits until it ends, the deadline (Clock.Monotonic; 0: none) or the
    // token: the status, or null.
    internal ProcessExitStatus? Wait(long deadline, CancellationToken token)
    {
        if (Poll() is ProcessExitStatus done)
            return done;
        if (_pid <= 0)
            throw new InvalidOperationException("No process is associated with this object.");
        // Another fiber may have reaped it meanwhile (HasExited, ExitCode,
        // Kill): its status stands, not this wait's ECHILD.
        if (ProcessNative.WaitForExit(_pid, ref _exitFd, deadline, token, out int code, out int signal))
            _status ??= MakeStatus(code, signal);
        return _status;
    }

    internal ProcessExitStatus WaitOrKill(long deadline, CancellationToken token)
    {
        if (Wait(deadline, token) is ProcessExitStatus done)
            return done;
        _killed = true;
        Kill();
        return Wait(0, default)!;
    }

    /// <summary>Waits until the program has ended: how.</summary>
    public ProcessExitStatus WaitForExit() => Wait(0, default)!;

    /// <summary>Waits at most timeout for it to end: true and how, or false if it's still running.</summary>
    public bool TryWaitForExit(TimeSpan timeout, out ProcessExitStatus exitStatus)
    {
        exitStatus = Wait(Process.Deadline(timeout), default)!;
        return exitStatus != null;
    }

    /// <summary>
    /// Waits at most timeout for it to end, and kills it then: how it ended, with
    /// Canceled true if it was killed.
    /// </summary>
    public ProcessExitStatus WaitForExitOrKillOnTimeout(TimeSpan timeout) => WaitOrKill(Process.Deadline(timeout), default);

    /// <summary>Waits until it has ended; canceled (without killing it) if the token is first.</summary>
    public Task<ProcessExitStatus> WaitForExitAsync(CancellationToken cancellationToken = default)
        => Process.RunOnFiber(this, cancellationToken, static (h, token) => h.Wait(0, token) ?? throw new OperationCanceledException(token));

    /// <summary>Waits until it has ended, killing it if the token is canceled first (Canceled is true then).</summary>
    public Task<ProcessExitStatus> WaitForExitOrKillOnCancellationAsync(CancellationToken cancellationToken)
        => Process.RunOnFiber(this, default, (h, _) => h.WaitOrKill(0, cancellationToken));

    /// <summary>Kills it (SIGKILL); nothing if it has ended.</summary>
    public void Kill()
    {
        if (Poll() != null || _pid <= 0)
            return;
        ProcessNative.Signal(_pid, _exitFd, ProcessNative.SigKill);
    }

    /// <summary>
    /// Sends it a signal: false if it has ended. On Windows only SIGKILL, which
    /// kills it.
    /// </summary>
    public bool Signal(PosixSignal signal)
    {
        if (Poll() != null || _pid <= 0)
            return false;
        // A named signal is Linux's number, which ProcessNative maps to
        // macOS's; a positive value is the system's own and goes as it is.
        bool native = (int)signal > 0;
        int number = native ? (int)signal : ToLinuxNumber(signal);
        if (ProcessNative.Windows && (native || number != ProcessNative.SigKill))
            throw new PlatformNotSupportedException("Windows has only SIGKILL.");
        return ProcessNative.Signal(_pid, _exitFd, number, native) == 0;
    }

    internal void MarkKilled() => _killed = true;

    // .NET's PosixSignal names are negative; a positive one is a raw number.
    static int ToLinuxNumber(PosixSignal signal) => signal switch
    {
        PosixSignal.SIGHUP => 1,
        PosixSignal.SIGINT => 2,
        PosixSignal.SIGQUIT => 3,
        PosixSignal.SIGTERM => 15,
        PosixSignal.SIGCHLD => 17,
        PosixSignal.SIGCONT => 18,
        PosixSignal.SIGWINCH => 28,
        PosixSignal.SIGTTIN => 21,
        PosixSignal.SIGTTOU => 22,
        PosixSignal.SIGTSTP => 20,
        PosixSignal.SIGKILL => 9,
        _ => throw new ArgumentOutOfRangeException(nameof(signal)),
    };

    // The system's number to a name; one without a name stays the system's own.
    static PosixSignal ToPosixSignal(int native) => ProcessNative.ToLinux(native) switch
    {
        1 => PosixSignal.SIGHUP,
        2 => PosixSignal.SIGINT,
        3 => PosixSignal.SIGQUIT,
        15 => PosixSignal.SIGTERM,
        17 => PosixSignal.SIGCHLD,
        18 => PosixSignal.SIGCONT,
        28 => PosixSignal.SIGWINCH,
        21 => PosixSignal.SIGTTIN,
        22 => PosixSignal.SIGTTOU,
        20 => PosixSignal.SIGTSTP,
        9 => PosixSignal.SIGKILL,
        _ => (PosixSignal)native,
    };

    /// <summary>
    /// Lets go of the program without waiting for it or killing it. (Until it
    /// has been waited for, a Unix program that has ended stays listed as a zombie.)
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Poll();
        if (_exitFd >= 0)
        {
            ProcessNative.Close(_exitFd);
            _exitFd = -1;
        }
    }
}
