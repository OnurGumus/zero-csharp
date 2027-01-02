#nullable enable
using System;
using System.IO;

// docs:settings
static void ShowSettings(string path)
{
    using var scope = Temporary.Open();
    try
    {
        using var file = File.OpenRead(path);
        using var reader = new StreamReader(file);
        Console.WriteLine(reader.ReadToEnd());
    }
    catch (FileNotFoundException)
    {
        Console.WriteLine("volume=5");
    }
}
// docs:end

// docs:save
static bool SaveSettings(string path, string settings)
{
    return File.TryWriteAllText(path, settings);
}
// docs:end

// docs:log
static bool Log(string path, string message)
{
    return File.TryAppendAllText(path, message)
        && File.TryAppendAllText(path, "\n");
}
// docs:end

// docs:reason
static void ReportCopy(string path, string copy)
{
    FileError error = File.Copy(path.AsSpan(), copy);
    if (error == FileError.None)
        Console.WriteLine("copied");
    else if (error == FileError.NotFound)
        Console.WriteLine("no such file or folder");
    else
        Console.WriteLine("not copied");
}
// docs:end

// docs:backup
static long Backup(string path, string copy)
{
    if (File.GetInfo(path, out FileStatus status) != FileError.None)
        return -1;
    FileError error = File.Copy(path.AsSpan(), copy, overwrite: true);
    return error == FileError.None ? status.Length : -1;
}
// docs:end

static bool CheckLog(string path)
{
    using var scope = Temporary.Open();
    using var file = File.OpenRead(path);
    using var reader = new StreamReader(file);
    string? last = null;
    while (reader.ReadLine() is string line) last = line;
    return last == "three";
}

ShowSettings("missing.txt");
if (!SaveSettings("settings.txt", "volume=7")) return 1;
ShowSettings("settings.txt");
if (!Log("log.txt", "three") || !CheckLog("log.txt"))
    return 2;
Directory.CreateDirectory("work");
if (!File.TryWriteAllText("work/notes.txt", "notes\n")) return 3;
ReportCopy("work/notes.txt", "backup/notes.txt");
Console.WriteLine(Backup("work/notes.txt", "work/notes.bak"));
Console.WriteLine(Backup("work/missing.txt", "work/missing.bak"));
return 0;
