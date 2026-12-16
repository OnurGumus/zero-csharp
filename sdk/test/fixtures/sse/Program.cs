using System;
using System.Net.Http;
using System.Net.ServerSentEvents;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

static class Program
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Expect(NetworkStream stream, string expected)
    {
        var bytes = Encoding.UTF8.GetBytes(expected);
        var actual = new byte[bytes.Length];
        stream.ReadExactly(actual);
        Check(actual.AsSpan().SequenceEqual(bytes), "expected " + expected + " got " + Encoding.UTF8.GetString(actual));
    }

    static NetworkStream Open(TcpClient peer, string path, string extra = "")
    {
        peer.ReceiveTimeout = 4000;
        var stream = peer.GetStream();
        stream.Write(Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.1\r\nHost: localhost\r\n" + extra + "\r\n"));
        return stream;
    }

    static void Headers(NetworkStream stream)
    {
        Expect(stream, "HTTP/1.1 200 OK\r\nConnection: keep-alive\r\n");
        Expect(stream, "Cache-Control: no-cache,no-store\r\nPragma: no-cache\r\nContent-Encoding: identity\r\n");
        Expect(stream, "Content-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n");
    }

    static void Chunk(NetworkStream stream, string expected)
    {
        Expect(stream, Encoding.UTF8.GetByteCount(expected).ToString("x") + "\r\n" + expected + "\r\n");
    }

    static void Exercise(WebApplication app, Channel<SseItem<string>> live, string large)
    {
        int port = app.Port;
        Check(default(SseItem<string>).EventType == "message", "default type");
        Check(Catch.Run(() => new SseItem<string>("x", "a\nb")) is ArgumentException, "type newline");
        Check(Catch.Run(() => new SseItem<string>("x") { EventId = "a\rb" }) is ArgumentException, "id newline");
        Check(Catch.Run(() => new SseItem<string>("x") { ReconnectionInterval = TimeSpan.FromTicks(-1) })
            is ArgumentException, "negative retry");

        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/live");
            Headers(stream); // No item has been published yet.
            live.Writer.Write(new SseItem<string>("one\r\ntwo\rthree\nfour\n", "progress")
                { EventId = "42", ReconnectionInterval = TimeSpan.FromMilliseconds(1234) });
            Chunk(stream, "event: progress\ndata: one\ndata: two\ndata: three\ndata: four\ndata: \nid: 42\nretry: 1234\n\n");
            live.Writer.Write(new SseItem<string>("") { EventId = "", ReconnectionInterval = TimeSpan.Zero });
            Chunk(stream, "data: \nid: \nretry: 0\n\n");
            // The disconnect watch must leave a pipelined request intact.
            stream = Open(peer, "/resume", "Last-Event-ID: 42\r\n");
            live.Writer.Complete();
            Expect(stream, "0\r\n\r\n");
            Headers(stream);
            Chunk(stream, "event: resume\ndata: 42\n\n");
            Expect(stream, "0\r\n\r\n");
        }
        using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
        {
            string url = "http://127.0.0.1:" + port;
            Check(client.GetString(url + "/large") == "data: " + large + "\n\n", "split Unicode");
            Check(client.GetString(url + "/events") == "event: progress\ndata: ready\nid: 1\nretry: 1000\n\n", "named event");
            Check(client.GetString(url + "/empty") == "", "empty source");
        }

        // A failed source must neither end a chunked response normally
        // nor send an HTTP error after the successful headers.
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/fail");
            Headers(stream);
            Chunk(stream, "data: first\n\n");
            Check(stream.ReadByte() == -1 && stream.Error != SocketError.TimedOut, "failed source");
        }
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/events", "Connection: close\r\n");
            Expect(stream, "HTTP/1.1 200 OK\r\nConnection: close\r\n");
            Expect(stream, "Cache-Control: no-cache,no-store\r\nPragma: no-cache\r\nContent-Encoding: identity\r\n");
            Expect(stream, "Content-Type: text/event-stream\r\n\r\n");
            Expect(stream, "event: progress\ndata: ready\nid: 1\nretry: 1000\n\n");
            Check(stream.ReadByte() == -1 && stream.Error != SocketError.TimedOut, "close delimited");
        }

        // Only one worker. Dropping an idle stream must release it without
        // needing an event, and Stop must wake the next idle stream.
        using (var peer = new TcpClient("127.0.0.1", port))
            Headers(Open(peer, "/idle"));
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/idle");
            Headers(stream);
            app.Stop();
            Expect(stream, "0\r\n\r\n");
            Check(stream.ReadByte() == -1 && stream.Error != SocketError.TimedOut, "shutdown");
        }
    }

    static async Task Main(string[] args)
    {
        using var app = WebApplication.Create();
        // docs:sse
        app.MapGet("/events", () =>
        {
            var updates = Channel.CreateBounded<SseItem<string>>(1);
            updates.Writer.TryWrite(new SseItem<string>("ready", "progress")
            {
                EventId = "1",
                ReconnectionInterval = TimeSpan.FromSeconds(1)
            });
            updates.Writer.Complete();
            return Results.ServerSentEvents(updates.Reader.ReadAllAsync());
        });
        // docs:end
        var live = Channel.CreateBounded<SseItem<string>>(1);
        app.MapGet("/live", () => Results.ServerSentEvents(live.Reader.ReadAllAsync()));
        app.MapGet("/idle", () => Results.ServerSentEvents(Channel.CreateBounded<string>(1).Reader.ReadAllAsync()));
        app.MapGet("/resume", ctx =>
        {
            var source = Channel.CreateBounded<string>(1);
            source.Writer.TryWrite(ctx.Request.Headers["Last-Event-ID"]);
            source.Writer.Complete();
            return Results.ServerSentEvents(source.Reader.ReadAllAsync(), "resume");
        });
        string large = new string('x', 1362) + "🌕" + new string('界', 6000);
        app.MapGet("/large", () =>
        {
            var source = Channel.CreateBounded<string>(1);
            source.Writer.TryWrite(large);
            source.Writer.Complete();
            return Results.ServerSentEvents(source.Reader.ReadAllAsync());
        });
        app.MapGet("/fail", () =>
        {
            var source = Channel.CreateBounded<string>(1);
            source.Writer.TryWrite("first");
            source.Writer.Complete(new Exception("source failed"));
            return Results.ServerSentEvents(source.Reader.ReadAllAsync());
        });
        app.MapGet("/empty", () =>
        {
            var source = Channel.CreateBounded<string>(1);
            source.Writer.Complete();
            return Results.ServerSentEvents(source.Reader.ReadAllAsync());
        });
        if (args.Length > 0)
        {
            app.Run(int.Parse(args[0]));
            return;
        }
        app.MaxConcurrentRequests = 1;
        var running = app.RunAsync(0);
        await Task.Run(() => Exercise(app, live, large));
        await running;
        Console.WriteLine("Server-sent events passed");
    }
}
