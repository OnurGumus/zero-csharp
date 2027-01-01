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
        if (char.IsAsciiDigit(host[0]) && IpLiteral.TryParseAnyV4(host, out address) && (!dotted || IsDotted(host, address)))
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
    internal static string Ascii(string host)
    {
        int i = 0;
        while (i < host.Length && char.IsAscii(host[i])) i++;
        if (i == host.Length) return host;
        var labels = host.Replace('。', '.').Replace('．', '.').Replace('｡', '.').Split('.');
        for (i = 0; i < labels.Length; i++)
            labels[i] = EncodeLabel(labels[i]);
        return string.Join(".", labels);
    }

    // RFC 3492 section 6.3. A DNS label has at most 63 encoded bytes.
    private static string EncodeLabel(string label)
    {
        Span<int> points = stackalloc int[63];
        Span<char> output = stackalloc char[63];
        int count = 0, basic = 0;
        for (int i = 0; i < label.Length; i++)
        {
            if (count == points.Length) throw new UriFormatException("Invalid IDN label.");
            int scalar = label[i];
            if (char.IsSurrogate(label[i]))
            {
                if (!char.IsSurrogatePair(label, i)) throw new UriFormatException("Invalid IDN label.");
                scalar = char.ConvertToUtf32(label, i++);
            }
            if (scalar < 128) output[basic++] = (char)scalar;
            points[count++] = scalar;
        }
        if (basic == count) return label;
        if (basic > 58) throw new UriFormatException("Invalid IDN label.");
        int length = basic;
        if (basic != 0) output[length++] = '-';
        int n = 128, bias = 72, delta = 0, done = basic;
        while (done < count)
        {
            int next = int.MaxValue;
            for (int i = 0; i < count; i++)
                if (points[i] >= n && points[i] < next) next = points[i];
            delta += (next - n) * (done + 1);
            n = next;
            for (int i = 0; i < count; i++)
            {
                if (points[i] < n) delta++;
                if (points[i] != n) continue;
                int q = delta;
                for (int k = 36; ; k += 36)
                {
                    int t = k <= bias ? 1 : k >= bias + 26 ? 26 : k - bias;
                    if (length >= 59) throw new UriFormatException("Invalid IDN label.");
                    int digit = q < t ? q : t + (q - t) % (36 - t);
                    output[length++] = (char)(digit < 26 ? 'a' + digit : '0' + digit - 26);
                    if (q < t) break;
                    q = (q - t) / (36 - t);
                }
                bias = Adapt(delta, done + 1, done == basic);
                delta = 0;
                done++;
            }
            delta++;
            n++;
        }
        return "xn--" + new string(output.Slice(0, length));
    }

    private static int Adapt(int delta, int size, bool first)
    {
        delta /= first ? 700 : 2;
        delta += delta / size;
        int bias = 0;
        while (delta > 455) { delta /= 35; bias += 36; }
        return bias + 36 * delta / (delta + 38);
    }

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
            bias = Adapt(position - previous, size, previous == 0);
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
