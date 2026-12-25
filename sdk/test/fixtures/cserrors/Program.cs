// The C# examples of docs/how-to/errors/ that use ordinary handlers.
// samples/ is built by bflat itself, which doesn't run them: the SDK does.
using System;
using System.IO;
using System.Threading;

File.WriteAllText("a.txt", "first");
File.WriteAllText("c.txt", "third");

// docs:copy
string[] names = ["a.txt", "b.txt", "c.txt"];
foreach (string name in names)
{
    try
    {
        Copy(name, name + ".bak");
        Console.WriteLine($"copied {name}");
    }
    catch (IOException e)
    {
        Console.WriteLine($"skipped {name}: {e.Message}");
    }
}

static void Copy(string from, string to)
{
    using var source = new FileStream(from, FileMode.Open, FileAccess.Read);
    using var target = new FileStream(to, FileMode.Create);
    source.CopyTo(target);
}
// docs:end

// docs:value
foreach (string text in new[] { "42", "forty" })
{
    try
    {
        int number = int.Parse(text);
        Console.WriteLine($"{text} is {number}");
    }
    catch (FormatException e)
    {
        Console.WriteLine($"{text}: {e.Message}");
    }
}
// docs:end

Import("good");
try { Import("bad"); }
catch (FormatException e) { Console.WriteLine($"import: {e.Message}"); }
Console.WriteLine($"import.tmp is there: {File.Exists("import.tmp")}");

// docs:finally
static void Import(string text)
{
    File.WriteAllText("import.tmp", text);
    try { Load("import.tmp"); }
    finally { File.Delete("import.tmp"); } // runs either way
}
// docs:end

static void Load(string path)
{
    if (File.ReadAllText(path) == "bad")
        throw new FormatException("bad text");
}

// docs:as-value
Exception? error = Catch.Run(() => Copy("b.txt", "b.txt.bak"));
if (error != null)
    Console.WriteLine($"failed: {error.Message}");
// docs:end

// docs:null
try
{
    Console.WriteLine(NoText()!.Length);
}
catch (NullReferenceException)
{
    Console.WriteLine("there was no text");
}
// docs:end

static string? NoText() => null;

var slots = new SemaphoreSlim(1);
for (int i = 0; i < 3; i++)
{
    try { WithSlot(slots, static () => throw new IOException("no disk")); }
    catch (IOException) { }
}
Console.WriteLine($"free slots: {slots.CurrentCount}");

// docs:slot
static void WithSlot(SemaphoreSlim slots, Action work)
{
    slots.Wait();
    try { work(); }
    finally { slots.Release(); }
}
// docs:end

Arena arena = Arena.Create(16 * 1024);
foreach (string name in names)
    if (TryBackUp(arena, name))
        Console.WriteLine($"copied {name}");
Console.WriteLine($"files left {Growth(() => TryBackUpQuiet(arena, "a.txt"))}");
Console.WriteLine($"missing left {Growth(() => TryBackUpQuiet(arena, "b.txt"))}");

// docs:scope
static bool TryBackUp(Arena work, string name)
{
    Arena.ObjectScope scope;
    // SAFETY: only true or false leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        try
        {
            Copy(name, name + ".bak");
            return true;
        }
        catch (IOException e)
        {
            Console.WriteLine($"skipped {name}: {e.Message}");
            return false;
        }
    }   // the new name, the streams and the exception are freed here
}
// docs:end

static bool TryBackUpQuiet(Arena work, string name)
{
    Arena.ObjectScope scope;
    // SAFETY: only true or false leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        try { Copy(name, name + ".bak"); return true; }
        catch (IOException) { return false; }
    }
}

static long Growth(Func<bool> work)
{
    work();
    long before = GC.GetTotalAllocatedBytes();
    for (int i = 0; i < 100; i++) work();
    return GC.GetTotalAllocatedBytes() - before;
}

Arena attempts = Arena.Create();
Console.WriteLine($"failed {Retry(attempts, "example.org", 3)} times");
Console.WriteLine($"retries left {Growth(() => Retry(attempts, "example.org", 3) == 3)}");
// Another type of exception must outlive the arena's memory.
try { Retry(attempts, "", 3); }
catch (ArgumentException e)
{
    Retry(attempts, "example.org", 3);
    Console.WriteLine($"stopped: {e.Message}");
}

// docs:retry
static void Connect(string host)
{
    if (host == "") throw new ArgumentException("no host");
    throw new IOException(string.Concat("no answer from ", host));
}

// Tries up to limit times. What an attempt makes, the exception and its
// message included, goes to the arena, and the end of the scope frees it:
// nothing else ever would.
static int Retry(Arena attempts, string host, int limit)
{
    int failed = 0;
    while (failed < limit)
    {
        Arena.ObjectScope scope;
        // SAFETY: only the number of failures leaves the block.
        unsafe { scope = attempts.OpenObjectScope(); }
        using (scope)
        {
            try
            {
                Connect(host);
                break;
            }
            catch (IOException)
            {
                failed++; // the exception is the arena's: use it here
            }
        }
    }
    return failed;
}
// docs:end
