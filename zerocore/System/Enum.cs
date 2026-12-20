using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Internal.Runtime;

namespace System;

public abstract unsafe partial class Enum
{
    // The SDK supplies the enum tables used by the program. The indirect
    // call keeps name and flags formatting out of numeric-only programs.
    private static delegate*<Enum, string> s_format;
    private static Info? s_first;

    private sealed class Info(Type type, string[] names, ulong[] values, bool flags, Info? next)
    {
        internal readonly Type Type = type;
        internal readonly string[] Names = names;
        internal readonly ulong[] Values = values;
        internal readonly bool Flags = flags;
        internal readonly Info? Next = next;
        internal string? Name(ulong bits)
        {
            for (int i = 0; i < Values.Length; i++)
                if (Values[i] == bits) return Names[i];
            return null;
        }
    }

    // Called by the generated module initializer. Entries are in unsigned order.
    public static void RegisterNames<T>(string[] names, ulong[] values, bool flags) where T : struct, Enum
    {
        if (names.Length != values.Length) throw new ArgumentException();
        using var scope = Runtime.ObjectAllocator.Lasting();
        s_first = new Info(typeof(T), names, values, flags, s_first);
        s_format = &General;
    }

    private static Info? Find(Type type)
    {
        for (Info? i = s_first; i != null; i = i.Next)
            if (i.Type == type) return i;
        return null;
    }

    private static Info Table<T>() where T : struct, Enum =>
        Find(typeof(T)) ?? throw new NotSupportedException("Enum metadata was not generated.");

    private ulong Bits()
    {
        ref byte data = ref Unsafe.As<RawData>(this).Data;
        return m_pEEType->ElementTypeKind switch
        {
            4 or 5 => data,
            6 or 7 => Unsafe.As<byte, ushort>(ref data),
            8 or 9 => Unsafe.As<byte, uint>(ref data),
            _ => Unsafe.As<byte, ulong>(ref data)
        };
    }

    public bool HasFlag(Enum flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        if (flag.m_pEEType != m_pEEType) throw new ArgumentException("Enum types must match.");
        ulong mask = flag.Bits();
        return (Bits() & mask) == mask;
    }

    private static string General(Enum value) => value.Named(false);
    private string Named(bool forceFlags)
    {
        Info? info = Find(GetType());
        if (info == null) return DecimalText();
        ulong bits = Bits();
        string? exact = info.Name(bits);
        if (exact != null) return exact;
        if ((!forceFlags && !info.Flags) || bits == 0) return DecimalText();
        string? text = null;
        for (int i = info.Values.Length - 1; i >= 0 && bits != 0; i--)
        {
            ulong mask = info.Values[i];
            if (mask == 0 || (bits & mask) != mask) continue;
            bits &= ~mask;
            text = text == null ? info.Names[i] : info.Names[i] + ", " + text;
        }
        return bits == 0 ? text! : DecimalText();
    }

    public string ToString(string? format)
    {
        if (string.IsNullOrEmpty(format)) return ToString();
        if (format.Length == 1)
        {
            switch (format[0])
            {
                case 'g': case 'G': return ToString();
                case 'f': case 'F': return Named(true);
                case 'd': case 'D': return DecimalText();
                case 'x': case 'X':
                    uint k = m_pEEType->ElementTypeKind;
                    return Bits().ToString(k < 6 ? "X2" : k < 8 ? "X4" : k < 10 ? "X8" : "X16");
            }
        }
        throw new FormatException("Invalid enum format.");
    }

    public static string[] GetNames<TEnum>() where TEnum : struct, Enum =>
        new ReadOnlySpan<string>(Table<TEnum>().Names).ToArray();
    public static TEnum[] GetValues<TEnum>() where TEnum : struct, Enum
    {
        ulong[] bits = Table<TEnum>().Values;
        TEnum[] result = new TEnum[bits.Length];
        for (int i = 0; i < bits.Length; i++) result[i] = FromBits<TEnum>(bits[i]);
        return result;
    }
    public static string? GetName<TEnum>(TEnum value) where TEnum : struct, Enum =>
        Table<TEnum>().Name(EnumValue.Bits(ref value));
    public static bool IsDefined<TEnum>(TEnum value) where TEnum : struct, Enum => GetName(value) != null;

    private static bool EqualName(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    private static T FromBits<T>(ulong bits) where T : struct, Enum
    {
        T result = default;
        switch (Unsafe.SizeOf<T>())
        {
            case 1: Unsafe.As<T, byte>(ref result) = (byte)bits; break;
            case 2: Unsafe.As<T, ushort>(ref result) = (ushort)bits; break;
            case 4: Unsafe.As<T, uint>(ref result) = (uint)bits; break;
            default: Unsafe.As<T, ulong>(ref result) = bits; break;
        }
        return result;
    }

    public static TEnum Parse<TEnum>(string value, bool ignoreCase = false) where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(value);
        return Parse<TEnum>(Number.AsSpan(value), ignoreCase);
    }

    public static TEnum Parse<TEnum>(ReadOnlySpan<char> value, bool ignoreCase = false) where TEnum : struct, Enum
    {
        if (TryParse(value, ignoreCase, out TEnum result)) return result;
        throw new ArgumentException("Requested value was not found.", nameof(value));
    }

    public static bool TryParse<TEnum>(string? value, out TEnum result) where TEnum : struct, Enum =>
        TryParse(Number.AsSpan(value), false, out result);
    public static bool TryParse<TEnum>(string? value, bool ignoreCase, out TEnum result) where TEnum : struct, Enum =>
        TryParse(Number.AsSpan(value), ignoreCase, out result);
    public static bool TryParse<TEnum>(ReadOnlySpan<char> value, out TEnum result) where TEnum : struct, Enum =>
        TryParse(value, false, out result);
    public static bool TryParse<TEnum>(ReadOnlySpan<char> value, bool ignoreCase, out TEnum result)
        where TEnum : struct, Enum
    {
        result = default;
        if (value.IsEmpty) return false;
        ulong bits = 0;
        if (EnumValue.IsSigned<TEnum>() && long.TryParse(value, out long n))
        {
            if (EnumValue.SignExtend<TEnum>((ulong)n) != n) return false;
            bits = (ulong)n;
        }
        else if (!EnumValue.IsSigned<TEnum>() && ulong.TryParse(value, out ulong u))
        {
            TEnum temp = FromBits<TEnum>(u);
            if (EnumValue.Bits(ref temp) != u) return false;
            bits = u;
        }
        else
        {
            Info info = Table<TEnum>();
            int start = 0;
            for (int i = 0; i <= value.Length; i++)
            {
                if (i < value.Length && value[i] != ',') continue;
                int end = i;
                while (start < end && char.IsWhiteSpace(value[start])) start++;
                while (end > start && char.IsWhiteSpace(value[end - 1])) end--;
                if (start == end) return false;
                ReadOnlySpan<char> field = value.Slice(start, end - start);
                int index = 0;
                while (index < info.Names.Length)
                {
                    ReadOnlySpan<char> name = Number.AsSpan(info.Names[index]);
                    if (ignoreCase ? Globalization.TextCasing.EqualsIgnoreCase(field, name) :
                        EqualName(field, name)) break;
                    index++;
                }
                if (index == info.Names.Length) return false;
                bits |= info.Values[index];
                start = i + 1;
            }
        }
        result = FromBits<TEnum>(bits);
        return true;
    }
}
