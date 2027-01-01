// Test: several threads compare text by a culture's order for the first time,
// at once. A cached culture (CultureInfo.GetCultureInfo) is every thread's,
// and its collator reads its tables on first use: a thread could search
// tables another was still filling, and got a wrong answer.
// Where there are no threads, one compares them all.
// Exit code = number of failed checks.
// Build: ./build.sh CollationThreads

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace CollationThreadsSample;

public static class Program
{
    const int Threads = 4;
    const int Early = 40; // comparisons of each thread, from the moment all are there

    // Cultures with an order of their own.
    static readonly string[] s_cultures =
    {
        "sv-SE", "da-DK", "de-AT", "es-ES", "cs-CZ", "hu-HU", "pl-PL", "tr-TR",
        "sk-SK", "ro-RO", "fi-FI", "nb-NO", "vi-VN", "uk-UA", "fr-CA", "bg-BG",
    };

    // Neighbours here compare by entries of the tables: fractions, digraphs,
    // ligatures, vowels written before their consonant, accents.
    static readonly string[] s_words =
    {
        "\u00bdx", "1b", "\u0133s", "ik", "\u01c6a", "dz", "\ufb01n", "fj", "\u0e40\u0e01", "\u0e01",
        "\u00e6", "af", "a\u0301", "az", "\u00f6", "ch", "ci", "\u015f",
    };

    static readonly int[] s_answers = new int[Threads * Early];
    static int s_here;

    // Every pair's answer, in one number.
    static int Compare(CompareInfo order)
    {
        int all = 0;
        for (int i = 0; i + 1 < s_words.Length; i++)
            all = all * 3 + Math.Sign(order.Compare(s_words[i], s_words[i + 1], CompareOptions.None)) + 1;
        return all;
    }

    static void FirstUse(CompareInfo order, int thread)
    {
        Interlocked.Increment(ref s_here);
        while (Volatile.Read(ref s_here) < Threads) { }
        for (int i = 0; i < Early; i++)
            s_answers[thread * Early + i] = Compare(order);
    }

    public static int Main()
    {
        int wrong = 0;
        bool threads = Parallel.ProcessorCount > 1;
        foreach (string name in s_cultures)
        {
            CompareInfo order = CultureInfo.GetCultureInfo(name).CompareInfo;
            s_here = threads ? 0 : Threads;
            var others = new Task[Threads - 1];
            for (int i = 0; i < others.Length; i++)
            {
                int thread = i + 1;
                others[i] = Task.RunOnThread(() => FirstUse(order, thread));
            }
            FirstUse(order, 0);
            foreach (Task other in others)
                other.Wait();
            int right = Compare(order);
            foreach (int answer in s_answers)
                if (answer != right)
                    wrong++;
        }
        Console.WriteLine(wrong == 0 ? "PASS first comparisons on several threads" : $"FAIL {wrong} first comparisons were wrong");
        return wrong == 0 ? 0 : 1;
    }
}
