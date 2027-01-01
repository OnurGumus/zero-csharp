using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BinaryDataSample;

public static class Program
{
    public static int Main()
    {
        var terms = SearchValues.Create(new[] { "world", "HELLO" }, StringComparison.OrdinalIgnoreCase);
        if (!terms.Contains("hello") || terms.Contains("ell") ||
            "!Hello world".AsSpan().IndexOfAny(terms) != 1 ||
            !"WORLD".AsSpan().ContainsAny(terms)) return 30;
        Span<char> output = stackalloc char[2];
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
        decoder.Convert("abλ"u8, output, false, out int read, out int written, out bool complete);
        if (complete || read != 2 || written != 2) return 4;
        if (decoder.GetChars(new byte[] { 0xf0, 0x9f }, output, false) != 0 ||
            decoder.GetChars(ReadOnlySpan<byte>.Empty, output, true) != 1 || output[0] != '�') return 5;
        if (!RetryDecoder()) return 6;
        if (!Characters(Encoding.UTF8) || !Characters(Encoding.Unicode) ||
            !Characters(Encoding.BigEndianUnicode) || !Characters(Encoding.UTF32)) return 7;
        if (!CharacterErrors()) return 8;
        if (!ShortReads()) return 9;
        if (!LongStrings()) return 10;
        if (!Places()) return 11;
        if (!Segments()) return 12;
        if (!Strict()) return 13;
        if (!BigEndian()) return 14;
        Console.WriteLine("PASS binary and incremental text");
        return 0;
    }

    // Where a strict encoding found the bad bytes: counted from the start of
    // the block they came in, and below zero if in an earlier one.
    static bool Places()
    {
        var utf8 = new UTF8Encoding(false, true);
        foreach (var (bad, index) in new[] { (10, 10), (127, 127), (140, 12) })
        {
            var bytes = new byte[302];
            bytes[0] = 0xac;
            bytes[1] = 2;
            bytes[2 + bad] = 0xff;
            using var reader = new BinaryReader(new MemoryStream(bytes), utf8);
            if (Catch.Run(() => reader.ReadString()) is not
                DecoderFallbackException e || e.Index != index) return false;
        }
        return Place(utf8, [0xe2], [0x82, 0x61]) == -1 &&
            Place(new UTF32Encoding(false, false, true),
                [0x61, 0, 0, 0, 0, 0], [0x11, 0]) == -2 &&
            Place(new UnicodeEncoding(false, false, true),
                [0x61, 0, 0, 0xdc], []) == 2 &&
            Place(new UnicodeEncoding(false, false, true),
                [0x61, 0, 0, 0xd8, 0x61, 0], []) == 4;
    }

    // A refused character leaves neither bytes in the stream nor half a
    // character in the encoder or decoder.
    static bool Strict()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("a\ud800".AsSpan());
        if (!stream.ToArray().AsSpan().SequenceEqual("a\ufffd"u8)) return false;
        var utf8 = new UTF8Encoding(false, true);
        using var strict = new BinaryWriter(stream, utf8, true);
        string bad = new string('a', 100) + "\ud800";
        if (Catch.Run(() => strict.Write(bad.AsSpan())) is not EncoderFallbackException ||
            stream.Length != 4) return false;
        var encoder = utf8.GetEncoder();
        var decoder = utf8.GetDecoder();
        var bytes = new byte[8];
        var chars = new char[8];
        encoder.GetBytes(['\ud83d'], 0, 1, bytes, 0, false);
        decoder.GetChars([0xe2], 0, 1, chars, 0, false);
        return Catch.Run(() => encoder.GetBytes(['x'], 0, 1, bytes, 0, false))
                is EncoderFallbackException &&
            encoder.GetBytes(['y'], 0, 1, bytes, 0, true) == 1 && bytes[0] == 'y' &&
            Catch.Run(() => decoder.GetChars([0x82, 0xac, 0xff], 0, 3, chars, 0, false))
                is DecoderFallbackException &&
            decoder.GetChars([0x62], 0, 1, chars, 0, true) == 1 && chars[0] == 'b';
    }

    // A decimal's bytes don't go through an override of Write(int).
    sealed class BigEndianWriter(Stream stream) : BinaryWriter(stream)
    {
        public override void Write(int value) =>
            base.Write(BinaryPrimitives.ReverseEndianness(value));
    }

    static bool BigEndian()
    {
        using var stream = new MemoryStream();
        using var writer = new BigEndianWriter(stream);
        writer.Write(1);
        writer.Write(1.5m);
        stream.Position = 3;
        using var reader = new BinaryReader(stream);
        // Clearing a string[] rented as an object[] is no type error.
        ArrayPool<object>.Shared.Return(new string[16], true);
        return reader.ReadByte() == 1 && reader.ReadDecimal() == 1.5m;
    }

    static bool Segments()
    {
        var segment = new ArraySegment<byte>([1, 2, 3], 1, 2);
        IList<byte> list = segment, none = default(ArraySegment<byte>);
        list[1] = 9;
        return segment[1] == 9 && list[0] == 2 &&
            Catch.Run(() => segment.CopyTo(new byte[3], 4))
                is ArgumentException and not ArgumentOutOfRangeException &&
            Catch.Run(() => segment.CopyTo(new byte[3], -1))
                is ArgumentOutOfRangeException &&
            Catch.Run(() => _ = none[0]) is InvalidOperationException;
    }

    static int Place(Encoding encoding, byte[] first, byte[] second)
    {
        var decoder = encoding.GetDecoder();
        var output = new char[8];
        var error = Catch.Run(() =>
        {
            decoder.GetChars(first, 0, first.Length, output, 0, false);
            decoder.GetChars(second, 0, second.Length, output, 0, true);
        });
        return error is DecoderFallbackException e ? e.Index : 100;
    }

    static bool LongStrings()
    {
#if !ZERO_DOTNET
        // Zero rents the first free slot. The host pool makes no such promise.
        var pool = ArrayPool<char>.Shared;
        char[] first = pool.Rent(130), second = pool.Rent(500);
        pool.Return(first);
        pool.Return(second);
#endif
        // Longer than one read of the stream.
        var bytes = new byte[259];
        bytes[0] = 0x81;
        bytes[1] = 2;
        bytes[2] = 0xff;
        using var stream = new MemoryStream(bytes);
        using var reader = new BinaryReader(stream, new UTF8Encoding(false, true));
        using var shortReader = new BinaryReader(new OneByteStream([0x81, 2, 1]));
        if (Catch.Run(() => reader.ReadString()) is not DecoderFallbackException ||
            Catch.Run(() => shortReader.ReadString()) is not EndOfStreamException) return false;
        // A string cut short still consumes what there was of it.
        foreach (int length in new[] { 14, 257, 3000 })
        {
            using var cut = new MemoryStream();
            using var writer = new BinaryWriter(cut);
            writer.Write7BitEncodedInt(length);
            writer.Write(new byte[13]);
            cut.Position = 0;
            using var cutReader = new BinaryReader(cut);
            if (Catch.Run(() => cutReader.ReadString()) is not EndOfStreamException ||
                cut.Position != cut.Length) return false;
        }
        bytes[2] = (byte)'a';
        stream.Position = 0;
        string text = reader.ReadString();
        // A length that lies takes no memory: 2 GB of text, and none comes.
        using var liar = new BinaryReader(
            new OneByteStream([0xff, 0xff, 0xff, 0xff, 7]));
        if (Catch.Run(() => liar.ReadString()) is not EndOfStreamException)
            return false;
        // The rest of a character may follow the text.
        byte[] split = [2, 0xe2, 0x82, 0xac];
        using var late = new BinaryReader(new OneByteStream(split));
        if (late.ReadString() != "" || late.ReadChar() != '€') return false;
#if !ZERO_DOTNET
        // Every read above gave its buffers back, failed or not.
        char[] small = pool.Rent(130), large = pool.Rent(500);
        pool.Return(small);
        pool.Return(large);
        if (!ReferenceEquals(first, small) || !ReferenceEquals(second, large))
            return false;
#endif
        return text.Length == 257 && text[0] == 'a';
    }

    static bool Characters(Encoding encoding)
    {
        Span<char> pair = stackalloc char[2];
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, encoding, true))
        {
            writer.Write('λ');
            writer.Write("a😀Z".AsSpan());
            writer.Write(0x12345678);
            writer.Write("end".AsSpan());
        }
        stream.Position = 0;
        using var reader = new BinaryReader(stream, encoding);
        if (reader.PeekChar() != 'λ' || reader.PeekChar() != 'λ' ||
            stream.Position != 0 || reader.ReadChar() != 'λ' || reader.Read() != 'a')
            return false;
        if (reader.Read(pair) != 2 || !pair.SequenceEqual("😀".AsSpan())) return false;
        char[] chars = ['.', '.', '.'];
        if (reader.Read(chars, 1, 1) != 1 || new string(chars) != ".Z." ||
            reader.ReadInt32() != 0x12345678 || new string(reader.ReadChars(8)) != "end")
            return false;
        return reader.PeekChar() == -1 && reader.Read() == -1 &&
            reader.Read(pair) == 0 && reader.ReadChars(1).Length == 0 &&
            Catch.Run(() => reader.ReadChar()) is EndOfStreamException;
    }

    static bool CharacterErrors()
    {
        using var stream = new MemoryStream("😀"u8.ToArray());
        using var reader = new BinaryReader(stream);
        if (Catch.Run(() => reader.ReadChar()) is not ArgumentException ||
            stream.Position != 0) return false;
        using var strict = new BinaryReader(new MemoryStream([0xFF]), new UTF8Encoding(false, true));
        if (Catch.Run(() => strict.PeekChar()) is not DecoderFallbackException ||
            strict.BaseStream.Position != 0) return false;
        if (Catch.Run(() => reader.ReadChars(-1)) is not ArgumentOutOfRangeException ||
            Catch.Run(() => reader.Read(new char[2], 1, 2)) is not ArgumentException) return false;
        reader.Dispose();
        return Catch.Run(() => reader.PeekChar()) is ObjectDisposedException &&
            Catch.Run(() => reader.ReadChars(0)) is ObjectDisposedException;
    }

    static bool ShortReads()
    {
        using var reader = new BinaryReader(new OneByteStream("α😀z"u8.ToArray()));
        if (reader.PeekChar() != -1 || new string(reader.ReadChars(3)) != "α😀" ||
            reader.ReadChar() != 'z') return false;
        using var stream = new MemoryStream();
        stream.WriteByte(0xCE);
        stream.Position = 0;
        using var partial = new BinaryReader(stream);
        // The first read leaves half of a UTF-8 character in the decoder.
        // SAFETY: the reader and its decoder belong to the outer allocator.
        Arena arena = Arena.Create(1024);
        int result;
        unsafe
        {
            using (arena.AllocateObjectsHere()) result = partial.Read();
            arena.Destroy();
        }
        stream.WriteByte(0xBB);
        stream.Position = 1;
        return result == -1 && partial.ReadChar() == 'λ';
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

sealed class OneByteStream(byte[] data) : MemoryStream(data)
{
    public override bool CanSeek => false;
    public override int Read(Span<byte> buffer) =>
        base.Read(buffer.Length > 1 ? buffer.Slice(0, 1) : buffer);
}
