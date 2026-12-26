#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    // docs:show
    enum ReadStatus { Shown, Missing, Failed }

    static Exception? PrintFile(string path) => Catch.Run(() =>
    {
        using var file = File.OpenRead(path);
        using var reader = new StreamReader(file);
        Console.WriteLine(reader.ReadToEnd());
    });

    static ReadStatus ShowFile(string path)
    {
        using var scope = Temporary.Open();
        var error = PrintFile(path);
        if (error == null) return ReadStatus.Shown;
        if (error is FileNotFoundException) return ReadStatus.Missing;
        return ReadStatus.Failed;
    }
    // docs:end

    // docs:parallel
    sealed class FileChecks
    {
        readonly string[] paths;
        readonly Action<int> check;
        int failed;

        public FileChecks(string[] paths)
        {
            this.paths = paths;
            check = Check;
        }

        static Exception? TryOpen(string path) => Catch.Run(() =>
        {
            using var file = File.OpenRead(path);
        });

        static bool CanOpen(string path)
        {
            using var scope = Temporary.Open();
            return TryOpen(path) == null;
        }

        void Check(int i)
        {
            if (!CanOpen(paths[i]))
                Interlocked.Increment(ref failed);
        }

        public int CountFailures()
        {
            failed = 0;
            Parallel.For(0, paths.Length, check);
            return failed;
        }
    }
    // docs:end

    // docs:backup
    enum BackupStatus { Copied, IoError, OtherError }

    static Exception? Copy(string name) => Catch.Run(() =>
    {
        using var source = File.OpenRead(name);
        using var target = File.Create(name + ".bak");
        source.CopyTo(target);
    });

    static BackupStatus BackUp(string name)
    {
        using var scope = Temporary.Open();
        var error = Copy(name);
        if (error == null) return BackupStatus.Copied;
        if (error is IOException) return BackupStatus.IoError;
        return BackupStatus.OtherError;
    }
    // docs:end

    // docs:slot
    static BackupStatus BackUpWithSlot(SemaphoreSlim slots, string name)
    {
        slots.Wait();
        var status = BackUp(name);
        slots.Release();
        return status;
    }
    // docs:end

    // docs:parse
    static int ReadCount(string text, int fallback)
    {
        return int.TryParse(text, out int count) ? count : fallback;
    }
    // docs:end

#if REJECT
    static object? saved;

    static void BadFinally(string name, bool skip)
    {
        using var scope = Temporary.Open();
        Catch.Run(() =>
        {
            using var source = File.OpenRead(name);
            try
            {
                if (skip) return;
                _ = source.ReadByte();
            }
            finally { saved = source; }
        });
    }

    static void BadCatch(string name)
    {
        using var scope = Temporary.Open();
        Catch.Run(() =>
        {
            try { File.OpenRead(name).Dispose(); }
            catch (IOException e) { saved = e; }
        });
    }

    static Exception? BadReturn(string name)
    {
        using var scope = Temporary.Open();
        return Copy(name);
    }
#endif

    static int Main()
    {
        File.WriteAllText("a.txt", "one");
        File.WriteAllText("c.txt", "three");
        File.WriteAllText("blocked.txt", "data");
        Directory.CreateDirectory("blocked.txt.bak");
        using var slots = new SemaphoreSlim(1, 1);
        // A single iteration runs on the caller. New worker threads have
        // thread-local storage that counts as allocated even after they exit.
        var paths = new string[1];
        var checks = new FileChecks(paths);
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (BackUpWithSlot(slots, "a.txt") != BackupStatus.Copied) return 1;
            if (BackUpWithSlot(slots, "b.txt") != BackupStatus.IoError) return 2;
            if (BackUpWithSlot(slots, "c.txt") != BackupStatus.Copied) return 3;
            if (BackUpWithSlot(slots, null!) != BackupStatus.OtherError) return 6;
            if (BackUpWithSlot(slots, "blocked.txt") == BackupStatus.Copied) return 7;
            if (slots.CurrentCount != 1) return 8;
            if (ReadCount("42", -1) != 42 || ReadCount("forty", -1) != -1 ||
                ReadCount("2147483648", -1) != -1) return 9;
            if (ShowFile("a.txt") != ReadStatus.Shown ||
                ShowFile("b.txt") != ReadStatus.Missing ||
                ShowFile(null!) != ReadStatus.Failed) return 10;
            paths[0] = i % 2 == 0 ? "a.txt" : "b.txt";
            if (checks.CountFailures() != i % 2) return 11;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 4;
        }
        paths = new string[16];
        checks = new FileChecks(paths);
        for (int missing = paths.Length; missing >= 0; missing--)
        {
            for (int j = 0; j < paths.Length; j++)
                paths[j] = j < missing ? "b.txt" : "a.txt";
            if (checks.CountFailures() != missing) return 12;
        }
        if (File.ReadAllText("a.txt.bak") != "one" ||
            File.ReadAllText("c.txt.bak") != "three" ||
            File.Exists("b.txt.bak")) return 5;
        Directory.Delete("blocked.txt.bak");
        Console.WriteLine("recovery passed");
        return 0;
    }
}
