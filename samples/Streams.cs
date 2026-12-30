// Example: streams (lib/Streams.cs): System.IO.Stream, MemoryStream and
// FileStream, as .NET has them, with their memory from an arena. Writes
// streams.tmp and append.tmp in the current directory and deletes them again.
// Exit code = number of failed checks.
// Build: ./build.sh Streams

using System;
using System.IO;

namespace StreamsSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    const string Name = "streams.tmp"; // 8.3, for DOS
    const string Log = "append.tmp";

    static void Section(string section)
    {
        Out.Line($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Out.Line($"  failed: {name}");
        }
    }

    static bool Same(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                return false;
        return true;
    }

    // docs:arena
    // Opens the file, adds one record and closes it. The stream and its
    // buffer are in the arena, and are freed when the block ends.
    static void AddRecord(Arena work, ReadOnlySpan<byte> record)
    {
        Arena.ObjectScope scope;
        // SAFETY: the stream is closed, and nothing leaves the block.
        unsafe { scope = work.OpenObjectScope(); }
        using (scope)
        {
            using var file = new FileStream(Name, FileMode.Append);
            file.Write(record);
        }
    }
    // docs:end

    // docs:any-stream
    // Code that takes a Stream works with any of them.
    static long CountBytes(Stream stream)
    {
        Span<byte> chunk = stackalloc byte[64];
        long total = 0;
        int n;
        while ((n = stream.Read(chunk)) > 0)
            total += n;
        return total;
    }
    // docs:end

    // The file's bytes, read back with File.
    static bool FileHolds(string path, ReadOnlySpan<byte> expected)
    {
        Arena arena = Arena.Create(4096);
        bool same;
        unsafe
        {
            // SAFETY: bytes isn't used after the arena is destroyed.
            same = File.TryReadAllBytes(arena, path, out Span<byte> bytes) && Same(bytes, expected);
            arena.Destroy();
        }
        return same;
    }

    // A StreamWriter with a buffer smaller than a piece of text writes the
    // same bytes as the encoding does, surrogate pairs at every boundary.
    static bool SmallBufferWritesAll()
    {
        var chars = new char[1000];
        for (int i = 0; i < chars.Length; i++)
            chars[i] = i % 7 == 3 ? '\uD83D' : i % 7 == 4 ? '\uDE00' : (char)('a' + i % 26);
        string text = new string(chars);
        var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, System.Text.Encoding.Unicode, bufferSize: 16, leaveOpen: true))
            writer.Write(text);
        byte[] written = stream.ToArray();
        byte[] expected = System.Text.Encoding.Unicode.GetBytes(text);
        if (written.Length != expected.Length + 2)
            return false;
        for (int i = 0; i < expected.Length; i++)
            if (written[i + 2] != expected[i])
                return false;
        return true;
    }

    // What a StreamWriter writes of "hé" in an encoding (null: its default), in hex.
    static string Written(System.Text.Encoding? encoding)
    {
        var stream = new MemoryStream();
        using (var writer = encoding == null ? new StreamWriter(stream) : new StreamWriter(stream, encoding))
            writer.Write("h\u00E9");
        byte[] bytes = stream.ToArray();
        var text = new System.Text.StringBuilder();
        foreach (byte b in bytes)
        {
            if (text.Length > 0)
                text.Append(' ');
            text.Append(b.ToString("X2"));
        }
        return text.ToString();
    }

    public static int Main()
    {
        File.Delete(Name);
        File.Delete(Log);

        // docs:memory
        // A MemoryStream grows as it's written; Position moves through it.
        var memory = new MemoryStream();
        memory.Write("hello, "u8);
        memory.Write("world"u8);
        memory.Position = 7;
        Span<byte> word = stackalloc byte[5];
        memory.ReadExactly(word); // "world"
        // docs:end
        Check("read back", Same(word, "world"u8));
        Check("length", memory.Length == 12 && memory.Position == 12);
        Check("ToArray", Same(memory.ToArray(), "hello, world"u8));
        Check("AsSpan", Same(memory.AsSpan(), "hello, world"u8));
        Check("at the end", memory.ReadByte() == -1 && memory.Read(word) == 0);
        memory.Seek(-5, SeekOrigin.End);
        memory.WriteByte((byte)'W');
        Check("WriteByte", Same(memory.AsSpan(), "hello, World"u8));
        memory.Position = 14;
        memory.WriteByte((byte)'!');
        Check("a gap is zeroed", memory.Length == 15 && memory.AsSpan()[12] == 0 && memory.AsSpan()[13] == 0);
        memory.SetLength(5);
        Check("SetLength", Same(memory.AsSpan(), "hello"u8) && memory.Position == 5);
        Check("capacity grew", memory.Capacity >= 15);
        var copy = new MemoryStream();
        memory.WriteTo(copy);
        Check("WriteTo", Same(copy.AsSpan(), "hello"u8));
        memory.Position = 0;
        Span<byte> more = stackalloc byte[8];
        Check("ReadAtLeast at the end", memory.ReadAtLeast(more, 8, throwOnEndOfStream: false) == 5);

        // Growing an outer stream in a temporary scope must not put the
        // new buffer in the scope, even when the input comes from it.
        var outer = new MemoryStream();
        Arena scratch = Arena.Create(4096);
        bool outside;
        unsafe
        {
            // SAFETY: the stream copies the input and keeps its own buffer.
            using (scratch.AllocateObjectsHere())
            {
                byte[] input = [1, 2, 3];
                nuint start = scratch.Used;
                outer.Write(input);
                outside = scratch.Used == start;
            }
            scratch.Destroy();
        }
        Check("growth in a temporary scope", outside && outer.Length == 3 && outer.AsSpan()[2] == 3);

        // docs:fixed
        // Over a byte[] you give it, a MemoryStream never grows: memory is
        // bounded, and writing past the end throws NotSupportedException.
        byte[] room = new byte[16];
        var bounded = new MemoryStream(room);
        bounded.Write("sixteen bytes!!!"u8); // exactly full
        // docs:end
        Check("fixed: full", bounded.Length == 16 && Same(room, "sixteen bytes!!!"u8));
        Check("fixed: a read-only one", !new MemoryStream(room, writable: false).CanWrite);
        Check("fixed: a slice", Same(new MemoryStream(room, 8, 5).ToArray(), "bytes"u8));
        memory.Dispose();
        Check("disposed", !memory.CanRead && !memory.CanWrite);
        Section("MemoryStream");

        // docs:file-stream
        // A FileStream writes through its buffer, and seeks, reads and
        // writes in the same file.
        using (var file = new FileStream(Name, FileMode.Create))
        {
            file.Write("0123456789"u8);
            file.Position = 4;
            file.Write("--"u8);
            file.Seek(0, SeekOrigin.Begin);
            Span<byte> start = stackalloc byte[6];
            file.ReadExactly(start); // "0123--"
        }
        // docs:end
        Check("written", FileHolds(Name, "0123--6789"u8));
        using (var file = new FileStream(Name, FileMode.Open, FileAccess.ReadWrite))
        {
            Check("length", file.Length == 10 && file.Position == 0);
            Span<byte> three = stackalloc byte[3];
            file.ReadExactly(three);
            // A read buffers ahead; a write then goes where the reading got to.
            file.Write("ab"u8);
            Check("position after both", file.Position == 5);
            Check("read on", file.ReadByte() == '-');
            file.Seek(0, SeekOrigin.End);
            file.WriteByte((byte)'!');
            Check("length grew", file.Length == 11);
            Check("can all", file.CanRead && file.CanWrite && file.CanSeek);
        }
        Check("mixed", FileHolds(Name, "012ab-6789!"u8));
        using (var file = new FileStream(Name, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0))
        {
            Check("unbuffered", CountBytes(file) == 11 && !file.CanWrite);
        }
        // A write bigger than the buffer goes straight to the file.
        byte[] big = new byte[10_000];
        for (int i = 0; i < big.Length; i++)
            big[i] = (byte)i;
        using (var file = new FileStream(Name, FileMode.Truncate, FileAccess.Write, FileShare.None, bufferSize: 64))
        {
            file.Write("start"u8);
            file.Write(big);
            file.Write("end"u8);
        }
        using (var file = new FileStream(Name, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64))
        {
            Check("big", file.Length == 10_008);
            var back = new MemoryStream();
            file.CopyTo(back);
            Check("CopyTo", back.Length == 10_008 && Same(back.AsSpan().Slice(5, 10_000), big));
        }
        Section("FileStream");

        // docs:modes
        // Append writes at the end; CreateNew won't replace a file. TryOpen
        // says why a file wouldn't open, rather than ending the program.
        using (var log = new FileStream(Log, FileMode.Append))
            log.Write("one\n"u8);
        using (var log = new FileStream(Log, FileMode.Append))
            log.Write("two\n"u8);
        bool opened = FileStream.TryOpen(Log, FileMode.CreateNew,
            FileAccess.Write, out FileStream? stream, out FileError error);
        // opened is false, and error is FileError.AlreadyExists
        // docs:end
        Check("appended", FileHolds(Log, "one\ntwo\n"u8));
        Check("CreateNew refused", !opened && stream == null && error != FileError.None);
        Check("missing", !FileStream.TryOpen("none.tmp", FileMode.Open, FileAccess.Read, out _, out error) && error != FileError.None);
        File.Delete(Log);
        using (var made = new FileStream(Log, FileMode.OpenOrCreate, FileAccess.ReadWrite))
        {
            Check("OpenOrCreate made it", made.Length == 0);
            made.Write("x"u8);
        }
        using (var kept = new FileStream(Log, FileMode.OpenOrCreate, FileAccess.Read))
            Check("OpenOrCreate kept it", kept.Length == 1);
        using (var appending = new FileStream(Log, FileMode.Append))
            Check("append starts at the end, and can seek", appending.CanSeek && appending.Position == appending.Length && appending.Length == 1);
        Section("File modes");

        // Inside an arena's AllocateObjectsHere scope a stream, and its
        // buffer, come from the arena. Dispose the stream before the arena
        // goes: what's still buffered is written then.
        Arena arena = Arena.Create(16 * 1024);
        nuint before = arena.Used;
        unsafe
        {
            // SAFETY: the stream is disposed before the arena is destroyed.
            using (arena.AllocateObjectsHere())
            using (var file = new FileStream(Name, FileMode.Create,
                FileAccess.Write, FileShare.None, bufferSize: 8192))
            {
                file.Write("from the arena"u8);
            }
        }
        nuint used = arena.Used - before; // over 8192: the buffer
        unsafe { arena.Destroy(); } // SAFETY: nothing from it is used after this
        Check("the buffer came from the arena", used >= 8192 && used < 9000);
        Check("written out on Dispose", FileHolds(Name, "from the arena"u8));

        File.Delete(Name);
        // docs:arena-use
        Arena work = Arena.Create(8 * 1024);   // made once
        for (int i = 0; i < 3; i++)
            AddRecord(work, "saved\n"u8);
        // docs:end
        Check("each record's stream is freed", work.Used == 0);
        Check("every record is in the file", FileHolds(Name, "saved\nsaved\nsaved\n"u8));
        Section("Arena");

        Check("Null reads nothing", CountBytes(Stream.Null) == 0);
        Stream.Null.Write("gone"u8);
        Check("any stream", CountBytes(new MemoryStream(room)) == 16);
        using (var writer = new StreamWriter(Name))
            writer.Write("hé");
        using (var reader = new StreamReader(Name))
            Check("path constructors truncate and read UTF-8", reader.ReadToEnd() == "hé");
        File.Delete(Name);
        File.Delete(Log);
        Check("cleaned up", !File.Exists(Name) && !File.Exists(Log));
        Section("Stream");

        // StreamWriter writes in its encoding, with that encoding's byte order
        // mark at the start of an empty stream (none for new StreamWriter(s)).
        Check("StreamWriter: UTF-8 without a mark by default", Written(null) == "68 C3 A9");
        Check("StreamWriter: Encoding.UTF8 marks", Written(System.Text.Encoding.UTF8) == "EF BB BF 68 C3 A9");
        Check("StreamWriter: UTF8Encoding(false) doesn't", Written(new System.Text.UTF8Encoding(false)) == "68 C3 A9");
        Check("StreamWriter: UTF-16", Written(System.Text.Encoding.Unicode) == "FF FE 68 00 E9 00");
        Check("StreamWriter: UTF-16 through a small buffer", SmallBufferWritesAll());
        Section("StreamWriter");

        // StringWriter formats with its provider, or with what a subclass's
        // FormatProvider gives. (Writes once closed throw: Catches checks that.)
        var comma = new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = "," };
        var text = new StringWriter(comma);
        text.Write(1.5);
        text.Write("|{0}|", 2.5);
        text.Write((object)3.5);
        Check("StringWriter: its format provider", text.ToString() == "1,5|2,5|3,5");
        var own = new CommaWriter();
        own.Write(1.5);
        own.WriteLine("|{0}", 2.5);
        Check("StringWriter: a subclass's FormatProvider", own.ToString() == "1,5|2,5" + own.NewLine);
        Section("StringWriter");

        return s_failures;
    }
}

// A writer whose FormatProvider is its own, not the constructor's.
class CommaWriter : StringWriter
{
    static readonly System.Globalization.NumberFormatInfo s_comma =
        new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = "," };

    public override IFormatProvider FormatProvider => s_comma;
}
