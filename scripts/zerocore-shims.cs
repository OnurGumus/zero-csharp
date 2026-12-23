// What the check scripts (scripts/*-check) need besides the zerocore files
// they compile into an ordinary .NET program: zerocore's object scopes,
// which have nothing to do under .NET's collector.
namespace System.Runtime
{
    // Runtime/HeldMemory.cs: .NET runs the finally blocks, and has a collector.
    internal static unsafe class HeldMemory
    {
        internal static void* Alloc(int count, int size) => Alloc((nuint)count, size);
        internal static void* Alloc(nuint count, int size) => InteropServices.NativeMemory.Alloc(count, (nuint)size);
        internal static void Free(void* memory) => InteropServices.NativeMemory.Free(memory);
        internal static nint Hold(object obj) => 0;
        internal static void Release(nint hold) { }
    }

    internal static class ObjectAllocator
    {
        internal static Scope Lasting() => default;

        internal struct Scope : IDisposable
        {
            public void Dispose() { }
        }
    }
}

// zerocore's marks (System/Attributes.cs) for its own checks; nothing
// reads them under .NET.
namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class ScopeSafeAttribute : Attribute
    {
        public ScopeSafeAttribute(string why, params string[] methods) { }
    }

    // zerocore's [AllocatesOnce] (System/Attributes.cs), read only by
    // scripts/no-alloc.
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class AllocatesOnceAttribute : Attribute { }
}

// zerocore's mark for structs whose Equals(object) keeps nothing
// (System/Object.cs); nothing reads it under .NET.
namespace System
{
    internal interface IKeepsNoArgument
    {
    }
}

// zerocore's array checks for spans and copies (System/Span.cs), the .NET
// way: .NET's Span constructor and array stores check the type themselves.
namespace System
{
    // Exceptions.cs's: these programs can always catch.
    internal static class ArgumentFailure
    {
        internal static bool MayAllocate => true;
        internal static void Null(string paramName) => throw new ArgumentNullException(paramName);
        internal static void OutOfRange(string paramName) => throw new ArgumentOutOfRangeException(paramName);
        internal static void Stop(Internal.Runtime.CompilerHelpers.RuntimeFailure failure, string line)
            => Internal.Runtime.CompilerHelpers.ThrowHelpers.Fail(failure, line);
    }

    internal static class ArrayTypeCheck
    {
        internal static void ForWriting<T>(T[] array) => _ = new Span<T>(array);

        internal static Span<T> Own<T>(T[] array, int start, int length) => new Span<T>(array, start, length);

        internal static void CopyInto<T>(ReadOnlySpan<T> source, T[] destination, int index)
        {
            for (int i = 0; i < source.Length; i++)
                destination[index + i] = source[i];
        }
    }
}

// zerocore's way to fail an argument check (zerocore/Runtime/Startup.cs):
// with Catch.Run, the exception .NET throws, its message the line as given;
// here it is always that exception.
namespace Internal.Runtime.CompilerHelpers
{
    internal enum RuntimeFailure
    {
        NullReference,
        IndexOutOfRange,
        Overflow,
        DivideByZero,
        ArrayTypeMismatch,
        InvalidCast,
        ArgumentOutOfRange,
        ArgumentNull,
        Argument,
        Format,
    }

    internal static class ThrowHelpers
    {
        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        internal static void Fail(RuntimeFailure failure, string line) => throw failure switch
        {
            RuntimeFailure.NullReference => new System.NullReferenceException(line),
            RuntimeFailure.ArgumentOutOfRange => new System.ArgumentOutOfRangeException(null, line),
            RuntimeFailure.ArgumentNull => new System.ArgumentNullException(null, line),
            RuntimeFailure.Overflow => new System.OverflowException(line),
            RuntimeFailure.Format => new System.FormatException(line),
            _ => new System.ArgumentException(line),
        };

        internal static void ThrowOverflowException() => Fail(RuntimeFailure.Overflow, "OverflowException");
    }
}

// zerocore's 6502 constants: false outside the C64 and the X16.
namespace System.Runtime.Intrinsics.Mos
{
    public abstract class Mos6502
    {
        public static bool IsSupported => false;
        public static bool IsProcessor => false;
    }
}
