namespace System;

public enum UriHostNameType { Unknown, Basic, Dns, IPv4, IPv6 }

internal static class UriHost
{
    internal static UriHostNameType Classify(string name,
        Span<ushort> groups, out uint address, out int scope)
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
            return IpLiteral.TryParseV6(host, groups, strict: true)
                ? UriHostNameType.IPv6 : UriHostNameType.Unknown;
        }
        if (char.IsAsciiDigit(host[0]) && TryIPv4(host, out address))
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
                char.IsWhiteSpace(c) || char.IsControl(c)) return UriHostNameType.Unknown;
            if (++length > 63) kind = UriHostNameType.Basic;
        }
        return kind;
    }

    // Network URIs accept one to four components in decimal, octal
    // or hexadecimal. The last one fills the remaining address bits.
    private static bool TryIPv4(ReadOnlySpan<char> host, out uint address)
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
        bool dotted = (groups[4] == 0 && groups[5] == 0x5efe) ||
            (groups[6] != 0 && (compatible || (zeros && groups[4] == 0xffff && groups[5] == 0)));
        Span<char> text = stackalloc char[47];
        text[0] = '[';
        int length = 1 + IpLiteral.WriteV6(text.Slice(1), groups, dotted);
        text[length++] = ']';
        return new string(text.Slice(0, length));
    }
}
