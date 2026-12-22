#if !OWN_ENCODING && !OWN_DISPOSABLE
using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

static class Program
{
    static readonly TcpListener Listener = new(IPAddress.Loopback, 0);
    static readonly string Url = Listen();
    static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        UseCookies = true,
        AutomaticDecompression = DecompressionMethods.GZip
    });

    static string Listen()
    {
        Listener.Start();
        return "http://127.0.0.1:" + ((IPEndPoint)Listener.LocalEndpoint).Port + "/";
    }

#if ESCAPE || ASYNC_ESCAPE || TRY_ESCAPE || TRY_OUT || TRY_FINALLY
    static HttpResponseMessage saved;
#elif TRY_OUTER
    static readonly HttpRequestMessage Shared = new(HttpMethod.Get, "http://127.0.0.1:1/");
#endif

    // The length of the text, the status of a refusal, or -1 without a reply.
    static int Ask(HttpClient client, string url, string tag)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Tag", tag.Trim());
#if TRY_LOOP
        for (int i = 0; i < 2; i++) request.Headers.Add("X-Try", tag);
#elif TRY_OUT
        client.TrySend(request, out saved, out _);
#elif TRY_OUTER
        client.TrySend(Shared, out _, out _);
#elif TRY_FINALLY
        HttpResponseMessage last = null;
        try { request.Headers.Add("X-Last", tag); }
        finally { client.TrySend(request, out last, out _); }
        saved = last;
#endif
        if (!client.TrySend(request, out var reply, out string error))
            return string.IsNullOrEmpty(error) ? -2 : -1;
#if TRY_ESCAPE
        saved = reply;
#endif
        // Read after a using that can also return early.
        string text;
        using (reply)
        {
            if (!reply.IsSuccessStatusCode) return (int)reply.StatusCode;
            text = reply.Content.ReadAsString();
        }
        if (text == "stop") return 0;
        return text.Length;
    }

    static bool Save(HttpClient client, string url, string text)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(text.ToUpper(), Encoding.UTF8, "text/plain");
        return client.TrySend(request, out var reply, out _) && reply.IsSuccessStatusCode;
    }

    static bool Answered(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        client.TrySend(request, out var reply, out string error);
        s_failed = error != null;
        return reply != null;
    }

    static bool s_failed;

    // docs:try-send
    static void ShowMessage(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (client.TrySend(request, out var reply, out string error))
            Console.WriteLine(reply.Content.ReadAsString());
        else
            Console.WriteLine(error);
    }
    // docs:end

    // Answers "hello", 404, "hello", ... on one connection.
    static void Answer(TcpListener listener, int requests)
    {
        using var peer = listener.AcceptTcpClient();
        peer.ReceiveTimeout = 20_000; // the client's refused connections come in between
        var stream = peer.GetStream();
        byte[] buffer = new byte[2048];
        for (int i = 0; i < requests; i++)
        {
            ReadRequest(stream, buffer);
            if ((i & 1) == 0) stream.Write("HTTP/1.1 200 OK\r\nContent-Length: 5\r\n\r\nhello"u8);
            else stream.Write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n"u8);
        }
    }

    static async Task TrySendRounds()
    {
        const int Warm = 10, Rounds = 200;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";
        var server = Task.Run(() => Answer(listener, 2 * (Warm + Rounds) + 1));
        using var client = new HttpClient();
        long before = 0;
        for (int i = 0; i < Warm + Rounds; i++)
        {
            if (i == Warm) before = GC.GetTotalAllocatedBytes();
            if (Ask(client, url, " a ") != 5 || Ask(client, url, "b") != 404)
                throw new Exception("TrySend round " + i);
            // Port 1 is closed: a refused connection must close its round too.
            // Once before the measurement and once in it, as Windows takes
            // up to two seconds to refuse one.
            if (i % Warm == 0 && i <= Warm &&
                (Ask(client, "http://127.0.0.1:1/", "c") != -1 || Save(client, "http://127.0.0.1:1/", "d")))
                throw new Exception("refused TrySend round " + i);
        }
        long kept = GC.GetTotalAllocatedBytes() - before;
        if (kept != 0) throw new Exception("TrySend keeps " + kept + " bytes");
        if (!Answered(client, url) || Answered(client, "http://127.0.0.1:1/"))
            throw new Exception("TrySend reply");
        await server;
        listener.Stop();
        ShowMessage(client, "http://127.0.0.1:1/");
    }

    static int Status(HttpClient client, string url)
    {
#if SYNC_DETACH
        var token = System.Threading.CancellationToken.None;
#endif
#if LATE
        HttpResponseMessage response;
        using (var scope = Temporary.Open()) response = client.Get(url);
        return (int)response.StatusCode;
#else
        using var scope = Temporary.Open();
#if ESCAPE
        saved = client.Get(url);
#elif STREAM
        return (int)client.Get(url, HttpCompletionOption.ResponseHeadersRead).StatusCode;
#elif SYNC_DETACH
        _ = client.GetAsync(url, token);
#endif
        return (int)client.Get(url).StatusCode;
#endif
    }

    static async Task<int> Handle(int id) => await Fetch(id);

    static async Task<int> Fetch(int id)
    {
#if DETACH
        _ = Client.GetAsync(Url);
#elif POLL
        if (Client.GetAsync(Url).GetAwaiter().IsCompleted) return 0;
#elif ASYNC_ESCAPE
        saved = await Client.GetAsync(Url);
#endif
        var response = await Client.GetAsync(Url);
        var text = await Client.GetStringAsync(Url);
        var bytes = await Client.GetByteArrayAsync(Url);
        return (int)response.StatusCode + text.Length + bytes.Length + id;
    }

    static int ReadRequest(NetworkStream stream, byte[] buffer)
    {
        int used = 0;
        while (!buffer.AsSpan(0, used).EndsWith("\r\n\r\n"u8))
        {
            int n = stream.Read(buffer.AsSpan(used));
            if (n == 0) throw new Exception("connection was lost");
            used += n;
        }
        return used;
    }

    // One accepted socket must serve every round. The first response
    // creates a cookie slot in the handler's own allocator.
    static void Serve()
    {
        using var peer = Listener.AcceptTcpClient();
        peer.ReceiveTimeout = 5000;
        var stream = peer.GetStream();
        byte[] buffer = new byte[2048];
        // Each buffered GET follows a redirect on the same connection.
        // A failed two-GET round, then four complete rounds.
        for (int i = 0; i < 36; i++)
        {
            int used = ReadRequest(stream, buffer);
            if (i > 0 && !Encoding.ASCII.GetString(buffer, 0, used).Contains("Cookie: item=42"))
                throw new Exception("cookie was lost");
            if ((i & 1) == 0)
                stream.Write("HTTP/1.1 302 Found\r\nLocation: /final\r\nSet-Cookie: item=42; Path=/\r\nContent-Length: 0\r\n\r\n"u8);
            else if (i == 3)
                stream.Write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n"u8);
            else
            {
                stream.Write("HTTP/1.1 200 OK\r\nSet-Cookie: item=42; Path=/\r\nContent-Encoding: gzip\r\nContent-Length: 22\r\n\r\n"u8);
                // gzip member containing "ok".
                stream.Write([31,139,8,0,0,0,0,0,2,255,203,207,6,0,71,221,220,121,2,0,0,0]);
            }
        }
    }

    static async Task Main()
    {
#if HELPER_OOM
        // Await the HTTP worker directly so no enclosing helper can keep
        // its request alive after the caller's awaiter allocation fails.
        var handler = new Temporary.AsyncHandler(Fetch);
        var waiting = handler.RunAsync(0);
        if (waiting.IsCompleted || handler.Outstanding != 1)
            throw new Exception("early HTTP cleanup");
        using var peer = await Listener.AcceptTcpClientAsync();
        var stream = peer.GetStream();
        peer.ReceiveTimeout = 5000;
        ReadRequest(stream, new byte[2048]);
        if (waiting.IsCompleted) throw new Exception("worker still awaiting response");
        stream.Write("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok"u8);
        var failure = Catch.Run(() => { _ = waiting.Result; });
        if (failure is not OutOfMemoryException || handler.Outstanding != 0 ||
            handler.LiveCapacity != 0) throw new Exception("HTTP join failure");
#else
        var server = Task.Run(Serve);
        var handler = new Temporary.AsyncHandler(Handle);
        var failure = Catch.Run(() => { _ = handler.RunAsync(0).Result; });
        if (failure is not HttpRequestException || !failure.Message.Contains("404") ||
            handler.Outstanding != 0 || handler.Completed != 1)
            throw new Exception("faulted GET round");
        for (int i = 0; i < 4; i++)
        {
            if (Status(Client, Url) != 200 || await handler.RunAsync(i) != 204 + i ||
                handler.Outstanding != 0 || handler.Completed != i + 2)
                throw new Exception("GET round");
        }
        await server;
        await TrySendRounds();
#endif
        Client.Dispose();
        Listener.Stop();
        Console.WriteLine("C# temporary HTTP passed");
    }
}
#endif
