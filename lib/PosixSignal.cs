// PosixSignal, as .NET has it: the signals SafeProcessHandle.Signal sends and
// ProcessExitStatus.Signal reports. The names are negative numbers that stand
// for the system's own (which differ between Linux and macOS); a positive
// value is a raw signal number, as in .NET.

namespace System.Runtime.InteropServices;

/// <summary>A POSIX signal, by name; a positive value is the system's own number.</summary>
public enum PosixSignal
{
    /// <summary>The terminal went away.</summary>
    SIGHUP = -1,
    /// <summary>Ctrl+C.</summary>
    SIGINT = -2,
    /// <summary>Ctrl+\.</summary>
    SIGQUIT = -3,
    /// <summary>Asked to end.</summary>
    SIGTERM = -4,
    /// <summary>A child process ended or stopped.</summary>
    SIGCHLD = -5,
    /// <summary>Carry on after a stop.</summary>
    SIGCONT = -6,
    /// <summary>The terminal's size changed.</summary>
    SIGWINCH = -7,
    /// <summary>A background process read from the terminal.</summary>
    SIGTTIN = -8,
    /// <summary>A background process wrote to the terminal.</summary>
    SIGTTOU = -9,
    /// <summary>Ctrl+Z.</summary>
    SIGTSTP = -10,
    /// <summary>Killed: can't be caught.</summary>
    SIGKILL = -11,
}
