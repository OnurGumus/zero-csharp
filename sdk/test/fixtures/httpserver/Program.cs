using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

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

static class Program
{
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    static void Raw(int port, string request, string status, string next = null)
    {
        using var peer = new TcpClient("127.0.0.1", port);
        peer.ReceiveTimeout = 5000;
        using var stream = peer.GetStream();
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
        Check(response.StartsWith("HTTP/1.1 " + status + " ", StringComparison.Ordinal), status);
        Check(response.Contains("Connection: close\r\n"), "close");
        if (request.EndsWith("abcde", StringComparison.Ordinal))
            Check(response.EndsWith("\r\n\r\nabc", StringComparison.Ordinal), "body limited to declared length");
        if (status == "405") Check(response.Contains("Allow: GET\r\n"), "allow");
        if (status == "500") Check(!response.Contains("private"), "error detail");
        if (request.StartsWith("HEAD ", StringComparison.Ordinal))
            Check(response.Contains("Content-Length: 3\r\n") && response.EndsWith("\r\n\r\n", StringComparison.Ordinal), "HEAD");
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
        Raw(port, post + "Content-Length: 99999999999999999\r\n\r\n", "413");
        Raw(port, post + "Content-Length: 65\r\n\r\n", "413");
        Raw(port, post + "Content-Length: 3\r\n\r\nab", "400");
        Raw(port, post + "Expect: 100-continue\r\n\r\n", "417");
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
            Raw(app.Port, "POST / HTTP/1.0\r\nContent-Length: 3\r\n\r\na", "408");
            Raw(app.Port, "GET / HTTP/1.1\r\n", "408", "Host: localhost\r\n");
            Raw(app.Port, "POST / HTTP/1.0\r\nContent-Length: 3\r\n\r\na", "408", "b");
            Raw(app.Port, "POST / HTTP/1.0\r\n", "408", "Content-Length: 3\r\n\r\na");
            Raw(app.Port, "GET / HTTP/1.0\r\n\r\n", "200");
        });
        app.Stop();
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
        Check(await client.GetStringAsync(url + "/hello/h%C3%A9") == "Hello hé", "route");
        Check(await client.GetStringAsync(url + "/hello/a%2Fb") == "Hello a%2Fb", "slash");
        Check(await client.GetStringAsync(url + "/CAF%C3%89/A/and/B/") == "AB", "Unicode literal and parameters");
        Check((int)(await client.GetAsync(url + "/hello//")).StatusCode == 404, "empty parameter");
        var query = await client.GetAsync(url + "/search?q=a+b%21");
        Check(query.Headers.Contains("x-result") && query.Content.ReadAsString() == "a b!!", "query");
        string exact = new string('x', 64);
        var echo = await client.PostAsync(url + "/echo", new StringContent(exact));
        Check(echo.Content.ReadAsString() == exact, "body at limit");
        var json = await client.PostAsync(url + "/items", new StringContent("{\"Count\":1}"));
        Check((int)json.StatusCode == 201 && json.Content.ReadAsString() == "{\"Count\":2}", "json");
        Check((int)(await client.PostAsync(url + "/items", new StringContent("{"))).StatusCode == 400, "bad json");
        Check((int)(await client.DeleteAsync(url + "/items/1")).StatusCode == 204, "delete");
        Check((int)(await client.GetAsync(url + "/missing")).StatusCode == 404, "missing");
        await Task.Run(() => BadRequests(app.Port));
        Check(await client.GetStringAsync(url + "/slow") == "async", "recovery");
        app.Stop();
        await running;
        TemporaryConfiguration();
        await Timeouts();
        Console.WriteLine("C# server passed");
    }

    static string Fail() => throw new Exception("private handler message");
}
