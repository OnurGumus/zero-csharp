using System;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
#if PAGE
using System.Runtime.InteropServices;
using Web;
#endif

static partial class Program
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

    static void Closed(NetworkStream stream, [CallerLineNumber] int line = 0)
    {
        int value = stream.ReadByte();
        if (value != -1 || stream.Error != SocketError.Success)
            throw new Exception("expected client close at line " + line +
                ", read " + value + ", socket error " + (int)stream.Error);
    }

    static void ServeStreams(TcpListener listener, Channel<bool> resume)
    {
        const string chunks = "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n";
        using (var peer = listener.AcceptTcpClient())
        {
            var wire = peer.GetStream();
            Respond(wire, "GET /fixed", "HTTP/1.1 200 OK\r\nContent-Length: 5\r\n\r\nab");
            resume.Reader.Read(out _);
            wire.Write("cde"u8);
            Respond(wire, "GET /chunks", chunks + "2;key=x\r\nab");
            resume.Reader.Read(out _);
            wire.Write("\r\n3\r\ncde\r\n0\r\nX-End: 1\r\n\r\n"u8);
            // Each extension fits one line, but together they exceed 64 KiB.
            Respond(wire, "GET /extensions", chunks);
            var chunk = Encoding.ASCII.GetBytes("1;x=" + new string('y', 4096) + "\r\na\r\n");
            for (int i = 0; i < 16; i++) wire.Write(chunk);
            wire.Write("0\r\nX-End: 1\r\n\r\n"u8);
            Respond(wire, "HEAD /head-stream", "HTTP/1.1 200 OK\r\nContent-Length: 9000\r\n\r\n");
            for (int i = 0; i < 3; i++)
            {
                Respond(wire, "GET /scoped-response", Ok);
                Respond(wire, "GET /scoped-stream", Ok);
            }
            Respond(wire, "GET /buffer", Ok);
            Respond(wire, "GET /limit", "HTTP/1.1 200 OK\r\nContent-Length: 3\r\n\r\nabc");
            Respond(wire, "GET /large", "HTTP/1.1 200 OK\r\nContent-Length: 16777216\r\n\r\n");
            var block = new byte[4096];
            for (int i = 0; i < 4096; i++) wire.Write(block);
            Respond(wire, "GET /abandon", "HTTP/1.1 200 OK\r\nContent-Length: 4294967296\r\n\r\nx");
            Closed(wire);
        }
        using (var peer = listener.AcceptTcpClient())
            Respond(peer.GetStream(), "GET /eof", "HTTP/1.0 200 OK\r\n\r\nhello");
        using (var peer = listener.AcceptTcpClient())
            Respond(peer.GetStream(), "GET /short", "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\na");
        using (var peer = listener.AcceptTcpClient())
            Respond(peer.GetStream(), "GET /bad", chunks + "1\r\na\r\n0\r\nbad\r\n\r\n");
        using (var peer = listener.AcceptTcpClient())
        {
            Respond(peer.GetStream(), "GET /status", "HTTP/1.1 404 Missing\r\nContent-Length: 3\r\n\r\n");
            Closed(peer.GetStream());
        }
        foreach (var path in new[] { "/cancel", "/dispose" })
        {
            using var peer = listener.AcceptTcpClient();
            Respond(peer.GetStream(), "GET " + path, chunks);
            Closed(peer.GetStream());
        }
    }

    static void ReadLarge(Stream stream)
    {
        var block = new byte[8192];
        int total = 0;
        var scratch = Arena.Create();
        unsafe
        {
            // SAFETY: no references to the temporary read scope may escape.
            using (scratch.OpenObjectScope())
            {
                int n;
                while ((n = stream.Read(block)) > 0) total += n;
                Console.WriteLine("16 MiB read scratch bytes: " + scratch.Used);
                Check(scratch.Used < 1024 * 1024, "stream memory");
            }
            scratch.Destroy();
        }
        Check(total == 16777216, "large body");
    }

    static bool InScope(Arena arena, object value)
    {
        // SAFETY: compare the address without dereferencing it.
        unsafe { return arena.IsLive((void*)Unsafe.As<object, nint>(ref value)); }
    }

    static void ScopedDownloads(HttpClient client, string url)
    {
        var arena = Arena.Create();
        unsafe
        {
            // SAFETY: only the pooled connection outlives each request.
            for (int i = 0; i < 3; i++)
            {
                using (arena.OpenObjectScope())
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url + "/scoped-response");
                    using var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).Result;
                    var body = response.Content.ReadAsByteArrayAsync().Result;
                    Check(InScope(arena, response) && InScope(arena, response.Content) &&
                        InScope(arena, body) && body.AsSpan().SequenceEqual("ok"u8), "response allocator");
                }
                using (arena.OpenObjectScope())
                {
                    using var stream = client.GetStreamAsync(url + "/scoped-stream").Result;
                    Check(InScope(arena, stream) && stream.ReadByte() == 'o' && stream.ReadByte() == 'k'
                        && stream.ReadByte() == -1, "stream allocator");
                }
            }
            arena.Destroy();
        }
    }

    static async Task Streaming(TcpListener listener, string url)
    {
        var resume = Channel.CreateBounded<bool>(1);
        var peer = Task.Run(() => ServeStreams(listener, resume));
        using var client = new HttpClient { MaxResponseContentBufferSize = 2 };
        var buffer = new byte[16];
        using (var response = await client.GetAsync(url + "/fixed", HttpCompletionOption.ResponseHeadersRead))
        using (var body = await response.Content.ReadAsStreamAsync())
        {
            Check(!body.CanSeek && body.Read(Span<byte>.Empty) == 0, "stream properties");
            body.ReadExactly(buffer.AsSpan(0, 2));
            resume.Writer.Write(true);
            body.ReadExactly(buffer.AsSpan(2, 3));
            Check(body.ReadByte() == -1 && buffer.AsSpan(0, 5).SequenceEqual("abcde"u8), "fixed stream");
        }
        using (var body = await client.GetStreamAsync(url + "/chunks"))
        {
            await body.ReadExactlyAsync(buffer.AsMemory(0, 2));
            resume.Writer.Write(true);
            await body.ReadExactlyAsync(buffer.AsMemory(2, 3));
            Check(await body.ReadAsync(buffer) == 0 && buffer.AsSpan(0, 5).SequenceEqual("abcde"u8), "chunk stream");
        }
        using (var body = await client.GetStreamAsync(url + "/extensions"))
        {
            body.ReadExactly(buffer);
            Check(buffer.AsSpan().SequenceEqual("aaaaaaaaaaaaaaaa"u8) && body.ReadByte() == -1,
                "streamed chunk extensions");
        }
        using (var head = new HttpRequestMessage(HttpMethod.Head, url + "/head-stream"))
        using (var reply = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead))
            Check(reply.Content.ReadAsStream().ReadByte() == -1, "streaming HEAD");
        ScopedDownloads(client, url);
        using (var response = client.Get(url + "/buffer", HttpCompletionOption.ResponseHeadersRead))
            Check(await response.Content.ReadAsStringAsync() == "ok" && response.Content.ReadAsString() == "ok", "buffer on demand");
        using (var response = client.Get(url + "/limit", HttpCompletionOption.ResponseHeadersRead))
            Check(Catch.Run(() => response.Content.ReadAsByteArray()) is HttpRequestException, "buffer limit");
        using (var body = client.GetStream(url + "/large")) ReadLarge(body);
        using (var body = client.GetStream(url + "/abandon")) Check(body.ReadByte() == 'x', "large length");
        using (var body = client.GetStream(url + "/eof"))
        {
            body.ReadExactly(buffer.AsSpan(0, 5));
            Check(body.ReadByte() == -1 && buffer.AsSpan(0, 5).SequenceEqual("hello"u8), "EOF stream");
        }
        foreach (var path in new[] { "/short", "/bad" })
        {
            using var body = client.GetStream(url + path);
            Check(body.ReadByte() == 'a' && Catch.Run(() => body.ReadByte()) is IOException, path);
        }
        Check(Catch.Run(() => client.GetStream(url + "/status")) is HttpRequestException, "stream status");
        using (var body = client.GetStream(url + "/cancel"))
        using (var stop = new CancellationTokenSource())
        {
            var pending = body.ReadAsync(buffer, stop.Token).AsTask();
            await Task.Delay(10);
            stop.Cancel();
            Check(Catch.Run(() => pending.Wait()) is OperationCanceledException, "cancel read");
        }
        using (var response = client.Get(url + "/dispose", HttpCompletionOption.ResponseHeadersRead))
        {
            var pending = response.Content.ReadAsStream().ReadAsync(buffer).AsTask();
            await Task.Delay(10);
            response.Dispose();
            Check(Catch.Run(() => pending.Wait()) is ObjectDisposedException, "dispose read");
        }
        await peer;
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

    static void Canceled(Task pending, CancellationToken token, string name)
    {
        var error = Catch.Run(() => pending.Wait());
        Check(pending.IsCanceled && error is OperationCanceledException canceled &&
            canceled.CancellationToken == token, name);
    }

    static void SynchronousTimeout(TcpListener listener, string url)
    {
        // Before Main's first await the caller can be outside a fiber.
        using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(250) };
        var server = Task.Run(() =>
        {
            using var peer = listener.AcceptTcpClient();
            var wire = peer.GetStream();
            ReadHead(wire, "GET /sync");
            Closed(wire);
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, url + "/sync");
        Check(Catch.Run(() => client.Send(request)) is TaskCanceledException, "sync timeout");
        server.Wait();
    }

    static void CancelLookup(HttpClient client, int port)
    {
        // A resolver thread can outlive the request. Release request storage
        // immediately after joining the canceled send.
        using var stop = new CancellationTokenSource();
        var arena = Arena.Create();
        unsafe
        {
            // SAFETY: only native resolver handles can outlive the joined task.
            using (arena.OpenObjectScope())
            {
                var pending = client.GetAsync("http://localhost:" + port + "/dns", stop.Token);
                Fiber.Yield();
                stop.Cancel();
                Canceled(pending, stop.Token, "cancel hostname");
            }
            arena.Destroy();
        }
    }

    static void DeadlineSetup(string url)
    {
        // Sweep allocation boundaries through parent registration, timer
        // setup and the first send. A disposed transport stops before I/O.
        var transport = new SocketsHttpHandler();
        using var client = new HttpClient(transport);
        transport.Dispose();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        bool exhausted = false;
        for (nuint capacity = 64; capacity <= 8192; capacity += 16)
        {
            using var parent = new CancellationTokenSource();
            Action send = () => { _ = client.Send(request, parent.Token); };
            var arena = Arena.Create(capacity, throwOnOutOfMemory: true, maxCapacity: capacity);
            bool reachedTransport;
            unsafe
            {
                // SAFETY: inspect the error inside the scope. The client must
                // have removed every callback and timer before returning.
                using (arena.AllocateObjectsHere())
                {
                    var error = Catch.Run(send);
                    reachedTransport = error is ObjectDisposedException;
                    exhausted |= error is OutOfMemoryException;
                    Check(reachedTransport || error is OutOfMemoryException, "deadline allocation failure");
                }
                arena.Destroy();
            }
            parent.Cancel();
            if (reachedTransport && exhausted) return;
        }
        throw new Exception("deadline setup did not reach the transport");
    }

    static void ForwardChunks(TcpListener listener, string url, bool exhaust)
    {
        const int size = 4096;
        using var client = new HttpClient { MaxResponseContentBufferSize = size };
        var server = Task.Run(() =>
        {
            using var peer = listener.AcceptTcpClient();
            var wire = peer.GetStream();
            const string headers = "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n";
            if (exhaust)
            {
                Respond(wire, "GET /tiny-source", headers);
                Closed(wire);
                return;
            }
            var chunks = new StringBuilder(headers);
            for (int i = 0; i < size; i++) chunks.Append("1\r\nx\r\n");
            Respond(wire, "GET /tiny-source", chunks.Append("0\r\n\r\n").ToString());
            // The POST can reuse the same connection after buffering.
            var head = ReadHead(wire, "POST /forward");
            Check(head.Contains("Content-Length: 4096\r\n"), "forwarded length");
            byte[] data = new byte[size];
            wire.ReadExactly(data);
            foreach (byte b in data) Check(b == 'x', "forwarded byte");
            wire.Write(Encoding.ASCII.GetBytes(Ok));
        });

        // Keep the response in its own bounded arena. The send itself has
        // room to set up a deadline even when the source has no space left.
        const int capacity = 128 * 1024;
        var arena = Arena.Create(capacity, throwOnOutOfMemory: true, maxCapacity: capacity);
        unsafe
        {
            // SAFETY: the response and its content stay live through the POST.
            HttpResponseMessage source;
            using (arena.AllocateObjectsHere())
                source = client.Get(url + "/tiny-source", HttpCompletionOption.ResponseHeadersRead);
            nuint before = arena.Used;
            if (exhaust) arena.Alloc(arena.CurrentBlockFree, 1);
            using (source)
            using (var request = new HttpRequestMessage(HttpMethod.Post, url + "/forward") { Content = source.Content })
            {
                if (exhaust)
                {
                    Check(Catch.Run(() => client.Send(request)) is OutOfMemoryException,
                        "registration allocation failure");
                    server.Wait();
                    Check(source.Content.ReadAsStream().ReadByte() == -1, "failed read released its lease");
                }
                else
                {
                    using var response = client.Send(request);
                    Check(response.IsSuccessStatusCode && arena.Used - before < 64 * 1024,
                        "bounded forwarding allocation");
                    server.Wait();
                }
            }
            arena.Destroy();
        }
    }

    static async Task ForwardStalledContent(TcpListener listener, string url, bool cancel)
    {
        using var client = new HttpClient();
        var get = client.GetAsync(url + "/source", HttpCompletionOption.ResponseHeadersRead);
        using var peer = await listener.AcceptTcpClientAsync();
        var wire = peer.GetStream();
        Respond(wire, "GET /source", "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n2\r\nx");
        using var source = await get;
        using var stop = new CancellationTokenSource();
        client.Timeout = TimeSpan.FromMilliseconds(cancel ? 5000 : 250);
        var post = client.PostAsync(url + "/destination", source.Content, stop.Token);
        await Task.Delay(20);
        Check(!post.IsCompleted, "waiting for streamed request content");
        if (cancel) stop.Cancel();
        Closed(wire);
        if (cancel) Canceled(post, stop.Token, "cancel streamed request content");
        else Check(Catch.Run(() => post.Wait()) is TaskCanceledException && post.IsCanceled,
            "deadline for streamed request content");
    }

    static async Task Deadlines(TcpListener listener, string url)
    {
        await Task.Run(() => DeadlineSetup(url));
        await Task.Run(() => ForwardChunks(listener, url, true));
        await Task.Run(() => ForwardChunks(listener, url, false));
        await ForwardStalledContent(listener, url, true);
        await ForwardStalledContent(listener, url, false);
        using var client = new HttpClient();
        using (var stop = new CancellationTokenSource())
        using (var request = new HttpRequestMessage(HttpMethod.Get, url + "/headers"))
        {
            var pending = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token);
            using var peer = await listener.AcceptTcpClientAsync();
            var wire = peer.GetStream();
            ReadHead(wire, "GET /headers");
            stop.Cancel();
            Canceled(pending, stop.Token, "cancel headers");
            Closed(wire);
        }
        using (var first = new CancellationTokenSource())
        using (var second = new CancellationTokenSource())
        {
            var ready = client.GetStringAsync(url + "/ready", first.Token);
            using var peer = await listener.AcceptTcpClientAsync();
            var wire = peer.GetStream();
            Respond(wire, "GET /ready", Ok);
            Check(await ready == "ok", "first send");
            var pending = client.GetByteArrayAsync(url + "/body", second.Token);
            Respond(wire, "GET /body", "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\na");
            first.Cancel();
            await Task.Delay(10);
            Check(!pending.IsCompleted, "previous token detached from pooled connection");
            second.Cancel();
            Canceled(pending, second.Token, "cancel buffered body");
            Closed(wire);
        }
        using (var stop = new CancellationTokenSource())
        {
            var pending = client.GetAsync("https" + url.Substring(4), stop.Token);
            using var peer = await listener.AcceptTcpClientAsync();
            var wire = peer.GetStream();
            wire.ReadTimeout = 3000;
            Check(wire.ReadByte() == 22, "pending TLS handshake");
            stop.Cancel();
            Canceled(pending, stop.Token, "cancel TLS handshake");
        }
        // A 600 ms deadline leaves 200 ms after the first byte. A fresh
        // timeout per read would keep the socket open past our 400 ms wait.
        // Wait for EOF instead of racing a second write against the close.
        client.Timeout = TimeSpan.FromMilliseconds(600);
        {
            var pending = client.GetAsync(url + "/slow");
            using var peer = await listener.AcceptTcpClientAsync();
            var wire = peer.GetStream();
            Respond(wire, "GET /slow", "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n");
            await Task.Delay(400);
            Check(!pending.IsCompleted, "still waiting for the first byte");
            wire.Write("x"u8);
            wire.ReadTimeout = 400;
            Closed(wire);
            Check(Catch.Run(() => pending.Wait()) is TaskCanceledException &&
                pending.IsCanceled, "single deadline for all reads");
        }
        client.Timeout = TimeSpan.FromMilliseconds(250);
        using (var stop = new CancellationTokenSource())
        {
            var pending = client.GetStreamAsync(url + "/stream", stop.Token);
            using var peer = await listener.AcceptTcpClientAsync();
            var wire = peer.GetStream();
            Respond(wire, "GET /stream", "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n");
            using var body = await pending;
            stop.Cancel();
            await Task.Delay(300);
            wire.Write("ok"u8);
            Check(body.ReadByte() == 'o' && body.ReadByte() == 'k' && body.ReadByte() == -1,
                "stream owns reads after headers");
            var next = client.GetAsync(url + "/reuse");
            Respond(wire, "GET /reuse", Ok);
            Check((await next).IsSuccessStatusCode, "reuse after streaming");
        }
        await Task.Run(() => CancelLookup(client, ((IPEndPoint)listener.LocalEndpoint).Port));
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
#if PAGE
        // Even with a native jar enabled, page-relative requests use Fetch.
        using var client = new HttpClient(new SocketsHttpHandler { UseCookies = true });
        Dom.Define("http-probe", 1);
        string url = "";
#else
        using var client = new HttpClient();
        if (args.Length == 2 && args[0] == "pool-tls")
        {
            using var tlsClient = new HttpClient(new SocketsHttpHandler { UseCookies = true });
            ScopedRequest(tlsClient, args[1]);
            Console.WriteLine("first complete");
            Console.ReadLine();
            using (var body = await tlsClient.GetStreamAsync(args[1] + "/stream"))
            {
                Check(body.ReadByte() == 'a', "TLS first chunk");
                Console.WriteLine("first chunk");
                Check(body.ReadByte() == 'b' && body.ReadByte() == -1, "TLS second chunk");
            }
            // Three subrequests share a single TLS connection. Only
            // the third has a cookie from its own top-level site.
            foreach (string site in new[] { "first", "second", "first" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, args[1] + "/widget")
                {
                    TopLevelSite = "https://" + site + ".example"
                };
                using var response = await tlsClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                Check(response.Content.ReadAsString() == "ok", "TLS cookie response");
            }
            using var downgrade = await tlsClient.GetAsync(args[1] + "/secure");
            Check(downgrade.StatusCode == HttpStatusCode.Found &&
                downgrade.Content.ReadAsString() == "no", "reject HTTPS downgrade");
            ScopedRequest(tlsClient, args[1]);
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
        Check(Catch.Run(() => client.BaseAddress = new Uri("relative", UriKind.Relative))
            is ArgumentException, "absolute base");
        var jar = new CookieContainer();
        jar.SetCookies(new Uri("https://bücher.de/a/"), "book=one; Path=/a");
        Check(jar.GetCookieHeader(new Uri("https://xn--bcher-kva.de/a/b")) == "book=one", "IDN cookie");
        var zone = new Uri("http://[fe80::1%2]:8080/folder/");
        jar.SetCookies(zone, "local=two; Path=/");
        Check(jar.GetCookieHeader("http://[fe80::1%2]:8080/") == "local=two" &&
            jar.GetCookieHeader(new Uri(zone, "item")) == "local=two" &&
            jar.GetCookieHeader(new Uri("http://[fe80::1%3]:8080/")) == "", "scoped IPv6 endpoint");
        using var scoped = new HttpRequestMessage(HttpMethod.Get, "");
        var addresses = Arena.Create(8192);
        unsafe
        {
            // SAFETY: both owners must retain their own copy of the address.
            using (addresses.AllocateObjectsHere())
            {
                client.BaseAddress = new Uri(url + "/folder/");
                scoped.RequestUri = new Uri(new string("../get".AsSpan()), UriKind.Relative);
            }
            addresses.Destroy();
        }
        Check(scoped.RequestUri.OriginalString == "../get" &&
            client.BaseAddress.AbsoluteUri == url + "/folder/", "address lifetime");
        using (var stop = new CancellationTokenSource())
        {
            stop.Cancel();
            // Preparation happens before cancellation. Inspect the resolved
            // endpoint without needing a live link-local network interface.
            using var scopedClient = new HttpClient { BaseAddress = zone };
            foreach (string reference in new string[] { null, "", "?q=1", "#next" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, reference);
                Canceled(scopedClient.SendAsync(request, stop.Token), stop.Token, "scoped base");
                Check(request.RequestUri.DnsSafeHost == "fe80::1%2" &&
                    request.RequestUri.AbsoluteUri == "http://[fe80::1]:8080/folder/" + reference &&
                    jar.GetCookieHeader(request.RequestUri) == "local=two", "inherited interface");
            }
            Canceled(client.GetAsync(url + "/never", stop.Token), stop.Token, "pre-canceled token");
        }
        Check(Catch.Run(() => client.BaseAddress = null) is InvalidOperationException, "base already used");
        SynchronousTimeout(listener, url);
        Task server = Task.Run(() => Serve(listener));
#endif
        Check(client.GetAsync(url + "/never", new CancellationToken(true)).IsCanceled,
            "pre-canceled request skips transport");
        AddDefaultHeader(client);
        var headers = client.DefaultRequestHeaders;
        Check(headers.TryGetValues("X-Test", out var values) &&
            values is not System.Collections.Generic.List<string> &&
            headers.GetValues("X-Test") is not System.Collections.Generic.List<string>, "private headers");
#if PAGE
        Check(await client.GetStringAsync(url + "/get?q=1#fragment") == "hello", "get");
#else
        Check(await client.GetStringAsync(new Uri("../get?q=1#fragment", UriKind.Relative)) == "hello", "get");
#endif
        using var reply = await client.PostAsync(url + "/post", new StringContent("héllo"));
        Check(reply.StatusCode == HttpStatusCode.Created && reply.Headers.Contains("x-reply"), "post status");
        Check(reply.Content.Headers.Contains("Content-Length"), "content headers");
        Check(await reply.Content.ReadAsStringAsync() == "pong", "post response");
        using var missing = await client.GetAsync(url + "/missing");
        Check(!missing.IsSuccessStatusCode && missing.StatusCode == HttpStatusCode.NotFound &&
            missing.Content.ReadAsString() == "missing", "status");
        using var requestHead = new HttpRequestMessage(new HttpMethod("head"), new Uri("/head", UriKind.Relative));
        Check(requestHead.Method.Method == "head", "original method");
        Check(client.TrySend(requestHead, out var head, out _), "lowercase HEAD");
        CheckMetadata(head, HttpStatusCode.OK);
#if !PAGE
        Check(requestHead.RequestUri.AbsoluteUri == url + "/head", "resolved request address");
#endif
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
        await Streaming(listener, url);
        await Pool(listener, url);
        await Expiry(listener, url);
        await LargeHeaders(listener, url);
        await Concurrent(listener, url);
        await Deadlines(listener, url);
        await Redirects(listener, url);
        await Decompression(listener, url);
        listener.Stop();
        using var offline = new HttpRequestMessage(HttpMethod.Get, url);
        Check(!client.TrySend(offline, out var failed, out string error) &&
            failed == null && error != null, "offline");
#else
        using var compressed = await client.GetAsync("/gzip");
        Check(compressed.Content.ReadAsString() == "hello" &&
            !compressed.Content.Headers.Contains("Content-Encoding"), "Fetch decodes gzip once");
        Check(await client.GetStringAsync("/move") == "hello", "Fetch follows redirect");
        using var replay = await client.PostAsync("/replay", new StringContent("héllo"));
        Check(replay.StatusCode == HttpStatusCode.Created && replay.Content.ReadAsString() == "pong",
            "Fetch replays POST");
        using var manual = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        manual.DefaultRequestHeaders.Add("X-Test", "yes");
        using var move = new HttpRequestMessage(HttpMethod.Get, "/manual");
        // Browser manual redirects can be opaque. Node exposes the original 302.
        Check(!manual.TrySend(move, out var original, out _) || original.StatusCode == HttpStatusCode.Found,
            "Fetch does not follow disabled redirects");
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
