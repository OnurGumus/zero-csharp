// Example: WebUtility.HtmlEncode (lib/WebUtility.cs), text made safe for HTML
// the way .NET makes it. dotnet/test.sh --bcl-types runs this against .NET's
// own WebUtility, so each line below is .NET's answer too.
// Build: ./build.sh WebEncode

using System;
using System.Net;
using System.Text;

namespace WebEncodeSample;

public static class Program
{
    // Read at run time, so the compiler can't fold the calls away.
    static string[] s_inputs =
    {
        "plain text",
        "<b>Tom & Jerry's \"show\"</b>",
        "caf\u00e9 \u00a0 \u00ff \u0100",
        "smile \ud83d\ude00 end",
        "lone \ud83d high",
        "lone \ude00 low",
        "\ude00\ud83d swapped",
        "",
        new string('<', 65),    // encoded, longer than 256 characters
    };

    public static int Main()
    {
        foreach (string input in s_inputs)
            Console.WriteLine(Show(WebUtility.HtmlEncode(input)!));
        Console.WriteLine(WebUtility.HtmlEncode(null) == null ? "null stays null" : "null changed");
        string plain = s_inputs[0];
        Console.WriteLine(ReferenceEquals(WebUtility.HtmlEncode(plain), plain)
            ? "nothing to encode: the same string" : "nothing to encode: a copy");
        return 0;
    }

    // Each character outside printable ASCII as \uXXXX, so what is checked is
    // HtmlEncode's answer: writing to the console would turn a surrogate left
    // in it into U+FFFD by itself.
    static string Show(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            if (c < ' ' || c > '~')
                sb.Append("\\u").Append(((int)c).ToString("X4"));
            else
                sb.Append(c);
        }
        return sb.ToString();
    }
}
