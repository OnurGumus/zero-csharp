#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

static class Program
{
    // docs:ask
    static bool Greet()
    {
        using var scope = Temporary.Open();
        Console.Write("Your name? ");
        string? name = Console.ReadLine();
        if (name == null) return false;
        Console.WriteLine($"Hello, {name.Trim()}!");
        return true;
    }
    // docs:end

    // Ask again until the answer is a number.
    static int AskNumber()
    {
        using var scope = Temporary.Open();
        string? line;
        while ((line = Console.ReadLine()) != null)
        {
            if (int.TryParse(line, out int number)) return number;
            Console.WriteLine($"'{line}' is not a number");
        }
        return -1;
    }

    // docs:order
    static int ReadOrder()
    {
        using var scope = Temporary.Open();
        var prices = new List<int>();
        var totals = new Dictionary<string, int>();
        string? line;
        while ((line = Console.ReadLine()) != null && line != "done")
        {
            string[] parts = line.Split(' ');
            if (parts.Length != 2 || !int.TryParse(parts[1], out int price))
            {
                Console.WriteLine($"Skipped: {line}");
                continue;
            }
            prices.Add(price);
            totals[parts[0]] = price;
        }
        int sum = 0;
        for (int i = 0; i < prices.Count; i++) sum += prices[i];
        Console.WriteLine($"{totals.Count} dishes, {sum}");
        return sum;
    }
    // docs:end

    static int ReadShort()
    {
        using var scope = Temporary.Open();
        var lines = new string?[2];
        for (int i = 0; i < lines.Length; i++) lines[i] = Console.ReadLine();
        Console.WriteLine(lines[1] + lines[0]);
        int count = 0;
        for (int c = Console.Read(); c >= 0 && c != '\n'; c = Console.Read()) count++;
        return count;
    }

    static int ReadCallback() => Temporary.Run(static () => Length());

    static int Length() => Console.ReadLine()!.Length;

#if REJECT
    static string? saved;
    static readonly string?[] all = new string?[1];

    static string? BadReturn()
    {
        using var scope = Temporary.Open();
        return Console.ReadLine();
    }

    static void BadSave()
    {
        using var scope = Temporary.Open();
        string? line;
        while ((line = Console.ReadLine()) != null) saved = line;
    }

    static void BadArray()
    {
        using var scope = Temporary.Open();
        all[0] = Console.ReadLine();
    }

    static void BadWord()
    {
        using var scope = Temporary.Open();
        string? line = Console.ReadLine();
        if (line != null) saved = line.Split(' ')[0];
    }

    static void BadLate()
    {
        string? last = null;
        for (int i = 0; i < 2; i++)
        {
            if (last != null) Console.WriteLine(last);
            using var scope = Temporary.Open();
            last = Console.ReadLine();
        }
    }

    // Waiting for input stops the other fibers too.
    static async Task<int> BadAsyncLine(int id)
    {
        await Temporary.Delay(0);
        return Console.ReadLine() == null ? 0 : id;
    }

    static async Task<int> BadAsyncChar(int id)
    {
        await Temporary.Delay(0);
        return Console.Read();
    }

    static readonly Temporary.AsyncHandler lines = new(BadAsyncLine), chars = new(BadAsyncChar);
#endif

    static int Main()
    {
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (!Greet()) return 1;
            if (AskNumber() != 12) return 2;
            if (ReadOrder() != 13) return 3;
            if (ReadShort() != 5) return 4;
            if (ReadCallback() != 7) return 5;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 6;
        }
        // The end of input gives null, here and in the loops.
        return Greet() || AskNumber() != -1 || ReadOrder() != 0 ? 7 : 0;
    }
}
