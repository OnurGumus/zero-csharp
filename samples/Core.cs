// Example: the smaller parts of the core library (zerocore): Math and MathF,
// Interlocked, Volatile, interface calls from one call site to many classes,
// extension members, C# 15 unions (zerocore/System/Exceptions.cs and Unions.cs
// explain what those two need from the library), caller-info attributes,
// indices and ranges, NativeMemory and Marshal.
// Exit code = number of failed checks.
// Build: ./build.sh Core

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace CoreSample;

public interface IShape
{
    int Sides { get; }
}

// docs:extension-members
public struct Vec
{
    public int X, Y;
}

public static class VecExtensions
{
    // Classic extension method: `this` on the first parameter.
    public static int Dot(this Vec a, Vec b) => a.X * b.X + a.Y * b.Y;

    // C# 14 extension block: properties and methods on a Vec value.
    extension(Vec v)
    {
        public int LengthSquared => v.Dot(v);
        public bool IsZero => v.X == 0 && v.Y == 0;
        public Vec Scale(int k) => new Vec { X = v.X * k, Y = v.Y * k };
    }

    // Static members, called as Vec.Zero and Vec.Of(1, 2).
    extension(Vec)
    {
        public static Vec Zero => default;
        public static Vec Of(int x, int y) => new Vec { X = x, Y = y };
    }

    // By reference: changes the caller's variable.
    extension(ref Vec v)
    {
        public void Translate(int dx, int dy)
        {
            v.X += dx;
            v.Y += dy;
        }
    }
}
// docs:end

// docs:union-declaration
public struct Parsed { public int Value; }
public struct BadChar { public int Position; }

// A ParseResult holds either a Parsed or a BadChar, and a switch on it must
// handle both.
public union ParseResult(Parsed, BadChar);
// docs:end

// Items of 3 and 24 bytes, for the span copy and fill checks.
public struct Three { public byte A, B, C; }
public struct Big { public long A, B, C; }

// docs:equatable-struct
public readonly struct Point : IEquatable<Point>
{
    public readonly int X, Y;
    public Point(int x, int y) { X = x; Y = y; }
    public bool Equals(Point other) => X == other.X && Y == other.Y;
    public override int GetHashCode() => HashCode.Combine(X, Y);
}
// docs:end

// docs:unscoped-ref
// [UnscopedRef] lets a struct hand out a ref to its own field.
public struct Counter
{
    int _value;
    [UnscopedRef] public ref int Value => ref _value;
}
// docs:end

// docs:native-buffer
// Owns one block from NativeMemory. Dispose frees it, so don't copy it:
// two copies would free the same block twice.
public struct NativeBuffer<T> : IDisposable where T : unmanaged
{
    T* _items;
    int _length;

    public NativeBuffer(int length)
    {
        _items = Allocate(length);
        _length = length;
    }

    public int Length => _length;

    /// <safety>The span is invalidated by Resize and Dispose.</safety>
    public unsafe Span<T> AsSpan()
    {
        unsafe { return new Span<T>(_items, _length); }
    }

    // Realloc keeps the items and may move them; what it adds
    // isn't zeroed, so Resize clears it.
    public void Resize(int length)
    {
        unsafe
        {
            // SAFETY: _items came from NativeMemory, and the new block
            // holds `length` items.
            _items = (T*)NativeMemory.Realloc(
                _items, (nuint)length * (nuint)sizeof(T));
            if (length > _length)
                new Span<T>(_items + _length, length - _length).Clear();
        }
        _length = length;
    }

    public void Dispose()
    {
        // SAFETY: _items is set to null, so a second Dispose frees nothing.
        unsafe { NativeMemory.Free(_items); }
        _items = null;
        _length = 0;
    }

    static T* Allocate(int length)
    {
        unsafe
        {
            return (T*)NativeMemory.AllocZeroed(
                (nuint)length, (nuint)sizeof(T));
        }
    }
}
// docs:end

public enum Unsigned : uint { Low = 1, High = 0x80000000 }
public enum Signed : sbyte { Negative = -1, Positive = 1 }

public class Triangle : IShape { public int Sides => 3; }
public class Square : IShape { public int Sides => 4; }
public class Pentagon : IShape { public int Sides => 5; }
public class Hexagon : IShape { public int Sides => 6; }
public class Heptagon : IShape { public int Sides => 7; }
public class Octagon : IShape { public int Sides => 8; }

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    // Marshal: a native block, copies both ways, reads and writes at offsets
    // (unaligned too), and UTF-8 strings, with .NET's results.
    static void CheckMarshal()
    {
        // SAFETY: every address is a live block from Marshal, read and
        // written inside its size (.NET 11 marks these methods unsafe).
        unsafe
        {
            nint block = Marshal.AllocHGlobal(32);
            int[] numbers = { 10, 20, 30, 40 };
            Marshal.Copy(numbers, 1, block, 3);
            Check("Copy in, ReadInt32", Marshal.ReadInt32(block) == 20 && Marshal.ReadInt32(block, 8) == 40);
            int[] back = new int[5];
            Marshal.Copy(block, back, 2, 3);
            Check("Copy out", back[0] == 0 && back[2] == 20 && back[3] == 30 && back[4] == 40);
            Marshal.WriteInt64(block, 3, 0x0102030405060708);
            Check("unaligned Int64", Marshal.ReadInt64(block, 3) == 0x0102030405060708 && Marshal.ReadByte(block, 3) == 8);
            Marshal.WriteInt16(block, 1, -2);
            Check("Int16", Marshal.ReadInt16(block, 1) == -2);
            Marshal.WriteIntPtr(block, 16, block);
            Check("IntPtr", Marshal.ReadIntPtr(block, 16) == block);
            block = Marshal.ReAllocHGlobal(block, 64);
            Check("ReAllocHGlobal keeps", Marshal.ReadIntPtr(block, 16) != 0 && Marshal.ReadInt16(block, 1) == -2);
            Marshal.FreeHGlobal(block);

            nint text = Marshal.StringToCoTaskMemUTF8("héllo");
            Check("UTF-8 round trip", Marshal.PtrToStringUTF8(text) == "héllo" && Marshal.ReadByte(text, 6) == 0);
            Check("UTF-8 with a length", Marshal.PtrToStringUTF8(text, 3) == "hé");
            Marshal.FreeCoTaskMem(text);
            Check("null strings", Marshal.PtrToStringUTF8(0) == null && Marshal.StringToCoTaskMemUTF8(null) == 0);

            nint empty = Marshal.ReAllocCoTaskMem(0, 0);
            Check("ReAllocCoTaskMem from null allocates even at size zero", empty != 0);
            Marshal.FreeCoTaskMem(empty);
            nint task = Marshal.AllocCoTaskMem(4);
            Marshal.WriteInt16(task, 2, 'x');
            Check("WriteInt16 with a char", Marshal.ReadInt16(task, 2) == 'x');
            task = Marshal.ReAllocCoTaskMem(task, 64);
            Check("ReAllocCoTaskMem keeps data", Marshal.ReadInt16(task, 2) == 'x');
            Check("ReAllocCoTaskMem to 0 frees", Marshal.ReAllocCoTaskMem(task, 0) == 0);

            if (OperatingSystem.IsWindows())
                CheckWindowsMarshal();
        }
    }

    static void CheckWindowsMarshal()
    {
        // SAFETY: each live block is passed to the matching allocator.
        // Only the atom-aware methods get a value that isn't a pointer.
        unsafe
        {
            nint block = Marshal.ReAllocHGlobal(0, 16);
            WindowsCheck("LocalFree takes a ReAllocHGlobal block", LocalFree(block) == 0);

            block = LocalAlloc(0, 16);
            WindowsCheck("LocalAlloc", block != 0);
            if (block != 0)
            {
                Marshal.WriteByte(block, 15, 42);
                block = Marshal.ReAllocHGlobal(block, 64);
                WindowsCheck("ReAllocHGlobal keeps a LocalAlloc block's data", Marshal.ReadByte(block, 15) == 42);
                Marshal.FreeHGlobal(block);
            }

            CoTaskMemFree(Marshal.StringToCoTaskMemUTF8("héllo"));
            CoTaskMemFree(Marshal.AllocCoTaskMem(16));
            Guid id = Guid.Empty;
            nint text;
            bool made = StringFromCLSID(&id, &text) == 0 && text != 0;
            WindowsCheck("StringFromCLSID", made);
            if (made)
                Marshal.FreeCoTaskMem(text);

            Marshal.FreeHGlobal(1);
            Marshal.FreeCoTaskMem(1);
            WindowsCheck("PtrToStringUTF8 of a Win32 atom", Marshal.PtrToStringUTF8(1) == null);
        }
    }

    // A check only Windows runs: a failure is a FAIL line, but it isn't
    // counted, so every target prints the same section totals.
    static void WindowsCheck(string name, bool ok)
    {
        if (ok)
            return;
        s_failures++;
        s_sectionFailures++;
        Console.WriteLine($"  FAIL (Windows): {name}");
    }

#if ZERO_DOTNET
    const string Kernel = "kernel32.dll";
    const string Ole = "ole32.dll";
#else
    const string Kernel = "*";
    const string Ole = "*";
#endif

    [DllImport(Kernel)]
    static extern unsafe nint LocalAlloc(uint flags, nuint size);
    [DllImport(Kernel)]
    static extern unsafe nint LocalFree(nint pointer);
    [DllImport(Ole)]
    static extern unsafe void CoTaskMemFree(nint pointer);
    [DllImport(Ole)]
    static extern unsafe int StringFromCLSID(Guid* id, nint* text);

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    static long AllocatedBytes()
    {
#if ZERO_DOTNET
        // Allocations on other runtime threads can change the process total.
        return GC.GetAllocatedBytesForCurrentThread();
#else
        return GC.GetTotalAllocatedBytes();
#endif
    }

    // Hides a value from the optimizer, which would otherwise do the math at
    // build time and never run the code being tested.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static double Opaque(double value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static float Opaque(float value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Opaque(int value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static object Opaque(object value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string Opaque(string value) => value;

    static string? CallerMember([CallerMemberName] string? member = null) => member;
    static int CallerLine([CallerLineNumber] int line = 0) => line;
    static string? CallerFile([CallerFilePath] string? file = null) => file;
    static string? ArgumentText(int value, [CallerArgumentExpression(nameof(value))] string? text = null) => text;

    static bool Near(double actual, double expected) => Math.Abs(actual - expected) < 1e-12;

    static bool Near(float actual, float expected) => MathF.Abs(actual - expected) < 1e-5f;

    // One call site, whichever class each element has.
    static int TotalSides(IShape[] shapes)
    {
        int total = 0;
        for (int i = 0; i < shapes.Length; i++)
            total += shapes[i].Sides;
        return total;
    }

    // docs:union-function
    static ParseResult ParseNumber(string text)
    {
        int value = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < '0' || c > '9')
                return new BadChar { Position = i };
            value = value * 10 + (c - '0');
        }
        return new Parsed { Value = value };
    }

    static int ValueOrMinusOne(string text) => ParseNumber(text) switch
    {
        Parsed p => p.Value,
        BadChar => -1,
    };
    // docs:end

    // Every overlapping copy of up to 40 bytes, both ways, against copying
    // through a temporary buffer.
    static bool CopiesLikeALoop()
    {
        Span<byte> actual = stackalloc byte[96];
        Span<byte> expected = stackalloc byte[96];
        Span<byte> temp = stackalloc byte[40];
        for (int length = 0; length <= 40; length++)
        {
            for (int shift = -20; shift <= 20; shift += 1)
            {
                for (int i = 0; i < 96; i++)
                    actual[i] = expected[i] = (byte)(i * 7 + 1);
                int from = 28;
                int to = 28 + shift;
                for (int i = 0; i < length; i++)
                    temp[i] = expected[from + i];
                for (int i = 0; i < length; i++)
                    expected[to + i] = temp[i];
                actual.Slice(from, length).CopyTo(actual.Slice(to, length));
                if (!SameBytes(actual, expected))
                    return false;
            }
        }
        return true;
    }

    static bool SameBytes(Span<byte> left, Span<byte> right)
    {
        for (int i = 0; i < left.Length; i++)
        {
            if (left[i] != right[i])
                return false;
        }
        return true;
    }

    // Fill (or Clear, for a zero value) of 0 to 40 items: each one holds the
    // value's bytes, and the items around them are untouched.
    static bool FillsLikeALoop<T>(T value) where T : unmanaged
    {
        Span<T> items = stackalloc T[42];
        int size = Unsafe.SizeOf<T>();
        bool zero = true;
        for (int b = 0; b < size; b++)
            zero &= ByteOf(ref value, b) == 0;
        for (int count = 0; count <= 40; count++)
        {
            scoped Span<byte> all;
            // SAFETY: items holds 42 unmanaged values and the view stays in this loop.
            unsafe { all = MemoryMarshal.CreateSpan(ref Unsafe.As<T, byte>(ref items[0]), 42 * size); }
            for (int i = 0; i < all.Length; i++)
                all[i] = 0xAB;
            Span<T> middle = items.Slice(1, count);
            if (zero && count % 2 == 0)
                middle.Clear();
            else
                middle.Fill(value);
            for (int i = 0; i < all.Length; i++)
            {
                int item = i / size;
                byte want = item >= 1 && item <= count ? ByteOf(ref value, i % size) : (byte)0xAB;
                if (all[i] != want)
                    return false;
            }
        }
        return true;
    }

    static byte ByteOf<T>(ref T value, int index)
    {
        unsafe { return Unsafe.Add(ref Unsafe.As<T, byte>(ref value), index); } // SAFETY: callers pass an index below the size of T
    }

    // docs:native-buffer-use
    static bool GrowsAndFrees(int count)
    {
        // Dispose runs when the method returns, by any path.
        using var squares = new NativeBuffer<int>(count);
        unsafe
        {
            // SAFETY: each span is used before the next Resize.
            Span<int> items = squares.AsSpan();
            for (int i = 0; i < items.Length; i++)
                items[i] = i * i;

            squares.Resize(count * 2);
            items = squares.AsSpan();
            return items[count - 1] == (count - 1) * (count - 1)
                && items[count] == 0;
        }
    }
    // docs:end

    // docs:native-memory
    // The attributes are for .NET's analyzers; zero mode ignores them.
    [SupportedOSPlatform("linux"), SupportedOSPlatform("windows")]
    [UnsupportedOSPlatform("browser")]
    static bool AllocatesAndFrees(int count)
    {
        unsafe
        {
            // SAFETY: items is freed once, after its last use.
            int* items =
                (int*)NativeMemory.Alloc((nuint)count, sizeof(int));
            for (int i = 0; i < count; i++)
                items[i] = i * 3;
            bool kept = true;
            for (int i = 0; i < count; i++)
                kept &= items[i] == i * 3;
            NativeMemory.Free(items);
            return kept;
        }
    }
    // docs:end

    static bool AllocatesZeroed([ConstantExpected(Min = 1)] int count)
    {
        unsafe
        {
            long* items = (long*)NativeMemory.AllocZeroed((nuint)count, sizeof(long));
            bool zero = true;
            for (int i = 0; i < count; i++)
                zero &= items[i] == 0;
            NativeMemory.Free(items);
            byte* bytes = (byte*)NativeMemory.AllocZeroed((nuint)count);
            for (int i = 0; i < count; i++)
                zero &= bytes[i] == 0;
            NativeMemory.Free(bytes);
            return zero;
        }
    }

    static bool AllocatesNothing()
    {
        unsafe
        {
            void* empty = NativeMemory.Alloc(0);
            NativeMemory.Free(empty);
            NativeMemory.Free(null);
            return empty != null;
        }
    }

    // A zero element count or size is a zero-byte block: still a valid pointer.
    static bool AllocatesNoElements()
    {
        unsafe
        {
            void* noElements = NativeMemory.Alloc(0, 8);
            void* noSize = NativeMemory.AllocZeroed(8, 0);
            bool valid = noElements != null && noSize != null;
            NativeMemory.Free(noElements);
            NativeMemory.Free(noSize);
            return valid;
        }
    }

    // AllocZeroed must zero memory that a freed block left dirty, not only
    // fresh pages from the system.
    static bool ZeroesReusedMemory(int count)
    {
        unsafe
        {
            bool zero = true;
            for (int round = 0; round < 4; round++)
            {
                byte* dirty = (byte*)NativeMemory.Alloc((nuint)count);
                for (int i = 0; i < count; i++)
                    dirty[i] = 0xAB;
                NativeMemory.Free(dirty);
                byte* clean = (byte*)NativeMemory.AllocZeroed((nuint)count, 1);
                for (int i = 0; i < count; i++)
                    zero &= clean[i] == 0;
                NativeMemory.Free(clean);
            }
            return zero;
        }
    }

    // Blocks alive at once don't overlap, and freeing one leaves the other.
    static bool KeepsBlocksApart(int count)
    {
        unsafe
        {
            int* first = (int*)NativeMemory.Alloc((nuint)count, sizeof(int));
            int* second = (int*)NativeMemory.AllocZeroed((nuint)count, sizeof(int));
            for (int i = 0; i < count; i++)
            {
                first[i] = i;
                second[i] = -i - 1;
            }
            bool apart = first != second;
            for (int i = 0; i < count; i++)
                apart &= first[i] == i;
            NativeMemory.Free(second);
            for (int i = 0; i < count; i++)
                apart &= first[i] == i;
            NativeMemory.Free(first);
            return apart;
        }
    }

    // Clear, Copy and Fill, as memset and memmove: Copy allows overlap in
    // either direction.
    static bool ClearsCopiesFills(int count)
    {
        unsafe
        {
            byte* bytes = (byte*)NativeMemory.Alloc((nuint)count * 2);
            NativeMemory.Fill(bytes, (nuint)count * 2, 0xCD);
            bool ok = bytes[0] == 0xCD && bytes[count * 2 - 1] == 0xCD;
            NativeMemory.Clear(bytes + 1, (nuint)count - 2);
            ok &= bytes[0] == 0xCD && bytes[1] == 0 && bytes[count - 2] == 0 && bytes[count - 1] == 0xCD;
            for (int i = 0; i < count; i++)
                bytes[i] = (byte)i;
            NativeMemory.Copy(bytes, bytes + count, (nuint)count);
            for (int i = 0; i < count; i++)
                ok &= bytes[count + i] == (byte)i;
            NativeMemory.Copy(bytes, bytes + 3, (nuint)count); // up, overlapping
            for (int i = 0; i < count; i++)
                ok &= bytes[3 + i] == (byte)i;
            NativeMemory.Copy(bytes + 3, bytes + 1, (nuint)count); // down, overlapping
            for (int i = 0; i < count; i++)
                ok &= bytes[1 + i] == (byte)i;
            NativeMemory.Clear(bytes, 0);
            NativeMemory.Free(bytes);
            return ok;
        }
    }

    // Realloc keeps what fits as a block grows and shrinks; null is Alloc,
    // and 0 bytes is still a valid pointer.
    static bool Reallocates(int count)
    {
        unsafe
        {
            int* items = (int*)NativeMemory.Realloc(null, (nuint)count * sizeof(int));
            for (int i = 0; i < count; i++)
                items[i] = i * 7;
            items = (int*)NativeMemory.Realloc(items, (nuint)count * 4 * sizeof(int));
            bool ok = true;
            for (int i = 0; i < count; i++)
                ok &= items[i] == i * 7;
            for (int i = count; i < count * 4; i++)
                items[i] = -i;
            items = (int*)NativeMemory.Realloc(items, (nuint)(count / 2) * sizeof(int));
            for (int i = 0; i < count / 2; i++)
                ok &= items[i] == i * 7;
            items = (int*)NativeMemory.Realloc(items, 0);
            ok &= items != null;
            NativeMemory.Free(items);
            return ok;
        }
    }

    // AlignedRealloc keeps the bytes and the new alignment, also when the
    // alignment changes, which moves the data within the block.
    static bool ReallocatesAligned(int count)
    {
        unsafe
        {
            bool ok = true;
            byte* block = (byte*)NativeMemory.AlignedRealloc(null, (nuint)count, 16);
            for (int i = 0; i < count; i++)
                block[i] = (byte)(i * 5);
            int size = count;
            bool grow = true;
            // Up to 1 KB: an aligned block takes up to its alignment more,
            // and realloc may hold the old and the new block at once, in the
            // Uno R4's 32 KB.
            for (nuint alignment = 1024; alignment >= 1; alignment /= 2)
            {
                // Grows and shrinks in turn, alignment from 1 KB down to 1.
                int next = grow ? size * 3 : size / 2 + 1;
                grow = !grow;
                int kept = Math.Min(size, next);
                block = (byte*)NativeMemory.AlignedRealloc(block, (nuint)next, alignment);
                ok &= ((nuint)block & (alignment - 1)) == 0;
                for (int i = 0; i < kept; i++)
                    ok &= block[i] == (byte)(i * 5);
                for (int i = kept; i < next; i++)
                    block[i] = (byte)(i * 5);
                size = next;
            }
            block = (byte*)NativeMemory.AlignedRealloc(block, (nuint)size, 1024);
            for (int i = 0; i < size; i++)
                ok &= block[i] == (byte)(i * 5);
            ok &= ((nuint)block & 1023) == 0;
            NativeMemory.AlignedFree(block);
            return ok;
        }
    }

    // Every alignment from 1 to a page gives an aligned, zeroed, writable
    // block, whose neighbours are left alone; AlignedFree(null) does nothing.
    static bool AlignsBlocks(int count)
    {
        unsafe
        {
            bool ok = true;
            for (nuint alignment = 1; alignment <= 4096; alignment *= 2)
            {
                byte* first = (byte*)NativeMemory.AlignedAlloc((nuint)count, alignment);
                byte* second = (byte*)NativeMemory.AlignedAlloc((nuint)count, alignment);
                ok &= ((nuint)first & (alignment - 1)) == 0 && ((nuint)second & (alignment - 1)) == 0;
                for (int i = 0; i < count; i++)
                {
                    ok &= first[i] == 0 && second[i] == 0;
                    first[i] = 0x11;
                    second[i] = 0x22;
                }
                for (int i = 0; i < count; i++)
                    ok &= first[i] == 0x11 && second[i] == 0x22;
                NativeMemory.AlignedFree(second);
                NativeMemory.AlignedFree(first);
            }
            void* empty = NativeMemory.AlignedAlloc(0, 64);
            ok &= empty != null && ((nuint)empty & 63) == 0;
            NativeMemory.AlignedFree(empty);
            NativeMemory.AlignedFree(null);
            return ok;
        }
    }

    // Nothing reads these attributes, but code shared with .NET puts them on
    // every kind of member they allow, and may read their properties.
    [SupportedOSPlatform("macos")]
    sealed class PlatformOnly
    {
        [UnsupportedOSPlatform("browser")]
        public int Value { get; set; }

        [SupportedOSPlatform("linux"), UnsupportedOSPlatform("windows")]
        public static int Twice([ConstantExpected(Min = 0, Max = 8)] int shift) => 2 << shift >> 1;
    }

    static bool AttributesKeepTheirValues()
    {
        var supported = new SupportedOSPlatformAttribute("linux");
        var unsupported = new UnsupportedOSPlatformAttribute("browser");
        var expected = new ConstantExpectedAttribute { Min = 1, Max = 16 };
#pragma warning disable CA1416, CA1857 // Exercise the platform and constant attributes with runtime values.
        return supported.PlatformName == "linux" && unsupported.PlatformName == "browser"
            && expected.Min is int min && min == 1 && expected.Max is int max && max == 16
            && PlatformOnly.Twice(Opaque(3)) == 8 && new PlatformOnly { Value = 5 }.Value == 5;
#pragma warning restore CA1416, CA1857
    }

    public static int Main()
    {
        Check("Sqrt", Math.Sqrt(Opaque(2.0)) * Math.Sqrt(Opaque(2.0)) > 1.9999999999 && Math.Sqrt(Opaque(144.0)) == 12);
        Check("Abs", Math.Abs(Opaque(-3)) == 3 && Math.Abs(Opaque(-2.5)) == 2.5 && Math.Abs(-7L) == 7);
        Check("Min, Max", Math.Min(Opaque(3), 5) == 3 && Math.Max(Opaque(3), 5) == 5 && Math.Max(Opaque(-1.5), -2.5) == -1.5);
        double nan = Opaque(0.0) / Opaque(0.0);
        Check("Min and Max of NaN are NaN", double.IsNaN(Math.Min(nan, 1)) && double.IsNaN(Math.Min(1, nan))
            && double.IsNaN(Math.Max(nan, 1)) && double.IsNaN(Math.Max(1, nan)));
        Check("Min, Max: -0 is less than 0, whichever comes first",
            double.IsNegative(Math.Min(Opaque(0.0), Opaque(-0.0))) && double.IsNegative(Math.Min(Opaque(-0.0), Opaque(0.0)))
            && !double.IsNegative(Math.Max(Opaque(0.0), Opaque(-0.0))) && !double.IsNegative(Math.Max(Opaque(-0.0), Opaque(0.0)))
            // A constant -0 too: RyuJIT on x64 got Min(+0, -0.0) wrong when Min was [Intrinsic].
            && double.IsNegative(Math.Min(Opaque(0.0), -0.0)) && double.IsNegative(Math.Min(-0.0, Opaque(0.0)))
            && !double.IsNegative(Math.Max(Opaque(-0.0), 0.0)) && !double.IsNegative(Math.Max(0.0, Opaque(-0.0)))
            && !double.IsNegative(Math.Max(Opaque(0.0), -0.0)) && !double.IsNegative(Math.Max(-0.0, Opaque(0.0)))
            // Math's float overloads, which forward to MathF.
            && float.IsNegative(Math.Min(Opaque(0f), -0f)) && float.IsNegative(Math.Min(-0f, Opaque(0f)))
            && !float.IsNegative(Math.Max(Opaque(0f), -0f)) && !float.IsNegative(Math.Max(-0f, Opaque(0f)))
            && float.IsNaN(Math.Min(Opaque(0f) / Opaque(0f), 1f)) && float.IsNaN(Math.Max(1f, Opaque(0f) / Opaque(0f))));
        Check("Clamp", Math.Clamp(Opaque(15), 0, 10) == 10 && Math.Clamp(Opaque(-5), 0, 10) == 0 && Math.Clamp(Opaque(0.5), 0, 1) == 0.5);
        Check("Floor, Ceiling", Math.Floor(Opaque(-1.5)) == -2 && Math.Ceiling(Opaque(-1.5)) == -1 && Math.Floor(Opaque(2.9)) == 2);
        Check("Truncate", Math.Truncate(Opaque(-1.9)) == -1 && Math.Truncate(Opaque(1.9)) == 1);
        Check("Round: halves go to even", Math.Round(Opaque(2.5)) == 2 && Math.Round(Opaque(3.5)) == 4 && Math.Round(Opaque(-0.4)) == 0);
        Check("Pow, Exp, Log", Math.Pow(Opaque(2.0), 10) == 1024 && Near(Math.Log(Math.Exp(Opaque(3.0))), 3) && Near(Math.Log2(Opaque(8.0)), 3) && Near(Math.Log10(Opaque(1000.0)), 3));
        Check("Sin, Cos, Tan, Atan2", Near(Math.Sin(Opaque(Math.PI / 2)), 1) && Near(Math.Cos(Opaque(Math.PI)), -1) && Near(Math.Tan(Opaque(Math.PI / 4)), 1) && Near(Math.Atan2(Opaque(1.0), 1), Math.PI / 4));
        Section("Math");

        Check("Sqrt, Abs", MathF.Sqrt(Opaque(81f)) == 9 && MathF.Abs(Opaque(-1.5f)) == 1.5f);
        Check("Floor, Ceiling, Truncate, Round", MathF.Floor(Opaque(1.5f)) == 1 && MathF.Ceiling(Opaque(1.5f)) == 2 && MathF.Truncate(Opaque(-1.5f)) == -1 && MathF.Round(Opaque(2.5f)) == 2);
        float nanF = Opaque(0f) / Opaque(0f);
        Check("Min, Max", MathF.Min(Opaque(1f), 2f) == 1 && MathF.Max(Opaque(1f), 2f) == 2
            && float.IsNaN(MathF.Min(nanF, 1f)) && float.IsNaN(MathF.Min(1f, nanF))
            && float.IsNaN(MathF.Max(nanF, 1f)) && float.IsNaN(MathF.Max(1f, nanF)));
        Check("Min, Max: -0 is less than 0, whichever comes first",
            float.IsNegative(MathF.Min(Opaque(0f), Opaque(-0f))) && float.IsNegative(MathF.Min(Opaque(-0f), Opaque(0f)))
            && !float.IsNegative(MathF.Max(Opaque(0f), Opaque(-0f))) && !float.IsNegative(MathF.Max(Opaque(-0f), Opaque(0f)))
            && float.IsNegative(MathF.Min(Opaque(0f), -0f)) && float.IsNegative(MathF.Min(-0f, Opaque(0f)))
            && !float.IsNegative(MathF.Max(Opaque(-0f), 0f)) && !float.IsNegative(MathF.Max(0f, Opaque(-0f)))
            && !float.IsNegative(MathF.Max(Opaque(0f), -0f)) && !float.IsNegative(MathF.Max(-0f, Opaque(0f))));
        Check("Pow, Exp, Log", MathF.Pow(Opaque(3f), 2) == 9 && Near(MathF.Log(MathF.Exp(Opaque(2f))), 2));
        Check("Sin, Cos, Tanh", Near(MathF.Sin(Opaque(0f)), 0) && Near(MathF.Cos(Opaque(0f)), 1) && Near(MathF.Tanh(Opaque(0f)), 0));
        Section("MathF");

        double zero = Opaque(0.0);
        float zeroF = Opaque(0f);
        Check("NaN", double.IsNaN(zero / zero) && double.IsNaN(double.NaN) && !double.IsNaN(Opaque(1.0)) && float.IsNaN(zeroF / zeroF) && float.IsNaN(float.NaN));
        Check("infinities", double.IsPositiveInfinity(1 / zero) && double.IsNegativeInfinity(-1 / zero) && double.IsInfinity(Opaque(double.NegativeInfinity)) && float.IsPositiveInfinity(1 / zeroF) && float.IsInfinity(Opaque(float.NegativeInfinity)));
        Check("IsFinite", double.IsFinite(Opaque(double.MaxValue)) && !double.IsFinite(Opaque(double.NaN)) && !double.IsFinite(1 / zero) && float.IsFinite(Opaque(float.MinValue)) && !float.IsFinite(1 / zeroF));
        // The outer Opaque stores each result as a double or float: on DOS the
        // 387 computes with a wider exponent, so MaxValue * 2 only overflows,
        // and Epsilon / 2 only rounds to 0, once stored.
        Check("MaxValue overflows to infinity", double.IsPositiveInfinity(Opaque(Opaque(double.MaxValue) * 2)) && float.IsPositiveInfinity(Opaque(Opaque(float.MaxValue) * 2)));
        Check("Epsilon is the smallest subnormal", Opaque(Opaque(double.Epsilon) / 2) == 0 && double.IsSubnormal(Opaque(double.Epsilon)) && Opaque(Opaque(float.Epsilon) / 2) == 0 && float.IsSubnormal(Opaque(float.Epsilon)));
        Check("IsNormal, IsSubnormal", double.IsNormal(Opaque(1.0)) && !double.IsNormal(zero) && !double.IsSubnormal(zero) && float.IsNormal(Opaque(1f)) && !float.IsNormal(Opaque(float.Epsilon)));
        Check("IsNegative sees -0", double.IsNegative(Opaque(double.NegativeZero)) && !double.IsNegative(zero) && float.IsNegative(Opaque(float.NegativeZero)) && float.IsNegative(Opaque(-1f)));
        Check("Pi, E, Tau", double.Pi == Math.PI && double.E == Math.E && double.Tau == 2 * Math.PI && float.Pi == MathF.PI && float.Tau == 2 * float.Pi);
        Section("float and double");

        int counter = Opaque(10);
        Check("Increment returns the new value", Interlocked.Increment(ref counter) == 11 && counter == 11);
        Check("Decrement", Interlocked.Decrement(ref counter) == 10 && counter == 10);
        Check("Add", Interlocked.Add(ref counter, 32) == 42 && counter == 42);
        Check("Exchange returns the old value", Interlocked.Exchange(ref counter, 7) == 42 && counter == 7);
        Check("CompareExchange stores on a match", Interlocked.CompareExchange(ref counter, 8, 7) == 7 && counter == 8);
        Check("CompareExchange leaves a mismatch alone", Interlocked.CompareExchange(ref counter, 99, 7) == 8 && counter == 8);
        long big = 1L << 40;
        Check("64-bit Add and Increment", Interlocked.Add(ref big, 1L << 40) == 1L << 41 && Interlocked.Increment(ref big) == (1L << 41) + 1);
        Check("64-bit Exchange and CompareExchange", Interlocked.Exchange(ref big, -1) == (1L << 41) + 1 && Interlocked.CompareExchange(ref big, 5, -1) == -1 && big == 5);
        nint pointer = 100;
        Check("pointer-sized", Interlocked.CompareExchange(ref pointer, 200, 100) == 100 && Interlocked.Exchange(ref pointer, 300) == 200 && pointer == 300);
        Interlocked.MemoryBarrier();
        Section("Interlocked");

        int flag = 0;
        long wide = 0;
        bool done = false;
        nint address = 0;
        Volatile.Write(ref flag, 5);
        Volatile.Write(ref wide, 1L << 50);
        Volatile.Write(ref done, true);
        Volatile.Write(ref address, 77);
        Check("int", Volatile.Read(ref flag) == 5);
        Check("long", Volatile.Read(ref wide) == 1L << 50);
        Check("bool", Volatile.Read(ref done));
        Check("pointer-sized", Volatile.Read(ref address) == 77);
        Section("Volatile");

        // The runtime remembers a few classes per call site. Six classes here
        // go past that, so some of these calls take the cached path and some
        // the full search; the answers have to agree either way, however the
        // classes are ordered and repeated.
        IShape[] shapes =
        {
            (IShape)Opaque(new Triangle()), (IShape)Opaque(new Square()), (IShape)Opaque(new Pentagon()),
            (IShape)Opaque(new Hexagon()), (IShape)Opaque(new Heptagon()), (IShape)Opaque(new Octagon()),
        };
        Check("six classes through one call site", TotalSides(shapes) == 33);
        Check("again, now that the site has a cache", TotalSides(shapes) == 33);
        IShape[] reversed = new IShape[12];
        for (int i = 0; i < 6; i++)
        {
            reversed[i] = shapes[5 - i];
            reversed[6 + i] = shapes[5 - i];
        }
        Check("reversed and repeated", TotalSides(reversed) == 66);
        long many = 0;
        for (int round = 0; round < 10000; round++)
            many += TotalSides(shapes);
        Check("ten thousand rounds", many == 330000);
        Section("interface calls to many classes");

        // docs:extension-calls
        Vec v = Vec.Of(Opaque(3), Opaque(4));
        Check("extension method", v.Dot(Vec.Of(1, 1)) == 7);
        Check("extension property", v.LengthSquared == 25);
        Check("extension method in a block", v.Scale(2).LengthSquared == 100);
        Check("static extension members", Vec.Zero.IsZero && !v.IsZero);
        v.Translate(-3, -4);
        Check("by-reference extension", v.IsZero);
        // docs:end
        Section("extension members");

        // docs:union-calls
        Check("union holding the first case", ParseNumber(Opaque("123")) is Parsed { Value: 123 });
        Check("union holding the second case", ParseNumber(Opaque("12x")) is BadChar { Position: 2 });
        Check("switch on a union", ValueOrMinusOne(Opaque("42")) == 42 && ValueOrMinusOne(Opaque("4.2")) == -1);
        // docs:end
        Section("unions");

        // docs:caller-info
        // The compiler fills in caller-info parameters with constants.
        string? member = CallerMember();
        int first = CallerLine();
        int second = CallerLine();
        Check("CallerMemberName", member == "Main");
        Check("CallerLineNumber", first > 0 && second == first + 1);
        Check("CallerFilePath", CallerFile()?.EndsWith("Core.cs") == true);
        Check("CallerArgumentExpression", ArgumentText(first + 1) == "first + 1");
        // docs:end
        // This file doesn't define DEBUG, so the call and its arguments are gone.
        int evaluated = 0;
        System.Diagnostics.Debug.Assert(++evaluated < 0);
        Check("Debug.Assert without DEBUG is removed", evaluated == 0);
        Section("caller info");

        // Exceptions carry the exception that caused them.
        var inner = new FormatException("bad digits");
        var outer = new InvalidOperationException("could not read", inner);
        Check("InnerException", outer.InnerException == inner && outer.Message == "could not read");
        Check("no InnerException", new InvalidOperationException("x").InnerException == null);
        Check("InvalidCastException", new InvalidCastException("cast").Message == "cast");
        Section("inner exceptions");

        // Tuples of more than seven items: the eighth goes into Rest, a ValueTuple<T1>.
        var eight = (Opaque(1), 2, 3, 4, 5, 6, 7, Opaque(8));
        Check("tuple of 8", eight.Item1 == 1 && eight.Item8 == 8 && eight.Rest.Item1 == 8);
        var nine = (1, 2, 3, 4, 5, 6, 7, 8, Opaque(9));
        Check("tuple of 9", nine.Item9 == 9 && nine.Rest.Item2 == 9);
        Section("tuples");

        // docs:index-range
        int[] numbers = { 10, 20, 30, 40, 50 };
        Span<int> span = numbers;
        Check("^1 is the last element", span[^1] == 50 && span[^5] == 10);
        Check("a span's range is a Slice", span[1..^1].Length == 3);
        Check("open ends", span[..2][1] == 20 && span[3..][0] == 40);
        int[] copy = numbers[1..3];       // a new array
        copy[0] = 0;
        Check("an array's range copies", copy.Length == 2 && numbers[1] == 20);
        string text = Opaque("hello world");
        Check("a string's range copies", text[6..] == "world");
        Check("a span of a string doesn't",
            text.AsSpan()[..5].SequenceEqual("hello"));
        Index last = ^1;
        Range middle = 1..^1;
        Check("Index and Range print as written",
            last.ToString() == "^1" && middle.ToString() == "1..^1");
        Check("GetOffsetAndLength", middle.GetOffsetAndLength(5) == (1, 3));
        // docs:end
        Section("indices and ranges");

        // docs:default-comparers
        // The comparer for Point calls Point.Equals(Point): no boxing.
        var points = EqualityComparer<Point>.Default;
        long before = AllocatedBytes();
        bool same = points.Equals(new Point(1, 2), new Point(1, 2));
        bool different = points.Equals(new Point(1, 2), new Point(2, 1));
        Check("IEquatable<T> struct, compared without allocating",
            same && !different && AllocatedBytes() == before);
        // docs:end
        var signedEquality = EqualityComparer<Signed>.Default;
        before = AllocatedBytes();
        Check("enum equality without allocating",
            signedEquality.Equals(Signed.Negative, (Signed)Opaque(-1))
            && AllocatedBytes() == before);
        Check("Comparer<int>.Default",
            Comparer<int>.Default.Compare(Opaque(1), 2) < 0);
        Check("unsigned enum order",
            Comparer<Unsigned>.Default.Compare(Unsigned.High, Unsigned.Low) > 0);
        Check("signed enum order",
            Comparer<Signed>.Default.Compare(Signed.Negative, Signed.Positive) < 0);
        Check("Nullable: null first",
            Comparer<int?>.Default.Compare(null, 0) < 0
            && EqualityComparer<int?>.Default.Equals(3, Opaque(3)));
        Check("strings compare by code unit",
            Comparer<string>.Default.Compare("B", Opaque("a")) < 0
            && "abc".CompareTo(Opaque("abd")) < 0);
        Check("NaN goes first",
            Comparer<double>.Default.Compare(double.NaN, double.NegativeInfinity) < 0);
        Check("Comparer.Create",
            Comparer<int>.Create((a, b) => b - a).Compare(Opaque(1), 2) > 0);
        Section("comparers");

        var builder = new HashCode();
        builder.Add(1);
        builder.Add(2);
        Check("Combine is Add then ToHashCode",
            HashCode.Combine(1, 2) == builder.ToHashCode());
        builder.Add(3);
        builder.Add(4);
        Check("four or more values, likewise",
            HashCode.Combine(1, 2, 3, 4) == builder.ToHashCode());
        Check("order matters", HashCode.Combine(1, 2) != HashCode.Combine(2, 1));
        Check("null hashes as zero", HashCode.Combine<string?>(null) == HashCode.Combine(0));
        before = AllocatedBytes();
        int pointHash = HashCode.Combine(new Point(1, 2), Opaque(3));
        Check("a struct's hash code without allocating",
            pointHash != 0 && AllocatedBytes() == before);
        Section("HashCode");

        var clicks = new Counter();
        clicks.Value++;
        ref int count = ref clicks.Value;
        count += 2;
        Check("a ref to a struct's own field", clicks.Value == 3);
        Section("UnscopedRef");

        Check("CopyTo, overlapping either way", CopiesLikeALoop());
        Check("Fill and Clear, bytes", FillsLikeALoop<byte>(0x5A) && FillsLikeALoop<byte>(0));
        Check("Fill and Clear, short and int", FillsLikeALoop<short>(-2) && FillsLikeALoop(0x01020304) && FillsLikeALoop(0));
        Check("Fill and Clear, 3-byte struct", FillsLikeALoop(new Three { A = 1, B = 2, C = 3 }) && FillsLikeALoop(new Three()));
        Check("Fill and Clear, long and 24-byte struct",
            FillsLikeALoop(-1L) && FillsLikeALoop(new Big { A = 1, B = 0, C = 3 }) && FillsLikeALoop(new Big()));
        Span<long> sevens = stackalloc long[300];
        sevens.Fill(7);
        bool allSeven = true;
        foreach (long item in sevens)
            allSeven &= item == 7;
        sevens.Slice(10, 280).Clear();
        Check("big Fill and Clear", allSeven && sevens[9] == 7 && sevens[10] == 0 && sevens[289] == 0 && sevens[290] == 7);
        // Array.Clear zeroes the elements' bytes, by the element size the
        // array's type records: 3-byte structs and references too.
        Three[] threes = [new Three { A = 1, B = 2, C = 3 }, new Three { A = 4, B = 5, C = 6 }, new Three { A = 7, B = 8, C = 9 }];
        Array.Clear(threes, Opaque(1), 1);
        Check("Array.Clear(array, index, length)",
            threes[0].C == 3 && threes[1].A == 0 && threes[1].C == 0 && threes[2].A == 7);
        string[] words = ["a", "b"];
        Array.Clear(words);
        Check("Array.Clear(array)", words[0] == null && words[1] == null);
        // SequenceEqual<T>: by T's equality, length first.
        long[] threeSevens = [7, 7, 7];
        Check("SequenceEqual<T>", sevens.Slice(0, 3).SequenceEqual(threeSevens)
            && !sevens.Slice(8, 3).SequenceEqual(threeSevens) && !sevens.Slice(0, 2).SequenceEqual(threeSevens));
        int[] copied = new int[4];
        int[] input = [1, 3, 2];
        input.CopyTo(copied.AsSpan(1));
        Array.Sort(copied, static (a, b) => b.CompareTo(a));
        Check("copy to span and sort", copied[0] == 3 && copied[1] == 2 && copied[2] == 1 && copied[3] == 0);
        Check("short destination", Catch.Run(() => input.CopyTo(copied.AsSpan(2))) is ArgumentException);
        Check("null comparison", Catch.Run(() =>
            Array.Sort(input, (Comparison<int>)null!)) is ArgumentNullException);
        var comparisonError = new FormatException("comparison");
        Check("comparison exception", Catch.Run(() =>
            Array.Sort(input, (a, b) => throw comparisonError)) is InvalidOperationException sortError
            && sortError.InnerException == comparisonError
            && sortError.Message == "Failed to compare two elements in the array.");
        Check("inconsistent comparison", Catch.Run(() =>
            Array.Sort(input, static (a, b) => throw new IndexOutOfRangeException()))
            is ArgumentException { InnerException: null });
        Check("system exception hierarchy",
            Catch.Run(static () => throw new ArgumentException()) is SystemException
            && Catch.Run(static () => throw new System.IO.IOException()) is SystemException
            && Catch.Run(static () => throw new FormatException()) is SystemException
            && Catch.Run(static () => throw new Exception()) is not SystemException);
        Check("round to even", Convert.ToInt32(2.5) == 2 && Convert.ToInt32(-3.5) == -4
            && Convert.ToInt32(-2147483648.5) == int.MinValue);
        Check("rounded overflow", Catch.Run(() => Convert.ToInt32(2147483647.5)) is OverflowException
            && Catch.Run(() => Convert.ToInt32(double.NaN)) is OverflowException);
        var invalid = new System.IO.InvalidDataException("bad data", new Exception("cause"));
        Check("invalid data", invalid.Message == "bad data" && invalid.InnerException?.Message == "cause"
            && new System.IO.InvalidDataException().Message == "Found invalid data while decoding.");
        Section("span copy and fill");
#pragma warning disable CA1416, CA1857 // The native memory examples deliberately exercise both attributes.

        Array.Reverse(threes);
        Check("Array.Reverse preserves whole structs",
            threes[0].A == 7 && threes[0].C == 9 && threes[1].B == 0 && threes[2].C == 3);
        Array.Reverse((Array)threes);
        Check("untyped odd-sized structs",
            threes[0].A == 1 && threes[0].C == 3 && threes[1].B == 0 && threes[2].C == 9);
        int[] reverseRange = [0, 1, 2, 3, 4, 5];
        Array.Reverse(reverseRange, Opaque(1), 4);
        Check("Array.Reverse range", reverseRange[0] == 0 && reverseRange[1] == 4 && reverseRange[2] == 3
            && reverseRange[3] == 2 && reverseRange[4] == 1 && reverseRange[5] == 5);
        Array.Reverse(Array.Empty<int>());
        Array.Reverse(reverseRange, reverseRange.Length, 0);
        Array.Reverse((Array)reverseRange, 1, 4);
        Check("untyped range", reverseRange[0] == 0 && reverseRange[1] == 1 && reverseRange[4] == 4 && reverseRange[5] == 5);
        object?[] slots = new string?[] { "left", null, "right" };
        Array.Reverse((Array)slots);
        Check("untyped references", (string?)slots[0] == "right" && slots[1] == null && (string?)slots[2] == "left");
        Array.Reverse(slots);
        Check("covariant references", (string?)slots[0] == "left" && slots[1] == null && (string?)slots[2] == "right");
        IEqualityComparer<string>[] comparers = new IEqualityComparer<string>[2];
        comparers.AsSpan()[0] = ReferenceEqualityComparer.Instance;
        Array.Reverse(comparers);
        Check("contravariant comparer",
            comparers[0] == null && ReferenceEquals(comparers[1], ReferenceEqualityComparer.Instance));
        Array.Reverse((Array)comparers);
        Check("untyped contravariant comparer",
            comparers[1] == null && ReferenceEquals(comparers[0], ReferenceEqualityComparer.Instance));
        unsafe
        {
            Array.Reverse((Array)new int*[0]);
            Array.Reverse((Array)new int*[1]);
            int*[] pointers = new int*[2];
            int value = 1;
            pointers[1] = &value;
            Array.Reverse((Array)pointers, 1, 1);
            Array.Reverse((Array)pointers, 2, 0);
            Check("pointer ranges without swaps", pointers[0] == null && pointers[1] == &value);
        }
        Section("Array.Reverse");

        Check("Alloc, then Free", AllocatesAndFrees(Opaque(1000)));
        Check("AllocZeroed", AllocatesZeroed(Opaque(256))); // 2 KB of longs: the Uno R4 has 32 KB of RAM
#pragma warning restore CA1416, CA1857
        Check("Alloc(0) is a valid pointer, Free(null) does nothing", AllocatesNothing());
        Check("Alloc(0, n) and AllocZeroed(n, 0) are valid pointers", AllocatesNoElements());
        Check("AllocZeroed zeroes a freed block's memory", ZeroesReusedMemory(Opaque(4096)));
        Check("blocks alive at once are apart", KeepsBlocksApart(Opaque(256)));
        Check("platform and ConstantExpected attributes", AttributesKeepTheirValues());
        Check("a buffer that grows and frees itself", GrowsAndFrees(Opaque(100)));
        Check("AlignedAlloc, AlignedFree", AlignsBlocks(Opaque(100)));
        Check("Realloc keeps what fits", Reallocates(Opaque(256)));
        Check("AlignedRealloc keeps the bytes and the alignment", ReallocatesAligned(Opaque(100)));
        Check("Clear, Copy, Fill", ClearsCopiesFills(Opaque(200)));
        Section("NativeMemory");

        CheckMarshal();
        Section("Marshal");

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
            Console.WriteLine($"{s_failures} checks FAILED.");
        return s_failures;
    }
}
