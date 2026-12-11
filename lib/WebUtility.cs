// WebUtility.HtmlEncode: text made safe to put in HTML, as .NET makes it, so
// code that writes HTML (templates, a page prerendered at build time) gives the
// same bytes here as on .NET.
//
//   string safe = WebUtility.HtmlEncode("<b>Tom & Jerry's</b>");
//   // &lt;b&gt;Tom &amp; Jerry&#39;s&lt;/b&gt;
//
// Like .NET's: < > & " ' become &lt; &gt; &amp; &quot; &#39;, U+00A0 to U+00FF
// become &#160; to &#255;, a character beyond U+FFFF (a surrogate pair) becomes
// its number (&#128512;), and a surrogate without its pair becomes U+FFFD. A
// string with nothing to encode comes back as it is, and null as null.
// What differs from .NET: there is no HtmlDecode, UrlEncode or UrlDecode yet.

using System.Runtime.InteropServices;

namespace System.Net;

public static class WebUtility
{
    /// <summary>Encodes <paramref name="value"/> for HTML text or a quoted
    /// attribute value, as .NET's WebUtility.HtmlEncode does.</summary>
    public static string? HtmlEncode(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value;
        long counted = EncodedLength(value);
        if (counted == value.Length && !HasSurrogate(value))
            return value;
        if (counted > int.MaxValue)
            throw new OutOfMemoryException();
        int length = (int)counted;
        // The length is known, so the encoding goes straight into the string:
        // nothing else is allocated, which no-GC zero mode would never free.
        string result = string.Allocate(length);
        Span<char> output;
        unsafe { output = MemoryMarshal.CreateSpan(ref result.FirstChar, length); } // SAFETY: the string is new, nothing else has it yet, and the span covers its length chars.
        int at = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '<': at = Put(output, at, "&lt;"); break;
                case '>': at = Put(output, at, "&gt;"); break;
                case '"': at = Put(output, at, "&quot;"); break;
                case '\'': at = Put(output, at, "&#39;"); break;
                case '&': at = Put(output, at, "&amp;"); break;
                default:
                    if (c >= 160 && c < 256)
                        at = PutNumber(output, at, c);
                    else if (char.IsSurrogate(c))
                    {
                        int scalar = NextScalar(value, ref i);
                        if (scalar > 0xFFFF)
                            at = PutNumber(output, at, scalar);
                        else
                            output[at++] = (char)scalar;
                    }
                    else
                        output[at++] = c;
                    break;
            }
        }
        return result;
    }

    // The encoded length, counted the way HtmlEncode writes; a long, as six
    // characters for each of a long string's can pass int.MaxValue.
    private static long EncodedLength(string value)
    {
        long length = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '<': case '>': length += 4; break;
                case '&': case '\'': length += 5; break;
                case '"': length += 6; break;
                default:
                    if (c >= 160 && c < 256)
                        length += 6;                        // &#160; .. &#255;
                    else if (char.IsSurrogate(c))
                    {
                        int scalar = NextScalar(value, ref i);
                        length += scalar > 0xFFFF ? Digits(scalar) + 3 : 1;
                    }
                    else
                        length++;
                    break;
            }
        }
        return length;
    }

    private static bool HasSurrogate(string value)
    {
        foreach (char c in value)
        {
            if (char.IsSurrogate(c))
                return true;
        }
        return false;
    }

    // The scalar value of the surrogate at i, moving i past a low surrogate it
    // pairs with; U+FFFD when it has no pair.
    private static int NextScalar(string value, ref int i)
    {
        char high = value[i];
        if (char.IsHighSurrogate(high) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
        {
            i++;
            return char.ConvertToUtf32(high, value[i]);
        }
        return 0xFFFD;
    }

    private static int Put(Span<char> output, int at, string text)
    {
        foreach (char c in text)
            output[at++] = c;
        return at;
    }

    private static int PutNumber(Span<char> output, int at, int number)
    {
        output[at++] = '&';
        output[at++] = '#';
        int digits = Digits(number);
        for (int d = digits - 1; d >= 0; d--)
        {
            output[at + d] = (char)('0' + number % 10);
            number /= 10;
        }
        at += digits;
        output[at++] = ';';
        return at;
    }

    private static int Digits(int number)
    {
        int digits = 1;
        while (number >= 10)
        {
            number /= 10;
            digits++;
        }
        return digits;
    }
}
