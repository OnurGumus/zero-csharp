using System;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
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

    static NetworkStream Open(TcpClient client, byte[] first)
    {
        client.ReceiveTimeout = 5000;
        var stream = client.GetStream();
        var bytes = new byte[Request.Length + first.Length];
        Encoding.ASCII.GetBytes(Request.AsSpan(), bytes);
        first.AsSpan().CopyTo(bytes.AsSpan(Request.Length));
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

    static void Exercise(int port)
    {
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

        foreach (int length in new[] { 125, 126, 65535, 65536 })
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
    }

    static async Task Main(string[] args)
    {
        using var app = WebApplication.Create();
        // docs:websocket
        app.MapGet("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest();
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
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
        app.MapGet("/push", async ctx =>
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await socket.SendAsync(new byte[65536], WebSocketMessageType.Binary, true);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye");
            return Results.Ok();
        });
        if (args.Length > 0)
        {
            app.Run(int.Parse(args[0]));
            return;
        }
        var running = app.RunAsync(0);
        await Task.Run(() => Exercise(app.Port));
        app.Stop();
        await running;
        Console.WriteLine("WebSocket server passed");
    }
}
