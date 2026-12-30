#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Buffers;
using System.Buffers.Text;
using System.Runtime.InteropServices;

namespace System
{
    // Hex, Base64 and decimal conversions, with .NET's names. The methods that return a string or
    // an array allocate it, and in zero mode it is never freed (unless an
    // object scope is open): in a loop, use the Try ones, which write into a
    // span you provide. Invalid text throws FormatException; the Try methods return false instead.
    public static class Convert
    {
        // ---- hex ----------------------------------------------------------

        public static string ToHexString(byte[] inArray) => ToHexString(new ReadOnlySpan<byte>(NotNull(inArray)));

        /// <summary>Two uppercase hex digits for each of length bytes from offset.</summary>
        public static string ToHexString(byte[] inArray, int offset, int length) => ToHexString(Range(inArray, offset, length));

        /// <summary>Two uppercase hex digits per byte: "0A1B".</summary>
        public static string ToHexString(ReadOnlySpan<byte> bytes) => ToHex(bytes, "0123456789ABCDEF");

        public static string ToHexStringLower(byte[] inArray) => ToHexStringLower(new ReadOnlySpan<byte>(NotNull(inArray)));

        /// <summary>Two lowercase hex digits for each of length bytes from offset.</summary>
        public static string ToHexStringLower(byte[] inArray, int offset, int length) => ToHexStringLower(Range(inArray, offset, length));

        private static byte[] NotNull(byte[] inArray) => inArray ?? throw new ArgumentNullException("inArray");

        // .NET's checks, in its order and with its messages.
        private static ReadOnlySpan<byte> Range(byte[] inArray, int offset, int length)
        {
            NotNull(inArray);
            ArgumentOutOfRangeException.ThrowIfNegative(length, "length");
            ArgumentOutOfRangeException.ThrowIfNegative(offset, "offset");
            if (offset > inArray.Length - length)
                throw new ArgumentOutOfRangeException("offset", offset,
                    "offset ('" + offset.ToString() + "') must be less than or equal to '" + (inArray.Length - length).ToString() + "'.");
            return new ReadOnlySpan<byte>(inArray, offset, length);
        }

        /// <summary>Two lowercase hex digits per byte: "0a1b".</summary>
        public static string ToHexStringLower(ReadOnlySpan<byte> bytes) => ToHex(bytes, "0123456789abcdef");

        public static bool TryToHexString(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten)
            => TryToHex(source, destination, out charsWritten, "0123456789ABCDEF");

        public static bool TryToHexStringLower(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten)
            => TryToHex(source, destination, out charsWritten, "0123456789abcdef");

        public static byte[] FromHexString(string s)
        {
            if (s == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 's')");
            return FromHexString(MemoryMarshal.CreateSpan(ref s.FirstChar, s.Length));
        }

        /// <summary>The bytes that pairs of hex digits (either case) stand for.</summary>
        public static byte[] FromHexString(ReadOnlySpan<char> chars)
        {
            if (chars.Length % 2 != 0)
                throw new FormatException("The input is not a valid hex string as its length is not a multiple of 2.");
            byte[] result = new byte[chars.Length / 2];
            if (FromHexString(chars, result, out _, out _) != OperationStatus.Done)
                throw new FormatException("The input is not a valid hex string as it contains a non-hex character.");
            return result;
        }

        /// <summary>
        /// Decodes pairs of hex digits into <paramref name="destination"/>, as far
        /// as it can: InvalidData at a character that isn't a hex digit,
        /// NeedMoreData for an odd last digit, DestinationTooSmall when it's full.
        /// </summary>
        public static OperationStatus FromHexString(ReadOnlySpan<char> source, Span<byte> destination, out int charsConsumed, out int bytesWritten)
        {
            int i = 0, o = 0;
            OperationStatus status = OperationStatus.Done;
            while (source.Length - i >= 2)
            {
                if (o == destination.Length)
                {
                    status = OperationStatus.DestinationTooSmall;
                    break;
                }
                int high = HexValue(source[i]), low = HexValue(source[i + 1]);
                if ((high | low) < 0)
                {
                    status = OperationStatus.InvalidData;
                    break;
                }
                destination[o++] = (byte)(high << 4 | low);
                i += 2;
            }
            if (status == OperationStatus.Done && i < source.Length)
                status = HexValue(source[i]) < 0 ? OperationStatus.InvalidData : OperationStatus.NeedMoreData;
            charsConsumed = i;
            bytesWritten = o;
            return status;
        }

        private static string ToHex(ReadOnlySpan<byte> bytes, string digits)
        {
            string result = string.Allocate(bytes.Length * 2);
            TryToHex(bytes, MemoryMarshal.CreateSpan(ref result.FirstChar, result.Length), out _, digits);
            return result;
        }

        private static bool TryToHex(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten, string digits)
        {
            if (destination.Length / 2 < source.Length)
            {
                charsWritten = 0;
                return false;
            }
            for (int i = 0; i < source.Length; i++)
            {
                destination[2 * i] = digits[source[i] >> 4];
                destination[2 * i + 1] = digits[source[i] & 15];
            }
            charsWritten = source.Length * 2;
            return true;
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return -1;
        }

        // ---- Base64 -------------------------------------------------------

        public static string ToBase64String(byte[] inArray) => ToBase64String(new ReadOnlySpan<byte>(inArray));

        public static string ToBase64String(ReadOnlySpan<byte> bytes)
        {
            string result = string.Allocate(Base64.GetMaxEncodedToUtf8Length(bytes.Length));
            Base64Core.Encode(bytes, MemoryMarshal.CreateSpan(ref result.FirstChar, result.Length), out _, out _, true);
            return result;
        }

        public static bool TryToBase64Chars(ReadOnlySpan<byte> bytes, Span<char> chars, out int charsWritten)
        {
            if (Base64Core.Encode(bytes, chars, out _, out charsWritten, true) == OperationStatus.Done)
                return true;
            charsWritten = 0;
            return false;
        }

        public static byte[] FromBase64String(string s)
        {
            if (s == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 's')");
            return FromBase64CharArray(MemoryMarshal.CreateSpan(ref s.FirstChar, s.Length));
        }

        public static bool TryFromBase64String(string s, Span<byte> bytes, out int bytesWritten)
        {
            if (s == null)
            {
                bytesWritten = 0;
                return false;
            }
            return TryFromBase64Chars(MemoryMarshal.CreateSpan(ref s.FirstChar, s.Length), bytes, out bytesWritten);
        }

        public static bool TryFromBase64Chars(ReadOnlySpan<char> chars, Span<byte> bytes, out int bytesWritten)
        {
            if (Base64Core.Decode(chars, bytes, out _, out bytesWritten, true) == OperationStatus.Done)
                return true;
            bytesWritten = 0;
            return false;
        }

        private static byte[] FromBase64CharArray(ReadOnlySpan<char> chars)
        {
            const string InvalidBase64 = "The input is not a valid Base-64 string as it contains a non-base 64 character, "
                + "more than two padding characters, or an illegal character among the padding characters.";
            int length = Base64Core.DecodedLength(chars);
            if (length < 0)
                throw new FormatException(InvalidBase64);
            byte[] result = new byte[length];
            if (Base64Core.Decode(chars, result, out _, out _, true) != OperationStatus.Done)
                throw new FormatException(InvalidBase64);
            return result;
        }

        // ---- decimal ------------------------------------------------------

        // To an integer: rounded half to even first, then OverflowException
        // if it doesn't fit (the casts truncate instead).
        public static sbyte ToSByte(decimal value) => (sbyte)decimal.Round(value, 0);
        public static byte ToByte(decimal value) => (byte)decimal.Round(value, 0);
        public static short ToInt16(decimal value) => (short)decimal.Round(value, 0);
        public static ushort ToUInt16(decimal value) => (ushort)decimal.Round(value, 0);
        // Keep integer calls unambiguous between decimal and double.
        public static int ToInt32(int value) => value;
        public static int ToInt32(uint value) => checked((int)value);
        public static int ToInt32(long value) => checked((int)value);
        public static int ToInt32(ulong value) => checked((int)value);
        public static int ToInt32(double value)
        {
            double rounded = Math.Round(value);
            if (rounded >= int.MinValue && rounded <= int.MaxValue)
                return (int)rounded;
            throw new OverflowException("Value was either too large or too small for an Int32.");
        }

        public static int ToInt32(decimal value) => (int)decimal.Round(value, 0);
        public static uint ToUInt32(decimal value) => (uint)decimal.Round(value, 0);
        public static long ToInt64(decimal value) => (long)decimal.Round(value, 0);
        public static ulong ToUInt64(decimal value) => (ulong)decimal.Round(value, 0);
        public static float ToSingle(decimal value) => (float)value;
        public static double ToDouble(decimal value) => (double)value;
        public static bool ToBoolean(decimal value) => value != 0;
        public static char ToChar(decimal value) => throw InvalidCast("Decimal", "Char");
        public static DateTime ToDateTime(decimal value) => throw InvalidCast("Decimal", "DateTime");
        public static string ToString(decimal value) => value.ToString();
        public static string ToString(decimal value, IFormatProvider? provider) => value.ToString(provider);

        public static decimal ToDecimal(bool value) => value ? 1 : 0;
        public static decimal ToDecimal(sbyte value) => value;
        public static decimal ToDecimal(byte value) => value;
        public static decimal ToDecimal(short value) => value;
        public static decimal ToDecimal(ushort value) => value;
        public static decimal ToDecimal(int value) => value;
        public static decimal ToDecimal(uint value) => value;
        public static decimal ToDecimal(long value) => value;
        public static decimal ToDecimal(ulong value) => value;
        public static decimal ToDecimal(float value) => (decimal)value;
        public static decimal ToDecimal(double value) => (decimal)value;
        public static decimal ToDecimal(decimal value) => value;
        public static decimal ToDecimal(char value) => throw InvalidCast("Char", "Decimal");
        public static decimal ToDecimal(DateTime value) => throw InvalidCast("DateTime", "Decimal");

        // NumberStyles.Number in the current culture (or the provider's); null
        // is 0.
        public static decimal ToDecimal(string? value) => value == null ? 0 : decimal.Parse(value, System.Globalization.NumberStyles.Number, null);
        public static decimal ToDecimal(string? value, IFormatProvider? provider) => value == null ? 0 : decimal.Parse(value, System.Globalization.NumberStyles.Number, provider);

        private static InvalidCastException InvalidCast(string from, string to) =>
            new InvalidCastException("Invalid cast from '" + from + "' to '" + to + "'.");
    }
}
