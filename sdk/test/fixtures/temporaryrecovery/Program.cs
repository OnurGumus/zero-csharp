#nullable enable
using System;
using System.IO;
using System.Threading;

static class Program
{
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
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 4;
        }
        if (File.ReadAllText("a.txt.bak") != "one" ||
            File.ReadAllText("c.txt.bak") != "three" ||
            File.Exists("b.txt.bak")) return 5;
        Directory.Delete("blocked.txt.bak");
        Console.WriteLine("recovery passed");
        return 0;
    }
}
