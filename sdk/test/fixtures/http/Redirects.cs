#if !PAGE
using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

static partial class Program
{
    static string Move(int code, string location) => "HTTP/1.1 " + code +
        " Redirect\r\nLocation: " + location + "\r\nContent-Length: 0\r\n\r\n";

    static void ReadRequest(NetworkStream wire, string target, bool body)
    {
        string head = ReadHead(wire, target);
        Check(head.Contains("Content-Type:") == body &&
            head.Contains("Content-Length: 3\r\n") == body, "redirect content headers");
        if (!body) return;
        byte[] bytes = new byte[3];
        wire.ReadExactly(bytes);
        Check(bytes.AsSpan().SequenceEqual("abc"u8), "redirect replay");
    }

    static async Task RedirectMethods(TcpListener listener, string url)
    {
        using var client = new HttpClient();
        var methods = new[] { HttpMethod.Get, HttpMethod.Head, HttpMethod.Post, HttpMethod.Put };
        var codes = new[] { 300, 301, 302, 303, 307, 308 };
        var server = Task.Run(() =>
        {
            using var peer = listener.AcceptTcpClient();
            var wire = peer.GetStream();
            foreach (int code in codes)
            foreach (var method in methods)
            {
                bool body = method == HttpMethod.Post || method == HttpMethod.Put;
                ReadRequest(wire, method.Method + " /dir/start", body);
                wire.Write(Encoding.ASCII.GetBytes(Move(code, ".././next/a/../b?q=/../#fragment")));
                bool change = method == HttpMethod.Post ? code <= 303 : method == HttpMethod.Put && code == 303;
                ReadRequest(wire, (change ? "GET" : method.Method) + " /next/b?q=/../", body && !change);
                wire.Write(Encoding.ASCII.GetBytes(method == HttpMethod.Head ?
                    "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n" : Ok));
            }
        });
        foreach (int code in codes)
        foreach (var method in methods)
        {
            using var request = new HttpRequestMessage(method, url + "/dir/start");
            if (method == HttpMethod.Post || method == HttpMethod.Put)
                request.Content = new StringContent("abc");
            using var response = await client.SendAsync(request);
            Check(response.IsSuccessStatusCode && request.Method == method &&
                response.Content.ReadAsString() == (method == HttpMethod.Head ? "" : "ok"),
                "redirect " + code + " " + method.Method);
        }
        await server;
    }

    static async Task RedirectPath(HttpClient client, NetworkStream wire, string url,
        string location, string expected)
    {
        var pending = client.GetAsync(url + "/a/b/start");
        Respond(wire, "GET /a/b/start", Move(302, location));
        Respond(wire, "GET " + expected, Ok);
        using var response = await pending;
        Check(response.IsSuccessStatusCode, "redirect path " + location);
    }

    static async Task Redirects(TcpListener listener, string url)
    {
        await RedirectMethods(listener, url);
        var settings = new SocketsHttpHandler();
        Check(settings.AllowAutoRedirect && settings.MaxAutomaticRedirections == 50, "redirect defaults");
        Check(Catch.Run(() => settings.MaxAutomaticRedirections = 0) is ArgumentOutOfRangeException,
            "positive redirect limit");
        settings.MaxAutomaticRedirections = 1;
        using (var client = new HttpClient(settings))
        {
            var pending = client.GetAsync(url + "/dir/entry?old");
            using var peer = await listener.AcceptTcpClientAsync();
            var wire = peer.GetStream();
            Respond(wire, "GET /dir/entry?old", Move(301, "?new#part"));
            Respond(wire, "GET /dir/entry?new", "HTTP/1.1 302 Again\r\nLocation: /loop\r\nContent-Length: 2\r\n\r\nno");
            var limited = await pending;
            Check(limited.StatusCode == HttpStatusCode.Found && limited.Content.ReadAsString() == "no",
                "return last redirect body at limit");
            Check(Catch.Run(() => settings.AllowAutoRedirect = false) is InvalidOperationException &&
                Catch.Run(() => settings.MaxAutomaticRedirections = 2) is InvalidOperationException,
                "redirect settings freeze on first use");
            await RedirectPath(client, wire, url, "%2e%2e/file", "/a/file");
            await RedirectPath(client, wire, url, "x/%2E/target", "/a/b/x/target");
            await RedirectPath(client, wire, url, ".%2e/file", "/a/file");
            await RedirectPath(client, wire, url, "%2E./file", "/a/file");
            await RedirectPath(client, wire, url, "/abc/%2e%2E", "/");
            await RedirectPath(client, wire, url, "%2e/a%2Fb?q=/%2e%2e#frag", "/a/b/a%2Fb?q=/%2e%2e");
            const string ordinary = "%2efile/%2e%2e%2Ffile/%252e/%2e%2E.";
            await RedirectPath(client, wire, url, ordinary, "/a/b/" + ordinary);
            await RedirectPath(client, wire, url, "/next%ZZ", "/next%25ZZ");
            await RedirectPath(client, wire, url, "/next%", "/next%25");
            await RedirectPath(client, wire, url, "/next%2", "/next%252");
            await RedirectPath(client, wire, url, "/bad%0g/../next", "/next");
            await RedirectPath(client, wire, url, "?key=%x1", "/a/b/start?key=%25x1");
            await RedirectPath(client, wire, url, "/%%41%2f", "/%25%41%2f");
            await RedirectPath(client, wire, url, "/page#100%", "/page");
            foreach (string location in new[] { "", "file:///outside", "http://user@host/",
                "http://bad:65536/", "http://bad%/", "invalid path", "/one\r\nLocation: /two" })
            {
                pending = client.GetAsync(url + "/invalid");
                Respond(wire, "GET /invalid", Move(302, location));
                Check((await pending).StatusCode == HttpStatusCode.Found, "unusable Location");
            }
        }
        using (var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }))
        {
            var pending = client.GetAsync(url + "/manual", HttpCompletionOption.ResponseHeadersRead);
            using var peer = await listener.AcceptTcpClientAsync();
            Respond(peer.GetStream(), "GET /manual", Move(307, "/other"));
            Check((await pending).StatusCode == HttpStatusCode.TemporaryRedirect, "manual redirect");
        }
        await RedirectOrigins(listener, url);
        await RedirectLifetime(listener, url);
    }

    static async Task RedirectOrigins(TcpListener listener, string url)
    {
        var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        string authority = "127.0.0.1:" + ((IPEndPoint)other.LocalEndpoint).Port;
        var jar = new CookieContainer();
        using var client = new HttpClient(new SocketsHttpHandler { CookieContainer = jar });
        client.DefaultRequestHeaders.Add("aUThorization", "Basic dummy");
        client.DefaultRequestHeaders.Add("Cookie", "manual=1");
        using var request = new HttpRequestMessage(HttpMethod.Get, url + "/first");
        request.Headers.Add("Proxy-Authorization", "Basic other");
        request.Headers.Add("X-Test", "retained");
        var pending = client.SendAsync(request);
        using var a = await listener.AcceptTcpClientAsync();
        var wire = a.GetStream();
        string first = ReadHead(wire, "GET /first");
        Check(first.Contains("Basic dummy") && first.Contains("Basic other") &&
            first.Contains("Cookie: manual=1"), "initial credentials");
        wire.Write(Encoding.ASCII.GetBytes(Move(302, "/same")));
        string same = ReadHead(wire, "GET /same");
        Check(!same.Contains("Basic") && same.Contains("manual=1"), "same-origin credentials");
        wire.Write(Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nLocation: //" + authority +
            "/dest\r\nSet-Cookie: step=2; Path=/dest\r\nContent-Length: 0\r\n\r\n"));
        using var b = await other.AcceptTcpClientAsync();
        var second = b.GetStream();
        string dest = ReadHead(second, "GET /dest");
        Check(dest.Contains("Host: " + authority + "\r\n") && dest.Contains("Cookie: step=2") &&
            !dest.Contains("manual=1") && !dest.Contains("Basic") && dest.Contains("X-Test: retained"),
            "new origin, recomputed cookie jar");
        second.Write(Encoding.ASCII.GetBytes(Move(308, url + "/return")));
        string last = ReadHead(wire, "GET /return");
        Check(!last.Contains("Cookie:") && !last.Contains("Basic"), "credentials stay removed");
        wire.Write(Encoding.ASCII.GetBytes(Ok));
        Check((await pending).IsSuccessStatusCode && client.DefaultRequestHeaders.Contains("Authorization") &&
            request.Headers.Contains("Proxy-Authorization"), "caller headers preserved");
        other.Stop();
    }

    static async Task RedirectLifetime(TcpListener listener, string url)
    {
        using var client = new HttpClient { MaxResponseContentBufferSize = 2 };
        foreach (bool stream in new[] { false, true })
        {
            var pending = stream ? client.GetAsync(url + "/start", HttpCompletionOption.ResponseHeadersRead)
                : client.GetAsync(url + "/start");
            using var peer = await listener.AcceptTcpClientAsync();
            var wire = peer.GetStream();
            Respond(wire, "GET /start", "HTTP/1.1 302 Found\r\nLocation: /end\r\nContent-Length: 999999\r\n\r\n");
            Closed(wire);
            using var final = await listener.AcceptTcpClientAsync();
            Respond(final.GetStream(), "GET /end", "HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 2\r\n\r\n");
            if (!stream) final.GetStream().Write("ok"u8);
            using var response = await pending;
            Check(response.IsSuccessStatusCode, "only final headers reach caller");
            if (stream) final.GetStream().Write("ok"u8);
            Check(response.Content.ReadAsString() == "ok", "only final response consumes buffer limit");
        }
        using var stop = new CancellationTokenSource();
        var cancel = client.GetAsync(url + "/first", stop.Token);
        using var first = await listener.AcceptTcpClientAsync();
        Respond(first.GetStream(), "GET /first", Move(302, "/second"));
        ReadHead(first.GetStream(), "GET /second");
        stop.Cancel();
        Canceled(cancel, stop.Token, "cancel after redirect");
        Closed(first.GetStream());

        client.Timeout = TimeSpan.FromMilliseconds(600);
        var slow = client.GetAsync(url + "/slow");
        using var second = await listener.AcceptTcpClientAsync();
        var delayed = second.GetStream();
        ReadHead(delayed, "GET /slow");
        await Task.Delay(400);
        delayed.Write(Encoding.ASCII.GetBytes(Move(301, "/later")));
        ReadHead(delayed, "GET /later");
        delayed.ReadTimeout = 400;
        Closed(delayed);
        Check(Catch.Run(() => slow.Wait()) is TaskCanceledException && slow.IsCanceled,
            "single deadline across redirects");
    }
}
#endif
