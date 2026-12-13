// Test: struct layouts from [StructLayout] and [FieldOffset], as .NET lays
// them out: Pack (fields closer than their own alignment), Size (a struct
// larger than its fields), and LayoutKind.Explicit (fields at given offsets,
// overlapping as in a C union). Reads and writes go through the fields,
// through pointers and through arrays, so misaligned fields are used for
// real. It runs on every target. Exit code = number of failed checks.
//
// Checked only in emulators on the microcontrollers: the NativeAOT-LLVM
// compiler tells LLVM a packed int field is 4-byte aligned (align 4), so on
// RISC-V a misaligned field is a plain lw/sw, which QEMU does but the Pico
// 2's Hazard3 cores trap on, and on Cortex-M LLVM may make two of them one
// ldrd/strd, which faults on misaligned addresses.
// Build: ./build.sh SmallLayouts

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SmallLayoutsSample;

// byte, then int: the int at 4, as in C.
struct Natural
{
    public byte A;
    public int B;
}

// No padding at all: B at 1, C at 5, 9 bytes.
[StructLayout(LayoutKind.Sequential, Pack = 1)]
struct Packed
{
    public byte A;
    public int B;
    public int C;
}

// Fields aligned to at most 2: B at 2, 6 bytes.
[StructLayout(LayoutKind.Sequential, Pack = 2)]
struct Pack2
{
    public byte A;
    public int B;
}

// At least 16 bytes, whatever the fields need.
[StructLayout(LayoutKind.Sequential, Size = 16)]
struct Sized
{
    public int A;
}

// A Size smaller than the fields is ignored: 4 bytes.
[StructLayout(LayoutKind.Sequential, Size = 2)]
struct TooSmall
{
    public int A;
}

// A float and its bits, and an int read as its two halves.
[StructLayout(LayoutKind.Explicit)]
struct Union
{
    [FieldOffset(0)] public safe float F;
    [FieldOffset(0)] public safe int Bits;
    [FieldOffset(0)] public safe ushort Low;
    [FieldOffset(2)] public safe ushort High;
}

// Gaps: a byte at 3 and an int at 8, so 12 bytes.
[StructLayout(LayoutKind.Explicit)]
struct Gaps
{
    [FieldOffset(3)] public safe byte A;
    [FieldOffset(8)] public safe int B;
}

// Explicit and packed: an int at 1, so the struct is 5 bytes.
[StructLayout(LayoutKind.Explicit, Pack = 1)]
struct PackedExplicit
{
    [FieldOffset(0)] public safe byte A;
    [FieldOffset(1)] public safe int B;
}

[ExtendedLayout(ExtendedLayoutKind.CStruct)]
struct CPoint
{
    public safe byte Tag;
    public safe int Value;
}

[ExtendedLayout(ExtendedLayoutKind.CUnion)]
struct Number
{
    public safe int Bits;
    public safe float Single;
}

struct NativeLongs
{
    public nint Address;
    public CLong Signed;
    public CULong Unsigned;
    public byte Tag;
}

struct PointerPair
{
    public byte Tag;
    public nint Address;
}

public static class Program
{
    static int s_checks, s_failures;

    // Values the build can't know, written when the program starts, so the
    // reads and writes of the fields stay in the program instead of being
    // worked out while compiling (s_never is never true, which the build
    // doesn't know either).
    static bool s_never;
    static int s_value;
    static float s_one;
    [MethodImpl(MethodImplOptions.NoInlining)] static int I(int value) => s_never ? 0 : value;
    [MethodImpl(MethodImplOptions.NoInlining)] static float F(float value) => s_never ? 0 : value;

    static void Check(string name, int actual, int expected)
    {
        s_checks++;
        if (actual != expected)
        {
            s_failures++;
            Console.WriteLine($"  failed: {name}: {actual}, not {expected}");
        }
    }

    public static int Main()
    {
        s_value = I(0x12345678);
        s_one = F(1.0f);
        unsafe
        {
            // SAFETY: every pointer points into a local struct or a pinned
            // array of them, at an offset inside it.
            // These constants should fold on even the smallest target.
            Check("Marshal", Marshal.SizeOf<bool>() == 4 && Marshal.SizeOf<char>() == 1
                && Marshal.SizeOf<Packed>() == 9 && Marshal.SizeOf<Sized>() == 16
                && Marshal.OffsetOf<Packed>(nameof(Packed.C)) == 5
                && Marshal.OffsetOf<Pack2>("B") == 2 && Marshal.OffsetOf<Gaps>("B") == 8
                && Marshal.OffsetOf<Union>("High") == 2
                && Marshal.OffsetOf<NativeLongs>("Tag") == sizeof(nint) + sizeof(CLong) + sizeof(CULong)
                && Marshal.OffsetOf<PointerPair>("Address") == sizeof(nint) ? 1 : 0, 1);

            CPoint point = default;
            Number number = default;
            number.Single = s_one;
            Check("C layout", Marshal.SizeOf<CPoint>() == 8
                && Marshal.OffsetOf<CPoint>("Value") == (byte*)&point.Value - (byte*)&point
                && sizeof(Number) == 4 && Marshal.OffsetOf<Number>("Single") == 0
                ? number.Bits : 0, 0x3F800000);

            Check("sizeof Natural", sizeof(Natural), 8);
            Natural natural = default;
            Check("Natural.B offset", (int)((byte*)&natural.B - (byte*)&natural), 4);

            Check("sizeof Packed", sizeof(Packed), 9);
            Packed packed = default;
            Check("Packed.B offset", (int)((byte*)&packed.B - (byte*)&packed), 1);
            Check("Packed.C offset", (int)((byte*)&packed.C - (byte*)&packed), 5);
            packed.A = 7;
            packed.B = s_value;
            packed.C = ~s_value;
            Check("Packed.A", packed.A, 7);
            Check("Packed.B", packed.B, s_value);
            Check("Packed.C", packed.C, ~s_value);
            // The bytes as they are in memory, little-endian on every target.
            byte* bytes = (byte*)&packed;
            Check("Packed byte 1", bytes[1], s_value & 0xFF);
            Check("Packed byte 4", bytes[4], (s_value >> 24) & 0xFF);

            // In an array the elements are 9 bytes apart, so most ints are
            // misaligned.
            Packed[] array = new Packed[4];
            for (int i = 0; i < array.Length; i++)
                array[i].C = s_value + i;
            fixed (Packed* first = array)
            {
                Check("Packed stride", (int)((byte*)&first[1] - (byte*)first), 9);
                int sum = 0;
                for (int i = 0; i < array.Length; i++)
                    sum += first[i].C - s_value;
                Check("Packed array", sum, 0 + 1 + 2 + 3);
            }

            Check("sizeof Pack2", sizeof(Pack2), 6);
            Pack2 pack2 = default;
            Check("Pack2.B offset", (int)((byte*)&pack2.B - (byte*)&pack2), 2);

            Check("sizeof Sized", sizeof(Sized), 16);
            Check("sizeof TooSmall", sizeof(TooSmall), 4);

            Check("sizeof Union", sizeof(Union), 4);
            Union union = default;
            union.F = s_one;
            Check("Union.Bits", union.Bits, 0x3F800000);
            Check("Union.High", union.High, 0x3F80);
            union.Bits = s_value;
            Check("Union.Low", union.Low, s_value & 0xFFFF);

            Check("sizeof Gaps", sizeof(Gaps), 12);
            Gaps gaps = default;
            Check("Gaps.A offset", (int)((byte*)&gaps.A - (byte*)&gaps), 3);
            Check("Gaps.B offset", (int)((byte*)&gaps.B - (byte*)&gaps), 8);

            Check("sizeof PackedExplicit", sizeof(PackedExplicit), 5);
            PackedExplicit packedExplicit = default;
            packedExplicit.B = s_value;
            Check("PackedExplicit.B", packedExplicit.B, s_value);
        }

        if (s_failures == 0)
            Console.WriteLine($"PASS Layouts ({s_checks} checks)");
        else
            Console.WriteLine($"FAIL Layouts ({s_failures} of {s_checks} checks failed)");
        return s_failures;
    }
}
