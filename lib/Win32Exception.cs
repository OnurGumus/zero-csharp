// Win32Exception, as .NET has it: what Process.Start throws when the system
// won't start the program (not found, not allowed). NativeErrorCode is the
// system's error number (errno on Linux and macOS).

namespace System.ComponentModel;

/// <summary>A system call failed: NativeErrorCode says why.</summary>
public class Win32Exception : System.Runtime.InteropServices.ExternalException
{
    /// <summary>An exception for the error number, with the message given.</summary>
    public Win32Exception(int error, string message) : base(message, error) { }

    /// <summary>The system's error number.</summary>
    public int NativeErrorCode => base.ErrorCode;
}
