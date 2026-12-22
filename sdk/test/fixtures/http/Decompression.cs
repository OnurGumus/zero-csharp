#if !PAGE
using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

static partial class Program
{
    // Independent wire vectors for "hello", including the legacy raw
    // DEFLATE form (the seven bytes inside the zlib wrapper).
    static ReadOnlySpan<byte> Gzip =>
        [31,139,8,0,0,0,0,0,2,255,203,72,205,201,201,7,0,134,166,16,54,5,0,0,0];
    static ReadOnlySpan<byte> Zlib => [120,156,203,72,205,201,201,7,0,6,44,2,21];

    // Padding on a nonfinal stored block can resemble a zlib header.
    static ReadOnlySpan<byte> PaddedRaw => [8,5,0,250,255,104,101,108,108,111,1,0,0,255,255];

    static void Encoded(NetworkStream wire, string coding, ReadOnlySpan<byte> data)
    {
        wire.Write(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Encoding: " + coding +
            "\r\nContent-Length: " + data.Length + "\r\n\r\n"));
        wire.Write(data);
    }

    // The server waits for the caller to consume the prefix before it
    // supplies the remaining bytes. A read that tries to fill the whole
    // destination or check the trailer too soon will hit the timeout.
    static async Task PartialBody(HttpClient client, NetworkStream wire, string url,
        string coding, byte[] data, int split, int expected, bool chunked, string text = "hello")
    {
        var opening = client.GetStreamAsync(url + "/partial");
        string framing = chunked ? "Transfer-Encoding: chunked" : "Content-Length: " + data.Length;
        Respond(wire, "GET /partial", "HTTP/1.1 200 OK\r\nContent-Encoding: " + coding +
            "\r\n" + framing + "\r\n\r\n");
        using var body = await opening;
        if (chunked) wire.Write(Encoding.ASCII.GetBytes(split.ToString("x") + "\r\n"));
        wire.Write(data.AsSpan(0, split));
        if (chunked) wire.Write("\r\n"u8);

        byte[] decoded = Encoding.ASCII.GetBytes(text);
        var buffer = new byte[4096];
        using var stop = new CancellationTokenSource();
        stop.CancelAfter(3000);
        int n = await body.ReadAtLeastAsync(buffer, expected, true, stop.Token);
        Check(n == expected && buffer.AsSpan(0, n).SequenceEqual(decoded.AsSpan(0, n)),
            "compressed prefix " + coding);

        if (chunked) wire.Write(Encoding.ASCII.GetBytes((data.Length - split).ToString("x") + "\r\n"));
        wire.Write(data.AsSpan(split));
        if (chunked) wire.Write("\r\n0\r\n\r\n"u8);
        body.ReadExactly(buffer.AsSpan(n, decoded.Length - n));
        Check(body.ReadByte() == -1 && buffer.AsSpan(0, decoded.Length).SequenceEqual(decoded),
            "resume compressed response " + coding);
    }

    static async Task CancelEmptyBlocks(HttpClient client, TcpListener listener, string url)
    {
        // Empty stored DEFLATE blocks, including a final block. The entire
        // response is ready before the read starts, so no socket wait is needed.
        byte[] blocks = new byte[5 * 2048];
        for (int i = 0; i < blocks.Length; i += 5)
            blocks[i + 3] = blocks[i + 4] = 255;
        blocks[blocks.Length - 5] = 1;

        var opening = client.GetStreamAsync(url + "/empty-blocks");
        using var peer = await listener.AcceptTcpClientAsync();
        var wire = peer.GetStream();
        ReadHead(wire, "GET /empty-blocks");
        Encoded(wire, "deflate", blocks);
        using var body = await opening;
        using var stop = new CancellationTokenSource();
        var read = body.ReadAsync(new byte[1], stop.Token).AsTask();
        Fiber.Yield();
        stop.Cancel();
        Canceled(read, stop.Token, "cancel while decoding empty blocks");
    }

    static async Task BufferedAllocation(HttpClient client, NetworkStream wire, string url)
    {
        // Just past a power of two, retaining every growing backing array
        // would cost nearly five times the body size including the result.
        var source = new byte[512 * 1024 + 1];
        for (int i = 0; i < source.Length; i += 4096) source[i] = (byte)(i / 4096);
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress, true))
            gzip.Write(source);
        var data = packed.ToArray();
        client.MaxResponseContentBufferSize = int.MaxValue;
        long before = GC.GetTotalAllocatedBytes(true);
        var pending = client.GetByteArrayAsync(url + "/allocation");
        ReadHead(wire, "GET /allocation");
        Encoded(wire, "gzip", data);
        var result = await pending;
        long allocated = GC.GetTotalAllocatedBytes(true) - before;
        Check(result.AsSpan().SequenceEqual(source), "decoded block assembly");
        Check(allocated < 3L * source.Length, "decoded buffer allocation " + allocated);

        var opening = client.GetAsync(url + "/late", HttpCompletionOption.ResponseHeadersRead);
        ReadHead(wire, "GET /late");
        Encoded(wire, "gzip", data);
        using var response = await opening;
        before = GC.GetTotalAllocatedBytes(true);
        result = response.Content.ReadAsByteArray();
        allocated = GC.GetTotalAllocatedBytes(true) - before;
        Check(result.AsSpan().SequenceEqual(source), "late decoded block assembly");
        // ReadAsByteArray also gives the caller a private copy.
        Check(allocated < 4L * source.Length, "late decoded buffer allocation " + allocated);
    }

    static async Task Decompression(TcpListener listener, string url)
    {
        var handler = new SocketsHttpHandler();
        Check(handler.AutomaticDecompression == DecompressionMethods.None, "default encoding");
        using (var plain = new HttpClient(handler))
        {
            var pending = plain.GetAsync(url + "/raw");
            using var peer = await listener.AcceptTcpClientAsync();
            var wire = peer.GetStream();
            Check(!ReadHead(wire, "GET /raw").Contains("Accept-Encoding:"), "no negotiation");
            Encoded(wire, "gzip", Gzip);
            using var reply = await pending;
            Check(Catch.Run(() => handler.AutomaticDecompression = DecompressionMethods.GZip)
                is InvalidOperationException, "freeze decoding settings");
            Check(Header(reply.Content, "Content-Encoding") == "gzip" &&
                reply.Content.ReadAsByteArray().AsSpan().SequenceEqual(Gzip), "encoded by default");
        }

        // docs:decompression
        using var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate
        });
        // docs:end
        client.MaxResponseContentBufferSize = 5;
        var moved = client.GetAsync(url + "/move");
        using (var peer = await listener.AcceptTcpClientAsync())
        {
            var wire = peer.GetStream();
            const string accept = "Accept-Encoding: gzip, deflate\r\n";
            Check(ReadHead(wire, "GET /move").Contains(accept), "advertise");
            wire.Write(Encoding.ASCII.GetBytes(Move(302, "/gzip")));
            Check(ReadHead(wire, "GET /gzip").Contains(accept), "advertise after redirect");
            Encoded(wire, "GZip", Gzip);
            using var reply = await moved;
            Check(reply.Content.ReadAsString() == "hello" && !reply.Content.Headers.Contains("Content-Length") &&
                !reply.Content.Headers.Contains("Content-Encoding"), "exact decoded limit");

            client.DefaultRequestHeaders.Add("Accept-Encoding", "br");
            using var request = new HttpRequestMessage(HttpMethod.Get, url + "/raw-deflate");
            request.Headers.Add("Accept-Encoding", "GZip;q=0");
            var raw = client.SendAsync(request);
            Check(ReadHead(wire, "GET /raw-deflate").Contains("Accept-Encoding: GZip;q=0, deflate\r\n"),
                "preserve quality and override defaults");
            Encoded(wire, "deflate", Zlib.Slice(2, 7));
            Check((await raw).Content.ReadAsString() == "hello", "raw deflate");

            var paddedRaw = client.GetAsync(url + "/padded");
            Respond(wire, "GET /padded", "HTTP/1.1 200 OK\r\nContent-Encoding: deflate\r\n" +
                "Transfer-Encoding: chunked\r\n\r\n1\r\n");
            wire.Write(PaddedRaw.Slice(0, 1));
            wire.Write("\r\ne\r\n"u8);
            wire.Write(PaddedRaw.Slice(1));
            wire.Write("\r\n0\r\n\r\n"u8);
            Check((await paddedRaw).Content.ReadAsString() == "hello", "split raw deflate header");

            var chunked = client.GetAsync(url + "/zlib");
            Check(ReadHead(wire, "GET /zlib").Contains("Accept-Encoding: br, gzip, deflate\r\n"),
                "default coding preserved");
            wire.Write("HTTP/1.1 200 OK\r\nContent-Encoding: br, deflate\r\nTransfer-Encoding: chunked\r\n\r\n1\r\n"u8);
            wire.Write(Zlib.Slice(0, 1));
            wire.Write("\r\nc\r\n"u8);
            wire.Write(Zlib.Slice(1));
            wire.Write("\r\n0\r\nX-End: done\r\n\r\n"u8);
            using var outer = await chunked;
            Check(Header(outer.Content, "Content-Encoding") == "br" &&
                outer.Content.ReadAsString() == "hello", "only outermost coding");

            using var head = new HttpRequestMessage(HttpMethod.Head, url + "/head");
            var metadata = client.SendAsync(head);
            Respond(wire, "HEAD /head", "HTTP/1.1 200 OK\r\nContent-Encoding: gzip\r\nContent-Length: 25\r\n\r\n");
            Check(!(await metadata).Content.Headers.Contains("Content-Encoding"), "encoded HEAD");

            client.MaxResponseContentBufferSize = 64;
            var unknown = client.GetAsync(url + "/unknown");
            ReadHead(wire, "GET /unknown");
            Encoded(wire, "gzip, br", Gzip);
            using var untouched = await unknown;
            Check(Header(untouched.Content, "Content-Length") == "25" &&
                untouched.Content.ReadAsByteArray().AsSpan().SequenceEqual(Gzip), "unknown outer coding");

            // The compressed bytes fit easily. The decoded body spans
            // several reads and must still fit the cumulative budget.
            using var packed = new MemoryStream();
            using (var gzip = new GZipStream(packed, CompressionMode.Compress, true))
                gzip.Write(new byte[16384]);
            var large = packed.ToArray();
            client.MaxResponseContentBufferSize = 16384;
            var exact = client.GetByteArrayAsync(url + "/large");
            ReadHead(wire, "GET /large");
            Encoded(wire, "gzip", large);
            Check((await exact).Length == 16384, "multi-block decoded size");

            await BufferedAllocation(client, wire, url);

            client.MaxResponseContentBufferSize = 2;
            var opening = client.GetStreamAsync(url + "/stream");
            Respond(wire, "GET /stream", "HTTP/1.1 200 OK\r\nContent-Encoding: gzip\r\nContent-Length: 25\r\n\r\n");
            using var stream = await opening;
            wire.Write(Gzip);
            var bytes = new byte[5];
            await stream.ReadExactlyAsync(bytes.AsMemory(0, 1));
            stream.ReadExactly(bytes.AsSpan(1));
            Check(stream.ReadByte() == -1 && bytes.AsSpan().SequenceEqual("hello"u8), "stream past limit");

            // A stored block split after "he", a split Huffman symbol,
            // and a gzip member with its entire trailer still outstanding.
            byte[] stored = [1,5,0,250,255,104,101,108,108,111];
            foreach (bool chunks in new[] { false, true })
            {
                await PartialBody(client, wire, url, "deflate", stored, 7, 2, chunks);
                await PartialBody(client, wire, url, "deflate", PaddedRaw.ToArray(), 7, 2, chunks);
                await PartialBody(client, wire, url, "deflate", Zlib.ToArray(), 5, 2, chunks);
                await PartialBody(client, wire, url, "gzip", Gzip.ToArray(), 13, 2, chunks);
                await PartialBody(client, wire, url, "gzip", Gzip.ToArray(), 17, 5, chunks);
                // The pending match has a length but only part of its distance.
                const string phrase = "hello world ";
                await PartialBody(client, wire, url, "deflate",
                    [203,72,205,201,201,87,40,207,47,202,73,81,200,160,128,13,0],
                    15, 13, chunks, phrase + phrase + phrase + phrase + phrase + phrase);
            }

            client.MaxResponseContentBufferSize = 16383;
            var bad = client.GetAsync(url + "/limit");
            ReadHead(wire, "GET /limit");
            Encoded(wire, "gzip", large);
            Check(Catch.Run(() => bad.Wait()) is HttpRequestException e &&
                e.Message.Contains("configured limit"), "decoded limit");
            Closed(wire);
        }

        client.MaxResponseContentBufferSize = 64;
        var corrupt = client.GetAsync(url + "/corrupt");
        using (var peer = await listener.AcceptTcpClientAsync())
        {
            var wire = peer.GetStream();
            ReadHead(wire, "GET /corrupt");
            var data = Gzip.ToArray();
            data[17] ^= 1;
            Encoded(wire, "gzip", data);
            Check(Catch.Run(() => corrupt.Wait()) is HttpRequestException, "checksum");
            Closed(wire);
        }

        await CancelEmptyBlocks(client, listener, url);

        var reading = client.GetStreamAsync(url + "/read-cancel");
        using (var peer = await listener.AcceptTcpClientAsync())
        using (var cancel = new CancellationTokenSource())
        {
            var wire = peer.GetStream();
            Respond(wire, "GET /read-cancel", "HTTP/1.1 200 OK\r\nContent-Encoding: deflate\r\nContent-Length: 13\r\n\r\n");
            using var body = await reading;
            var read = body.ReadAsync(new byte[8], cancel.Token).AsTask();
            await Task.Delay(10);
            cancel.Cancel();
            Canceled(read, cancel.Token, "cancel compressed stream");
            Closed(wire);
        }

        using var stop = new CancellationTokenSource();
        var waiting = client.GetAsync(url + "/cancel", stop.Token);
        using (var peer = await listener.AcceptTcpClientAsync())
        {
            var wire = peer.GetStream();
            Respond(wire, "GET /cancel", "HTTP/1.1 200 OK\r\nContent-Encoding: deflate\r\nContent-Length: 13\r\n\r\n");
            wire.Write(Zlib.Slice(0, 4));
            await Task.Delay(10);
            stop.Cancel();
            Canceled(waiting, stop.Token, "cancel compressed body");
            Closed(wire);
        }
    }
}
#endif
