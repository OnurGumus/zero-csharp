using System;

// docs:bytes
static long CountBytes(Span<byte> chunk)
{
    if (chunk.IsEmpty) return -1;
    long total = 0;
    int count;
    while ((count = In.Read(chunk)) > 0)
        total += count;
    return total;
}
// docs:end

// docs:keys
static int Has(ConsoleKeyInfo key, ConsoleModifiers modifier)
{
    return (key.Modifiers & modifier) != 0 ? 1 : 0;
}

static void PrintKey(ConsoleKeyInfo key)
{
    int shift = Has(key, ConsoleModifiers.Shift);
    int alt = Has(key, ConsoleModifiers.Alt);
    int ctrl = Has(key, ConsoleModifiers.Control);
    int code = (int)key.Key;
    int character = key.KeyChar;
    using var scope = Temporary.Open();
    Console.Write($"key {code,3} char {character,4} ");
    Console.WriteLine($"shift {shift} alt {alt} ctrl {ctrl}");
}

static void ReadKeys()
{
    while (true)
    {
        ConsoleKeyInfo key = Console.ReadKey(intercept: true);
        if (key.KeyChar == 'q') return;
        PrintKey(key);
    }
}
// docs:end

ReadKeys();
Console.WriteLine(CountBytes(stackalloc byte[7]));
