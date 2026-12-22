namespace System;

public partial struct Char
{
    string IFormattable.ToString(string? format, IFormatProvider? provider) => ToString();

    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten,
        ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        charsWritten = destination.Length == 0 ? 0 : 1;
        if (charsWritten == 0) return false;
        destination[0] = (char)this;
        return true;
    }

    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        if (IsSurrogate((char)this)) throw new ArgumentOutOfRangeException();
        return Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
    }
}

public partial struct SByte
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct Byte
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct Int16
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct UInt16
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct Int32
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct UInt32
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct Int64
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct UInt64
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct IntPtr
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct UIntPtr
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct Half
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct Single
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}

public partial struct Double
{
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
}
