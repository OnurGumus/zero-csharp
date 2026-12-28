// Count the primes up to a limit, each part of the range on its own.
// ./run.sh CountPrimes 10000 4
using System;
using System.Threading.Tasks;

namespace CountPrimesSample;

public static class Program
{
    public static void Main(string[] args)
    {
        int limit = 10000, parts = 4;
        if (args.Length > 0 && !int.TryParse(args[0], out limit) ||
            args.Length > 1 && !int.TryParse(args[1], out parts) ||
            limit < 100 || limit > 1000000 || parts < 1 || parts > 100)
        {
            Console.WriteLine("Limit: 100 to 1000000. Parts: 1 to 100.");
            return;
        }

        // The parts can run at the same time and end in any order,
        // so each one writes only to its own element.
        var counts = new int[parts];
        Parallel.For(0, parts, part =>
        {
            int count = 0;
            for (int n = Start(part); n < Start(part + 1); n++)
                if (IsPrime(n))
                    count++;
            counts[part] = count;
        });

        int total = 0;
        for (int part = 0; part < parts; part++)
        {
            int last = Start(part + 1) - 1;
            Console.WriteLine($"{Start(part)} to {last}: {counts[part]}");
            total += counts[part];
        }
        Console.WriteLine($"{total} primes up to {limit}");

        int Start(int part) => (int)((long)limit * part / parts) + 1;
    }

    static bool IsPrime(int n)
    {
        if (n < 2)
            return false;
        for (int d = 2; d * d <= n; d++)
            if (n % d == 0)
                return false;
        return true;
    }
}
