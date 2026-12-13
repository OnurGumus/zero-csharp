using System;

namespace System.IO.Compression;

// RFC 1951, sections 3.2.5 and 3.2.6. Both codecs use the same ranges.
internal static class Codes
{
    internal static ReadOnlySpan<ushort> Length =>
        [3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258];
    internal static ReadOnlySpan<ushort> Distance =>
        [1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,
         2049,3073,4097,6145,8193,12289,16385,24577];
    internal static int LengthBits(int i) => i < 8 || i == 28 ? 0 : i / 4 - 1;
    internal static int DistanceBits(int i) => i < 4 ? 0 : i / 2 - 1;
}

// Each block is independent. Keep the last position for each three-byte
// prefix, then emit the longest match there or one literal. Stage the bits
// so incompressible blocks can be sent verbatim instead.
internal sealed class Deflater
{
    const int BlockSize = 16384;
    readonly Stream _output;
    readonly byte[] _block = new byte[BlockSize];
    readonly ushort[] _positions;
    // Nine bits per literal, plus the previous block's partial byte and
    // the two block codes. A three-byte match uses at most 25 bits.
    readonly byte[] _encoded = new byte[BlockSize * 9 / 8 + 8];
    int _count, _used, _bits, _pending;

    internal Deflater(Stream output, CompressionLevel level)
    {
        _output = output;
        if (level != CompressionLevel.NoCompression)
            _positions = new ushort[level == CompressionLevel.Fastest ? 2048 : 8192];
    }

    void Bits(int value, int width)
    {
        _pending |= value << _bits;
        _bits += width;
        while (_bits >= 8)
        {
            _encoded[_used++] = (byte)_pending;
            _pending >>= 8;
            _bits -= 8;
        }
    }

    void Code(int code, int width)
    {
        int backwards = 0;
        for (int i = 0; i < width; i++, code >>= 1)
            backwards = (backwards << 1) | (code & 1);
        Bits(backwards, width);
    }

    void Symbol(int value)
    {
        if (value <= 143) Code(48 + value, 8);
        else if (value <= 255) Code(400 + value - 144, 9);
        else if (value <= 279) Code(value - 256, 7);
        else Code(192 + value - 280, 8);
    }

    void Match(int length, int distance)
    {
        int i = 0;
        while (i < 28 && length >= Codes.Length[i + 1]) i++;
        Symbol(257 + i);
        Bits(length - Codes.Length[i], Codes.LengthBits(i));
        i = 0;
        while (i < 29 && distance >= Codes.Distance[i + 1]) i++;
        Code(i, 5);
        Bits(distance - Codes.Distance[i], Codes.DistanceBits(i));
    }

    void FixedBlock(bool final)
    {
        Bits(final ? 3 : 2, 3);
        _positions.AsSpan().Clear();
        int at = 0;
        while (at < _count)
        {
            if (_count - at >= 3)
            {
                int hash = ((_block[at] * 251 + _block[at + 1]) * 251 + _block[at + 2])
                    & (_positions.Length - 1);
                int previous = _positions[hash] - 1;
                _positions[hash] = (ushort)(at + 1);
                if (previous >= 0)
                {
                    int n = 0, max = Math.Min(258, _count - at);
                    while (n < max && _block[previous + n] == _block[at + n]) n++;
                    if (n >= 3)
                    {
                        Match(n, at - previous);
                        at += n;
                        continue;
                    }
                }
            }
            Symbol(_block[at++]);
        }
        Symbol(256);
    }

    void Align()
    {
        if (_bits != 0) Bits(0, 8 - _bits);
    }

    void Block(bool final, bool stored = false)
    {
        int oldBits = _bits, oldPending = _pending;
        _used = 0;
        if (!stored && _positions != null)
        {
            FixedBlock(final);
            if (_used <= _count + 4)
            {
                if (final) Align();
                _output.Write(_encoded, 0, _used);
                _count = 0;
                return;
            }
            _bits = oldBits;
            _pending = oldPending;
            _used = 0;
        }
        Bits(final ? 1 : 0, 3);
        Align();
        Bits(_count, 16);
        Bits(65535 - _count, 16);
        _output.Write(_encoded, 0, _used);
        if (_count != 0) _output.Write(_block, 0, _count);
        _count = 0;
    }

    internal void Write(ReadOnlySpan<byte> source)
    {
        while (!source.IsEmpty)
        {
            if (_count == BlockSize) Block(false);
            int n = Math.Min(source.Length, BlockSize - _count);
            source.Slice(0, n).CopyTo(_block.AsSpan(_count));
            _count += n;
            source = source.Slice(n);
        }
    }

    internal void Flush()
    {
        if (_count == 0) return;
        Block(false);
        // A byte-aligned sync point. The reader can see all the input so far.
        Block(false, stored: true);
    }

    internal void Finish() => Block(true);
}
