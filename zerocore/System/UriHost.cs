using System.Text;

namespace System;

public enum UriHostNameType { Unknown, Basic, Dns, IPv4, IPv6 }

internal static class UriHost
{
    internal static UriHostNameType Classify(string name,
        Span<ushort> groups, bool dotted, out uint address, out int scope)
    {
        ReadOnlySpan<char> host = Number.AsSpan(name);
        address = 0;
        scope = -1;
        if (host.IsEmpty) return UriHostNameType.Unknown;
        if (host[0] == '[' || name.IndexOf(':') >= 0)
        {
            scope = name.IndexOf('%');
            if (host[0] == '[')
            {
                if (host[host.Length - 1] != ']') return UriHostNameType.Unknown;
                host = host.Slice(1, host.Length - 2);
                if (scope >= 0) scope--;
            }
            if (scope >= 0)
            {
                foreach (char c in host.Slice(scope + 1))
                    if (!char.IsAsciiLetterOrDigit(c) && "-._~%".IndexOf(c) < 0)
                        return UriHostNameType.Unknown;
                host = host.Slice(0, scope);
            }
            return IpLiteral.TryParseV6(host, groups)
                ? UriHostNameType.IPv6 : UriHostNameType.Unknown;
        }
        if (char.IsAsciiDigit(host[0]) && TryIPv4(host, out address) && (!dotted || IsDotted(host, address)))
            return UriHostNameType.IPv4;

        // A label starting with '_' or '-' can be part of a network
        // authority, but is not a DNS name for CheckHostName.
        var kind = UriHostNameType.Dns;
        int length = 0;
        foreach (char c in host)
        {
            if (c is '.' or '。' or '．' or '｡')
            {
                if (length == 0) return UriHostNameType.Unknown;
                length = 0;
                continue;
            }
            if (c == '-' || c == '_')
            {
                if (length == 0) kind = UriHostNameType.Basic;
            }
            else if (char.IsAscii(c) ? !char.IsAsciiLetterOrDigit(c) :
                char.IsControl(c)) return UriHostNameType.Unknown;
            if (++length > 63) kind = UriHostNameType.Basic;
        }
        return kind == UriHostNameType.Basic && !IsNetworkName(host) ? UriHostNameType.Unknown : kind;
    }

    // .NET's rule for a Windows network name: the first label isn't a number,
    // and from the third on they start with a letter or a digit.
    private static bool IsNetworkName(ReadOnlySpan<char> host)
    {
        bool letter = false;
        int dots = 0;
        for (int i = 0; i < host.Length; i++)
        {
            if (host[i] is '.' or '。' or '．' or '｡') dots++;
            else if (dots == 0) letter |= !char.IsAsciiDigit(host[i]);
            else if (dots > 1 && host[i] is ('-' or '_') && host[i - 1] is ('.' or '。' or '．' or '｡')) return false;
        }
        return letter;
    }

    // Network URIs accept one to four components in decimal, octal
    // or hexadecimal. The last one fills the remaining address bits.
    internal static bool TryIPv4(ReadOnlySpan<char> host, out uint address)
    {
        address = 0;
        int index = 0;
        for (int part = 0; part < 4 && index < host.Length; part++)
        {
            uint radix = 10;
            if (host[index] == '0')
            {
                radix = 8;
                if (index + 1 < host.Length && (host[index + 1] is 'x' or 'X'))
                {
                    radix = 16;
                    index += 2;
                }
            }
            uint value = 0;
            int start = index;
            while (index < host.Length && host[index] != '.')
            {
                int digit = IpLiteral.HexValue(host[index++]);
                if ((uint)digit >= radix) return false;
                ulong next = (ulong)value * radix + (uint)digit;
                if (next > uint.MaxValue) return false;
                value = (uint)next;
            }
            if (start == index) return false;
            bool last = index == host.Length;
            if (!IpLiteral.FitsIPv4Part(value, part, last)) return false;
            if (last)
            {
                address |= value;
                return true;
            }
            address |= value << (24 - part * 8);
            index++;
        }
        return false;
    }

    private static bool IsDotted(ReadOnlySpan<char> host, uint address)
    {
        Span<char> text = stackalloc char[15];
        int length = IpLiteral.WriteV4(text, 0, address);
        if (length != host.Length) return false;
        for (int i = 0; i < length; i++) if (text[i] != host[i]) return false;
        return true;
    }

    internal static string FormatIPv4(uint address)
    {
        Span<char> text = stackalloc char[15];
        int length = IpLiteral.WriteV4(text, 0, address);
        return new string(text.Slice(0, length));
    }

    internal static string FormatIPv6(ReadOnlySpan<ushort> groups, out bool loopback)
    {
        bool zeros = (groups[0] | groups[1] | groups[2] | groups[3]) == 0;
        bool compatible = zeros && groups[4] == 0 && (groups[5] == 0 || groups[5] == 0xffff);
        loopback = compatible && groups[7] == 1 &&
            (groups[6] == 0x7f00 || (groups[5] == 0 && groups[6] == 0));
        Span<char> text = stackalloc char[47];
        text[0] = '[';
        int length = 1 + IpLiteral.WriteV6(text.Slice(1), groups);
        text[length++] = ']';
        return new string(text.Slice(0, length));
    }

    // NormalizedHost is a display form. Keep the wire host and URI
    // identity unchanged, even when individual labels decode successfully.
    internal static string Normalized(string host)
    {
        if (host.Length == 0 || host[0] == '[') return host;
        host = host.Replace('。', '.').Replace('．', '.').Replace('｡', '.');
        if (host[host.Length - 1] == '.') host = host.Substring(0, host.Length - 1);
        if (host.IndexOf("xn--", StringComparison.Ordinal) < 0) return host;
        string[] labels = host.Split('.');
        for (int i = 0; i < labels.Length; i++)
        {
            string label = labels[i];
            if (label.Length <= 63 && label.StartsWith("xn--", StringComparison.Ordinal))
                labels[i] = DecodeLabel(label);
        }
        return string.Join(".", labels);
    }

    // RFC 3492 section 6.2. Each delta inserts one Unicode scalar into
    // the basic prefix. Invalid or overflowing labels stay in ASCII form.
    private static string DecodeLabel(string label)
    {
        Span<int> points = stackalloc int[63];
        int count = 0;
        int dash = label.LastIndexOf('-');
        if (dash == 4 || dash == label.Length - 1) return label;
        int index = 4;
        while (index < dash)
        {
            if (!char.IsAscii(label[index])) return label;
            points[count++] = label[index++];
        }
        if (dash > 4) index++;
        int scalar = 128, bias = 72, position = 0;
        while (index < label.Length)
        {
            int previous = position;
            int weight = 1;
            for (int k = 36; ; k += 36)
            {
                if (index == label.Length) return label;
                char c = label[index++];
                int digit = c >= 'a' && c <= 'z' ? c - 'a' : char.IsAsciiDigit(c) ? c - '0' + 26 : -1;
                if (digit < 0 || digit > (int.MaxValue - position) / weight) return label;
                position += digit * weight;
                int threshold = k <= bias ? 1 : k >= bias + 26 ? 26 : k - bias;
                if (digit < threshold) break;
                if (weight > int.MaxValue / (36 - threshold)) return label;
                weight *= 36 - threshold;
            }
            int size = count + 1;
            int delta = (position - previous) / (previous == 0 ? 700 : 2);
            delta += delta / size;
            bias = 0;
            while (delta > 455) { delta /= 35; bias += 36; }
            bias += 36 * delta / (delta + 38);
            if (position / size > 0x10ffff - scalar) return label;
            scalar += position / size;
            if (scalar < 0xa0 || !Rune.IsValid(scalar)) return label;
            position %= size;
            for (int j = count; j > position; j--) points[j] = points[j - 1];
            points[position++] = scalar;
            count++;
        }
        Span<char> chars = stackalloc char[126];
        int written = 0;
        for (int i = 0; i < count; i++)
            written += new Rune(points[i]).EncodeToUtf16(chars.Slice(written));
        return new string(chars.Slice(0, written));
    }
}
