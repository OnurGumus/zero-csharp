// Win32Exception, as .NET has it: what Process.Start throws when the system
// won't start the program (not found, not allowed). NativeErrorCode is the
// system's error number (errno on Linux and macOS).

namespace System.ComponentModel;

/// <summary>A system call failed: NativeErrorCode says why.</summary>
public class Win32Exception : Exception
{
    /// <summary>An exception for the error number, with the message given.</summary>
    public Win32Exception(int error, string message) : base(message) => NativeErrorCode = error;

    /// <summary>The system's error number.</summary>
    public int NativeErrorCode { get; }

    /// <summary>The system's error number, as .NET's ExternalException has it.</summary>
    public int ErrorCode => NativeErrorCode;
}
