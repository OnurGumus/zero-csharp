// Example: files (lib/File.cs): whole files in one call, and an open file
// read, written and moved through piece by piece. Writes files.tmp in the
// current directory and deletes it again. "Files --keep <name>" writes that
// file and leaves it.
// Exit code = number of failed checks.
// Build: ./build.sh Files

using System;

namespace FilesSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    const string Path = "files.tmp"; // 8.3, for DOS

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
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
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    public static int Main(string[] args)
    {
        // "Files --keep <name>": writes the file and leaves it, so test.sh can
        // check from outside that it has exactly that name (a name the system
        // got wrong would read back fine from in here).
        if (args.Length == 2 && args[0] == "--keep")
            return File.TryWriteAllText(args[1], "kept\n") ? 0 : 1;

        Arena arena = Arena.Create(64 * 1024);
        WholeFiles(arena);
        OpenFiles(arena);
        NothingLeft();
        Missing(arena);
        return s_failures;
    }

    // The bytes that calling body five times more leaves on the heap.
    static long Left(Action body)
    {
        body();
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 5; i++)
            body();
        return GC.GetTotalAllocatedBytes() - before;
    }

    // The full path these open, as .NET does, isn't left on the heap.
    static void NothingLeft()
    {
        byte[] bytes = { 1, 2, 3 };
        Check("writing leaves nothing", Left(() =>
        {
            File.WriteAllText(Path, "one");
            File.AppendAllText(Path, " two");
            File.WriteAllBytes(Path, bytes);
        }) == 0);
        Check("deleting leaves nothing", Left(() =>
        {
            File.Delete(Path);
            File.Delete(Path); // a file that isn't there is fine
            File.WriteAllText(Path, "");
        }) == 0);
        Check("reading leaves what it returns", Left(() => File.ReadAllText(Path)) == 0);
        Section("nothing left on the heap");
    }

    static void WholeFiles(Arena arena)
    {
        // docs:whole
        File.WriteAllText(Path, "naïve café\n");
        File.AppendAllText(Path, "snow ☃ and a clef 𝄞\n");
        foreach (string line in File.ReadAllLines(Path))
            Console.WriteLine(line);
        // docs:end
        Check("ReadAllText", File.ReadAllText(Path) == "naïve café\nsnow ☃ and a clef 𝄞\n");
        Check("Exists", File.Exists(Path));

        // docs:try
        // In an arena, and without throwing: false if it couldn't.
        if (File.TryReadAllText(arena, Path, out string? text))
            Console.WriteLine($"{text.Length} chars in the arena");
        if (!File.TryWriteAllText("nodir.tmp/x.tmp", "x"))
            Console.WriteLine("no directory nodir.tmp to write in");
        // docs:end
        Check("TryReadAllText", text == "naïve café\nsnow ☃ and a clef 𝄞\n");

        Span<byte> bytes;
        bool read;
        unsafe { read = File.TryReadAllBytes(arena, Path, out bytes); } // SAFETY: arena outlives bytes.
        // 38 bytes: ï and é are 2 bytes each in UTF-8, ☃ is 3 and 𝄞 is 4.
        Check("TryReadAllBytes: UTF-8 on disk", read && bytes.Length == 38 && bytes[2] == 0xC3 && bytes[3] == 0xAF);
        byte[] all = File.ReadAllBytes(Path);
        Check("ReadAllBytes", all.Length == 38 && all.AsSpan().SequenceEqual(bytes));

        Span<byte> raw = stackalloc byte[5];
        raw[0] = 0xFF; // never part of UTF-8
        " ok\n"u8.CopyTo(raw.Slice(1));
        Check("TryWriteAllBytes", File.TryWriteAllBytes(Path, raw));
        Check("bytes that aren't UTF-8 read as U+FFFD", File.TryReadAllText(arena, Path, out string? bad) && bad == "� ok\n");
        Check("ReadAllText: U+FFFD too", File.ReadAllText(Path) == "� ok\n");

        Check("an empty file", File.TryWriteAllText(Path, "") && File.TryReadAllText(arena, Path, out string? empty) && empty.Length == 0);
        Check("an empty file: ReadAll*", File.ReadAllText(Path) == "" && File.ReadAllBytes(Path).Length == 0 && File.ReadAllLines(Path).Length == 0);
        File.WriteAllText(Path, (string?)null);
        Check("WriteAllText of null: empty", File.ReadAllBytes(Path).Length == 0);

        Check("TryAppendAllText", File.TryAppendAllText(Path, "a") && File.TryAppendAllText(Path, "b") && File.ReadAllText(Path) == "ab");
        File.WriteAllBytes(Path, new byte[] { 1, 2, 3 });
        Check("WriteAllBytes", File.ReadAllBytes(Path).AsSpan().SequenceEqual(new byte[] { 1, 2, 3 }));
        Check("Try* into a missing directory", !File.TryWriteAllText("nodir.tmp/x.tmp", "x")
            && !File.TryWriteAllBytes("nodir.tmp/x.tmp", raw) && !File.TryAppendAllText("nodir.tmp/x.tmp", "x")
            && !File.Exists("nodir.tmp/x.tmp"));
        Section("whole files");

        // Lines end at \n, \r or \r\n; nothing after the last end is no line.
        File.WriteAllText(Path, "a\r\nb\rc\n\nd");
        Check("ReadAllLines: line ends", Joined(File.ReadAllLines(Path)) == "a|b|c||d");
        File.WriteAllText(Path, "\n");
        Check("ReadAllLines: one empty line", Joined(File.ReadAllLines(Path)) == "");
        Check("ReadAllLines: one, not two", File.ReadAllLines(Path).Length == 1);

        // As .NET's StreamReader: a byte order mark says UTF-8, UTF-16 or
        // UTF-32, and isn't part of the text.
        File.WriteAllBytes(Path, new byte[] { 0xEF, 0xBB, 0xBF, (byte)'h', (byte)'i' });
        Check("UTF-8 mark", File.ReadAllText(Path) == "hi" && File.ReadAllLines(Path)[0] == "hi"
            && File.TryReadAllText(arena, Path, out string? marked) && marked == "hi");
        File.WriteAllBytes(Path, new byte[] { 0xFF, 0xFE, (byte)'h', 0, (byte)'i', 0, 0x00, 0xD8, (byte)'x' });
        Check("UTF-16 little-endian", File.ReadAllText(Path) == "hi\uFFFD\uFFFD"
            && File.TryReadAllText(arena, Path, out string? little) && little == "hi\uFFFD\uFFFD");
        File.WriteAllBytes(Path, new byte[] { 0xFE, 0xFF, 0, (byte)'h', 0xD8, 0x3D, 0xDE, 0x00, 0xDC, 0x00 });
        Check("UTF-16 big-endian", File.ReadAllText(Path) == "h\U0001F600\uFFFD");
        File.WriteAllBytes(Path, new byte[] { 0xFF, 0xFE, 0, 0, 0x00, 0xF6, 0x01, 0, 0, 0, 0x11, 0, 0x41, 0, 0, 0, 0x41 });
        Check("UTF-32 little-endian", File.ReadAllText(Path) == "\U0001F600\uFFFDA\uFFFD"
            && File.TryReadAllText(arena, Path, out string? wide) && wide == "\U0001F600\uFFFDA\uFFFD");
        File.WriteAllBytes(Path, new byte[] { 0, 0, 0xFE, 0xFF, 0, 0, 0, 0x41 });
        Check("UTF-32 big-endian", File.ReadAllText(Path) == "A");
        File.WriteAllBytes(Path, new byte[] { 0xFF, 0xFE });
        Check("only a mark", File.ReadAllText(Path) == "" && File.ReadAllLines(Path).Length == 0);
        // As .NET: a sequence that fails at its second byte (overlong E0 80,
        // surrogate ED A0) is one U+FFFD per byte, not one for all three.
        File.WriteAllBytes(Path, new byte[] { 0xE0, 0x80, 0x80, (byte)'a', 0xED, 0xA0, 0x80, 0xF4, 0x90, 0x80, 0x80 });
        Check("UTF-8: invalid at the second byte", File.ReadAllText(Path)
            == "���a�������");
        // As .NET: the path is made full before it's opened, so a directory
        // that isn't there can be stepped out of.
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        {
            File.WriteAllText("nodir.tmp/../" + Path, "up");
            Check("a path through a missing directory", File.ReadAllText(Path) == "up");
        }
        else
        {
            Check("a path through a missing directory", true);
        }
        Section("whole files: lines and byte order marks");
    }

    static string Joined(string[] lines)
    {
        string all = "";
        for (int i = 0; i < lines.Length; i++)
            all = i == 0 ? lines[i] : string.Concat(all, "|", lines[i]);
        return all;
    }

    static void OpenFiles(Arena arena)
    {
        // docs:open
        File file = File.Create(Path.AsSpan());
        if (!file.IsOpen)
            return;
        file.Write("0123456789");
        file.Write("abcdef"u8);
        Console.WriteLine($"Wrote {file.Length} bytes");

        file.Seek(4);
        file.Write("--");
        unsafe { file.Close(); } // SAFETY: file isn't used after this.

        File input = File.OpenRead(Path.AsSpan());
        Span<byte> chunk = stackalloc byte[6];
        int count;
        while ((count = input.Read(chunk)) > 0)
            Console.WriteLine($"{count} bytes at {input.Position - count}");
        unsafe { input.Close(); } // SAFETY: input isn't used after this.
        // docs:end

        Check("Seek and Write overwrite in place", File.TryReadAllText(arena, Path, out string? text) && text == "0123--6789abcdef");

        File again = File.OpenRead(Path.AsSpan());
        Check("Position starts at 0", again.Position == 0);
        Check("Seek past the start of the text", again.Seek(10) && again.Read(chunk) == 6 && chunk[0] == (byte)'a');
        Check("Read at the end gives 0", again.Read(chunk) == 0);
        Check("Length doesn't move the position", again.Length == 16 && again.Position == 16);
        unsafe { again.Close(); } // SAFETY: again isn't used after this.

        File appended = File.OpenAppend(Path.AsSpan());
        Check("OpenAppend writes at the end", appended.Write("!") && appended.Length == 17);
        unsafe { appended.Close(); } // SAFETY: appended isn't used after this.
        Section("open files");
    }

    static void Missing(Arena arena)
    {
        Check("Delete", File.Delete(Path.AsSpan()));
        Check("deleted: Exists is false", !File.Exists(Path));
        Check("deleted: can't be deleted again", !File.Delete(Path.AsSpan()));
        File missing = File.OpenRead(Path.AsSpan());
        Check("OpenRead of a missing file isn't open", !missing.IsOpen);
        Check("reading a file that isn't open", missing.Read(stackalloc byte[4]) == 0 && missing.Position == -1 && missing.Length == -1);
        Check("TryReadAllText of a missing file", !File.TryReadAllText(arena, Path, out string? none) && none == null);
        Check("an empty path", !File.OpenRead("".AsSpan()).IsOpen && !File.Exists(""));
        Section("missing files");
    }
}
