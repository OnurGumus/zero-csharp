using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
#if PAGE
using System.Runtime.InteropServices;
using Web;
#endif

static class Program
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
    }

    static void AddDefaultHeader(HttpClient client)
    {
        Arena scratch = Arena.Create(4096);
        unsafe
        {
            // SAFETY: headers retain their own copies across allocator changes.
            using (scratch.AllocateObjectsHere())
            {
                string name = new string("X-Test".AsSpan());
                string value = new string("yes".AsSpan());
                nuint start = scratch.Used;
                client.DefaultRequestHeaders.Add(name, value);
                Check(scratch.Used == start, "header home");
            }
            scratch.Destroy();
        }
    }

    static string Header(HttpContent content, string name)
    {
        foreach (string value in content.Headers.GetValues(name)) return value;
        throw new Exception(name);
    }

    static void CheckMetadata(HttpResponseMessage reply, HttpStatusCode status)
    {
        Check(reply.StatusCode == status && reply.Content.ReadAsByteArray().Length == 0 &&
            Header(reply.Content, "Content-Length") == "123" &&
            Header(reply.Content, "Content-Encoding") == "gzip", "representation headers");
    }

#if PAGE
    // Suspend a real event handler in Fetch. The JS test reconnects its
    // element while it waits, then checks the order of the queued exports.
    [UnmanagedCallersOnly(EntryPoint = "zero_connected")]
    static int Connected(int kind, int host, int root)
    {
        Dom.Listen(host, "click", host);
        Console.WriteLine("connected");
        return host;
    }

    [UnmanagedCallersOnly(EntryPoint = "zero_disconnected")]
    static void Disconnected(int instance) => Console.WriteLine("disconnected");

    [UnmanagedCallersOnly(EntryPoint = "zero_event")]
    static void Event(int callback)
    {
        Console.WriteLine("started");
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Add("X-Test", "yes");
        Console.WriteLine(client.GetString("/hold"));
    }

    // A call queued after the reactions, to wait for them without a timer.
    [UnmanagedCallersOnly(EntryPoint = "zero_idle")]
    static void Idle() { }
#else
    static void Download(string url)
    {
        // docs:http
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (client.TrySend(request, out var reply, out string error))
        {
            if (reply.IsSuccessStatusCode)
                Console.WriteLine(reply.Content.ReadAsString());
            else
                Console.WriteLine((int)reply.StatusCode);
        }
        else
            Console.WriteLine(error);
        // docs:end
    }

    static string ReadHead(NetworkStream stream, string request)
    {
        stream.ReadTimeout = 3000;
        string head = "";
        while (!head.EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            int c = stream.ReadByte();
            Check(c >= 0 && head.Length < 1024, "request length");
            head += (char)c;
        }
        Check(head.StartsWith(request + " HTTP/1.1\r\n", StringComparison.Ordinal), "request target");
        Check(!head.Contains("Connection: close\r\n"), "client allows reuse");
        return head;
    }

    static void Reply(TcpListener listener, string request, string response, string content = "")
    {
        using var client = listener.AcceptTcpClient();
        using var stream = client.GetStream();
        string head = ReadHead(stream, request);
        Check(head.Contains("X-Test: yes\r\n"), "request headers");
        if (content.Length > 0)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            Check(head.Contains("Content-Length: " + bytes.Length + "\r\n"), "body length");
            byte[] received = new byte[bytes.Length];
            stream.ReadExactly(received);
            Check(bytes.AsSpan().SequenceEqual(received), "post content");
        }
        stream.Write(Encoding.ASCII.GetBytes("HTTP/1.1 " + response));
    }

    const string Ok = "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok";

    static void Respond(NetworkStream stream, string request, string response)
    {
        ReadHead(stream, request);
        stream.Write(Encoding.ASCII.GetBytes(response));
    }

    static void Closed(NetworkStream stream)
    {
        Check(stream.ReadByte() == -1 && stream.Error == SocketError.Success, "expected client close");
    }

    static void ServePool(TcpListener first, TcpListener second)
    {
        // A single accept must carry all these requests, even with another
        // origin and a disposed client sharing the handler between them.
        using (var a = first.AcceptTcpClient())
        {
            var stream = a.GetStream();
            Respond(stream, "GET /first", Ok);
            using var b = second.AcceptTcpClient();
            Respond(b.GetStream(), "GET /other", Ok);
            const string chunks = "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n";
            Respond(stream, "GET /chunks", chunks + "X-First: saved\r\n\r\n" +
                "fff\r\n" + new string('a', 4095) + "\r\n1\r\nb\r\n0\r\nX-Trailer: yes\r\n\r\n");
            Respond(stream, "GET /cross", chunks + "X-Later: " + new string('x', 6000) + "\r\n\r\n" +
                "fff\r\n" + new string('c', 4095) + "\r\n1002\r\nd" + new string('e', 4096) +
                "f\r\n0\r\n\r\n");
            var tiny = new StringBuilder();
            for (int i = 0; i < 4099; i++) tiny.Append("1\r\nx\r\n");
            Respond(stream, "GET /tiny", chunks + "\r\n" + tiny.ToString() + "0\r\n\r\n");
            Respond(stream, "GET /empty", chunks + "\r\n0\r\nX-End: yes\r\n\r\n");
            Respond(stream, "HEAD /head", "HTTP/1.1 200 OK\r\nContent-Length: 7\r\n\r\n");
            Respond(stream, "GET /last", "HTTP/1.1 200 OK\r\nConnection: foo, ClOsE\r\nContent-Length: 2\r\n\r\nok");
            Closed(stream);
        }
        using (var peer = first.AcceptTcpClient())
        {
            Respond(peer.GetStream(), "GET /old", "HTTP/1.0 200 OK\r\nContent-Length: 2\r\n\r\nok");
            Closed(peer.GetStream());
        }
        using (var peer = first.AcceptTcpClient())
            Respond(peer.GetStream(), "GET /gone", Ok);
        using (var peer = first.AcceptTcpClient())
        {
            Respond(peer.GetStream(), "GET /broken", "HTTP/1.1 200 OK\r\nContent-Length: bad\r\n\r\n");
            Closed(peer.GetStream());
        }
        using (var peer = first.AcceptTcpClient())
        {
            Respond(peer.GetStream(), "GET /extra", Ok + "unexpected");
            Closed(peer.GetStream());
        }
        using (var peer = first.AcceptTcpClient())
        {
            Respond(peer.GetStream(), "GET /dispose", Ok);
            Closed(peer.GetStream());
        }
    }

    static void ScopedRequest(HttpClient client, string url)
    {
        var scratch = Arena.Create();
        unsafe
        {
            // SAFETY: the response and the thrown exception stay in this
            // scope. Only the connection survives in its own arena.
            using (scratch.OpenObjectScope())
            {
                var error = Catch.Run(() =>
                {
                    Check(client.GetString(url + "/first") == "ok", "scoped request");
                    throw new InvalidOperationException("after send");
                });
                Check(error is InvalidOperationException, "outer catch");
            }
            scratch.Destroy();
        }
    }

    static async Task Pool(TcpListener listener, string url)
    {
        var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        string second = "http://127.0.0.1:" + ((IPEndPoint)other.LocalEndpoint).Port;
        var server = Task.Run(() => ServePool(listener, other));
        using var handler = new SocketsHttpHandler();
        Check(handler.PooledConnectionIdleTimeout == TimeSpan.FromMinutes(1) &&
            handler.PooledConnectionLifetime == System.Threading.Timeout.InfiniteTimeSpan, "pool defaults");
        Check(Catch.Run(() => handler.PooledConnectionLifetime = TimeSpan.FromTicks(-1))
            is ArgumentOutOfRangeException, "negative lifetime");
        using (var first = new HttpClient(handler, disposeHandler: false))
            await Task.Run(() => ScopedRequest(first, url));
        Check(Catch.Run(() => handler.PooledConnectionIdleTimeout = TimeSpan.Zero)
            is InvalidOperationException, "pool already active");
        using (var client = new HttpClient(handler))
        {
            Check(await client.GetStringAsync(second + "/other") == "ok", "origin");
            using var saved = await client.GetAsync(url + "/chunks");
            client.MaxResponseContentBufferSize = 8193;
            var cross = await client.GetByteArrayAsync(url + "/cross");
            Check(cross.Length == 8193 && Encoding.ASCII.GetString(cross) ==
                new string('c', 4095) + "d" + new string('e', 4096) + "f", "chunk crosses blocks");
            Check(await client.GetStringAsync(url + "/tiny") == new string('x', 4099), "one-byte chunks");
            Check((await client.GetByteArrayAsync(url + "/empty")).Length == 0, "empty with trailer");
            using var head = new HttpRequestMessage(HttpMethod.Head, url + "/head");
            Check((await client.SendAsync(head)).Content.ReadAsByteArray().Length == 0, "head reuse");
            Check(await client.GetStringAsync(url + "/last") == "ok", "close list");
            // The first response must outlive reuse and destruction of the
            // connection, even when its payload exactly filled one block.
            Check(saved.Content.ReadAsString() == new string('a', 4095) + "b", "owned block");
            Check(saved.Headers.TryGetValues("X-First", out var savedValues), "owned header");
            foreach (string value in savedValues) Check(value == "saved", "owned header value");
            Check(await client.GetStringAsync(url + "/old") == "ok", "http 1.0 close");
            Check(await client.GetStringAsync(url + "/gone") == "ok", "silent close");
            await Task.Delay(20);
            Check(Catch.Run(() => client.GetAsync(url + "/broken").Wait()) is HttpRequestException,
                "malformed response");
            Check(await client.GetStringAsync(url + "/extra") == "ok", "unread bytes");
            Check(await client.GetStringAsync(url + "/dispose") == "ok", "last idle");
        }
        await server;
        other.Stop();
    }

    static async Task Expiry(TcpListener listener, string url)
    {
        var server = Task.Run(() =>
        {
            for (int i = 0; i < 4; i++)
            {
                using var peer = listener.AcceptTcpClient();
                Respond(peer.GetStream(), "GET /expiry", Ok);
                Closed(peer.GetStream());
            }
        });
        foreach (bool idle in new[] { true, false })
        {
            var handler = new SocketsHttpHandler();
            if (idle) handler.PooledConnectionIdleTimeout = TimeSpan.FromMilliseconds(10);
            else handler.PooledConnectionLifetime = TimeSpan.Zero;
            using var client = new HttpClient(handler);
            await client.GetAsync(url + "/expiry");
            await Task.Delay(30);
            await client.GetAsync(url + "/expiry");
        }
        await server;
    }

    static async Task LargeHeaders(TcpListener listener, string url)
    {
        // Cross the writer's 4 KiB boundary on both sides, including
        // a header ending exactly at the boundary before a nonempty body.
        int[] sizes = [4095, 4096, 4097, 8192, 8193];
        string prefix = "POST /pad HTTP/1.1\r\nHost: " + url.Substring(7) + "\r\nX-Pad: ";
        const string suffix = "\r\nContent-Length: 3\r\n\r\n";
        var server = Task.Run(() =>
        {
            using var peer = listener.AcceptTcpClient();
            var stream = peer.GetStream();
            stream.ReadTimeout = 3000;
            foreach (int size in sizes)
            {
                byte[] wire = new byte[size + 3];
                stream.ReadExactly(wire);
                string pad = new string('é', size - prefix.Length - suffix.Length);
                Check(Encoding.Latin1.GetString(wire) == prefix + pad + suffix + "end", "header split");
                stream.Write(Encoding.ASCII.GetBytes(Ok));
            }
        });
        using var client = new HttpClient();
        foreach (int size in sizes)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url + "/pad");
            request.Headers.Add("X-Pad", new string('é', size - prefix.Length - suffix.Length));
            request.Content = new ByteArrayContent("end"u8.ToArray());
            Check((await client.SendAsync(request)).IsSuccessStatusCode, "large header");
        }
        await server;
    }

    static async Task Concurrent(TcpListener listener, string url)
    {
        using var client = new HttpClient();
        var peers = new TcpClient[5];
        var requests = new Task<HttpResponseMessage>[5];
        // All five sends must acquire separate connections while their
        // responses are outstanding. Return them in a known order.
        for (int i = 0; i < peers.Length; i++)
        {
            requests[i] = client.GetAsync(url + "/busy");
            peers[i] = await listener.AcceptTcpClientAsync();
            ReadHead(peers[i].GetStream(), "GET /busy");
        }
        for (int i = 0; i < peers.Length; i++)
        {
            peers[i].GetStream().Write(Encoding.ASCII.GetBytes(Ok));
            Check((await requests[i]).IsSuccessStatusCode, "parallel response");
        }
        Closed(peers[0].GetStream());
        var pending = client.GetAsync(url + "/busy");
        var last = peers[4].GetStream();
        ReadHead(last, "GET /busy");
        client.Dispose();
        last.Write(Encoding.ASCII.GetBytes(Ok));
        Check((await pending).IsSuccessStatusCode, "active lease during dispose");
        for (int i = 1; i < peers.Length; i++) Closed(peers[i].GetStream());
        foreach (var peer in peers) peer.Dispose();
    }

    static void Serve(TcpListener listener)
    {
        Reply(listener, "GET /get?q=1", "100 Continue\r\n\r\nHTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n2;v=x\r\nhe\r\n3\r\nllo\r\n0\r\nX-End: yes\r\n\r\n");
        Reply(listener, "POST /post", "201 Created\r\nX-Reply: ok\r\nContent-Length: 4\r\n\r\npong", "héllo");
        Reply(listener, "GET /missing", "404 Not Found\r\n\r\nmissing");
        const string metadata = "\r\nContent-Length: 123\r\nContent-Encoding: gzip\r\n\r\n";
        Reply(listener, "HEAD /head", "200 OK" + metadata);
        Reply(listener, "GET /cached", "304 Not Modified" + metadata);
        Reply(listener, "GET /truncated", "200 OK\r\nContent-Length: 8\r\n\r\ntoo");
        Reply(listener, "GET /conflict", "200 OK\r\nContent-Length: 1\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n");
        Reply(listener, "GET /chunk", "200 OK\r\nTransfer-Encoding: chunked\r\n\r\n@\r\n123456789\r\n0\r\n\r\n");
        Reply(listener, "GET /overflow", "200 OK\r\nTransfer-Encoding: chunked\r\n\r\n100000000\r\n\r\n");
        Reply(listener, "GET /exact", "200 OK\r\nTransfer-Encoding: chunked\r\n\r\nA\r\n0123456789\r\n0\r\n\r\n");
        const string chunks = "200 OK\r\nTransfer-Encoding: chunked\r\n\r\n";
        Reply(listener, "GET /sum", chunks + "8\r\nabcdefgh\r\n3\r\nijk\r\n0\r\n\r\n");
        Reply(listener, "GET /short", chunks + "3\r\nabc\r\n0\r\nX: missing end\r\n");
        Reply(listener, "GET /separator", chunks + "1\r\nx!\r\n0\r\n\r\n");
        Reply(listener, "GET /split", chunks + "3;key=" + new string('a', 4100) + "\r\nxyz\r\n0\r\n\r\n");
        Reply(listener, "GET /large", "200 OK\r\nContent-Length: 10000\r\n\r\n");
        // Drop a TLS connection during the handshake, then serve another request.
        using (var peer = listener.AcceptTcpClient())
            Check(peer.GetStream().ReadByte() == 22, "TLS handshake");
        Reply(listener, "GET /after", "200 OK\r\nContent-Length: 2\r\n\r\nok");
    }
#endif

    static async Task Main(string[] args)
    {
        using var client = new HttpClient();
#if PAGE
        Dom.Define("http-probe", 1);
        string url = "";
#else
        if (args.Length == 2 && args[0] == "pool-tls")
        {
            ScopedRequest(client, args[1]);
            Console.WriteLine("first complete");
            Console.ReadLine();
            ScopedRequest(client, args[1]);
            Console.WriteLine("second complete");
            Console.ReadLine();
            return;
        }
        if (args.Length == 1)
        {
            Download(args[0]);
            return;
        }
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        Task server = Task.Run(() => Serve(listener));
#endif
        AddDefaultHeader(client);
        var headers = client.DefaultRequestHeaders;
        Check(headers.TryGetValues("X-Test", out var values) &&
            values is not System.Collections.Generic.List<string> &&
            headers.GetValues("X-Test") is not System.Collections.Generic.List<string>, "private headers");
        Check(await client.GetStringAsync(url + "/get?q=1#fragment") == "hello", "get");
        using var reply = await client.PostAsync(url + "/post", new StringContent("héllo"));
        Check(reply.StatusCode == HttpStatusCode.Created && reply.Headers.Contains("x-reply"), "post status");
        Check(reply.Content.Headers.Contains("Content-Length"), "content headers");
        Check(await reply.Content.ReadAsStringAsync() == "pong", "post response");
        using var missing = await client.GetAsync(url + "/missing");
        Check(!missing.IsSuccessStatusCode && missing.StatusCode == HttpStatusCode.NotFound &&
            missing.Content.ReadAsString() == "missing", "status");
        using var requestHead = new HttpRequestMessage(new HttpMethod("head"), url + "/head");
        Check(requestHead.Method.Method == "head", "original method");
        Check(client.TrySend(requestHead, out var head, out _), "lowercase HEAD");
        CheckMetadata(head, HttpStatusCode.OK);
        using var cached = await client.GetAsync(url + "/cached");
        CheckMetadata(cached, HttpStatusCode.NotModified);
#if !PAGE
        Check(Catch.Run(() => missing.EnsureSuccessStatusCode()) is HttpRequestException, "ensure");
        Check(Catch.Run(() => client.GetAsync(url + "/truncated").Wait()) is HttpRequestException, "truncated");
        Check(Catch.Run(() => client.GetAsync(url + "/conflict").Wait()) is HttpRequestException, "framing");
        Check(Catch.Run(() => client.GetAsync(url + "/chunk").Wait()) is HttpRequestException, "chunk");
        client.MaxResponseContentBufferSize = int.MaxValue;
        Check(Catch.Run(() => client.GetAsync(url + "/overflow").Wait()) is HttpRequestException, "chunk overflow");
        client.MaxResponseContentBufferSize = 10;
        Check(await client.GetStringAsync(url + "/exact") == "0123456789", "chunk at limit");
        foreach (string path in new[] { "/sum", "/short", "/separator" })
            Check(Catch.Run(() => client.GetAsync(url + path).Wait()) is HttpRequestException, path);
        Check(await client.GetStringAsync(url + "/split") == "xyz", "segmented chunk header");
        Check(Catch.Run(() => client.GetAsync(url + "/large").Wait()) is HttpRequestException, "limit");
        Check(Catch.Run(() => client.Get(url + "/\r\nInjected: 1")) is ArgumentException, "request injection");
        Check(Catch.Run(() => client.DefaultRequestHeaders.Add("Bad", "x\r\ny")) is FormatException, "header injection");
        string secure = "https" + url.Substring(4);
        Check(Catch.Run(() => client.GetAsync(secure).Wait()) is HttpRequestException, "TLS failure");
        Check(await client.GetStringAsync(url + "/after") == "ok", "after TLS failure");
        server.Wait();
        await Pool(listener, url);
        await Expiry(listener, url);
        await LargeHeaders(listener, url);
        await Concurrent(listener, url);
        listener.Stop();
        using var offline = new HttpRequestMessage(HttpMethod.Get, url);
        Check(!client.TrySend(offline, out var failed, out string error) &&
            failed == null && error != null, "offline");
#else
        client.MaxResponseContentBufferSize = 1;
        using var request = new HttpRequestMessage(HttpMethod.Get, "/get?q=1");
        Check(!client.TrySend(request, out var failed, out string error) &&
            failed == null && error != null, "body limit");
        client.MaxResponseContentBufferSize = 100;
        Check(client.TrySend(request, out var ok, out _) && ok.IsSuccessStatusCode, "recover");
#endif
        Console.WriteLine("HTTP passed");
    }
}
