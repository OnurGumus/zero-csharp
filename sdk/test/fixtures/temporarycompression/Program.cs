#nullable enable
using System;
using System.IO;
using System.IO.Compression;

static class Program
{
    // docs:pack
    static void Pack(string source, string target)
    {
        using var scope = Temporary.Open();
        using var input = File.OpenRead(source);
        using var output = File.Create(target);
        using var gzip = new GZipStream(output, CompressionMode.Compress);
        input.CopyTo(gzip);
    }
    // docs:end

    // docs:unpack
    static void Unpack(string source, string target)
    {
        using var scope = Temporary.Open();
        using var input = File.OpenRead(source);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = File.Create(target);
        gzip.CopyTo(output);
    }
    // docs:end

    // docs:memory
    static long PackedLength(byte[] data)
    {
        using var scope = Temporary.Open();
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(
            packed, CompressionMode.Compress, leaveOpen: true))
            gzip.Write(data, 0, data.Length);
        return packed.Length;
    }
    // docs:end

    // docs:limit
    static int TryUnpack(string path, byte[] room)
    {
        using var scope = Temporary.Open();
        using var input = File.OpenRead(path);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        int count = gzip.ReadAtLeast(new Span<byte>(room), room.Length,
            throwOnEndOfStream: false);
        return count == room.Length ? -1 : count;
    }
    // docs:end

    // docs:zip
    static void MakeZip(string path)
    {
        using var scope = Temporary.Open();
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        zip.CreateEntryFromFile("b.txt", "old/b.txt");
        using var writer =
            new StreamWriter(zip.CreateEntry("c.txt").Open());
        writer.Write("made in memory\n");
    }
    // docs:end

    // docs:list
    static void ListZip(string path)
    {
        using var scope = Temporary.Open();
        using var zip = ZipFile.OpenRead(path);
        var entries = zip.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            Console.Write(entry.FullName);
            Console.Write(": ");
            Console.Write(entry.Length);
            Console.WriteLine(" bytes");
        }
    }
    // docs:end

    // docs:extract
    static bool Extract(string path, string name, string target)
    {
        using var scope = Temporary.Open();
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry(name);
        if (entry == null) return false;
        entry.ExtractToFile(target);
        return true;
    }
    // docs:end

    static int OtherFormats(byte[] data, byte[] room)
    {
        using var scope = Temporary.Open();
        using var buffer = new MemoryStream();
        using (var z = new ZLibStream(buffer, CompressionLevel.Fastest, true))
            z.Write(data, 0, data.Length);
        buffer.Position = 0;
        using var input = new ZLibStream(buffer, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        using (var deflate = new DeflateStream(
            raw, CompressionMode.Compress, true))
            input.CopyTo(deflate);
        raw.Position = 0;
        using var reader = new DeflateStream(raw, CompressionMode.Decompress);
        return reader.ReadAtLeast(new Span<byte>(room), room.Length, false);
    }

#if REJECT
    static object? saved;

    static void BadSave()
    {
        using var scope = Temporary.Open();
        using var stream = new MemoryStream();
        saved = new GZipStream(stream, CompressionMode.Compress);
    }

    static void BadOuter(Stream stream)
    {
        using var scope = Temporary.Open();
        using var gzip = new GZipStream(stream, CompressionMode.Compress);
    }

    static void BadCopy(Stream stream)
    {
        using var scope = Temporary.Open();
        using var gzip = new GZipStream(new MemoryStream(),
            CompressionMode.Decompress);
        gzip.CopyTo(stream);
    }

    static void BadArchive(ZipArchive zip)
    {
        using var scope = Temporary.Open();
        zip.CreateEntry("item");
    }

    static void BadEntry(ZipArchiveEntry entry)
    {
        using var scope = Temporary.Open();
        entry.ExtractToFile("copy");
    }

    static string BadName()
    {
        using var scope = Temporary.Open();
        using var zip = ZipFile.OpenRead("notes.zip");
        return zip.Entries[0].FullName;
    }

    static void BadList()
    {
        using var scope = Temporary.Open();
        using var zip = ZipFile.OpenRead("notes.zip");
        saved = zip.Entries;
    }

    static void BadMixed(ZipArchiveEntry other, bool first)
    {
        using var scope = Temporary.Open();
        using var zip = ZipFile.OpenRead("notes.zip");
        var entry = first ? zip.Entries[0] : other;
        entry.Open();
    }

    static byte[] BadResult()
    {
        using var scope = Temporary.Open();
        using var gzip = new GZipStream(File.OpenRead("log.txt.gz"),
            CompressionMode.Decompress);
        byte[] room = new byte[16];
        gzip.ReadAtLeast(new Span<byte>(room), 16, false);
        return room;
    }
#endif

    static int Main()
    {
        using (var log = new StreamWriter(File.Create("log.txt"))
            { NewLine = "\n" })
            for (int i = 0; i < 1000; i++)
                log.WriteLine("A line that is repeated many times.");
        byte[] data = File.ReadAllBytes("log.txt");
        if (data.Length != 36000) return 1;
        byte[] room = new byte[36001], small = new byte[36000];
        File.WriteAllText("empty", "");
        Pack("empty", "empty.gz");
        if (TryUnpack("empty.gz", new byte[1]) != 0) return 2;
        if (OtherFormats(data, room) != data.Length ||
            !data.AsSpan().SequenceEqual(room.AsSpan(0, data.Length))) return 3;
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            Pack("log.txt", "log.txt.gz");
            Unpack("log.txt.gz", "back.txt");
            if (PackedLength(data) != 516) return 4;
            if (TryUnpack("log.txt.gz", small) != -1) return 5;
            room[0] = 0;
            if (TryUnpack("log.txt.gz", room) != data.Length ||
                room[0] != 'A') return 6;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) return 7;
        if (!data.AsSpan().SequenceEqual(room.AsSpan(0, data.Length)) ||
            !data.AsSpan().SequenceEqual(File.ReadAllBytes("back.txt")) ||
            new FileInfo("log.txt.gz").Length != 516) return 8;

        File.WriteAllText("b.txt", "second");
        string[] paths = { "one.zip", "two.zip", "three.zip" };
        string[] copies = { "a1.txt", "a2.txt", "a3.txt" };
        for (int i = 0; i < paths.Length; i++)
        {
            MakeZip(paths[i]);
            ListZip(paths[i]);
            if (Extract(paths[i], "missing", copies[i]) ||
                !Extract(paths[i], "old/b.txt", copies[i])) return 9;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) return 10;
        foreach (string file in copies)
            if (File.ReadAllText(file) != "second") return 11;
        return 0;
    }
}
