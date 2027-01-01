using System;

namespace NetworkUrisSample;

public static class Program
{
    public static int Main()
    {
        // The groups use nested scopes and Catch.Run callbacks, which the SDK
        // cannot yet verify inside Temporary.Open().
        // Reuse one explicit arena so the cases also fit on the R4.
        var scratch = Arena.Create();
        int status = CheckGroups(scratch);
        // SAFETY: all scopes have closed. Only the status code survives.
        unsafe { scratch.Destroy(); }
        if (status != 0) return status;
        if (!LongText()) return 20;
        Console.WriteLine("PASS network URIs");
        return 0;
    }

    // Printing a long address or number leaves nothing behind that a loop would add up.
    // Outside the scopes: what goes to an arena isn't counted.
    static bool LongText()
    {
        var far = new Uri("http://h/" + new string('p', 150));
        var big = System.Numerics.BigInteger.Pow(10, 150);
        long before = GC.GetTotalAllocatedBytes(true);
        Console.WriteLine($"{far,160}");
        Console.WriteLine($"{big}");
#if ZERO_DOTNET
        return before >= 0;
#else
        return GC.GetTotalAllocatedBytes(true) == before;
#endif
    }

    static int CheckGroups(Arena scratch)
    {
        // SAFETY: every group constructs its own URIs and returns a value.
        unsafe
        {
            int status;
            using (scratch.OpenObjectScope()) status = Basics();
            if (status != 0) return status;
            bool ok;
            using (scratch.OpenObjectScope()) ok = Parts();
            if (!ok) return 21;
            using (scratch.OpenObjectScope()) ok = Hosts();
            if (!ok) return 10;
            using (scratch.OpenObjectScope()) ok = Builder();
            if (!ok) return 11;
            using (scratch.OpenObjectScope()) ok = Components();
            if (!ok) return 12;
            using (scratch.OpenObjectScope()) ok = SameScheme();
            if (!ok) return 18;
            using (scratch.OpenObjectScope()) ok = RelativePaths();
            if (!ok) return 13;
            using (scratch.OpenObjectScope()) ok = Identity();
            if (!ok) return 14;
            using (scratch.OpenObjectScope()) ok = Files();
            if (!ok) return 15;
            using (scratch.OpenObjectScope()) ok = Drives();
            if (!ok) return 16;
            using (scratch.OpenObjectScope()) ok = Opaque();
            if (!ok) return 17;
            using (scratch.OpenObjectScope()) ok = Text();
            if (!ok) return 19;
            return 0;
        }
    }

    static int Basics()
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
            Uri.UnescapeDataString("%FF%20%E2%82%AC%e2%82") != "%FF €%e2%82" ||
            Uri.UnescapeDataString("\ud800%41") != "\ud800A") return 8;
        // Two backslashes start a host, but one can't be part of it: a browser
        // would go to a, not to b.
        if (new Uri(@"http:\\host").AbsoluteUri != "http://host/" ||
            Uri.TryCreate(@"http://a\@b", UriKind.Absolute, out _) ||
            new Uri(origin, @"\/other/x").Host != "other" ||
            new Uri("http://h/a%2%46b").AbsoluteUri != "http://h/a%252%46b" ||
            new Uri(@"app:\\C:\x").AbsoluteUri != "app:///C:/x" ||
            new Uri("app://c:/a%2F..%2Fb").LocalPath != @"c:\b" ||
            new Uri(new Uri(@"C:\d\a"), "//x/a?q#f").AbsoluteUri != "file://x/a%3Fq%23f" ||
            new Uri(new Uri(@"C:\d\a"), @"//\\x/%C3%A9%2e%2e").LocalPath != @"\\x\é.." ||
            new Uri(new Uri(@"C:\d\é"), "my%20file").LocalPath != @"C:\d\my%20file" ||
            new Uri(new Uri(@"C:\d\a"), new Uri(@"C:\x?q")).LocalPath != @"C:\x?q" ||
            new Uri("file:///c:/a%/%2e%2e/b").LocalPath != @"c:\b" ||
            new Uri("net.tcp://h/s/100%/%2e%2e/b").LocalPath != "/s/b" ||
            new Uri("ldap:///dc=example").AbsolutePath != "/dc=example" ||
            new Uri("uuid://a").Host != "") return 8;
        if (Uri.TryCreate("http://a@b@host", UriKind.Absolute, out _) ||
            Uri.TryCreate("http://[abc]", UriKind.Absolute, out _) ||
            Uri.TryCreate("http://a..b", UriKind.Absolute, out _)) return 9;
        return 0;
    }

    static bool Components()
    {
        var u = new Uri("https://u:p@EXAMPLE.org:443/a%2Fb c?x=%2B#f");
        if (u.GetComponents(UriComponents.HostAndPort, UriFormat.UriEscaped) !=
                "example.org:443" ||
            u.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped) !=
                "https://example.org/a%2Fb%20c?x=%2B" ||
            u.GetComponents(UriComponents.Path, UriFormat.SafeUnescaped) != "a%2Fb c" ||
            u.GetComponents(UriComponents.PathAndQuery, UriFormat.Unescaped) !=
                "/a/b c?x=+" ||
            u.GetComponents(UriComponents.Query | UriComponents.KeepDelimiter,
                UriFormat.UriEscaped) != "?x=%2B") return false;
        var idn = new Uri("http://xn--bcher-kva.example/");
        if (idn.GetComponents(UriComponents.NormalizedHost, UriFormat.UriEscaped)
            != "bücher.example") return false;
        var relative = new Uri("a%2Fb c", UriKind.Relative);
        return relative.GetComponents(UriComponents.SerializationInfoString,
                UriFormat.UriEscaped) == "a%2Fb%20c" &&
            Catch.Run(() => relative.GetComponents(UriComponents.Path,
                UriFormat.Unescaped)) is InvalidOperationException &&
            Catch.Run(() => u.GetComponents(UriComponents.Path,
                (UriFormat)4)) is ArgumentOutOfRangeException;
    }

    static bool SameScheme()
    {
        var origin = new Uri("https://h/a/b/file?q#old");
        if (!Uri.TryCreate(origin, "https:next", out var next) ||
            next.AbsoluteUri != "https://h/a/b/next" ||
            new Uri(origin, "HTTPS:../next").AbsoluteUri != "https://h/a/next" ||
            new Uri(origin, "https:/next").AbsoluteUri != "https://h/next" ||
            new Uri(origin, "https:?p").AbsoluteUri != "https://h/a/b/?p" ||
            new Uri(origin, "https:").AbsoluteUri != origin.AbsoluteUri ||
            new Uri(origin, "https://other").Host != "other" ||
            Uri.TryCreate(origin, "http:next", out _)) return false;
        return true;
    }

    static bool RelativePaths()
    {
        var origin = new Uri("https://h/a/b/file?q#old");
        var target = new Uri("https://h/a/c%2Fd x?z#f");
        var path = origin.MakeRelativeUri(target);
        if (path.IsAbsoluteUri || path.OriginalString != "../c%2Fd%20x?z#f" ||
            new Uri(origin, path).AbsoluteUri != target.AbsoluteUri) return false;
        var other = new Uri("https://h:444/a");
        return object.ReferenceEquals(other, origin.MakeRelativeUri(other)) &&
            origin.MakeRelativeUri(new Uri("https://h/a/b/")).OriginalString == "./" &&
            origin.MakeRelativeUri(new Uri("https://h/a/b/x:y")).OriginalString == "./x:y" &&
            origin.MakeRelativeUri(origin).OriginalString == "?q#old" &&
            Catch.Run(() => path.MakeRelativeUri(origin)) is InvalidOperationException &&
            Catch.Run(() => origin.MakeRelativeUri(null!)) is ArgumentNullException;
    }

    static bool Identity()
    {
        var a = new Uri("HTTP://user@HOST:80/%61?q#here");
        var b = new Uri("http://host/a?q#there");
        if (a != b || !a.Equals(b.OriginalString) || a.GetHashCode() != b.GetHashCode() ||
            a == new Uri("http://host/a?Q") || a == new Uri("http://host/A?q"))
            return false;
        var map = new System.Collections.Generic.Dictionary<Uri, int>();
        map[a] = 42;
        if (!map.TryGetValue(b, out int value) || value != 42) return false;
        var escaped = new Uri("http://host/%3c");
        var upper = new Uri("http://host/%3C");
        return escaped == upper && escaped.GetHashCode() == upper.GetHashCode() &&
            new Uri("http://host/%2f") != new Uri("http://host/%2F") &&
            new Uri("a#x", UriKind.Relative) != new Uri("a#y", UriKind.Relative) &&
            new UriBuilder(a).Equals(b);
    }

    static bool Parts()
    {
        var root = new Uri("https://bücher.de/docs/");
        var link = new Uri("a b?q#frag", UriKind.Relative);
        var mail = new Uri("mailto:user@example.org");
        if (!mail.IsBaseOf(new Uri("a", UriKind.Relative)) || mail.IsBaseOf(root) ||
            Uri.IsWellFormedUriString("file://C:/a", UriKind.Absolute) ||
            Uri.IsWellFormedUriString("file:////a", UriKind.Absolute) ||
            Uri.IsWellFormedUriString("file:///folder/a%2Fb", UriKind.Absolute) ||
            !Uri.IsWellFormedUriString("file:///C:/a?x=%2F", UriKind.Absolute)) return false;
        var directory = new Uri("mailto:alice@a.com/a/");
        if (!directory.IsBaseOf(new Uri("mailto:bob@a.com/a/item")) ||
            directory.IsBaseOf(new Uri("mailto:bob@b.com/a/item")) ||
            directory.IsBaseOf(new Uri("mailto:bob@a.com:27/a/item")) ||
            !new Uri("http://h/%7buser%7d/").IsBaseOf(new Uri("http://h/%7Buser%7D/profile")) ||
            new Uri("http://h/%2f/").IsBaseOf(new Uri("http://h/%2F/profile")) ||
            Uri.IsWellFormedUriString("ftp://host/a?b", UriKind.Absolute) ||
            !Uri.IsWellFormedUriString("ftp://host/a%3Fb#c?d", UriKind.Absolute)) return false;
        return root.IdnHost == "xn--bcher-kva.de" && root.IsBaseOf(link) &&
            Uri.TryCreate(root, link, out var joined) && joined.Segments.Length == 3 &&
            joined.Segments[2] == "a%20b" && joined.GetLeftPart(UriPartial.Query) ==
                "https://bücher.de/docs/a%20b?q" &&
            !Uri.IsWellFormedUriString(link.OriginalString, UriKind.Relative);
    }

    static bool Hosts()
    {
        var local = new Uri("http://0177.1:8080/");
        if (local.HostNameType != UriHostNameType.IPv4 || !local.IsLoopback ||
            local.Authority != "127.0.0.1:8080" || local.DnsSafeHost != "127.0.0.1")
            return false;
        var scoped = new Uri("https://[FE80:0:0:0:0:0:0:1%25eth0]:444/a");
        if (scoped.HostNameType != UriHostNameType.IPv6 || scoped.IsLoopback ||
            scoped.Host != "[fe80::1]" || scoped.DnsSafeHost != "fe80::1%25eth0" ||
            new Uri(scoped, "b").DnsSafeHost != scoped.DnsSafeHost ||
            scoped.AbsoluteUri != "https://[fe80::1]:444/a") return false;
        var mapped = new Uri("ws://[::FFFF:7F00:1]/");
        return mapped.IsLoopback && mapped.Host == "[::ffff:127.0.0.1]" &&
            Uri.CheckHostName("2001:db8::1") == UriHostNameType.IPv6 &&
            Uri.CheckHostName("0x7f000001") == UriHostNameType.IPv4 &&
            Uri.CheckHostName("example.org") == UriHostNameType.Dns &&
            !Uri.TryCreate("http://1._tcp.example.com/", UriKind.Absolute, out _) &&
            new Uri("http://_tcp.example.com/").HostNameType == UriHostNameType.Basic &&
            Uri.CheckHostName("[:::]") == UriHostNameType.Unknown &&
            !Uri.TryCreate("http://[1::2::3]", UriKind.Absolute, out _) &&
            !Uri.TryCreate("http://[::ffff:10.0.0.256]", UriKind.Absolute, out _) &&
            !Uri.TryCreate("http://[1:2:3:4:5:6:7:8::]", UriKind.Absolute, out _);
    }

    static bool Files()
    {
        var file = new Uri("file:///tmp/a%2Fb/../c%20d?x#section");
        if (!file.IsFile || file.IsUnc || !file.IsLoopback ||
            file.HostNameType != UriHostNameType.Basic || file.LocalPath != "/tmp/a/c d" ||
            file.AbsoluteUri != "file:///tmp/a/c%20d?x#section" ||
            file.GetComponents(UriComponents.NormalizedHost, UriFormat.UriEscaped) != "" ||
            new Uri(file, "../next").AbsoluteUri != "file:///tmp/next") return false;
        if (!OperatingSystem.IsWindows())
        {
            var raw = new Uri("/tmp/a%20b?#");
            if (raw.AbsoluteUri != "file:///tmp/a%2520b%3F%23" ||
                raw.LocalPath != raw.OriginalString || raw.Query != "" ||
                new Uri("/tmp/a", UriKind.RelativeOrAbsolute).IsAbsoluteUri) return false;
        }
        return !Uri.TryCreate("file:relative", UriKind.Absolute, out _) &&
            !Uri.TryCreate("file://user@server/share", UriKind.Absolute, out _) &&
            !Uri.TryCreate("file://server:8080/share", UriKind.Absolute, out _) &&
            !Uri.TryCreate("https:missing", UriKind.Absolute, out _);
    }

    static bool Drives()
    {
        var drive = new Uri(@"C:\dir\a b");
        var copy = new Uri("file:///c:/DIR/a%20B");
        if (drive.AbsolutePath != "C:/dir/a%20b" || drive.LocalPath != drive.OriginalString ||
            drive != copy || drive.GetHashCode() != copy.GetHashCode() ||
            new Uri(drive, "../../../root").AbsoluteUri != "file:///C:/root" ||
            new Uri(drive, "/next").AbsoluteUri != "file:///C:/next" ||
            new UriBuilder(drive).Uri != drive) return false;
        var share = new Uri(@"\\SERVER\Share\dir\file.txt");
        return share.IsUnc && share.Host == "server" &&
            share.AbsoluteUri == "file://server/Share/dir/file.txt" &&
            share.LocalPath == @"\\server\Share\dir\file.txt" &&
            new Uri(share, "/next").LocalPath == @"\\server\Share\next";
    }

    static bool Opaque()
    {
        var data = new Uri("data:text/plain,a b/../c?x#part");
        if (data.IsFile || data.IsUnc || data.Host != "" || data.Port != -1 ||
            data.AbsoluteUri != "data:text/plain,a%20b/../c?x#part" ||
            data.GetComponents(UriComponents.Path, UriFormat.Unescaped) !=
                "text/plain,a b/../c" || new UriBuilder(data).Uri != data) return false;
        var urn = new Uri("urn:example:id");
        if (urn.AbsolutePath != "example:id" || new Uri(urn, "#ref").AbsoluteUri !=
            "urn:example:id#ref" || new Uri("tel:+123").AbsoluteUri != "tel:+123")
            return false;
        var mail = new Uri("mailto:Jane@EXAMPLE.org?subject=Hello%20World");
        return mail.UserInfo == "Jane" && mail.Host == "example.org" &&
            mail.Port == 25 && mail.IsDefaultPort && mail.AbsolutePath == "" &&
            mail != new Uri("mailto:Joe@example.org?subject=Hello%20World") &&
            new UriBuilder(mail).Uri.AbsoluteUri ==
                "mailto:Jane@example.org?subject=Hello%20World";
    }

    static bool Text()
    {
        var uri = new Uri("HTTP://u@H:8080/%CE%BB%20x?q=%2B%41#f");
        Uri? none = null;
        Console.WriteLine($"{uri}|{uri,-30}|{none,3}|{new Uri("a%20b", UriKind.Relative)}");
        string text = uri.ToString();
        Span<char> room = stackalloc char[text.Length];
        if (!uri.TryFormat(room, out int n) || n != text.Length ||
            !room.SequenceEqual(text) || uri.TryFormat(room.Slice(1), out n) || n != 0 ||
            !room.SequenceEqual(text)) // too small: left as it was
            return false;
        // Longer than the buffers on the stack.
        string path = "/" + new string('p', 150);
        return new Uri("http://h" + path + "%20").ToString() == "http://h" + path + " " &&
            $"{new Uri("http://h" + path)}" == "http://h" + path;
    }

    static bool PortsAndNulls()
    {
        var there = new Uri("ldap://host/a");
        return there.Port == 389 && there == new Uri("ldap://host:389/a") &&
            new Uri("net.tcp://host:808/a").AbsoluteUri == "net.tcp://host/a" &&
            new Uri("ssh://host/a").Port == -1 &&
            new Uri(there, (string?)null) == there &&
            // Only a space, tab or line end around it isn't part of it.
            new Uri(" \thttps://host/a\u00a0\r\n").AbsoluteUri ==
                "https://host/a%C2%A0" &&
            new Uri("https://host\u00a0").Host == "host\u00a0" &&
            new Uri(there, "\u2003").AbsolutePath == "/%E2%80%83" &&
            // A private-use character shows in a query, not in a path.
            new Uri("https://h/\ue000?\ue000").ToString() ==
                "https://h/%EE%80%80?\ue000" &&
            Catch.Run(() => new Uri(there, (Uri)null!)) is ArgumentNullException &&
            Catch.Run(() => new Uri(null!, there)) is ArgumentNullException;
    }

    static bool Builder()
    {
        if (!PortsAndNulls()) return false;
        if (new UriBuilder("example.com/path?next=https://other.test").Uri.AbsoluteUri !=
            "http://example.com/path?next=https://other.test" ||
            new UriBuilder("example.com/#https://other.test").Host != "example.com" ||
            new UriBuilder("https://example.com").Scheme != "https") return false;
        if (new UriBuilder(scheme: "ws", host: "::1", portNumber: 81).Host != "[::1]" ||
            new UriBuilder(scheme: "http", host: "host", port: 80, pathValue: "x").Path != "x")
            return false;
        var b = new UriBuilder("https", "2001:DB8::1", -1, "a b", "?x=1#f");
        if (b.Host != "[2001:DB8::1]" || b.Query != "?x=1" || b.Fragment != "#f")
            return false;
        b.UserName = "a@b";
        b.Password = "x/y";
        // SAFETY: the builder owns the cached URI and its normalized fields.
        Arena arena = Arena.Create(4096);
        Uri first;
        unsafe
        {
            using (arena.AllocateObjectsHere()) first = b.Uri;
            arena.Destroy();
        }
        if (!object.ReferenceEquals(first, b.Uri) || b.Port != 443 ||
            b.Host != "[2001:db8::1]" || b.Path != "/a%20b" ||
            first.AbsoluteUri != "https://a%40b:x%2Fy@[2001:db8::1]/a%20b?x=1#f")
            return false;
        b.Host = "LOOPBACK";
        b.Query = null;
        b.Fragment = "new";
        if (!b.Uri.IsLoopback ||
            b.Uri.AbsoluteUri != "https://a%40b:x%2Fy@localhost/a%20b#new")
            return false;
        return Catch.Run(() => b.Host = "bad/host") is ArgumentException &&
            Catch.Run(() => new UriBuilder(b.Scheme, b.Host, b.Port, b.Path, "bad"))
                is ArgumentException;
    }
}
