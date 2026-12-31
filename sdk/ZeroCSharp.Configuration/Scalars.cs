#nullable enable annotations
// Text to a number, a date and so on, as .NET's type converters do it: with
// the invariant culture, and without the white space around it.
using System;
using System.Globalization;

namespace Microsoft.Extensions.Configuration.Binding;

// The compiler specializes value types. An application reading only ints
// doesn't need the decimal or floating-point parsers.
static class Scalars
{
    // bool.Parse ignores whitespace and NULs interleaved at either edge.
    // Other scalar converters have their own rules for NULs.
    static string TrimBoolean(string value)
    {
        int start = 0, end = value.Length;
        while (start < end && (value[start] == '\0' || char.IsWhiteSpace(value[start]))) start++;
        while (end > start && (value[end - 1] == '\0' || char.IsWhiteSpace(value[end - 1]))) end--;
        return value.Substring(start, end - start);
    }

    internal static bool IsInteger<T>() =>
        typeof(T) == typeof(int) || typeof(T) == typeof(long) || typeof(T) == typeof(short) || typeof(T) == typeof(sbyte) ||
        typeof(T) == typeof(uint) || typeof(T) == typeof(ulong) || typeof(T) == typeof(ushort) || typeof(T) == typeof(byte);

    /// <summary>.NET's name of a type that TryRead knows, or null.</summary>
    internal static string? NameOf<T>() =>
        typeof(T) == typeof(bool) ? "System.Boolean" :
        typeof(T) == typeof(char) ? "System.Char" :
        typeof(T) == typeof(int) ? "System.Int32" :
        typeof(T) == typeof(long) ? "System.Int64" :
        typeof(T) == typeof(short) ? "System.Int16" :
        typeof(T) == typeof(sbyte) ? "System.SByte" :
        typeof(T) == typeof(uint) ? "System.UInt32" :
        typeof(T) == typeof(ulong) ? "System.UInt64" :
        typeof(T) == typeof(ushort) ? "System.UInt16" :
        typeof(T) == typeof(byte) ? "System.Byte" :
        typeof(T) == typeof(double) ? "System.Double" :
        typeof(T) == typeof(float) ? "System.Single" :
        typeof(T) == typeof(Half) ? "System.Half" :
        typeof(T) == typeof(decimal) ? "System.Decimal" :
        typeof(T) == typeof(TimeSpan) ? "System.TimeSpan" :
        typeof(T) == typeof(Guid) ? "System.Guid" :
        typeof(T) == typeof(DateTime) ? "System.DateTime" :
        typeof(T) == typeof(DateTimeOffset) ? "System.DateTimeOffset" :
        typeof(T) == typeof(DateOnly) ? "System.DateOnly" :
        typeof(T) == typeof(TimeOnly) ? "System.TimeOnly" : null;

    /// <summary>What .NET's converter of a type says, as the inner exception.</summary>
    internal static Exception NotValid(string value, string type)
    {
        string name = type.Substring(type.LastIndexOfAny(['.', '+']) + 1);
        bool isNumber = type is "System.Int32" or "System.Int64" or "System.Int16" or "System.SByte" or "System.UInt32" or
            "System.UInt64" or "System.UInt16" or "System.Byte" or "System.Double" or "System.Single" or "System.Half" or "System.Decimal";
        return isNumber ? new ArgumentException(value.Trim() + " is not a valid value for " + name + ".", nameof(value))
            : new FormatException(value + " is not a valid value for " + name + ".");
    }

    internal static bool TryRead<T>(string value, out T? result)
    {
        result = default;
        var culture = CultureInfo.InvariantCulture;
        if (typeof(T) == typeof(char))
        {
            // One white space is that character.
            string one = value.Length > 1 ? value.Trim() : value;
            if (one.Length > 1) return false;
            result = (T)(object)(one.Length == 0 ? '\0' : one[0]);
            return true;
        }
        if (typeof(T) == typeof(bool))
        {
            string word = TrimBoolean(value);
            bool yes = word.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (!yes && !word.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            result = (T)(object)yes;
            return true;
        }
        string text = value.Trim();
        if (typeof(T) == typeof(double))
        {
            if (!double.TryParse(text, NumberStyles.Float, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(float))
        {
            if (!float.TryParse(text, NumberStyles.Float, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(Half))
        {
            if (!Half.TryParse(text, NumberStyles.Float, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(decimal))
        {
            if (!decimal.TryParse(text, NumberStyles.Float, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(TimeSpan))
        {
            if (!TimeSpan.TryParse(text, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(Guid))
        {
            if (!Guid.TryParse(text, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        // Nothing at all is the first date there is.
        if (typeof(T) == typeof(DateTime))
        {
            DateTime n = default;
            if (text.Length > 0 && !DateTime.TryParse(text, culture, out n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(DateTimeOffset))
        {
            DateTimeOffset n = default;
            if (text.Length > 0 && !DateTimeOffset.TryParse(text, culture, out n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(DateOnly))
        {
            DateOnly n = default;
            if (text.Length > 0 && !DateOnly.TryParse(text, culture, out n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(TimeOnly))
        {
            TimeOnly n = default;
            if (text.Length > 0 && !TimeOnly.TryParse(text, culture, out n)) return false;
            result = (T)(object)n;
            return true;
        }
        NumberStyles style = NumberStyles.Integer;
        if (text.StartsWith('#') || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("&h", StringComparison.OrdinalIgnoreCase))
        {
            // The binder strips its prefix, then Convert.ToInt32(..., 16)
            // accepts an optional '+' and 0x, with no intervening spaces.
            int start = text[0] == '#' ? 1 : 2;
            if (start < text.Length && text[start] == '+') start++;
            if (text.Length - start >= 2 && text[start] == '0' &&
                (text[start + 1] == 'x' || text[start + 1] == 'X')) start += 2;
            style = NumberStyles.AllowHexSpecifier;
            text = text.Substring(start);
            // TryParse tolerates trailing NULs, unlike base-16 conversion.
            if (text.IndexOf('\0') >= 0) text = "";
        }
        return TryReadInteger(text, style, culture, out result);
    }

    internal static bool TryReadInteger<T>(string text, NumberStyles style, CultureInfo culture, out T? result)
    {
        result = default;
        if (typeof(T) == typeof(int))
        {
            if (!int.TryParse(text, style, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(long))
        {
            if (!long.TryParse(text, style, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(short))
        {
            if (!short.TryParse(text, style, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(sbyte))
        {
            if (!sbyte.TryParse(text, style, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(uint))
        {
            if (!uint.TryParse(text, style, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(ulong))
        {
            if (!ulong.TryParse(text, style, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(ushort))
        {
            if (!ushort.TryParse(text, style, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        if (typeof(T) == typeof(byte))
        {
            if (!byte.TryParse(text, style, culture, out var n)) return false;
            result = (T)(object)n;
            return true;
        }
        return false;
    }
}
