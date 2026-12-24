using System;
using System.Buffers;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

public class Item
{
    public int Count { get; set; }
}

public class Message
{
    string _text;
    public string Text
    {
        get => _text;
        set => _text = value == "fail" ? throw new InvalidOperationException("private setter") : value;
    }
}

[JsonSerializable(typeof(Message))]
[JsonSerializable(typeof(Item))]
partial class AppJson : JsonSerializerContext { }

static partial class Program
{
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    static string Raw(int port, string request, string status, string next = null)
    {
        using var peer = new TcpClient("127.0.0.1", port);
        peer.ReceiveTimeout = 5000;
        using var stream = peer.GetStream();
        // These one-shot checks deliberately read the response through EOF.
        int line = request.IndexOf("\r\n", StringComparison.Ordinal);
        if (line >= 0 && request.Substring(0, line).EndsWith("HTTP/1.1", StringComparison.Ordinal))
            request = request.Substring(0, line) + "\r\nConnection: close" + request.Substring(line);
        stream.Write(Encoding.Latin1.GetBytes(request));
        if (next != null)
        {
            // A second read after 300 ms has at most 200 ms left.
            // Wait longer than that, but less than a fresh 500 ms.
            Fiber.Sleep(300);
            stream.Write(Encoding.ASCII.GetBytes(next));
            stream.ReadTimeout = 380;
        }
        if (status != "408") peer.Client.Shutdown(SocketShutdown.Send);
        byte[] bytes = new byte[1024];
        int n = 0;
        while (n < bytes.Length)
        {
            int read = stream.Read(bytes, n, bytes.Length - n);
            if (read == 0) break;
            n += read;
        }
        string response = Encoding.UTF8.GetString(bytes, 0, n);
        if (status == "431")
            Check(stream.Error == SocketError.Success, "431 socket error " + (int)stream.Error);
        Check(response.StartsWith("HTTP/1.1 " + status + " ", StringComparison.Ordinal),
            "expected " + status + " got " + response);
        Check(response.Contains("Connection: close\r\n"), "close");
        if (request.EndsWith("abcde", StringComparison.Ordinal))
            Check(response.EndsWith("\r\n\r\nabc", StringComparison.Ordinal), "body limited to declared length");
        if (status == "405") Check(response.Contains("Allow: GET\r\n"), "allow");
        if (status == "500") Check(!response.Contains("private"), "error detail");
        if (request.StartsWith("HEAD ", StringComparison.Ordinal))
            Check(response.Contains("Content-Length: 3\r\n") && response.EndsWith("\r\n\r\n", StringComparison.Ordinal), "HEAD");
        return response;
    }

    // What ASP.NET Core 11 answers, except that it joins cookies with a comma
    // in Headers too, and takes a second Transfer-Encoding.
    static void RepeatedHeaders(int port)
    {
        const string get = "GET /repeated HTTP/1.1\r\nHost: localhost\r\n";
        foreach (var (fields, joined, cookies) in new[] {
            ("X-A: one\r\nx-a: two\r\nX-A: three", "one,two,three", ""),
            ("X-A:\r\nX-A: two\r\nX-A: ", "two", ""),
            ("X-A:\r\nX-A:", "", ""),
            ("X-A: 1.1.1.1, 2.2.2.2\r\nX-B: other\r\nX-A: 3.3.3.3\r\nX-B: b", "1.1.1.1, 2.2.2.2,3.3.3.3", ""),
            ("Cookie: a=1; b=2\r\nX-A: x\r\ncookie: c=3\r\nCookie: a=4", "x", "a=4;b=2;c=3;") })
        {
            string response = Raw(port, get + fields + "\r\n\r\n", "200");
            Check(response.EndsWith("\r\n\r\n[" + joined + "] " + cookies, StringComparison.Ordinal),
                "repeated " + fields + " got " + response);
        }
        // Two servers that read these differently would disagree about where
        // the next request starts, or whose it is.
        foreach (string refused in new[] { "Host: localhost", "Content-Length: 0\r\nContent-Length: 0",
            "Transfer-Encoding: chunked\r\ntransfer-encoding: chunked",
            "Transfer-Encoding:\r\nTransfer-Encoding: chunked" })
            Raw(port, get + refused + "\r\n\r\n", "400");

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        client.DefaultRequestHeaders.Add("X-A", "one");
        client.DefaultRequestHeaders.Add("X-A", "two");
        string answer = client.GetStringAsync("http://127.0.0.1:" + port + "/repeated").Result;
        Check(answer == "[one,two] ", "HttpClient's repeated header: " + answer);
    }

    static void BadRequests(int port)
    {
        const string post = "POST /echo HTTP/1.1\r\nHost: localhost\r\n";
        Raw(port, "GET / HTTP/1.1\r\n\r\n", "400");
        const string get = "GET / HTTP/1.1\r\nHost: ";
        foreach (string bad in new[] { "a b", "a,b", ":80", "host:", "host:65a", "host:65536",
            "host:4294967296", "[::1", "[::1]x", "[127.0.0.1]", "host\r\nHost: host" })
            Raw(port, get + bad + "\r\n\r\n", "400");
        Raw(port, get + "[::1]:65535\r\n\r\n", "200");
        Raw(port, get + "example.org:80\r\n\r\n", "200");
        Raw(port, "GET /hello/%XY HTTP/1.1\r\nHost: localhost\r\n\r\n", "400");
        Raw(port, post + "Content-Length: -1\r\n\r\n", "400");
        Raw(port, post + "Content-Length: 2\r\ncontent-length: 0\r\n\r\n", "400");
        Raw(port, post + "Transfer-Encoding: chunked\r\nContent-Length: 0\r\n\r\n", "400");
        Raw(port, post + "Transfer-Encoding: gzip, chunked\r\n\r\n", "400");
        Raw(port, "POST /echo HTTP/1.0\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n", "400");
        Raw(port, post + "Content-Length: 99999999999999999\r\n\r\n", "413");
        Raw(port, post + "Content-Length: 65\r\n\r\n", "413");
        Raw(port, post + "Content-Length: 3\r\n\r\nab", "400");
        Raw(port, post + "Expect: 100-continue\r\n\r\n", "417");
        // Raw adds Connection: close, leaving 19 bytes beyond the limit.
        // The server must deliver the 431 without resetting the connection.
        Raw(port, post + "X: " + new string('x', 16384 - post.Length - 3), "431");
        Raw(port, "POST /hello/me HTTP/1.0\r\n\r\n", "405");
        Raw(port, post + "Content-Length: 3\r\n\r\nabcde", "200");
        Raw(port, "POST / HTTP/1.1\r\nHost: localhost\r\n\r\n", "405");
        const string message = "POST /message HTTP/1.0\r\nContent-Length: ";
        Raw(port, message + "12\r\n\r\n{\"Text\":\"\u00ff\"}", "400");
        Raw(port, message + "15\r\n\r\n{\"Text\":\"fail\"}", "500");
        Raw(port, message + "15\r\n\r\n{\"Tex\\uD800\":1}", "400");
        Raw(port, message + "18\r\n\r\n{\"Tex\\u0074\":\"ok\"}", "200");
        Raw(port, "GET /boom HTTP/1.0\r\n\r\n", "500");
        Raw(port, "GET /badheader HTTP/1.0\r\n\r\n", "500");
        Raw(port, "HEAD /meta HTTP/1.0\r\n\r\n", "200");
    }

    static void TemporaryConfiguration()
    {
        using var app = WebApplication.Create();
        Func<string> hello = () => "hello";
        Func<HttpContext, IResult> custom = ctx => Results.Text(ctx.Request.RouteValues["id"]);
        Arena temporary = Arena.Create();
        Task running;
        unsafe
        {
            // SAFETY: the handlers live outside this scope. The app must
            // own the parsed routes, adapters, socket and worker tasks.
            using (temporary.OpenObjectScope())
            {
                app.MapGet(new string("/hello".AsSpan()), hello);
                app.Map(new string("GET".AsSpan()), new string("/test/{id}".AsSpan()), custom);
                running = app.RunAsync(IPAddress.Parse("127.0.0.1"), 0);
            }
            temporary.Destroy();
        }
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        string url = "http://127.0.0.1:" + app.Port;
        Check(client.GetStringAsync(url + "/hello").Result == "hello", "adapter lifetime");
        // The same server by its IPv4 address written as an IPv6 one.
        using (var both = new TcpClient())
            if (both.Client.AddressFamily == AddressFamily.InterNetworkV6)
                Check(client.GetStringAsync("http://[::ffff:127.0.0.1]:" + app.Port + "/hello").Result == "hello",
                    "mapped address");
        Check(client.GetStringAsync(url + "/test/abc").Result == "abc", "route lifetime");
        app.Stop();
        running.Wait();
    }

    static async Task Timeouts()
    {
        using var app = WebApplication.Create();
        app.MaxConcurrentRequests = 1;
        app.IoTimeoutMilliseconds = 500;
        app.MapGet("/", () => "ready");
        Task running = app.RunAsync(0);
        await Task.Run(() =>
        {
            Raw(app.Port, "GET / HTTP/1.1\r\nHost: ", "408");
            Raw(app.Port, "POST / HTTP/1.1\r\nHost: a\r\nTransfer-Encoding: chunked\r\n\r\n1\r\nb\r\n", "408");
            Raw(app.Port, "POST / HTTP/1.0\r\nContent-Length: 3\r\n\r\na", "408");
            Raw(app.Port, "GET / HTTP/1.1\r\n", "408", "Host: localhost\r\n");
            Raw(app.Port, "POST / HTTP/1.0\r\nContent-Length: 3\r\n\r\na", "408", "b");
            Raw(app.Port, "POST / HTTP/1.0\r\n", "408", "Content-Length: 3\r\n\r\na");
            Raw(app.Port, "GET / HTTP/1.0\r\n\r\n", "200");
        });
        app.Stop();
        await running;
    }

    static async Task Streaming()
    {
        using var app = WebApplication.Create();
        app.IoTimeoutMilliseconds = 500;
        // docs:stream
        app.StreamRequestBodies = true;
        app.MapPost("/copy", async ctx =>
        {
            var input = ctx.Request.BodyReader;
            var output = ctx.Response.BodyWriter;
            ctx.Response.ContentType = "application/octet-stream";
            while (true)
            {
                var read = await input.ReadAsync();
                foreach (var memory in read.Buffer) output.Write(memory.Span);
                input.AdvanceTo(read.Buffer.End);
                if (read.IsCompleted) break;
                await output.FlushAsync();
            }
            return Results.Ok();
        });
        // docs:end
        app.MapPost("/text", ctx => Results.Text(ctx.Request.ReadAsString()));
        app.MapGet("/late", async ctx =>
        {
            await ctx.Response.BodyWriter.WriteAsync("one"u8.ToArray());
            return Results.Text(Fail());
        });
        app.MapGet("/finish", ctx =>
        {
            ctx.Response.StatusCode = 201;
            Arena temporary = Arena.Create();
            unsafe
            {
                // SAFETY: the response owns the writer and its buffers.
                using (temporary.OpenObjectScope())
                    ctx.Response.BodyWriter.Write("finished"u8);
                temporary.Destroy();
            }
            return Results.Ok();
        });
        Task running = app.RunAsync(0);
        await Task.Run(() =>
        {
            const string head = "POST /copy HTTP/1.0\r\nContent-Length: 3\r\n\r\n";
            Raw(app.Port, head + "abcde", "200");
            Raw(app.Port, head, "400");
            Raw(app.Port, head, "408");
            Raw(app.Port, "POST /text HTTP/1.0\r\nContent-Length: 3\r\n\r\nabcde", "200");
            // A size larger than one pipe segment forces multiple reads
            // of a single chunk. A late handler error must not finish it.
            using (var client = new TcpClient("127.0.0.1", app.Port))
            {
                client.ReceiveTimeout = 2000;
                var wire = client.GetStream();
                string content = new string('x', 8193);
                wire.Write(Encoding.ASCII.GetBytes("POST /text HTTP/1.1\r\nHost: a\r\n" +
                    "Transfer-Encoding: chunked\r\n\r\n2001\r\n" + content + "\r\n0\r\n\r\n" +
                    "GET /late HTTP/1.1\r\nHost: a\r\n\r\n"));
                const string status = "HTTP/1.1 200 OK\r\nConnection: keep-alive\r\n";
                Expect(wire, status + "Content-Type: text/plain; charset=utf-8\r\n" +
                    "Content-Length: 8193\r\n\r\n" + content);
                Expect(wire, status + "Transfer-Encoding: chunked\r\n\r\n3\r\none\r\n");
                Check(wire.ReadByte() == -1 && wire.Error == SocketError.Success, "no false terminator");
            }
            // A response must reach the peer before the upload has finished.
            using var peer = new TcpClient("127.0.0.1", app.Port);
            peer.ReceiveTimeout = 2000;
            using var stream = peer.GetStream();
            stream.Write(Encoding.ASCII.GetBytes(head + "a"));
            var bytes = new byte[512];
            int used = 0;
            while (used < bytes.Length)
            {
                int n = stream.Read(bytes, used, bytes.Length - used);
                if (n == 0) break;
                used += n;
                if (Encoding.ASCII.GetString(bytes, 0, used).EndsWith("\r\n\r\na", StringComparison.Ordinal)) break;
            }
            Check(Encoding.ASCII.GetString(bytes, 0, used).EndsWith("\r\n\r\na", StringComparison.Ordinal), "early flush");
            stream.Write("bc"u8);
            stream.ReadExactly(bytes, 0, 2);
            Check(bytes[0] == 'b' && bytes[1] == 'c' && stream.ReadByte() == -1, "stream tail");
        });
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        string url = "http://127.0.0.1:" + app.Port;
        string large = new string('x', 65537);
        var echo = await client.PostAsync(url + "/copy", new StringContent(large));
        Check(echo.Content.ReadAsString() == large, "multiple pipe segments");
        Check(Catch.Run(() => client.GetAsync(url + "/late").Wait()) is HttpRequestException,
            "interrupted chunked response");
        var finish = await client.GetAsync(url + "/finish");
        Check((int)finish.StatusCode == 201 && finish.Content.ReadAsString() == "finished", "automatic flush");
        app.Stop();
        await running;
    }

    static void Expect(NetworkStream stream, string expected)
    {
        byte[] bytes = new byte[expected.Length];
        stream.ReadExactly(bytes, 0, bytes.Length);
        string actual = Encoding.ASCII.GetString(bytes);
        Check(actual == expected, "expected " + expected + " got " + actual);
    }

    static async Task KeepAlive(bool streaming)
    {
        using var app = WebApplication.Create();
        app.MaxConcurrentRequests = 1;
        app.StreamRequestBodies = streaming;
        app.MaxRequestBodySize = 10;
        app.MapPost("/chunks", async ctx =>
        {
            Check(ctx.Request.ContentLength == null, "chunked length");
            var reader = ctx.Request.BodyReader;
            var writer = ctx.Response.BodyWriter;
            while (true)
            {
                var read = await reader.ReadAsync();
                foreach (var block in read.Buffer) writer.Write(block.Span);
                reader.AdvanceTo(read.Buffer.End);
                if (read.IsCompleted) break;
                await writer.FlushAsync();
            }
            return Results.Ok();
        });
        app.IoTimeoutMilliseconds = 1000;
        app.MapGet("/", () => "ok");
        app.MapPost("/echo", ctx => Results.Text(ctx.Request.ReadAsString()));
        app.MapPost("/rest", ctx =>
        {
            Check(ctx.Request.Body.ReadByte() == 'a', "first upload byte");
            return Results.Text(ctx.Request.ReadAsString());
        });
        app.MapPost("/ignore", ctx => Results.Ok());
        app.MapGet("/parts", async ctx =>
        {
            await ctx.Response.BodyWriter.WriteAsync("0123456789"u8.ToArray());
            ctx.Response.BodyWriter.Write("z"u8);
            return Results.Ok();
        });
        app.Map("HEAD", "/", _ => Results.Text("ok"));
        Task running = app.RunAsync(0);
        const string get = "GET / HTTP/1.1\r\nHost: a\r\n\r\n";
        const string chunked = " HTTP/1.1\r\nHost: a\r\nTransfer-Encoding: ChUnKeD\r\n\r\n";
        const string upload = "POST /echo" + chunked;
        const string close = "GET / HTTP/1.1\r\nHost: a\r\nConnection: foo, ClOsE\r\n\r\n";
        const string header = "HTTP/1.1 200 OK\r\nConnection: ";
        const string type = "\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: ";
        const string alive = header + "keep-alive";
        const string ok = alive + type + "2\r\n\r\nok";
        const string last = header + "close" + type + "2\r\n\r\nok";
        await Task.Run(() =>
        {
            using (var peer = new TcpClient("127.0.0.1", app.Port))
            {
                peer.ReceiveTimeout = 2500;
                var s = peer.GetStream();
                // Two independent turns, then requests pipelined with a body.
                s.Write(Encoding.ASCII.GetBytes(get));
                Expect(s, ok);
                s.Write(Encoding.ASCII.GetBytes("POST /echo HTTP/1.1\r\nHost: a\r\nContent-Length: 3\r\n\r\nabc" +
                    "HEAD / HTTP/1.1\r\nHost: a\r\n\r\nGET /parts HTTP/1.1\r\nHost: a\r\n\r\n" + get));
                Expect(s, alive + type + "3\r\n\r\nabc" + alive + type + "2\r\n\r\n");
                Expect(s, alive + "\r\nTransfer-Encoding: chunked\r\n\r\na\r\n0123456789\r\n1\r\nz\r\n0\r\n\r\n" + ok);
                // Split the size line's CRLF across pipe segments. The trailer
                // and the next request arrive alongside the last data chunk.
                string first = upload + "3;name=";
                s.Write(Encoding.ASCII.GetBytes(first + new string('a', 4095 - first.Length) +
                    "\r\nabc\r\n7 ; t=\"a;b\"\r\ndefghij\r\n0\r\nX-End: ok\r\n\r\n" + get));
                Expect(s, alive + type + "10\r\n\r\nabcdefghij" + ok);
                s.Write(Encoding.ASCII.GetBytes(upload + "0\r\n\r\n" + get));
                Expect(s, alive + type + "0\r\n\r\n" + ok);
                if (streaming)
                {
                    // Switch from streaming to buffering partway through a
                    // chunk. Both the budget and the next request survive.
                    s.Write(Encoding.ASCII.GetBytes("POST /rest" + chunked +
                        "3\r\nabc\r\n7\r\ndefghij\r\n0\r\n\r\n" + get));
                    Expect(s, alive + type + "9\r\n\r\nbcdefghij" + ok);
                    // A fixed-length upload has the same cursor. The first
                    // byte has already been read, even if it was the last.
                    const string rest = "POST /rest HTTP/1.1\r\nHost: a\r\nContent-Length: ";
                    s.Write(Encoding.ASCII.GetBytes(rest + "3\r\n\r\nabc" + get));
                    Expect(s, alive + type + "2\r\n\r\nbc" + ok);
                    s.Write(Encoding.ASCII.GetBytes(rest + "1\r\n\r\na" + get));
                    Expect(s, alive + type + "0\r\n\r\n" + ok);
                    // The handler must see the first bytes without waiting
                    // for the rest of the chunk or the zero terminator.
                    s.Write(Encoding.ASCII.GetBytes("POST /chunks" + chunked + "3\r\na"));
                    Expect(s, alive + "\r\nTransfer-Encoding: chunked\r\n\r\n1\r\na\r\n");
                    s.Write(Encoding.ASCII.GetBytes("bc\r\n0\r\n\r\n" + get));
                    Expect(s, "2\r\nbc\r\n0\r\n\r\n" + ok);
                }
                // Split the delimiter across 4 KiB blocks, then grow the
                // connection's buffer inside a different request scope.
                const string start = "GET / HTTP/1.1\r\nHost: a\r\nX: ";
                foreach (int end in new[] { 4097, 4098, 4099, 16384 })
                {
                    s.Write(Encoding.ASCII.GetBytes(start + new string('a', end - start.Length - 4) + "\r\n\r\n"));
                    Expect(s, ok);
                }
                for (int i = 0; i < 64; i++)
                {
                    s.Write(Encoding.ASCII.GetBytes(get + get));
                    Expect(s, ok + ok);
                }
                s.Write(Encoding.ASCII.GetBytes(close + get));
                Expect(s, last);
                Check(s.ReadByte() == -1 && s.Error == SocketError.Success, "close wins");
            }
            foreach (string bad in new[] { "\r\n", ";\r\n", "g\r\n", "2\r\na", "1\r\nx!\r\n0\r\n\r\n",
                "1;bad=\"\r\nx\r\n0\r\n\r\n", "0\r\nBad Trailer\r\n\r\n", "0\r\nX: t\r\n" })
                Raw(app.Port, upload + bad, "400");
            Raw(app.Port, upload + "100000000\r\n", "413");
            Raw(app.Port, upload + "8\r\nabcdefgh\r\n3\r\n", "413");
            if (streaming)
            {
                using var peer = new TcpClient("127.0.0.1", app.Port);
                peer.ReceiveTimeout = 2500;
                var s = peer.GetStream();
                s.Write(Encoding.ASCII.GetBytes("POST /ignore" + chunked + "1\r\na\r\n0\r\n\r\n" + get));
                Expect(s, header + "close\r\nContent-Length: 0\r\n\r\n");
                Check(s.ReadByte() == -1 && s.Error == SocketError.Success, "unread chunks close");
            }
            if (streaming)
            {
                using var peer = new TcpClient("127.0.0.1", app.Port);
                peer.ReceiveTimeout = 2500;
                var s = peer.GetStream();
                s.Write(Encoding.ASCII.GetBytes("POST /ignore HTTP/1.1\r\nHost: a\r\nContent-Length: 3\r\n\r\nabc" + get));
                Expect(s, header + "close\r\nContent-Length: 0\r\n\r\n");
                Check(s.ReadByte() == -1 && s.Error == SocketError.Success, "unread body closes");
            }
            using (var peer = new TcpClient("127.0.0.1", app.Port))
            {
                peer.ReceiveTimeout = 2500;
                var s = peer.GetStream();
                // A complete header one byte over the limit on a reused
                // connection. Do not half-close or send another byte.
                s.Write(Encoding.ASCII.GetBytes(get));
                Expect(s, ok);
                const string start = "GET / HTTP/1.1\r\nHost: a\r\nX: ";
                s.Write(Encoding.ASCII.GetBytes(start + new string('a', 16385 - start.Length - 4) + "\r\n\r\n"));
                Expect(s, "HTTP/1.1 431 Request Header Fields Too Large\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
                Check(s.ReadByte() == -1 && s.Error == SocketError.Success, "431 closes cleanly");
            }
            using (var peer = new TcpClient("127.0.0.1", app.Port))
            {
                peer.ReceiveTimeout = 2500;
                var s = peer.GetStream();
                s.Write(Encoding.ASCII.GetBytes(get + "GET / HTTP/1.1\r\n\r\n" + get));
                Expect(s, ok + "HTTP/1.1 400 Bad Request\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
                Check(s.ReadByte() == -1 && s.Error == SocketError.Success, "parse error closes");
            }
            using (var peer = new TcpClient("127.0.0.1", app.Port))
            {
                peer.ReceiveTimeout = 2500;
                var s = peer.GetStream();
                s.Write(Encoding.ASCII.GetBytes(get));
                Expect(s, ok);
                Check(s.ReadByte() == -1 && s.Error == SocketError.Success, "idle close without 408");
            }
            using (var peer = new TcpClient("127.0.0.1", app.Port))
            {
                peer.ReceiveTimeout = 2500;
                var s = peer.GetStream();
                s.Write(Encoding.ASCII.GetBytes(get));
                Expect(s, ok);
                app.Stop();
                Check(s.ReadByte() == -1 && s.Error == SocketError.Success, "stop wakes idle connection");
            }
        });
        await running;
    }

    static async Task Main(string[] args)
    {
        // docs:server
        using var app = WebApplication.Create();
        app.MapGet("/", () => "Hello!");
        app.MapGet("/hello/{name}", ctx =>
            Results.Text("Hello " + ctx.Request.RouteValues["name"]));
        app.MapPost("/echo", ctx => Results.Text(ctx.Request.ReadAsString()));
        // docs:end
        // docs:json
        app.MapPost("/items", ctx =>
        {
            Item item = ctx.Request.ReadFromJson(AppJson.Default.Item);
            item.Count++;
            return Results.Json(item, AppJson.Default.Item, statusCode: 201);
        });
        // docs:end
        if (args.Length != 0)
        {
            app.Run(int.Parse(args[0]));
            return;
        }
        app.MaxRequestBodySize = 64;
        app.MapGet("/hello/me", () => "literal");
        app.MapGet("/café/{a}/and/{b}", ctx =>
            ctx.Request.RouteValues["a"] + ctx.Request.RouteValues["b"]);
        app.MapGet("/search", ctx =>
        {
            ctx.Response.Headers["X-Result"] = "yes";
            return ctx.Request.Query["q"] + ctx.Request.Headers["X-Client"];
        });
        app.MapGet("/optional", ctx => Results.Text((ctx.Request.Query["q"] == null) + " " +
            (ctx.Request.Headers["X-Missing"] == null) + " " + (ctx.Request.RouteValues["id"] == null) + " " +
            (ctx.Response.Headers["X-Missing"] == null)));
        app.MapGet("/optional/text", ctx => Results.Text(ctx.Request.Query["q"]));
        app.MapGet("/optional/cookie", ctx => Results.Text(ctx.Request.Cookies["q"]));
        app.MapGet("/optional/string", ctx => ctx.Request.Query["q"]);
        app.MapGet("/repeated", ctx =>
        {
            var text = new StringBuilder().Append('[').Append(ctx.Request.Headers["X-A"]).Append("] ");
            foreach (var cookie in ctx.Request.Cookies)
                text.Append(cookie.Key).Append('=').Append(cookie.Value).Append(';');
            return Results.Text(text.ToString());
        });
        app.MapGet("/optional/header", ctx =>
        {
            ctx.Response.Headers["X-Copy"] = ctx.Request.Headers["X-Copy"];
            ctx.Response.Headers["X-Cleared"] = "1";
            ctx.Response.Headers["X-Cleared"] = null;
            return Results.Text(ctx.Response.Headers.Count.ToString());
        });
        app.MapPost("/message", ctx =>
            Results.Text(ctx.Request.ReadFromJson(AppJson.Default.Message).Text));
        app.MapGet("/slow", async ctx =>
        {
            await Task.Delay(2);
            long before = GC.GetTotalAllocatedBytes();
            IResult result = Results.Text("async");
            Check(GC.GetTotalAllocatedBytes() == before, "reply escaped the request scope");
            return result;
        });
        using var prices = new MemoryCache(new MemoryCacheOptions { CopyStrings = true });
        var tenMinutes = new MemoryCacheEntryOptions().SetAbsoluteExpiration(TimeSpan.FromMinutes(10));
        int misses = 0;
        app.MapGet("/price/{product}", ctx =>
        {
            string product = ctx.Request.RouteValues["product"];
            if (!prices.TryGetValue(product, out string text))
            {
                misses++;
                text = $"{product} costs {product.Length * 100}";
                prices.Set(product, text, tenMinutes);
            }
            else prices.Remove(product); // Evict before the server writes this hit.
            return Results.Text(text);
        });
        app.MapGet("/boom", () => Results.Text(Fail()));
        app.MapGet("/badheader", ctx =>
        {
            ctx.Response.Headers["X-Result"] = "private\r\nBad: header";
            return "bad";
        });
        app.Map("HEAD", "/meta", ctx => Results.Text("hé"));
        app.MapDelete("/items/{id}", ctx => Results.NoContent());
        Check(Catch.Run(() => app.MapGet("/hello/{id}", () => "duplicate")) is ArgumentException, "duplicate");
        Check(Catch.Run(() => app.MapGet("/null", (Func<string>)null)) is ArgumentNullException, "null handler");
        Task running = app.RunAsync(0);
        string url = "http://127.0.0.1:" + app.Port;
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        client.DefaultRequestHeaders.Add("X-Client", "!");
        // A partial request cannot monopolize the server.
        using (var partial = new TcpClient("127.0.0.1", app.Port))
        {
            partial.GetStream().Write("GET / HTTP/1.1\r\n"u8);
            Check(await client.GetStringAsync(url + "/") == "Hello!", "concurrent");
            partial.GetStream().Write("Host: localhost\r\n\r\n"u8);
        }
        Check(await client.GetStringAsync(url + "/HELLO/me/") == "literal", "literal priority");
        for (int i = 0; i < 3; i++)
            Check(await client.GetStringAsync(url + "/price/tea") == "tea costs 300", "cached response");
        Check(misses == 2, "cache survives a request and evicts on hit");
        Check(await client.GetStringAsync(url + "/hello/h%C3%A9") == "Hello hé", "route");
        Check(await client.GetStringAsync(url + "/hello/a%2Fb") == "Hello a%2Fb", "slash");
        Check(await client.GetStringAsync(url + "/CAF%C3%89/A/and/B/") == "AB", "Unicode literal and parameters");
        Check((int)(await client.GetAsync(url + "/hello//")).StatusCode == 404, "empty parameter");
        var query = await client.GetAsync(url + "/search?q=a+b%21");
        Check(query.Headers.Contains("x-result") && query.Content.ReadAsString() == "a b!!", "query");
        // A client decides what it sends: a value that isn't there reads as null, as in ASP.NET Core.
        Check(await client.GetStringAsync(url + "/optional") == "True True True True", "missing values");
        Check(await client.GetStringAsync(url + "/optional?Q=1") == "False True True True", "query name ignores case");
        // Sending one on must not stop the server. The answers are ASP.NET Core's.
        Check(await client.GetStringAsync(url + "/optional/text") == "", "missing query value as text");
        Check(await client.GetStringAsync(url + "/optional/cookie") == "", "missing cookie as text");
        Check((int)(await client.GetAsync(url + "/optional/string")).StatusCode == 500, "null from a string handler");
        Check(await client.GetStringAsync(url + "/optional/string?q=a") == "a", "string handler");
        var copied = await client.GetAsync(url + "/optional/header");
        Check(copied.Content.ReadAsString() == "0" && !copied.Headers.Contains("X-Copy") &&
            !copied.Headers.Contains("X-Cleared"), "null removes a header");
        string exact = new string('x', 64);
        var echo = await client.PostAsync(url + "/echo", new StringContent(exact));
        Check(echo.Content.ReadAsString() == exact, "body at limit");
        var json = await client.PostAsync(url + "/items", new StringContent("{\"Count\":1}"));
        Check((int)json.StatusCode == 201 && json.Content.ReadAsString() == "{\"Count\":2}", "json");
        Check((int)(await client.PostAsync(url + "/items", new StringContent("{"))).StatusCode == 400, "bad json");
        Check((int)(await client.DeleteAsync(url + "/items/1")).StatusCode == 204, "delete");
        Check((int)(await client.GetAsync(url + "/missing")).StatusCode == 404, "missing");
        await Task.Run(() => BadRequests(app.Port));
        await Task.Run(() => RepeatedHeaders(app.Port));
        Check(await client.GetStringAsync(url + "/slow") == "async", "recovery");
        app.Stop();
        await running;
        await CookiesAndMiddleware();
        TemporaryConfiguration();
        await Timeouts();
        await Streaming();
        await KeepAlive(false);
        await KeepAlive(true);
        await IdleConnections();
        await RequestAborts();
        Console.WriteLine("C# server passed");
    }

    static string Fail() => throw new Exception("private handler message");
}
