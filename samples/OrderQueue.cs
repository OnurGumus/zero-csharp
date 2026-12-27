// Queue each ticket once, even when the same number arrives twice.
// ./run.sh OrderQueue 2 1 2 3
using System;
using System.Collections.Generic;

namespace OrderQueueSample;

public static class Program
{
    public static void Main(string[] args)
    {
        string[][] orders =
        [
            ["Soup", "Bread", "Soup"],
            ["Tea", "Tea"],
            ["Bread", "Jam"]
        ];
        if (args.Length == 0)
            args = ["2", "1", "2", "3"];

        var seen = new HashSet<int>();
        var pending = new Queue<int>();
        foreach (string ticket in args)
        {
            if (!int.TryParse(ticket, out int id) ||
                id < 1 || id > orders.Length)
                Console.WriteLine($"Unknown ticket: {ticket}");
            else if (seen.Add(id))
                pending.Enqueue(id);
        }

        while (pending.Count > 0)
        {
            int id = pending.Dequeue();
            Console.WriteLine($"Order {id}");
            PrintItems(orders[id - 1]);
        }
    }

    static void PrintItems(string[] order)
    {
#if !ZERO
        // SAFETY: direct bflat builds leave the lifetime check to us.
        unsafe
#endif
        {
            // Only this order needs the names and counts.
            using var scope = Temporary.Open();
            var names = new List<string>();
            var counts = new Dictionary<string, int>();
            foreach (string item in order)
            {
                if (!counts.TryGetValue(item, out int count))
                    names.Add(item);
                counts[item] = count + 1;
            }

            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                Console.WriteLine($"  {counts[name]} x {name}");
            }
        }
    }
}
