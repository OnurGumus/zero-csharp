using System;

namespace System.IO
{
    public sealed class InvalidDataException(string message) : Exception(message);
}

namespace System.IO.Compression
{
    public enum CompressionMode { Decompress, Compress }
    public enum CompressionLevel { Optimal, Fastest, NoCompression, SmallestSize }

    internal enum Wrapper { Raw, GZip, ZLib }

    internal static class Checksum
    {
        // CRC-32, four bits at a time. The table is read-only IL data.
        static ReadOnlySpan<uint> Table =>
        [
            0, 0x1db71064, 0x3b6e20c8, 0x26d930ac, 0x76dc4190, 0x6b6b51f4, 0x4db26158, 0x5005713c,
            0xedb88320, 0xf00f9344, 0xd6d6a3e8, 0xcb61b38c, 0x9b64c2b0, 0x86d3d2d4, 0xa00ae278, 0xbdbdf21c
        ];

        internal static uint Update(uint crc, byte value)
        {
            crc ^= value;
            crc = (crc >> 4) ^ Table[(int)(crc & 15)];
            return (crc >> 4) ^ Table[(int)(crc & 15)];
        }

        internal static uint Crc32(uint crc, ReadOnlySpan<byte> bytes)
        {
            foreach (byte value in bytes) crc = Update(crc, value);
            return crc;
        }

        internal static uint Adler32(uint adler, ReadOnlySpan<byte> bytes)
        {
            uint a = adler & 65535, b = adler >> 16;
            foreach (byte value in bytes)
            {
                a = (a + value) % 65521;
                b = (b + a) % 65521;
            }
            return a | (b << 16);
        }
    }

    public abstract class CompressionStream : Stream
    {
        readonly Wrapper _wrapper;
        readonly bool _leaveOpen;
        readonly Deflater _writer;
        readonly Inflater _reader;
        bool _started, _done;
        uint _check, _size;
        public Stream BaseStream { get; private set; }

        internal CompressionStream(Stream stream, Wrapper wrapper, CompressionMode mode,
            CompressionLevel level, bool leaveOpen)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if ((uint)level > 3) throw new ArgumentOutOfRangeException(nameof(level));
            BaseStream = stream;
            _wrapper = wrapper;
            _leaveOpen = leaveOpen;
            if (mode == CompressionMode.Compress)
            {
                if (!stream.CanWrite) throw new ArgumentException("Stream does not support writing.");
                _writer = new Deflater(stream, level);
            }
            else if (mode == CompressionMode.Decompress)
            {
                if (!stream.CanRead) throw new ArgumentException("Stream does not support reading.");
                _reader = new Inflater(stream);
            }
            else throw new ArgumentOutOfRangeException(nameof(mode));
        }

        public override bool CanRead => BaseStream != null && _reader != null;
        public override bool CanWrite => BaseStream != null && _writer != null;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long length) => throw new NotSupportedException();

        void CheckOpen()
        {
            if (BaseStream == null) throw new ObjectDisposedException(nameof(CompressionStream));
        }

        void Update(ReadOnlySpan<byte> bytes)
        {
            if (_wrapper == Wrapper.GZip)
            {
                _size += (uint)bytes.Length;
                _check = Checksum.Crc32(_check, bytes);
            }
            else if (_wrapper == Wrapper.ZLib)
                _check = Checksum.Adler32(_check, bytes);
        }

        void StartWriting()
        {
            if (_started) return;
            _started = true;
            if (_wrapper == Wrapper.GZip)
            {
                _check = uint.MaxValue;
                BaseStream.Write([31,139,8,0,0,0,0,0,0,255]);
            }
            else if (_wrapper == Wrapper.ZLib)
            {
                _check = 1;
                BaseStream.Write([120,156]);
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            CheckOpen();
            if (_writer == null) throw new InvalidOperationException("Cannot write in decompression mode.");
            StartWriting();
            Update(buffer);
            _writer.Write(buffer);
        }

        public override void Flush()
        {
            CheckOpen();
            if (_writer == null) return;
            _writer.Flush();
            BaseStream.Flush();
        }

        static InvalidDataException Invalid() => new InvalidDataException("Invalid compression header or checksum.");

        int Next()
        {
            int value = BaseStream.ReadByte();
            return value < 0 ? throw Invalid() : value;
        }

        int HeaderByte()
        {
            int value = Next();
            _check = Checksum.Update(_check, (byte)value);
            return value;
        }

        void StartReading()
        {
            _started = true;
            if (_wrapper == Wrapper.ZLib)
            {
                int cmf = Next(), flags = Next();
                if ((cmf & 15) != 8 || cmf > 120 || (flags & 32) != 0 || (cmf * 256 + flags) % 31 != 0)
                    throw Invalid();
                _check = 1;
            }
            else if (_wrapper == Wrapper.GZip)
            {
                int first = BaseStream.ReadByte();
                if (first == -1) { _done = true; return; }
                _check = Checksum.Update(uint.MaxValue, (byte)first);
                if (first != 31 || HeaderByte() != 139 || HeaderByte() != 8) throw Invalid();
                int flags = HeaderByte();
                if (flags >= 32) throw Invalid();
                for (int i = 0; i < 6; i++) HeaderByte();
                if ((flags & 4) != 0)
                    for (int n = HeaderByte() + 256 * HeaderByte(); n > 0; n--) HeaderByte();
                if ((flags & 8) != 0) while (HeaderByte() != 0) { }
                if ((flags & 16) != 0) while (HeaderByte() != 0) { }
                if ((flags & 2) != 0 && Next() + 256 * Next() != (~_check & 65535)) throw Invalid();
                _check = uint.MaxValue;
                _size = 0;
            }
        }

        // gzip trailers are little-endian, zlib uses network byte order.
        void Trailer(uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                byte b = (byte)(value >> (8 * (_wrapper == Wrapper.GZip ? i : 3 - i)));
                if (_writer != null) BaseStream.WriteByte(b);
                else if (Next() != b) throw Invalid();
            }
        }

        void EndMember()
        {
            if (_wrapper == Wrapper.GZip) { Trailer(~_check); Trailer(_size); }
            if (_wrapper == Wrapper.ZLib) Trailer(_check);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            CheckOpen();
            if (_reader == null) throw new InvalidOperationException("Cannot read in compression mode.");
            while (!_done && !buffer.IsEmpty)
            {
                if (!_started) StartReading();
                if (_done) break;
                int n = _reader.Read(buffer);
                Update(buffer.Slice(0, n));
                if (_reader.Finished)
                {
                    EndMember();
                    if (_wrapper != Wrapper.GZip) _done = true;
                    else { _started = false; _reader.Reset(); }
                }
                if (n != 0) return n;
            }
            return 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (BaseStream == null) return;
            if (_writer != null)
            {
                StartWriting();
                _writer.Finish();
                EndMember();
            }
            if (!_leaveOpen) BaseStream.Dispose();
            BaseStream = null;
        }
    }

    public sealed class DeflateStream : CompressionStream
    {
        public DeflateStream(Stream stream, CompressionMode mode, bool leaveOpen = false)
            : base(stream, Wrapper.Raw, mode, CompressionLevel.Optimal, leaveOpen) { }
        public DeflateStream(Stream stream, CompressionLevel compressionLevel, bool leaveOpen = false)
            : base(stream, Wrapper.Raw, CompressionMode.Compress, compressionLevel, leaveOpen) { }
    }

    public sealed class GZipStream : CompressionStream
    {
        public GZipStream(Stream stream, CompressionMode mode, bool leaveOpen = false)
            : base(stream, Wrapper.GZip, mode, CompressionLevel.Optimal, leaveOpen) { }
        public GZipStream(Stream stream, CompressionLevel compressionLevel, bool leaveOpen = false)
            : base(stream, Wrapper.GZip, CompressionMode.Compress, compressionLevel, leaveOpen) { }
    }

    public sealed class ZLibStream : CompressionStream
    {
        public ZLibStream(Stream stream, CompressionMode mode, bool leaveOpen = false)
            : base(stream, Wrapper.ZLib, mode, CompressionLevel.Optimal, leaveOpen) { }
        public ZLibStream(Stream stream, CompressionLevel compressionLevel, bool leaveOpen = false)
            : base(stream, Wrapper.ZLib, CompressionMode.Compress, compressionLevel, leaveOpen) { }
    }
}
