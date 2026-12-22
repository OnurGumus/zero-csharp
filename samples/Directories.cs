// Example: directories (lib/Directory.cs), and what lib/File.cs can do with
// a file beyond reading and writing it: information, copying, moving, and
// errors that say what went wrong. Works in dirs.tmp in the current directory
// and deletes it again. Linux, macOS, Windows and WebAssembly.
// Exit code = number of failed checks.
// Build: ./build.sh Directories

using System;
using System.IO;

namespace DirectoriesSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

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

    static bool Throws<T>(Action operation) where T : Exception
        => Catch.Run(operation) is T;

    static void Is(string name, FileError actual, FileError expected)
    {
        Check(name, actual == expected);
        if (actual != expected)
            Out.Line($"    got {(int)actual}, expected {(int)expected}");
    }

    // Whether the file holds exactly this text.
    static bool Holds(string path, string expected)
    {
        Arena arena = Arena.Create(4096);
        bool same = File.TryReadAllText(arena, path, out string? text) && text == expected;
        unsafe { arena.Destroy(); } // SAFETY: text isn't used after this
        return same;
    }

    // Use the BCL to create the links and to read the timestamp at the
    // precision supported by the underlying file system.
    static bool LinkMetadata()
    {
#if ZERO_DOTNET
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            const string file = "dirs.tmp/notes.txt", link = "dirs.tmp/link";
            const string hard = "dirs.tmp/hard", moved = "dirs.tmp/moved";
            System.IO.File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch.AddTicks(123456789));
            if (new FileInfo(file).LastWriteTimeUtc != System.IO.File.GetLastWriteTimeUtc(file))
                return false;
            System.IO.File.CreateHardLink(hard, file);
            File.Move(file, hard);
            System.IO.File.CreateSymbolicLink(link, "hard");
            if (new FileInfo(link).Length != 4 || File.GetInfo(link, out FileStatus target) != FileError.None
                || target.Length != 5) return false;
            File.Delete(hard);
            if (!new FileInfo(link).Exists || !File.Exists(link)) return false;
            File.Move(link, moved);
            bool ok = !File.Exists(link) && new FileInfo(moved).Length == 4;
            File.Delete(moved);
            return ok;
        }
#endif
        return true;
    }

    static bool CopyPermissions()
    {
#if ZERO_DOTNET
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            const string file = "dirs.tmp/private", copy = "dirs.tmp/private-copy";
            File.WriteAllText(file, "private");
            UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            System.IO.File.SetUnixFileMode(file, mode);
            File.Copy(file, copy);
            if (System.IO.File.GetUnixFileMode(copy) != mode) return false;
            mode |= UnixFileMode.UserExecute;
            System.IO.File.SetUnixFileMode(file, mode);
            File.Copy(file, copy, true);
            if (System.IO.File.GetUnixFileMode(copy) != mode) return false;
            File.Delete(copy);
            File.Delete(file);
        }
#endif
        return true;
    }

    // On .NET a plain try/catch, with no Catch.Run to clean up: 64 KB left
    // behind by each of 4000 calls would make the program 250 MB larger.
    // (Leaks.cs has zero mode's.)
    static bool RefusedTargets()
    {
#if ZERO_DOTNET
        string source = new string('x', 32000);
        long before = 0;
        for (int i = 0; i < 4100; i++)
        {
            if (i == 100)
                before = System.Environment.WorkingSet;
            try
            {
                File.Copy(source, "a\0b");
                return false;
            }
            catch (ArgumentException) { }
        }
        return System.Environment.WorkingSet - before < 100L * 1024 * 1024;
#else
        return true;
#endif
    }

    static string? Message(Action operation) => Catch.Run(operation)?.Message;

    // A path too long for File's buffer on the stack, though the full path
    // it stands for is short; and what the calls with either leave behind.
    static void LongPaths()
    {
        string far = "dirs.tmp/";
        for (int i = 0; i < 40; i++)
            far = far + "none/../";
        Check("long", far.Length > 260);
        File.WriteAllText(far + "long.txt", "a");
        File.AppendAllText(far + "long.txt", "b");
        Check("written", Holds("dirs.tmp/long.txt", "ab") && File.ReadAllText(far + "long.txt") == "ab");
        File.Copy(far + "long.txt", far + "long2.txt");
        File.Move(far + "long2.txt", far + "long3.txt");
        Check("copied and moved", !File.Exists("dirs.tmp/long2.txt") && Holds("dirs.tmp/long3.txt", "ab"));
        Check("full path", Path.GetFullPath(far + "long.txt") == Path.GetFullPath("dirs.tmp/long.txt")
            && Path.GetFullPath(far) == Path.GetFullPath("dirs.tmp/"));

        // The messages have the full path.
        string none = Path.GetFullPath("dirs.tmp/no/x"), three = Path.GetFullPath("dirs.tmp/long3.txt");
        string part = "Could not find a part of the path '" + none + "'.";
        Check("message of a write", Message(() => File.WriteAllText(far + "no/x", "")) == part);
        Check("message of a delete", Message(() => File.Delete(far + "no/x")) == part);
        Check("messages of a copy", Message(() => File.Copy(far + "long.txt", far + "no/x")) == part
            && Message(() => File.Copy(far + "long.txt", far + "long3.txt")) == "The file '" + three + "' already exists.");
        Check("message of a move", Message(() => File.Move(far + "no/x", "dirs.tmp/y")) == "Could not find file '" + none + "'.");
        Directory.CreateDirectory(far + "long");
        Directory.Move(far + "long", far + "long4");
        Check("moved a directory", !Directory.Exists("dirs.tmp/long") && Directory.Exists("dirs.tmp/long4"));
        Check("messages of a directory's move", Message(() => Directory.Move(far + "no/x", "dirs.tmp/y")) == part
            && Message(() => Directory.Move(far + "long4", far + "no/x")) == part);
        Check("the second path's checks", Throws<ArgumentException>(() => File.Copy(far + "long.txt", "a\0b"))
            && Throws<ArgumentNullException>(() => File.WriteAllBytes("dirs.tmp/y", null!))
            && Throws<ArgumentException>(() => File.WriteAllBytes("a\0b", null!)));

        Check("a refused target leaves no memory behind", RefusedTargets());

        Action all = () =>
        {
            File.Copy("dirs.tmp/long.txt", "dirs.tmp/long3.txt", overwrite: true);
            File.Move("dirs.tmp/long3.txt", "dirs.tmp/long4.txt");
            File.Move("dirs.tmp/long4.txt", "dirs.tmp/long3.txt", overwrite: true);
            File.WriteAllText("dirs.tmp/long4.txt", "");
            File.Delete("dirs.tmp/long4.txt");
            Directory.Move("dirs.tmp/long4", "dirs.tmp/long");
            Directory.Move("dirs.tmp/long", "dirs.tmp/long4");
        };
        all();
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 5; i++)
            all();
        Check("nothing left on the heap", GC.GetTotalAllocatedBytes() == before);
        File.Delete(far + "long.txt");
        File.Delete(far + "long3.txt");
        Directory.Delete(far + "long4");
        Check("deleted", !File.Exists("dirs.tmp/long.txt") && !File.Exists("dirs.tmp/long3.txt"));
        Section("Long paths");
    }

    public static int Main()
    {
        Directory.Delete("dirs.tmp".AsSpan(), recursive: true); // left by an earlier run

        // docs:create
        // Missing parent directories are created too.
        DirectoryInfo logs = Directory.CreateDirectory("dirs.tmp/logs/2026");
        // docs:end
        Check("create", logs.Exists && logs.Name == "2026" && logs.Parent?.Name == "logs"
            && logs.FullName == Path.GetFullPath("dirs.tmp/logs/2026"));
        Check("each exists", Directory.Exists("dirs.tmp") && Directory.Exists("dirs.tmp/logs")
            && Directory.Exists("dirs.tmp/logs/2026"));
        Is("create again", Directory.CreateDirectory("dirs.tmp/logs/2026/".AsSpan()), FileError.None);
        File.WriteAllText("dirs.tmp/notes.txt", "hello");
        Is("a file has the name", Directory.CreateDirectory("dirs.tmp/notes.txt".AsSpan()), FileError.AlreadyExists);
        Is("a file on the way", Directory.CreateDirectory("dirs.tmp/notes.txt/x".AsSpan()), FileError.NotADirectory);
        Check("File.Exists: no for a directory", !File.Exists("dirs.tmp/logs"));
        Check("File.Exists: yes for a file", File.Exists("dirs.tmp/notes.txt"));
        Check("Directory.Exists: no for a file", !Directory.Exists("dirs.tmp/notes.txt"));
        Check("Directory.Exists: no for nothing", !Directory.Exists("dirs.tmp/none"));
        Is("an empty path", Directory.CreateDirectory("".AsSpan()), FileError.InvalidPath);
        Section("Create");

        // docs:info
        var info = new FileInfo("dirs.tmp/notes.txt");
        long bytes = info.Length;
        DateTime written = info.LastWriteTimeUtc;
        // docs:end
        Check("length", bytes == 5 && info.Exists && info.Name == "notes.txt" && info.Extension == ".txt"
            && info.DirectoryName == Path.GetFullPath("dirs.tmp") && info.Directory?.Exists == true);
        long age = Clock.UnixMilliseconds - new DateTimeOffset(written).ToUnixTimeMilliseconds();
        Check("written just now", age > -86_400_000 && age < 86_400_000);
        Is("a directory", File.GetInfo("dirs.tmp/logs", out FileStatus folder), FileError.None);
        Check("is a directory", folder.IsDirectory);
        Is("missing", File.GetInfo("dirs.tmp/none", out _), FileError.NotFound);
        Check("link metadata", LinkMetadata());
        Check("directory extension", new DirectoryInfo("folder.ext/").Extension == "");
        Check("trailing dot", new FileInfo("file.").Extension == (OperatingSystem.IsWindows() ? "" : "."));
        Check("original file name", new FileInfo(".").Name == ".");
        Check("copy permissions", CopyPermissions());
        Section("Info");

        File.WriteAllText("dirs.tmp/snö☃.txt", "x");
        // docs:enumerate
        // Enumerate lists a directory for foreach: each entry's name (a span,
        // good until the next entry) and kind, without "." and "..".
        int files = 0, folders = 0;
        bool sawSnow = false;
        DirectoryEntries entries = Directory.Enumerate("dirs.tmp");
        foreach (DirectoryEntry entry in entries)
        {
            if (entry.IsDirectory)
                folders++;
            else if (entry.IsFile)
                files++;
            sawSnow |= entry.Name.SequenceEqual("snö☃.txt".AsSpan());
        }
        // docs:end
        Is("no error", entries.Error, FileError.None);
        Check("two files, one directory", files == 2 && folders == 1);
        Check("a name outside ASCII", sawSnow);
        entries.Dispose(); // foreach took it over: nothing left to close
        DirectoryEntries missing = Directory.Enumerate("dirs.tmp/none");
        Is("missing directory", missing.Error, FileError.NotFound);
        int any = 0;
        foreach (DirectoryEntry entry in missing)
            any++;
        Check("no entries", any == 0);
        Is("a file isn't a directory", Directory.Enumerate("dirs.tmp/notes.txt").Error, FileError.NotADirectory);
        DirectoryEntries unread = Directory.Enumerate("dirs.tmp");
        unread.Dispose(); // not enumerated: Dispose closes it
        string[] names = Directory.GetFiles("dirs.tmp");
        Check("file paths", names.Length == 2 && names[0] != names[1]
            && (names[0] == Path.Join("dirs.tmp", "notes.txt") || names[1] == Path.Join("dirs.tmp", "notes.txt"))
            && (names[0] == Path.Join("dirs.tmp", "snö☃.txt") || names[1] == Path.Join("dirs.tmp", "snö☃.txt")));
        int found = 0;
        foreach (string sub in Directory.EnumerateDirectories("dirs.tmp"))
            if (sub == Path.Combine("dirs.tmp", "logs")) found++;
        Check("directory paths", found == 1 && Directory.GetDirectories("dirs.tmp").Length == 1);
        var listing = Directory.EnumerateFiles("dirs.tmp");
        foreach (string item in listing) break;
        found = 0;
        foreach (string item in listing) found++;
        Check("repeat listing", found == 2);
        Section("Enumerate");

        // docs:copy-move
        // Copy and Move refuse to replace a file unless told to overwrite.
        File.Copy("dirs.tmp/notes.txt", "dirs.tmp/copy.txt");
        File.Move("dirs.tmp/copy.txt", "dirs.tmp/logs/moved.txt");
        // docs:end
        Check("copy", Holds("dirs.tmp/notes.txt", "hello"));
        FileError again = File.Copy("dirs.tmp/notes.txt".AsSpan(), "dirs.tmp/logs/moved.txt");
        Is("copy onto a file", again, FileError.AlreadyExists);
        Check("moved", !File.Exists("dirs.tmp/copy.txt") && Holds("dirs.tmp/logs/moved.txt", "hello"));
        Is("copy with overwrite", File.Copy("dirs.tmp/snö☃.txt".AsSpan(), "dirs.tmp/logs/moved.txt", overwrite: true), FileError.None);
        Check("overwritten", Holds("dirs.tmp/logs/moved.txt", "x"));
        Is("copy nothing", File.Copy("dirs.tmp/none".AsSpan(), "dirs.tmp/x"), FileError.NotFound);
        Is("copy a directory", File.Copy("dirs.tmp/logs".AsSpan(), "dirs.tmp/x"), FileError.IsADirectory);
        Is("move onto a file", File.Move("dirs.tmp/notes.txt".AsSpan(), "dirs.tmp/logs/moved.txt"), FileError.AlreadyExists);
        Is("move with overwrite", File.Move("dirs.tmp/logs/moved.txt".AsSpan(), "dirs.tmp/notes.txt", overwrite: true), FileError.None);
        Check("moved over", Holds("dirs.tmp/notes.txt", "x") && !File.Exists("dirs.tmp/logs/moved.txt"));
        Is("move a directory with File", File.Move("dirs.tmp/logs".AsSpan(), "dirs.tmp/x"), FileError.IsADirectory);
        Directory.CreateDirectory("dirs.tmp/lower");
        File.WriteAllText("dirs.tmp/lower/file", "case");
        File.Move("dirs.tmp/lower/file", "dirs.tmp/lower/FILE");
        Directory.Move("dirs.tmp/lower", "dirs.tmp/LOWER");
        // Linux bind mounts can keep the old spelling after a successful
        // rename. Both operations must succeed and preserve the contents.
        Check("case-only moves", Holds("dirs.tmp/LOWER/FILE", "case")
            && Directory.GetFiles("dirs.tmp/LOWER").Length == 1);
        Directory.Delete("dirs.tmp/LOWER", true);
        Section("Copy and move");

        LongPaths();

        // docs:errors
        // OpenRead, Create and OpenAppend can say why they failed.
        File file = File.OpenRead("dirs.tmp/none", out FileError error);
        // file.IsOpen is false, and error is FileError.NotFound
        // docs:end
        Check("not open", !file.IsOpen);
        Is("not found", error, FileError.NotFound);
        Check("a directory isn't opened", !File.OpenRead("dirs.tmp/logs", out error).IsOpen);
        Is("is a directory", error, FileError.IsADirectory);
        Check("CreateNew on a file", !File.CreateNew("dirs.tmp/notes.txt", out error).IsOpen);
        Is("already exists", error, FileError.AlreadyExists);
        file = File.CreateNew("dirs.tmp/new.txt", out error);
        Check("CreateNew", file.IsOpen && error == FileError.None);
        unsafe { file.Close(); } // SAFETY: not used again
        Is("remove a directory", File.Remove("dirs.tmp/logs"), FileError.IsADirectory);
        Is("remove nothing", File.Remove("dirs.tmp/none"), FileError.NotFound);
        Is("remove", File.Remove("dirs.tmp/new.txt"), FileError.None);
        Check("missing stream", Throws<FileNotFoundException>(() => File.OpenRead("dirs.tmp/none")));
        Check("missing length", Throws<FileNotFoundException>(() => { _ = new FileInfo("dirs.tmp/none").Length; }));
        Check("missing listing", Throws<DirectoryNotFoundException>(() => Directory.EnumerateFiles("dirs.tmp/none")));
        Check("missing directory", Throws<DirectoryNotFoundException>(() => Directory.Delete("dirs.tmp/none")));
        Check("full directory", Throws<IOException>(() => Directory.Delete("dirs.tmp")));
        Check("directory as file", Throws<UnauthorizedAccessException>(() => File.Delete("dirs.tmp/logs")));
        Check("missing source", Throws<FileNotFoundException>(() => File.Move("dirs.tmp/none", "dirs.tmp/x")));
        Check("missing target parent", Throws<DirectoryNotFoundException>(() => File.Copy("dirs.tmp/notes.txt", "dirs.tmp/none/x")));
        // The span overload passes the two spellings straight to the system.
        Check("copy onto self", File.Copy("dirs.tmp/notes.txt".AsSpan(), "dirs.tmp/./notes.txt", true) == FileError.AlreadyExists
            && Throws<IOException>(() => File.Copy("dirs.tmp/notes.txt", "dirs.tmp/./notes.txt", true))
            && Holds("dirs.tmp/notes.txt", "x"));
        Check("missing cwd", Throws<DirectoryNotFoundException>(() => Directory.SetCurrentDirectory("dirs.tmp/none")));
        Check("invalid path", Throws<ArgumentException>(() => File.Delete("")));
        Check("null path", Throws<ArgumentNullException>(() => Directory.CreateDirectory(null!)));
        Check("null file name", Throws<ArgumentNullException>(() => new FileInfo(null!)));
        Check("null path part", Throws<ArgumentNullException>(() => Path.Combine("a", null!)));
        Check("empty source", Throws<ArgumentException>(() => File.Move("", "target")));
        Check("empty destination", Throws<ArgumentException>(() => Directory.Move("source", "")));
        Check("embedded null", Throws<ArgumentException>(() => Path.GetFullPath("a\0b")));
        File.Delete("dirs.tmp/none");
        info.Refresh();
        Check("refresh", info.Length == 1);
        Section("Errors");

        using (FileStream stream = File.Create("dirs.tmp/test"))
        {
            Check("read/write", stream.CanRead && stream.CanWrite);
            stream.WriteByte(42);
        }
        using (FileStream stream = File.OpenAppend("dirs.tmp/test"))
        {
            Check("append", !stream.CanRead && stream.Position == 1);
            stream.WriteByte(43);
        }
        using (FileStream stream = File.OpenRead("dirs.tmp/test"))
            Check("read", !stream.CanWrite && stream.ReadByte() == 42 && stream.ReadByte() == 43);
        File.Delete("dirs.tmp/test");
        File.Delete("dirs.tmp/test");
        string temp = Path.GetTempPath();
        Check("temp directory", temp.Length > 0 && Path.IsSeparator(temp[^1]));
        Check("same path", Path.GetRelativePath("a", "a/") == ".");
        Check("sibling path", Path.GetRelativePath("a/b", "a/bb") == Path.Join("..", "bb"));
        Check("trailing separator", Path.GetRelativePath("a/.", "a/b/../c/") == "c" + Path.Separator.ToString()
            && Path.GetRelativePath("a/b", "a/") == "..");
        const string extended = @"\\?\C:\a\..\b";
        Check("extended path", !OperatingSystem.IsWindows() || Path.GetFullPath(extended) == extended);
        Check("spaces", !OperatingSystem.IsWindows() || Throws<ArgumentException>(() => Path.GetFullPath("   ")));
        string cwd = Directory.GetCurrentDirectory();
        Check("drive relative", !OperatingSystem.IsWindows() || cwd[1] != ':'
            || Path.GetFullPath(cwd[..2] + "notes.txt") == Path.Join(cwd, "notes.txt"));
        const string share = @"\\?\UNC\host\share", other = @"\\?\UNC\host\other\a";
        Check("device root", !OperatingSystem.IsWindows() || Path.GetPathRoot(extended) == @"\\?\C:\");
        Check("extended share", !OperatingSystem.IsWindows()
            || (Path.GetPathRoot(share + @"\a") == share && Path.GetRelativePath(share, other) == other));
        Section("Streams and paths");

        Is("delete a full directory", Directory.Delete("dirs.tmp/logs".AsSpan()), FileError.NotEmpty);
        Is("delete a file", Directory.Delete("dirs.tmp/notes.txt".AsSpan()), FileError.NotADirectory);
        Directory.Move("dirs.tmp/logs", "dirs.tmp/old");
        Check("move a directory", Directory.Exists("dirs.tmp/old"));
        Check("moved directory", Directory.Exists("dirs.tmp/old/2026") && !Directory.Exists("dirs.tmp/logs"));
        Is("move onto a directory", Directory.Move("dirs.tmp/old".AsSpan(), "dirs.tmp/old/2026"), FileError.AlreadyExists);
        Is("delete an empty one", Directory.Delete("dirs.tmp/old/2026".AsSpan()), FileError.None);

        string start = Directory.GetCurrentDirectory();
        Check("current directory is rooted", start.Length > 0 && Path.IsPathRooted(start));
        Directory.SetCurrentDirectory("dirs.tmp");
        Check("change directory", start != Directory.GetCurrentDirectory());
        Check("in dirs.tmp", File.Exists("notes.txt")
            && Path.GetFileName(Directory.GetCurrentDirectory()) == "dirs.tmp");
        Check("full path", Path.GetFullPath("old/../notes.txt") == Path.Combine(Directory.GetCurrentDirectory(), "notes.txt"));
        Is("change back", Directory.SetCurrentDirectory(start.AsSpan()), FileError.None);
        Is("change to nothing", Directory.SetCurrentDirectory("dirs.tmp/none".AsSpan()), FileError.NotFound);

        // docs:delete
        // Delete with recursive: true deletes everything inside first.
        Directory.Delete("dirs.tmp", recursive: true);
        // docs:end
        Check("delete it all", !Directory.Exists(logs.FullName));
        Check("gone", !Directory.Exists("dirs.tmp"));
        Is("delete nothing", Directory.Delete("dirs.tmp".AsSpan()), FileError.NotFound);
        Section("Delete");

        return s_failures;
    }
}
