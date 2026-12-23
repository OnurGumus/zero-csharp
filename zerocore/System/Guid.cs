#nullable enable annotations
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace System
{
    // A 128-bit identifier, with .NET's members, layout, results and messages
    // (ported from dotnet/runtime's Guid.cs, MIT). The fields are .NET's: an
    // int, two shorts and eight bytes, so ToByteArray, the constructors and
    // the hash give .NET's bytes and numbers.
    //
    // NewGuid (version 4) and CreateVersion7 take 16 random bytes from the
    // system, through the C library's getentropy, as .NET does on Unix (see
    // ../lib/CryptoRandom.cs for what each target answers). Where there is no
    // source of randomness (DOS, microcontrollers, the C64) they throw
    // CryptographicException, as .NET does when its source fails. Everything
    // else (parsing, formatting, comparing) works everywhere.
    //
    // Parsing takes .NET's five formats (D, N, B, P, X) with its compatibility
    // quirks ("0x" and "+" inside D's groups, whitespace anywhere in X) and
    // gives the same exception for the same mistake. UTF-8 text is parsed by
    // the same code, one byte to one char, with UTF-8 whitespace where .NET
    // trims or skips it.
    public readonly partial struct Guid : ISpanFormattable, IComparable, IComparable<Guid>, IEquatable<Guid>, IKeepsNoArgument
    {
        private const byte Variant10xxMask = 0xC0;
        private const byte Variant10xxValue = 0x80;
        private const ushort VersionMask = 0xF000;
        private const ushort Version4Value = 0x4000;
        private const ushort Version7Value = 0x7000;

        public static readonly Guid Empty;

        public static Guid AllBitsSet => new Guid(uint.MaxValue, ushort.MaxValue, ushort.MaxValue, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF);

        private readonly int _a;
        private readonly short _b;
        private readonly short _c;
        private readonly byte _d;
        private readonly byte _e;
        private readonly byte _f;
        private readonly byte _g;
        private readonly byte _h;
        private readonly byte _i;
        private readonly byte _j;
        private readonly byte _k;

        public Guid(byte[] b) : this(new ReadOnlySpan<byte>(b ?? throw new ArgumentNullException("b"))) { }

        public Guid(ReadOnlySpan<byte> b) : this(b, false) { }

        public Guid(ReadOnlySpan<byte> b, bool bigEndian)
        {
            if (b.Length != 16)
                throw new ArgumentException("Byte array for Guid must be exactly 16 bytes long.", "b");
            // Every target here is little-endian, as .NET's layout of the fields is.
            unsafe
            {
                // SAFETY: b holds exactly 16 bytes, the size of a Guid.
                this = Unsafe.ReadUnaligned<Guid>(in MemoryMarshal.GetReference(b));
            }
            if (bigEndian)
                this = Swapped();
        }

        // _a, _b and _c the other way round. BinaryPrimitives' swap is a 386's
        // in the DOS build (its bswap is a 486 instruction).
        private Guid Swapped() =>
            new Guid(BinaryPrimitives.ReverseEndianness(_a), BinaryPrimitives.ReverseEndianness(_b), BinaryPrimitives.ReverseEndianness(_c),
                _d, _e, _f, _g, _h, _i, _j, _k);

        public Guid(uint a, ushort b, ushort c, byte d, byte e, byte f, byte g, byte h, byte i, byte j, byte k)
            : this((int)a, (short)b, (short)c, d, e, f, g, h, i, j, k) { }

        public Guid(int a, short b, short c, byte[] d)
        {
            if (d == null)
                throw new ArgumentNullException("d");
            if (d.Length != 8)
                throw new ArgumentException("Byte array for Guid must be exactly 8 bytes long.", "d");
            _a = a;
            _b = b;
            _c = c;
            _d = d[0];
            _e = d[1];
            _f = d[2];
            _g = d[3];
            _h = d[4];
            _i = d[5];
            _j = d[6];
            _k = d[7];
        }

        public Guid(int a, short b, short c, byte d, byte e, byte f, byte g, byte h, byte i, byte j, byte k)
        {
            _a = a;
            _b = b;
            _c = c;
            _d = d;
            _e = e;
            _f = f;
            _g = g;
            _h = h;
            _i = i;
            _j = j;
            _k = k;
        }

        public Guid(string g)
        {
            if (g == null)
                throw new ArgumentNullException("g");
            Parser p = new Parser(ThrowStyle.All);
            p.ParseAny(Number.AsSpan(g));
            this = p.ToGuid();
        }

        public int Variant => _d >> 4;

        public int Version => (ushort)_c >> 12;

        // --- New values ---

        [DllImport("*")]
        private static extern unsafe int getentropy(byte* buffer, nuint length);

        public static unsafe Guid NewGuid()
        {
            Guid g;
            // SAFETY: getentropy fills the 16 bytes of the local g, at most 256 a call.
            if (getentropy((byte*)&g, 16) != 0)
                throw new CryptographicException();
            return g.WithVersion(Version4Value);
        }

        public static Guid CreateVersion7() => CreateVersion7(DateTimeOffset.UtcNow);

        public static Guid CreateVersion7(DateTimeOffset timestamp)
        {
            Guid random = NewGuid();
            long unixMilliseconds = timestamp.ToUnixTimeMilliseconds();
            ArgumentOutOfRangeException.ThrowIfNegative(unixMilliseconds, "timestamp");
            return new Guid((int)(unixMilliseconds >> 16), (short)unixMilliseconds, random._c,
                random._d, random._e, random._f, random._g, random._h, random._i, random._j, random._k).WithVersion(Version7Value);
        }

        // The version in the top four bits of _c, and the 10xx variant in _d.
        private Guid WithVersion(ushort version) =>
            new Guid(_a, _b, (short)((_c & ~VersionMask) | version), (byte)((_d & ~Variant10xxMask) | Variant10xxValue),
                _e, _f, _g, _h, _i, _j, _k);

        // --- Bytes ---

        public byte[] ToByteArray()
        {
            byte[] bytes = new byte[16];
            Write(bytes, false);
            return bytes;
        }

        public byte[] ToByteArray(bool bigEndian)
        {
            byte[] bytes = new byte[16];
            Write(bytes, bigEndian);
            return bytes;
        }

        public bool TryWriteBytes(Span<byte> destination)
        {
            if (destination.Length < 16)
                return false;
            Write(destination, false);
            return true;
        }

        public bool TryWriteBytes(Span<byte> destination, bool bigEndian, out int bytesWritten)
        {
            if (destination.Length < 16)
            {
                bytesWritten = 0;
                return false;
            }
            Write(destination, bigEndian);
            bytesWritten = 16;
            return true;
        }

        // Callers check that d holds 16 bytes.
        private void Write(Span<byte> d, bool bigEndian)
        {
            unsafe
            {
                // SAFETY: every caller has checked d.Length >= 16, a Guid's size.
                Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(d), bigEndian ? Swapped() : this);
            }
        }

        // --- Equality and order ---

        // .NET's: the four 32-bit words of the (little-endian) layout, XORed.
        public override int GetHashCode() =>
            _a ^ ((ushort)_b | _c << 16) ^ (_d | _e << 8 | _f << 16 | _g << 24) ^ (_h | _i << 8 | _j << 16 | _k << 24);

        public override bool Equals(object? o) => o is Guid g && Equals(g);

        public bool Equals(Guid g) =>
            _a == g._a && _b == g._b && _c == g._c && _d == g._d && _e == g._e && _f == g._f
            && _g == g._g && _h == g._h && _i == g._i && _j == g._j && _k == g._k;

        public static bool operator ==(Guid a, Guid b) => a.Equals(b);
        public static bool operator !=(Guid a, Guid b) => !a.Equals(b);

        public int CompareTo(object? value)
        {
            if (value == null)
                return 1;
            if (value is not Guid other)
                throw new ArgumentException("Object must be of type GUID.", "value");
            return CompareTo(other);
        }

        // Field by field, each as unsigned: .NET's order, not the bytes' order.
        public int CompareTo(Guid value)
        {
            if (value._a != _a) return (uint)_a < (uint)value._a ? -1 : 1;
            if (value._b != _b) return (ushort)_b < (ushort)value._b ? -1 : 1;
            if (value._c != _c) return (ushort)_c < (ushort)value._c ? -1 : 1;
            if (value._d != _d) return _d < value._d ? -1 : 1;
            if (value._e != _e) return _e < value._e ? -1 : 1;
            if (value._f != _f) return _f < value._f ? -1 : 1;
            if (value._g != _g) return _g < value._g ? -1 : 1;
            if (value._h != _h) return _h < value._h ? -1 : 1;
            if (value._i != _i) return _i < value._i ? -1 : 1;
            if (value._j != _j) return _j < value._j ? -1 : 1;
            if (value._k != _k) return _k < value._k ? -1 : 1;
            return 0;
        }

        public static bool operator <(Guid left, Guid right) => left.CompareTo(right) < 0;
        public static bool operator <=(Guid left, Guid right) => left.CompareTo(right) <= 0;
        public static bool operator >(Guid left, Guid right) => left.CompareTo(right) > 0;
        public static bool operator >=(Guid left, Guid right) => left.CompareTo(right) >= 0;

        // --- Formatting ---

        public override string ToString() => ToString(null, null);

        public string ToString(string? format) => ToString(format, null);

        // The provider is ignored, as in .NET.
        public string ToString(string? format, IFormatProvider? provider)
        {
            int code = format == null ? 36 : FormattedLength(Number.AsSpan(format));
            string result = string.Allocate(code & 0xFF);
            FormatInto(MemoryMarshal.CreateSpan(ref result.FirstChar, code & 0xFF), code);
            return result;
        }

        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default)
        {
            int code = FormattedLength(format), length = code & 0xFF;
            if (destination.Length < length)
            {
                charsWritten = 0;
                return false;
            }
            FormatInto(destination, code);
            charsWritten = length;
            return true;
        }

        bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
            => TryFormat(destination, out charsWritten, format);

        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default)
        {
            int code = FormattedLength(format), length = code & 0xFF;
            if (utf8Destination.Length < length)
            {
                bytesWritten = 0;
                return false;
            }
            Span<char> chars = stackalloc char[68];
            FormatInto(chars, code);
            for (int n = 0; n < length; n++)
                utf8Destination[n] = (byte)chars[n];
            bytesWritten = length;
            return true;
        }

        // The length in the low byte: 36 for D, 32 for N, 38 for B and P, 68
        // for X; 0x100 marks B's braces.
        private static int FormattedLength(ReadOnlySpan<char> format)
        {
            if (format.Length == 0)
                return 36;
            if (format.Length == 1)
            {
                switch (format[0] | 0x20)
                {
                    case 'd': return 36;
                    case 'n': return 32;
                    case 'b': return 38 | 0x100;
                    case 'p': return 38;
                    case 'x': return 68;
                }
            }
            throw BadFormat();
        }

        private static FormatException BadFormat() =>
            new FormatException("Format string can be only \"D\", \"d\", \"N\", \"n\", \"P\", \"p\", \"B\", \"b\", \"X\" or \"x\".");

        // The big-endian bytes are in the order every format prints them:
        //   D  dddddddd-dddd-dddd-dddd-dddddddddddd    (N without dashes,
        //   B and P the same in braces or parentheses)
        //   X  {0xdddddddd,0xdddd,0xdddd,{0xdd,0xdd,0xdd,0xdd,0xdd,0xdd,0xdd,0xdd}}
        private unsafe void FormatInto(Span<char> destination, int code)
        {
            byte* bytes = stackalloc byte[16];
            // SAFETY: bytes has room for the 16 bytes.
            Write(new Span<byte>(bytes, 16), true);
            int length = code & 0xFF;
            bool x = length == 68, dashes = length == 36 || length == 38;
            char close = length != 38 ? '\0' : (code & 0x100) != 0 ? '}' : ')';
            // SAFETY: every caller has checked that destination holds length chars.
            fixed (char* start = destination)
            {
                char* p = start;
                if (x)
                    *p++ = '{';
                else if (close != 0)
                    *p++ = close == '}' ? '{' : '(';
                for (int i = 0; i < 16; i++)
                {
                    if (x)
                    {
                        if (i == 0 || i == 4 || i == 6 || i >= 8)
                        {
                            if (i > 0)
                                *p++ = ',';
                            if (i == 8)
                                *p++ = '{';
                            *p++ = '0';
                            *p++ = 'x';
                        }
                    }
                    else if (dashes && (i == 4 || i == 6 || i == 8 || i == 10))
                        *p++ = '-';
                    *p++ = HexDigit(bytes[i] >> 4);
                    *p++ = HexDigit(bytes[i] & 0xF);
                }
                if (x)
                {
                    *p++ = '}';
                    *p = '}';
                }
                else if (close != 0)
                    *p = close;
            }
        }

        private static char HexDigit(int digit) => (char)(digit < 10 ? '0' + digit : 'a' - 10 + digit);

        // --- Parsing ---

        public static Guid Parse(string input)
        {
            if (input == null)
                throw new ArgumentNullException("input");
            return Parse(Number.AsSpan(input));
        }

        public static Guid Parse(ReadOnlySpan<char> input)
        {
            Parser p = new Parser(ThrowStyle.AllButOverflow);
            p.ParseAny(input);
            return p.ToGuid();
        }

        public static Guid Parse(ReadOnlySpan<byte> utf8Text)
        {
            Parser p = new Parser(ThrowStyle.AllButOverflow);
            p.ParseUtf8(utf8Text);
            return p.ToGuid();
        }

        public static Guid Parse(string s, IFormatProvider? provider) => Parse(s);
        public static Guid Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);
        public static Guid Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

        public static bool TryParse(string? input, out Guid result)
        {
            if (input == null)
            {
                result = default;
                return false;
            }
            return TryParse(Number.AsSpan(input), out result);
        }

        public static bool TryParse(ReadOnlySpan<char> input, out Guid result)
        {
            Parser p = new Parser(ThrowStyle.None);
            bool ok = p.ParseAny(input);
            result = ok ? p.ToGuid() : default;
            return ok;
        }

        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out Guid result)
        {
            Parser p = new Parser(ThrowStyle.None);
            bool ok = p.ParseUtf8(utf8Text);
            result = ok ? p.ToGuid() : default;
            return ok;
        }

        public static bool TryParse(string? s, IFormatProvider? provider, out Guid result) => TryParse(s, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out Guid result) => TryParse(s, out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out Guid result) => TryParse(utf8Text, out result);

        public static Guid ParseExact(string input, string format)
        {
            if (input == null)
                throw new ArgumentNullException("input");
            if (format == null)
                throw new ArgumentNullException("format");
            return ParseExact(Number.AsSpan(input), Number.AsSpan(format));
        }

        public static Guid ParseExact(ReadOnlySpan<char> input, ReadOnlySpan<char> format)
        {
            Parser p = new Parser(ThrowStyle.AllButOverflow);
            if (format.Length != 1 || !p.ParseExact(Trim(input), format[0]))
                throw BadFormat();
            return p.ToGuid();
        }

        public static bool TryParseExact(string input, string format, out Guid result)
        {
            if (input == null)
            {
                result = default;
                return false;
            }
            return TryParseExact(Number.AsSpan(input), Number.AsSpan(format), out result);
        }

        public static bool TryParseExact(ReadOnlySpan<char> input, ReadOnlySpan<char> format, out Guid result)
        {
            Parser p = new Parser(ThrowStyle.None);
            bool ok = format.Length == 1 && input.Length >= 32 && p.ParseExact(Trim(input), format[0]);
            result = ok ? p.ToGuid() : default;
            return ok;
        }

        private static ReadOnlySpan<char> Trim(ReadOnlySpan<char> s)
        {
            int start = 0, end = s.Length;
            while (start < end && char.IsWhiteSpace(s[start]))
                start++;
            while (end > start && char.IsWhiteSpace(s[end - 1]))
                end--;
            return s.Slice(start, end - start);
        }

        private enum ThrowStyle : byte { None, All, AllButOverflow }

        private enum Failure
        {
            ExtraJunkAtEnd, BraceAfterLastNumber, Brace, Comma, Dashes, EndBrace, HexPrefix,
            InvalidChar, InvLen, Unrecognized, OverflowByte, OverflowUInt32,
        }

        // Text to parse, UTF-16 or UTF-8, read in place: a UTF-8 byte reads
        // as the char of the same number, so lengths and positions are the
        // bytes', as in .NET.
        // One span of bytes either way (UTF-16 as its little-endian bytes,
        // as every target here is), so that passing one copies little.
        private readonly ref struct Text
        {
            private readonly ReadOnlySpan<byte> _raw;
            public readonly bool Utf8;

            public Text(ReadOnlySpan<char> chars)
            {
                _raw = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<char, byte>(ref MemoryMarshal.GetReference(chars)), chars.Length * 2);
                Utf8 = false;
            }

            public Text(ReadOnlySpan<byte> bytes) { _raw = bytes; Utf8 = true; }

            public int Length => Utf8 ? _raw.Length : _raw.Length >> 1;

            // Not inlined: read everywhere, and a 6502 has little room.
            public char this[int i]
            {
                [MethodImpl(MethodImplOptions.NoInlining)]
                get => Utf8 ? (char)_raw[i] : (char)(_raw[2 * i] | _raw[2 * i + 1] << 8);
            }

            public Text Slice(int start, int length) =>
                Utf8 ? new Text(_raw.Slice(start, length)) : new Text(_raw.Slice(2 * start, 2 * length), false);

            private Text(ReadOnlySpan<byte> raw, bool utf8) { _raw = raw; Utf8 = utf8; }
        }

        // Reads text as if its whitespace weren't there (skip), going forward;
        // a step back starts again from the beginning, which X's parsing does
        // once a group. .NET copies the text without its whitespace instead:
        // in zero mode that copy would stay allocated.
        private ref struct Cursor
        {
            private readonly Text _text;
            private readonly bool _skip;
            public readonly int Length;
            private int _logical, _physical;

            public Cursor(Text text, int length, bool skip)
            {
                _text = text;
                _skip = skip;
                Length = length;
                _logical = 0;
                _physical = skip ? Skip(text, 0) : 0;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public char At(int k)
            {
                if (!_skip)
                    return _text[k];
                if (k < _logical)
                {
                    _logical = 0;
                    _physical = Skip(_text, 0);
                }
                for (; _logical < k; _logical++)
                    _physical = Skip(_text, _physical + 1);
                return _text[_physical];
            }

            private static int Skip(in Text text, int p)
            {
                int n;
                while (p < text.Length && (n = WhiteSpaceAt(text, p, text.Length)) > 0)
                    p += n;
                return p;
            }
        }

        // .NET's GuidResult: the value as it is parsed, and whether a failure
        // throws.
        private struct Parser
        {
            private Guid _value;
            private readonly ThrowStyle _throwStyle;

            public Parser(ThrowStyle throwStyle) { this = default; _throwStyle = throwStyle; }

            public Guid ToGuid() => _value;

            private bool Fail(Failure failure)
            {
                if (_throwStyle == ThrowStyle.None)
                    return false;
                if (failure == Failure.OverflowUInt32 && _throwStyle == ThrowStyle.All)
                    throw new OverflowException("Value was either too large or too small for a UInt32.");
                throw new FormatException(failure switch
                {
                    Failure.ExtraJunkAtEnd => "Additional non-parsable characters are at the end of the string.",
                    Failure.BraceAfterLastNumber => "Could not find a brace, or the length between the previous token and the brace was zero (i.e., '0x,'etc.).",
                    Failure.Brace => "Expected {0xdddddddd, etc}.",
                    Failure.Comma => "Could not find a comma, or the length between the previous token and the comma was zero (i.e., '0x,'etc.).",
                    Failure.Dashes => "Dashes are in the wrong position for GUID parsing.",
                    Failure.EndBrace => "Could not find the ending brace.",
                    Failure.HexPrefix => "Expected 0x prefix.",
                    Failure.InvalidChar => "Guid string should only contain hexadecimal characters.",
                    Failure.InvLen => "Guid should contain 32 digits with 4 dashes (xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx).",
                    _ => "Unrecognized Guid format.",
                });
            }

            public bool ParseUtf8(ReadOnlySpan<byte> utf8) => ParseAny(new Text(utf8));

            public bool ParseAny(ReadOnlySpan<char> s) => ParseAny(new Text(s));

            private bool ParseAny(Text t)
            {
                // Trimmed: char.IsWhiteSpace's whitespace, or UTF-8's (as .NET's TrimUtf8).
                int start = 0, end = t.Length, n;
                while (start < end && (n = WhiteSpaceAt(t, start, end)) > 0)
                    start += n;
                while (end > start && (n = WhiteSpaceBefore(t, start, end)) > 0)
                    end -= n;
                t = t.Slice(start, end - start);
                if (t.Length < 32)
                    return Fail(Failure.Unrecognized);
                if (t[0] == '{' && t[9] != '-')
                    return ParseX(t);
                return t[0] switch
                {
                    '(' => ParseP(t),
                    '{' => ParseB(t),
                    _ => t[8] == '-' ? ParseD(t) : ParseN(t),
                };
            }

            public bool ParseExact(ReadOnlySpan<char> s, char format)
            {
                Text t = new Text(s);
                return (format | 0x20) switch
                {
                    'd' => ParseD(t),
                    'n' => ParseN(t),
                    'b' => ParseB(t),
                    'p' => ParseP(t),
                    'x' => ParseX(t),
                    _ => false,
                };
            }

            private bool ParseB(in Text s)
            {
                if (s.Length != 38 || s[0] != '{' || s[37] != '}')
                    return Fail(Failure.InvLen);
                return ParseD(s.Slice(1, 36));
            }

            private bool ParseP(in Text s)
            {
                if (s.Length != 38 || s[0] != '(' || s[37] != ')')
                    return Fail(Failure.InvLen);
                return ParseD(s.Slice(1, 36));
            }

            private bool ParseN(in Text s)
            {
                if (s.Length != 32)
                    return Fail(Failure.InvLen);
                return DecodeHex(s, false) || Fail(Failure.InvalidChar);
            }

            private bool ParseD(in Text s)
            {
                if (s.Length != 36 || s[8] != '-' || s[13] != '-' || s[18] != '-' || s[23] != '-')
                    return Fail(s.Length != 36 ? Failure.InvLen : Failure.Dashes);
                return DecodeHex(s, true) || ParseDCompat(s) || Fail(Failure.InvalidChar);
            }

            // The 16 bytes of N's 32 hex digits, or of D's with the dashes
            // between; false if any isn't a hex digit.
            private bool DecodeHex(in Text s, bool dashes)
            {
                Span<byte> bytes = stackalloc byte[16];
                int bad = 0;
                for (int i = 0; i < 16; i++)
                {
                    int at = 2 * i;
                    if (dashes)
                        at += (i >= 4 ? 1 : 0) + (i >= 6 ? 1 : 0) + (i >= 8 ? 1 : 0) + (i >= 10 ? 1 : 0);
                    int value = HexValue(s[at]) << 4 | HexValue(s[at + 1]);
                    bad |= value;
                    bytes[i] = (byte)value;
                }
                if (bad < 0)
                    return false;
                _value = new Guid(bytes, true);
                return true;
            }

            // .NET's compatibility forms of D: each of the first five groups
            // may start with "+" and/or "0x", counted in its length ("0x34"
            // for four digits). The last eight digits never took a prefix:
            // plain hex. (.NET tries this only for text with an x, X or +;
            // without one it fails here anyway, as DecodeHex did.)
            private bool ParseDCompat(in Text s)
            {
                Span<byte> bytes = stackalloc byte[16];
                Cursor c = new Cursor(s, s.Length, false);
                bool overflow = false;
                for (int group = 0; group < 5; group++)
                {
                    // Groups at 0 (8 long), 9, 14, 19 and 24 (4 long), into
                    // bytes 0-3, 4-5, 6-7, 8-9 and 10-11.
                    int start = group == 0 ? 0 : 4 + 5 * group, at = group == 0 ? 0 : 2 + 2 * group;
                    if (!ParseHex(ref c, start, group == 0 ? 8 : 4, out uint value, ref overflow))
                        return false;
                    Put(bytes, at, value, group == 0 ? 4 : 2);
                }
                for (int i = 12; i < 16; i++)
                {
                    int value = HexValue(s[2 * i + 4]) << 4 | HexValue(s[2 * i + 5]);
                    if (value < 0)
                        return false;
                    bytes[i] = (byte)value;
                }
                _value = new Guid(bytes, true);
                return true;
            }

            // {0xdddddddd,0xdddd,0xdddd,{0xdd,0xdd,0xdd,0xdd,0xdd,0xdd,0xdd,0xdd}},
            // with whitespace allowed anywhere, groups of any length, and the
            // checks, in their order, and overflow rules of .NET's.
            private bool ParseX(in Text t)
            {
                // The length without whitespace; UTF-8 text must be valid
                // UTF-8, all of it, before anything else.
                int length = 0;
                for (int i = 0; i < t.Length;)
                {
                    int n = WhiteSpaceAt(t, i, t.Length);
                    if (n == 0)
                    {
                        if ((n = t.Utf8 ? Utf8Length(t, i) : 1) == 0)
                            return Fail(Failure.InvalidChar);
                        length += n;
                    }
                    i += n;
                }
                Cursor s = new Cursor(t, length, true);

                if (s.Length == 0 || s.At(0) != '{')
                    return Fail(Failure.Brace);
                // Eleven groups: three numbers, then eight bytes in braces.
                // Each starts at the "0x" after the previous one's comma.
                Span<byte> bytes = stackalloc byte[16];
                int numStart = 0, numLen = 0;
                bool overflow = false;
                for (int group = 0; group < 11; group++)
                {
                    if (group == 3)
                    {
                        if ((uint)s.Length <= (uint)(numStart + numLen + 1) || s.At(numStart + numLen + 1) != '{')
                            return Fail(Failure.Brace);
                        numLen++;
                    }
                    if (!IsHexPrefix(ref s, numStart + numLen + 1))
                        return Fail(Failure.HexPrefix);
                    numStart += numLen + 3;
                    numLen = IndexOf(ref s, numStart, group < 10 ? ',' : '}');
                    if (numLen <= 0)
                        return Fail(group < 10 ? Failure.Comma : Failure.BraceAfterLastNumber);
                    // The three numbers overflow only past 32 bits, as
                    // .NET's first version had it; the bytes past 8.
                    if (!ParseHex(ref s, numStart, numLen, out uint value, ref overflow) || overflow || (group >= 3 && value > 0xFF))
                        return Fail(overflow ? Failure.OverflowUInt32 : value > 0xFF ? Failure.OverflowByte : Failure.InvalidChar);
                    Put(bytes, group == 0 ? 0 : group < 3 ? 2 + 2 * group : group + 5, value, group == 0 ? 4 : group < 3 ? 2 : 1);
                }
                if (numStart + numLen + 1 >= s.Length || s.At(numStart + numLen + 1) != '}')
                    return Fail(Failure.EndBrace);
                if (numStart + numLen + 1 != s.Length - 1)
                    return Fail(Failure.ExtraJunkAtEnd);
                _value = new Guid(bytes, true);
                return true;
            }

            // The low count bytes of value into bytes at at, most significant
            // first. Not inlined: one copy is smaller, and a constant count
            // could let LLVM make it a 486's bswap in the DOS build.
            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void Put(Span<byte> bytes, int at, uint value, int count)
            {
                for (int i = count - 1; i >= 0; i--)
                {
                    bytes[at + i] = (byte)value;
                    value >>= 8;
                }
            }

            private static int IndexOf(ref Cursor s, int start, char c)
            {
                for (int i = start; i < s.Length; i++)
                    if (s.At(i) == c)
                        return i - start;
                return -1;
            }

            private static bool IsHexPrefix(ref Cursor s, int i) =>
                i + 1 < s.Length && s.At(i) == '0' && (s.At(i + 1) | 0x20) == 'x';

            // A group of X (or of D's compatibility forms), count characters
            // from start: an optional "+", an optional "0x", any number of
            // leading zeros, then hex digits; overflow if more than eight
            // digits remain.
            private static bool ParseHex(ref Cursor s, int start, int count, out uint result, ref bool overflow)
            {
                int i = start, end = start + count;
                if (i < end && s.At(i) == '+')
                    i++;
                if (end - i > 1 && s.At(i) == '0' && (s.At(i + 1) | 0x20) == 'x')
                    i += 2;
                while (i < end && s.At(i) == '0')
                    i++;
                result = 0;
                int digits = 0;
                bool ok = true;
                for (; i < end; i++)
                {
                    int digit = HexValue(s.At(i));
                    if (digit < 0)
                    {
                        ok = false;
                        result = 0;
                        break;
                    }
                    result = result * 16 + (uint)digit;
                    digits++;
                }
                if (digits > 8)
                    overflow = true;
                return ok;
            }
        }

        private static int HexValue(char c)
        {
            if ((uint)(c - '0') <= 9) return c - '0';
            uint lower = (uint)(c | 0x20) - 'a';
            return lower <= 5 && c < 0x80 ? (int)lower + 10 : -1;
        }

        // The length of the whitespace at s[i], before end: one char
        // (char.IsWhiteSpace), or in UTF-8 text the one to three bytes of one
        // (all are in the first 64K); 0 if none.
        private static int WhiteSpaceAt(in Text s, int i, int end)
        {
            char c = s[i];
            if (!s.Utf8 || c < 0x80)
                return char.IsWhiteSpace(c) ? 1 : 0;
            int n = end - i;
            if (c == 0xC2)
                return n >= 2 && (s[i + 1] == 0x85 || s[i + 1] == 0xA0) ? 2 : 0;
            if (n < 3 || c < 0xE1 || c > 0xE3 || (s[i + 1] & 0xC0) != 0x80 || (s[i + 2] & 0xC0) != 0x80)
                return 0;
            return char.IsWhiteSpace((char)((c & 0x0F) << 12 | (s[i + 1] & 0x3F) << 6 | (s[i + 2] & 0x3F))) ? 3 : 0;
        }

        // The same for the whitespace that ends s between start and end.
        private static int WhiteSpaceBefore(in Text s, int start, int end)
        {
            for (int n = 1; n <= 3 && n <= end - start; n++)
                if (WhiteSpaceAt(s, end - n, end) == n)
                    return n;
            return 0;
        }

        // The length of the well-formed UTF-8 sequence at s[i], or 0 if it
        // isn't one.
        private static int Utf8Length(in Text s, int i)
        {
            int b0 = s[i];
            if (b0 < 0x80) return 1;
            int n = b0 >= 0xF0 ? 4 : b0 >= 0xE0 ? 3 : b0 >= 0xC2 ? 2 : 0;
            if (n == 0 || b0 > 0xF4 || i + n > s.Length) return 0;
            int min = 0x80, max = 0xBF, b1 = s[i + 1];
            if (b0 == 0xE0) min = 0xA0;
            else if (b0 == 0xED) max = 0x9F;
            else if (b0 == 0xF0) min = 0x90;
            else if (b0 == 0xF4) max = 0x8F;
            if (b1 < min || b1 > max) return 0;
            for (int j = 2; j < n; j++)
                if ((s[i + j] & 0xC0) != 0x80) return 0;
            return n;
        }
    }
}
