using System;
using System.IO;
using System.Threading;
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

    static void Headers(NetworkStream stream, bool keepAlive = true)
    {
        Expect(stream, keepAlive ? "HTTP/1.1 200 OK\r\nConnection: keep-alive\r\n"
            : "HTTP/1.1 200 OK\r\nConnection: close\r\n");
        Expect(stream, "Cache-Control: no-cache,no-store\r\nPragma: no-cache\r\nContent-Encoding: identity\r\n");
        Expect(stream, keepAlive ? "Content-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n"
            : "Content-Type: text/event-stream\r\n\r\n");
    }

    static void Chunk(NetworkStream stream, string expected)
    {
        Expect(stream, Encoding.UTF8.GetByteCount(expected).ToString("x") + "\r\n" + expected + "\r\n");
    }

    sealed class Split(byte[] bytes) : MemoryStream(bytes, false)
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            base.Read(buffer, offset, Math.Min(1, count));
    }

    static void Parser()
    {
        const string text = "\uFEFF: comment\r\nid: 4\nretry: 00123\revent: update\n\n" +
            "id: bad\0id\r\nunknown: 1\ndata: 🌕\rdata:  界\r\r" +
            "retry: +4\nretry: 922337203685478\ndata\n\nevent:\nid:\ndata:\n\n" +
            "retry: 922337203685477\ndata: tail\n\ndata: incomplete\n";
        using var stream = new Split(Encoding.UTF8.GetBytes(text));
        var parser = SseParser.Create(stream);
        Check(parser.LastEventId == "" && parser.ReconnectionInterval == Timeout.InfiniteTimeSpan, "defaults");
        using var items = parser.Enumerate().GetEnumerator();
        Check(items.MoveNext() && items.Current.Data == "🌕\n 界" && items.Current.EventType == "update" &&
            items.Current.EventId == "4" && items.Current.ReconnectionInterval == TimeSpan.FromMilliseconds(123), "split fields");
        Check(items.MoveNext() && items.Current.Data == "" && items.Current.EventType == "message" &&
            items.Current.EventId == null && items.Current.ReconnectionInterval == null &&
            parser.LastEventId == "4" && parser.ReconnectionInterval == TimeSpan.FromMilliseconds(123), "persistent state");
        Check(items.MoveNext() && items.Current.EventType == "" && items.Current.EventId == "" &&
            parser.LastEventId == "", "clear id");
        Check(items.MoveNext() && items.Current.ReconnectionInterval == TimeSpan.MaxValue &&
            !items.MoveNext(), "last event");
        Check(Catch.Run(() => parser.Enumerate().GetEnumerator()) is InvalidOperationException, "single pass");
    }

    static readonly SseItemParser<int> s_size = static (type, bytes) =>
        type == "message" ? bytes.Length : -1;

    static void RepeatedEvents()
    {
        using var input = new MemoryStream();
        for (int i = 0; i < 10000; i++) input.Write("id: 7\ndata: 🌕\n\n"u8);
        input.Position = 0;
        var owner = Arena.Create();
        var scratch = Arena.Create();
        unsafe
        {
            // SAFETY: item strings expire after each iteration. Only the
            // reusable buffers and the parser outlive the item scope.
            using (owner.OpenObjectScope())
            {
                var parser = SseParser.Create(input, s_size);
                using var items = parser.Enumerate().GetEnumerator();
                nuint warm = 0;
                for (int i = 0; i < 10000; i++)
                {
                    using (scratch.OpenObjectScope())
                        Check(items.MoveNext() && items.Current.Data == 4 && items.Current.EventId == "7", "typed event");
                    if (i == 0) warm = owner.Used;
                }
                Check(owner.Used == warm && !items.MoveNext() && parser.LastEventId == "7", "reused event buffers");
            }
            scratch.Destroy();
            owner.Destroy();
        }
    }

    static async Task ReadEvents(string url)
    {
        // docs:sseclient
        using var client = new HttpClient();
        using var stream = await client.GetStreamAsync(url);
        var parser = SseParser.Create(stream);
        await foreach (var item in parser.EnumerateAsync())
            Console.WriteLine(item.EventType + " " + item.Data);
        // docs:end
        Check(parser.LastEventId == "1" && parser.ReconnectionInterval == TimeSpan.FromSeconds(1), "event state");
    }

    static async Task ReadWithCancellation(string url)
    {
        using var client = new HttpClient();
        using var stop = new CancellationTokenSource();
        using (var reply = client.Get(url + "/events", HttpCompletionOption.ResponseHeadersRead))
        {
            var reader = new SseReader(reply);
            var item = await reader.ReadAsync(stop.Token);
            Check(item.EventId == "1" && item.EventType == "progress" && item.Data == "ready", "text event");
            Check((await reader.ReadAsync(stop.Token)).Data == null, "reader EOF");
            Check(reader.ReconnectionInterval == TimeSpan.FromSeconds(1), "reader retry");
        }
        using var idle = client.Get(url + "/idle", HttpCompletionOption.ResponseHeadersRead);
        var pending = new SseReader(idle).ReadAsync(stop.Token).AsTask();
        await Task.Delay(10);
        stop.Cancel();
        Check(Catch.Run(() => pending.Wait()) is OperationCanceledException, "cancel idle reader");
    }

    static async Task Live(string url, Channel<string> feed, string large)
    {
        using var client = new HttpClient { MaxResponseContentBufferSize = 1 };
        using var stop = new CancellationTokenSource();
        using var stream = await client.GetStreamAsync(url + "/feed");
        var parser = SseParser.Create(stream);
        var items = parser.EnumerateAsync(stop.Token).GetAsyncEnumerator();
        var first = items.MoveNextAsync();
        Check(!first.IsCompleted, "waiting for first event");
        feed.Writer.Write("first\nsecond");
        Check(await first && items.Current.Data == "first\nsecond", "before EOF");
        feed.Writer.Write(large);
        Check(await items.MoveNextAsync() && items.Current.Data == large, "multiple HTTP chunks");
        var pending = items.MoveNextAsync().AsTask();
        await Task.Delay(10);
        stop.Cancel();
        Check(Catch.Run(() => pending.Wait()) is OperationCanceledException, "cancel idle feed");
        await items.DisposeAsync();
    }

    static void Exercise(WebApplication app, Channel<SseItem<string>> live, Channel<string> ignoring, string large)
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
            Task.Delay(20).Wait(); // let the watcher see the next request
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
            Headers(stream, keepAlive: false);
            Expect(stream, "event: progress\ndata: ready\nid: 1\nretry: 1000\n\n");
            Check(stream.ReadByte() == -1 && stream.Error != SocketError.TimedOut, "close delimited");
        }

        // At the read-ahead limit, end the idle stream and let the HTTP
        // parser reject the oversized request in the usual response order.
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            Headers(Open(peer, "/idle"));
            var stream = Open(peer, "/resume", "X-Pad: " + new string('a', 16384) + "\r\n");
            Expect(stream, "0\r\n\r\nHTTP/1.1 431 ");
        }

        // The watcher can already be peeking when the endpoint starts SSE.
        // Send an incomplete upload only after the response has started.
        // The next request needs the same single request permit.
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/idle", "Content-Length: 10\r\n");
            Headers(stream, keepAlive: false);
            stream.Write("x"u8);
            Task.Delay(20).Wait();
        }

        // An upload past the read-ahead limit doesn't end the feed.
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/ignore", "Content-Length: 40000\r\n");
            Headers(stream, keepAlive: false);
            stream.Write(new byte[40000]);
            Task.Delay(50).Wait();
            ignoring.Writer.Write("still here");
            Expect(stream, "data: still here\n\n");
            ignoring.Writer.Complete();
        }
        // The source can read the upload while the feed runs. The watcher
        // must neither take bytes from it nor write over them.
        foreach (string path in new[] { "/progress", "/early" })
        foreach (string body in new[] { "Content-Length: 40000\r\n", "Transfer-Encoding: chunked\r\n" })
        {
            using var peer = new TcpClient("127.0.0.1", port);
            var stream = Open(peer, path, body);
            Headers(stream, keepAlive: false);
            bool chunked = body[0] == 'T';
            var half = new byte[20000];
            for (int part = 1; part <= 2; part++)
            {
                for (int i = 0; i < half.Length; i++) half[i] = (byte)(i * part);
                Task.Delay(20).Wait(); // the reader is waiting by now
                if (chunked) stream.Write("4e20\r\n"u8);
                stream.Write(half.AsSpan(0, 7000));
                Task.Delay(5).Wait();
                stream.Write(half.AsSpan(7000));
                if (chunked) stream.Write("\r\n"u8);
                Expect(stream, "data: part " + part + "\n\n");
            }
            if (chunked) stream.Write("0\r\n\r\n"u8);
        }

        // A source that has read part of an upload and then waits still
        // notices that its client has gone, with and without unread data.
        foreach (string body in new[] { "Content-Length: 40000\r\n", "Transfer-Encoding: chunked\r\n" })
        foreach (int more in new[] { 0, 5000 })
        {
            using var peer = new TcpClient("127.0.0.1", port);
            var stream = Open(peer, "/partial", body);
            Headers(stream, keepAlive: false);
            if (body[0] == 'T') stream.Write("4e20\r\n"u8);
            stream.Write(new byte[2000]);
            Expect(stream, "data: some\n\n");
            if (more != 0) stream.Write(new byte[more]);
            Task.Delay(20).Wait();
        }

        // One long read, or one that failed, must not end the watch either.
        foreach (string path in new[] { "/whole", "/toolarge", "/stalled" })
        {
            using var peer = new TcpClient("127.0.0.1", port);
            var stream = Open(peer, path, "Transfer-Encoding: chunked\r\n");
            Headers(stream, keepAlive: false);
            if (path == "/whole") stream.Write("10\r\n0123456789abcdef\r\n"u8);
            else
            {
                stream.Write(path == "/stalled" ? "10\r\n"u8 : "7000000\r\n"u8);
                Expect(stream, "data: failed\n\n");
            }
            Task.Delay(20).Wait();
            stream.Write("10\r\n"u8);
            Task.Delay(20).Wait();
        }
        // What follows a refused chunk isn't the rest of the upload.
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/again", "Transfer-Encoding: chunked\r\n");
            stream.Write("7000000\r\n0\r\n\r\n"u8);
            Expect(stream, "HTTP/1.1 200 OK\r\nConnection: close\r\n");
        }
        // A read that frees part of a full pipe starts the watch again.
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/late", "Content-Length: 20000\r\n");
            stream.Write(new byte[20000]);
            Headers(stream, keepAlive: false);
            Expect(stream, "data: some\n\n");
            Task.Delay(20).Wait();
        }
        // The watch fills the pipe while the handler reads byte by byte.
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/bytes", "Content-Length: 100000\r\n");
            var bytes = new byte[100000];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)(i * 7);
            stream.Write(bytes);
            Expect(stream, "HTTP/1.1 200 OK\r\n");
        }

        // Only one worker. Dropping an idle stream must release it without
        // needing an event, and Stop must wake the next idle stream.
        using (var peer = new TcpClient("127.0.0.1", port))
            Headers(Open(peer, "/idle"));
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            Headers(Open(peer, "/idle"));
            Open(peer, "/resume", "Last-Event-ID: 42\r\n");
            Task.Delay(20).Wait();
        }
        using (var peer = new TcpClient("127.0.0.1", port))
        {
            var stream = Open(peer, "/idle");
            Headers(stream);
            app.Stop();
            Expect(stream, "0\r\n\r\n");
            Check(stream.ReadByte() == -1 && stream.Error != SocketError.TimedOut, "shutdown");
        }
    }

    // Reports each half of the upload from a fiber of its own. early: the
    // first read is already waiting when the feed starts.
    static IResult Progress(HttpContext context, bool early)
    {
        var events = Channel.CreateBounded<string>(1);
        var start = new TaskCompletionSource();
        var reader = Task.Run(async () =>
        {
            if (!early) await start.Task;
            var half = new byte[20000];
            for (int part = 1; part <= 2; part++)
            {
                context.Request.Body.ReadExactly(half);
                bool same = true;
                for (int i = 0; i < half.Length; i++) same &= half[i] == (byte)(i * part);
                await events.Writer.WriteAsync((same ? "part " : "damaged part ") + part);
            }
            events.Writer.Complete();
        });
        if (early) Task.Delay(10).Wait();
        else Task.Run(async () => { await Task.Delay(10); start.SetResult(); });
        return Results.ServerSentEvents(events.Reader.ReadAllAsync());
    }

    static IResult Partial(HttpContext context, int delay, int count)
    {
        var events = Channel.CreateBounded<string>(1);
        Task.Run(async () =>
        {
            await Task.Delay(delay); // the watch can fill the pipe first
            context.Request.Body.ReadExactly(new byte[count]);
            await events.Writer.WriteAsync("some");
        });
        return Results.ServerSentEvents(events.Reader.ReadAllAsync());
    }

    static IResult Failing(HttpContext context)
    {
        var events = Channel.CreateBounded<string>(1);
        Task.Run(async () =>
        {
            var error = Catch.Run(() => context.Request.Body.ReadByte());
            await events.Writer.WriteAsync(error == null ? "read" : "failed");
        });
        return Results.ServerSentEvents(events.Reader.ReadAllAsync());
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
        var feed = Channel.CreateBounded<string>(1);
        app.MapGet("/feed", () => Results.ServerSentEvents(feed.Reader.ReadAllAsync()));
        var live = Channel.CreateBounded<SseItem<string>>(1);
        app.MapGet("/live", () => Results.ServerSentEvents(live.Reader.ReadAllAsync()));
        var ignoring = Channel.CreateBounded<string>(1);
        app.MapGet("/ignore", () => Results.ServerSentEvents(ignoring.Reader.ReadAllAsync()));
        app.MapGet("/whole", ctx =>
        {
            Task.Run(() => Catch.Run(() => ctx.Request.ReadAsString()));
            return Results.ServerSentEvents(Channel.CreateBounded<string>(1).Reader.ReadAllAsync());
        });
        app.MapGet("/toolarge", ctx => Failing(ctx));
        app.MapGet("/stalled", ctx => Failing(ctx));
        app.MapGet("/again", ctx =>
        {
            Check(!ctx.RequestAborted.IsCancellationRequested, "watching");
            Check(Catch.Run(() => ctx.Request.Body.ReadByte()) != null, "too large");
            return Catch.Run(() => ctx.Request.ReadAsString()) != null ? Results.Ok() : Results.StatusCode(500);
        });
        app.MapGet("/bytes", ctx =>
        {
            Check(!ctx.RequestAborted.IsCancellationRequested, "watching");
            bool same = true;
            for (int i = 0; i < 100000; i++)
            {
                same &= ctx.Request.Body.ReadByte() == (byte)(i * 7);
                if (i % 5000 == 0) Task.Delay(1).Wait(); // the watch gets a turn
            }
            return same ? Results.Ok() : Results.StatusCode(500);
        });
        app.MapGet("/partial", ctx => Partial(ctx, 0, 1000));
        app.MapGet("/late", ctx => Partial(ctx, 50, 5000));
        app.MapGet("/progress", ctx => Progress(ctx, early: false));
        app.MapGet("/early", ctx => Progress(ctx, early: true));
        app.MapGet("/idle", ctx =>
        {
            Check(ctx.RequestAborted.CanBeCanceled, "shared disconnect watcher");
            return Results.ServerSentEvents(Channel.CreateBounded<string>(1).Reader.ReadAllAsync());
        });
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
        if (args.Length == 1 && args[0].StartsWith("http", StringComparison.Ordinal))
        {
            await ReadEvents(args[0]);
            return;
        }
        if (args.Length > 0)
        {
            app.Run(int.Parse(args[0]));
            return;
        }
        app.MaxConcurrentRequests = 1;
        app.StreamRequestBodies = true;
        app.IoTimeoutMilliseconds = 2000;
        var running = app.RunAsync(0);
        Parser();
        RepeatedEvents();
        string url = "http://127.0.0.1:" + app.Port;
        await ReadEvents(url + "/events");
        await ReadWithCancellation(url);
        await Live(url, feed, large);
        await Task.Run(() => Exercise(app, live, ignoring, large));
        await running;
        Console.WriteLine("Server-sent events passed");
    }
}
