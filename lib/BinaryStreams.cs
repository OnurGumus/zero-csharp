using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using System.Collections.Generic;

namespace System.IO;

/// <summary>Little-endian primitives and byte-length-prefixed strings.</summary>
public class BinaryWriter : IDisposable
{
    private readonly Stream _stream;
    private readonly Encoding _encoding;
    private readonly bool _leaveOpen;
    private bool _disposed;

    public BinaryWriter(Stream output) : this(output, new UTF8Encoding(false)) { }
    public BinaryWriter(Stream output, Encoding encoding, bool leaveOpen = false)
    {
        _stream = output ?? throw new ArgumentNullException(nameof(output));
        _encoding = encoding ?? throw new ArgumentNullException(nameof(encoding));
        if (!output.CanWrite) throw new ArgumentException("Stream was not writable.", nameof(output));
        _leaveOpen = leaveOpen;
    }

    public virtual Stream BaseStream { get { Flush(); return _stream; } }
    public virtual void Flush() => _stream.Flush();
    public virtual long Seek(int offset, SeekOrigin origin) => _stream.Seek(offset, origin);
    public virtual void Close() => Dispose();
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_leaveOpen) Flush();
        else _stream.Dispose();
    }

    public virtual void Write(bool value) => _stream.WriteByte(value ? (byte)1 : (byte)0);
    public virtual void Write(byte value) => _stream.WriteByte(value);
    public virtual void Write(sbyte value) => _stream.WriteByte(unchecked((byte)value));
    public virtual void Write(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        _stream.Write(buffer, 0, buffer.Length);
    }
    public virtual void Write(byte[] buffer, int index, int count) => _stream.Write(buffer, index, count);
    public virtual void Write(ReadOnlySpan<byte> buffer) => _stream.Write(buffer);

    public virtual void Write(short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(Half value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteHalfLittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(float value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(double value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(bytes, value);
        _stream.Write(bytes);
    }

    public virtual void Write(decimal value)
    {
        // Not through Write(int): a class may have made that big-endian.
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        Span<byte> bytes = stackalloc byte[16];
        for (int i = 0; i < 4; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(i * 4), bits[i]);
        _stream.Write(bytes);
    }

    public void Write7BitEncodedInt(int value) => WriteEncoded(unchecked((uint)value));
    public void Write7BitEncodedInt64(long value) => WriteEncoded(unchecked((ulong)value));
    private void WriteEncoded(ulong value)
    {
        while (value >= 128)
        {
            Write((byte)((value & 127) | 128));
            value >>= 7;
        }
        Write((byte)value);
    }

    public virtual void Write(char value)
    {
        if (char.IsSurrogate(value)) throw new ArgumentException("A single surrogate is not valid.");
        Span<char> chars = stackalloc char[1];
        chars[0] = value;
        WriteText(chars);
    }
    public virtual void Write(char[] chars)
    {
        ArgumentNullException.ThrowIfNull(chars);
        Write(new ReadOnlySpan<char>(chars));
    }
    public virtual void Write(char[] chars, int index, int count) =>
        Write(new ReadOnlySpan<char>(chars ?? throw new ArgumentNullException(nameof(chars)), index, count));
    public virtual void Write(ReadOnlySpan<char> chars)
    {
        // An encoding that throws does it before any of the text is written.
        if (chars.Length > 64) _encoding.GetByteCount(chars);
        WriteText(chars);
    }
    private void WriteText(ReadOnlySpan<char> chars)
    {
        Span<byte> buffer = stackalloc byte[256];
        while (!chars.IsEmpty)
        {
            int n = Math.Min(chars.Length, 64);
            if (n < chars.Length && char.IsHighSurrogate(chars[n - 1])) n--;
            int written = _encoding.GetBytes(chars.Slice(0, n), buffer);
            _stream.Write(buffer.Slice(0, written));
            chars = chars.Slice(n);
        }
    }
    public virtual void Write(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Write7BitEncodedInt(_encoding.GetByteCount(value));
        WriteText(value.AsSpan());
    }
}

/// <summary>Reads binary values, encoded characters and byte-length-prefixed strings.</summary>
public class BinaryReader : IDisposable
#if !ZERO_DOTNET
    , IHasCollectionHome
#endif
{
#if !ZERO_DOTNET
    // The first character read may happen inside a shorter-lived arena.
    private CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
#endif
    private Decoder? _decoder;
    private readonly Stream _stream;
    private readonly Encoding _encoding;
    private readonly bool _leaveOpen;
    private bool _disposed;
    public BinaryReader(Stream input) : this(input, Encoding.UTF8) { }
    public BinaryReader(Stream input, Encoding encoding, bool leaveOpen = false)
    {
        _stream = input ?? throw new ArgumentNullException(nameof(input));
        _encoding = encoding ?? throw new ArgumentNullException(nameof(encoding));
        if (!input.CanRead) throw new ArgumentException("Stream was not readable.", nameof(input));
        _leaveOpen = leaveOpen;
    }
    public virtual Stream BaseStream => _stream;
    private Stream Input => _disposed ? throw new ObjectDisposedException(nameof(BinaryReader)) : _stream;
    public virtual void Close() => Dispose();
    public void Dispose()
    {
        if (!_disposed && !_leaveOpen) _stream.Dispose();
        _disposed = true;
    }
    private bool Utf16 => _encoding.CodePage == 1200 || _encoding.CodePage == 1201;

    private Decoder CharacterDecoder
    {
        get
        {
            if (_decoder != null) return _decoder;
#if !ZERO_DOTNET
            using var home = _home.Enter();
#endif
            return _decoder = _encoding.GetDecoder();
        }
    }

    /// <summary>Returns the next character without advancing a seekable stream,
    /// or -1 at the end or when the stream cannot seek.</summary>
    public virtual int PeekChar()
    {
        Stream stream = Input;
        if (!stream.CanSeek) return -1;
        long position = stream.Position;
        int value = Read();
        stream.Position = position;
        return value;
    }

    /// <summary>Reads one UTF-16 code unit, or -1 at the end of the stream.</summary>
    public virtual int Read()
    {
        Stream stream = Input;
        var state = new SingleRead { Reader = this };
        if (!stream.CanSeek) return ReadOne(ref state.Decoding);
        long position = stream.Position;
        // A native throw skips catch and finally blocks. Recover here so
        // a failed single-character decode can put the bytes back.
        Exception? error = Catch.Run(ref state, SingleRead.Decode);
        if (error != null)
        {
            if (state.Decoding) stream.Position = position;
            throw error;
        }
        return state.Value;
    }

    private struct SingleRead
    {
        internal BinaryReader Reader;
        internal int Value;
        internal bool Decoding;
        internal static readonly CatchAction<SingleRead> Decode =
            static (ref SingleRead state) => state.Value = state.Reader.ReadOne(ref state.Decoding);
    }

    private int ReadOne(ref bool decoding)
    {
        Decoder decoder = CharacterDecoder;
        Span<byte> bytes = stackalloc byte[2];
        Span<char> character = stackalloc char[1];
        while (true)
        {
            int first = _stream.ReadByte();
            if (first < 0) return -1;
            bytes[0] = (byte)first;
            int count = 1;
            if (Utf16)
            {
                int second = _stream.ReadByte();
                if (second >= 0) bytes[count++] = (byte)second;
            }
            decoding = true;
            int written = decoder.GetChars(bytes.Slice(0, count), character, false);
            decoding = false;
            if (written != 0) return character[0];
        }
    }

    public virtual char ReadChar()
    {
        int value = Read();
        return value < 0 ? throw new EndOfStreamException() : (char)value;
    }

    public virtual int Read(char[] buffer, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (index > buffer.Length - count) throw new ArgumentException("Invalid offset or count.");
        return ReadCharacters(new Span<char>(buffer, index, count));
    }

    public virtual int Read(Span<char> buffer) => ReadCharacters(buffer);

    public virtual char[] ReadChars(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        _ = Input;
        if (count == 0) return Array.Empty<char>();
        char[] chars = new char[count];
        int read = ReadCharacters(chars);
        return read == count ? chars : chars.AsSpan(0, read).ToArray();
    }

    // Keep incomplete scalars across short reads. Never flush at EOF:
    // a later read may supply the remaining bytes.
    private int ReadCharacters(Span<char> buffer)
    {
        Stream stream = Input;
        if (buffer.IsEmpty) return 0;
#if ZERO_DOTNET
        // The host decoder doesn't expose pending state. Reserve room
        // after the first chunk even when it ended on a scalar boundary.
        bool pending = _decoder != null;
#endif
        Decoder decoder = CharacterDecoder;
        Span<byte> bytes = stackalloc byte[BinaryReadBounds.BufferSize];
        int written = 0;
        while (written < buffer.Length)
        {
#if !ZERO_DOTNET
            bool pending = decoder.HasState;
#endif
            int count = BinaryReadBounds.NextBlock(buffer.Length - written, Utf16, pending);
            int read = stream.Read(bytes.Slice(0, count));
            if (read == 0) break;
            written += decoder.GetChars(bytes.Slice(0, read), buffer.Slice(written), false);
#if ZERO_DOTNET
            pending = true;
#endif
        }
        return written;
    }

    public virtual int Read(byte[] buffer, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (index > buffer.Length - count) throw new ArgumentException("Invalid offset or count.");
        return Input.Read(buffer, index, count);
    }
    public virtual int Read(Span<byte> buffer) => Input.Read(buffer);
    public virtual byte[] ReadBytes(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        byte[] data = new byte[count];
        int read = Input.ReadAtLeast(data, count, false);
        return read == count ? data : data.AsSpan(0, read).ToArray();
    }
    public virtual byte ReadByte() => NextByte();
    private byte NextByte()
    {
        int value = Input.ReadByte();
        return value < 0 ? throw new EndOfStreamException() : (byte)value;
    }
    public virtual sbyte ReadSByte() => unchecked((sbyte)NextByte());
    public virtual bool ReadBoolean() => NextByte() != 0;

    public virtual short ReadInt16()
    {
        Span<byte> bytes = stackalloc byte[2];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadInt16LittleEndian(bytes);
    }

    public virtual ushort ReadUInt16()
    {
        Span<byte> bytes = stackalloc byte[2];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadUInt16LittleEndian(bytes);
    }

    public virtual int ReadInt32()
    {
        Span<byte> bytes = stackalloc byte[4];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadInt32LittleEndian(bytes);
    }

    public virtual uint ReadUInt32()
    {
        Span<byte> bytes = stackalloc byte[4];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }

    public virtual long ReadInt64()
    {
        Span<byte> bytes = stackalloc byte[8];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadInt64LittleEndian(bytes);
    }

    public virtual ulong ReadUInt64()
    {
        Span<byte> bytes = stackalloc byte[8];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }

    public virtual Half ReadHalf()
    {
        Span<byte> bytes = stackalloc byte[2];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadHalfLittleEndian(bytes);
    }

    public virtual float ReadSingle()
    {
        Span<byte> bytes = stackalloc byte[4];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadSingleLittleEndian(bytes);
    }

    public virtual double ReadDouble()
    {
        Span<byte> bytes = stackalloc byte[8];
        Input.ReadExactly(bytes);
        return BinaryPrimitives.ReadDoubleLittleEndian(bytes);
    }

    public virtual decimal ReadDecimal()
    {
        Span<byte> bytes = stackalloc byte[16];
        Input.ReadExactly(bytes);
        Span<int> bits = stackalloc int[4];
        for (int i = 0; i < 4; i++) bits[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(i * 4));
        if ((bits[3] & 0x7f00ffff) != 0 || ((bits[3] >> 16) & 255) > 28)
            throw new IOException("Decimal byte array constructor requires valid decimal bytes.");
        return new decimal(bits);
    }

    public int Read7BitEncodedInt() => unchecked((int)ReadEncoded(32));
    public long Read7BitEncodedInt64() => unchecked((long)ReadEncoded(64));
    private ulong ReadEncoded(int bits)
    {
        ulong result = 0;
        for (int shift = 0; shift < bits; shift += 7)
        {
            byte b = ReadByte();
            if (bits - shift <= 7 && b >= (1 << (bits - shift)))
                throw new FormatException("Too many bytes in what should have been a 7-bit encoded integer.");
            result |= (ulong)(b & 127) << shift;
            if (b < 128) return result;
        }
        throw new FormatException();
    }

    /// <summary>Reads a length and that many bytes of text.</summary>
    // The length comes from the stream, so no memory is taken for text that
    // hasn't arrived. As in .NET, text read in one go stands alone, and
    // otherwise a scalar cut off at its end waits for the next read.
    public virtual string ReadString()
    {
        Stream stream = Input;
        int length = Read7BitEncodedInt();
        if (length < 0) throw new IOException("BinaryReader encountered an invalid string length of " +
            length.ToString() + " characters.");
        if (length == 0) return string.Empty;
        Span<byte> bytes = stackalloc byte[BinaryReadBounds.BufferSize];
        int read = stream.Read(bytes.Slice(0, Math.Min(length, bytes.Length)));
        if (read == length) return _encoding.GetString(bytes.Slice(0, read));
        // Native throws skip finally. Keep the loan outside the recovery
        // boundary so a short read or a failed decode also releases it.
        var pool = ArrayPool<char>.Shared;
        var state = new StringRead { Reader = this, Length = length, Read = read };
        bytes.CopyTo(state.Bytes);
        state.Text = pool.Rent(_encoding.GetMaxCharCount(bytes.Length));
        Exception? error = Catch.Run(ref state, StringRead.Decode);
        pool.Return(state.Text);
        if (error != null) throw error;
        return state.Result!;
    }

    [InlineArray(BinaryReadBounds.BufferSize)]
    private struct Block { private byte _first; }

    private struct StringRead
    {
        internal BinaryReader Reader;
        internal int Length;            // bytes still to decode
        internal int Read;              // the bytes in Bytes
        internal Block Bytes;
        // On loan, Count of them used.
        [ScopeSafe("a StringRead is a local of one ReadString call, which gives the buffer back", nameof(Grow))]
        internal char[] Text;
        internal int Count;
        internal string? Result;

        internal static readonly CatchAction<StringRead> Decode = static (ref StringRead state) =>
        {
            Decoder decoder = state.Reader.CharacterDecoder;
            Span<byte> bytes = state.Bytes;
            int most = state.Reader._encoding.GetMaxCharCount(bytes.Length);
            while (state.Read != 0)
            {
                if (state.Text.Length - state.Count < most) state.Grow();
                state.Count += decoder.GetChars(bytes.Slice(0, state.Read),
                    state.Text.AsSpan(state.Count), false);
                state.Length -= state.Read;
                if (state.Length == 0)
                {
                    state.Result = new string(state.Text, 0, state.Count);
                    return;
                }
                state.Read = state.Reader._stream.Read(bytes.Slice(0, Math.Min(state.Length, bytes.Length)));
            }
            throw new EndOfStreamException();
        };

        private void Grow()
        {
            char[] larger = ArrayPool<char>.Shared.Rent(checked(Text.Length * 2));
            Text.AsSpan(0, Count).CopyTo(larger);
            ArrayPool<char>.Shared.Return(Text);
            Text = larger;
        }
    }
}
