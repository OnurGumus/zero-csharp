using System;

#nullable disable
namespace ZeroTest
{
    // What Number.Parsing.cs takes from the rest of zerocore.
    static unsafe partial class Number
    {
        internal static string FromChars(char* chars, int length) => new string(chars, 0, length);
        internal static ReadOnlySpan<char> AsSpan(string text) => text;
        // Number.cs isn't copied; only a current culture with symbols of its own uses this.
        internal static string IntegerToString(ulong raw, bool signed, int bits, string format, IFormatProvider provider) => throw new NotSupportedException();
    }

    // Runtime/HeldMemory.cs: .NET runs the finally blocks.
    static unsafe class HeldMemory
    {
        internal static void* Alloc(int count, int size) => System.Runtime.InteropServices.NativeMemory.Alloc((nuint)count, (nuint)size);
        internal static void Free(void* memory) => System.Runtime.InteropServices.NativeMemory.Free(memory);
    }

    // What the copied files ask of CultureInfo: the invariant culture.
    public class CultureInfo : IFormatProvider
    {
        public static CultureInfo CurrentCulture { get; } = new CultureInfo();
        public ZeroTest.NumberFormatInfo NumberFormat => ZeroTest.NumberFormatInfo.InvariantInfo;
        public object GetFormat(Type formatType) => null;
    }
}
