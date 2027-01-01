using System.Diagnostics.CodeAnalysis;

namespace System
{
    public interface IParsable<TSelf> where TSelf : IParsable<TSelf>?
    {
        static abstract TSelf Parse(string s, IFormatProvider? provider);
        static abstract bool TryParse([NotNullWhen(true)] string? s,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result);
    }

    public interface ISpanParsable<TSelf> : IParsable<TSelf> where TSelf : ISpanParsable<TSelf>?
    {
        static abstract TSelf Parse(ReadOnlySpan<char> s, IFormatProvider? provider);
        static abstract bool TryParse(ReadOnlySpan<char> s,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result);
    }

    public interface IUtf8SpanParsable<TSelf> where TSelf : IUtf8SpanParsable<TSelf>?
    {
        static abstract TSelf Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider);
        static abstract bool TryParse(ReadOnlySpan<byte> utf8Text,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result);
    }

    public sealed partial class String : ISpanParsable<string>
    {
        static string IParsable<string>.Parse(string s, IFormatProvider? provider) => s ?? throw new ArgumentNullException(nameof(s));
        static string ISpanParsable<string>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => new string(s);
        static bool IParsable<string>.TryParse(string? s, IFormatProvider? provider,
            [NotNullWhen(true)] out string? result)
        {
            result = s;
            return s is not null;
        }
        static bool ISpanParsable<string>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out string result)
        {
            result = new string(s);
            return true;
        }
    }

    public partial struct Boolean : ISpanParsable<bool>
    {
        public static bool Parse(string value) => Parse(Number.AsSpan(value ?? throw new ArgumentNullException(nameof(value))));
        public static bool Parse(ReadOnlySpan<char> value) => TryParse(value, out bool result) ? result :
            throw new FormatException("String '" + new string(value) + "' was not recognized as a valid Boolean.");
        public static bool TryParse(string? value, out bool result) => TryParse(Number.AsSpan(value), out result);
        public static bool TryParse(ReadOnlySpan<char> value, out bool result)
        {
            int start = 0, end = value.Length;
            while (start < end && (value[start] == '\0' || char.IsWhiteSpace(value[start]))) start++;
            while (start < end && (value[end - 1] == '\0' || char.IsWhiteSpace(value[end - 1]))) end--;
            result = false;
            int size = end - start;
            if (size != 4 && size != 5) return false;
            string word = size == 4 ? "true" : "false";
            for (int i = 0; i < size; i++)
                if ((value[start + i] | 32) != word[i]) return false;
            result = size == 4;
            return true;
        }

        static bool IParsable<bool>.Parse(string s, IFormatProvider? provider) => Parse(s);
        static bool ISpanParsable<bool>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);
        static bool IParsable<bool>.TryParse(string? s, IFormatProvider? provider, out bool result) => TryParse(s, out result);
        static bool ISpanParsable<bool>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out bool result) => TryParse(s, out result);
    }

    public partial struct DateOnly : ISpanParsable<DateOnly> { }
    public partial struct DateTime : ISpanParsable<DateTime> { }
    public partial struct DateTimeOffset : ISpanParsable<DateTimeOffset> { }
    public partial struct TimeOnly : ISpanParsable<TimeOnly> { }
    public partial struct TimeSpan : ISpanParsable<TimeSpan> { }
    public partial struct Guid : ISpanParsable<Guid>, IUtf8SpanParsable<Guid> { }
    public partial struct Decimal : ISpanParsable<decimal>, IUtf8SpanParsable<decimal> { }
    public partial struct Half : ISpanParsable<Half>, IUtf8SpanParsable<Half> { }
    public partial struct SByte : ISpanParsable<sbyte>, IUtf8SpanParsable<sbyte> { }
    public partial struct Byte : ISpanParsable<byte>, IUtf8SpanParsable<byte> { }
    public partial struct Int16 : ISpanParsable<short>, IUtf8SpanParsable<short> { }
    public partial struct UInt16 : ISpanParsable<ushort>, IUtf8SpanParsable<ushort> { }
    public partial struct Int32 : ISpanParsable<int>, IUtf8SpanParsable<int> { }
    public partial struct UInt32 : ISpanParsable<uint>, IUtf8SpanParsable<uint> { }
    public partial struct Int64 : ISpanParsable<long>, IUtf8SpanParsable<long> { }
    public partial struct UInt64 : ISpanParsable<ulong>, IUtf8SpanParsable<ulong> { }
    public partial struct IntPtr : ISpanParsable<nint>, IUtf8SpanParsable<nint> { }
    public partial struct UIntPtr : ISpanParsable<nuint>, IUtf8SpanParsable<nuint> { }
    public partial struct Single : ISpanParsable<float>, IUtf8SpanParsable<float> { }
    public partial struct Double : ISpanParsable<double>, IUtf8SpanParsable<double> { }
}
