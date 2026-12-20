using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace System.IO;

/// <summary>Little-endian primitives and byte-length-prefixed strings.</summary>
public class BinaryWriter : IDisposable
{
    private readonly Stream _stream;
    private readonly Encoding _encoding;
    private readonly bool _leaveOpen;
    private bool _disposed;

    public BinaryWriter(Stream output) : this(output, new UTF8Encoding(false, true)) { }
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
    public virtual void Write(sbyte value) => Write(unchecked((byte)value));
    public virtual void Write(byte[] buffer) => Write(buffer, 0, buffer?.Length ?? 0);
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
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        foreach (int part in bits) Write(part);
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
        Write(chars);
    }
    public virtual void Write(char[] chars) => Write(chars, 0, chars?.Length ?? 0);
    public virtual void Write(char[] chars, int index, int count) =>
        Write(new ReadOnlySpan<char>(chars ?? throw new ArgumentNullException(nameof(chars)), index, count));
    public virtual void Write(ReadOnlySpan<char> chars)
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
        Write(value.AsSpan());
    }
}

public class BinaryReader : IDisposable
{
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
    public virtual int Read(byte[] buffer, int index, int count) => Input.Read(buffer, index, count);
    public virtual int Read(Span<byte> buffer) => Input.Read(buffer);
    public virtual byte[] ReadBytes(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        byte[] data = new byte[count];
        int read = Input.ReadAtLeast(data, count, false);
        return read == count ? data : data.AsSpan(0, read).ToArray();
    }
    public virtual byte ReadByte()
    {
        int value = Input.ReadByte();
        return value < 0 ? throw new EndOfStreamException() : (byte)value;
    }
    public virtual sbyte ReadSByte() => unchecked((sbyte)ReadByte());
    public virtual bool ReadBoolean() => ReadByte() != 0;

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
        Span<int> bits = stackalloc int[4];
        for (int i = 0; i < 4; i++) bits[i] = ReadInt32();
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

    public virtual string ReadString()
    {
        int length = Read7BitEncodedInt();
        if (length < 0) throw new IOException("Invalid string length.");
        if (length == 0) return string.Empty;
        if (length <= 256)
        {
            Span<byte> bytes = stackalloc byte[length];
            Input.ReadExactly(bytes);
            return _encoding.GetString(bytes);
        }
        if (Input.CanSeek && length > Input.Length - Input.Position) throw new EndOfStreamException();
        byte[] rented = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            Input.ReadExactly(rented, 0, length);
            return _encoding.GetString(rented, 0, length);
        }
        finally { ArrayPool<byte>.Shared.Return(rented); }
    }
}
