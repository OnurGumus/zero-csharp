using System;
using System.IO;

// docs:paths
static void ShowPaths(Arena work, string folder, string name)
{
    Arena.ObjectScope scope;
    // SAFETY: all three strings are printed or used here.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        string path = Path.Combine(folder, name);
        string clean = Path.Normalize(path);
        Console.WriteLine(clean);
        Console.WriteLine(Path.ChangeExtension(clean, ".bak"));
    }
}
// docs:end

// docs:parts
static void PrintParts(ReadOnlySpan<char> path)
{
    Console.Out.WriteLine(Path.GetFileName(path));
    Console.Out.WriteLine(Path.GetFileNameWithoutExtension(path));
    Console.Out.WriteLine(Path.GetExtension(path));
    Console.Out.WriteLine(Path.GetDirectoryName(path));
}
// docs:end

// docs:create
static void MakeFolder(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: the DirectoryInfo and its name stay in the scope.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        DirectoryInfo folder = Directory.CreateDirectory(path);
        Console.WriteLine(folder.Name);
    }
}
// docs:end

// docs:list
static int ListFiles(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: only the count leaves the scope.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        string[] files = Directory.GetFiles(path);
        foreach (string file in files)
            Console.WriteLine(Path.GetFileName(file));
        return files.Length;
    }
}
// docs:end

// docs:enumerate
static int CountFiles(string path)
{
    int count = 0;
    DirectoryEntries entries = Directory.Enumerate(path);
    try
    {
        while (entries.MoveNext())
            if (entries.Current.IsFile) count++;
        return entries.Error == FileError.None ? count : -1;
    }
    finally
    {
        entries.Dispose();
    }
}
// docs:end

// docs:delete
static FileError RemoveEmpty(string path)
{
    return Directory.Delete(path.AsSpan());
}
// docs:end

// docs:run
static void Run()
{
    Arena work = Arena.Create(4096);
    try
    {
        ShowPaths(work, "logs/./old/..", "today.txt");
        PrintParts("logs/today.txt");
        MakeFolder(work, "logs/2026");
        Console.WriteLine(ListFiles(work, "logs/2026"));
    }
    finally
    {
        // SAFETY: all calls using the arena have finished.
        unsafe { work.Destroy(); }
    }
}

Run();
// docs:end

if (CountFiles("logs/2026") != 0 || CountFiles("missing") != -1) return 1;
return RemoveEmpty("logs") == FileError.NotEmpty ? 0 : 2;
