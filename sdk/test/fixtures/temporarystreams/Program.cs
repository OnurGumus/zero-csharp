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
    static void Edit()
    {
        Span<byte> start = stackalloc byte[6];
        using var scope = Temporary.Open();
        using var file = new FileStream(Name, FileMode.Create);
        file.Write("0123456789"u8);
        file.Position = 4;
        file.Write("--"u8);
        file.Seek(0, SeekOrigin.Begin);
        file.ReadExactly(start);
    }
    // docs:end

    // docs:append
    static void AddRecord(ReadOnlySpan<byte> record)
    {
        using var scope = Temporary.Open();
        using var file = new FileStream(Name, FileMode.Append);
        file.Write(record);
    }
    // docs:end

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
        Edit();
        if (File.ReadAllText(Name) != "0123--6789") return 1;
        AddRecord("one\n"u8);
        if (File.ReadAllText(Name) != "0123--6789one\n") return 5;
        PrintLog(Name);
        byte[] word = new byte[5];
        byte[] room = new byte[16];
        File.WriteAllText(Name, "one\r\n\n" + new string('x', 5000));
        if (CountLines(Name) != 3 || InMemory() != 5) return 2;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++)
        {
            if (CountLines(Name) != 3 || InMemory() != 5) return 3;
            ReadWord(word);
            Fill(room);
            if (!word.AsSpan().SequenceEqual("world"u8) ||
                !room.AsSpan().SequenceEqual("sixteen bytes!!!"u8)) return 6;
        }
        for (int i = 0; i < 10; i++)
        {
            Edit();
            AddRecord("one\n"u8);
            PrintLog(Name);
        }
        if (GC.GetTotalAllocatedBytes() != before) return 4;
        File.Delete(Name);
        return 0;
#endif
    }
}
