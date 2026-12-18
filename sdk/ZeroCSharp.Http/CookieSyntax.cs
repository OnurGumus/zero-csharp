using System.Net.Http.Headers;

namespace System.Net.Http;

internal static class CookieSyntax
{
    // RFC 6265 cookie-octet, optionally surrounded by a pair of quotes.
    internal static bool Pair(string pair, out string name, out string value)
    {
        name = value = null;
        int start = CookieRules.ValueStart(pair.Length, pair.IndexOf('='));
        if (start < 0) return false;
        name = pair.Substring(0, start - 1);
        if (!HttpHeaders.Token(name)) return false;
        value = pair.Substring(start);
        int end = value.Length;
        int first = 0;
        if (end >= 2 && value[0] == '"' && value[end - 1] == '"') { first++; end--; }
        for (int i = first; i < end; i++)
            if (value[i] is < '!' or > '~' or '"' or ',' or ';' or '\\') return false;
        return true;
    }

    internal static bool ValidFlags(string name, bool secure, bool httpOnly,
        bool root, bool domain, bool partitioned, bool none)
    {
        bool host = name.StartsWith("__Host-", StringComparison.OrdinalIgnoreCase);
        bool http = name.StartsWith("__Http-", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("__Host-Http-", StringComparison.OrdinalIgnoreCase);
        return CookieRules.Accept(secure, httpOnly, root, domain, partitioned, none,
            name.StartsWith("__Secure-", StringComparison.OrdinalIgnoreCase), host, http);
    }
}
