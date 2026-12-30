// Environment.CurrentDirectory also needs these without lib/.
#nullable enable annotations
namespace System.IO;

/// <summary>The data in a stream has an invalid format.</summary>
public sealed class InvalidDataException : SystemException
{
    public InvalidDataException() : base("Found invalid data while decoding.") { }
    public InvalidDataException(string? message) : base(message) { }
    public InvalidDataException(string? message, Exception? innerException) : base(message, innerException) { }
}

/// <summary>An input or output failure. Thrown, it ends the program with its message, unless a Catch.Run is waiting for it.</summary>
public class IOException : SystemException
{
    /// <summary>An IOException with the default message.</summary>
    public IOException() : base("IOException") { }
    /// <summary>An IOException with this message.</summary>
    public IOException(string message) : base(message) { }
    /// <summary>An I/O error with the exception that caused it.</summary>
    public IOException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>A directory on the way to a file that isn't there.</summary>
public class DirectoryNotFoundException : IOException
{
    /// <summary>A DirectoryNotFoundException with the default message.</summary>
    public DirectoryNotFoundException() : base("Attempted to access a path that is not on the disk.") { }
    /// <summary>A DirectoryNotFoundException with this message.</summary>
    public DirectoryNotFoundException(string message) : base(message) { }
}

/// <summary>A path, or a name in it, longer than the system takes.</summary>
public class PathTooLongException : IOException
{
    /// <summary>A PathTooLongException with the default message.</summary>
    public PathTooLongException() : base("The specified file name or path is too long, or a component of the specified path is too long.") { }
    /// <summary>A PathTooLongException with this message.</summary>
    public PathTooLongException(string message) : base(message) { }
}
