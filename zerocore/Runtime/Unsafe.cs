namespace System.Runtime.CompilerServices
{
    // The compiler replaces every call to these with the operation itself, so
    // the bodies (which just call themselves) never run.
    public static unsafe class Unsafe
    {
        [Intrinsic]
        public static T As<T>(object o) where T : class => As<T>(o);

        [Intrinsic]
        public static ref TTo As<TFrom, TTo>(ref TFrom source)
            where TFrom : allows ref struct
            where TTo : allows ref struct
            => ref As<TFrom, TTo>(ref source);

        // Not an intrinsic, unlike the rest: ILC's own IL for it multiplies the
        // int offset by a native int, which its interpreter refuses, so no
        // static constructor that indexes an [InlineArray], a span or a string
        // could be run while compiling (see lib/Comptime.cs). This is the same
        // operation, offset widened first, and inlined.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref T Add<T>(ref T source, int elementOffset)
            => ref AddByteOffset(ref source, (nint)elementOffset * (nint)sizeof(T));

        [Intrinsic]
        public static ref T Add<T>(ref T source, nint elementOffset) => ref Add(ref source, elementOffset);

        [Intrinsic]
        public static ref T AddByteOffset<T>(ref T source, nint byteOffset) => ref AddByteOffset(ref source, byteOffset);

        [Intrinsic]
        public static void* AsPointer<T>(ref T value) where T : allows ref struct => AsPointer(ref value);

        [Intrinsic]
        public static ref T AsRef<T>(void* source) where T : allows ref struct => ref AsRef<T>(source);

        [Intrinsic]
        public static ref T AsRef<T>(scoped ref readonly T source)
            where T : allows ref struct
            => ref AsRef(in source);

        // A real body, unlike the others: ILC has no IL of its own for SizeOf,
        // and its interpreter (static constructors run while compiling)
        // would see this calling itself.
        [Intrinsic]
        public static int SizeOf<T>() => sizeof(T);

        [Intrinsic]
        public static bool AreSame<T>(ref T left, ref T right) => AreSame(ref left, ref right);

        [Intrinsic]
        public static bool IsAddressGreaterThan<T>(ref T left, ref T right) => IsAddressGreaterThan(ref left, ref right);

        [Intrinsic]
        public static bool IsAddressLessThan<T>(ref T left, ref T right) => IsAddressLessThan(ref left, ref right);

        // right's address minus left's, in bytes.
        [Intrinsic]
        public static nint ByteOffset<T>(ref readonly T origin, ref readonly T target) => ByteOffset(in origin, in target);

        [Intrinsic]
        public static ref T NullRef<T>() => ref NullRef<T>();

        [Intrinsic]
        public static bool IsNullRef<T>(ref readonly T source) => IsNullRef(in source);

        [Intrinsic]
        public static void SkipInit<T>(out T value) => SkipInit(out value);

        // A T at any address, aligned or not: what BinaryPrimitives reads and
        // writes file formats with.
        [Intrinsic]
        public static T ReadUnaligned<T>(ref readonly byte source) => ReadUnaligned<T>(in source);

        [Intrinsic]
        public static void WriteUnaligned<T>(ref byte destination, T value) => WriteUnaligned(ref destination, value);
    }

    public static unsafe partial class RuntimeHelpers
    {
        // Records' generated ToString calls this before printing nested
        // records, to stop a cycle from overflowing the stack. There's no
        // stack size to check against here, so it lets everything through.
        public static void EnsureSufficientExecutionStack() { }

        // Where a string's characters start, counted from the object's address.
        public static int OffsetToStringData => sizeof(nint) + sizeof(int);

        // new int[] { 1, 2, 3 }: copies the constant data into the array. The
        // compiler expands the whole sequence the C# compiler emits for an array
        // initializer; called any other way, there is nothing this could do.
        [Intrinsic]
        public static void InitializeArray(Array array, RuntimeFieldHandle fldHandle)
            => Environment.FailFast("RuntimeHelpers.InitializeArray outside an array initializer");

        // ReadOnlySpan<int> x = [1, 2, 3]: a span over the constant data, likewise.
        [Intrinsic]
        public static ReadOnlySpan<T> CreateSpan<T>(RuntimeFieldHandle fldHandle)
        {
            Environment.FailFast("RuntimeHelpers.CreateSpan outside a span initializer");
            return default;
        }

        [Intrinsic]
        public static bool IsReferenceOrContainsReferences<T>() => IsReferenceOrContainsReferences<T>();
    }
}

namespace System.Runtime.InteropServices
{
    using System.Runtime.CompilerServices;

    public static unsafe class MemoryMarshal
    {
        // The first element of an array; its data starts two pointers into the
        // object (method table, then the length padded to pointer size).
        // [Intrinsic]: the JIT computes it itself, and ILC's interpreter can
        // then follow it in a static constructor run while compiling (it
        // can't follow this body's RawData field).
        [Intrinsic]
        public static ref T GetArrayDataReference<T>(T[] array)
            => ref Unsafe.As<byte, T>(ref Unsafe.AddByteOffset(ref Unsafe.As<System.Runtime.CompilerServices.RawData>(array).Data, (nint)sizeof(nint)));

        public static ref T GetReference<T>(Span<T> span) => ref span._reference;

        public static ref T GetReference<T>(ReadOnlySpan<T> span) => ref span._reference;

        public static Span<T> CreateSpan<T>(ref T reference, int length) => new Span<T>(ref reference, length);

        // The compiler uses it for `params ReadOnlySpan<T>` arguments.
        public static ReadOnlySpan<T> CreateReadOnlySpan<T>(ref readonly T reference, int length)
            => new ReadOnlySpan<T>(ref Unsafe.AsRef(in reference), length);
    }
}
