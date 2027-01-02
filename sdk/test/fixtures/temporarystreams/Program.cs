#nullable enable annotations
using System;
using System.IO;

static class Program
{
    const string Name = "round.tmp";

    // docs:count-lines
    static int CountLines(string path)
    {
        using var scope = Temporary.Open();
        using var file = File.OpenRead(path);
        using var reader = new StreamReader(file);
        int count = 0;
        while (reader.ReadLine() != null)
            count++;
        return count;
    }
    // docs:end

    // docs:edit
    static void Edit(string path)
    {
        Span<byte> start = stackalloc byte[6];
        using var scope = Temporary.Open();
        using var file = new FileStream(path, FileMode.Create);
        file.Write("0123456789"u8);
        file.Position = 4;
        file.Write("--"u8);
        file.Seek(0, SeekOrigin.Begin);
        file.ReadExactly(start);
    }
    // docs:end

    // docs:append
    static void AddRecord(string path, ReadOnlySpan<byte> record)
    {
        using var scope = Temporary.Open();
        using var file = new FileStream(path, FileMode.Append);
        file.Write(record);
    }
    // docs:end

    // docs:write-log
    static void WriteLog(string path)
    {
        using var scope = Temporary.Open();
        using var writer = new StreamWriter(File.Create(path));
        writer.WriteLine("one");
        writer.WriteLine("two");
    }
    // docs:end

    // docs:add-line
    static void AddLine(string path)
    {
        using var scope = Temporary.Open();
        using var writer = new StreamWriter(File.OpenAppend(path));
        writer.WriteLine("three");
    }
    // docs:end

    // docs:write-lines
    static void WriteLines(string path, string[] lines)
    {
        using var scope = Temporary.Open();
        using var writer = new StreamWriter(File.Create(path));
        foreach (string line in lines)
        {
            writer.Write(line);
            writer.Write("\n");
        }
    }
    // docs:end

    // docs:leave-open
    static bool ReadBack()
    {
        using var scope = Temporary.Open();
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, leaveOpen: true))
            writer.WriteLine("hello");
        stream.Position = 0;
        using var reader = new StreamReader(stream);
        return reader.ReadLine() == "hello";
    }
    // docs:end

    // docs:copy
    static void Copy(string source, string destination)
    {
        using var scope = Temporary.Open();
        using var input = File.OpenRead(source);
        using var output = File.Create(destination);
        input.CopyTo(output);
    }
    // docs:end

    static bool RoundTrip(string text)
    {
        using var scope = Temporary.Open();
        using var from = new MemoryStream();
        using var to = new MemoryStream();
        using TextWriter writer = new StreamWriter(from, leaveOpen: true);
        writer.Write(text);
        writer.Flush();
        from.Position = 0;
        from.CopyTo(to, 73);
        to.Position = 0;
        using var reader = new StreamReader(to, leaveOpen: true);
        return reader.ReadToEnd() == text;
    }

    // docs:first-byte
    static int FirstByte(string path)
    {
        using var scope = Temporary.Open();
        if (!FileStream.TryOpen(path, FileMode.Open, FileAccess.Read,
                out var stream, out _, 64)) return -1;
        using (stream) return stream.ReadByte();
    }
    // docs:end

#if OUTPUT
    static FileStream? BadOpen(string path)
    {
        using var scope = Temporary.Open();
        FileStream.TryOpen(path, FileMode.Open, FileAccess.Read,
            out var stream, out _, 64);
        return stream;
    }

    static void BadWriter(Stream outside)
    {
        using var scope = Temporary.Open();
        using var writer = new StreamWriter(outside);
    }

    static void BadEncoding(System.Text.Encoding encoding)
    {
        using var scope = Temporary.Open();
        using var writer = new StreamWriter(new MemoryStream(), encoding);
    }

    static void BadCopy(Stream outside, bool useLocal)
    {
        using var scope = Temporary.Open();
        using var input = new MemoryStream();
        input.CopyTo(useLocal ? new MemoryStream() : outside);
    }

    static void BadSource(Stream outside)
    {
        using var scope = Temporary.Open();
        outside.CopyTo(new MemoryStream(), 16);
    }

    static StreamWriter BadReturn()
    {
        using var scope = Temporary.Open();
        return new StreamWriter(new MemoryStream());
    }
#endif

    // docs:print
    static void PrintLog(string path)
    {
        using var scope = Temporary.Open();
        using var file = File.OpenRead(path);
        using var reader = new StreamReader(file);
        string? line;
        while ((line = reader.ReadLine()) != null)
            Console.WriteLine(line);
    }
    // docs:end

    // docs:memory
    static void ReadWord(byte[] word)
    {
        using var scope = Temporary.Open();
        using var memory = new MemoryStream();
        memory.Write("hello, "u8);
        memory.Write("world"u8);
        memory.Position = 7;
        memory.ReadExactly(word, 0, 5);
    }
    // docs:end

    // docs:fixed
    static void Fill(byte[] room)
    {
        using var scope = Temporary.Open();
        using var bounded = new MemoryStream(room);
        bounded.Write("sixteen bytes!!!"u8);
    }
    // docs:end

    static int InMemory()
    {
        using var scope = Temporary.Open();
        using var data = new MemoryStream();
        data.Write("hello"u8);
        data.Position = 0;
        using var reader = new StreamReader(data, leaveOpen: true);
        return reader.ReadToEnd().Length;
    }

#if RETAIN || MERGE
    sealed class RetainingStream : MemoryStream
    {
        public byte[] Saved;
        public override int Read(byte[] buffer, int offset, int count)
        {
            Saved = buffer;
            return 0;
        }
    }

    // Borrowing a stream doesn't guarantee that its override won't keep
    // the reader's temporary array. Disposing the reader doesn't help.
    static void Read([BorrowedMut] Stream outer, bool local)
    {
        using var scope = Temporary.Open();
#if MERGE
        Stream stream = local ? new MemoryStream() : outer;
#else
        Stream stream = outer;
#endif
        using var reader = new StreamReader(stream, leaveOpen: true);
        reader.ReadLine();
    }
#elif ESCAPE
    static string saved;
    static void Save()
    {
        using var scope = Temporary.Open();
        using var file = File.OpenRead(Name);
        using var reader = new StreamReader(file);
        saved = reader.ReadLine();
    }
#elif LATE
    static string Late()
    {
        using var scope = Temporary.Open();
        using var file = File.OpenRead(Name);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }
#endif

    static int Main()
    {
#if RETAIN || MERGE
        var outer = new RetainingStream();
        Read(outer, false);
        return outer.Saved.Length;
#else
        Edit(Name);
        if (FirstByte(Name) != 48 || FirstByte("missing.tmp") != -1) return 12;
        if (File.ReadAllText(Name) != "0123--6789") return 1;
        AddRecord(Name, "one\n"u8);
        if (File.ReadAllText(Name) != "0123--6789one\n") return 5;
        PrintLog(Name);
        byte[] word = new byte[5];
        byte[] room = new byte[16];
        File.WriteAllText(Name, "one\r\n\n" + new string('x', 5000));
        if (CountLines(Name) != 3 || InMemory() != 5) return 2;
        const string copy = "copy.tmp";
        Copy(Name, copy);
        if (File.ReadAllText(copy) != File.ReadAllText(Name)) return 8;
        string text = new string('x', 5000) + "世界";
        string[] fruit = { "apple", "pear" };
        WriteLines(copy, fruit);
        if (File.ReadAllText(copy) != "apple\npear\n") return 11;
        WriteLog(copy);
        AddLine(copy);
        PrintLog(copy);
        if (CountLines(copy) != 3 || !ReadBack() || !RoundTrip(text)) return 9;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++)
        {
            if (FirstByte(Name) != 111 || FirstByte("missing.tmp") != -1) return 13;
            if (CountLines(Name) != 3 || InMemory() != 5) return 3;
            WriteLines(copy, fruit);
            WriteLog(copy);
            AddLine(copy);
            Copy(Name, copy);
            if (!ReadBack() || !RoundTrip(text)) return 10;
            ReadWord(word);
            Fill(room);
            if (!word.AsSpan().SequenceEqual("world"u8) ||
                !room.AsSpan().SequenceEqual("sixteen bytes!!!"u8)) return 6;
        }
        for (int i = 0; i < 10; i++)
        {
            Edit(Name);
            AddRecord(Name, "one\n"u8);
            PrintLog(Name);
        }
        if (GC.GetTotalAllocatedBytes() != before) return 4;
        File.Delete(copy);
        File.Delete(Name);
        return 0;
#endif
    }
}
