using System;
using System.IO;
using System.Text;

namespace BinaryDataSample;

public static class Program
{
    public static int Main()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(0x12345678);
            writer.Write7BitEncodedInt(-1);
            writer.Write7BitEncodedInt64(long.MinValue);
            writer.Write("λ😀");
            writer.Write(-12.5m);
            writer.Write(1.25);
        }
        byte[] wire = stream.ToArray();
        if (wire[0] != 0x78 || wire[3] != 0x12 || wire[8] != 15 || wire[19] != 6) return 1;
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() != 0x12345678 || reader.Read7BitEncodedInt() != -1 ||
            reader.Read7BitEncodedInt64() != long.MinValue || reader.ReadString() != "λ😀" ||
            reader.ReadDecimal() != -12.5m || reader.ReadDouble() != 1.25) return 2;
        if (!RoundTrip(Encoding.UTF8) || !RoundTrip(Encoding.Unicode) ||
            !RoundTrip(Encoding.BigEndianUnicode) || !RoundTrip(Encoding.UTF32)) return 3;
        var decoder = Encoding.UTF8.GetDecoder();
        Span<char> output = stackalloc char[2];
        decoder.Convert("abλ"u8, output, false, out int read, out int written, out bool complete);
        if (complete || read != 2 || written != 2) return 4;
        if (decoder.GetChars(new byte[] { 0xf0, 0x9f }, output, false) != 0 ||
            decoder.GetChars(ReadOnlySpan<byte>.Empty, output, true) != 1 || output[0] != '�') return 5;
        if (!RetryDecoder()) return 6;
        Console.WriteLine("PASS binary and incremental text");
        return 0;
    }

    // A failed GetChars must leave the UTF-16 high surrogate available
    // for a retry, even if the replacement character fit in the buffer.
    static bool RetryDecoder()
    {
        var decoder = Encoding.Unicode.GetDecoder();
        char[] output = new char[1];
        byte[] high = [0, 0xd8];
        if (decoder.GetChars(high, output, false) != 0) return false;
        if (Catch.Run(() => decoder.GetChars(new byte[] { 65, 0 }, output, false))
            is not ArgumentException) return false;
        return decoder.GetChars(high, output, false) == 1 && output[0] == '�';
    }

    static bool RoundTrip(Encoding encoding)
    {
        const string text = "a😀λ";
        var encoder = encoding.GetEncoder();
        Span<byte> bytes = stackalloc byte[32];
        int count = encoder.GetBytes(text.AsSpan(0, 2), bytes, false);
        int rest = encoder.GetByteCount(text.AsSpan(2), true);
        if (encoder.GetBytes(text.AsSpan(2), bytes.Slice(count), true) != rest) return false;
        count += rest;
        var decoder = encoding.GetDecoder();
        Span<char> chars = stackalloc char[8];
        for (int split = 0; split <= count; split++)
        {
            int n = decoder.GetChars(bytes.Slice(0, split), chars, false);
            n += decoder.GetChars(bytes.Slice(split, count - split), chars.Slice(n), true);
            if (!chars.Slice(0, n).SequenceEqual(text.AsSpan())) return false;
        }
        return true;
    }
}
