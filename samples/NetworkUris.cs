using System;

namespace NetworkUrisSample;

public static class Program
{
    public static int Main()
    {
        var uri = new Uri("HTTPS://user:pw@EXAMPLE.com:443/a/../b c?x=a b#f");
        if (uri.AbsoluteUri != "https://user:pw@example.com/b%20c?x=a%20b#f" ||
            !uri.IsDefaultPort || uri.Port != 443 || uri.Authority != "example.com") return 1;
        var builder = new UriBuilder(uri) { Query = "q=1", Fragment = "id", Path = "/x y" };
        if (builder.Uri.AbsoluteUri != "https://user:pw@example.com/x%20y?q=1#id") return 2;
        if (new Uri(uri, "../path").AbsoluteUri != "https://user:pw@example.com/path") return 3;
        string escaped = Uri.EscapeDataString("λ +/%");
        if (escaped != "%CE%BB%20%2B%2F%25" || Uri.UnescapeDataString(escaped) != "λ +/%") return 4;
        if (Uri.TryCreate("http://example.com:65536", UriKind.Absolute, out _)) return 5;
        if (!Uri.TryCreate("wss://[::1]:1234/ws", UriKind.Absolute, out var ws) ||
            ws.Port != 1234 || ws.Host != "[::1]") return 6;
        var origin = new Uri("https://example.com/a/b");
        if (new Uri(origin, " %2e%2E/%41%7e%2F ").AbsoluteUri != "https://example.com/A~%2F" ||
            new Uri(origin, "a\\b").AbsolutePath != "/a/a/b") return 7;
        if (new Uri(origin, "%CE%BB").ToString() != "https://example.com/a/λ" ||
            Uri.UnescapeDataString("%FF%20%E2%82%AC%e2%82") != "%FF €%e2%82") return 8;
        if (Uri.TryCreate("http://a@b@host", UriKind.Absolute, out _) ||
            Uri.TryCreate("http://[abc]", UriKind.Absolute, out _) ||
            Uri.TryCreate("http://a..b", UriKind.Absolute, out _)) return 9;
        Console.WriteLine("PASS network URIs");
        return 0;
    }
}
