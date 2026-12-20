using System.Runtime.InteropServices;
using System.Text;

namespace System
{
    internal static unsafe partial class Number
    {
        // UTF-8 needs at least one byte per UTF-16 code unit. Stop as
        // soon as even the character representation no longer fits.
        internal static bool TryFormatUtf8<T>(T value, Span<byte> destination, out int bytesWritten,
            ReadOnlySpan<char> format, IFormatProvider? provider) where T : ISpanFormattable
        {
            Span<char> chars = stackalloc char[128];
            char* heap = null;
            try
            {
                int written;
                while (!value.TryFormat(chars, out written, format, provider))
                {
                    if (chars.Length >= destination.Length)
                    {
                        bytesWritten = 0;
                        return false;
                    }
                    int length = chars.Length > destination.Length / 2 ? destination.Length : chars.Length * 2;
                    NativeMemory.Free(heap);
                    heap = null;
                    heap = (char*)NativeMemory.Alloc((nuint)length, sizeof(char));
                    chars = new Span<char>(heap, length);
                }
                return Encoding.UTF8.TryGetBytes(chars.Slice(0, written), destination, out bytesWritten);
            }
            finally { NativeMemory.Free(heap); }
        }
    }
}
