using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace System;

// Missing fields are -1, so 1.2 < 1.2.0 < 1.2.0.0.
public sealed class Version : ICloneable, IComparable, IComparable<Version>,
    IEquatable<Version>, ISpanFormattable, IUtf8SpanFormattable, IUtf8SpanParsable<Version>
{
    public int Major { get; }
    public int Minor { get; }
    public int Build { get; } = -1;
    public int Revision { get; } = -1;
    public short MajorRevision => (short)(Revision >> 16);
    public short MinorRevision => (short)Revision;

    public Version() { }

    public Version(int major, int minor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(major);
        ArgumentOutOfRangeException.ThrowIfNegative(minor);
        Major = major;
        Minor = minor;
    }

    public Version(int major, int minor, int build) : this(major, minor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(build);
        Build = build;
    }

    public Version(int major, int minor, int build, int revision) : this(major, minor, build)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        Revision = revision;
    }

    public Version(string version)
    {
        ArgumentNullException.ThrowIfNull(version, "input");
        Span<int> fields = stackalloc int[4];
        Read(Number.AsSpan(version), '.', fields, true);
        Major = fields[0];
        Minor = fields[1];
        Build = fields[2];
        Revision = fields[3];
    }

    private Version((int Major, int Minor, int Build, int Revision) fields)
    {
        Major = fields.Major;
        Minor = fields.Minor;
        Build = fields.Build;
        Revision = fields.Revision;
    }

    public object Clone() => new Version((Major, Minor, Build, Revision));

    public int CompareTo(object? version) => version is null ? 1 :
        version is Version other ? CompareTo(other) :
        throw new ArgumentException("Object must be of type Version.", nameof(version));

    public int CompareTo(Version? value)
    {
        if (value is null) return 1;
        if (Major != value.Major) return Major.CompareTo(value.Major);
        if (Minor != value.Minor) return Minor.CompareTo(value.Minor);
        if (Build != value.Build) return Build.CompareTo(value.Build);
        return Revision.CompareTo(value.Revision);
    }

    public override bool Equals(object? obj) => obj is Version other && Equals(other);
    public bool Equals(Version? obj) => obj is not null && CompareTo(obj) == 0;
    public override int GetHashCode() =>
        (Major << 28) | ((Minor & 255) << 20) | ((Build & 255) << 12) | (Revision & 4095);

    public static bool operator ==(Version? v1, Version? v2) =>
        v1 is null ? v2 is null : v1.Equals(v2);
    public static bool operator !=(Version? v1, Version? v2) => !(v1 == v2);
    public static bool operator <(Version? v1, Version? v2) =>
        v1 is null ? v2 is not null : v1.CompareTo(v2) < 0;
    public static bool operator >(Version? v1, Version? v2) => v2 < v1;
    public static bool operator <=(Version? v1, Version? v2) => !(v2 < v1);
    public static bool operator >=(Version? v1, Version? v2) => !(v1 < v2);

    private int FieldCount => Build < 0 ? 2 : Revision < 0 ? 3 : 4;
    // Four nonnegative Int32 values with three dots.
    private const int MaxLength = 4 * 10 + 3;

    public override string ToString() => ToString(FieldCount);

    public string ToString(int fieldCount)
    {
        Span<char> text = stackalloc char[MaxLength];
        TryFormat(text, fieldCount, out int written);
        return new string(text.Slice(0, written));
    }

    public bool TryFormat(Span<char> destination, out int charsWritten) =>
        TryFormat(destination, FieldCount, out charsWritten);

    public bool TryFormat(Span<char> destination, int fieldCount, out int charsWritten)
    {
        bool fits = Write(destination, fieldCount, out charsWritten);
        if (!fits) charsWritten = 0;
        return fits;
    }

    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten) =>
        TryFormat(utf8Destination, FieldCount, out bytesWritten);

    public bool TryFormat(Span<byte> utf8Destination, int fieldCount, out int bytesWritten)
    {
        Span<char> text = stackalloc char[MaxLength];
        bool fits = Write(text.Slice(0, Math.Min(text.Length, utf8Destination.Length)),
            fieldCount, out int length);
        for (int i = 0; i < length; i++) utf8Destination[i] = (byte)text[i];
        bytesWritten = fits ? length : 0;
        return fits;
    }

    // On a short destination .NET leaves complete components and dots in
    // place, even though TryFormat reports zero characters written.
    private bool Write(Span<char> destination, int fieldCount, out int length)
    {
        if ((uint)fieldCount > 4)
            throw new ArgumentException("Argument must be between 0 and 4.", nameof(fieldCount));
        if (fieldCount > FieldCount)
            throw new ArgumentException(Build < 0 ? "Argument must be between 0 and 2." :
                "Argument must be between 0 and 3.", nameof(fieldCount));

        length = 0;
        Span<char> digits = stackalloc char[10];
        for (int i = 0; i < fieldCount; i++)
        {
            if (i != 0)
            {
                if (length == destination.Length) return false;
                destination[length++] = '.';
            }
            int value = i == 0 ? Major : i == 1 ? Minor : i == 2 ? Build : Revision;
            value.TryFormat(digits, out int count);
            if (count > destination.Length - length) return false;
            digits.Slice(0, count).CopyTo(destination.Slice(length));
            length += count;
        }
        return true;
    }

    string IFormattable.ToString(string? format, IFormatProvider? formatProvider) => ToString();
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten,
        ReadOnlySpan<char> format, IFormatProvider? provider) => TryFormat(destination, out charsWritten);
    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format, IFormatProvider? provider) => TryFormat(utf8Destination, out bytesWritten);

    public static Version Parse(string input) => new Version(input);
    public static Version Parse(ReadOnlySpan<char> input) => ParseCore(input, '.', true)!;
    public static Version Parse(ReadOnlySpan<byte> utf8Text) => ParseCore(utf8Text, (byte)'.', true)!;

    public static bool TryParse(string? input, [NotNullWhen(true)] out Version? result) =>
        TryParse(Number.AsSpan(input), out result);
    public static bool TryParse(ReadOnlySpan<char> input, [NotNullWhen(true)] out Version? result) =>
        (result = ParseCore(input, '.', false)) is not null;
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, [NotNullWhen(true)] out Version? result) =>
        (result = ParseCore(utf8Text, (byte)'.', false)) is not null;

    static Version IUtf8SpanParsable<Version>.Parse(ReadOnlySpan<byte> utf8Text,
        IFormatProvider? provider) => Parse(utf8Text);
    static bool IUtf8SpanParsable<Version>.TryParse(ReadOnlySpan<byte> utf8Text,
        IFormatProvider? provider, [NotNullWhen(true)] out Version? result) => TryParse(utf8Text, out result);

    private static Version? ParseCore<T>(ReadOnlySpan<T> input, T dot, bool throwing)
        where T : unmanaged, IEquatable<T>
    {
        Span<int> fields = stackalloc int[4];
        if (!Read(input, dot, fields, throwing)) return null;
        return new Version((fields[0], fields[1], fields[2], fields[3]));
    }

    private static bool Read<T>(ReadOnlySpan<T> input, T dot, Span<int> fields, bool throwing)
        where T : unmanaged, IEquatable<T>
    {
        // Check the number of components before interpreting any of them.
        Span<int> ends = stackalloc int[4];
        int dots = 0;
        for (int i = 0; i < input.Length; i++)
        {
            if (!input[i].Equals(dot)) continue;
            ends[dots++] = i;
            if (dots == 4) break;
        }
        if (dots == 0 || dots == 4)
        {
            if (!throwing) return false;
            throw new ArgumentException("Version string portion was too short or too long.", "input");
        }
        ends[dots] = input.Length;
        fields[2] = fields[3] = -1;
        int start = 0;
        for (int i = 0; i <= dots; i++)
        {
            int status = Number.VersionComponent(input.Slice(start, ends[i] - start), out int value);
            if (status != Number.Parsed || value < 0)
            {
                if (!throwing) return false;
                if (status == Number.OutOfRange)
                    throw new OverflowException("Value was either too large or too small for an Int32.");
                if (status == Number.NotANumber)
                {
                    if (typeof(T) == typeof(char))
                        throw Number.BadNumber(MemoryMarshal.Cast<T, char>(input));
                    string text = Encoding.UTF8.GetString(MemoryMarshal.Cast<T, byte>(input));
                    throw new FormatException("The input string '" + text + "' was not in a correct format.");
                }
                ArgumentOutOfRangeException.ThrowIfNegative(value, i < 2 ? "input" : i == 2 ? "build" : "revision");
            }
            fields[i] = value;
            if (i < dots) start = ends[i] + 1;
        }
        return true;
    }
}

internal static unsafe partial class Number
{
    // The invariant Int32 scanner distinguishes malformed data from overflow.
    // Version reports the whole input on format errors, not just this field.
    internal static int VersionComponent<T>(ReadOnlySpan<T> text, out int value) where T : unmanaged
    {
        fixed (T* p = text)
        {
            int status = ParseIntegerStyle(p, p + text.Length, true, 32, 10, out ulong raw);
            value = unchecked((int)raw);
            return status;
        }
    }
}
