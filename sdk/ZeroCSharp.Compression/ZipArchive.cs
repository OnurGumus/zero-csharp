using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace System.IO.Compression;

public enum ZipArchiveMode { Read, Create, Update }

public sealed class ZipArchiveEntry
{
    internal readonly byte[] EncodedName;
    internal CompressionLevel Level;
    internal long Offset, Size, PackedSize;
    internal bool Started;
    public ZipArchive Archive { get; }
    public string FullName { get; }
    public string Name => FullName.Substring(FullName.LastIndexOf('/') + 1);
    public long Length => Started ? throw Writing() : Size;
    public long CompressedLength => Started ? throw Writing() : PackedSize;
    static InvalidOperationException Writing() =>
        new InvalidOperationException("Length is unavailable once an entry has been opened for writing.");
    public uint Crc32 { get; internal set; }
    internal int Method => Level == CompressionLevel.NoCompression ? 0 : 8;

    internal ZipArchiveEntry(ZipArchive archive, string name, byte[] encoded, CompressionLevel level)
    {
        Archive = archive;
        FullName = name;
        EncodedName = encoded;
        Level = level;
    }

    public Stream Open() => Archive.Open(this);
    public override string ToString() => FullName;
}

// Single-disk, classic ZIP. The central directory has the authoritative sizes,
// so we can read both patched local headers and trailing data descriptors.
public sealed class ZipArchive : IDisposable
#if !NET
    , IHasCollectionHome
#endif
{
#if !NET
    // The archive writes every name again when it closes, even if the
    // scope in which the entry was created is already gone.
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
#endif
    const uint Local = 0x04034b50, Central = 0x02014b50, End = 0x06054b50;
    readonly Stream _stream;
    readonly bool _leaveOpen;
    readonly List<ZipArchiveEntry> _entries = new();
    ZipArchiveEntry _pending;
    EntryStream _active;
    bool _disposed;
    long _offset, _directory;
    public ZipArchiveMode Mode { get; }

    public ZipArchive(Stream stream, ZipArchiveMode mode = ZipArchiveMode.Read, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
        _leaveOpen = leaveOpen;
        Mode = mode;
        if (mode == ZipArchiveMode.Read)
        {
            if (!stream.CanRead || !stream.CanSeek)
                throw new ArgumentException("ZIP input must be readable and seekable.");
            ReadDirectory();
        }
        else if (mode == ZipArchiveMode.Create)
        {
            if (!stream.CanWrite) throw new ArgumentException("ZIP output must be writable.");
            _offset = stream.CanSeek ? stream.Position : 0;
        }
        else throw new NotSupportedException("Only reading and creating ZIP archives are supported.");
    }

    internal void CheckOpen()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ZipArchive));
    }

    public IReadOnlyList<ZipArchiveEntry> Entries
    {
        get
        {
            CheckOpen();
            if (Mode != ZipArchiveMode.Read) throw new NotSupportedException();
            return _entries;
        }
    }

    public ZipArchiveEntry GetEntry(string entryName)
    {
        ArgumentNullException.ThrowIfNull(entryName);
        var entries = Entries;
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].FullName == entryName) return entries[i];
        return null;
    }

    static InvalidDataException Invalid() => new InvalidDataException("Invalid or unsupported ZIP archive.");
    static int U16(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(i));
    static uint U32(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(i));
    static void Put16(Span<byte> b, int i, int n) => BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(i), (ushort)n);
    static void Put32(Span<byte> b, int i, long n) => BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(i), (uint)n);

    void ReadDirectory()
    {
        long length = _stream.Length;
        byte[] tail = new byte[(int)Math.Min(length, 65535 + 22)];
        _stream.Position = length - tail.Length;
        _stream.ReadExactly(tail);
        int end = tail.Length - 22;
        while (end >= 0 && (U32(tail, end) != End || end + 22 + U16(tail, end + 20) != tail.Length)) end--;
        if (end < 0 || U32(tail, end + 4) != 0) throw Invalid();
        int count = U16(tail, end + 10);
        _directory = U32(tail, end + 16);
        long limit = length - tail.Length + end;
        if (count == 65535 || U16(tail, end + 8) != count ||
            _directory + U32(tail, end + 12) != limit) throw Invalid();
        _stream.Position = _directory;
        Span<byte> h = stackalloc byte[46];
        for (int i = 0; i < count; i++)
        {
            if (limit - _stream.Position < 46) throw Invalid();
            _stream.ReadExactly(h);
            int method = U16(h, 10), size = U16(h, 28), skip = U16(h, 30) + U16(h, 32);
            if (U32(h, 0) != Central || (U16(h, 8) & ~0x080e) != 0 || U16(h, 34) != 0 ||
                (method != 0 && method != 8) || size + skip > limit - _stream.Position) throw Invalid();
            byte[] name = new byte[size];
            _stream.ReadExactly(name);
            _stream.Position += skip;
            var entry = new ZipArchiveEntry(this, Encoding.UTF8.GetString(name), name,
                method == 0 ? CompressionLevel.NoCompression : CompressionLevel.Optimal)
            {
                Offset = U32(h, 42), Size = U32(h, 24), PackedSize = U32(h, 20), Crc32 = U32(h, 16)
            };
            if (entry.Length == uint.MaxValue || entry.CompressedLength == uint.MaxValue ||
                entry.Offset + 30 + entry.CompressedLength > _directory ||
                (method == 0 && entry.Length != entry.CompressedLength)) throw Invalid();
            _entries.Add(entry);
        }
        if (_stream.Position != limit) throw Invalid();
    }

    Stream OpenRead(ZipArchiveEntry entry)
    {
        _stream.Position = entry.Offset;
        Span<byte> h = stackalloc byte[30];
        _stream.ReadExactly(h);
        long start = entry.Offset + 30 + U16(h, 26) + U16(h, 28);
        if (U32(h, 0) != Local || U16(h, 8) != entry.Method || (U16(h, 6) & ~0x080e) != 0 ||
            U16(h, 26) != entry.EncodedName.Length || start + entry.CompressedLength > _directory)
            throw Invalid();
        foreach (byte value in entry.EncodedName)
            if (_stream.ReadByte() != value) throw Invalid();
        var slice = new SliceStream(_stream, start, entry.CompressedLength);
        Stream contents = entry.Method == 0 ? slice : new DeflateStream(slice, CompressionMode.Decompress);
        return new EntryStream(entry, contents, slice);
    }

    public ZipArchiveEntry CreateEntry(string entryName, CompressionLevel compressionLevel = CompressionLevel.Optimal)
    {
        CheckOpen();
        if (Mode != ZipArchiveMode.Create) throw new NotSupportedException();
        if (string.IsNullOrEmpty(entryName)) throw new ArgumentException("An entry needs a name.");
        if ((uint)compressionLevel > 3) throw new ArgumentOutOfRangeException(nameof(compressionLevel));
#if !NET
        using var home = _home.Enter();
        if (home.Changed) entryName = new string(entryName.AsSpan());
#endif
        byte[] name = Encoding.UTF8.GetBytes(entryName);
        if (name.Length > 65535 || _entries.Count >= 65534) throw new NotSupportedException("ZIP format limit.");
        if (_active != null) throw new IOException("Close the current entry before creating another.");
        FinishPending();
        _pending = new ZipArchiveEntry(this, entryName, name, compressionLevel);
        _entries.Add(_pending);
        return _pending;
    }

    void FinishPending()
    {
        if (_pending == null) return;
        // An unopened entry is stored empty, with no DEFLATE stream.
        _pending.Level = CompressionLevel.NoCompression;
        Open(_pending).Dispose();
    }

    void Output(ReadOnlySpan<byte> bytes)
    {
        if (!Zip32.CanAppendZipData(_offset, bytes.Length)) throw new NotSupportedException("ZIP64 is unsupported.");
        _stream.Write(bytes);
        _offset += bytes.Length;
    }

    static void Sizes(Span<byte> record, ZipArchiveEntry entry)
    {
        Put32(record, 0, entry.Crc32);
        Put32(record, 4, entry.PackedSize);
        Put32(record, 8, entry.Size);
    }

    void Header(ZipArchiveEntry entry, bool directory)
    {
        Span<byte> h = stackalloc byte[46];
        h.Clear();
        Put32(h, 0, directory ? Central : Local);
        if (directory)
        {
            Put16(h, 4, 20);
            Put32(h, 42, entry.Offset);
            Sizes(h.Slice(16), entry);
        }
        int start = directory ? 6 : 4;
        Put16(h, start, 20);
        Put16(h, start + 2, 0x0808); // UTF-8, data descriptor
        Put16(h, start + 4, entry.Method);
        Put16(h, start + 8, 33); // 1980-01-01
        Put16(h, start + 22, entry.EncodedName.Length);
        Output(h.Slice(0, directory ? 46 : 30));
        Output(entry.EncodedName);
    }

    internal Stream Open(ZipArchiveEntry entry)
    {
        CheckOpen();
        if (Mode == ZipArchiveMode.Read) return OpenRead(entry);
        if (entry.Started) throw new IOException("An entry can only be written once.");
        entry.Started = true;
        _pending = null;
        entry.Offset = _offset;
        Header(entry, false);
#if !NET
        // Dispose also closes an entry left open by the caller.
        using var home = _home.Enter();
#endif
        Stream sink = new OutputStream(this);
        if (entry.Method == 8) sink = new DeflateStream(sink, entry.Level);
        return _active = new EntryStream(entry, sink, null);
    }

    void Finish(ZipArchiveEntry entry)
    {
        entry.PackedSize = _offset - entry.Offset - 30 - entry.EncodedName.Length;
        Span<byte> descriptor = stackalloc byte[16];
        Put32(descriptor, 0, 0x08074b50);
        Sizes(descriptor.Slice(4), entry);
        Output(descriptor);
        _active = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (Mode == ZipArchiveMode.Create)
        {
            _active?.Dispose();
            FinishPending();
            long start = _offset;
            foreach (var entry in _entries) Header(entry, true);
            Span<byte> end = stackalloc byte[22];
            end.Clear();
            Put32(end, 0, End);
            Put16(end, 8, _entries.Count);
            Put16(end, 10, _entries.Count);
            Put32(end, 12, _offset - start);
            Put32(end, 16, start);
            Output(end);
        }
        _disposed = true;
        if (!_leaveOpen) _stream.Dispose();
    }

    abstract class ForwardStream : Stream
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long length) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            return Read(buffer.AsSpan(offset, count));
        }
        public override void Write(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            Write(buffer.AsSpan(offset, count));
        }
        public override int Read(Span<byte> buffer) => throw new NotSupportedException();
        public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();
        public override void Flush() { }
    }

    sealed class OutputStream(ZipArchive archive) : ForwardStream
    {
        public override bool CanRead => false;
        public override bool CanWrite => true;
        public override void Write(ReadOnlySpan<byte> buffer) => archive.Output(buffer);
        public override void Flush() => archive._stream.Flush();
    }

    // Independent cursors let the caller interleave reads from two entries.
    sealed class SliceStream(Stream input, long start, long length) : ForwardStream
    {
        long _at;
        // An inflater's input is read one byte at a time. Reposition the
        // shared archive stream once per buffer, even with interleaved reads.
        readonly byte[] _buffer = new byte[(int)Math.Min(length, 4096)];
        int _index, _end;
        public long Remaining => length - _at + (_end - _index);
        public override int ReadByte()
        {
            if (_index == _end)
            {
                _index = 0;
                _end = ReadSource(_buffer);
                if (_end == 0) return -1;
            }
            return _buffer[_index++];
        }
        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override int Read(Span<byte> buffer)
        {
            if (_index == _end) return ReadSource(buffer);
            int n = Math.Min(buffer.Length, _end - _index);
            _buffer.AsSpan(_index, n).CopyTo(buffer);
            _index += n;
            return n;
        }
        int ReadSource(Span<byte> buffer)
        {
            if (input.Position != start + _at) input.Position = start + _at;
            int n = input.Read(buffer.Slice(0, (int)Math.Min(buffer.Length, length - _at)));
            _at += n;
            return n;
        }
    }

    sealed class EntryStream(ZipArchiveEntry entry, Stream data, SliceStream slice) : ForwardStream
    {
        bool _closed;
        long _read;
        uint _crc = uint.MaxValue;
        public override bool CanRead => !_closed && slice != null;
        public override bool CanWrite => !_closed && slice == null;
        public override void Flush() => data.Flush();

        public override int Read(Span<byte> buffer)
        {
            entry.Archive.CheckOpen();
            if (!CanRead) throw new NotSupportedException();
            if (buffer.IsEmpty) return 0;
            int n = data.Read(buffer.Slice(0, (int)Math.Min(buffer.Length, entry.Length - _read + 1)));
            _read += n;
            _crc = Checksum.Crc32(_crc, buffer.Slice(0, n));
            if (_read > entry.Length || (n == 0 && (_read != entry.Length ||
                ~_crc != entry.Crc32 || slice.Remaining != 0))) throw Invalid();
            return n;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!CanWrite) throw new NotSupportedException();
            if (!Zip32.CanAppendZipData(entry.Size, buffer.Length)) throw new NotSupportedException("ZIP64 is unsupported.");
            data.Write(buffer);
            _crc = Checksum.Crc32(_crc, buffer);
            entry.Size += buffer.Length;
        }

        protected override void Dispose(bool disposing)
        {
            if (_closed) return;
            _closed = true;
            data.Dispose();
            if (slice == null)
            {
                entry.Crc32 = ~_crc;
                entry.Archive.Finish(entry);
            }
        }
    }
}

public static class ZipFile
{
    public static ZipArchive OpenRead(string archiveFileName) => Open(archiveFileName, ZipArchiveMode.Read);

    public static ZipArchive Open(string archiveFileName, ZipArchiveMode mode)
    {
        if (mode == ZipArchiveMode.Read)
            return new ZipArchive(new FileStream(archiveFileName, FileMode.Open, FileAccess.Read));
        if (mode == ZipArchiveMode.Create)
            return new ZipArchive(new FileStream(archiveFileName, FileMode.CreateNew, FileAccess.Write), mode);
        throw new NotSupportedException();
    }
}

public static class ZipFileExtensions
{
    public static ZipArchiveEntry CreateEntryFromFile(this ZipArchive destination, string sourceFileName,
        string entryName, CompressionLevel compressionLevel = CompressionLevel.Optimal)
    {
        using var input = new FileStream(sourceFileName, FileMode.Open, FileAccess.Read);
        var entry = destination.CreateEntry(entryName, compressionLevel);
        using var output = entry.Open();
        input.CopyTo(output);
        return entry;
    }

    public static void ExtractToFile(this ZipArchiveEntry source, string destinationFileName, bool overwrite = false)
    {
        using var input = source.Open();
        using var output = new FileStream(destinationFileName, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write);
        input.CopyTo(output);
    }
}
