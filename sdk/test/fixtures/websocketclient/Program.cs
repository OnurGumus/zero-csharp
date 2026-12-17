using System;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Offer(ClientWebSocket socket)
    {
        var arena = Arena.Create();
        unsafe
        {
            // SAFETY: Options and both strings must belong to the client.
            using (arena.OpenObjectScope())
            {
                socket.Options.AddSubProtocol(new string("echo.v2".AsSpan()));
                socket.Options.AddSubProtocol(new string("echo.v1".AsSpan()));
            }
            arena.Destroy();
        }
    }

    static async Task Exchange(string url, bool negotiate)
    {
        using var socket = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(15000);
        var token = timeout.Token;
        if (negotiate) Offer(socket);
        await socket.ConnectAsync(url, token);
        Check(socket.SubProtocol == (negotiate ? "echo.v1" : null), "negotiated name");
        Check(socket.State == WebSocketState.Open, "open");
        var buffer = new byte[777];
        var pending = socket.ReceiveAsync(buffer, token);
        byte[] data = new byte[65536];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)i;
        await socket.SendAsync(data, WebSocketMessageType.Binary, true, token);
        int offset = 0;
        while (true)
        {
            var part = await pending;
            Check(part.MessageType == WebSocketMessageType.Binary &&
                buffer.AsSpan(0, part.Count).SequenceEqual(data.AsSpan(offset, part.Count)), "binary echo");
            offset += part.Count;
            if (part.EndOfMessage) break;
            pending = socket.ReceiveAsync(buffer, token);
        }
        Check(offset == data.Length, "binary length");
        for (int i = 0; i < data.Length; i++) Check(data[i] == (byte)i, "input changed");
        await socket.SendAsync(new byte[] { 0xe2 }, WebSocketMessageType.Text, false, token);
        await socket.SendAsync(new byte[] { 0x82, 0xac }, WebSocketMessageType.Text, true, token);
        offset = 0;
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer, token);
            Check(part.MessageType == WebSocketMessageType.Text &&
                buffer.AsSpan(0, part.Count).SequenceEqual("€"u8.Slice(offset, part.Count)), "text echo");
            offset += part.Count;
            if (part.EndOfMessage) break;
        }
        Check(offset == 3, "text length");
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", token);
        Check(socket.State == WebSocketState.Closed && socket.CloseStatusDescription == "bye", "close");
    }

    static void CancelHostLookup(int port)
    {
        var arena = Arena.Create();
        unsafe
        {
            // SAFETY: the connection task is joined before releasing the
            // client, even when the resolver thread has not returned.
            using (arena.OpenObjectScope())
            {
                using var socket = new ClientWebSocket();
                using var source = new CancellationTokenSource();
                var attempt = socket.ConnectAsync("ws://localhost:" + port + "/ws", source.Token);
                Fiber.Yield(); // let the handshake start resolving the name
                source.Cancel();
                attempt.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
                Check(attempt.IsCanceled && socket.State == WebSocketState.Closed, "cancel hostname");
            }
            arena.Destroy();
        }
    }

    static async Task Main(string[] args)
    {
        if (args.Length == 2 && args[1] == "duplex")
        {
            using var socket = new ClientWebSocket();
            using var deadline = new CancellationTokenSource(15000);
            await socket.ConnectAsync(args[0], deadline.Token);
            // Both peers start by writing more than the socket can buffer.
            const int size = 8 * 1024 * 1024;
            var send = socket.SendAsync(new byte[size], WebSocketMessageType.Binary, true, deadline.Token);
            Check(!send.IsCompleted, "TLS send blocked the caller");
            var block = new byte[65536];
            int total = 0;
            while (true)
            {
                var part = await socket.ReceiveAsync(block, deadline.Token);
                Check(part.MessageType == WebSocketMessageType.Binary, "duplex type");
                total += part.Count;
                if (part.EndOfMessage) break;
            }
            Check(total == size, "duplex length");
            await send;
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, deadline.Token);
            Console.WriteLine("TLS duplex passed");
            return;
        }
        if (args.Length == 2 && args[1] == "reject")
        {
            using var socket = new ClientWebSocket();
            Offer(socket);
            var task = socket.ConnectAsync(args[0]);
            await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Check(task.Exception is WebSocketException && socket.State == WebSocketState.Closed &&
                socket.SubProtocol == null, "invalid protocol response");
            Console.WriteLine("Selection rejected");
            return;
        }
        if (args.Length == 2 && args[1] == "masked")
        {
            using var socket = new ClientWebSocket();
            await socket.ConnectAsync(args[0]);
            var result = socket.ReceiveAsync(new byte[8]).AsTask();
            await ((Task)result).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Check(result.IsFaulted && socket.State == WebSocketState.Aborted, "masked server frame");
            Console.WriteLine("Server masking check passed");
            return;
        }
        if (args.Length > 0)
        {
            await Exchange(args[0], args.Length == 2 && args[1] == "protocol");
            Console.WriteLine("WebSocket exchange passed");
            return;
        }
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var url = "ws://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/ws";
        using var rejected = new ClientWebSocket();
        Check(rejected.State == WebSocketState.None && rejected.SubProtocol == null, "initial");
        var options = rejected.Options;
        Check(Catch.Run(() => options.AddSubProtocol(null)) is ArgumentNullException, "null name");
        foreach (var name in new[] { "", " ", "a b", "a,b", "x:y", "x\r\ny", "a/b", "🌕" })
            Check(Catch.Run(() => options.AddSubProtocol(name)) is ArgumentException, "invalid name");
        options.AddSubProtocol("echo.v1");
        Check(Catch.Run(() => options.AddSubProtocol("ECHO.V1")) is ArgumentException, "duplicate");
        options.AddSubProtocol("!#$%&'*+-.^_`|~");
        Check(Catch.Run(() => rejected.ConnectAsync("http://localhost/")) is ArgumentException, "scheme");
        var connecting = rejected.ConnectAsync(url);
        Check(rejected.State == WebSocketState.Connecting, "connecting");
        Check(Catch.Run(() => options.AddSubProtocol("late")) is InvalidOperationException, "frozen");
        Check(Catch.Run(() => rejected.ConnectAsync(url)) is InvalidOperationException, "second connect");
        using (var peer = await listener.AcceptTcpClientAsync())
        {
            var stream = peer.GetStream();
            stream.Read(new byte[1024]);
            stream.Write("HTTP/1.1 101 Switching Protocols\r\nConnection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Accept: wrong\r\n\r\n"u8);
            await connecting.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Check(connecting.Exception is WebSocketException && rejected.State == WebSocketState.Closed, "bad accept");
        }
        using var source = new CancellationTokenSource();
        using var canceled = new ClientWebSocket();
        var attempt = canceled.ConnectAsync(url, source.Token);
        using (var peer = await listener.AcceptTcpClientAsync())
        {
            peer.GetStream().Read(new byte[1024]);
            source.Cancel();
            await attempt.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Check(attempt.IsCanceled && canceled.State == WebSocketState.Closed, "canceled upgrade");
        }
        using var before = new ClientWebSocket();
        Check(before.ConnectAsync(url, source.Token).IsCanceled && before.State == WebSocketState.Closed, "pre-canceled");
        await Task.Run(() => CancelHostLookup(((IPEndPoint)listener.LocalEndpoint).Port));
        listener.Stop();
        Console.WriteLine("WebSocket client passed");
    }
}
