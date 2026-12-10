// Example: a small .NET console program brought to zero mode in steps, for
// docs/from-dotnet/first-port.md. It counts the words of a text file and
// prints the most common ones.
// Step 1: the program as written for .NET; only its sort changed. It works,
//         and leaks: nothing it makes with new is ever freed.
// Step 2: the same work in a loop, first leaking on every round, then in an
//         object scope that frees each round's objects.
// Step 3: a missing file, recovered from with Catch.Run where .NET would
//         use try/catch.
// Writes notes.tmp. Exit code = number of failed checks.
// Build: ./build.sh FirstPort

using System;
using System.Collections.Generic;
using System.IO;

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
        // .NET: counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key)
        var sorted = new List<KeyValuePair<string, int>>(counts);
        sorted.Sort(static (x, y) => x.Value != y.Value
            ? y.Value.CompareTo(x.Value)
            : string.CompareOrdinal(x.Key, y.Key));

        string report = $"{counts.Count} different words in {path}\n";
        for (int i = 0; i < top && i < sorted.Count; i++)
            report += $"  {sorted[i].Key,-5} {sorted[i].Value,2}\n";
        return report;
    }
    // docs:end

    public static int Main(string[] args)
    {
        File.WriteAllText(Notes,
            "The cat sat on the mat.\nThe dog sat on the log.\nThe end.\n");

        if (args.Length > 0 && args[0] == "try")
        {
            // Run by hand, `./run.sh FirstPort try`: the .NET way. In zero
            // mode the catch block never runs; the throw ends the program
            // with its message.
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

        // Step 2, before: a loop that makes a report each round. Every
        // round's strings, dictionary and list stay on the heap.
        // docs:loop-leaks
        long before = GC.GetTotalAllocatedBytes();
        int length = 0;
        for (int round = 0; round < 1000; round++)
            length += Report(Notes, 3).Length;
        long grew = GC.GetTotalAllocatedBytes() - before;
        Console.WriteLine(
            $"1000 reports: the heap grew {(grew > 0 ? "every round" : "0")}");
        // docs:end
        Check("each round allocates", grew >= 1000 * 1024);

        // Step 2, after: the same loop, each round in an object scope, which
        // frees what the round made when its block ends.
        // docs:loop-scope
        Arena work = Arena.Create(16 * 1024);
        before = GC.GetTotalAllocatedBytes();
        length = 0;
        for (int round = 0; round < 1000; round++)
        {
            Arena.ObjectScope objects;
            // SAFETY: only a number leaves the block, nothing made in it.
            unsafe { objects = work.OpenObjectScope(); }
            using (objects)
            {
                length += Report(Notes, 3).Length;
            }   // the round's strings, dictionary and list are freed here
        }
        grew = GC.GetTotalAllocatedBytes() - before;
        Console.WriteLine($"1000 reports in a scope: the heap grew {grew}");
        // docs:end
        Check("the scope's rounds report the same", length == 1000 * 64);

        // Step 3: the missing file, with Catch.Run instead of try/catch.
        // docs:catch-run
        Exception error = Catch.Run(static () =>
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
