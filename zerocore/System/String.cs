#nullable enable annotations
using System.Collections;
using System.Collections.Generic;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Internal.Runtime;
using Internal.Runtime.CompilerHelpers;

namespace System
{
    // A string object is [method table][length][characters][0]. Strings made
    // here (by + and Concat) are allocated like any other object and never freed.
    // Object has no Equals or GetHashCode to override here. A string is an
    // IEnumerable<char>, as in .NET (F# passes strings to Seq functions this
    // way); C#'s foreach over a string stays an indexed loop.
#pragma warning disable CS0660, CS0661
    public sealed unsafe partial class String : IEquatable<string?>, IComparable<string?>, IComparable, IEnumerable<char>
#pragma warning restore CS0660, CS0661
    {
        // The compiler finds these two fields by name, to lay out string literals.
        private readonly int _stringLength;
        private char _firstChar;

        public int Length => _stringLength;

        [IndexerName("Chars")]
        public char this[int index]
        {
            [Intrinsic]
            get
            {
                if ((uint)index >= (uint)_stringLength)
                    ThrowHelpers.Fail(RuntimeFailure.IndexOutOfRange, "String: index out of range");
                return Unsafe.Add(ref _firstChar, index);
            }
        }

        // For `fixed (char* p = text)`.
        public ref readonly char GetPinnableReference() => ref _firstChar;

        public static bool IsNullOrEmpty([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] string? value) => value == null || value._stringLength == 0;

        public static bool Equals(string? a, string? b)
        {
            if ((object?)a == (object?)b)
                return true;
            if ((object?)a == null || (object?)b == null || a._stringLength != b._stringLength)
                return false;
            ref char x = ref a._firstChar;
            ref char y = ref b._firstChar;
            for (int i = 0; i < a._stringLength; i++)
            {
                if (Unsafe.Add(ref x, i) != Unsafe.Add(ref y, i))
                    return false;
            }
            return true;
        }

        public bool Equals(string? other) => Equals(this, other);

        // With the current culture's rules, as in .NET. Until a program sets
        // CurrentCulture that's the invariant culture's, which here is
        // ordinal (.NET's invariant mode): "B" goes before "a" ('B' is 66,
        // 'a' is 97). With a named culture, its collation: "a" before "B".
        public int CompareTo(string? other) => StringOps.Compare(this, other, StringComparison.CurrentCulture);

        public int CompareTo(object? obj) => obj is string other ? CompareTo(other) : obj == null ? 1 : throw new ArgumentException("Object must be of type String.");

        // Null goes before every string, and the result is .NET's to the
        // number (see StringOps.CompareOrdinal).
        public static int CompareOrdinal(string? a, string? b) => StringOps.CompareOrdinal(a, b);

        public override bool Equals(object? obj) => obj is string other && Equals(this, other);

#if MOS6502
        // FNV-1a over the characters. A 6502 machine has no entropy to key a
        // hash with (c64/runtime.c's getentropy fails), and Marvin's 32-bit
        // rotations cost 1.5 KB of its code: equal strings hash alike, as
        // .NET promises, but the values are as predictable as Marvin's would
        // be with its fallback key.
        public override int GetHashCode()
        {
            uint hash = 2166136261;
            ref char c = ref _firstChar;
            for (int i = 0; i < _stringLength; i++)
                hash = (hash ^ Unsafe.Add(ref c, i)) * 16777619;
            return (int)hash;
        }

        // Sharing a helper adds 56 bytes even when only strings are hashed.
        public static int GetHashCode(ReadOnlySpan<char> value)
        {
            uint hash = 2166136261;
            foreach (char c in value)
                hash = (hash ^ c) * 16777619;
            return (int)hash;
        }
#else
        public override int GetHashCode() => HashOrdinal(ref _firstChar, _stringLength);

        public static int GetHashCode(ReadOnlySpan<char> value) =>
            HashOrdinal(ref MemoryMarshal.GetReference(value), value.Length);

        // Marvin over UTF-16 code units, with a key shared by the process.
        private static int HashOrdinal(ref char first, int length)
        {
            ulong seed = OrdinalHash.Seed;
            uint p0 = (uint)seed, p1 = (uint)(seed >> 32);
            int i = 0;
            for (; i < length - 1; i += 2)
            {
                p0 += (uint)Unsafe.Add(ref first, i) | ((uint)Unsafe.Add(ref first, i + 1) << 16);
                OrdinalHash.Block(ref p0, ref p1);
            }
            // Append the padding byte after the last code unit, if any.
            p0 += i < length ? 0x800000u | Unsafe.Add(ref first, i) : 0x80u;
            OrdinalHash.Block(ref p0, ref p1);
            OrdinalHash.Block(ref p0, ref p1);
            return (int)(p0 ^ p1);
        }

        private static class OrdinalHash
        {
#if INTERRUPTS
            // The microcontrollers have no entropy (arm/bare-metal.c's
            // getentropy fails): key 0, so the values are predictable.
            internal static ulong Seed => 0;
#else
            // Made on first use, not by a static constructor: that would link
            // the code that runs static constructors into every program that
            // hashes a string.
            private static ulong s_seed;
            private static int s_seedState; // 0 none, 1 being made, 2 made

            internal static ulong Seed
            {
                get
                {
                    if (Volatile.Read(ref s_seedState) != 2)
                        MakeSeed();
                    return s_seed;
                }
            }

            [DllImport("libc")]
            private static extern int getentropy(ulong* buffer, nuint length);

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void MakeSeed()
            {
                if (Interlocked.CompareExchange(ref s_seedState, 1, 0) == 0)
                {
                    // Some targets have no entropy (DOS, UEFI without an
                    // RNG): hashing works there with key 0, but its values
                    // are predictable.
                    ulong seed = 0;
                    if (getentropy(&seed, sizeof(ulong)) != 0)
                        seed = 0;
                    s_seed = seed;
                    Volatile.Write(ref s_seedState, 2);
                }
                while (Volatile.Read(ref s_seedState) != 2)
                {
                    // another thread is making it
                }
            }
#endif

            private static uint Rotate(uint value, int bits) => (value << bits) | (value >> (32 - bits));

            internal static void Block(ref uint p0, ref uint p1)
            {
                p1 ^= p0;
                p0 = Rotate(p0, 20) + p1;
                p1 = Rotate(p1, 9) ^ p0;
                p0 = Rotate(p0, 27) + p1;
                p1 = Rotate(p1, 19);
            }
        }
#endif

        public override string ToString() => this;

        // string.Format as .NET has it: "{index[,alignment][:format]}" holes,
        // and "{{" and "}}" for braces. A number gets the format ("{0:F2}",
        // "{1,8:X4}"; see Number.Formatting.cs), anything else its ToString();
        // null is empty. $"{x:F2}" compiles to this. A malformed format string
        // throws FormatException.
        public static string Format(string format, params object?[] args) => Format(null, format, args);

        public static string Format(IFormatProvider? provider, string format, params object?[] args)
        {
            if (format == null)
                throw new ArgumentNullException(nameof(format));
            return new System.Text.StringBuilder().AppendFormat(provider, format, args).ToString();
        }

        public static bool operator ==(string? a, string? b) => Equals(a, b);

        public static bool operator !=(string? a, string? b) => !Equals(a, b);

        // As .NET's: the string's characters, without a copy (null: an empty
        // span). C# converts a string to a span by itself; F# calls this, so
        // that a string can be passed where a ReadOnlySpan<char> is taken.
        public static implicit operator ReadOnlySpan<char>(string? value)
            => value is null ? default : new ReadOnlySpan<char>(ref value!._firstChar, value._stringLength);

        // A new string holding a copy of these characters; text[a..b] calls it.
        // text.AsSpan(start, length) gives the same characters without a copy.
        public string Substring(int startIndex) => Substring(startIndex, _stringLength - startIndex);

        public string Substring(int startIndex, int length)
        {
            if ((uint)startIndex > (uint)_stringLength || (uint)length > (uint)(_stringLength - startIndex))
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "string.Substring: out of range");
            if (length == _stringLength)
                return this;
            if (length == 0)
                return Empty; // as .NET: no new empty string
            string result = Allocate(length);
            for (int i = 0; i < length; i++)
                Unsafe.Add(ref result._firstChar, i) = Unsafe.Add(ref _firstChar, startIndex + i);
            return result;
        }

        // Null counts as the empty string, as in .NET.
        public static string Concat(string? a, string? b)
        {
            string result = Allocate(LengthOf(a) + LengthOf(b));
            int at = result.Put(a, 0);
            result.Put(b, at);
            return result;
        }

        public static string Concat(string? a, string? b, string? c)
        {
            string result = Allocate(LengthOf(a) + LengthOf(b) + LengthOf(c));
            int at = result.Put(a, 0);
            at = result.Put(b, at);
            result.Put(c, at);
            return result;
        }

        public static string Concat(string? a, string? b, string? c, string? d)
        {
            string result = Allocate(LengthOf(a) + LengthOf(b) + LengthOf(c) + LengthOf(d));
            int at = result.Put(a, 0);
            at = result.Put(b, at);
            at = result.Put(c, at);
            result.Put(d, at);
            return result;
        }

        // A total past int.MaxValue turns negative, which Allocate refuses;
        // the loop stops there, before more parts wrap it round to a length
        // that fits. Up to four parts (at most MaxLength each) can't wrap
        // that far.
        public static string Concat(params string?[] values)
        {
            int length = 0;
            for (int i = 0; i < values.Length && length >= 0; i++)
                length += LengthOf(values[i]);
            string result = Allocate(length);
            int at = 0;
            for (int i = 0; i < values.Length; i++)
                at = result.Put(values[i], at);
            return result;
        }

        private static int LengthOf(string? value) => value == null ? 0 : value._stringLength;

        // Copies `value` in at `index` and returns the index after it.
        private int Put(string? value, int index)
        {
            int length = LengthOf(value);
            for (int i = 0; i < length; i++)
                Unsafe.Add(ref _firstChar, index + i) = Unsafe.Add(ref value!._firstChar, i);
            return index + length;
        }

        // A string of `length` characters, all zero, for the caller to fill in.
        // No longer than .NET's longest string, where .NET 11 on x64 throws
        // OutOfMemoryException (on arm64, OverflowException: .NET itself
        // differs, and zero mode answers as x64 does everywhere).
        // Inlined: as a call, it made the compiler inline other things differently
        // in the small programs (some 500 bytes more in SmallGuids on the R4).
        // Not on the C64, where each inlined copy adds some 25 bytes.
#if !MOS6502
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
#endif
        internal static string Allocate(int length)
#if MOS6502
            => Unsafe.As<string>(RuntimeExports.RhpNewArray(MethodTable.Of<string>(), length));
#else
            => Unsafe.As<string>(RuntimeExports.NewArray(MethodTable.Of<string>(), length, MaxLength));
#endif

        // .NET's longest string.
        internal const int MaxLength = 0x3FFFFFDF;

        internal ref char FirstChar => ref _firstChar;

        // A string of the characters in `value` (.NET's `new string(span)`).
        internal static string FromChars(ReadOnlySpan<char> value)
        {
            string result = Allocate(value.Length);
            for (int i = 0; i < value.Length; i++)
                Unsafe.Add(ref result._firstChar, i) = value[i];
            return result;
        }

        // new string(...), as in .NET. The constructors have no body: the
        // compiler turns `new string(args)` into a call of the static Ctor with
        // the same parameters, which makes the string. Each is a new string on
        // the heap, never freed, as + and Concat make.
#pragma warning disable CS0824 // marked external: Ctor is its body
        [MethodImpl(MethodImplOptions.InternalCall)]
        public extern String(ReadOnlySpan<char> value);

        [MethodImpl(MethodImplOptions.InternalCall)]
        public extern String(char[]? value);

        [MethodImpl(MethodImplOptions.InternalCall)]
        public extern String(char[] value, int startIndex, int length);

        [MethodImpl(MethodImplOptions.InternalCall)]
        public extern String(char c, int count);
#pragma warning restore CS0824

        private static string Ctor(ReadOnlySpan<char> value) => FromChars(value);

        // A null array makes "", as in .NET.
        private static string Ctor(char[] value) => FromChars(new ReadOnlySpan<char>(value));

        private static string Ctor(char[] value, int startIndex, int length)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "new string: value is null");
            if ((uint)startIndex > (uint)value.Length || (uint)length > (uint)(value.Length - startIndex))
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "new string: range out of bounds");
            return FromChars(new ReadOnlySpan<char>(value, startIndex, length));
        }

        private static string Ctor(char c, int count)
        {
            if (count < 0)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "new string: count is negative");
            string result = Allocate(count);
            for (int i = 0; i < count; i++)
                Unsafe.Add(ref result._firstChar, i) = c;
            return result;
        }

        IEnumerator<char> IEnumerable<char>.GetEnumerator() => new StringEnumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => new StringEnumerator(this);
    }

    internal sealed class StringEnumerator : IEnumerator<char>
    {
        private readonly string _text;
        private int _index = -1;

        public StringEnumerator(string text) => _text = text;

        public char Current => _text[_index];

        object? IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (_index < _text.Length)
                _index++;
            return _index < _text.Length;
        }

        public void Reset() => _index = -1;

        public void Dispose() { }
    }
}

namespace System
{
    /// <summary>How a split treats its parts, as .NET's.</summary>
    [Flags]
    public enum StringSplitOptions
    {
        None = 0,
        RemoveEmptyEntries = 1,
        TrimEntries = 2,
    }
}

namespace System.Runtime.CompilerServices
{
    public sealed class IndexerNameAttribute : Attribute
    {
        public IndexerNameAttribute(string indexerName) { }
    }
}
