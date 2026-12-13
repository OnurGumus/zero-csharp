extern alias zero;
using System;
using System.IO;
using Z = zero::System.IO.Compression;
using B = System.IO.Compression;

static Stream Codec(bool zero, int format, Stream stream, int level)
{
    bool read = level < 0;
    return (zero, format) switch
    {
        (true, 0) => read ? new Z.DeflateStream(stream, Z.CompressionMode.Decompress) : new Z.DeflateStream(stream, (Z.CompressionLevel)level, true),
        (true, 1) => read ? new Z.GZipStream(stream, Z.CompressionMode.Decompress) : new Z.GZipStream(stream, (Z.CompressionLevel)level, true),
        (true, 2) => read ? new Z.ZLibStream(stream, Z.CompressionMode.Decompress) : new Z.ZLibStream(stream, (Z.CompressionLevel)level, true),
        (false, 0) => read ? new B.DeflateStream(stream, B.CompressionMode.Decompress) : new B.DeflateStream(stream, (B.CompressionLevel)level, true),
        (false, 1) => read ? new B.GZipStream(stream, B.CompressionMode.Decompress) : new B.GZipStream(stream, (B.CompressionLevel)level, true),
        _ => read ? new B.ZLibStream(stream, B.CompressionMode.Decompress) : new B.ZLibStream(stream, (B.CompressionLevel)level, true)
    };
}

static void Check(Stream reader, byte[] expected)
{
    using var actual = new MemoryStream();
    reader.CopyTo(actual, 137);
    if (!actual.ToArray().AsSpan().SequenceEqual(expected)) throw new Exception("Wrong decoded bytes.");
}

static void Reject(Action test)
{
    try { test(); }
    catch (zero::System.IO.InvalidDataException) { return; }
    throw new Exception("Accepted corrupt input.");
}

var random = new Random(72);
foreach (int length in new[] { 0, 1, 2, 3, 258, 16383, 16384, 16385, 100000 })
foreach (int alphabet in new[] { 1, 19, 256 })
{
    var data = new byte[length];
    for (int i = 0; i < length; i++) data[i] = (byte)random.Next(alphabet);
    foreach (bool writeZero in new[] { false, true })
    for (int level = 0; level < 4; level++)
    {
        for (int format = 0; format < 3; format++)
        {
            using var encoded = new MemoryStream();
            using (var writer = Codec(writeZero, format, encoded, level))
            {
                int first = length / 3;
                writer.Write(data.AsSpan(0, first));
                if (level == 1) writer.Flush();
                writer.Write(data.AsSpan(first));
            }
            byte[] bytes = encoded.ToArray();
            using var reader = Codec(!writeZero, format, new MemoryStream(bytes), -1);
            Check(reader, data);
            if (!writeZero && format > 0)
            {
                bytes[^1] ^= 1;
                Reject(() => Codec(true, format, new MemoryStream(bytes), -1).CopyTo(Stream.Null));
            }
        }

        using var zip = new MemoryStream();
        const string name = "folder/héllo.txt";
        if (writeZero)
        {
            using var archive = new Z.ZipArchive(zip, Z.ZipArchiveMode.Create, true);
            using (var entry = archive.CreateEntry(name, (Z.CompressionLevel)level).Open()) entry.Write(data);
            archive.CreateEntry("empty");
        }
        else
        {
            using var archive = new B.ZipArchive(zip, B.ZipArchiveMode.Create, true);
            using (var entry = archive.CreateEntry(name, (B.CompressionLevel)level).Open()) entry.Write(data);
            archive.CreateEntry("empty");
        }
        zip.Position = 0;
        if (writeZero)
        {
            using var archive = new B.ZipArchive(zip);
            Check(archive.GetEntry(name).Open(), data);
            Check(archive.GetEntry("empty").Open(), []);
        }
        else
        {
            using var archive = new Z.ZipArchive(zip);
            Check(archive.GetEntry(name).Open(), data);
            Check(archive.GetEntry("empty").Open(), []);
        }
    }
}

// A flushed block must be readable before the sender closes the stream.
using (var output = new MemoryStream())
using (var writer = new Z.DeflateStream(output, Z.CompressionMode.Compress, true))
{
    writer.Write("flush"u8);
    writer.Flush();
    using var partial = new Z.DeflateStream(new MemoryStream(output.ToArray()), Z.CompressionMode.Decompress);
    byte[] buffer = new byte[128];
    int read = partial.Read(buffer);
    if (!buffer.AsSpan(0, read).SequenceEqual("flush"u8)) throw new Exception("Incomplete flush.");
}

// A stream can start near long.MaxValue. Reject the ZIP64 sentinel and
// signed overflow before even the 22-byte end record reaches the stream.
foreach (long position in new long[] { uint.MaxValue - 23L, uint.MaxValue - 22L, long.MaxValue })
{
    using var output = new PositionedStream(position);
    bool rejected = false;
    try { new Z.ZipArchive(output, Z.ZipArchiveMode.Create, true).Dispose(); }
    catch (NotSupportedException) { rejected = true; }
    bool fits = position == uint.MaxValue - 23L;
    if (rejected == fits || output.Length != (fits ? 22 : 0))
        throw new Exception("Wrong ZIP32 boundary.");
}

// Round-trip a forward-only ZIP output and corrupt a stored entry. The
// content checksum must be checked when the caller reads through EOF.
using (var zip = new MemoryStream())
{
    using (var archive = new Z.ZipArchive(new ForwardOnly(zip), Z.ZipArchiveMode.Create))
    {
        var item = archive.CreateEntry("a", Z.CompressionLevel.NoCompression);
        using (var stream = item.Open()) stream.Write("content"u8);
        try { _ = item.Length; throw new Exception("Reported length after opening for write."); }
        catch (InvalidOperationException) { }
        archive.CreateEntry("empty");
    }
    zip.Position = 0;
    using (var archive = new B.ZipArchive(zip, B.ZipArchiveMode.Read, true))
    {
        Check(archive.GetEntry("a").Open(), "content"u8.ToArray());
        if (archive.GetEntry("empty").CompressedLength != 0) throw new Exception("Compressed empty entry.");
    }
    byte[] bytes = zip.ToArray();
    bytes[31] ^= 1;
    Reject(() => new Z.ZipArchive(new MemoryStream(bytes)).GetEntry("a").Open().CopyTo(Stream.Null));
    bytes[^6] ^= 1; // Central directory offset.
    Reject(() => new Z.ZipArchive(new MemoryStream(bytes)));
}

using var concat = new MemoryStream();
for (int i = 0; i < 3; i++)
    using (var member = new B.GZipStream(concat, B.CompressionLevel.Optimal, true)) member.WriteByte((byte)i);
concat.Position = 0;
Check(new Z.GZipStream(concat, Z.CompressionMode.Decompress), [0,1,2]);
foreach (byte[] bad in new byte[][] { [7], [1,1,0,0,0], [3,2,0], [5,0,0,0], [255,255] })
    Reject(() => Codec(true, 0, new MemoryStream(bad), -1).CopyTo(Stream.Null));
Console.WriteLine("Compression and ZIP agree with .NET 11 in both directions.");

sealed class PositionedStream(long start) : MemoryStream
{
    public override long Position { get => start + base.Position; set => base.Position = value - start; }
}

sealed class ForwardOnly(Stream output) : Stream
{
    public override bool CanRead => false;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => output.Flush();
    public override void Write(byte[] bytes, int offset, int count) => output.Write(bytes, offset, count);
    public override int Read(byte[] bytes, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long length) => throw new NotSupportedException();
}
