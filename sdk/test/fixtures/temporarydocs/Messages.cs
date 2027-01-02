// docs:write
using System;

static void PrintMessages(string path)
{
    Arena work = Arena.Create(4096);
    try
    {
        Arena.ObjectScope scope;
        // SAFETY: all the lines are printed before the scope closes.
        unsafe { scope = work.OpenObjectScope(); }
        using (scope)
        {
            File.WriteAllText(path, "naïve café\n");
            File.AppendAllText(path, "snow ☃ and a clef 𝄞\n");
            foreach (string line in File.ReadAllLines(path))
                Console.WriteLine(line);
        }
    }
    finally
    {
        // SAFETY: the scope has closed and nothing keeps the arena.
        unsafe { work.Destroy(); }
    }
}

PrintMessages("messages.txt");
// docs:end

// docs:read
static int MessageLength(string path)
{
    Arena arena = Arena.Create(4096);
    int length = File.TryReadAllText(arena, path, out var text)
        ? text.Length
        : -1;
    // SAFETY: only the length leaves this function.
    unsafe { arena.Destroy(); }
    return length;
}

Console.WriteLine(MessageLength("messages.txt"));
Console.WriteLine(MessageLength("missing.txt"));
// docs:end

// docs:count
static int CountLines(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: only the count leaves the scope.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        string[] lines = File.ReadAllLines(path);
        return lines.Length;
    }
}

static void Repeat(string path)
{
    Arena work = Arena.Create(4096);
    try
    {
        for (int i = 0; i < 3; i++)
            Console.WriteLine(CountLines(work, path));
        Console.WriteLine(work.Used);
    }
    finally
    {
        // SAFETY: every call to CountLines has finished.
        unsafe { work.Destroy(); }
    }
}

Repeat("messages.txt");
// docs:end
