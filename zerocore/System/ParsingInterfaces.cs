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

    public partial struct DateOnly : ISpanParsable<DateOnly> { }
    public partial struct DateTime : ISpanParsable<DateTime> { }
    public partial struct DateTimeOffset : ISpanParsable<DateTimeOffset> { }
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
