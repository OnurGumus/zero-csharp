#nullable enable annotations
using System.Diagnostics.CodeAnalysis;
using Internal.Runtime.CompilerHelpers;
using System.Runtime.CompilerServices;

namespace System.Text
{
    // Text to bytes and back: Encoding.UTF8, ASCII, Latin1, Unicode (UTF-16
    // little-endian), BigEndianUnicode and UTF32, with .NET's members and
    // results, invalid input included. What doesn't fit becomes a
    // replacement, as with .NET's default fallbacks: a lone surrogate becomes
    // U+FFFD (EF BF BD in UTF-8); bytes that aren't valid become U+FFFD, one
    // for each maximal invalid sequence, as .NET does; ASCII writes and reads
    // '?' for anything above 0x7F; Latin1 writes a similar Latin-1 character
    // where .NET has one (Ā as A) and '?' otherwise. An encoding made with
    // throwOnInvalidBytes: true throws a fallback exception instead.
    //
    // On success the span and pointer overloads allocate nothing. Those returning a
    // byte[], char[] or string allocate it, and in zero mode it is never
    // freed: in a loop, encode into a span (stackalloc or an arena's).
    //
    // A destination too small throws, as in .NET; TryGetBytes
    // and TryGetChars return false instead.
    //
    // There are no configurable fallback objects, and no code pages
    // besides these. Classes outside zerocore can't derive from Encoding.
    public abstract unsafe class Encoding
    {
        // Each encoding is made by a static constructor of its own, on first
        // use: what a static constructor makes is allocated outside any object
        // scope a program has open then (lib/Arena.cs), where a cache filled
        // inside one would be freed with it. One class each keeps the others
        // out of programs that don't use them.
        private static class Utf8Bom { internal static readonly Encoding Value = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true); }
        private static class Utf8NoBom { internal static readonly Encoding Value = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false); }
        private static class Ascii { internal static readonly Encoding Value = new ASCIIEncoding(); }
        private static class Latin1One { internal static readonly Encoding Value = new Latin1Encoding(); }
        private static class Utf16 { internal static readonly Encoding Value = new UnicodeEncoding(bigEndian: false, byteOrderMark: true); }
        private static class Utf16BigEndian { internal static readonly Encoding Value = new UnicodeEncoding(bigEndian: true, byteOrderMark: true); }
        private static class Utf32 { internal static readonly Encoding Value = new UTF32Encoding(bigEndian: false, byteOrderMark: true); }
        private static class Utf32BigEndian { internal static readonly Encoding Value = new UTF32Encoding(bigEndian: true, byteOrderMark: true); }

        // Only constructors that accept a strictness flag link the exception
        // types and message formatting. The usual Encoding.UTF8 etc. use
        // the parameterless constructor, even on the smallest targets.
        private readonly bool _throwOnInvalid;
        private static delegate*<byte*, int, int, void> s_fallback;

        private protected Encoding() { }

        private protected Encoding(bool throwOnInvalid)
        {
            _throwOnInvalid = throwOnInvalid;
            if (throwOnInvalid)
                s_fallback = &ThrowFallback;
        }

        // UTF-8 that writes a byte order mark where a preamble is asked for
        // (GetPreamble); GetBytes never writes one.
        public static Encoding UTF8 => Utf8Bom.Value;

        // UTF-8 without a byte order mark, as .NET (Core) has it.
        public static Encoding Default => Utf8NoBom.Value;

        public Encoder GetEncoder() => new Encoder(this);
        public Decoder GetDecoder() => new Decoder(this);

        public static Encoding ASCII => Ascii.Value;

        public static Encoding Latin1 => Latin1One.Value;

        public static Encoding Unicode => Utf16.Value;

        public static Encoding BigEndianUnicode => Utf16BigEndian.Value;

        public static Encoding UTF32 => Utf32.Value;

        // 65001, 20127, 28591, 1200, 1201, 12000 or 12001, and 0 for Default;
        // any other code page throws what .NET throws without an encoding
        // provider.
        public static Encoding GetEncoding(int codepage)
        {
            switch (codepage)
            {
                case 0: return Default;
                case 65001: return UTF8;
                case 20127: return ASCII;
                case 28591: return Latin1;
                case 1200: return Unicode;
                case 1201: return BigEndianUnicode;
                case 12000: return UTF32;
                case 12001: return Utf32BigEndian.Value;
            }
            if ((uint)codepage > 65535)
                throw new ArgumentOutOfRangeException(nameof(codepage), "Valid values are between 0 and 65535, inclusive.");
            // The default ANSI, OEM, Mac and thread code pages and symbol.
            if (codepage is 1 or 2 or 3 or 42)
                throw new ArgumentException(codepage + " is not a supported code page.", nameof(codepage));
            if (codepage == 65000)
                throw new NotSupportedException(NoUtf7);
            throw new NotSupportedException("No data is available for encoding " + codepage + "." + NoProvider);
        }

        private const string NoProvider = " For information on defining a custom encoding, see the documentation for the Encoding.RegisterProvider method.";
        private const string NoUtf7 = "Support for UTF-7 is disabled. See https://aka.ms/dotnet-warnings/SYSLIB0001 for more information.";

        // The names .NET knows UTF-7 by: GetEncoding throws NotSupportedException
        // for them, not ArgumentException.
        internal static bool IsUtf7Name(string name)
            => NameIs(name, "utf-7") || NameIs(name, "unicode-1-1-utf-7") || NameIs(name, "unicode-2-0-utf-7")
                || NameIs(name, "csunicode11utf7") || NameIs(name, "x-unicode-1-1-utf-7") || NameIs(name, "x-unicode-2-0-utf-7");

        // By the names .NET knows these encodings by, ignoring case:
        // "utf-8", "us-ascii", "iso-8859-1", "utf-16", "utf-16BE", "utf-32", ...
        public static Encoding GetEncoding(string name)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            Encoding? found = Find(name);
            if (found == null && IsUtf7Name(name))
                throw new NotSupportedException(NoUtf7);
            if (found == null)
                throw new ArgumentException("'" + name + "' is not a supported encoding name." + NoProvider, nameof(name));
            return found;
        }

        // GetEncoding(name) without the throw: null for a name zerocore
        // doesn't have (lib/XDocument.cs keeps its default encoding then).
        internal static Encoding? Find(string name)
        {
            if (NameIs(name, "utf-8") || NameIs(name, "unicode-1-1-utf-8") || NameIs(name, "unicode-2-0-utf-8")
                || NameIs(name, "x-unicode-1-1-utf-8") || NameIs(name, "x-unicode-2-0-utf-8"))
                return UTF8;
            if (NameIs(name, "us-ascii") || NameIs(name, "ascii") || NameIs(name, "us") || NameIs(name, "ansi_x3.4-1968")
                || NameIs(name, "ansi_x3.4-1986") || NameIs(name, "cp367") || NameIs(name, "csascii") || NameIs(name, "ibm367")
                || NameIs(name, "iso-ir-6") || NameIs(name, "iso646-us") || NameIs(name, "iso_646.irv:1991"))
                return ASCII;
            if (NameIs(name, "iso-8859-1") || NameIs(name, "latin1") || NameIs(name, "l1") || NameIs(name, "cp819")
                || NameIs(name, "csisolatin1") || NameIs(name, "ibm819") || NameIs(name, "iso-ir-100") || NameIs(name, "iso8859-1")
                || NameIs(name, "iso_8859-1") || NameIs(name, "iso_8859-1:1987"))
                return Latin1;
            if (NameIs(name, "utf-16") || NameIs(name, "utf-16le") || NameIs(name, "unicode") || NameIs(name, "ucs-2")
                || NameIs(name, "iso-10646-ucs-2"))
                return Unicode;
            if (NameIs(name, "utf-16be") || NameIs(name, "unicodefffe"))
                return BigEndianUnicode;
            if (NameIs(name, "utf-32") || NameIs(name, "utf-32le"))
                return UTF32;
            if (NameIs(name, "utf-32be"))
                return Utf32BigEndian.Value;
            return null;
        }

        // ASCII letters compared without case; name is lower case.
        private static bool NameIs(string text, string name)
        {
            if (text == null || text.Length != name.Length)
                return false;
            for (int i = 0; i < name.Length; i++)
            {
                if (char.ToLowerInvariant(text[i]) != name[i])
                    return false;
            }
            return true;
        }

        public abstract int CodePage { get; }

        // The IANA name: "utf-8", "us-ascii", "utf-16", ...
        public abstract string WebName { get; }

        public abstract string EncodingName { get; }

        public string BodyName => WebName;

        public string HeaderName => WebName;

        public virtual bool IsSingleByte => false;

        // The byte order mark that starts a file in this encoding, if it
        // writes one; empty otherwise.
        public virtual ReadOnlySpan<byte> Preamble => default;

        public byte[] GetPreamble() => Preamble.Length == 0 ? new byte[0] : ToArray(Preamble);

        // The most bytes charCount chars can become, and the most chars
        // byteCount bytes can become (both count one unfinished character
        // from before, as .NET does).
        public abstract int GetMaxByteCount(int charCount);

        public abstract int GetMaxCharCount(int byteCount);

        // What each encoding implements. capacity -1 counts without writing;
        // otherwise each returns the number written, or -1 if it didn't fit.
        // Counting returns -1 too when the count doesn't fit in an int.
        internal abstract int Encode(char* chars, int charCount, byte* bytes, int capacity, int at = 0);

        internal abstract int Decode(byte* bytes, int byteCount, char* chars, int capacity, int at = 0);

        // Bytes

        public int GetByteCount(char* chars, int count)
        {
            CheckPointer(chars, nameof(chars), count);
            CheckCount(count, nameof(count));
            return Counted(Encode(chars, count, null, -1));
        }

        public int GetByteCount(ReadOnlySpan<char> chars) => GetByteCount(chars, 0);

        // For Encoder and Decoder, which pass a text piece by piece: `at` is
        // where the piece starts, for the exception of a strict encoding.
        internal int GetByteCount(ReadOnlySpan<char> chars, int at)
        {
            fixed (char* c = chars)
                return Counted(Encode(c, chars.Length, null, -1, at));
        }

        // More bytes than an int holds (from 0x40000000 UTF-16 characters, or
        // 0x2AAAAAAB that UTF-8 makes 3 bytes each). .NET has a different
        // exception for UTF-8, and its count wraps for UTF-32.
        private int Counted(int count)
        {
            if (count < 0)
                Fail(CodePage == 65001 ? Failure.Overflow : Failure.TooManyChars, nameof(count));
            return count;
        }

        public int GetByteCount(string s) => GetByteCount(Slice(s, 0, s == null ? 0 : s.Length));

        public int GetByteCount(string s, int index, int count) => GetByteCount(Slice(s, index, count));

        public int GetByteCount(char[] chars)
        {
            CheckNull(chars, nameof(chars));
            return GetByteCount(new ReadOnlySpan<char>(chars));
        }

        public int GetByteCount(char[] chars, int index, int count) => GetByteCount(Slice(chars, nameof(chars), index, count));

        public int GetBytes(char* chars, int charCount, byte* bytes, int byteCount)
        {
            CheckPointer(chars, nameof(chars), charCount);
            CheckPointer(bytes, nameof(bytes), byteCount);
            CheckCount(charCount, nameof(charCount));
            CheckCount(byteCount, nameof(byteCount));
            return Written(Encode(chars, charCount, bytes, byteCount), "bytes");
        }

        public int GetBytes(ReadOnlySpan<char> chars, Span<byte> bytes)
        {
            fixed (char* c = chars)
            fixed (byte* b = bytes)
                return Written(Encode(c, chars.Length, b, bytes.Length), "bytes");
        }

        public bool TryGetBytes(ReadOnlySpan<char> chars, Span<byte> bytes, out int bytesWritten) =>
            TryGetBytes(chars, bytes, 0, out bytesWritten);
        internal bool TryGetBytes(ReadOnlySpan<char> chars, Span<byte> bytes, int at, out int bytesWritten)
        {
            fixed (char* c = chars)
            fixed (byte* b = bytes)
            {
                int written = Encode(c, chars.Length, b, bytes.Length, at);
                bytesWritten = written < 0 ? 0 : written;
                return written >= 0;
            }
        }

        public byte[] GetBytes(string s) => GetBytes(Slice(s, 0, s == null ? 0 : s.Length));

        public byte[] GetBytes(string s, int index, int count) => GetBytes(Slice(s, index, count));

        public byte[] GetBytes(char[] chars)
        {
            CheckNull(chars, nameof(chars));
            return GetBytes(new ReadOnlySpan<char>(chars));
        }

        public byte[] GetBytes(char[] chars, int index, int count) => GetBytes(Slice(chars, nameof(chars), index, count));

        public int GetBytes(string s, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            CheckNull(s, nameof(s));
            CheckNull(bytes, nameof(bytes));
            CheckRange(s.Length, nameof(s), charIndex, nameof(charIndex), charCount, nameof(charCount));
            CheckIndex(byteIndex, nameof(byteIndex), bytes.Length);
            return GetBytes(new ReadOnlySpan<char>(ref Unsafe.Add(ref s.FirstChar, charIndex), charCount),
                new Span<byte>(bytes, byteIndex, bytes.Length - byteIndex));
        }

        public int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            CheckNull(chars, nameof(chars));
            CheckNull(bytes, nameof(bytes));
            CheckRange(chars.Length, nameof(chars), charIndex, nameof(charIndex), charCount, nameof(charCount));
            CheckIndex(byteIndex, nameof(byteIndex), bytes.Length);
            return GetBytes(new ReadOnlySpan<char>(chars, charIndex, charCount),
                new Span<byte>(bytes, byteIndex, bytes.Length - byteIndex));
        }

        private byte[] GetBytes(ReadOnlySpan<char> chars)
        {
            byte[] result = new byte[GetByteCount(chars)];
            GetBytes(chars, result);
            return result;
        }

        // Chars

        public int GetCharCount(byte* bytes, int count)
        {
            CheckPointer(bytes, nameof(bytes), count);
            CheckCount(count, nameof(count));
            return Decode(bytes, count, null, -1);
        }

        public int GetCharCount(ReadOnlySpan<byte> bytes) => GetCharCount(bytes, 0);
        internal int GetCharCount(ReadOnlySpan<byte> bytes, int at)
        {
            fixed (byte* b = bytes)
                return Decode(b, bytes.Length, null, -1, at);
        }

        public int GetCharCount(byte[] bytes)
        {
            CheckNull(bytes, nameof(bytes));
            return GetCharCount(new ReadOnlySpan<byte>(bytes));
        }

        public int GetCharCount(byte[] bytes, int index, int count) => GetCharCount(Slice(bytes, nameof(bytes), index, count));

        public int GetChars(byte* bytes, int byteCount, char* chars, int charCount)
        {
            CheckPointer(bytes, nameof(bytes), byteCount);
            CheckPointer(chars, nameof(chars), charCount);
            CheckCount(byteCount, nameof(byteCount));
            CheckCount(charCount, nameof(charCount));
            return Written(Decode(bytes, byteCount, chars, charCount), "chars");
        }

        public int GetChars(ReadOnlySpan<byte> bytes, Span<char> chars)
        {
            fixed (byte* b = bytes)
            fixed (char* c = chars)
                return Written(Decode(b, bytes.Length, c, chars.Length), "chars");
        }

        public bool TryGetChars(ReadOnlySpan<byte> bytes, Span<char> chars, out int charsWritten) =>
            TryGetChars(bytes, chars, 0, out charsWritten);
        internal bool TryGetChars(ReadOnlySpan<byte> bytes, Span<char> chars, int at, out int charsWritten)
        {
            fixed (byte* b = bytes)
            fixed (char* c = chars)
            {
                int written = Decode(b, bytes.Length, c, chars.Length, at);
                charsWritten = written < 0 ? 0 : written;
                return written >= 0;
            }
        }

        public char[] GetChars(byte[] bytes)
        {
            CheckNull(bytes, nameof(bytes));
            return GetChars(new ReadOnlySpan<byte>(bytes));
        }

        public char[] GetChars(byte[] bytes, int index, int count) => GetChars(Slice(bytes, nameof(bytes), index, count));

        public int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            CheckNull(bytes, nameof(bytes));
            CheckNull(chars, nameof(chars));
            CheckRange(bytes.Length, nameof(bytes), byteIndex, nameof(byteIndex), byteCount, nameof(byteCount));
            CheckIndex(charIndex, nameof(charIndex), chars.Length);
            return GetChars(new ReadOnlySpan<byte>(bytes, byteIndex, byteCount),
                new Span<char>(chars, charIndex, chars.Length - charIndex));
        }

        private char[] GetChars(ReadOnlySpan<byte> bytes)
        {
            char[] result = new char[GetCharCount(bytes)];
            GetChars(bytes, result);
            return result;
        }

        // Strings

        public string GetString(ReadOnlySpan<byte> bytes)
        {
            fixed (byte* b = bytes)
                return GetString(b, bytes.Length);
        }

        public string GetString(byte* bytes, int byteCount)
        {
            CheckPointer(bytes, nameof(bytes), byteCount);
            CheckCount(byteCount, nameof(byteCount));
            int length = Decode(bytes, byteCount, null, -1);
            if (length == 0)
                return "";
            string result = string.Allocate(length);
            fixed (char* c = result)
                Decode(bytes, byteCount, c, length);
            return result;
        }

        public string GetString(byte[] bytes)
        {
            CheckNull(bytes, nameof(bytes));
            return GetString(new ReadOnlySpan<byte>(bytes));
        }

        public string GetString(byte[] bytes, int index, int count) => GetString(Slice(bytes, nameof(bytes), index, count));

        // Bytes in one encoding as bytes in another.
        public static byte[] Convert(Encoding srcEncoding, Encoding dstEncoding, byte[] bytes)
        {
            CheckNull(bytes, nameof(bytes));
            return Convert(srcEncoding, dstEncoding, bytes, 0, bytes.Length);
        }

        public static byte[] Convert(Encoding srcEncoding, Encoding dstEncoding, byte[] bytes, int index, int count)
        {
            CheckNull(srcEncoding, nameof(srcEncoding));
            CheckNull(dstEncoding, nameof(dstEncoding));
            return dstEncoding.GetBytes(srcEncoding.GetChars(bytes, index, count));
        }

        // Equal when they write and read the same: the same code page, byte
        // order mark and handling of invalid input.
        public override bool Equals(object? value)
            => value is Encoding other && other.CodePage == CodePage && other.Preamble.Length == Preamble.Length
                && other._throwOnInvalid == _throwOnInvalid;

        public override int GetHashCode() => CodePage + (Preamble.Length << 16) + (_throwOnInvalid ? 1 << 24 : 0);

        public override string ToString() => EncodingName;

        // For the encodings.

        private protected void InvalidChar(int value, int index)
        {
            if (s_fallback != null && _throwOnInvalid)
                s_fallback(null, value, index);
        }

        private protected void InvalidBytes(byte* bytes, int index, int count)
        {
            if (s_fallback != null && _throwOnInvalid)
                s_fallback(bytes, count, index);
        }

        // A null pointer denotes a lone UTF-16 code unit on the way out.
        // On the way in, copy just the invalid sequence (one to four bytes)
        // before the caller's buffer goes away.
        private static void ThrowFallback(byte* bytes, int value, int index)
        {
            if (bytes == null)
                throw new EncoderFallbackException((char)value, index);
            var invalid = new byte[value];
            for (int i = 0; i < value; i++)
                invalid[i] = bytes[i];
            throw new DecoderFallbackException(invalid, index);
        }

        private static int Written(int written, string name)
        {
            if (written < 0)
                Fail(Failure.TooSmall, name);
            return written;
        }

        private static byte[] ToArray(ReadOnlySpan<byte> span)
        {
            byte[] result = new byte[span.Length];
            span.CopyTo(result);
            return result;
        }

        // Wrong arguments throw as in .NET, with its parameter names, so that
        // Catch.Run can go on after them. .NET words some of the messages
        // differently from one encoding to another: these are UTF-8's.
        private protected enum Failure { Null, Negative, Range, Index, TooManyChars, TooManyBytes, Overflow, TooSmall }

        // The exceptions are only in programs with a Catch.Run
        // (ArgumentFailure).
        [DoesNotReturn]
        private protected static void Fail(Failure failure, string name)
        {
            if (System.Runtime.CatchFrames.s_throw != null && ArgumentFailure.MayAllocate)
                throw Exception(failure, name);
            switch (failure)
            {
                case Failure.Null: ArgumentFailure.Stop(RuntimeFailure.ArgumentNull, "Encoding: an argument is null"); break;
                case Failure.TooSmall: ArgumentFailure.Stop(RuntimeFailure.Argument, "Encoding: the destination is too small"); break;
                case Failure.TooManyChars:
                case Failure.TooManyBytes:
                    ArgumentFailure.Stop(RuntimeFailure.ArgumentOutOfRange, "Encoding: the number of bytes doesn't fit in an int"); break;
                case Failure.Overflow: ArgumentFailure.Stop(RuntimeFailure.Argument, "Encoding: the number of bytes doesn't fit in an int"); break;
                default: ArgumentFailure.Stop(RuntimeFailure.ArgumentOutOfRange, "Encoding: an index or count is out of range"); break;
            }
        }

        private static Exception Exception(Failure failure, string name) => failure switch
        {
            Failure.Null => new ArgumentNullException(name),
            Failure.Negative => new ArgumentOutOfRangeException(name, "Non-negative number required."),
            Failure.Range => new ArgumentOutOfRangeException(name, "Index and count must refer to a location within the buffer."),
            Failure.Index => new ArgumentOutOfRangeException(name,
                "Index was out of range. Must be non-negative and less than or equal to the size of the collection."),
            Failure.TooManyChars => new ArgumentOutOfRangeException(name,
                "Too many characters. The resulting number of bytes is larger than what can be returned as an int."),
            Failure.TooManyBytes => new ArgumentOutOfRangeException(name,
                "Too many bytes. The resulting number of chars is larger than what can be returned as an int."),
            Failure.Overflow => new ArgumentException("Conversion buffer overflow."),
            _ => new ArgumentException(name == "bytes"
                ? "The output byte buffer is too small to contain the encoded data."
                : "The output char buffer is too small to contain the decoded characters.", name),
        };

        // For the encodings' GetMaxByteCount and GetMaxCharCount.
        private protected static void CheckMax(int count, int limit, Failure failure, string name)
        {
            if (count < 0)
                Fail(Failure.Negative, name);
            if (count >= limit)
                Fail(failure, name);
        }

        private static void CheckNull(object value, string name)
        {
            if (value == null)
                Fail(Failure.Null, name);
        }

        private static ReadOnlySpan<char> Slice(string s, int index, int count)
        {
            CheckNull(s, nameof(s));
            CheckRange(s.Length, nameof(index), index, nameof(index), count, nameof(count));
            return new ReadOnlySpan<char>(ref Unsafe.Add(ref s.FirstChar, index), count);
        }

        private static ReadOnlySpan<T> Slice<T>(T[] array, string name, int index, int count)
        {
            CheckNull(array, name);
            CheckRange(array.Length, name, index, nameof(index), count, nameof(count));
            return new ReadOnlySpan<T>(array, index, count);
        }

        // A null pointer with a count of 0 is an empty span's: allowed here.
        // Pointers are checked before counts, as in .NET.
        private static void CheckPointer(void* pointer, string name, int count)
        {
            if (pointer == null && count != 0)
                Fail(Failure.Null, name);
        }

        private static void CheckCount(int count, string name)
        {
            if (count < 0)
                Fail(Failure.Negative, name);
        }

        private static void CheckRange(int length, string name, int index, string indexName, int count, string countName)
        {
            if (index < 0)
                Fail(Failure.Negative, indexName);
            if (count < 0)
                Fail(Failure.Negative, countName);
            if (index > length - count)
                Fail(Failure.Range, name);
        }

        private static void CheckIndex(int index, string name, int length)
        {
            if ((uint)index > (uint)length)
                Fail(Failure.Index, name);
        }
    }
}
