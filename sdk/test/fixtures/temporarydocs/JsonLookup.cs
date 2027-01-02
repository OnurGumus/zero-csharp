using System;
using System.Text.Json;

// docs:optional
static void PrintDates(Arena work, string json)
{
    Arena.ObjectScope scope;
    // SAFETY: all elements are used before the scope closes.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.TryGetProperty("died", out JsonElement died))
            Console.WriteLine($"died {died.GetInt32()}");
        else
            Console.WriteLine("no date of death");
        bool small = root.GetProperty("born").TryGetByte(out _);
        Console.WriteLine($"born fits a byte: {small}");
    }
}
// docs:end

// docs:clone
static int ReadCopy(Arena work, string json)
{
    Arena.ObjectScope scope;
    // SAFETY: both documents stay here. Only the number leaves.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        JsonElement kept;
        using (var doc = JsonDocument.Parse(json))
            kept = doc.RootElement[1].Clone();
        return kept.GetProperty("a")[1].GetInt32();
    }
}
// docs:end

// docs:run
static void Run()
{
    Arena work = Arena.Create(16 * 1024);
    try
    {
        PrintDates(work, """{"born":1815}""");
        PrintDates(work, """{"born":7,"died":70}""");
        Console.WriteLine(ReadCopy(work, """[1, {"a": [2, 3]}]"""));
    }
    finally
    {
        // SAFETY: both functions have closed their scopes.
        unsafe { work.Destroy(); }
    }
}

Run();
// docs:end
