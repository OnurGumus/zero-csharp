using System;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

static class Program
{
    const string Request = "GET /ws HTTP/1.1\r\nHost: localhost\r\nConnection: keep-alive, UpGrAdE\r\n" +
        "Upgrade: WebSocket\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n\r\n";
    const string Response = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
        "Sec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo=\r\n\r\n";

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static byte[] Frame(byte header, ReadOnlySpan<byte> data)
    {
        int start = data.Length < 126 ? 2 : data.Length < 65536 ? 4 : 10;
        var frame = new byte[start + 4 + data.Length];
        frame[0] = header;
        frame[1] = (byte)(128 | (start == 2 ? data.Length : start == 4 ? 126 : 127));
        for (int i = 2; i < start; i++)
            frame[i] = (byte)((long)data.Length >> (8 * (start - 1 - i)));
        for (int i = 0; i < 4; i++) frame[start + i] = (byte)(37 + i);
        for (int i = 0; i < data.Length; i++)
            frame[start + 4 + i] = (byte)(data[i] ^ frame[start + i % 4]);
        return frame;
    }

    static void Expect(NetworkStream stream, ReadOnlySpan<byte> expected)
    {
        byte[] actual = new byte[expected.Length];
        stream.ReadExactly(actual);
        Check(actual.AsSpan().SequenceEqual(expected), "unexpected response");
    }

    static NetworkStream Open(TcpClient client, byte[] first, string path = "/ws")
    {
        client.ReceiveTimeout = 5000;
        var stream = client.GetStream();
        var request = Request.Replace("/ws", path);
        var bytes = new byte[request.Length + first.Length];
        Encoding.ASCII.GetBytes(request.AsSpan(), bytes);
        first.AsSpan().CopyTo(bytes.AsSpan(request.Length));
        stream.Write(bytes);
        Expect(stream, Encoding.ASCII.GetBytes(Response));
        return stream;
    }

    static void Reject(int port, string request)
    {
        using var client = new TcpClient("127.0.0.1", port);
        client.ReceiveTimeout = 5000;
        using var stream = client.GetStream();
        stream.Write(Encoding.ASCII.GetBytes(request));
        Expect(stream, "HTTP/1.1 400 "u8);
    }

    static void Invalid(int port, byte[] first, byte code = 2)
    {
        using var client = new TcpClient("127.0.0.1", port);
        using var stream = Open(client, first);
        Expect(stream, [0x88, 2, 3, (byte)(232 + code)]);
        Check(stream.ReadByte() == -1, "error after upgrade must close TCP");
    }

    static void Protocols(int port)
    {
        const string name = "Sec-WebSocket-Protocol: ";
        string required = Request.Replace("/ws", "/required");
        foreach (string malformed in new[] { "", "alpha,", "alpha, ,beta", "bad name", "alpha,alpha", "a/b" })
            Reject(port, Request.Replace("Host:", name + malformed + "\r\nHost:"));
        Reject(port, required);
        Reject(port, required.Replace("Host:", name + "ECHO.V1\r\nHost:"));
        Reject(port, required.Replace("Host:", name + "echo.v10\r\nHost:"));

        using var peer = new TcpClient("127.0.0.1", port);
        peer.ReceiveTimeout = 5000;
        var stream = peer.GetStream();
        stream.Write(Encoding.ASCII.GetBytes(required.Replace("Host:", name +
            "echo.v3 ,\techo.v2\r\nsec-websocket-protocol: echo.v1\r\nHost:")));
        Expect(stream, Encoding.ASCII.GetBytes(Response.Replace("\r\n\r\n", "\r\n" + name + "echo.v1\r\n\r\n")));
        stream.Write(Frame(0x88, []));
        Expect(stream, [0x88, 0]);
    }

    static void Exercise(int port)
    {
        Protocols(port);
        Reject(port, Request.Replace("HTTP/1.1", "HTTP/1.0"));
        Reject(port, Request.Replace("13", "12"));
        Reject(port, Request.Replace("UpGrAdE", "xupgrade"));
        Reject(port, Request.Replace("dGhl", "!!!!"));
        Reject(port, Request.Replace("Host:", "Content-Length: 1\r\nHost:") + "x");

        using (var client = new TcpClient("127.0.0.1", port))
        using (var stream = Open(client, Frame(1, [0xe2])))
        {
            Expect(stream, [1, 1, 0xe2]);
            stream.Write(Frame(0x89, "hi"u8));
            Expect(stream, [0x8a, 2, 104, 105]);
            stream.Write(Frame(0x8a, "ignored"u8));
            stream.Write(Frame(0x80, [0x82, 0xac]));
            Expect(stream, [0x80, 2, 0x82, 0xac]);
            stream.Write(Frame(0x82, []));
            Expect(stream, [0x82, 0]);
            stream.Write(Frame(0x88, [3, 232, 65]));
            Expect(stream, [0x88, 3, 3, 232, 65]);
            Check(stream.ReadByte() == -1, "unexpected HTTP response after close");
        }

        // Two maximum pings straddle the read-ahead boundary. Deliver the
        // last mask byte of the following data frame after both replies.
        using (var client = new TcpClient("127.0.0.1", port))
        {
            byte[] body = new byte[125];
            for (int i = 0; i < body.Length; i++) body[i] = (byte)i;
            var ping = Frame(0x89, body);
            var data = Frame(0x82, [42]);
            var first = new byte[2 * ping.Length + 5];
            ping.AsSpan().CopyTo(first);
            ping.AsSpan().CopyTo(first.AsSpan(ping.Length));
            data.AsSpan(0, 5).CopyTo(first.AsSpan(2 * ping.Length));
            using var stream = Open(client, first);
            for (int i = 0; i < 2; i++)
            {
                Expect(stream, [0x8a, 125]);
                Expect(stream, body);
            }
            stream.Write(data.AsSpan(5));
            Expect(stream, [0x82, 1, 42]);
            stream.Write(Frame(0x88, []));
            Expect(stream, [0x88, 0]);
        }

        foreach (int length in new[] { 125, 126, 255, 256, 257, 65535, 65536 })
        {
            var data = new byte[length];
            for (int i = 0; i < length; i++) data[i] = (byte)i;
            using var client = new TcpClient("127.0.0.1", port);
            using var stream = Open(client, Frame(0x82, data));
            int offset = 0;
            bool last;
            do
            {
                int header = stream.ReadByte();
                last = (header & 128) != 0;
                Check((header & 127) == (offset == 0 ? 2 : 0), "binary continuation");
                int count = stream.ReadByte();
                if (count == 126) count = stream.ReadByte() * 256 + stream.ReadByte();
                Check(count > 0 && count <= 1023, "receive buffer");
                Expect(stream, data.AsSpan(offset, count));
                offset += count;
            } while (!last);
            Check(offset == length, "binary length");
            stream.Write(Frame(0x88, []));
            Expect(stream, [0x88, 0]);
        }

        using (var client = new TcpClient("127.0.0.1", port))
        using (var stream = client.GetStream())
        {
            client.ReceiveTimeout = 5000;
            stream.Write(Encoding.ASCII.GetBytes(Request.Replace("/ws", "/push")));
            Expect(stream, Encoding.ASCII.GetBytes(Response));
            Expect(stream, [0x82, 127, 0, 0, 0, 0, 0, 1, 0, 0]);
            Expect(stream, new byte[65536]);
            Expect(stream, [0x88, 5, 3, 232, 98, 121, 101]);
            stream.Write(Frame(0x88, [3, 232]));
            Check(stream.ReadByte() == -1, "server initiated close");
        }

        Invalid(port, [0x81, 0]); // unmasked
        Invalid(port, [0xc1, 128]); // RSV1
        Invalid(port, [0x80, 128]); // unexpected continuation
        Invalid(port, [9, 128]); // fragmented ping
        Invalid(port, [0x89, 254]); // long ping
        Invalid(port, [0x82, 254, 0, 125]); // nonminimal
        Invalid(port, [0x82, 255, 128, 0, 0, 0, 0, 0, 0, 0]);
        Invalid(port, Frame(0x88, [1]));
        Invalid(port, Frame(0x88, [3, 237])); // reserved 1005
        Invalid(port, Frame(0x88, [3, 232, 0xff]), 7);
        Invalid(port, Frame(0x81, [0xed, 0xa0, 0x80]), 7);
        Invalid(port, Frame(0x81, [0xf0, 0x90]), 7);
        // Invalid before either scalar or message is complete.
        Invalid(port, Frame(1, [0xed, 0xa0]), 7);
        Invalid(port, Frame(1, [0xf4, 0x90]), 7);

        using (var client = new TcpClient("127.0.0.1", port))
        using (var stream = Open(client, [], "/duplex"))
        {
            Expect(stream, [0x81, 1, 65]); // the receive is still waiting
            stream.Write(Frame(0x89, [66]));
            Expect(stream, [0x8a, 1, 66]);
            stream.Write(Frame(0x82, [67]));
            Expect(stream, [0x82, 1, 67]);
            stream.Write(Frame(0x88, []));
            Expect(stream, [0x88, 0]);
        }

        // Keep the receive pending while the response fills the send buffer.
        // A pong must follow the complete binary frame, never split it.
        using (var client = new TcpClient("127.0.0.1", port))
        using (var stream = Open(client, [], "/large"))
        {
            stream.Write(Frame(0x89, [42]));
            Expect(stream, [0x82, 127, 0, 0, 0, 0, 0, 128, 0, 0]);
            byte[] block = new byte[8192];
            for (int i = 0; i < 1024; i++)
            {
                stream.ReadExactly(block);
                foreach (byte b in block) Check(b == 0, "interleaved frame");
            }
            Expect(stream, [0x8a, 1, 42]);
            stream.Write(Frame(0x88, []));
            Expect(stream, [0x88, 0]);
        }

        using (var client = new TcpClient("127.0.0.1", port))
        using (var stream = Open(client, [], "/slow-heartbeat"))
        {
            // Hold the data frame across two ticks, then drain it. A pong
            // sent after the queued ping must still count as on time.
            Task.Delay(550).Wait();
            Expect(stream, [0x82, 127, 0, 0, 0, 0, 0, 128, 0, 0]);
            var block = new byte[65536];
            for (int i = 0; i < 128; i++) stream.ReadExactly(block);
            Expect(stream, [0x89, 4, 0, 0, 0, 1]);
            stream.Write(Frame(0x8a, [0, 0, 0, 1]));
            Expect(stream, [0x89, 4, 0, 0, 0, 2]);
            stream.Write(Frame(0x88, []));
            Expect(stream, [0x88, 0]);
        }
        using (var client = new TcpClient("127.0.0.1", port))
        using (var stream = Open(client, [], "/heartbeat"))
        {
            Expect(stream, [0x89, 4, 0, 0, 0, 1]);
            stream.Write(Frame(0x8a, [0, 0, 0, 1]));
            Expect(stream, [0x89, 4, 0, 0, 0, 2]);
            // A stale pong cannot satisfy the second ping.
            stream.Write(Frame(0x8a, [0, 0, 0, 1]));
            Check(stream.ReadByte() == -1 && stream.Error != SocketError.TimedOut, "missed heartbeat");
        }
        using (var client = new TcpClient("127.0.0.1", port))
        using (var stream = Open(client, [], "/abort"))
            Check(stream.ReadByte() == -1 && stream.Error != SocketError.TimedOut, "aborted socket");
        using (var client = new TcpClient("127.0.0.1", port))
        using (var stream = Open(client, [], "/cancel"))
            Check(stream.ReadByte() == -1 && stream.Error != SocketError.TimedOut, "canceled receive");
    }

    static void RepeatedSends(string url)
    {
        var owner = Arena.Create();
        var message = Arena.Create();
        unsafe
        {
            // SAFETY: join each send before releasing its message scope.
            // The socket and its reusable buffers outlive all four scopes.
            using (owner.OpenObjectScope())
            {
                using var client = new ClientWebSocket();
                client.ConnectAsync(url).Wait();
                var data = new byte[8 * 1024 * 1024];
                nuint warm = 0;
                int blocked = 0;
                for (int i = 0; i < 4; i++)
                {
                    using (message.OpenObjectScope())
                    {
                        var send = client.SendAsync(data, WebSocketMessageType.Binary, true);
                        if (!send.IsCompleted) blocked++;
                        send.GetAwaiter().GetResult();
                    }
                    if (i == 0) warm = owner.Used;
                }
                Check(blocked > 1, "expected repeated backpressure");
                Check(owner.Used == warm, "scoped sends retained socket memory");
            }
            message.Destroy();
            owner.Destroy();
        }
    }

    static async Task Client(string url)
    {
        // docs:wsclient
        using var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("echo.v2");
        socket.Options.AddSubProtocol("echo.v1");
        await socket.ConnectAsync(url);
        if (socket.SubProtocol == null)
            throw new Exception("No echo protocol selected.");
        byte[] message = Encoding.UTF8.GetBytes("hello");
        await socket.SendAsync(message, WebSocketMessageType.Text, true);
        var buffer = new byte[128];
        int used = 0;
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(used));
            if (part.MessageType != WebSocketMessageType.Text)
                throw new Exception("Expected a text reply.");
            used += part.Count;
            if (part.EndOfMessage) break;
            if (used == buffer.Length) throw new Exception("Reply too long.");
        }
        string reply = Encoding.UTF8.GetString(buffer.AsSpan(0, used));
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye");
        // docs:end
        Check(socket.SubProtocol == "echo.v1", "selected second offer");
        Check(reply == "hello" && socket.State == WebSocketState.Closed, "client echo");
        Check(socket.CloseStatusDescription == "bye", "client close");
    }

    static async Task FailedUpgrade()
    {
        using var app = WebApplication.Create();
        using var peer = new TcpClient();
        var result = new TaskCompletionSource<bool>();
        app.MapGet("/ws", ctx =>
        {
            var aborted = ctx.RequestAborted;
            // Reset on this fiber so the HTTP watcher cannot run before
            // AcceptWebSocketAsync cancels it to take over the socket.
            peer.Close();
            var error = Catch.Run(() => ctx.WebSockets.AcceptWebSocketAsync());
            result.SetResult((error is System.IO.IOException or SocketException) &&
                aborted.IsCancellationRequested);
            return Results.Ok();
        });
        var running = app.RunAsync(0);
        peer.Connect("127.0.0.1", app.Port);
        peer.Client.LingerState = new LingerOption(true, 0);
        peer.GetStream().Write(Encoding.ASCII.GetBytes(Request));
        using var timeout = new CancellationTokenSource(5000);
        Check(await result.Task.WaitAsync(timeout.Token), "failed upgrade must cancel RequestAborted");
        app.Stop();
        await running;
    }

    static async Task Main(string[] args)
    {
        using var app = WebApplication.Create();
        app.MapGet("/cookie", async ctx =>
        {
            if (ctx.Request.Cookies["tag"] != "original") return Results.BadRequest();
            ctx.Response.Cookies.Append("tag", "updated");
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await socket.ReceiveAsync(new byte[1]);
            return Results.Ok();
        });
        // docs:websocket
        app.MapGet("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest();
            var offers = ctx.WebSockets.WebSocketRequestedProtocols;
            string selected = offers.Contains("echo.v1") ? "echo.v1" : null;
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync(selected);
            var buffer = new byte[1023];
            while (true)
            {
                var part = await socket.ReceiveAsync(buffer);
                if (part.MessageType == WebSocketMessageType.Close) break;
                await socket.SendAsync(buffer.AsMemory(0, part.Count),
                    part.MessageType, part.EndOfMessage);
            }
            return Results.Ok();
        });
        // docs:end
        app.MapGet("/required", async ctx =>
        {
            var offers = ctx.WebSockets.WebSocketRequestedProtocols;
            if (offers.Count > 0) offers[0] = "echo.v1"; // cannot change what was offered
            Check(Catch.Run(() => ctx.WebSockets.AcceptWebSocketAsync("bad\r\nname")) is ArgumentException,
                "invalid selection");
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync("echo.v1", 1000);
            Check(socket.SubProtocol == "echo.v1", "server subprotocol");
            var requested = ctx.WebSockets.WebSocketRequestedProtocols;
            Check(requested.Count == 3 && requested[0] == "echo.v3" && requested[1] == "echo.v2"
                && requested[2] == "echo.v1", "offer order");
            await socket.ReceiveAsync(new byte[8]);
            return Results.Ok();
        });
        app.MapGet("/push", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await socket.SendAsync(new byte[65536], WebSocketMessageType.Binary, true);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye");
            return Results.Ok();
        });
        bool abortedBeforeRead = false;
        app.MapGet("/abort", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            socket.Abort();
            abortedBeforeRead = ctx.RequestAborted.IsCancellationRequested;
            return Results.Ok();
        });
        bool canceled = false;
        app.MapGet("/cancel", async ctx =>
        {
            var aborted = ctx.RequestAborted;
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            using var source = new CancellationTokenSource();
            var receive = socket.ReceiveAsync(new byte[1], source.Token).AsTask();
            await Task.Delay(15);
            source.Cancel();
            await ((Task)receive).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            canceled = receive.IsCanceled && socket.State == WebSocketState.Aborted && aborted.IsCancellationRequested;
            return Results.Ok();
        });
        app.MapGet("/duplex", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            var bytes = new byte[16];
            var pending = socket.ReceiveAsync(bytes);
            Check(!pending.IsCompleted, "receive returned early");
            Check(Catch.Run(() => socket.ReceiveAsync(bytes)) is InvalidOperationException, "two readers");
            await socket.SendAsync(new byte[] { 65 }, WebSocketMessageType.Text, true);
            var read = await pending;
            await socket.SendAsync(bytes.AsMemory(0, read.Count), read.MessageType, read.EndOfMessage);
            await socket.ReceiveAsync(bytes);
            return Results.Ok();
        });
        app.MapGet("/drain", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            var block = new byte[65536];
            for (int i = 0; i < 4; i++)
            {
                await Task.Delay(10);
                while (!(await socket.ReceiveAsync(block)).EndOfMessage) { }
            }
            return Results.Ok();
        });
        var closeResult = new TaskCompletionSource<string>();
        app.MapGet("/cancel-close", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            using var source = new CancellationTokenSource();
            // Winsock may accept an entire large write. Keep sending small
            // frames until one actually has to wait for the peer to read.
            var block = new byte[65536];
            var send = socket.SendAsync(block, WebSocketMessageType.Binary, true);
            for (int i = 1; i < 512 && send.IsCompletedSuccessfully; i++)
                send = socket.SendAsync(block, WebSocketMessageType.Binary, true);
            if (send.IsCompleted)
            {
                closeResult.SetResult("could not queue a send");
                return Results.Ok();
            }
            var pending = send.AsTask();
            var close = socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, source.Token);
            bool queued = !pending.IsCompleted && !close.IsCompleted;
            source.Cancel();
            await close.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await pending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            closeResult.SetResult(!queued ? "close did not wait for the sender" :
                !close.IsCanceled ? "queued close ignored cancellation" :
                !pending.IsFaulted ? "blocked send did not fault" :
                socket.State != WebSocketState.Aborted ? "socket was not aborted" : null);
            return Results.Ok();
        });
        app.MapGet("/large", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            var read = socket.ReceiveAsync(new byte[1]);
            var large = new byte[8 * 1024 * 1024];
            var sent = socket.SendAsync(large, WebSocketMessageType.Binary, true);
            if (!sent.IsCompleted)
                Check(Catch.Run(() => socket.SendAsync(large, WebSocketMessageType.Binary, true))
                    is InvalidOperationException, "two writers");
            await sent;
            await read;
            return Results.Ok();
        });
        app.MapGet("/slow-heartbeat", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync(200);
            var pending = socket.ReceiveAsync(new byte[8]);
            await socket.SendAsync(new byte[8 * 1024 * 1024], WebSocketMessageType.Binary, true);
            await pending;
            return Results.Ok();
        });
        app.MapGet("/heartbeat", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync(200);
            await socket.ReceiveAsync(new byte[8]);
            return Results.Ok();
        });
        if (args.Length > 0)
        {
            app.Run(int.Parse(args[0]));
            return;
        }
        await FailedUpgrade();
        app.MaxConcurrentRequests = 80;
        var running = app.RunAsync(0);
        await Client("ws://127.0.0.1:" + app.Port + "/ws?q=a%20b");
        // The same server by its IPv4 address written as an IPv6 one.
        using (var both = new System.Net.Sockets.TcpClient())
            if (both.Client.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
                await Client("ws://[::ffff:127.0.0.1]:" + app.Port + "/ws?q=a%20b");
        using (var socket = new ClientWebSocket())
        {
            string url = "http://127.0.0.1:" + app.Port;
            var jar = new System.Net.CookieContainer();
            jar.SetCookies(new Uri(url), "tag=original; Path=/");
            socket.Options.Cookies = jar;
            await socket.ConnectAsync(new Uri("ws://127.0.0.1:" + app.Port + "/cookie"));
            Check(jar.GetCookieHeader(new Uri(url)) == "tag=updated", "upgrade cookies");
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null);
        }
        using (var pushed = new ClientWebSocket())
        {
            pushed.Options.AddSubProtocol("optional");
            await pushed.ConnectAsync("ws://127.0.0.1:" + app.Port + "/push");
            Check(pushed.SubProtocol == null, "server declined");
            var block = new byte[8192];
            int total = 0;
            while (true)
            {
                var part = await pushed.ReceiveAsync(block);
                if (part.MessageType == WebSocketMessageType.Close) break;
                total += part.Count;
            }
            Check(total == 65536 && pushed.State == WebSocketState.CloseReceived, "server close");
            await pushed.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "ack");
            Check(pushed.State == WebSocketState.Closed, "client close reply");
        }
        await Task.Run(() => RepeatedSends("ws://127.0.0.1:" + app.Port + "/drain"));
        await Task.Run(() => Exercise(app.Port));
        await Task.Run(() =>
        {
            // Leave the peer's receive buffer full until cancellation wins.
            using (var peer = new TcpClient("127.0.0.1", app.Port))
            {
                Open(peer, [], "/cancel-close");
                using var timeout = new CancellationTokenSource(5000);
                string error = closeResult.Task.WaitAsync(timeout.Token).Result;
                Check(error == null, error);
            }
            var clients = new TcpClient[70];
            for (int i = 0; i < clients.Length; i++)
            {
                clients[i] = new TcpClient("127.0.0.1", app.Port);
                Open(clients[i], []);
            }
            Check(abortedBeforeRead, "RequestAborted first read after abort");
            Check(canceled, "receive task was not canceled");
            app.Stop();
            for (int i = 0; i < clients.Length; i++)
            {
                var stream = clients[i].GetStream();
                Expect(stream, [0x88, 2, 3, 233]); // 1001 going away
                if (i != 0) stream.Write(Frame(0x88, [3, 233]));
            }
            // One silent peer must not hold up server shutdown.
            var silent = clients[0].GetStream();
            Check(silent.ReadByte() == -1 && silent.Error != SocketError.TimedOut, "shutdown deadline");
            foreach (var client in clients) client.Dispose();
        });
        await running;
        Console.WriteLine("WebSocket server passed");
    }
}
