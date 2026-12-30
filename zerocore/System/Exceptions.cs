// RhpThrowEx (Runtime/RuntimeExports.cs) transfers control to the
// innermost recovery point on this thread. The SDK generates one for
// each supported protected region. Catch.Run also installs one. With
// no recovery point the program prints the error and stops.
//
// The C# compiler also needs these types for code it generates:
// - each C# 14 `extension(...)` block gets a hidden type whose method bodies
//   are `throw new NotSupportedException()` (never called);
// - a `switch` on a C# 15 union throws InvalidOperationException for a value
//   that matches no case, such as `default(Result)`.
//
// Without reflection there's no type name to print, so each type here passes
// its own name as the message when none is given.

#nullable enable annotations
namespace System
{
    public class Exception
    {
        private readonly string? _message;

        // Runtime/Catch.cs initializes the shared out-of-memory and interrupt
        // exceptions without constructors. Keep this readonly: ILC preinitializes
        // no object with a reference field that isn't.
        internal static ref string? MessageOf(Exception exception)
            => ref System.Runtime.CompilerServices.Unsafe.AsRef(in exception._message);
        private readonly Exception? _innerException;

        public Exception() : this("Exception") { }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public Exception(string? message)
        {
            _message = message;
            if (System.Runtime.ExceptionTrace.Supported)
                System.Runtime.ExceptionTrace.Initialize(this);
        }

        // The exception this one wraps, as .NET's: lib's XmlSerializer, for
        // one, throws InvalidOperationException around what went wrong.
        public Exception(string? message, Exception? innerException)
            : this(message)
        {
            _innerException = innerException;
        }

        public virtual string Message => _message ?? "Exception";

        public Exception? InnerException => _innerException;

        /// <summary>
        /// The first caught throw's image offsets, "at +0x...", or null before
        /// a throw or when crash tracing is off or unavailable on this target.
        /// Unlike .NET, method names and source lines require an external map.
        /// Each read makes a string in the current object allocator.
        /// </summary>
        public string? StackTrace => System.Runtime.ExceptionTrace.Supported
            ? System.Runtime.ExceptionTrace.Format(this) : null;
    }

    public class SystemException : Exception
    {
        public SystemException() : base("System error.") { }
        public SystemException(string? message) : base(message) { }
        public SystemException(string? message, Exception? innerException) : base(message, innerException) { }
    }

    public class InvalidOperationException : SystemException
    {
        public InvalidOperationException() : base("InvalidOperationException") { }
        public InvalidOperationException(string? message) : base(message) { }
        public InvalidOperationException(string? message, Exception? innerException) : base(message, innerException) { }
    }

    public class NotSupportedException : SystemException
    {
        public NotSupportedException() : base("NotSupportedException") { }
        public NotSupportedException(string? message) : base(message) { }
    }

    // An atomic operation on a variable whose alignment the target cannot support.
    public class DataMisalignedException : SystemException
    {
        internal const string DefaultMessage = "A datatype misalignment was detected in a load or store instruction.";
        public DataMisalignedException() : base(DefaultMessage) { }
        public DataMisalignedException(string? message) : base(message) { }
    }

    public class PlatformNotSupportedException : NotSupportedException
    {
        public PlatformNotSupportedException() : base("Operation is not supported on this platform.") { }
        public PlatformNotSupportedException(string? message) : base(message) { }
    }

    // A file or directory the program may not use (File.ReadAllText on a
    // directory, or without permission).
    public class UnauthorizedAccessException : SystemException
    {
        public UnauthorizedAccessException() : base("Attempted to perform an unauthorized operation.") { }
        public UnauthorizedAccessException(string? message) : base(message) { }
    }

    // Thrown into a Catch.Run when memory runs out (Runtime/Catch.cs). With
    // no Catch.Run waiting, running out ends the program, as it always did.
    public class OutOfMemoryException : SystemException
    {
        internal const string DefaultMessage = "Insufficient memory to continue the execution of the program.";

        public OutOfMemoryException() : base(DefaultMessage) { }
        public OutOfMemoryException(string? message) : base(message) { }
    }

    public class TimeoutException : SystemException
    {
        public TimeoutException() : base("The operation has timed out.") { }
        public TimeoutException(string? message) : base(message) { }
    }

    public class NotImplementedException : SystemException
    {
        public NotImplementedException() : base("NotImplementedException") { }
        public NotImplementedException(string? message) : base(message) { }
    }

    public class ObjectDisposedException : InvalidOperationException
    {
        // .NET's message: the object's name on a line of its own, when there is one.
        public ObjectDisposedException(string objectName)
            : base(string.IsNullOrEmpty(objectName) ? "Cannot access a disposed object."
                : "Cannot access a disposed object." + Environment.NewLine + "Object name: '" + objectName + "'.") { }
        public ObjectDisposedException(string? objectName, string message) : base(message) { }
    }

    public class ArgumentException : SystemException
    {
        public ArgumentException() : base("Value does not fall within the expected range.") { }
        public ArgumentException(string? message) : base(message) { }
        public ArgumentException(string message, string? paramName)
            : base(paramName == null ? message : message + " (Parameter '" + paramName + "')")
        {
        }

        // The name its message ends its first line with, as every one made
        // with a name does (" (Parameter 'x')"), and zerocore's own checks
        // (ThrowHelpers.Fail) too. Read only when asked, not kept in a field:
        // a program that never asks doesn't carry the reading (2.4 KB on the
        // C64), and the constructors stay as small as they were (storing the
        // name cost SmallCatches 75 bytes of C64 code, past its heap margin).
        // Unlike .NET, an exception made with no name and a message that
        // ends in " (Parameter 'x')" answers x; and a message of its own
        // with that mark before the real one answers that name.
        public virtual string? ParamName => NameInMessage(Message);

        // Names read from messages, each made once where nothing frees it:
        // the exception can outlive the scope ParamName is read in. zerocore's
        // messages name a few dozen parameters at most; past 32 names one is
        // made in the reader's scope, freed with it, so a loop that reads
        // ParamName in a scope of its own doesn't grow the heap. A list in a
        // field that starts null, not an array: an array would give
        // ArgumentException a static constructor that runs at startup in
        // every program.
        private sealed class NameRead
        {
            internal string Name = null!;
            internal NameRead? Next;
        }

        private static NameRead? s_namesRead;

        // The x of the " (Parameter 'x')" .NET puts at the end of the message,
        // or before "\nActual value was ..." (ArgumentOutOfRangeException);
        // null without one. From that end, so a name with "')" in it (an
        // expression: items["')"]) reads back whole; a name with
        // " (Parameter '" in it doesn't.
        private static string? NameInMessage(string message)
        {
            const string Mark = " (Parameter '";
            if (message == null)
                return null;
            int end = message.Length;
            // Before "\nActual value was ": the last one that follows a mark
            // (the value's own text may hold the words too).
            while (!ClosesMark(message, end))
            {
                end = end == 0 ? -1 : message.LastIndexOf("\nActual value was ", end - 1, StringComparison.Ordinal);
                if (end < 0)
                    return null;
            }
            // The mark's last quote is at end - 3 for an empty name.
            int start = end < 3 ? -1 : message.LastIndexOf(Mark, end - 3, StringComparison.Ordinal);
            if (start < 0)
                return null;
            start += Mark.Length;
            int length = end - 2 - start;
            int count = 0;
            for (NameRead? read = s_namesRead; read != null; read = read.Next, count++)
                if (read.Name.Length == length && SameAt(message, start, read.Name))
                    return read.Name;
            if (count >= 32)
                return message.Substring(start, length);
            using (System.Runtime.ObjectAllocator.Lasting())
            {
                string name = message.Substring(start, length);
                s_namesRead = new NameRead { Name = name, Next = s_namesRead };
                return name;
            }
        }

        // Does "')" end the text just before end?
        private static bool ClosesMark(string text, int end)
            => end >= 2 && text[end - 2] == '\'' && text[end - 1] == ')';

        private static bool SameAt(string text, int start, string part)
        {
            for (int i = 0; i < part.Length; i++)
                if (text[start + i] != part[i])
                    return false;
            return true;
        }

        public static void ThrowIfNullOrEmpty([System.Diagnostics.CodeAnalysis.NotNull] string? argument, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(argument))] string? paramName = null)
        {
            if (argument == null)
                throw new ArgumentNullException(paramName);
            if (argument.Length == 0)
                throw new ArgumentException("The value cannot be an empty string.", paramName);
        }
    }

    public class ArgumentNullException : ArgumentException
    {
        public ArgumentNullException() : base("Value cannot be null.") { }
        public ArgumentNullException(string? paramName) : base("Value cannot be null.", paramName) { }
        public ArgumentNullException(string? paramName, string message) : base(message, paramName) { }

        public static void ThrowIfNull([System.Diagnostics.CodeAnalysis.NotNull] object? argument, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(argument))] string? paramName = null)
        {
            if (argument == null)
                throw new ArgumentNullException(paramName);
        }
    }

    // The checks .NET writes with ArgumentOutOfRangeException.ThrowIfNegative
    // and its siblings, with their exact messages, actual value included.
    // Only with a Catch.Run, the one way to read a message, is the message
    // made: otherwise the program ends with the short line, as
    // ThrowHelpers.Fail does. So a program pays for the messages only if it
    // calls a method that checks this way.
    internal static class RangeFailure
    {
        internal static void Negative(string? paramName, long value)
            => Fail(paramName, value, "') must be a non-negative value.", null);

        internal static void GreaterThan(string? paramName, long value, long other)
            => Fail(paramName, value, "') must be less than or equal to '", other.ToString());

        // Compared as uint, as .NET's ToCharArray does: ActualValue is a uint.
        internal static void GreaterThan(string? paramName, uint value, uint other)
            => Fail(paramName, value, "') must be less than or equal to '", other.ToString(), true);

        internal static void GreaterThanOrEqual(string? paramName, long value, long other)
            => Fail(paramName, value, "') must be less than '", other.ToString());

        internal static void LessThan(string? paramName, long value, long other)
            => Fail(paramName, value, "') must be greater than or equal to '", other.ToString());

        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        private static void Fail(string? paramName, long value, string rule, string? other, bool unsigned = false)
        {
            bool catching;
            unsafe { catching = System.Runtime.CatchFrames.s_throw != null; } // SAFETY: only compared with null
            if (catching)
            {
                string message = paramName + " ('" + value.ToString() + rule + (other == null ? "" : other + "'.");
                // Boxed as .NET's arguments are: ints, or a uint where the
                // check compares as one.
                object actual = unsigned ? (uint)value : (int)value;
                throw new ArgumentOutOfRangeException(paramName, actual, message);
            }
            Environment.FailFast("Specified argument was out of the range of valid values.");
        }
    }

    // Wrong arguments a caller may pass on from outside (a visitor's text, a
    // packet cut short), so that Catch.Run can go on after them. As in
    // RangeFailure, a program without a Catch.Run stops with the short line
    // and doesn't carry the exceptions (some 3 KB on the C64). An interrupt
    // or signal handler must not allocate: there ThrowHelpers.Fail throws an
    // exception made beforehand, if anything can catch it, or stops.
    internal static class ArgumentFailure
    {
        // Can a Catch.Run get an exception made here? Ask s_throw != null
        // first, in the method that makes it: only then does the compiler
        // leave the exception out of a program without a Catch.Run.
        internal static bool MayAllocate => !System.Runtime.CatchFrames.InHandler();

        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        internal static void Null(string paramName)
        {
            bool caught;
            unsafe { caught = System.Runtime.CatchFrames.s_throw != null; } // SAFETY: only compared with null
            if (caught && MayAllocate)
                throw new ArgumentNullException(paramName);
            Stop(Internal.Runtime.CompilerHelpers.RuntimeFailure.ArgumentNull, "ArgumentNullException");
        }

        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        internal static void OutOfRange(string paramName)
        {
            bool caught;
            unsafe { caught = System.Runtime.CatchFrames.s_throw != null; } // SAFETY: only compared with null
            if (caught && MayAllocate)
                throw new ArgumentOutOfRangeException(paramName);
            Stop(Internal.Runtime.CompilerHelpers.RuntimeFailure.ArgumentOutOfRange, "ArgumentOutOfRangeException");
        }

        // Where no exception can be made: an interrupt handler's own Catch.Run
        // still gets one of the reserved ones.
        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        internal static void Stop(Internal.Runtime.CompilerHelpers.RuntimeFailure failure, string line) => Internal.Runtime.CompilerHelpers.ThrowHelpers.Fail(failure, line);
    }

    public class ArgumentOutOfRangeException : ArgumentException
    {
        public ArgumentOutOfRangeException() : base("Specified argument was out of the range of valid values.") { }
        public ArgumentOutOfRangeException(string? paramName) : base("Specified argument was out of the range of valid values.", paramName) { }
        public ArgumentOutOfRangeException(string? paramName, string message) : base(message, paramName) { }

        // .NET's message with the value that was out of range on a line of its own.
        public ArgumentOutOfRangeException(string? paramName, object actualValue, string message)
            : base((paramName == null ? message : message + " (Parameter '" + paramName + "')")
                + (actualValue == null ? "" : "\nActual value was " + actualValue.ToString() + "."))
        {
            _actualValue = actualValue;
        }

        private readonly object? _actualValue;

        public virtual object? ActualValue => _actualValue;

        // .NET's checks (generic over INumberBase there), for the integer types.
        public static void ThrowIfNegative(int value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(paramName, value, paramName + " ('" + value.ToString() + "') must be a non-negative value.");
        }

        public static void ThrowIfNegative(long value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(paramName, value, paramName + " ('" + value.ToString() + "') must be a non-negative value.");
        }

        public static void ThrowIfNegative(nint value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(paramName, value, paramName + " ('" + value.ToString() + "') must be a non-negative value.");
        }

        public static void ThrowIfNegativeOrZero(int value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(paramName, value, paramName + " ('" + value.ToString() + "') must be a non-negative and non-zero value.");
        }

        public static void ThrowIfNotEqual(int value, int other, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            if (value != other) throw new ArgumentOutOfRangeException(paramName, value, paramName + " ('" + value.ToString() + "') must be equal to '" + other.ToString() + "'.");
        }

        public static void ThrowIfGreaterThan(int value, int other, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            if (value > other) throw new ArgumentOutOfRangeException(paramName, value, paramName + " ('" + value.ToString() + "') must be less than or equal to '" + other.ToString() + "'.");
        }

        public static void ThrowIfLessThan(int value, int other, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            if (value < other) throw new ArgumentOutOfRangeException(paramName, value, paramName + " ('" + value.ToString() + "') must be greater than or equal to '" + other.ToString() + "'.");
        }

        public static void ThrowIfLessThan(nint value, nint other, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            if (value < other) throw new ArgumentOutOfRangeException(paramName, value, paramName + " ('" + value.ToString() + "') must be greater than or equal to '" + other.ToString() + "'.");
        }
    }

    // What `throw null` throws, and a call through a null reference the
    // compiler checks. A null dereference it leaves to the processor is
    // still a crash.
    public class NullReferenceException : SystemException
    {
        public NullReferenceException() : base("Object reference not set to an instance of an object.") { }
        public NullReferenceException(string? message) : base(message) { }
    }

    public class IndexOutOfRangeException : SystemException
    {
        public IndexOutOfRangeException() : base("Index was outside the bounds of the array.") { }
        public IndexOutOfRangeException(string? message) : base(message) { }
    }

    public class ArrayTypeMismatchException : SystemException
    {
        public ArrayTypeMismatchException() : base("Attempted to access an element as a type incompatible with the array.") { }
        public ArrayTypeMismatchException(string? message) : base(message) { }
    }

    // A failed cast (Runtime/TypeCast.cs), and Convert's, for a conversion
    // that never works (Convert.ToChar(1.5m)).
    public class InvalidCastException : SystemException
    {
        public InvalidCastException() : base("Specified cast is not valid.") { }
        public InvalidCastException(string? message) : base(message) { }
    }

    // decimal's (Decimal.cs).
    public class ArithmeticException : SystemException
    {
        public ArithmeticException() : base("Overflow or underflow in the arithmetic operation.") { }
        public ArithmeticException(string? message) : base(message) { }
    }

    public class OverflowException : ArithmeticException
    {
        public OverflowException() : base("Arithmetic operation resulted in an overflow.") { }
        public OverflowException(string? message) : base(message) { }
    }

    public class DivideByZeroException : ArithmeticException
    {
        public DivideByZeroException() : base("Attempted to divide by zero.") { }
        public DivideByZeroException(string? message) : base(message) { }
    }

    public class FormatException : SystemException
    {
        public FormatException() : base("One of the identified items was in an invalid format.") { }
        public FormatException(string? message) : base(message) { }
    }
}

namespace System.Runtime.InteropServices
{
    public class ExternalException : SystemException
    {
        const int Failure = unchecked((int)0x80004005); // E_FAIL
        public ExternalException() : this("External component has thrown an exception.") { }
        public ExternalException(string? message) : this(message, Failure) { }
        public ExternalException(string? message, int errorCode) : base(message) => ErrorCode = errorCode;
        public ExternalException(string? message, Exception? inner) : base(message, inner) => ErrorCode = Failure;
        public virtual int ErrorCode { get; }
    }
}

namespace System.Collections.Generic
{
    public class KeyNotFoundException : SystemException
    {
        public KeyNotFoundException() : base("The given key was not present in the dictionary.") { }
        public KeyNotFoundException(string? message) : base(message) { }
    }
}

namespace System.Security.Cryptography
{
    // In .NET's CoreLib too: Guid.NewGuid throws it when the system has no
    // random bytes to give. ../lib's cryptography throws it as well.
    public class CryptographicException : SystemException
    {
        public CryptographicException() : base("Error occurred during a cryptographic operation.") { }
        public CryptographicException(string? message) : base(message) { }
    }
}
