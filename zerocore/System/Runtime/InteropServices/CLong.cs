// C's long and unsigned long, for [DllImport] and [LibraryImport] signatures
// and structs shared with C, as in .NET: 32 bits on Windows and UEFI (LLP64)
// and on every 32-bit target, a pointer's size on Linux, macOS and Android.
//
// The size is part of the layout, so it can't be asked when the program runs.
// Linux, macOS, Windows and UEFI share one build of zerocore, so it is built
// once more with -d LLP64 for Windows and UEFI (bin/llp64/ in ../build.sh, the
// SDK's payload/native/llp64/). The 32-bit targets' nint is already 32 bits.
// [Intrinsic], as in .NET: the JIT passes them as the integer they hold.

#nullable enable annotations
#if LLP64
using NativeType = System.Int32;
using UnsignedNativeType = System.UInt32;
#else
using NativeType = System.IntPtr;
using UnsignedNativeType = System.UIntPtr;
#endif

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices
{
    [Intrinsic]
    public readonly struct CLong : IEquatable<CLong>, IKeepsNoArgument
    {
        private readonly NativeType _value;

        public CLong(int value) => _value = (NativeType)value;

        // Where long is 32 bits, a value that doesn't fit is an
        // OverflowException, as in .NET: here that ends the program.
        public CLong(nint value) => _value = checked((NativeType)value);

        public nint Value => _value;

        public override bool Equals(object? o) => o is CLong other && Equals(other);

        public bool Equals(CLong other) => _value == other._value;

        public override int GetHashCode() => _value.GetHashCode();

        public override string ToString() => _value.ToString();
    }

    [Intrinsic]
    public readonly struct CULong : IEquatable<CULong>, IKeepsNoArgument
    {
        private readonly UnsignedNativeType _value;

        public CULong(uint value) => _value = (UnsignedNativeType)value;

        public CULong(nuint value) => _value = checked((UnsignedNativeType)value);

        public nuint Value => _value;

        public override bool Equals(object? o) => o is CULong other && Equals(other);

        public bool Equals(CULong other) => _value == other._value;

        public override int GetHashCode() => _value.GetHashCode();

        public override string ToString() => _value.ToString();
    }
}
