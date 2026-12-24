#nullable enable
using System;
using System.IO;

static class Program
{
    // docs:archive
    static void CopyAndRename(string folder)
    {
        using var scope = Temporary.Open();
        string copy = folder + "/copy.txt";
        File.Copy(folder + "/notes.txt", copy, overwrite: true);
        File.Move(copy, folder + "/old.txt", overwrite: true);
    }
    // docs:end

    // docs:delete
    static void RemoveOld(string folder)
    {
        using var scope = Temporary.Open();
        File.Delete(folder + "/old.txt");
    }
    // docs:end

    // docs:info
    static long ShowInfo(string path)
    {
        using var scope = Temporary.Open();
        var info = new FileInfo(path);
        if (!info.Exists) return -1;
        Console.WriteLine($"{info.Name}: {info.Length} bytes");
        Console.WriteLine(info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"));
        return info.Length;
    }
    // docs:end

    static bool CheckCache(string path, string copy, string moved)
    {
        using var scope = Temporary.Open();
        File.Copy(path, copy);
        var info = new FileInfo(copy);
        if (info.Length != 6 || info.FullName.Length < copy.Length) return false;
        File.Move(copy, moved);
        if (!info.Exists || File.Exists(copy) || !File.Exists(moved)) return false;
        info.Refresh();
        File.Delete(moved);
        return !info.Exists;
    }

    static bool RefusesOverwrite(string from, string to) =>
        Catch.Run(() => File.Copy(from, to)) is IOException &&
        Catch.Run(() => File.Move(from, to)) is IOException;

    static bool CheckFailure(string path)
    {
        using var scope = Temporary.Open();
        return RefusesOverwrite(path, "work/old.txt");
    }

#if REJECT
    static object? saved;

    static FileInfo BadInfo(string path)
    {
        using var scope = Temporary.Open();
        return new FileInfo(path);
    }

    static string BadName(string path)
    {
        using var scope = Temporary.Open();
        return new FileInfo(path).Name;
    }

    static void BadPath(string path)
    {
        using var scope = Temporary.Open();
        saved = new FileInfo(path).FullName;
    }

    static string BadDate(string path)
    {
        using var scope = Temporary.Open();
        return new FileInfo(path).LastWriteTimeUtc.ToString("o");
    }

    static long BadMerge(FileInfo outside, string path, bool local)
    {
        using var scope = Temporary.Open();
        var info = local ? new FileInfo(path) : outside;
        return info.Length;
    }
#endif

    static int Main()
    {
        const string path = "work/notes.txt";
        const string old = "work/old.txt";
        const string copy = "work/copy.txt";
        Directory.CreateDirectory("work");
        File.WriteAllText(path, "notes\n");
        File.WriteAllText(copy, "replace me");
        File.WriteAllText(old, "replace me");
        CopyAndRename("work");
        if (File.Exists(copy) || !File.Exists(old) ||
            File.ReadAllText(old) != "notes\n") return 1;
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            CopyAndRename("work");
            if (!CheckFailure(path)) return 2;
            if (ShowInfo(path) != 6 || ShowInfo(copy) != -1) return 3;
            RemoveOld("work");
            RemoveOld("work");
            if (!CheckCache(path, copy, old)) return 4;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 5;
        }
        return File.Exists(copy) || File.Exists(old) ? 6 : 0;
    }
}
