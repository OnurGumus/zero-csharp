using System;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ZeroCSharp.Http")]

namespace System.IO.Compression;

// A streaming source can supply bytes already in memory without waiting
// for the network. A negative result here means "would block", not EOF.
internal interface IBufferedInput
{
    int ReadBufferedByte();
}

// Read only as many bits as each symbol needs. This also leaves the next
// byte (a trailer or the start of another stream) for the caller.
internal sealed class Inflater(Stream input)
{
    readonly byte[] _window = new byte[32768];
    readonly byte[] _lengths = new byte[320];
    readonly Tree _literal = new(288), _distance = new(32), _code = new(19);
    readonly IBufferedInput _buffered = input as IBufferedInput;
    ulong _pending;
    int _bits, _position, _available, _remaining, _back;
    bool _inBlock, _final;
    internal bool Finished { get; private set; }

    static InvalidDataException Invalid() => new InvalidDataException("Invalid DEFLATE data.");

    internal void Reset()
    {
        _available = _position = 0;
        _final = Finished = false;
    }

    // Commit a whole literal or length/distance pair at once. If the
    // input pauses mid-symbol, the next read retries from the same bits.
    // Two 15-bit codes plus 5 length and 13 distance bits need at most
    // 48 bits, with up to seven more from the last byte.
    int Peek(int count, ref int offset, bool partial)
    {
        while (_bits < offset + count)
        {
            int next = partial ? _buffered.ReadBufferedByte() : input.ReadByte();
            if (next < 0)
            {
                if (partial) return -1;
                throw Invalid();
            }
            _pending |= (ulong)next << _bits;
            _bits += 8;
        }
        int result = InflateBits.Extract(_pending, offset, count);
        offset += count;
        return result;
    }

    void Consume(int count)
    {
        _pending >>= count;
        _bits -= count;
    }

    int Bits(int count)
    {
        int offset = 0;
        int result = Peek(count, ref offset, false);
        Consume(offset);
        return result;
    }

    // Canonical Huffman codes, ordered first by length, then by symbol.
    sealed class Tree(int capacity)
    {
        readonly int[] _counts = new int[16], _symbols = new int[capacity];
        int _max;

        internal void Build(ReadOnlySpan<byte> lengths, bool codes = false)
        {
            _counts.AsSpan().Clear();
            _max = 0;
            foreach (byte length in lengths)
            {
                _counts[length]++;
                if (length > _max) _max = length;
            }
            Span<int> next = stackalloc int[16];
            int offset = 0, space = 1;
            for (int i = 1; i <= _max; i++)
            {
                next[i] = offset;
                offset += _counts[i];
                space = space * 2 - _counts[i];
                if (space < 0) throw Invalid();
            }
            // The distance alphabet can be empty if there are no matches.
            // A single one-bit code may also leave one unused bit pattern.
            if (space != 0 && (codes || _max > 1)) throw Invalid();
            for (int i = 0; i < lengths.Length; i++)
                if (lengths[i] != 0) _symbols[next[lengths[i]]++] = i;
        }

        internal int Read(Inflater reader, ref int offset, bool partial)
        {
            int index = 0, code = 0;
            for (int i = 1; i <= _max; i++)
            {
                int bit = reader.Peek(1, ref offset, partial);
                if (bit < 0) return -1;
                code = (code << 1) | bit;
                if (code < _counts[i]) return _symbols[index + code];
                code -= _counts[i];
                index += _counts[i];
            }
            throw Invalid();
        }
    }

    void FixedTrees()
    {
        _lengths.AsSpan(0, 144).Fill(8);
        _lengths.AsSpan(144, 112).Fill(9);
        _lengths.AsSpan(256, 24).Fill(7);
        _lengths.AsSpan(280, 8).Fill(8);
        _literal.Build(_lengths.AsSpan(0, 288));
        _lengths.AsSpan(0, 32).Fill(5);
        _distance.Build(_lengths.AsSpan(0, 32));
    }

    void DynamicTrees()
    {
        ReadOnlySpan<byte> order = [16,17,18,0,8,7,9,6,10,5,11,4,12,3,13,2,14,1,15];
        int literals = 257 + Bits(5), distances = 1 + Bits(5), codes = 4 + Bits(4);
        if (literals > 286 || distances > 30) throw Invalid();
        _lengths.AsSpan(0, 19).Clear();
        for (int i = 0; i < codes; i++) _lengths[order[i]] = (byte)Bits(3);
        _code.Build(_lengths.AsSpan(0, 19), codes: true);
        int at = 0, total = literals + distances;
        while (at < total)
        {
            int offset = 0;
            int symbol = _code.Read(this, ref offset, false);
            Consume(offset);
            if (symbol < 16)
            {
                _lengths[at++] = (byte)symbol;
                continue;
            }
            if (symbol == 16 && at == 0) throw Invalid();
            int n = symbol == 16 ? 3 + Bits(2) : symbol == 17 ? 3 + Bits(3) : 11 + Bits(7);
            if (n > total - at) throw Invalid();
            _lengths.AsSpan(at, n).Fill(symbol == 16 ? _lengths[at - 1] : (byte)0);
            at += n;
        }
        if (_lengths[256] == 0) throw Invalid();
        _literal.Build(_lengths.AsSpan(0, literals));
        _distance.Build(_lengths.AsSpan(literals, distances));
    }

    void StartBlock()
    {
        _final = Bits(1) != 0;
        switch (Bits(2))
        {
            case 0:
                _bits = 0;
                _pending = 0;
                _remaining = Bits(16);
                if (Bits(16) != 65535 - _remaining) throw Invalid();
                _back = 0;
                return;
            case 1: FixedTrees(); break;
            case 2: DynamicTrees(); break;
            default: throw Invalid();
        }
        _inBlock = true;
    }

    internal int Read(Span<byte> destination)
    {
        int written = 0;
        while (written < destination.Length)
        {
            bool partial = written != 0 && _buffered != null;
            byte value;
            int offset = 0;
            if (_remaining != 0)
            {
                if (_back == 0)
                {
                    int stored = Peek(8, ref offset, partial);
                    if (stored < 0) break;
                    Consume(offset);
                    value = (byte)stored;
                }
                else value = _window[(_position - _back) & 32767];
                _remaining--;
            }
            else if (!_inBlock)
            {
                // Checking the trailer can also require another network read.
                if (partial) break;
                if (_final)
                {
                    _bits = 0;
                    _pending = 0;
                    Finished = true;
                    break;
                }
                // Don't wait for the next block when the writer has flushed.
                if (written != 0) break;
                StartBlock();
                continue;
            }
            else
            {
                int symbol = _literal.Read(this, ref offset, partial);
                if (symbol < 0) break;
                if (symbol == 256)
                {
                    Consume(offset);
                    _inBlock = false;
                    continue;
                }
                if (symbol > 256)
                {
                    int i = symbol - 257;
                    if (i >= 29) throw Invalid();
                    int extra = Peek(Codes.LengthBits(i), ref offset, partial);
                    if (extra < 0) break;
                    int length = Codes.Length[i] + extra;
                    i = _distance.Read(this, ref offset, partial);
                    if (i < 0) break;
                    if (i >= 30) throw Invalid();
                    extra = Peek(Codes.DistanceBits(i), ref offset, partial);
                    if (extra < 0) break;
                    Consume(offset);
                    _remaining = length;
                    _back = Codes.Distance[i] + extra;
                    if (_back > _available) throw Invalid();
                    continue;
                }
                Consume(offset);
                value = (byte)symbol;
            }
            destination[written++] = _window[_position] = value;
            _position = (_position + 1) & 32767;
            if (_available < 32768) _available++;
        }
        return written;
    }
}
