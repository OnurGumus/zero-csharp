global using System;
global using System.Globalization;
global using System.Collections;
global using System.Collections.Generic;
global using System.IO;
global using System.Numerics;
global using System.Text;
using System.Linq;
using ConvertNumber = ZeroTest.NumberConversion;
using Conversion = ZeroTest.Conversion;
using ZeroInt = ZeroTest.BigInteger;

int iterations = args.Length > 0 ? int.Parse(args[0]) : 1000;
var random = new Random(12345);
int checks = 0;
void Check(bool valid, string what)
{
    if (!valid) throw new Exception($"{what} at check {checks}");
    checks++;
}

static string TextOrException(Func<string> get)
{
    try { return get(); }
    catch (Exception e) { return e.GetType().Name + " " + e.Message; }
}

void CompareVersion(string input)
{
    byte[] bytes = Encoding.UTF8.GetBytes(input);
    string expected = TextOrException(() => Version.Parse(input).ToString());
    Check(TextOrException(() => ZeroTest.Version.Parse(input).ToString()) == expected &&
        TextOrException(() => ZeroTest.Version.Parse(bytes).ToString()) == expected,
        $"Version.Parse [{input}] expected {expected}");
    bool valid = Version.TryParse(input, out var version);
    Check(ZeroTest.Version.TryParse(input, out var actual) == valid &&
        actual?.ToString() == version?.ToString() &&
        ZeroTest.Version.TryParse(bytes, out var utf8) == valid &&
        utf8?.ToString() == version?.ToString(), $"Version.TryParse [{input}]");
}

foreach (string text in new[] { "", "1", "1.", ".2", "1.2.", "1..2", "1.2.3.4.5",
    "x.2.3.4.5", "1.\0", "1.2\0", " +01. 02 .+0003. -0 ", "1.2.3.λ",
    "-1.2", "1.-2", "1.2.-3", "1.2.-3.4", "1.2.3.-4", "1.2147483648",
    "-2147483648.0", "1.2.3.-2147483649", "1.2.3.2147483647" })
    CompareVersion(text);

byte[] malformedVersion = [49, 46, 0xff];
Check(TextOrException(() => Version.Parse(malformedVersion).ToString()) ==
    TextOrException(() => ZeroTest.Version.Parse(malformedVersion).ToString()) &&
    !ZeroTest.Version.TryParse(malformedVersion, out var rejected) && rejected is null,
    "Version malformed UTF-8");

var versions = new Random(640);
for (int i = 0; i < iterations; i++)
{
    var source = new Version(versions.Next(), versions.Next(), versions.Next(), versions.Next());
    int fields = versions.Next(2, 5);
    string text = source.ToString(fields);
    CompareVersion(text);
    int index = versions.Next(text.Length);
    CompareVersion(text.Insert(index, " .-+x0"[versions.Next(6)].ToString()));
    var a = Version.Parse(text);
    var b = ZeroTest.Version.Parse(text);
    Check(a.GetHashCode() == b.GetHashCode() && a.MajorRevision == b.MajorRevision &&
        a.MinorRevision == b.MinorRevision && a.CompareTo(source) == b.CompareTo(ZeroTest.Version.Parse(source.ToString())),
        "Version components " + text);
    int count = versions.Next(-1, 6);
    Check(TextOrException(() => a.ToString(count)) == TextOrException(() => b.ToString(count)),
        $"Version.ToString({count}) {text}");
    int requested = versions.Next(fields + 1);
    int size = versions.Next(text.Length + 2);
    char[] x = new string('#', size).ToCharArray(), y = (char[])x.Clone();
    byte[] u = Encoding.UTF8.GetBytes(x), v = (byte[])u.Clone();
    Check(a.TryFormat(x, requested, out int m) == b.TryFormat(y, requested, out int n) &&
        m == n && x.SequenceEqual(y) &&
        a.TryFormat(u, requested, out m) == b.TryFormat(v, requested, out n) &&
        m == n && u.SequenceEqual(v), $"Version.TryFormat {text} with {requested} fields in {size}");
}

foreach (string input in new[] { "0", "+0", "-0", " \t-42\r\n", "\v1\f", "123\0\0",
    "123 \0", "123\0 ", "\u00a01", "1\u2002", "", "+", " - 1", "000001234567890" })
{
    bool valid = BigInteger.TryParse(input, out var expected);
    bool parsed = ZeroInt.TryParse(input, out var actual);
    Check(valid == parsed && expected.ToString() == actual.ToString(),
        "BigInteger parsing " + input.Replace("\0", "\\0"));
}

foreach (string input in new[] { "https://u:p@EXAMPLE.org:443/a//b?q=1#old", "https://bücher.de/π",
    "https://例え.テスト/a/b/", "https://[fe80::1%25eth0]:8080/a", "file:///C:/a/b",
    "file://host/share/a", "mailto:joe@example.org?subject=hi", "urn:example:id", "news:abc" })
{
    var a = new Uri(input);
    var b = new ZeroTest.Uri(input);
    Check(a.Segments.SequenceEqual(b.Segments) && a.IdnHost == b.IdnHost, "URI segments and host " + input);
    foreach (var part in Enum.GetValues<UriPartial>())
        Check(a.GetLeftPart(part) == b.GetLeftPart((ZeroTest.UriPartial)part), "URI left " + input + part);
}
foreach (string input in new[] { "https://h/π", "https://[::1]/", "https://h/a%2Fb", "http://h/%ZZ",
    "http://h/a b", "file:///a/b", "abc", "/x", "a#b", "x/y:z", "?x:y", "a b", "π", "", "https://h/a?x[a]", "https://h/a#b#c", "http://h/😀",
    "  http://h/  ", "abc[d]", "./a b", "foo:%21", "//example.com/path", "file:/tmp/q",
    "http://h/\u0085", "http://h/\ud800", "http://h/\udc00", "http://h/%C2%80",
    "file://C:/a", "file:/C:/a", "file:///C:/a", "file:////a", "file://///host/a", "file:////",
    "file:///folder/a%2Fb", "file:///a%5cb", "file://host/share/%2f", "file:///a/../b",
    "file:///a%252Fb", "file:///dir?a=%2F", "file:///dir#%5C" })
    foreach (var kind in Enum.GetValues<UriKind>())
        Check(Uri.IsWellFormedUriString(input, kind) == ZeroTest.Uri.IsWellFormedUriString(input, (ZeroTest.UriKind)kind),
            "URI well formed " + input + " " + kind);

foreach (string address in new[] { "ftp://host/a", "gopher://host/a", "telnet://host/a",
    "nntp://host/a", "news:abc", "uuid:123", "https://host/a", "urn:abc" })
foreach (string suffix in new[] { "?b", "%3Fb", "#a?b", "?", "?b#c" })
    Check(Uri.IsWellFormedUriString(address + suffix, UriKind.Absolute) ==
        ZeroTest.Uri.IsWellFormedUriString(address + suffix, ZeroTest.UriKind.Absolute),
        "scheme query " + address + suffix);

static string AddressText<T>(string text) where T : ISpanParsable<T>, IUtf8SpanParsable<T>
{
    bool parsed = T.TryParse(text, null, out var a);
    bool chars = T.TryParse(text.AsSpan(), null, out var b);
    bool bytes = T.TryParse(Encoding.UTF8.GetBytes(text), null, out var c);
    if (parsed != chars || chars != bytes || a?.ToString() != b?.ToString() || b?.ToString() != c?.ToString())
        throw new Exception($"Parsing interfaces disagree on {text}");
    return parsed ? a!.ToString()! : TextOrException(() => T.Parse(text, null).ToString()!);
}

foreach (string host in new[] { "", "0", "10.0.1", "127.0.0.1", "256.0.0.1", "0x7f.1",
    "010.1", "::", "::1", "fe80::1%2", "2001:db8::1", "::ffff:127.0.0.1", "[::1]",
    "[127.0.0.1]", "[fe80::2%8]", "[::1", "[::]", "λ", new string('x', 256) })
foreach (string port in new[] { "", ":", ":0", ":80", ":65535", ":65536", ":0000080", ":0x80", ":abc" })
{
    // An unbracketed scope extends to the end of the text. Named interfaces
    // are OS-specific and Zero accepts only numeric scopes.
    string input = host == "fe80::1%2" && port != "" ? "[" + host + "]" + port : host + port;
    Check(AddressText<System.Net.IPAddress>(input) == AddressText<ZeroTest.IPAddress>(input),
        "IPAddress " + input);
    Check(AddressText<System.Net.IPEndPoint>(input) == AddressText<ZeroTest.IPEndPoint>(input),
        "IPEndPoint " + input);
}

foreach (string source in new[] { "mailto:user@example.org", "mailto:user@example.org/f/x",
    "news:abc", "urn:abc", "foo:x/y", "http://example.org/", "mailto:alice@a.com/a/",
    "mailto:alice@a.com:27/a/file", "http://h/%7buser%7d/", "http://h/%2f/" })
foreach (string target in new[] { "a", "/a", "mailto:foo@example.com", "mailto:joe@example.org/f/ok",
    "news:xyz", "urn:x", "foo:x/z", "http://elsewhere.org/", "mailto:bob@b.com/a/item",
    "mailto:bob@a.com/a/item", "mailto:bob@a.com:27/a/item", "http://h/%7Buser%7D/profile",
    "http://h/%2F/profile", "http://h/%2f/profile" })
{
    var expected = new Uri(source).IsBaseOf(new Uri(target, UriKind.RelativeOrAbsolute));
    var actual = new ZeroTest.Uri(source).IsBaseOf(new ZeroTest.Uri(target, ZeroTest.UriKind.RelativeOrAbsolute));
    Check(expected == actual, $"IsBaseOf {source} {target} expected {expected}");
}
foreach (string path in new[] { "file", "/a", "//[fe80::1%3]/x" })
{
    const string address = "http://[fe80::1%2]:8080/base/";
    Check(new Uri(new Uri(address), path).DnsSafeHost ==
        new ZeroTest.Uri(new ZeroTest.Uri(address), path).DnsSafeHost, "relative scope " + path);
}

foreach (string reference in new[] { "", " ", "http:", "?q=1", "#next" })
{
    const string address = "http://[fe80::1%2]:8080/base/?old#was";
    var expected = new Uri(new Uri(address), reference);
    var actual = new ZeroTest.Uri(new ZeroTest.Uri(address), reference);
    // .NET 11 omits the zone in some of these combinations. Zero must
    // retain it for routing, while producing the same public URI text.
    Check(expected.AbsoluteUri == actual.AbsoluteUri && actual.DnsSafeHost == "fe80::1%2",
        "inherited IPv6 interface " + reference);
}

var origin = new Uri("https://user:pw@EXAMPLE.org:443/a/b?q=1#old");
var zeroOrigin = new ZeroTest.Uri(origin.OriginalString);
foreach (string path in new[] { "", "../x", " ./a ", "/x", "//example.net:8080/y", "?q=2", "#new",
    "a\\b", "%2e%2E/x", "%41%7e%2F", "a b", "%CE%BB", "[a]", "😀", "./a//b/../", "a%2Fb" })
{
    var rel = new Uri(path, UriKind.Relative);
    var zrel = new ZeroTest.Uri(path, ZeroTest.UriKind.Relative);
    Check(origin.IsBaseOf(rel) == zeroOrigin.IsBaseOf(zrel) &&
        Uri.TryCreate(origin, rel, out var joined) == ZeroTest.Uri.TryCreate(zeroOrigin, zrel, out var zjoined) &&
        joined?.AbsoluteUri == zjoined?.AbsoluteUri, "base URI " + path);
    var expected = new Uri(origin, path);
    var actual = new ZeroTest.Uri(zeroOrigin, path);
    Check(expected.AbsoluteUri == actual.AbsoluteUri && expected.ToString() == actual.ToString(),
        $"relative URI {path} expected {expected.AbsoluteUri} ({expected}), got {actual.AbsoluteUri} ({actual})");
}
// The text of a $"{uri}": it fits exactly, and not in one character less.
void CompareText(Uri expected, ZeroTest.Uri actual)
{
    string text = expected.ToString();
    var exact = new char[text.Length];
    bool fits = actual.TryFormat(exact, out int written);
    Check(fits && written == text.Length && text.AsSpan().SequenceEqual(exact) && $"{actual:X}" == $"{expected:X}",
        $"URI text {expected.OriginalString}: [{text}] vs [{actual}]");
    if (text.Length == 0) return;
    var small = new char[text.Length - 1];
    var same = new char[text.Length - 1];
    Array.Fill(small, '#');
    Array.Fill(same, '#');
    Check(expected.TryFormat(small, out int a) == actual.TryFormat(same, out int b) && a == b &&
        small.AsSpan().SequenceEqual(same),
        $"URI text without room {expected.OriginalString}: {a} vs {b}");
}
foreach (string text in new[] { "http://h", "https://u:p@h:8443/a%20b/%CE%BB?q=%2B%41#%F0%9F%98%80",
    "a%20b", "ws://[fe80::1%25eth0]:9/", "http://h:7/%2541", "mailto:J%20D@h.org?s=%C3%A9", "http://h/%FF%ce" + new string('b', 200) + "%41" })
    CompareText(new Uri(text, UriKind.RelativeOrAbsolute), new ZeroTest.Uri(text, ZeroTest.UriKind.RelativeOrAbsolute));
void CompareComponents(string text)
{
    var a = new Uri(text, UriKind.RelativeOrAbsolute);
    var b = new ZeroTest.Uri(text, ZeroTest.UriKind.RelativeOrAbsolute);
    static string Result(Func<string> get)
    {
        try { return get(); }
        catch (ArgumentException e) { return e.GetType().Name; }
        catch (InvalidOperationException) { return "InvalidOperationException"; }
    }
    void CheckParts(int mask, int format)
    {
        string expected = Result(() => a.GetComponents((UriComponents)mask, (UriFormat)format));
        string actual = Result(() => b.GetComponents((ZeroTest.UriComponents)mask, (ZeroTest.UriFormat)format));
        Check(expected == actual, $"{text} components {mask} format {format}: [{expected}] vs [{actual}]");
    }
    for (int format = 1; format <= 3; format++)
    {
        CheckParts(int.MinValue, format);
        CheckParts(int.MinValue | 1, format);
        if (!a.IsAbsoluteUri) { CheckParts(16, format); continue; }
        for (int bits = 0; bits < 512; bits++)
        {
            CheckParts(bits, format);
            CheckParts(bits | (1 << 30), format);
        }
    }
    foreach (int mask in new[] { 1, 4, 8, 16, 128, int.MinValue })
        foreach (int format in new[] { -1, 0, 4 }) CheckParts(mask, format);
}

foreach (string text in new[] { "http://h", "foo://host", "https://@example.org:443/a?#",
    "http://u%40:p%20@EXAMPLE.com:81/a%2Fb%20c%CE%BB?x=y%2Bz#f%23g",
    "https://u:p@[fe80::1%25eth0]:444/a/b?x=%3F#f", "ws://127.1:80//one/two",
    "https://xn--bcher-kva.example./a", "http://xn--e1afmkfd.xn--p1ai/",
    "http://xn--fsqu00a.xn--0zwm56d/", "http://xn--e28h.org/", "http://xn--a.example/",
    "http://h/%3c%3E%5c%25%5B%00%ff%7f/%EF%BF%BD?q=%ee%80%80#%ee%80%80",
    "a%2Fb c%25λ?q#frag", "a%41%ZZ", "a\\b", "x?foo=%0A#f", "" })
    CompareComponents(text);

foreach (string text in new[] {
    "/", "/tmp/a b?x#y%20", "//server/share/a", @"C:\dir with space\a%20b?c#d", "d:/../a",
    @"\\SERVER\Share\a b", "C:relative", "file:", "file:/tmp/a", "file:relative",
    "file:///tmp/a%2Fb/./c%20d?k=v#f", "file:///tmp/%2E%2e/x", "file://", "file://host/",
    "file://host", "file://localhost/share/x", "file://server:88/x", "file://a@server/share",
    "file:C:/test", "file:///C:/a/../../b", "file://d:/a%5Cb", "file:///C:/a%2520b",
    "data:text/plain,hi there?x#f", "data:;base64,a+/=", "data:,a%2Fb/../xx+?q#f",
    "urn:isbn:9780000000000", "urn:example:a/../b", "tel:+123", "news:group?x#f",
    "custom:", "custom:/a/../b", "mailto:", "mailto:user@EXAMPLE.org?subject=Hello%20World",
    "mailto:user@host:28", "mailto:?subject=Hello", "mailto:user@", "http:bad", "https:/x" })
{
    foreach (var kind in new[] { UriKind.Relative, UriKind.RelativeOrAbsolute, UriKind.Absolute })
    {
        bool valid = Uri.TryCreate(text, kind, out var a);
        bool parsed = ZeroTest.Uri.TryCreate(text, (ZeroTest.UriKind)kind, out var b);
        Check(valid == parsed && a?.IsAbsoluteUri == b?.IsAbsoluteUri, $"URI kind {kind} {text}");
        if (a is not { IsAbsoluteUri: true } || b == null) continue;
        Check(a.AbsoluteUri == b.AbsoluteUri && a.AbsolutePath == b.AbsolutePath &&
            a.PathAndQuery == b.PathAndQuery && a.LocalPath == b.LocalPath &&
            a.IsFile == b.IsFile && a.IsUnc == b.IsUnc && a.IsLoopback == b.IsLoopback &&
            a.UserInfo == b.UserInfo && a.Authority == b.Authority && a.Port == b.Port &&
            (int)a.HostNameType == (int)b.HostNameType && a.ToString() == b.ToString(),
            $"URI {text}: {a.AbsoluteUri} [{a.LocalPath}] vs {b.AbsoluteUri} [{b.LocalPath}]");
        CompareText(a, b);
        if (kind != UriKind.RelativeOrAbsolute) continue;
        var expected = new UriBuilder(text);
        var actual = new ZeroTest.UriBuilder(text);
        Check(expected.ToString() == actual.ToString() && expected.Uri.AbsoluteUri == actual.Uri.AbsoluteUri,
            $"builder {text}: {expected} vs {actual}");
    }
}
// A scheme's own port is left out of the text, and doesn't change equality.
// (hh: because .NET takes the h: of custom://h:/a for a drive.)
foreach (string scheme in new[] { "http", "https", "ws", "wss", "ftp", "gopher", "nntp", "news", "telnet", "ldap",
    "net.tcp", "net.pipe", "ssh", "custom" })
    foreach (string port in new[] { "h:21", "h:23", "h:70", "h:80", "h:119", "h:389", "h:443", "h:808", "h:1234", "hh:",
        "h:0", "[::1]:80", "u@h", "u:p@h", "u@h:80" })
    {
        string text = scheme + "://h/a", ported = scheme + "://" + port + "/a";
        bool valid = Uri.TryCreate(ported, UriKind.Absolute, out var a);
        Check(valid == ZeroTest.Uri.TryCreate(ported, ZeroTest.UriKind.Absolute, out var b), $"port {ported} valid: {valid}");
        if (a == null || b == null) continue;
        Check(new Uri(text).Port == new ZeroTest.Uri(text).Port && a.Port == b.Port &&
            a.AbsoluteUri == b.AbsoluteUri && a.Authority == b.Authority && a.IsDefaultPort == b.IsDefaultPort &&
            a.Equals(new Uri(text)) == b.Equals(new ZeroTest.Uri(text)), $"port {ported}: {a.AbsoluteUri} vs {b.AbsoluteUri}");
    }
foreach (string text in new[] { "file:///tmp/a%20b?q#f", "file:///C:/a", "file://host/share/a",
    "data:text/plain,a%20b?x#f", "urn:example:id", "mailto:user@example.org?subject=Hello" })
    CompareComponents(text);

foreach (string source in new[] { "file:///C:/dir/a", "file:///tmp/a", "file://host/share/dir/a",
    "urn:example:id", "data:text/plain,hello", "mailto:user@example.org" })
foreach (string path in new[] { "next", "/top", "?q=2", "#new", "D:/docs/a", "urn:other:id" })
{
    var expected = new Uri(new Uri(source), path);
    var actual = new ZeroTest.Uri(new ZeroTest.Uri(source), path);
    Check(expected.AbsoluteUri == actual.AbsoluteUri,
        $"Resolve {source} + {path}: {expected.AbsoluteUri} vs {actual.AbsoluteUri}");
}

// Each scheme has its own rules for queries, backslashes, dot segments and
// numeric hosts.
static string Parts(Func<string> get)
{
    try { return get(); }
    catch (Exception e) { return e.GetType().Name; }
}
string[] schemes = { "http", "https", "ws", "wss", "ftp", "file", "gopher", "telnet", "nntp", "news", "ldap",
    "net.tcp", "net.pipe", "mailto", "mailto:u@", "custom", "ssh", "urn" };
foreach (string scheme in schemes)
    foreach (string host in new[] { "h", "12345", "0x7f.1", "127.1", "010.0.0.1", "1.2.3.4", "1.2.3.04", "1.2.3.256",
        "0.0.0.0", "1.2.3", "1.2.3.4.", "[::1]", "a_b", "H.X" })
        foreach (string path in new[] { "", "/", "/a?b", "/a\\b", "/a%5Cb", "/a%2Fb", "/a?x\\y", "/a#x?y", "/a?x#y",
            "/../a", "/a/../b\\..\\c", "\\a", "?q", "#f", "/a%3Fb" })
        {
            string text = scheme.EndsWith('@') ? scheme + host + path : scheme + "://" + host + path;
            // .NET leaves the dots in AbsolutePath here, but not in LocalPath.
            if (scheme == "file" && path == "/a/../b\\..\\c") continue;
            string expected = Parts(() => { var u = new Uri(text); return
                $"{u.AbsoluteUri} {u.Host} {u.HostNameType} {u.AbsolutePath} {u.Query} {u.Fragment} {u.LocalPath}"; });
            string actual = Parts(() => { var u = new ZeroTest.Uri(text); return
                $"{u.AbsoluteUri} {u.Host} {u.HostNameType} {u.AbsolutePath} {u.Query} {u.Fragment} {u.LocalPath}"; });
            Check(expected == actual, $"URI {text}: [{expected}] vs [{actual}]");
        }
// Backslashes count as slashes in front of a host, but not after it.
foreach (string scheme in new[] { "http", "HTTPS", "ws", "wss", "ftp", "file", "gopher", "telnet", "nntp", "news", "ldap",
    "net.tcp", "net.pipe", "mailto", "uuid", "custom", "urn" })
    foreach (string slashes in new[] { "", "/", "\\", "//", "\\\\", "/\\", "\\/", "///", "\\\\\\", "/\\/", "\\//", "//\\", "\\\\/", "////",
        "\\\\\\\\" })
        foreach (string rest in new[] { "", "h", "H/a", "h\\a", "h/a\\b", "h:81", "h:81\\x", "h?q\\r", "h#f\\g", "u@h/a", "u\\v@h", "c:", "c:/", "c:/a", "c:\\a\\..\\..\\b", "C|/a?q#f", "c:80/a",
            "[::1]", "h/../a", "a%5Cb", "h/\ud800%41", "h/%41?\udc00#\ud800" })
        {
            string text = scheme + ":" + slashes + rest;
            // .NET takes four backslashes after an unknown scheme for a path.
            if (slashes.StartsWith("\\\\\\\\") && scheme is "custom" or "urn") continue;
            // And for a file name after three separators, every backslash for a slash.
            if (scheme == "file" && slashes.Length > 2 && text.Contains('\\')) continue;
            if (scheme == "file" && slashes == "//" && rest.StartsWith('\\')) continue;
            // And a drive in a path without a host.
            if (slashes.Length < 2 && scheme is "custom" or "urn" && rest.Length > 2 && rest[1] is ':' or '|' && rest[2] is '/' or '\\') continue;
            // ToString: .NET shows a backslash of a path, a query or a fragment as it is.
            bool display = !text.Contains('\\');
            string expected = Parts(() => { var u = new Uri(text, UriKind.RelativeOrAbsolute); return !u.IsAbsoluteUri ? "relative" :
                $"{u.AbsoluteUri} {u.Host} {u.HostNameType} {u.AbsolutePath} {u.Query} {u.Fragment} {u.LocalPath} {(display ? u.ToString() : "")}"; });
            string actual = Parts(() => { var u = new ZeroTest.Uri(text, ZeroTest.UriKind.RelativeOrAbsolute); return !u.IsAbsoluteUri ? "relative" :
                $"{u.AbsoluteUri} {u.Host} {u.HostNameType} {u.AbsolutePath} {u.Query} {u.Fragment} {u.LocalPath} {(display ? u.ToString() : "")}"; });
            Check(expected == actual, $"URI {text}: [{expected}] vs [{actual}]");
            foreach (string start in new[] { "http://a/b/c", "file:///t/a", "custom:a/b" })
                // .NET refuses file:x after a base without a drive.
                if (start[0] != 'f' || scheme != "file" || slashes.Length > 1) Check(Parts(() => new Uri(new Uri(start), text).AbsoluteUri) ==
                    Parts(() => new ZeroTest.Uri(new ZeroTest.Uri(start), text).AbsoluteUri), $"Resolve {start} + {text}");
        }
foreach (string start in new[] { "http://a/b/c", "wss://a/b/c", "file:///C:/d/a", "file:///t/a", "file://h/s/a", "gopher://a/b/c", "ldap://a/b/c", "net.tcp://a/b/c", "custom://a/b/c",
    "custom://c:/b/d", "custom:a/b", "news:a/b" })
    foreach (string slashes in new[] { "/", "\\", "//", "/\\", "\\/", "///", "\\//", "/\\/", "\\/\\" })
        foreach (string rest in new[] { "", "h", "h/a", "h\\a", "c:/a", "?q", "#f", "../x" })
        {
            string text = slashes + rest;
            // .NET finds no drive in its own custom://c:/b/d here.
            if (start == "custom://c:/b/d" && slashes.Length > 1) continue;
            // A backslash can be part of a file's name here. And .NET takes .. for a host.
            if (start[0] == 'f' && (rest == "h\\a" || start == "file://h/s/a" && slashes == "\\")) continue;
            if (start[0] == 'c' && slashes.Length == 2 && rest == "../x") continue;
            string expected = Parts(() => new Uri(new Uri(start), text).AbsoluteUri);
            string actual = Parts(() => new ZeroTest.Uri(new ZeroTest.Uri(start), text).AbsoluteUri);
            Check(expected == actual, $"Resolve {start} + {text}: [{expected}] vs [{actual}]");
        }
// Plain paths, alone and as the base of a reference: every run of separators
// and every kind of escape.
string[] names = { "x", "..", ".", "%41", "%20", "%2F", "%5C", "%2e%2e", "%25", "%3F", "%C3%A9", "\u00e9", "%", "%2", "?q", "#f", " ", "/", "\\" };
// .NET isn't consistent about the other escapes in a text with a stray '%'
// (the loop below has those), and about a lone dot between an escaped and a
// plain separator.
bool Odd(string text) => System.Text.RegularExpressions.Regex.IsMatch(text,
    "%(?![0-9a-fA-F]{2}).*%(?!2e)|%(?!2e).*%(?![0-9a-fA-F]{2})|%(2F|5C)[.][/\\\\]|[/\\\\][.]%(2F|5C)");
// After a '%' that starts no escape, .NET leaves some escaped dots alone, and
// with them the .. in http://h/a%/%2e%2e/b. Here a dot is always decoded.
bool HiddenDot(string text) => System.Text.RegularExpressions.Regex.IsMatch(text, "%(?![0-9a-fA-F]{2}).{0,2}%2[eE]");
string WithPath(Func<(string, string)> read) => Parts(() => { var (uri, path) = read(); return uri + " " + path; });
var runs = new List<string> { "" };
for (int i = 0; runs[i].Length < 4; i++) { runs.Add(runs[i] + "/"); runs.Add(runs[i] + "\\"); }
foreach (string start in new[] { "C:\\d\\a", "C:\\\u00e9\\a", "\\\\h\\s\\a", "/t/a", "C:\\d\\\u00e9", "C:\\d\\100%", "C:\\100%\\a", "C:\\d\\\u00e9\\a",
    "\\\\h\\\u00e9\\a", "\\\\h\\s\\\u00e9", "\\\\h\\s\\\u00e9\\a", "/t/\u00e9", "/t/\u00e9/a", "/t/a%20b/c", "/t/a/..//b/c", "/", "C:\\d\\..", "\\\\h", "\\\\h\\s", "C:\\d\\x?y#z", "C:\\a%41\\b", "C:\\" })
    foreach (string run in runs)
        foreach (string x in names) foreach (string y in names) foreach (string z in new[] { "", "/b" })
        {
            string text = run + (x[0] is '/' or '\\' ? "" : "h/") + x + y + z;
            // .NET keeps a space at the end and drops an escaped one, takes the
            // dots off a name such as ..?q, and on Unix makes slashes of the other
            // backslashes after a single one.
            if (Odd(text) || text.EndsWith("%20") || text.EndsWith(' ') || text.Contains("/.?") || text.Contains("/..?") ||
                start[0] == '/' && run.Length < 2 && text[0] == '\\' && (text.Contains("%5C") || text.LastIndexOf('\\') > 0)) continue;
            // .NET makes a host of a folder's name: file://b/ for h/..//b after /.
            if (start == "/" && text == "h/..//b") continue;
            string expected = WithPath(() => { var u = new Uri(new Uri(start), text); return (u.AbsoluteUri, u.LocalPath); });
            string actual = WithPath(() => { var u = new ZeroTest.Uri(new ZeroTest.Uri(start), text); return (u.AbsoluteUri, u.LocalPath); });
            Check(expected == actual, $"Resolve {start} + {text}: [{expected}] vs [{actual}]");
        }
foreach (string start in new[] { "C:\\", "\\\\h\\s\\", "/", "custom://c:/", "custom:///c:/", "file:///c:/", "file:///", "file://h/s/", "http://h/" })
    foreach (string x in names) foreach (string y in names) foreach (string z in names)
    {
        string text = start + "a" + x + y + z + "b";
        if (Odd(text) || HiddenDot(text) && start.Contains("://")) continue;
        string expected = WithPath(() => { var u = new Uri(text); return (u.AbsoluteUri, u.LocalPath); });
        string actual = WithPath(() => { var u = new ZeroTest.Uri(text); return (u.AbsoluteUri, u.LocalPath); });
        Check(expected == actual, $"Path {text}: [{expected}] vs [{actual}]");
        if (start != "/" && start != "custom://c:/") continue;
        expected = WithPath(() => { var u = new Uri(new Uri("/t/a"), new Uri(text)); return (u.AbsoluteUri, u.LocalPath); });
        actual = WithPath(() => { var u = new ZeroTest.Uri(new ZeroTest.Uri("/t/a"), new ZeroTest.Uri(text)); return (u.AbsoluteUri, u.LocalPath); });
        Check(expected == actual, $"Join {text}: [{expected}] vs [{actual}]");
    }
// A Unix folder's name can start with a backslash. .NET makes hosts of these.
foreach (string start in new[] { "/./\\x/a", "/t/../\\x/a", "/t/..//x/a", "/" })
    foreach (string name in new[] { "b", "b/c", "./b", "../b", "..//b", "h/..//b", "h/../\\b" })
    {
        var joined = new ZeroTest.Uri(new ZeroTest.Uri(start), name);
        Check(joined.Host == "" && joined.LocalPath.EndsWith('b') | joined.LocalPath.EndsWith("b/c"), $"Resolve {start} + {name}: {joined.AbsoluteUri}");
    }
// A .. can't hide behind an escape, or behind a '%' before it.
foreach (string scheme in schemes.Append("custom://c:/").Append("file:///c:/"))
    foreach (string before in new[] { "", "a", "%", "a%", "100%", "%2", "%%", "%C3", "%zz", "a%2F", "%5C" })
        foreach (string dots in new[] { "..", "%2e%2e", "%2E.", ".%2e", "%2e", "%252e%252e", "%2%2e%2e", "%%2e%2e", ".%2%2e" })
            foreach (string after in new[] { "", "/b", "%2Fb", "%5Cb", "\\b", "%", "%/b", "?q", "/b/%/%2e%2e/%2E%2e/c" })
            {
                string text = scheme + (scheme.Contains(':') ? "" : "://h/") + "s/" + before + "/" + dots + after;
                if (HiddenDot(text))
                {
                    var path = new ZeroTest.Uri(text);
                    if (path.Scheme is not ("gopher" or "telnet" or "nntp" or "ldap" or "news" or "mailto"))
                        Check(!(path.AbsolutePath + "/").Contains("/../"), $"Dots {text}: {path.AbsolutePath}");
                    Check(!path.AbsolutePath.Contains("%2e", StringComparison.OrdinalIgnoreCase), $"Dots {text}: {path.AbsolutePath}");
                    continue;
                }
                // An empty name before the dots of an unknown scheme's drive path:
                // .NET's LocalPath takes the dots from the decoded text.
                if (scheme == "custom://c:/" && before is ("" or "a%2F" or "%5C")) continue;
                string expected = WithPath(() => { var u = new Uri(text); return (u.AbsolutePath, u.LocalPath); });
                string actual = WithPath(() => { var u = new ZeroTest.Uri(text); return (u.AbsolutePath, u.LocalPath); });
                Check(expected == actual, $"Dots {text}: [{expected}] vs [{actual}]");
            }
// A '%' that starts no escape can't become the start of one.
string[] percents = { "%", "%2", "%46", "%2F", "%25", "F", "..", "/", "%C3", "%a9", "\u00e9" };
foreach (string scheme in new[] { "http://h/", "http://h/?", "http://h/#", "net.tcp://h/", "file:///t/", "ftp://h/", "gopher://h/", "custom://h/", "custom:",
    "mailto:u@h?", "news:" })
    foreach (string x in percents) foreach (string y in percents) foreach (string z in percents)
    {
        string text = scheme + "a" + x + y + z + "b";
        // .NET makes %2F of the end of %%2%46.
        if (System.Text.RegularExpressions.Regex.IsMatch(text, "%(?![0-9a-fA-F]{2}).?%(?![0-9a-fA-F]{2})")) continue;
        string expected = Parts(() => new Uri(text).AbsoluteUri), actual = Parts(() => new ZeroTest.Uri(text).AbsoluteUri);
        Check(expected == actual, $"URI {text}: [{expected}] vs [{actual}]");
    }
// UnescapeDataString decodes the escapes, and keeps every other character.
string[] pieces = { "a", "\ud800", "\udc00", "\ud83d\ude00", "\u00e9", "%41", "%C3", "%A9", "%c3%a9", "%F0%9F", "%98%80", "%ED%A0%80", "%", "%4", "+",
    "%2B", "%00", "%F4%90%80%80", "%EF%BF%BF" };
foreach (string x in pieces) foreach (string y in pieces) foreach (string z in pieces)
{
    string text = x + y + z, expected = Uri.UnescapeDataString(text), actual = ZeroTest.Uri.UnescapeDataString(text);
    Check(expected == actual, $"unescape {string.Join(' ', text.Select(c => ((int)c).ToString("x")))}: " +
        $"[{string.Join(' ', expected.Select(c => ((int)c).ToString("x")))}] vs [{string.Join(' ', actual.Select(c => ((int)c).ToString("x")))}]");
}
foreach (string start in new[] { "http://h/a/b?q", "https://h/a/b", "ftp://h/a/b", "gopher://h/a/b", "ldap://h/a/b",
    "net.tcp://h/a/b", "custom://h/a/b", "custom:a/b", "custom:/a/b", "urn:e:f", "urn:e/f", "file:///t/a",
    "file://h/s/a", "file:///C:/d/a", "mailto:u@h.t", "news:a.b", "\\\\h\\s\\a" })
    foreach (string path in new[] { "x", "x\\y", "..\\x", "../x", "?z", "#z", "x?y", "x#y", "/x\\y", "\\x", "//g/x", "/",
        "./x", "a:b", "x y", "%5C", "..", "mailto:q@r", "../../../x", "a/./b/../c", "..\\..\\x?q#f", "../x?a/../b",
        "%2e%2e/x" })
    {
        // .NET escapes a leading backslash after a UNC share, without a
        // separator, and unescapes dots in a file name given without file:.
        if ((start == "file://h/s/a" && path == "\\x") || (start[0] == '\\' && path == "%2e%2e/x")) continue;
        string expected = Parts(() => new Uri(new Uri(start), path).AbsoluteUri);
        string actual = Parts(() => new ZeroTest.Uri(new ZeroTest.Uri(start), path).AbsoluteUri);
        Check(expected == actual, $"Resolve {start} + {path}: [{expected}] vs [{actual}]");
    }

CompareUriPair("file:///C:/dir/a", "file:///c:/DIR/A");
CompareUriPair("file:///C:/dir/a", "file:///D:/other");
CompareUriPair("file://host/share/a", "file://host/SHARE/b");
CompareUriPair("file:///tmp/a", "file:///tmp/A");
CompareUriPair("urn:example:a", "urn:example:b");
CompareUriPair("mailto:a@host", "mailto:b@host");

void CompareUriPair(string source, string target)
{
    var a = new Uri(source, UriKind.RelativeOrAbsolute);
    var b = new Uri(target, UriKind.RelativeOrAbsolute);
    var x = new ZeroTest.Uri(source, ZeroTest.UriKind.RelativeOrAbsolute);
    var y = new ZeroTest.Uri(target, ZeroTest.UriKind.RelativeOrAbsolute);
    bool equal = a == b;
    Check(equal == (x == y) && equal == !(x != y) && equal == x.Equals(y) &&
        equal == x.Equals((object)y) && a.Equals(target) == x.Equals(target) &&
        (!equal || x.GetHashCode() == y.GetHashCode()), $"URI equality {source} vs {target}");
    if (!a.IsAbsoluteUri || !b.IsAbsoluteUri) return;
    Uri expected = a.MakeRelativeUri(b);
    ZeroTest.Uri actual = x.MakeRelativeUri(y);
    Check(expected.OriginalString == actual.OriginalString &&
        expected.IsAbsoluteUri == actual.IsAbsoluteUri &&
        ReferenceEquals(expected, b) == ReferenceEquals(actual, y),
        $"MakeRelativeUri {source} to {target}: [{expected}] vs [{actual}]");
}

string[] uriValues = { "a", "a#f", "a%20b", "a b", "http://h", "http://h/",
    "http://u:p@h:80/a#f", "http://H/%61", "http://h/a?x=1", "http://h/a?x=1#f",
    "http://h/a/b", "http://h/a/b/", "http://h/a/b/c", "http://h/a/", "http://h/a//b",
    "http://h/a/a:b", "http://h/1:2", "http://h/a/λ x#f", "http://h/a/%ce%bb%20x",
    "http://h/a/%2f", "http://h/a/%2F", "http://h/%3c", "http://h/%3C",
    "http://h/%21", "http://h/!", "https://h/a", "http://h:81/a", "http://other/a",
    "http://[::1%25en0]/", "http://[::1%25en1]/" };
foreach (string source in uriValues)
foreach (string target in uriValues)
    CompareUriPair(source, target);

void CompareHost(string host)
{
    string url = "http://" + host + "/";
    var type = Uri.CheckHostName(host);
    var zeroType = ZeroTest.Uri.CheckHostName(host);
    Check((int)type == (int)zeroType, $"CheckHostName {host}: {type} vs {zeroType}");
    bool valid = Uri.TryCreate(url, UriKind.Absolute, out var a);
    bool parsed = ZeroTest.Uri.TryCreate(url, ZeroTest.UriKind.Absolute, out var b);
    Check(valid == parsed && a?.AbsoluteUri == b?.AbsoluteUri &&
        a?.DnsSafeHost == b?.DnsSafeHost && a?.IsLoopback == b?.IsLoopback &&
        (int?)a?.HostNameType == (int?)b?.HostNameType,
        $"URI {host}: {a?.AbsoluteUri} {a?.HostNameType} vs {b?.AbsoluteUri} {b?.HostNameType}");
}

foreach (string host in new[] { "", "localhost", "LOOPBACK", "localhost.", "example.org", "example.org:65535",
    "example.org:65536", "a@b@host", "foo[]", "a..b", "bad|host", "-abc", "a_b", "_abc",
    new string('a', 63), new string('a', 64), "λ.example", "例子.测试", "127", "127.1", "127.0.1",
    "127.255.1.2", "0x7f000001", "0177.0.0.1", "0xFFFFFFFF", "255.16777215", "255.16777216",
    "1.2.65535", "1.2.65536", "256.1", "08.1", "4294967296", "0x", "127.0.0.1.", "1.2.3.4.5",
    "1.2.3.0xFF", "[::1]:80", "[abc]", "[::1]x", "::1", "[::]", "[::1]", "[::1%en0]",
    "[fe80::1%25eth0]", "fe80::1%eth0", "[fe80::1%eth 0]", "[::1%foo:bar]", "[1::2::3]",
    "[1:2:3:4:5:6:7:8::]", "[1:2:3:4]", "[1:2:3:4:5:6:7:8:9]", "[1:2:3:4:5:6:7:]",
    "[:::]", "[2001:0DB8:0000:0:1:0:0:1]", "[::ffff:192.168.1.1]", "[::ffff:0.0.0.1]",
    "[::ffff:127.0.0.1]", "[::ffff:127.0.0.2]", "[::127.0.0.1]", "[::ffff:127.01.0.1]",
    "[::ffff:256.0.0.1]", "[::ffff:0:7f00:1]", "[1:2:3:4:0:5efe:c000:201]" })
    CompareHost(host);

var hosts = new Random(164);
for (int i = 0; i < iterations; i++)
{
    byte[] bytes = new byte[16];
    hosts.NextBytes(bytes);
    for (int j = 0; j < bytes.Length; j += 2)
        if (hosts.Next(2) == 0) bytes[j] = bytes[j + 1] = 0;
    string hex = Convert.ToHexString(bytes);
    CompareHost("[" + string.Join(":", Enumerable.Range(0, 8).Select(j => hex.Substring(j * 4, 4))) + "]");
    CompareHost($"{hosts.Next(256)}.{hosts.Next(16777218)}");
    CompareHost($"0x{hosts.NextInt64(1L << 33):x}");
}

foreach (string host in new[] { "EXAMPLE.org", "127.1", "::1", "[fe80::1%25en0]" })
foreach (string extra in new[] { "", "?q=1#frag", "?#id", "?a#", "??x##id", "#", "#f", "?" })
{
    var a = new UriBuilder("https", host, -1, "x[y]/a b", extra) { UserName = "a@b", Password = "x/?#y" };
    var b = new ZeroTest.UriBuilder("https", host, -1, "x[y]/a b", extra) { UserName = "a@b", Password = "x/?#y" };
    Check(a.Host == b.Host && a.ToString() == b.ToString() && a.Uri.AbsoluteUri == b.Uri.AbsoluteUri &&
        a.ToString() == b.ToString() && a.Port == b.Port && a.Path == b.Path && a.UserName == b.UserName,
        $"URI builder {host} {extra}: {a} vs {b}");
    a.Host = b.Host = "another.example";
    Check(a.Uri.AbsoluteUri == b.Uri.AbsoluteUri, "builder invalidation");
}
foreach (string host in new[] { "bad/host", "bad?query", "host#fragment", "user@host", "[abc]",
    "[::1", "::1]", "[::1]:80", "x:y", "2001:db8::1", "host", "host name" })
{
    static string Build(Func<string> make)
    {
        try { return make(); }
        catch (ArgumentException ex) { return ex.GetType().Name; }
    }
    Check(Build(() => new UriBuilder(scheme: "http", host: host, portNumber: 80).ToString()) ==
        Build(() => new ZeroTest.UriBuilder(scheme: "http", host: host, portNumber: 80).ToString()),
        "builder host " + host);
}
foreach (string data in new[] { "%", "%FF", "%e2%82", "%00", "%C0%80", "%ED%A0%80", "%F4%90%80%80",
    "%FF%20%CD%E2%82%AC%BD", "%25%2F%3F%23%40", "λ%CE%BB", "%f0%9f%98%80" })
    Check(Uri.UnescapeDataString(data) == ZeroTest.Uri.UnescapeDataString(data), "unescape " + data);

foreach (string path in new[] { "a b", "one/two", "a\\b", "aλ", "/%2e/x", "/%2F" })
{
    var expected = new UriBuilder(origin) { Path = path, Query = "?k=%41", Fragment = "a b" };
    var actual = new ZeroTest.UriBuilder(zeroOrigin) { Path = path, Query = "?k=%41", Fragment = "a b" };
    Check(expected.Uri.AbsoluteUri == actual.Uri.AbsoluteUri, "URI builder " + path);
}

void Compare<T>(Func<T> reference, Func<T> actual, string label)
{
    T expected;
    try { expected = reference(); }
    catch (Exception e) when (e is OverflowException or ArgumentException or DivideByZeroException)
    {
        try { actual(); }
        catch (Exception other) when (other.GetType() == e.GetType() &&
            (other as ArgumentException)?.ParamName == (e as ArgumentException)?.ParamName)
        { Check(true, label); return; }
        throw new Exception(label + " expected " + e.GetType().Name);
    }
    T got = actual();
    Check(EqualityComparer<T>.Default.Equals(expected, got), $"{label} expected {expected}, got {got}");
}

void CheckConversions<T>(T v) where T : INumberBase<T>
{
    Compare(() => byte.CreateChecked(v),
        () => (byte)ConvertNumber.Integer(v, 0, 255, Conversion.Checked), "checked byte");
    Compare(() => short.CreateSaturating(v),
        () => (short)ConvertNumber.Integer(v, short.MinValue, (ulong)short.MaxValue, Conversion.Saturating), "saturated short");
    Compare(() => uint.CreateTruncating(v),
        () => (uint)ConvertNumber.Integer(v, 0, uint.MaxValue, Conversion.Truncating), "truncated uint");
    Compare(() => long.CreateChecked(v),
        () => (long)ConvertNumber.Integer(v, long.MinValue, long.MaxValue, Conversion.Checked), "checked long");
    Compare(() => ulong.CreateSaturating(v),
        () => ConvertNumber.Integer(v, 0, ulong.MaxValue, Conversion.Saturating), "saturated ulong");
    Compare(() => decimal.CreateSaturating(v),
        () => ConvertNumber.DecimalValue(v, Conversion.Saturating), "saturated decimal");
    Compare(() => BigInteger.CreateChecked(v).ToString(),
        () => ZeroInt.CreateChecked(v).ToString(), "checked BigInteger");
    Compare(() => BigInteger.CreateTruncating(v).ToString(),
        () => ZeroInt.CreateTruncating(v).ToString(), "truncated BigInteger");
    Compare(() => float.CreateChecked(v), () => ConvertNumber.Single(v), "single");
    Compare(() => double.CreateChecked(v), () => ConvertNumber.Double(v), "double");
}

CheckConversions(sbyte.MinValue);
CheckConversions(byte.MaxValue);
CheckConversions(short.MinValue);
CheckConversions(ushort.MaxValue);
CheckConversions(int.MinValue);
CheckConversions(uint.MaxValue);
CheckConversions(long.MinValue);
CheckConversions(ulong.MaxValue);
CheckConversions(nint.MinValue);
CheckConversions(nuint.MaxValue);
CheckConversions(decimal.MaxValue);
CheckConversions(decimal.MinValue);
CheckConversions(-1.8m);
CheckConversions((Half)42.5f);
CheckConversions(float.MaxValue);
foreach (double d in new[] { -0.8, 256.9, double.NaN, double.NegativeInfinity, double.PositiveInfinity,
    double.MaxValue, double.Epsilon, (double)long.MinValue, (double)long.MaxValue, (double)ulong.MaxValue })
    CheckConversions(d);

foreach (double d in new[] { -0.125, -134.75, double.MaxValue, double.NaN, double.NegativeInfinity })
{
    Compare(() => new BigInteger(d).ToString(), () => new ZeroInt(d).ToString(), "double constructor");
    Compare(() => new BigInteger((float)d).ToString(), () => new ZeroInt((float)d).ToString(), "float constructor");
}
foreach (decimal d in new[] { decimal.MinValue, -0.9m, 1.2m, decimal.MaxValue })
    Compare(() => new BigInteger(d).ToString(), () => new ZeroInt(d).ToString(), "decimal constructor");

void CheckPartial<T>(string text, NumberStyles style) where T : INumberBase<T>
{
    bool ok = T.TryParsePartial(text, style, CultureInfo.InvariantCulture, out var expected, out int count);
    bool read = ZeroTest.Number.Partial<T>(text.AsSpan(), style, CultureInfo.InvariantCulture, out T? result, out int used);
    Check(ok == read && count == used && Equals(expected, result),
        $"partial {typeof(T)} '{text}' {style}: expected {expected}/{count}, got {result}/{used}");
    byte[] bytes = Encoding.UTF8.GetBytes(text);
    ok = T.TryParsePartial(bytes, style, CultureInfo.InvariantCulture, out expected, out count);
    read = ZeroTest.Number.Partial<T>(bytes, style, CultureInfo.InvariantCulture, out result, out used);
    Check(ok == read && count == used && Equals(expected, result), $"partial UTF-8 {typeof(T)} '{text}' {style}");
}

void CheckStyledBig(string text, NumberStyles style)
{
    bool ok = BigInteger.TryParse(text, style, CultureInfo.InvariantCulture, out var expected);
    bool read = ZeroInt.TryParse(text, style, null, out var result);
    Check(ok == read && expected.ToString(CultureInfo.InvariantCulture) == result.ToString(),
        $"styled BigInteger '{text}' {style}");
    bool utf8 = ZeroInt.TryParse(Encoding.UTF8.GetBytes(text), style, null, out var bytes);
    Check(utf8 == read && bytes == result, "BigInteger UTF-8");
}

foreach (string s in new[] { "", "  -123.00!", "1e+", "12\0\0!", "1,,2.0e3", "1.3x",
    "NaN!", " -Infinity x", "¤123.45x", "(12", "4294967296!", "0000.00001e+9", "0.00e-5",
    "1.23e37", new string('9', 280), "(123,456.00)", "1e-99", "111110001", "FF", "0FF" })
{
    CheckPartial<int>(s, NumberStyles.Any);
    CheckPartial<decimal>(s, NumberStyles.Any);
    CheckPartial<double>(s, NumberStyles.Float);
    CheckPartial<byte>(s, NumberStyles.HexNumber);
    CheckStyledBig(s, NumberStyles.Any);
    CheckStyledBig(s, NumberStyles.HexNumber);
    CheckStyledBig(s, NumberStyles.BinaryNumber);
}

var symbols = new NumericSymbols();
foreach (string s in new[] { "∞", "∞x", " +∞ ", "−∞!", "−12x", "123,5€", "−NaN" })
{
    byte[] bytes = Encoding.UTF8.GetBytes(s);
    bool ok = double.TryParsePartial(bytes, NumberStyles.Any, symbols, out var expected, out int count);
    bool read = ZeroTest.Number.Partial<double>(bytes, NumberStyles.Any, symbols, out var result, out int used);
    Check(ok == read && count == used && expected.Equals(result), $"UTF-8 symbols '{s}'");
}

var prefixes = new Random(817);
for (int i = 0; i < iterations; i++)
{
    string digits = prefixes.NextInt64().ToString(CultureInfo.InvariantCulture);
    string text = digits.Insert(prefixes.Next(digits.Length + 1), ".") + "e" + prefixes.Next(-35, 80);
    CheckPartial<int>(text + "!", NumberStyles.Any);
    CheckPartial<float>(text + "!", NumberStyles.Float);
    CheckPartial<decimal>(text + "!", NumberStyles.Any);
    CheckStyledBig(text, NumberStyles.Any);
    CheckStyledBig(digits, NumberStyles.HexNumber);
    CheckStyledBig(Convert.ToString(prefixes.NextInt64(), 2), NumberStyles.BinaryNumber);
}

void CheckFloating<T>(ZeroTest.FloatingBits format, T x, T y, T z, int n,
    Func<T, ulong> bits, Func<ulong, T> number) where T : IFloatingPointIeee754<T>
{
    ulong raw = bits(x);
    Func<ulong, T> toNumber = number;
    void Same(T expected, ulong actual, string op)
    {
        Check(bits(expected) == actual || (T.IsNaN(expected) && T.IsNaN(number(actual))),
            $"{typeof(T)} {op} {raw:X} {bits(y):X} {bits(z):X} {n}: {bits(expected):X} vs {actual:X}");
    }
    void Magnitude(T expected, bool max, bool number)
    {
        ulong actual = typeof(T) == typeof(Half)
            ? ZeroTest.FloatingBits.HalfMagnitude((ushort)raw, (ushort)bits(y), max, number)
            : format.PreferMagnitude(raw, bits(y), max, number) ? raw : bits(y);
        // Which of two NaNs .NET gives, and whether it quiets a signaling
        // one, depends on the processor (AVX-512 has an instruction for this).
        ulong nan = bits(T.NaN), quiet = nan & (0 - nan);
        Check(bits(expected) == actual || (T.IsNaN(expected) && T.IsNaN(toNumber(actual)) &&
                ((T.IsNaN(x) && T.IsNaN(y)) || (bits(expected) | quiet) == (actual | quiet))),
            $"{typeof(T)} magnitude {raw:X} {bits(y):X} {max} {number}: {bits(expected):X} vs {actual:X}");
    }
    Magnitude(T.MaxMagnitude(x, y), true, false);
    Magnitude(T.MinMagnitude(x, y), false, false);
    Magnitude(T.MaxMagnitudeNumber(x, y), true, true);
    Magnitude(T.MinMagnitudeNumber(x, y), false, true);
    Same(T.BitIncrement(x), format.Step(raw, true), "increment");
    Same(T.BitDecrement(x), format.Step(raw, false), "decrement");
    Same(T.ScaleB(x, n), format.ScaleB(raw, n), "scale");
    Same(T.FusedMultiplyAdd(x, y, z), format.FusedMultiplyAdd(raw, bits(y), bits(z)), "fma");
    Check(T.ILogB(x) == format.ILogB(raw), "ILogB");
    Span<byte> bytes = stackalloc byte[8];
    int size = x.WriteExponentLittleEndian(bytes);
    ulong exponent = (ulong)format.Exponent(raw) & (size == 1 ? 255UL : 65535UL);
    Check(bytes[0] == (byte)exponent && (size == 1 || bytes[1] == (byte)(exponent >> 8)), "exponent");
    Check(x.GetExponentShortestBitLength() == ZeroTest.FloatingBits.ExponentLength(
        size == 1 ? (sbyte)exponent : (short)exponent), "exponent length");
    bytes.Clear();
    x.WriteSignificandLittleEndian(bytes);
    Check(BitConverter.ToUInt64(bytes) == format.Significand(raw), "significand");
}

// Force cancellation, subnormal ties, overflow avoided by the addend,
// and a tiny addend breaking a tie in either direction.
double productDelta = double.ScaleB(1, -27);
foreach (var (x, y, z) in new (double, double, double)[]
{
    (0.0, -0.0, 0), (-0.0, 0.0, 0), (-3, 3, 0),
    (double.NaN, BitConverter.UInt64BitsToDouble(0x7FF8000000000001), 0),
    (1 + productDelta, 1 - productDelta, -1), (double.MaxValue, 2, -double.MaxValue),
    (double.Epsilon, 0.5, 0), (double.Epsilon, 0.5, double.Epsilon),
    (double.BitIncrement(1), 1.5, double.Epsilon),
    (double.BitIncrement(1), 1.5, -double.Epsilon),
    (double.NegativeZero, 1, double.NegativeZero), (double.PositiveInfinity, 0, 1),
    (1, double.PositiveInfinity, double.NegativeInfinity), (1, 1, -1)
})
    CheckFloating(ZeroTest.FloatingBits.Binary64, x, y, z, -1,
        BitConverter.DoubleToUInt64Bits, BitConverter.UInt64BitsToDouble);

var floats = new Random(314159);
ulong Raw() => (ulong)floats.NextInt64() | ((ulong)floats.Next(2) << 63);
for (int i = 0; i <= ushort.MaxValue; i++)
{
    CheckFloating(ZeroTest.FloatingBits.Binary16, BitConverter.UInt16BitsToHalf((ushort)i),
        BitConverter.UInt16BitsToHalf((ushort)Raw()), BitConverter.UInt16BitsToHalf((ushort)Raw()),
        i % 85 - 42, x => BitConverter.HalfToUInt16Bits(x), x => BitConverter.UInt16BitsToHalf((ushort)x));
}
for (int i = 0; i < iterations * 10; i++)
{
    int n = i % 8 == 0 ? int.MaxValue : i % 8 == 1 ? int.MinValue : floats.Next(-2200, 2200);
    CheckFloating(ZeroTest.FloatingBits.Binary32, BitConverter.UInt32BitsToSingle((uint)Raw()),
        BitConverter.UInt32BitsToSingle((uint)Raw()), BitConverter.UInt32BitsToSingle((uint)Raw()),
        n, x => BitConverter.SingleToUInt32Bits(x), x => BitConverter.UInt32BitsToSingle((uint)x));
    CheckFloating(ZeroTest.FloatingBits.Binary64, BitConverter.UInt64BitsToDouble(Raw()),
        BitConverter.UInt64BitsToDouble(Raw()), BitConverter.UInt64BitsToDouble(Raw()),
        n, BitConverter.DoubleToUInt64Bits, BitConverter.UInt64BitsToDouble);
}

static T ClampNative<T>(T value, T min, T max) where T : INumber<T> =>
    T.ClampNative(value, min, max);

var limit = BigInteger.One << 130;
foreach (var value in new[] { -limit - 1, -limit, BigInteger.Zero, limit, limit + 1 })
    Check(ZeroTest.NumberBounds.ClampNative(value, -limit, limit) == ClampNative(value, -limit, limit),
        "native clamp");
try
{
    ZeroTest.NumberBounds.ClampNative(BigInteger.Zero, limit, -limit);
    throw new Exception("native clamp accepted reversed bounds");
}
catch (ArgumentException) { checks++; }

void CheckBinary<T>(T value, ZeroInt zero) where T : IBinaryInteger<T>
{
    Check(T.PopCount(value).ToString() == ZeroInt.PopCount(zero).ToString(), $"popcount {value}");
    Check(T.LeadingZeroCount(value).ToString() == ZeroInt.LeadingZeroCount(zero).ToString(), $"leading {value}");
    Check(T.TrailingZeroCount(value).ToString() == ZeroInt.TrailingZeroCount(zero).ToString(), "trailing zeros");
    Check(T.IsPow2(value) == ZeroInt.IsPow2(zero), "power of two");
    if (T.IsPositive(value))
    {
        Check(T.Log2(value).ToString() == ZeroInt.Log2(zero).ToString(), "binary logarithm");
        Check(T.Log10(value).ToString() == ZeroInt.IntegerLog10(zero).ToString(), "decimal logarithm");
    }
    foreach (int shift in new[] { -33, 1, 32, 65, int.MaxValue, int.MinValue })
    {
        Check(T.RotateLeft(value, shift).ToString() == ZeroInt.RotateLeft(zero, shift).ToString(),
            $"rotate left {value} by {shift}");
        Check(T.RotateRight(value, shift).ToString() == ZeroInt.RotateRight(zero, shift).ToString(),
            $"rotate right {value} by {shift}");
    }
    int count = value.GetByteCount();
    Check(count == zero.BinaryByteCount(zero.GetBitLength()), $"binary width {value}");
    foreach (bool big in new[] { false, true })
    foreach (int length in new[] { count - 1, count + 1 })
    {
        var expected = new byte[length];
        expected.AsSpan().Fill(42);
        var actual = (byte[])expected.Clone();
        bool ok = big ? value.TryWriteBigEndian(expected, out int n) : value.TryWriteLittleEndian(expected, out n);
        Check(zero.WriteBinary(actual, big, out int written) == ok && written == n &&
            actual.AsSpan().SequenceEqual(expected), $"binary write {value}");
    }
}

void CheckBytes(BigInteger value, ZeroInt zero)
{
    CheckBinary(value, zero);
    Check(value.GetBitLength() == zero.GetBitLength(), "bit length");
    Check(value.ToByteArray().AsSpan().SequenceEqual(zero.ToByteArray()), "default signed encoding");
    foreach (bool unsigned in new[] { false, true })
    {
        Compare(() => value.GetByteCount(unsigned), () => zero.GetByteCount(unsigned), "byte count");
        foreach (bool big in new[] { false, true })
        {
            if (unsigned && value.Sign < 0)
            {
                Compare(() => value.ToByteArray(true, big), () => zero.ToByteArray(true, big), "negative unsigned bytes");
                Compare(() => value.TryWriteBytes(default, out _, true, big),
                    () => zero.TryWriteBytes(default, out _, true, big), "negative unsigned write");
                continue;
            }
            byte[] bytes = value.ToByteArray(unsigned, big);
            Check(bytes.AsSpan().SequenceEqual(zero.ToByteArray(unsigned, big)), "encoded bytes");
            Check(new ZeroInt(bytes, unsigned, big) == zero, "byte round trip");
            foreach (int size in new[] { bytes.Length - 1, bytes.Length, bytes.Length + 2 })
            {
                var expected = new byte[size + 2];
                expected.AsSpan().Fill(42);
                var actual = (byte[])expected.Clone();
                bool ok = value.TryWriteBytes(expected.AsSpan(1, size), out int n, unsigned, big);
                bool got = zero.TryWriteBytes(actual.AsSpan(1, size), out int count, unsigned, big);
                Check(ok == got && n == count && expected.AsSpan().SequenceEqual(actual), "span write");
            }
        }
    }
}

void CheckFixed<T>(byte[] bytes, bool signed) where T : IBinaryInteger<T>
{
    int size = T.Zero.GetByteCount();
    foreach (bool unsigned in new[] { false, true })
    foreach (bool big in new[] { false, true })
    {
        bool ok = big ? T.TryReadBigEndian(bytes, unsigned, out var x) :
            T.TryReadLittleEndian(bytes, unsigned, out x);
        bool read = ZeroTest.BinaryIntegerBytes.TryRead(bytes, unsigned, big, size, signed, out ulong bits);
        Check(ok == read && bits == ulong.CreateTruncating(x), $"read {typeof(T)} {unsigned} {big}");
        if (!ok) continue;
        byte[] expected = new byte[size];
        byte[] actual = new byte[size];
        if (big) x.WriteBigEndian(expected); else x.WriteLittleEndian(expected);
        Check(ZeroTest.BinaryIntegerBytes.TryWrite(bits, size, big, actual, out int n) &&
            n == size && actual.AsSpan().SequenceEqual(expected), "fixed width write");
    }
}

void CheckInput(byte[] bytes)
{
    CheckFixed<byte>(bytes, false);
    CheckFixed<sbyte>(bytes, true);
    CheckFixed<char>(bytes, false);
    CheckFixed<ushort>(bytes, false);
    CheckFixed<short>(bytes, true);
    CheckFixed<uint>(bytes, false);
    CheckFixed<int>(bytes, true);
    CheckFixed<ulong>(bytes, false);
    CheckFixed<long>(bytes, true);
    CheckFixed<nuint>(bytes, false);
    CheckFixed<nint>(bytes, true);
    Check(new BigInteger(bytes).ToString() == new ZeroInt(bytes).ToString(), "byte array");
    foreach (bool unsigned in new[] { false, true })
    foreach (bool big in new[] { false, true })
        Check(new BigInteger(bytes, unsigned, big).ToString() ==
              new ZeroInt(bytes, unsigned, big).ToString(), "byte span");
}

try { _ = new ZeroInt((byte[])null!); throw new Exception("null input accepted"); }
catch (ArgumentNullException e) { Check(e.ParamName == "value", "byte array parameter"); }
CheckInput([]);
foreach (int length in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 255, 256, 257, 1024 })
{
    var bytes = new byte[length];
    CheckInput(bytes);
    bytes.AsSpan().Fill(255);
    CheckInput(bytes);
    bytes[length - 1] = 128;
    CheckInput(bytes);
}

void CheckShift(BigInteger value, ZeroInt zero, int count)
{
    Check((value << count).ToString() == (zero << count).ToString(), $"left {value} by {count}");
    Check((value >> count).ToString() == (zero >> count).ToString(), $"right {value} by {count}");
    Check((value >>> count).ToString() == (zero >>> count).ToString(), $"logical {value} by {count}");
}

void CheckFormat(BigInteger value, ZeroInt zero, string format)
{
    string expected = value.ToString(format, CultureInfo.InvariantCulture);
    byte[] bytes = Encoding.UTF8.GetBytes(expected);
    Span<char> chars = new char[expected.Length];
    Span<byte> utf8 = new byte[bytes.Length];
    Check(zero.ToString(format, CultureInfo.InvariantCulture) == expected,
        $"BigInteger {value} {format}: expected {expected}, got {zero.ToString(format, CultureInfo.InvariantCulture)}");
    Check(zero.TryFormat(chars, out int written, format, CultureInfo.InvariantCulture) &&
        written == chars.Length && chars.SequenceEqual(expected), "BigInteger chars");
    Check(zero.TryFormat(utf8, out written, format, CultureInfo.InvariantCulture) &&
        written == bytes.Length && utf8.SequenceEqual(bytes), "BigInteger UTF-8");
    Check(!zero.TryFormat(chars.Slice(1), out written, format, CultureInfo.InvariantCulture) &&
        written == 0, "BigInteger short chars");
    Check(!zero.TryFormat(utf8.Slice(1), out written, format, CultureInfo.InvariantCulture) &&
        written == 0, "BigInteger short UTF-8");
}

foreach (long a in new[] { long.MinValue, long.MinValue + 1, -1, 0, 1, long.MaxValue })
foreach (long b in new[] { long.MinValue, long.MinValue + 1, -1, 0, 1, long.MaxValue })
{
    Check((ZeroTest.NumberBounds.PreferSigned(a, b, true) ? a : b) == long.MaxMagnitude(a, b), "long max magnitude");
    Check((ZeroTest.NumberBounds.PreferSigned(a, b, false) ? a : b) == long.MinMagnitude(a, b), "long min magnitude");
}

string[] formats = ["", "D6", "G20", "R2", "x", "X35", "B", "b71", "N", "F1", "E2", "e0", "C", "P3"];
foreach (int power in new[] { 0, 1, 7, 8, 15, 16, 23, 24, 30, 31, 32, 63, 64, 95, 127, 128, 256, 2048 })
foreach (int delta in new[] { -1, 0, 1 })
foreach (int sign in new[] { -1, 1 })
{
    BigInteger a = ((BigInteger.One << power) + delta) * sign;
    var x = ZeroInt.Parse(a.ToString());
    foreach (string format in formats) CheckFormat(a, x, format);
    CheckBytes(a, x);
    Compare(() => (byte)a, () => (byte)x, "byte cast");
    Compare(() => (sbyte)a, () => (sbyte)x, "sbyte cast");
    Compare(() => (ushort)a, () => (ushort)x, "ushort cast");
    Compare(() => (short)a, () => (short)x, "short cast");
    Compare(() => (uint)a, () => (uint)x, "uint cast");
    Compare(() => (ulong)a, () => (ulong)x, "ulong cast");
    Compare(() => (float)a, () => (float)x, "float cast");
    Compare(() => (double)a, () => (double)x, "double cast");
    Compare(() => (decimal)a, () => (decimal)x, "decimal cast");
    foreach (int count in new[] { -129, -64, -1, 0, 1, 31, 32, 33, 63, 64, 65, 127, 128, 129, 257 })
        CheckShift(a, x, count);
    Check((a << int.MinValue).ToString() == (x << int.MinValue).ToString(), "minimum left shift");
    Check((a >>> int.MaxValue).ToString() == (x >>> int.MaxValue).ToString(), "maximum logical shift");
}

foreach (int sign in new[] { -1, 0, 1 })
foreach (int power in new[] { 0, 1, 31, 64, 270, 1200 })
{
    BigInteger value = sign * ((BigInteger.One << power) + 1);
    var portable = ZeroInt.Parse(value.ToString());
    foreach (double basis in new[] { -1, 0, 0.5, 1, 2, Math.E, 10, double.PositiveInfinity, double.NaN })
    {
        double a = BigInteger.Log(value, basis), b = ZeroInt.Log(portable, basis);
        Check(a.Equals(b) || Math.Abs(a - b) < 1e-11, "BigInteger.Log");
    }
    foreach (int modulus in new[] { -77, -1, 0, 1, 103 })
    {
        Check(BigInteger.GreatestCommonDivisor(value, modulus).ToString() ==
            ZeroInt.GreatestCommonDivisor(portable, modulus).ToString(), "GCD");
        foreach (var exponent in new BigInteger[] { -1, 0, 1, 10, (BigInteger.One << 65) + 1 })
            Compare(() => BigInteger.ModPow(value, exponent, modulus).ToString(),
                () => ZeroInt.ModPow(portable, ZeroInt.Parse(exponent.ToString()), modulus).ToString(), "ModPow");
    }
}

foreach (var order in new[] { Comparer<int>.Default, Comparer<int>.Create((a, b) => b.CompareTo(a)) })
{
    int low = order.Compare(1, 8) < 0 ? 1 : 8, high = 9 - low;
    var a = new SortedSet<int>(order);
    var b = new ZeroTest.SortedSet<int>(order);
    var av = a.GetViewBetween(low, high);
    var bv = b.GetViewBetween(low, high);
    var edits = new Random(640);
    for (int i = 0; i < iterations; i++)
    {
        int n = edits.Next(-2, 12);
        switch (edits.Next(6))
        {
            case 0: Compare(() => av.Add(n), () => bv.Add(n), "view Add"); break;
            case 1: Check(av.Remove(n) == bv.Remove(n), "view Remove"); break;
            case 2: Check(a.Add(n) == b.Add(n), "parent Add"); break;
            case 3: a.Remove(n); b.Remove(n); break;
            case 4: if (n == 2) { av.Clear(); bv.Clear(); } break;
            default: Check(av.RemoveWhere(x => x < n) == bv.RemoveWhere(x => x < n), "RemoveWhere"); break;
        }
        Check(a.SequenceEqual(b) && av.SequenceEqual(bv) && av.Reverse().SequenceEqual(bv.Reverse()) &&
            av.Count == bv.Count && av.Min == bv.Min && av.Max == bv.Max, "live range");
    }
    var queue = new PriorityQueue<int, int>(order);
    var portable = new ZeroTest.PriorityQueue<int, int>(order);
    var pairs = portable.UnorderedItems;
    for (int i = 0; i < iterations; i++)
    {
        int key = edits.Next(20), p = edits.Next(40);
        if (edits.Next(2) == 0) { queue.Enqueue(key, p); portable.Enqueue(key, p); }
        else Check(queue.Remove(key, out var x, out var xp) == portable.Remove(key, out var y, out var yp)
            && x == y && xp == yp, "queue remove");
        Check(queue.UnorderedItems.SequenceEqual(pairs), "queue items");
    }
}

foreach (var comparison in new[] { StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase })
foreach (var terms in new string[][] { [], [""], ["a", "abc", "x"], ["λ", "😀", "aBC"] })
{
    var needles = System.Buffers.SearchValues.Create(terms, comparison);
    var portable = ZeroTest.SearchValues.Create(terms, comparison);
    foreach (string input in new[] { "", "abC", "a", "xxa", "Λ", "😀", "abc😀", "xyz" })
        Check(needles.Contains(input) == portable.Contains(input) &&
            input.AsSpan().IndexOfAny(needles) == ZeroTest.MemoryExtensions.IndexOfAny(input.AsSpan(), portable) &&
            input.AsSpan().ContainsAny(needles) == ZeroTest.MemoryExtensions.ContainsAny(input.ToCharArray().AsSpan(), portable),
            "string search values");
}

foreach (string input in new[] { "0", "  +42  ", "-0", "-0.0", "3.1", "1.000", "1E38", "1E39",
    "1E9999999", "1,456", "FF", "11", "101010", "01\0", "not an integer", "",
    "170141183460469231731687303715884105727", "170141183460469231731687303715884105728",
    "-170141183460469231731687303715884105728", "-170141183460469231731687303715884105729",
    "340282366920938463463374607431768211455", "340282366920938463463374607431768211456",
    new string('F', 32), new string('1', 129), new string('0', 200) + "1" })
foreach (NumberStyles style in new[] { NumberStyles.Integer, NumberStyles.HexNumber, NumberStyles.BinaryNumber,
    NumberStyles.Number, NumberStyles.Any })
{
    var culture = CultureInfo.InvariantCulture;
    byte[] encoded = Encoding.UTF8.GetBytes(input);
    foreach (bool unsigned in new[] { false, true })
    {
        string expected = TextOrException(() => unsigned ? UInt128.Parse(input, style, culture).ToString() :
            Int128.Parse(input, style, culture).ToString());
        string actual = TextOrException(() => unsigned ? ZeroTest.UInt128.Parse(input, style, culture).ToString() :
            ZeroTest.Int128.Parse(input, style, culture).ToString());
        Check(expected == actual, $"wide {input} {style} unsigned={unsigned} expected {expected}, got {actual}");
        Check((unsigned ? UInt128.TryParse(encoded, style, culture, out _) : Int128.TryParse(encoded, style, culture, out _)) ==
            (unsigned ? ZeroTest.UInt128.TryParse(encoded, style, culture, out _) : ZeroTest.Int128.TryParse(encoded, style, culture, out _)),
            "wide UTF-8 parse");
    }
}

foreach (var value in new[] { Int128.Zero, Int128.One, Int128.NegativeOne, Int128.MinValue, Int128.MaxValue })
foreach (string format in new[] { "D40", "N2", "E5", "g4", "x40", "B150", "P0", "R", "F" })
{
    var x = ZeroTest.Int128.Parse(value.ToString());
    string expected = value.ToString(format, CultureInfo.InvariantCulture);
    byte[] utf8 = new byte[expected.Length];
    Check(x.ToString(format, CultureInfo.InvariantCulture) == expected &&
        x.TryFormat(utf8, out int count, format, CultureInfo.InvariantCulture) &&
        count == utf8.Length && Encoding.UTF8.GetString(utf8) == expected &&
        !x.TryFormat(utf8.AsSpan(1), out count, format, CultureInfo.InvariantCulture) && count == 0,
        "wide format " + format + " " + value);
}

foreach (double value in new[] { double.NegativeInfinity, -1.5, -0.5, -double.Epsilon, -0.0,
    0.0, double.Epsilon, 0.5, 1.5, Math.ScaleB(1, 128), double.PositiveInfinity, double.NaN })
{
    Compare(() => UInt128.CreateChecked(value).ToString(),
        () => ConvertNumber.Wide(value, false, Conversion.Checked).ToString(), "checked UInt128 " + value);
    Compare(() => UInt128.CreateSaturating(value).ToString(),
        () => ConvertNumber.Wide(value, false, Conversion.Saturating).ToString(), "saturating UInt128 " + value);
    Compare(() => UInt128.CreateTruncating(value).ToString(),
        () => ConvertNumber.Wide(value, false, Conversion.Truncating).ToString(), "truncating UInt128 " + value);
}
var wideRandom = new Random(640);
for (int i = 0; i < iterations; i++)
{
    ulong NextPart() => (ulong)wideRandom.NextInt64() * 2 + (uint)wideRandom.Next(2);
    ulong hi = NextPart(), lo = NextPart(), h = NextPart(), l = NextPart();
    if ((i & 1) == 0) h = 0;
    if (i % 7 == 0) hi = h = 0;
    if (i % 11 == 0) hi = lo = ulong.MaxValue;
    if (i % 13 == 0) l = (uint)(i % 25);
    if (i % 17 == 0) { hi = 1UL << 63; lo = 0; }
    int shift = wideRandom.Next(-257, 258);
    {
        var a = new Int128(hi, lo);
        var b = new Int128(h, l);
        var x = new ZeroTest.Int128(hi, lo);
        var y = new ZeroTest.Int128(h, l);
        Check(a.ToString() == x.ToString() && a.ToString("X") == x.ToString("X") &&
            a.ToString("B") == x.ToString("B") && ZeroTest.Int128.Parse(a.ToString()) == x &&
            ZeroTest.Int128.Parse(a.ToString("X"), NumberStyles.HexNumber) == x, "Int128 text");
        Check((a + b).ToString() == (x + y).ToString() && (a - b).ToString() == (x - y).ToString()
            && (a * b).ToString() == (x * y).ToString(), "Int128 arithmetic");
        Compare(() => checked(a + b).ToString(), () => checked(x + y).ToString(), "Int128 checked sum");
        Compare(() => checked(a - b).ToString(), () => checked(x - y).ToString(), "Int128 checked difference");
        Compare(() => checked(a * b).ToString(), () => checked(x * y).ToString(), "Int128 checked product");
        Compare(() => (a / b).ToString(), () => (x / y).ToString(), "Int128 quotient");
        Compare(() => (a % b).ToString(), () => (x % y).ToString(), "Int128 remainder");
        Check(Int128.BigMul(a, b, out var low).ToString() ==
            ZeroTest.Int128.BigMul(x, y, out var portableLow).ToString() &&
            low.ToString() == portableLow.ToString(), "Int128 wide product");
        Check((a >> shift).ToString() == (x >> shift).ToString() &&
            (a >>> shift).ToString() == (x >>> shift).ToString() &&
            (a << shift).ToString() == (x << shift).ToString() &&
            Int128.RotateLeft(a, shift).ToString() == ZeroTest.Int128.RotateLeft(x, shift).ToString(),
            "Int128 shifts");
        Check(Int128.PopCount(a).ToString() == ZeroTest.Int128.PopCount(x).ToString() &&
            Int128.LeadingZeroCount(a).ToString() == ZeroTest.Int128.LeadingZeroCount(x).ToString() &&
            Int128.TrailingZeroCount(a).ToString() == ZeroTest.Int128.TrailingZeroCount(x).ToString(),
            "Int128 counts");
        Compare(() => long.CreateChecked(a),
            () => (long)ConvertNumber.Integer(x, long.MinValue, long.MaxValue, Conversion.Checked), "Int128 narrow");
        Check(double.CreateChecked(a) == ConvertNumber.Double(x) &&
            float.CreateChecked(a) == ConvertNumber.Single(x), "Int128 floating");
    }
    {
        var a = new UInt128(hi, lo);
        var b = new UInt128(h, l);
        var x = new ZeroTest.UInt128(hi, lo);
        var y = new ZeroTest.UInt128(h, l);
        Check(a.ToString() == x.ToString() && a.ToString("X") == x.ToString("X") &&
            a.ToString("B") == x.ToString("B") && ZeroTest.UInt128.Parse(a.ToString()) == x &&
            ZeroTest.UInt128.Parse(a.ToString("X"), NumberStyles.HexNumber) == x, "UInt128 text");
        Check((a + b).ToString() == (x + y).ToString() && (a - b).ToString() == (x - y).ToString()
            && (a * b).ToString() == (x * y).ToString(), "UInt128 arithmetic");
        Compare(() => checked(a + b).ToString(), () => checked(x + y).ToString(), "UInt128 checked sum");
        Compare(() => checked(a - b).ToString(), () => checked(x - y).ToString(), "UInt128 checked difference");
        Compare(() => checked(a * b).ToString(), () => checked(x * y).ToString(), "UInt128 checked product");
        Compare(() => (a / b).ToString(), () => (x / y).ToString(), "UInt128 quotient");
        Compare(() => (a % b).ToString(), () => (x % y).ToString(), "UInt128 remainder");
        Check(UInt128.BigMul(a, b, out var low).ToString() ==
            ZeroTest.UInt128.BigMul(x, y, out var portableLow).ToString() &&
            low.ToString() == portableLow.ToString(), "UInt128 wide product");
        Check((a >> shift).ToString() == (x >> shift).ToString() &&
            (a >>> shift).ToString() == (x >>> shift).ToString() &&
            (a << shift).ToString() == (x << shift).ToString() &&
            UInt128.RotateLeft(a, shift).ToString() == ZeroTest.UInt128.RotateLeft(x, shift).ToString(),
            "UInt128 shifts");
        Check(UInt128.PopCount(a).ToString() == ZeroTest.UInt128.PopCount(x).ToString() &&
            UInt128.LeadingZeroCount(a).ToString() == ZeroTest.UInt128.LeadingZeroCount(x).ToString() &&
            UInt128.TrailingZeroCount(a).ToString() == ZeroTest.UInt128.TrailingZeroCount(x).ToString(),
            "UInt128 counts");
        Compare(() => long.CreateChecked(a),
            () => (long)ConvertNumber.Integer(x, long.MinValue, long.MaxValue, Conversion.Checked), "UInt128 narrow");
        Check(double.CreateChecked(a) == ConvertNumber.Double(x) &&
            float.CreateChecked(a) == ConvertNumber.Single(x), "UInt128 floating");
    }
    byte[] data = new byte[wideRandom.Next(0, 20)];
    wideRandom.NextBytes(data);
    foreach (bool unsigned in new[] { false, true })
    {
        bool ok = ReadWide<Int128>(data, unsigned, out var a);
        Check(ZeroTest.Int128.TryReadBigEndian(data, unsigned, out var x) == ok &&
            (!ok || a.ToString() == x.ToString()), "Int128 read");
        ok = ReadWide<UInt128>(data, unsigned, out var b);
        Check(ZeroTest.UInt128.TryReadBigEndian(data, unsigned, out var y) == ok &&
            (!ok || b.ToString() == y.ToString()), "UInt128 read");
    }
}
static bool ReadWide<T>(byte[] bytes, bool unsigned, out T value) where T : IBinaryInteger<T> =>
    T.TryReadBigEndian(bytes, unsigned, out value!);

var heap = new PriorityQueue<int, int>();
var zeroHeap = new ZeroTest.PriorityQueue<int, int>();
// A sorted set against another collection. Items have a mark, so that which of
// several equal ones stays shows too; the comparers call different keys equal.
var marks = new Random(2718);
var orders = new IComparer<(int Key, int Mark)>[] { Order(100), Order(7), Order(1) };
static IComparer<(int Key, int Mark)> Order(int keys) =>
    Comparer<(int Key, int Mark)>.Create((a, b) => (a.Key % keys).CompareTo(b.Key % keys));
for (int i = 0; i < 40 * iterations; i++)
{
    (int, int)[] Items() => Enumerable.Range(0, marks.Next(marks.Next(40) + 1))
        .Select(_ => (marks.Next(marks.Next(50) + 1), marks.Next())).ToArray();
    var order = orders[marks.Next(3)];
    var (mine, theirs) = (Items(), Items());
    if (marks.Next(4) == 0) theirs = mine.Take(marks.Next(mine.Length + 1)).Concat(theirs.Take(marks.Next(3))).ToArray();
    var net = new SortedSet<(int, int)>(mine, order);
    var zero = new ZeroTest.SortedSet<(int, int)>(mine, order);
    Check(net.SequenceEqual(zero), "SortedSet items");
    // An array, a sequence without a count, or a sorted set.
    int kind = marks.Next(4);
    var other = kind == 3 ? orders[marks.Next(3)] : order;
    IEnumerable<(int, int)> netOther = kind == 0 ? theirs : kind == 1 ? theirs.Where(_ => true) : new SortedSet<(int, int)>(theirs, other);
    IEnumerable<(int, int)> zeroOther = kind == 0 ? theirs : kind == 1 ? theirs.Where(_ => true) : new ZeroTest.SortedSet<(int, int)>(theirs, other);
    if (marks.Next(20) == 0) (netOther, zeroOther) = (net, zero);
    Check(net.IsSubsetOf(netOther) == zero.IsSubsetOf(zeroOther), "SortedSet.IsSubsetOf");
    Check(net.IsProperSubsetOf(netOther) == zero.IsProperSubsetOf(zeroOther), "SortedSet.IsProperSubsetOf");
    Check(net.IsSupersetOf(netOther) == zero.IsSupersetOf(zeroOther), "SortedSet.IsSupersetOf");
    Check(net.IsProperSupersetOf(netOther) == zero.IsProperSupersetOf(zeroOther), "SortedSet.IsProperSupersetOf");
    Check(net.SetEquals(netOther) == zero.SetEquals(zeroOther), "SortedSet.SetEquals");
    Check(net.Overlaps(netOther) == zero.Overlaps(zeroOther), "SortedSet.Overlaps");
    int operation = marks.Next(4), before = net.Count;
    switch (operation)
    {
        case 0: net.UnionWith(netOther); zero.UnionWith(zeroOther); break;
        case 1: net.IntersectWith(netOther); zero.IntersectWith(zeroOther); break;
        case 2: net.ExceptWith(netOther); zero.ExceptWith(zeroOther); break;
        default: net.SymmetricExceptWith(netOther); zero.SymmetricExceptWith(zeroOther); break;
    }
    Check(net.SequenceEqual(zero), $"SortedSet after operation {operation} on {before} items, other kind {kind}");
}
var set = new SortedSet<int>();
var zeroSet = new ZeroTest.SortedSet<int>();
var map = new SortedDictionary<int, int>();
var zeroMap = new ZeroTest.SortedDictionary<int, int>();
Encoding[] encodings = [Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode,
    Encoding.UTF32, new UTF32Encoding(true, false), Encoding.ASCII, Encoding.Latin1];
// A failed single-character decode rewinds a seekable stream. A block
// read leaves the bytes it fetched consumed, even on a short output buffer.
void CompareCharacters(Encoding encoding, byte[] bytes, int count, int chunk)
{
    using var a = new ShortReads(bytes, chunk);
    using var b = new ShortReads(bytes, chunk);
    using var expected = new BinaryReader(a, encoding, true);
    using var actual = new ZeroTest.BinaryReader(b, encoding, true);
    static string Result(Func<string> read)
    {
        try { return read(); }
        catch (ArgumentException ex) { return ex.GetType().Name; }
        catch (EndOfStreamException) { return "EOF"; }
    }
    void Compare(string operation, Func<string> reference, Func<string> portable)
    {
        string left = Result(reference);
        string right = Result(portable);
        Check(left == right && a.Position == b.Position,
            $"{operation} {encoding.WebName} chunk {chunk} {Convert.ToHexString(bytes)}: " +
            $"{left} at {a.Position} vs {right} at {b.Position}");
    }
    Compare($"ReadChars({count})", () => new string(expected.ReadChars(count)),
        () => new string(actual.ReadChars(count)));

    a.Position = b.Position = 0;
    using var first = new BinaryReader(a, encoding, true);
    using var second = new ZeroTest.BinaryReader(b, encoding, true);
    Compare("PeekChar", () => first.PeekChar().ToString(), () => second.PeekChar().ToString());
    Compare("Read", () => first.Read().ToString(), () => second.Read().ToString());
    Compare("ReadChar", () => first.ReadChar().ToString(), () => second.ReadChar().ToString());
}

// A stream failure after the first byte is not a decoding error.
using (var a = new FailingRead())
using (var b = new FailingRead())
using (var reference = new BinaryReader(a))
using (var portable = new ZeroTest.BinaryReader(b))
{
    bool expected = false, actual = false;
    try { reference.Read(); } catch (ArgumentException) { expected = true; }
    try { portable.Read(); } catch (ArgumentException) { actual = true; }
    Check(expected && actual && a.Position == b.Position, "Read after stream failure");
}

foreach (var encoding in encodings.Append(new UTF8Encoding(false, true)))
{
    foreach (string text in new[] { "", "aéλ", "😀abc", "a😀b", new string('a', 127) + "😀λ!" })
    {
        var bytes = encoding.GetBytes(text);
        foreach (int chunk in new[] { 1, 3, 128 })
        foreach (int count in new[] { 1, 2, 3, 127, 128, 129, 130, 140 })
            CompareCharacters(encoding, bytes, count, chunk);
    }
}

for (int i = 0; i < iterations; i++)
{
    byte[] bytes = new byte[random.Next(1, 80)];
    random.NextBytes(bytes);
    // Invalid byte runs must survive verbatim, even next to a valid UTF-8 scalar.
    var encoded = new StringBuilder();
    for (int j = 0; j < bytes.Length; j++)
        encoded.Append('%').Append(bytes[j].ToString((j & 1) == 0 ? "X2" : "x2"));
    string data = encoded.ToString();
    Check(Uri.UnescapeDataString(data) == ZeroTest.Uri.UnescapeDataString(data), "escaped bytes " + data);

    var a = new BigInteger(bytes);
    var b = new BigInteger(bytes.AsSpan(0, random.Next(1, bytes.Length + 1)));
    if (b.IsZero) b = -1;
    if ((i & 1) != 0) b = -b;
    var x = ZeroInt.Parse(a.ToString());
    var y = ZeroInt.Parse(b.ToString());
    CheckFormat(a, x, formats[i % formats.Length]);
    Check(ZeroInt.IsNegative(x) == BigInteger.IsNegative(a), "big sign");
    Check(ZeroInt.CopySign(x, y).ToString() == BigInteger.CopySign(a, b).ToString(), "big copy sign");
    Check(ZeroInt.MinMagnitude(x, y).ToString() == BigInteger.MinMagnitude(a, b).ToString(), "big min magnitude");
    Check(ZeroInt.MaxMagnitude(x, y).ToString() == BigInteger.MaxMagnitude(a, b).ToString(), "big max magnitude");
    CheckInput(bytes);
    CheckBytes(a, x);
    if ((i & 31) == 0)
    {
        CheckConversions(BitConverter.Int64BitsToDouble(long.CreateTruncating(a)));
        CheckConversions((ulong)(a & ulong.MaxValue));
        Compare(() => decimal.CreateChecked(a), () => x.AsDecimal(Conversion.Checked), "checked decimal");
        Compare(() => long.CreateChecked(a),
            () => (long)x.IntegerBits(long.MinValue, long.MaxValue, Conversion.Checked), "BigInteger overflow");
    }
    Check(double.CreateChecked(a) == x.AsDouble(), $"BigInteger to double {a}");
    Check(decimal.CreateSaturating(a) == x.AsDecimal(Conversion.Saturating), "BigInteger to decimal");
    Check(ulong.CreateTruncating(a) == x.IntegerBits(0, ulong.MaxValue, Conversion.Truncating), "low 64 bits");
    Check(int.CreateSaturating(a) == (int)x.IntegerBits(int.MinValue, int.MaxValue, Conversion.Saturating),
        "BigInteger to int");
    Check((a + b).ToString() == (x + y).ToString(), "sum");
    Check((a - b).ToString() == (x - y).ToString(), "difference");
    Check((a * b).ToString() == (x * y).ToString(), "product");
    Check((a & b).ToString() == (x & y).ToString(), "and");
    Check((a | b).ToString() == (x | y).ToString(), "or");
    Check((a ^ b).ToString() == (x ^ y).ToString(), "xor");
    Check((~a).ToString() == (~x).ToString(), "complement");
    CheckShift(a, x, i % 769 - 384);
    var q = ZeroInt.DivRem(x, y, out var r);
    Check((a / b).ToString() == q.ToString() && (a % b).ToString() == r.ToString(), "division");

    var list = new LinkedList<byte>(bytes);
    var zeroList = new ZeroTest.LinkedList<byte>(bytes);
    var last = list.Last!;
    var zeroLast = zeroList.Last!;
    list.Remove(last);
    zeroList.Remove(zeroLast);
    Check(zeroLast.List == null && zeroLast.Next == null && zeroLast.Previous == null,
        "detached linked node");
    list.AddFirst(last);
    zeroList.AddFirst(zeroLast);
    list.AddAfter(last, bytes[0]);
    zeroList.AddAfter(zeroLast, bytes[0]);
    Check(System.Linq.Enumerable.SequenceEqual(list, zeroList) &&
        zeroLast.Next!.Previous == zeroLast && zeroList.Last!.Value == list.Last!.Value,
        "linked node reinsertion");

    int key = random.Next(33);
    if ((i & 3) < 2)
    {
        Check(set.Add(key) == zeroSet.Add(key), "set insertion");
        map[key] = zeroMap[key] = i;
    }
    else
    {
        Check(set.Remove(key) == zeroSet.Remove(key), "set removal");
        Check(map.Remove(key) == zeroMap.Remove(key), "map removal");
    }
    Check(System.Linq.Enumerable.SequenceEqual(set, zeroSet), "set order");
    Check(System.Linq.Enumerable.SequenceEqual(map, zeroMap), "map order");
    heap.Enqueue(i, key);
    zeroHeap.Enqueue(i, key);
    if ((i & 3) != 0) Check(heap.Dequeue() == zeroHeap.Dequeue(), "heap order");

    var encoding = encodings[i % encodings.Length];
    int split = random.Next(bytes.Length + 1);
    var segment = new ArraySegment<byte>(bytes).Slice(split);
    var zeroSegment = new ZeroTest.ArraySegment<byte>(bytes).Slice(split);
    Check(zeroSegment.Array == bytes && zeroSegment.Offset == split &&
        segment.AsSpan().SequenceEqual(zeroSegment.ToArray()), "segment view");
    var values = System.Buffers.SearchValues.Create(bytes.AsSpan(0, split));
    var zeroValues = ZeroTest.SearchValues.Create(bytes.AsSpan(0, split));
    ReadOnlySpan<byte> tail = segment;
    Check(tail.IndexOfAny(values) == ZeroTest.MemoryExtensions.IndexOfAny(tail, zeroValues) &&
        tail.LastIndexOfAnyExcept(values) == ZeroTest.MemoryExtensions.LastIndexOfAnyExcept(tail, zeroValues),
        "byte searches");

    char[] chars = new char[encoding.GetMaxCharCount(bytes.Length) + 4];
    CompareCharacters(encoding, bytes, i % 39, 1 + i % 11);
    var decoder = new ZeroTest.Decoder(encoding);
    int first = decoder.GetChars(bytes.AsSpan(0, split), chars, false);
    int rest = decoder.GetChars(bytes.AsSpan(split), chars.AsSpan(first), true);
    Check(new string(chars, 0, first + rest) == encoding.GetString(bytes), "decoder " + encoding.WebName);
    string text = "x😀" + Encoding.Unicode.GetString(bytes) + "λ";
    int middle = random.Next(text.Length + 1);
    var letters = System.Buffers.SearchValues.Create(text.AsSpan(0, middle));
    var zeroLetters = ZeroTest.SearchValues.Create(text.AsSpan(0, middle));
    ReadOnlySpan<char> suffix = text.AsSpan(middle);
    Check(suffix.LastIndexOfAny(letters) == ZeroTest.MemoryExtensions.LastIndexOfAny(suffix, zeroLetters) &&
        suffix.IndexOfAnyExcept(letters) == ZeroTest.MemoryExtensions.IndexOfAnyExcept(suffix, zeroLetters),
        "character searches");

    var encoder = new ZeroTest.Encoder(encoding);
    byte[] output = new byte[encoding.GetMaxByteCount(text.Length)];
    int n = encoder.GetBytes(text.AsSpan(0, middle), output, false);
    n += encoder.GetBytes(text.AsSpan(middle), output.AsSpan(n), true);
    Check(output.AsSpan(0, n).SequenceEqual(encoding.GetBytes(text)), "encoder " + encoding.WebName);

    long value = random.NextInt64() * ((i & 1) == 0 ? -1 : 1);
    using var memory = new MemoryStream();
    using var writer = new ZeroTest.BinaryWriter(memory, encoding, true);
    writer.Write7BitEncodedInt64(value);
    writer.Write(text);
    using var reference = new MemoryStream();
    using var expected = new BinaryWriter(reference, encoding, true);
    expected.Write7BitEncodedInt64(value);
    expected.Write(text);
    Check(memory.ToArray().AsSpan().SequenceEqual(reference.ToArray()), "binary representation");
    memory.Position = 0;
    using var reader = new ZeroTest.BinaryReader(memory, encoding, true);
    Check(reader.Read7BitEncodedInt64() == value && reader.ReadString() ==
        encoding.GetString(encoding.GetBytes(text)), "binary read");
}
// Text that comes in pieces, is cut short, or ends inside a character.
var strict = new Encoding[] { new UTF8Encoding(false, true), new UnicodeEncoding(false, false, true),
    new UnicodeEncoding(true, false, true), new UTF32Encoding(false, false, true) };
foreach (var encoding in new Encoding[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32 }.Concat(strict))
    foreach (int pad in new[] { 0, 1, 10, 62, 63, 64, 125, 126, 127, 128, 129, 254, 1000 })
        foreach (int piece in new[] { 1, 3, 7, 100, 5000 })
            foreach (int cut in new[] { 0, 1, 2, 3 })
                foreach (int missing in new[] { 0, 1, 5 })
                {
                    byte[] text = encoding.GetBytes(new string('a', pad) + "€😀");
                    int length = text.Length - cut;
                    using var wire = new MemoryStream();
                    using (var writer = new BinaryWriter(wire, encoding, true)) writer.Write7BitEncodedInt(length + missing * 1000);
                    wire.Write(text);
                    wire.Write(encoding.GetBytes("bcd"));
                    string Read(Func<string> text, Func<char> next)
                    {
                        try { return text() + "|" + (int)next() + "|" + (int)next(); }
                        catch (Exception e) { return e.GetType().Name + (e is DecoderFallbackException ? e.Message : ""); }
                    }
                    var a = new BinaryReader(new Pieces(wire.ToArray(), piece), encoding);
                    var b = new ZeroTest.BinaryReader(new Pieces(wire.ToArray(), piece), encoding);
                    string expected = Read(a.ReadString, a.ReadChar), actual = Read(b.ReadString, b.ReadChar);
                    Check(expected == actual, $"{encoding.WebName} text of {length} in pieces of {piece}: [{expected}] vs [{actual}]");
                }
// A float from a large integer is rounded once: near the middle of two
// floats, and at the largest one.
for (int i = 0; i < 20 * iterations; i++)
{
    int shift = random.Next(0, 105);
    BigInteger a = ((BigInteger)random.Next(1 << 23, 1 << 24) * 2 + random.Next(2)) << shift;
    a += random.Next(4) switch { 0 => 0, 1 => 1, 2 => -1, _ => BigInteger.One << random.Next(shift + 1) };
    if (random.Next(2) == 0) a = -a;
    var b = ZeroInt.Parse(a.ToString());
    Check((float)a == (float)b && float.CreateChecked(a) == ConvertNumber.Single(b) && (double)a == (double)b, $"float of {a}: {(float)a:R} vs {(float)b:R}");
}
// A strict encoding says where in the block the bad character starts.
string Failure(Func<string> run)
{
    try { return run(); }
    catch (DecoderFallbackException e) { return $"{e.Index} {Convert.ToHexString(e.BytesUnknown!)} {e.Message}"; }
    catch (EncoderFallbackException e) { return $"{e.Index} {(int)e.CharUnknown:x}"; }
    catch (LoneSurrogate e) { return e.ToString(); }
}
for (int i = 0; i < 40 * iterations; i++)
{
    var encoding = strict[random.Next(strict.Length)];
    // Mostly text, with a few bad bytes or lone surrogates.
    var letters = new char[random.Next(1, 9)];
    for (int j = 0; j < letters.Length; j++)
        letters[j] = "aé€\ud83d\ude00"[random.Next(5)];
    byte[] bytes = Encoding.GetEncoding(encoding.CodePage).GetBytes(letters);
    if (random.Next(2) == 0) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
    bytes = bytes[..random.Next(bytes.Length + 1)];
    int cut = random.Next(bytes.Length + 1), later = random.Next(cut, bytes.Length + 1), half = random.Next(letters.Length + 1);
    // .NET's UTF-16 decoder counts odd bytes in ways of its own.
    bool odd = encoding is UnicodeEncoding && ((cut | later | bytes.Length) & 1) != 0;
    var a = encoding.GetDecoder();
    var b = new ZeroTest.Decoder(encoding);
    var room = new char[40];
    string expected = Failure(() => $"{a.GetChars(bytes.AsSpan(0, cut), room, false)} {a.GetChars(bytes.AsSpan(cut..later), room, false)} {a.GetChars(bytes.AsSpan(later), room, true)}");
    string actual = Failure(() => $"{b.GetChars(bytes.AsSpan(0, cut), room, false)} {b.GetChars(bytes.AsSpan(cut..later), room, false)} {b.GetChars(bytes.AsSpan(later), room, true)}");
    Check(odd || expected == actual, $"{encoding.WebName} {Convert.ToHexString(bytes)} cut at {cut}, {later}: [{expected}] vs [{actual}]");
    var c = encoding.GetEncoder();
    var d = new ZeroTest.Encoder(encoding);
    var space = new byte[80];
    expected = Failure(() => $"{c.GetBytes(letters.AsSpan(0, half), space, false)} {c.GetBytes(letters.AsSpan(half), space, true)}");
    actual = Failure(() => $"{d.GetBytes(letters.AsSpan(0, half), space, false)} {d.GetBytes(letters.AsSpan(half), space, true)}");
    Check(expected == actual, $"{encoding.WebName} encoder {string.Join(" ", letters.Select(x => ((int)x).ToString("x")))} cut at {half}: [{expected}] vs [{actual}]");
}
// White space in a host.
foreach (char c in " \t\v\0\u0085\u00a0\u1680\u2003\u200b\u2028\u202f\u3000\ufeff")
    foreach (string text in new[] { "https://h" + c, "https://h" + c + "/a", "https://" + c + "h", "https://a" + c + "b/", "mailto:a@b" + c,
        "file://h" + c + "/a", "custom://h" + c + "/" })
    {
        bool valid = Uri.TryCreate(text, UriKind.Absolute, out var a);
        Check(valid == ZeroTest.Uri.TryCreate(text, ZeroTest.UriKind.Absolute, out var b) && a?.AbsoluteUri == b?.AbsoluteUri &&
            a?.Host == b?.Host && (int?)a?.HostNameType == (int?)b?.HostNameType, $"white space {(int)c:x} in host {text}: {a} vs {b}");
        if (text.StartsWith("https"))
        {
            string build = text.Substring(8);
            Check(Parts(() => new UriBuilder(build).Uri.AbsoluteUri) == Parts(() => new ZeroTest.UriBuilder(build).Uri.AbsoluteUri),
                $"white space {(int)c:x} in builder {build}");
        }
    }
// White space around an address.
foreach (char c in " \t\r\n\v\f\0\u0085\u00a0\u2003\u3000\u2028")
    foreach (string text in new[] { c + "https://h/a", "https://h/a" + c, c + "x" + c, "" + c, "https://h/a?" + c, "https://h/#" + c })
    {
        foreach (UriKind kind in new[] { UriKind.Absolute, UriKind.RelativeOrAbsolute })
        {
            bool valid = Uri.TryCreate(text, kind, out var a);
            Check(valid == ZeroTest.Uri.TryCreate(text, (ZeroTest.UriKind)kind, out var b) &&
                // .NET shows these unescaped (or, in a relative address, escaped).
                (char.IsControl(c) || a?.ToString() == b?.ToString()) &&
                (a is not { IsAbsoluteUri: true } || a.AbsoluteUri == b!.AbsoluteUri), $"white space {(int)c} in {text}: {a} vs {b}");
        }
        string expected = new Uri(new Uri("http://h/b/c"), text).AbsoluteUri;
        string actual = new ZeroTest.Uri(new ZeroTest.Uri("http://h/b/c"), text).AbsoluteUri;
        Check(expected == actual, $"white space {(int)c} in relative {text}: {expected} vs {actual}");
    }
// ArraySegment, with arguments good and bad.
string Do<T>(Func<T> run) { try { var r = run(); return r is int[] n ? string.Join(",", n) : r is System.Collections.IEnumerable e and not string ? string.Join(",", e.Cast<object>()) : r + ""; } catch (Exception e) { return e.GetType().Name; } }
for (int from = 0; from < 2; from++)
    for (int length = -1; length < 4; length++)
    {
        int[] data = { 1, 2, 3, 4, 5 };
        var a = length < 0 ? default : new ArraySegment<int>(data, from, length);
        var b = length < 0 ? default : new ZeroTest.ArraySegment<int>(data, from, length);
        void Both(string what, Func<object?> x, Func<object?> y) { string e = Do(x), r = Do(y); Check(e == r, $"segment {from},{length} {what}: [{e}] vs [{r}]"); }
        for (int at = -1; at < 5; at++)
        {
            int k = at;
            Both($"[{k}]", () => a[k], () => b[k]);
            Both($"[{k}]=", () => { var c = a; c[k] = data[Math.Clamp(from + k, 0, 4)]; return 0; }, () => { var c = b; c[k] = data[Math.Clamp(from + k, 0, 4)]; return 0; });
            Both($"IList[{k}]", () => ((IList<int>)a)[k], () => ((IList<int>)b)[k]);
            Both($"IList[{k}]=", () => { ((IList<int>)a)[k] = data[Math.Clamp(from + k, 0, 4)]; return 0; }, () => { ((IList<int>)b)[k] = data[Math.Clamp(from + k, 0, 4)]; return 0; });
            Both($"IReadOnlyList[{k}]", () => ((IReadOnlyList<int>)a)[k], () => ((IReadOnlyList<int>)b)[k]);
            Both($"Slice({k})", () => a.Slice(k), () => b.Slice(k));
            for (int n = -1; n < 5; n++) { int m = n; Both($"Slice({k},{m})", () => a.Slice(k, m).Count, () => b.Slice(k, m).Count); }
            foreach (int size in new[] { 0, 2, 4 })
            {
                Both($"CopyTo(int[{size}],{k})", () => { var t = new int[size]; a.CopyTo(t, k); return t; }, () => { var t = new int[size]; b.CopyTo(t, k); return t; });
                Both($"ICollection.CopyTo(int[{size}],{k})", () => { var t = new int[size]; ((ICollection<int>)a).CopyTo(t, k); return t; }, () => { var t = new int[size]; ((ICollection<int>)b).CopyTo(t, k); return t; });
            }
            Both($"CopyTo(null,{k})", () => { a.CopyTo(null!, k); return 0; }, () => { b.CopyTo(null!, k); return 0; });
            Both($"IndexOf({k})", () => ((IList<int>)a).IndexOf(k), () => ((IList<int>)b).IndexOf(k));
            Both($"Contains({k})", () => ((ICollection<int>)a).Contains(k), () => ((ICollection<int>)b).Contains(k));
        }
        foreach (int size in new[] { -1, 0, 2, 4 })
        {
            Both($"CopyTo(segment {size})", () => { var t = new int[5]; a.CopyTo(size < 0 ? default : new ArraySegment<int>(t, 1, size)); return t; },
                () => { var t = new int[5]; b.CopyTo(size < 0 ? default : new ZeroTest.ArraySegment<int>(t, 1, size)); return t; });
            Both($"overlap {size}", () => { var t = new[] { 1, 2, 3, 4, 5, 6 }; new ArraySegment<int>(t, 0, 3).CopyTo(new ArraySegment<int>(t, 1, Math.Max(size, 0))); return t; },
                () => { var t = new[] { 1, 2, 3, 4, 5, 6 }; new ZeroTest.ArraySegment<int>(t, 0, 3).CopyTo(new ZeroTest.ArraySegment<int>(t, 1, Math.Max(size, 0))); return t; });
        }
        Both("ToArray", () => a.ToArray(), () => b.ToArray());
        Both("foreach", () => { var l = new List<int>(); foreach (int v in a) l.Add(v); return l.ToArray(); }, () => { var l = new List<int>(); foreach (int v in b) l.Add(v); return l.ToArray(); });
        Both("GetEnumerator interface", () => ((IEnumerable<int>)a).GetEnumerator().MoveNext(), () => ((IEnumerable<int>)b).GetEnumerator().MoveNext());
        Both("Current early", () => a.GetEnumerator().Current, () => b.GetEnumerator().Current);
        Both("IsReadOnly", () => ((ICollection<int>)a).IsReadOnly, () => ((ICollection<int>)b).IsReadOnly);
        Both("Add", () => { ((ICollection<int>)a).Add(1); return 0; }, () => { ((ICollection<int>)b).Add(1); return 0; });
        Both("GetHashCode", () => a.GetHashCode() == a.GetHashCode() && (length >= 0 || a.GetHashCode() == 0), () => b.GetHashCode() == b.GetHashCode() && (length >= 0 || b.GetHashCode() == 0));
    }
{
    object[] words = new string[] { "a", "b" };
    Check(Do(() => { var t = new object[2]; new ArraySegment<object>(words).CopyTo(t); return t[1]; }) == Do(() => { var t = new object[2]; new ZeroTest.ArraySegment<object>(words).CopyTo(t); return t[1]; }), "covariant CopyTo");
    Check(Do(() => new ArraySegment<object>(words).ToArray().Length) == Do(() => new ZeroTest.ArraySegment<object>(words).ToArray().Length), "covariant ToArray");
}
// One odd character in a query or fragment. .NET shows a raw '\\' as it was
// typed, and drops an escaped space at the end of a text it normalizes.
foreach (string piece in new[] { "a", "=", "+", "%20", "%41", "%c3%a9", "%C3", "é", "€", "\ue000", "%EE%80%80", "\"", "<", "'", "|", "^", "`", "{",
    "\\", "%5C", "/", "?", "#", "%", "%2", "%2F", "%3f", "%23", "%25", "[", "]", "~", "😀", "%00", "%7F", "\u202e", "%E2%80%AE" })
    foreach (string form in new[] { "https://h/p?@", "https://h/p?@z", "https://h/p?z@", "https://h/p#@", "https://h/p#z@z", "https://h/p?é@", "https://h/p?%41@" })
    {
        if (piece == "%20" && form is ("https://h/p?é@" or "https://h/p?%41@")) continue;
        string address = form.Replace("@", piece);
        var a = new Uri(address);
        var b = new ZeroTest.Uri(address);
        Check(a.AbsoluteUri == b.AbsoluteUri && (piece == "\\" || a.ToString() == b.ToString()), $"text of {address}: {a} vs {b}");
        foreach (int part in new[] { (int)UriComponents.Query, (int)UriComponents.Fragment })
            foreach (int format in new[] { 1, 2, 3 })
            {
                string x = a.GetComponents((UriComponents)part, (UriFormat)format), y = b.GetComponents((ZeroTest.UriComponents)part, (ZeroTest.UriFormat)format);
                Check(x == y || (piece == "\\" && format == 3), $"component {part} format {format} of {address}: {x} vs {y}");
            }
    }
Console.WriteLine($"{checks} checks passed");

// zerocore's encodings take the place of a piece in its block.
static class PlacedText
{
    static T At<T>(int at, Func<T> run)
    {
        try { return run(); }
        catch (DecoderFallbackException e)
        {
            throw new DecoderFallbackException(e.Message.Replace($"index {e.Index} ", $"index {e.Index + at} "), e.BytesUnknown, e.Index + at);
        }
        catch (EncoderFallbackException e) { throw new LoneSurrogate(e.CharUnknown, e.Index + at); }
    }
    public static int GetCharCount(this Encoding encoding, ReadOnlySpan<byte> bytes, int at)
    {
        byte[] copy = bytes.ToArray();
        return At(at, () => encoding.GetCharCount(copy));
    }
    public static int GetByteCount(this Encoding encoding, ReadOnlySpan<char> chars, int at)
    {
        char[] copy = chars.ToArray();
        return At(at, () => encoding.GetByteCount(copy));
    }
    public static bool TryGetChars(this Encoding encoding, ReadOnlySpan<byte> bytes, Span<char> chars, int at, out int written)
    {
        written = 0;
        if (GetCharCount(encoding, bytes, at) > chars.Length) return false;
        written = encoding.GetChars(bytes, chars);
        return true;
    }
    public static bool TryGetBytes(this Encoding encoding, ReadOnlySpan<char> chars, Span<byte> bytes, int at, out int written)
    {
        written = 0;
        if (GetByteCount(encoding, chars, at) > bytes.Length) return false;
        written = encoding.GetBytes(chars, bytes);
        return true;
    }
}
// EncoderFallbackException's own constructor isn't public.
sealed class LoneSurrogate(char character, int index) : Exception
{
    public override string ToString() => $"{index} {(int)character:x}";
}

// Gives at most `piece` bytes at a time, and can't seek.
sealed class Pieces(byte[] data, int piece) : MemoryStream(data)
{
    public override bool CanSeek => false;
    public override int Read(Span<byte> buffer) => base.Read(buffer.Slice(0, Math.Min(piece, buffer.Length)));
    public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(piece, count));
}

// Each scanner asks for the NumberFormatInfo from its own assembly.
sealed class NumericSymbols : IFormatProvider
{
    readonly NumberFormatInfo reference = new()
    {
        PositiveInfinitySymbol = "∞", NegativeInfinitySymbol = "−∞",
        NegativeSign = "−", CurrencySymbol = "€", CurrencyDecimalSeparator = ","
    };
    readonly ZeroTest.NumberFormatInfo portable = new()
    {
        PositiveInfinitySymbol = "∞", NegativeInfinitySymbol = "−∞",
        NegativeSign = "−", CurrencySymbol = "€", CurrencyDecimalSeparator = ","
    };

    public object? GetFormat(Type? type) =>
        type == typeof(NumberFormatInfo) ? reference :
        type == typeof(ZeroTest.NumberFormatInfo) ? portable : null;
}

// Use managed exception handling in place of the native recovery frame.
delegate void CatchAction<T>(ref T state);
static class Catch
{
    public static Exception? Run<T>(ref T state, CatchAction<T> body)
    {
        try { body(ref state); return null; }
        catch (Exception error) { return error; }
    }
}

sealed class ShortReads(byte[] bytes, int limit) : MemoryStream(bytes)
{
    public override int Read(Span<byte> destination) =>
        base.Read(destination[..Math.Min(limit, destination.Length)]);
}

sealed class FailingRead() : MemoryStream("λ"u8.ToArray())
{
    public override int ReadByte() =>
        Position == 1 ? throw new ArgumentException() : base.ReadByte();
}
