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
        // writes file formats with, and MemoryMarshal.Read and Write.
#if WASM
        // In the WASM build, which DOS, the C64 and the microcontrollers
        // share, NativeAOT-LLVM gives the intrinsics the type's natural
        // alignment, so LLVM is free to use instructions that need it: on a
        // Cortex-M a long at an odd address became an LDRD/STRD, and a float
        // a VLDR/VSTR, which fault. Copying bytes tells LLVM the alignment is
        // 1; it still loads whole words where that's safe.
        // Bigger than 8 bytes (a Guid, a Vector128), one memmove call is
        // smaller than the copy unrolled (656 bytes on the R4 for Guid's
        // two uses).
        public static T ReadUnaligned<T>(ref readonly byte source)
        {
            T value;
            SkipInit(out value);
            ref byte to = ref As<T, byte>(ref value);
            if (sizeof(T) > 8)
            {
                fixed (byte* from = &source)
                fixed (byte* into = &to)
                    System.Runtime.Platform.memmove(into, from, (nuint)sizeof(T));
                return value;
            }
            for (int i = 0; i < sizeof(T); i++)
                Add(ref to, i) = Add(ref AsRef(in source), i);
            return value;
        }

        public static void WriteUnaligned<T>(ref byte destination, T value)
        {
            ref byte from = ref As<T, byte>(ref value);
            if (sizeof(T) > 8)
            {
                fixed (byte* into = &destination)
                fixed (byte* source = &from)
                    System.Runtime.Platform.memmove(into, source, (nuint)sizeof(T));
                return;
            }
            for (int i = 0; i < sizeof(T); i++)
                Add(ref destination, i) = Add(ref from, i);
        }
#else
        [Intrinsic]
        public static T ReadUnaligned<T>(ref readonly byte source) => ReadUnaligned<T>(in source);

        [Intrinsic]
        public static void WriteUnaligned<T>(ref byte destination, T value) => WriteUnaligned(ref destination, value);
#endif
    }

    public static unsafe partial class RuntimeHelpers
    {
        // Zero objects never move. Hash the reference itself, bypassing
        // overrides of Object.GetHashCode. A null reference has address zero.
#nullable enable annotations
        public static int GetHashCode(object? o)
        {
            nint address = Unsafe.As<object?, nint>(ref o);
            return unchecked((int)(address >> 4) ^ (int)((long)address >> 36));
        }
#nullable restore annotations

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

        // Whether two T are equal exactly when their bytes are: the compiler
        // answers for each T. False for a struct with a reference, a float or
        // double, a gap between fields, its own Equals or IEquatable<T>.
        [Intrinsic]
        internal static bool IsBitwiseEquatable<T>() => IsBitwiseEquatable<T>();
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

        // ---- reinterpreting bytes ---------------------------------------
        //
        // As .NET's: a type with a reference in it can't be seen as bytes
        // (ArgumentException; .NET's message names the type, which zero
        // mode can't: there's no reflection). The check is answered while
        // compiling, so for any other type it costs nothing.

        static void CheckNoReferences<T>()
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                throw new ArgumentException("The type is not supported because it contains references.");
        }

        // The span's elements as TTo: as many whole TTo as its bytes hold.
        // As on .NET, the memory must be aligned for TTo where the processor
        // needs it: Cast and AsRef over bytes at an odd address fault on the
        // microcontrollers (Cortex-M's LDRD/STRD), where desktop processors
        // don't care. Read and Write take any address.
        public static Span<TTo> Cast<TFrom, TTo>(Span<TFrom> span)
            where TFrom : struct where TTo : struct
        {
            CheckNoReferences<TFrom>();
            CheckNoReferences<TTo>();
            return new Span<TTo>(ref Unsafe.As<TFrom, TTo>(ref span._reference),
                CastLength(span.Length, (uint)sizeof(TFrom), (uint)sizeof(TTo)));
        }

        public static ReadOnlySpan<TTo> Cast<TFrom, TTo>(ReadOnlySpan<TFrom> span)
            where TFrom : struct where TTo : struct
        {
            CheckNoReferences<TFrom>();
            CheckNoReferences<TTo>();
            return new ReadOnlySpan<TTo>(ref Unsafe.As<TFrom, TTo>(ref span._reference),
                CastLength(span.Length, (uint)sizeof(TFrom), (uint)sizeof(TTo)));
        }

        // .NET's arithmetic: only an element size other than 1 needs 64 bits,
        // and an answer past int.MaxValue throws OverflowException.
        static int CastLength(int length, uint fromSize, uint toSize)
        {
            if (fromSize == toSize)
                return length;
            if (fromSize == 1)
                return (int)((uint)length / toSize);
            ulong to = (ulong)(uint)length * fromSize / toSize;
            return checked((int)to);
        }

        // The span's bytes.
        public static Span<byte> AsBytes<T>(Span<T> span) where T : struct
        {
            CheckNoReferences<T>();
            return new Span<byte>(ref Unsafe.As<T, byte>(ref span._reference), checked(span.Length * sizeof(T)));
        }

        public static ReadOnlySpan<byte> AsBytes<T>(ReadOnlySpan<T> span) where T : struct
        {
            CheckNoReferences<T>();
            return new ReadOnlySpan<byte>(ref Unsafe.As<T, byte>(ref span._reference), checked(span.Length * sizeof(T)));
        }

        // A T read from the first bytes, at any alignment. Too few bytes:
        // ArgumentOutOfRangeException.
        public static T Read<T>(ReadOnlySpan<byte> source) where T : struct
        {
            CheckNoReferences<T>();
            if ((uint)sizeof(T) > (uint)source.Length)
                throw new ArgumentOutOfRangeException("length");
            return Unsafe.ReadUnaligned<T>(in source._reference);
        }

        // Read, with false (and a default T) when there are too few bytes.
        public static bool TryRead<T>(ReadOnlySpan<byte> source, out T value) where T : struct
        {
            CheckNoReferences<T>();
            if ((uint)sizeof(T) > (uint)source.Length)
            {
                value = default;
                return false;
            }
            value = Unsafe.ReadUnaligned<T>(in source._reference);
            return true;
        }

        // Writes the value's bytes at the start, at any alignment. Too little
        // room: ArgumentOutOfRangeException.
        public static void Write<T>(Span<byte> destination, in T value) where T : struct
        {
            CheckNoReferences<T>();
            if ((uint)sizeof(T) > (uint)destination.Length)
                throw new ArgumentOutOfRangeException("length");
            Unsafe.WriteUnaligned(ref destination._reference, value);
        }

        // Write, with false when there's too little room.
        public static bool TryWrite<T>(Span<byte> destination, in T value) where T : struct
        {
            CheckNoReferences<T>();
            if ((uint)sizeof(T) > (uint)destination.Length)
                return false;
            Unsafe.WriteUnaligned(ref destination._reference, value);
            return true;
        }

        // The first bytes as a T, in place. Too few: ArgumentOutOfRangeException.
        public static ref T AsRef<T>(Span<byte> span) where T : struct
        {
            CheckNoReferences<T>();
            if ((uint)sizeof(T) > (uint)span.Length)
                throw new ArgumentOutOfRangeException("length");
            return ref Unsafe.As<byte, T>(ref span._reference);
        }

        public static ref readonly T AsRef<T>(ReadOnlySpan<byte> span) where T : struct
        {
            CheckNoReferences<T>();
            if ((uint)sizeof(T) > (uint)span.Length)
                throw new ArgumentOutOfRangeException("length");
            return ref Unsafe.As<byte, T>(ref span._reference);
        }

        // The chars or bytes before the first zero; empty for null.
        public static ReadOnlySpan<char> CreateReadOnlySpanFromNullTerminated(char* value)
        {
            if (value == null)
                return default;
            nint length = 0;
            while (value[length] != 0)
                length++;
            if (length > int.MaxValue)
                throw new ArgumentException("The string must be null-terminated.");
            return new ReadOnlySpan<char>(value, (int)length);
        }

        public static ReadOnlySpan<byte> CreateReadOnlySpanFromNullTerminated(byte* value)
        {
            if (value == null)
                return default;
            nint length = 0;
            while (value[length] != 0)
                length++;
            if (length > int.MaxValue)
                throw new ArgumentException("The string must be null-terminated.");
            return new ReadOnlySpan<byte>(value, (int)length);
        }
    }
}
