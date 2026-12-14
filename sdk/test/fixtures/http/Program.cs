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

    static void Reply(TcpListener listener, string request, string response, string content = "")
    {
        using var client = listener.AcceptTcpClient();
        using var stream = client.GetStream();
        string head = "";
        while (!head.EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            int c = stream.ReadByte();
            Check(c >= 0 && head.Length < 1024, "request length");
            head += (char)c;
        }
        Check(head.StartsWith(request + " HTTP/1.1\r\n", StringComparison.Ordinal), "request target");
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
