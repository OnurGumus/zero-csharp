using System;
using System.Collections.Generic;

// All the objects one request makes go here, up to 1 MB.
Arena memory = Arena.Create(1024, "request", maxCapacity: 1024 * 1024);

foreach (int count in new[] { 1000, 10_000_000, 2000 })
    Serve(memory, count);

static void Serve(Arena memory, int count)
{
    try
    {
        long sum = SumUpTo(memory, count);
        Console.WriteLine($"{count} numbers: {sum}");
    }
    catch (OutOfMemoryException)
    {
        Console.WriteLine($"{count} numbers: too many");
    }
}

// Makes a list of count numbers and adds them up.
static long SumUpTo(Arena memory, int count)
{
    using var scope = Temporary.Open(memory);
    var numbers = new List<int>();
    for (int i = 1; i <= count; i++)
        numbers.Add(i);
    long sum = 0;
    for (int i = 0; i < numbers.Count; i++)
        sum += numbers[i];
    return sum;
}
