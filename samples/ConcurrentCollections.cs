using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace ConcurrentCollectionsSample;

public static class Program
{
    public static int Main()
    {
        var counts = new ConcurrentDictionary<int, int>();
        var queue = new ConcurrentQueue<int>();
        Parallel.For(0, 256, i =>
        {
            counts.AddOrUpdate(i % 4, 1, static (_, n) => n + 1);
            queue.Enqueue(i);
        });
        if (counts.Count != 4 || queue.Count != 256) return 1;
        for (int i = 0; i < 4; i++)
            if (!counts.TryRemove(i, out int n) || n != 64) return 2;
        bool[] seen = new bool[256];
        while (queue.TryDequeue(out int index))
        {
            if (seen[index]) return 3;
            seen[index] = true;
        }
        foreach (bool present in seen) if (!present) return 4;
        if (!queue.IsEmpty || !counts.IsEmpty) return 5;
        Console.WriteLine("PASS concurrent collections");
        return 0;
    }
}
