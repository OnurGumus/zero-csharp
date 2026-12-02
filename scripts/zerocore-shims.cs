// What the check scripts (scripts/*-check) need besides the zerocore files
// they compile into an ordinary .NET program: zerocore's object scopes,
// which have nothing to do under .NET's collector.
namespace System.Runtime
{
    internal static class ObjectAllocator
    {
        internal static Scope Lasting() => default;

        internal struct Scope : IDisposable
        {
            public void Dispose() { }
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
    }

    internal static class ThrowHelpers
    {
        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        internal static void Fail(RuntimeFailure failure, string line) => throw failure switch
        {
            RuntimeFailure.ArgumentOutOfRange => new System.ArgumentOutOfRangeException(null, line),
            RuntimeFailure.ArgumentNull => new System.ArgumentNullException(null, line),
            _ => new System.ArgumentException(line),
        };
    }
}
