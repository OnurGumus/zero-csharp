namespace System;

// Shared by Uri and IPAddress. The dotted end of an IPv6 address takes only
// decimal numbers without leading zeros; an IPv4 address alone takes more forms
// (TryParseAnyV4).
internal static class IpLiteral
{
    // A non-final component takes one octet and must leave another
    // for the suffix. A final component takes all remaining octets.
    internal static bool FitsIPv4Part(uint value, int part, bool last) =>
        last ? (uint)part < 4 && value <= (uint.MaxValue >> (part * 8))
             : (uint)part < 3 && value <= 255;

    // Four decimal numbers 0-255, separated by dots.
    internal static bool TryParseV4(ReadOnlySpan<char> text, out uint address)
    {
        address = 0;
        int parts = 0;
        int i = 0;
        while (true)
        {
            int start = i;
            uint value = 0;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9' && i - start < 3)
                value = value * 10 + (uint)(text[i++] - '0');
            if (i == start || value > 255 || (i - start > 1 && text[start] == '0'))
                return false;
            address = address << 8 | value;
            parts++;
            if (parts == 4)
                return i == text.Length;
            if (i >= text.Length || text[i] != '.')
                return false;
            i++;
        }
    }

    // IPAddress and network URIs accept one to four components in decimal, octal
    // or hexadecimal. The last one fills the remaining address bits.
    internal static bool TryParseAnyV4(ReadOnlySpan<char> host, out uint address)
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
                int digit = HexValue(host[index++]);
                if ((uint)digit >= radix) return false;
                ulong next = (ulong)value * radix + (uint)digit;
                if (next > uint.MaxValue) return false;
                value = (uint)next;
            }
            if (start == index) return false;
            bool last = index == host.Length;
            if (!FitsIPv4Part(value, part, last)) return false;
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

    // Up to eight hexadecimal groups of 1-4 digits, separated by ':', with at
    // most one "::" standing for the zero groups left out, and optionally an
    // IPv4 address as the last two groups.
    internal static bool TryParseV6(ReadOnlySpan<char> text, Span<ushort> groups)
    {
        if (text.Length < 2)
            return false;
        int count = 0;     // groups written
        int gap = -1;      // where "::" was, in groups
        int i = 0;
        if (text[0] == ':')
        {
            if (text[1] != ':')
                return false;
            gap = 0;
            i = 2;
            if (i == text.Length)
            {
                groups.Clear();
                return true; // "::"
            }
        }
        while (i < text.Length)
        {
            if (count == 8)
                return false;
            int start = i;
            int value = 0;
            while (i < text.Length && i - start < 4 && HexValue(text[i]) >= 0)
                value = value << 4 | HexValue(text[i++]);
            if (i < text.Length && text[i] == '.')
            {
                // The last 32 bits written as IPv4.
                if (count > 6 || !TryParseV4(text.Slice(start), out uint v4))
                    return false;
                groups[count++] = (ushort)(v4 >> 16);
                groups[count++] = (ushort)v4;
                i = text.Length;
                break;
            }
            if (i == start)
                return false;
            groups[count++] = (ushort)value;
            if (i == text.Length)
                break;
            if (text[i] != ':')
                return false;
            i++;
            if (i < text.Length && text[i] == ':')
            {
                if (gap >= 0)
                    return false;
                gap = count;
                i++;
                if (i == text.Length)
                    break;
            }
            else if (i == text.Length)
            {
                return false; // a lone trailing ':'
            }
        }
        if (gap < 0)
            return count == 8;
        if (count == 8)
            return false; // "::" has to stand for at least one group
        // Move the groups after the gap to the end.
        int after = count - gap;
        for (int k = 0; k < after; k++)
            groups[7 - k] = groups[count - 1 - k];
        for (int k = gap; k < 8 - after; k++)
            groups[k] = 0;
        return true;
    }

    internal static int HexValue(char c)
        => c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

    internal static int WriteV4(Span<char> chars, int at, uint v4)
    {
        for (int shift = 24; shift >= 0; shift -= 8)
        {
            at = WriteDecimal(chars, at, v4 >> shift & 0xFF);
            if (shift > 0)
                chars[at++] = '.';
        }
        return at;
    }

    internal static int WriteDecimal(Span<char> chars, int at, long value)
    {
        Span<char> digits = stackalloc char[20];
        int n = 0;
        do
        {
            digits[n++] = (char)('0' + value % 10);
            value /= 10;
        } while (value > 0);
        while (n > 0)
            chars[at++] = digits[--n];
        return at;
    }

    static int WriteHex(Span<char> chars, int at, ushort value)
    {
        bool started = false;
        for (int shift = 12; shift >= 0; shift -= 4)
        {
            int digit = value >> shift & 0xF;
            if (digit == 0 && !started && shift > 0)
                continue;
            started = true;
            chars[at++] = (char)(digit < 10 ? '0' + digit : 'a' + digit - 10);
        }
        return at;
    }

    internal static int WriteV6(Span<char> chars, ReadOnlySpan<ushort> groups)
    {
        // The addresses made from an IPv4 one end with it.
        bool zeros = (groups[0] | groups[1] | groups[2] | groups[3]) == 0;
        bool dotted = (groups[4] == 0 && groups[5] == 0x5efe) || (zeros && groups[6] != 0 &&
            ((groups[4] == 0 && groups[5] is (0 or 0xffff)) || (groups[4] == 0xffff && groups[5] == 0)));
        int end = dotted ? 6 : 8;
        int at = 0;
        // The longest run of two or more zero groups, the first if tied,
        // becomes "::".
        int bestStart = -1, bestLength = 1;
        for (int i = 0; i < end;)
        {
            if (groups[i] != 0)
            {
                i++;
                continue;
            }
            int start = i;
            while (i < end && groups[i] == 0)
                i++;
            if (i - start > bestLength)
            {
                bestStart = start;
                bestLength = i - start;
            }
        }
        for (int i = 0; i < end; i++)
        {
            if (i == bestStart)
            {
                chars[at++] = ':';
                chars[at++] = ':';
                i += bestLength - 1;
                continue;
            }
            if (at > 0 && chars[at - 1] != ':')
                chars[at++] = ':';
            at = WriteHex(chars, at, groups[i]);
        }
        if (!dotted) return at;
        if (chars[at - 1] != ':') chars[at++] = ':';
        return WriteV4(chars, at, (uint)groups[6] << 16 | groups[7]);
    }
}
