// Zero compilers accept both C layouts after lowering. Keep a split union
// to exercise the fallback diagnostic only when ILC reaches that type.
using System;
using System.Runtime.InteropServices;
using Native = System.Runtime.InteropServices.Marshal;

[ExtendedLayout(ExtendedLayoutKind.CStruct)]
struct Point
{
    public safe byte Tag;
    public safe long Value;
    public static nint ValueOffset => Marshal.OffsetOf<Point>(nameof(Value));
}

[ExtendedLayout(ExtendedLayoutKind.CUnion)]
struct Either
{
    public safe int Number;
    public safe float Real;
    public static string SizeText => $"{Marshal.SizeOf<Either>()}";
}

[ExtendedLayout(ExtendedLayoutKind.CUnion)]
partial struct Split { public safe int Number; }
partial struct Split { public safe float Real; }

struct WithBool { public bool Flag; public int Value; }

[ExtendedLayout(ExtendedLayoutKind.CStruct)]
struct Flagged { public safe bool Flag; public safe byte Tag; }

[ExtendedLayout(ExtendedLayoutKind.CUnion)]
struct Character { public safe char Value; public safe ushort Bits; }

[ExtendedLayout(ExtendedLayoutKind.CStruct)]
struct Nested { public safe Character Item; public safe byte Tag; }

struct NativeLongs { public nint Address; public CLong Signed; public CULong Unsigned; public byte Tag; }

[StructLayout(LayoutKind.Sequential, Pack = 2)]
struct Header { public byte Tag; public int Id; }
struct Record { public byte Flag; public Header H; public nint Next; }

static class Program
{
    static void Main()
    {
#if UNSUPPORTED
        unsafe { Console.WriteLine(sizeof(Split)); }
#elif NONBLITTABLE
        Console.WriteLine(Marshal.SizeOf<WithBool>());
#elif FLAG_OFFSET
        Console.WriteLine((int)Marshal.OffsetOf<Flagged>("Tag"));
#elif NESTED_SIZE
        Console.WriteLine(Marshal.SizeOf<Nested>());
#elif CHAR_UNION
        unsafe { Console.WriteLine(sizeof(Character)); }
#elif MISSING
        Console.WriteLine((int)Marshal.OffsetOf<Point>("Missing"));
#elif DYNAMIC
        string name = "Value";
        Console.WriteLine((int)Marshal.OffsetOf<Point>(name));
#elif UNUSED
        Console.WriteLine("no layouts");
#else
        if (Native.OffsetOf<Record>(nameof(Record.H)) != 2 ||
            Native.OffsetOf<Record>("Next") != 8 ||
            Native.SizeOf<Header>() != 6)
            throw new Exception("nested packed layout");
        unsafe
        {
            // SAFETY: each subtraction uses pointers into one local.
            NativeLongs longs = default;
            if (Native.OffsetOf<NativeLongs>("Tag") != (byte*)&longs.Tag - (byte*)&longs)
                throw new Exception("C long layout");
            Point p = default;
            Console.WriteLine(sizeof(Point) + " " + (int)((byte*)&p.Value - (byte*)&p));
#if UNION
            Console.WriteLine(Either.SizeText);
            Console.WriteLine((int)Marshal.OffsetOf<Either>(nameof(Either.Real)));
            Console.WriteLine((int)Point.ValueOffset);
#endif
        }
#endif
    }
}
