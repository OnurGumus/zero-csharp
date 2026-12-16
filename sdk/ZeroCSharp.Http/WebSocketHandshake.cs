using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

[assembly: InternalsVisibleTo("ZeroCSharp.HttpServer")]

namespace System.Net.WebSockets;

internal static class WebSocketHandshake
{
    internal const string ProtocolHeader = "Sec-WebSocket-Protocol";

    internal static string ProtocolLine(string value) =>
        value == null ? "" : ProtocolHeader + ": " + value + "\r\n";

    internal static bool ContainsToken(string list, string token)
    {
        foreach (string part in list.Split(','))
            if (part.Trim(' ', '\t').Equals(token, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // RFC 6455 section 4.2.2 requires SHA-1 over exactly 60 ASCII bytes.
    // This fixed input always occupies two padded blocks.
    internal static string AcceptKey(string key)
    {
        Span<byte> blocks = stackalloc byte[128];
        blocks.Clear();
        Encoding.ASCII.GetBytes(key.AsSpan(), blocks);
        "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"u8.CopyTo(blocks.Slice(24));
        blocks[60] = 0x80;
        BinaryPrimitives.WriteUInt64BigEndian(blocks.Slice(120), 60 * 8);
        Span<uint> w = stackalloc uint[80];
        uint h0 = 0x67452301, h1 = 0xefcdab89, h2 = 0x98badcfe, h3 = 0x10325476, h4 = 0xc3d2e1f0;
        for (int start = 0; start < 128; start += 64)
        {
            for (int i = 0; i < 16; i++)
                w[i] = BinaryPrimitives.ReadUInt32BigEndian(blocks.Slice(start + 4 * i));
            for (int i = 16; i < 80; i++)
                w[i] = BitOperations.RotateLeft(w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16], 1);
            uint a = h0, b = h1, c = h2, d = h3, e = h4;
            unchecked
            {
                for (int i = 0; i < 80; i++)
                {
                    uint f = i < 20 ? ((b & c) | (~b & d)) + 0x5a827999u :
                        i < 40 ? (b ^ c ^ d) + 0x6ed9eba1u :
                        i < 60 ? ((b & c) | (b & d) | (c & d)) + 0x8f1bbcdcu :
                        (b ^ c ^ d) + 0xca62c1d6u;
                    uint next = BitOperations.RotateLeft(a, 5) + f + e + w[i];
                    e = d;
                    d = c;
                    c = BitOperations.RotateLeft(b, 30);
                    b = a;
                    a = next;
                }
                h0 += a;
                h1 += b;
                h2 += c;
                h3 += d;
                h4 += e;
            }
        }
        BinaryPrimitives.WriteUInt32BigEndian(blocks, h0);
        BinaryPrimitives.WriteUInt32BigEndian(blocks.Slice(4), h1);
        BinaryPrimitives.WriteUInt32BigEndian(blocks.Slice(8), h2);
        BinaryPrimitives.WriteUInt32BigEndian(blocks.Slice(12), h3);
        BinaryPrimitives.WriteUInt32BigEndian(blocks.Slice(16), h4);
        return Convert.ToBase64String(blocks.Slice(0, 20));
    }
}
