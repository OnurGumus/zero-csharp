#nullable enable annotations
using System;
using System.Globalization;

namespace Microsoft.Extensions.Configuration;

// The compiler specializes value types. An application reading only ints
// doesn't need the decimal or floating-point parsers.
public static class ConfigurationBinder
{
    public static T? GetValue<T>(this IConfiguration configuration, string key) =>
        GetValue<T>(configuration, key, default!);

    public static T GetValue<T>(this IConfiguration configuration, string key, T defaultValue)
    {
        string? value = configuration[key];
        if (value == null) return defaultValue;
        if (typeof(T) == typeof(string)) return (T)(object)value;
        var culture = CultureInfo.InvariantCulture;
        string text = value.Trim();
        if (typeof(T) == typeof(bool))
        {
            if (text.Equals("true", StringComparison.OrdinalIgnoreCase)) return (T)(object)true;
            if (text.Equals("false", StringComparison.OrdinalIgnoreCase)) return (T)(object)false;
        }
        else if (typeof(T) == typeof(double))
        {
            if (double.TryParse(text, NumberStyles.Float, culture, out var n)) return (T)(object)n;
        }
        else if (typeof(T) == typeof(float))
        {
            if (float.TryParse(text, NumberStyles.Float, culture, out var n)) return (T)(object)n;
        }
        else if (typeof(T) == typeof(decimal))
        {
            if (decimal.TryParse(text, NumberStyles.Float, culture, out var n)) return (T)(object)n;
        }
        else if (typeof(T) == typeof(TimeSpan))
        {
            if (TimeSpan.TryParse(text, culture, out var n)) return (T)(object)n;
        }
        else if (typeof(T) == typeof(Guid))
        {
            if (Guid.TryParse(text, out var n)) return (T)(object)n;
        }
        else
        {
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
            if (typeof(T) == typeof(int))
            {
                if (int.TryParse(text, style, culture, out var n)) return (T)(object)n;
            }
            else if (typeof(T) == typeof(long))
            {
                if (long.TryParse(text, style, culture, out var n)) return (T)(object)n;
            }
            else if (typeof(T) == typeof(short))
            {
                if (short.TryParse(text, style, culture, out var n)) return (T)(object)n;
            }
            else if (typeof(T) == typeof(sbyte))
            {
                if (sbyte.TryParse(text, style, culture, out var n)) return (T)(object)n;
            }
            else if (typeof(T) == typeof(uint))
            {
                if (uint.TryParse(text, style, culture, out var n)) return (T)(object)n;
            }
            else if (typeof(T) == typeof(ulong))
            {
                if (ulong.TryParse(text, style, culture, out var n)) return (T)(object)n;
            }
            else if (typeof(T) == typeof(ushort))
            {
                if (ushort.TryParse(text, style, culture, out var n)) return (T)(object)n;
            }
            else if (typeof(T) == typeof(byte))
            {
                if (byte.TryParse(text, style, culture, out var n)) return (T)(object)n;
            }
            else throw new NotSupportedException("Unsupported configuration type for '" + key + "'.");
        }
        throw new InvalidOperationException("Failed to convert configuration value at '" +
            configuration.GetSection(key).Path + "'.");
    }
}
