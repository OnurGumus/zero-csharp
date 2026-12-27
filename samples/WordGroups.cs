// Which words appear more than once?
// ./run.sh WordGroups tea coffee tea milk coffee tea
using System;
using System.Linq;

namespace WordGroupsSample;

public static class Program
{
    public static void Main(string[] args)
    {
        if (args.Length == 0)
            args = ["tea", "coffee", "tea", "milk", "coffee", "tea"];

        var repeats = args
            .GroupBy(word => word)
            .Select(group => (Word: group.Key, Count: group.Count()))
            .Where(item => item.Count > 1)
            .OrderByDescending(item => item.Count);

        foreach (var item in repeats)
            Console.WriteLine($"{item.Word}: {item.Count}");
    }
}
