// Example: a small .NET console program brought to zero mode in steps, for
// docs/from-dotnet/first-port.md. It counts the words of a text file and
// prints the most common ones.
// Step 1: the program as written for .NET, LINQ included, unchanged. It
//         works, and leaks: nothing it makes with new is ever freed.
// Step 2: prepare the report once and make a labelled copy per recipient,
//         first on the heap and then in a temporary scope.
// Step 3: a missing file, recovered from with Catch.Run where .NET would
//         use try/catch.
// Writes notes.tmp. Exit code = number of failed checks.
// Build: ./build.sh FirstPort

#nullable enable annotations
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FirstPortSample;

public static class Program
{
    const string Notes = "notes.tmp";
    const string Missing = "missing.tmp";
    static int s_failed;

    static void Check(string name, bool ok)
    {
        if (ok)
            return;
        s_failed++;
        Console.WriteLine($"  failed: {name}");
    }

    // docs:count
    static readonly char[] s_separators = { ' ', '\n', '\r', ',', '.' };

    static Dictionary<string, int> CountWords(string path)
    {
        string text = File.ReadAllText(path);
        var counts = new Dictionary<string, int>();
        foreach (string word in text.Split(s_separators,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            string key = word.ToLowerInvariant();
            counts.TryGetValue(key, out int n);
            counts[key] = n + 1;
        }
        return counts;
    }
    // docs:end

    // docs:report
    static string Report(string path, int top)
    {
        Dictionary<string, int> counts = CountWords(path);
        var common = counts.OrderByDescending(p => p.Value)
                           .ThenBy(p => p.Key, StringComparer.Ordinal)
                           .Take(top);

        string report = $"{counts.Count} different words in {path}\n";
        foreach (var (word, n) in common)
            report += $"  {word,-5} {n,2}\n";
        return report;
    }
    // docs:end

    public static int Main(string[] args)
    {
        File.WriteAllText(Notes,
            "The cat sat on the mat.\nThe dog sat on the log.\nThe end.\n");

        if (args.Length > 0 && args[0] == "try")
        {
            // Run by hand: the .NET way. The SDK makes the catch block run.
            // In a direct bflat build (`./run.sh FirstPort try`) it never
            // does; the throw ends the program with its message.
            // docs:try-catch
            try
            {
                Console.Write(Report(Missing, 3));
            }
            catch (FileNotFoundException)
            {
                Console.WriteLine($"no report: {Missing} isn't there");
            }
            // docs:end
            return 0;
        }

        // Step 1: run once, as in .NET.
        // docs:run-once
        Console.Write(Report(Notes, 3));
        // docs:end
        Check("the report", Report(Notes, 1) ==
            "8 different words in notes.tmp\n  the    5\n");

        // Step 2. All recipients get the same report with their own heading.
        int copies = args.Length == 0 ? 1000 : int.Parse(args[0]);
        if (copies <= 0 || copies > int.MaxValue / 72)
            throw new ArgumentOutOfRangeException(nameof(copies));
        bool scopedOnly = args.Length > 1 && args[1] == "scoped-only";
        int expected = copies * 72;
        string report = Report(Notes, 3);
        string[] headings = { "For Ann\n", "For Ben\n" };
        if (!scopedOnly)
        {
            // docs:loop-leaks
            long before = GC.GetTotalAllocatedBytes(true);
            int length = 0;
            for (int i = 0; i < copies; i++)
            {
                string copy = headings[i % 2] + report;
                length += copy.Length;
            }
            long grew = GC.GetTotalAllocatedBytes(true) - before;
            string growth = grew > 0 ? "every round" : "0";
            Console.WriteLine($"{copies} reports: the heap grew {growth}");
            // docs:end
            Check("each round allocates", grew >= (long)expected * sizeof(char));
            Check("unscoped report lengths", length == expected);
        }

#if !ZERO
        // SAFETY: direct bflat builds lack the SDK check. Only lengths survive.
        unsafe
#endif
        {
            // docs:loop-scope
            long before = GC.GetTotalAllocatedBytes(true);
            int length = 0;
            for (int i = 0; i < copies; i++)
            {
                string heading = headings[i % 2];
                using var scope = Temporary.Open();
                string copy = heading + report;
                length += copy.Length;
            }
            long grew = GC.GetTotalAllocatedBytes(true) - before;
            Console.WriteLine(
                $"{copies} reports in a scope: the heap grew {grew}");
            // docs:end
            Check("scoped report lengths", length == expected);
        }

        // Step 3: the missing file, with Catch.Run instead of try/catch.
        // docs:catch-run
        Exception? error = Catch.Run(static () =>
            Console.Write(Report(Missing, 3)));
        if (error is FileNotFoundException)
            Console.WriteLine($"no report: {Missing} isn't there");
        else if (error != null)
            throw error;   // not the failure we expected: pass it on
        // docs:end
        Check("the missing file comes back", error is FileNotFoundException);

        File.Delete(Notes);
        return s_failed;
    }
}
