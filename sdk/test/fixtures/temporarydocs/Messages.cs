// docs:write
using System;

const string Path = "messages.txt";
File.WriteAllText(Path, "naïve café\n");
File.AppendAllText(Path, "snow ☃ and a clef 𝄞\n");
foreach (string line in File.ReadAllLines(Path))
    Console.WriteLine(line);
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

Console.WriteLine(MessageLength(Path));
Console.WriteLine(MessageLength("missing.txt"));
// docs:end
