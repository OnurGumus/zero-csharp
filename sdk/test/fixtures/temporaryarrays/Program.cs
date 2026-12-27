using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics.Tensors;

static class Program
{
    // docs:sieve
    static int CountPrimes(BitArray primes)
    {
        primes.SetAll(true);
        if (primes.Length > 0) primes[0] = false;
        if (primes.Length > 1) primes[1] = false;
        int count = 0;
        for (int i = 2; i < primes.Length; i++)
        {
            if (!primes[i]) continue;
            count++;
            for (long j = (long)i * i; j < primes.Length; j += i)
                primes[(int)j] = false;
        }
        return count;
    }
    // docs:end

    // docs:bits
    static int CountBelow(int limit)
    {
        using var scope = Temporary.Open();
        return CountPrimes(new BitArray(limit));
    }
    // docs:end

    // docs:copy
    static bool CheckCopy(int[] numbers, string text)
    {
        using var scope = Temporary.Open();
        int[] copy = numbers[1..3];
        copy[0] = 0;
        return numbers[1] == 20 && copy[1] == 30 && text[6..] == "world";
    }
    // docs:end

    // docs:similarity
    static bool CloserToKitten(float[] cat)
    {
        using var scope = Temporary.Open();
        float[] kitten = { 0.8f, 0.2f, 0.5f };
        float[] car = { -0.1f, 0.9f, -0.3f };
        float close = TensorPrimitives.CosineSimilarity(cat, kitten);
        float far = TensorPrimitives.CosineSimilarity(cat, car);
        return close > far;
    }
    // docs:end

    // docs:highest
    static float Highest(float[] scores)
    {
        using var scope = Temporary.Open();
        var p = new float[scores.Length];
        TensorPrimitives.SoftMax(scores, p);
        return TensorPrimitives.Max(p);
    }
    // docs:end

    // docs:list
    static int LongestWord(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string>();
        foreach (string part in text.Split(','))
            words.Add(part.Trim());
        int longest = 0;
        for (int i = 0; i < words.Count; i++)
            if (words[i].Length > longest) longest = words[i].Length;
        return longest;
    }
    // docs:end

    static void AddTrimmed(List<string> words, string text) => words.Add(text.Trim());

    static int CountMixed(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string> { text, text.ToUpperInvariant() };
        AddTrimmed(words, text);
        return words.Count;
    }

    static int TotalLength(List<string> words)
    {
        int total = 0;
        foreach (string word in words) total += word.Length;
        return total;
    }

    static string? FirstOf(List<string> words, int length)
    {
        foreach (string word in words)
            if (word.Length == length) return word;
        return null;
    }

    // Early ways out, a loop inside a loop, numbers, and helpers with loops
    // of their own, over a list from this scope and one from outside it.
    static int EachWord(string text, List<string> outer)
    {
        using var scope = Temporary.Open();
        var words = new List<string>();
        foreach (string part in text.Split(',')) words.Add(part.Trim());
        var lengths = new List<int>();
        foreach (string word in words)
        {
            if (word == "coffee") continue;
            if (word == "stop") break;
            lengths.Add(word.Length);
        }
        int total = 0;
        foreach (int length in lengths) total += length;
        foreach (string a in words)
            foreach (string b in outer)
                if (a.Length == b.Trim().Length) total += 100;
        if (FirstOf(words, 6) is not { Length: 6 }) return -1;
        foreach (string word in words)
            if (word.Length == 3) return total + TotalLength(words) + TotalLength(outer);
        return -2;
    }

    // A Release build gives loops over the same type one local. The loops
    // around the scope store their own value in it before they read it.
    static int EachAround(string text, List<string> outer, string[] parts)
    {
        int total = 0;
        for (int round = 0; round < 2; round++)
        {
            foreach (string word in outer) total += word.Length;
            using (Temporary.Open())
            {
                var words = new List<string> { text.Trim() };
                foreach (string word in words) total += 10 * word.Length;
            }
            foreach (string word in outer) total += word.Length;
        }
        using (Temporary.Open())
        {
            foreach (string part in text.Split('e')) total += part.Trim().Length;
        }
        foreach (string part in parts)
        {
            string copy = part;
            total += copy.Length;
        }
        return total;
    }

    // What a finally block stores counts where the way out through it goes:
    // after the block, at an early return's value and in the next round.
    static int Cleared(string text, List<string> outer)
    {
        string? last = null;
        int total = 0;
        for (int round = 0; round < 3; round++)
        {
            if (last != null) return -1;
            using (Temporary.Open())
            {
                last = text.Trim();
                total += last.Length;
            }
            try
            {
                if (round == 1) continue;
                try { total += outer.Count; }
                finally { total += 10; }
            }
            finally
            {
                try { total += outer[0].Length; }
                finally { last = null; }
            }
            if (last != null) return -2;
        }
        return total;
    }

#if REJECT
    static readonly List<string> kept = new();
    static string saved = "";

    static void BadOuterList(string text)
    {
        using var scope = Temporary.Open();
        kept.Add(text.Trim());
    }

    static void BadEitherList(bool own, string text)
    {
        using var scope = Temporary.Open();
        var words = own ? new List<string>() : kept;
        words.Add(text.Trim());
    }

    static void BadInnerList(string text)
    {
        using var scope = Temporary.Open();
        var lists = new List<List<string>>();
        lists.Add(kept);
        lists[0].Add(text.Trim());
    }

    static string BadListItem(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string>();
        words.Add(text.Trim());
        return words[0];
    }

    static void BadListSave(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string>();
        words.Add(text.Trim());
        saved = words[0];
    }

    static void BadEachSave(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string> { text.Trim() };
        foreach (string word in words) saved = word;
    }

    static void BadEachAdd(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string> { text.Trim() };
        foreach (string word in words) kept.Add(word);
    }

    static void BadEachInner(string text)
    {
        using var scope = Temporary.Open();
        var lists = new List<List<string>>();
        lists.Add(kept);
        foreach (var list in lists) list.Add(text.Trim());
    }

    static string BadEachItem(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string> { text.Trim() };
        foreach (string word in words) return word;
        return "";
    }

    static string? BadEachHelper(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string> { text.Trim() };
        return FirstOf(words, 3);
    }

    // The enumerator itself, kept until the next round or for good.
    static List<string>.Enumerator walker;

    static void BadEachWalker(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string> { text.Trim() };
        walker = words.GetEnumerator();
    }

    static int BadEachRound(string text)
    {
        List<string>.Enumerator each = kept.GetEnumerator();
        int steps = 0;
        for (int i = 0; i < 2; i++)
        {
            using var scope = Temporary.Open();
            if (i > 0 && each.MoveNext()) steps++;
            var words = new List<string> { text.Trim() };
            each = words.GetEnumerator();
        }
        return steps;
    }

    static bool BadEachLater(string text)
    {
        List<string>.Enumerator each;
        using (Temporary.Open())
        {
            var words = new List<string> { text.Trim() };
            each = words.GetEnumerator();
        }
        return each.MoveNext();
    }

    // Only some ways to the read store a new value first.
    static void BadSometimes(string text, int which)
    {
        string last;
        using (Temporary.Open()) last = text.Trim();
        switch (which)
        {
            case 0: last = "a"; break;
            case 1: last = "b"; break;
            case 2: break;
        }
        saved = last;
    }

    static void BadNextRound(string text)
    {
        string last = "";
        for (int i = 0; i < 2; i++)
        {
            Console.WriteLine(last);
            using (Temporary.Open()) last = text.Trim();
        }
    }

    // A finally that stores only sometimes, one that reads, one that another
    // exit runs, and an exception that comes before the store.
    static void BadFinallySometimes(string text, bool clear)
    {
        string? last;
        using (Temporary.Open()) last = text.Trim();
        try { Console.WriteLine("done"); }
        finally { if (clear) last = null; }
        saved = last!;
    }

    static void BadFinallyReads(string text)
    {
        string? last;
        using (Temporary.Open()) last = text.Trim();
        try { Console.WriteLine("done"); }
        finally { saved = last!; last = null; }
    }

    static void BadFinallyInner(string text, bool skip)
    {
        string? last;
        using (Temporary.Open()) last = text.Trim();
        try
        {
            if (skip) goto end;
            try { Console.WriteLine("done"); }
            finally { last = null; }
        }
        finally { Console.WriteLine("end"); }
    end:
        saved = last!;
    }

    // What a finally inside the scope stores is a temporary value as well.
    static void BadFinallyWithin(string text)
    {
        string? last;
        using (Temporary.Open())
        {
            last = text.Trim();
            try { Console.WriteLine("done"); }
            finally { last = text.Trim(); }
        }
        saved = last;
    }

    static string BadFinallyReturn(string text, int count)
    {
        string last = "";
        for (int i = 0; i < 2; i++)
        {
            using (Temporary.Open())
            {
                last = text.Trim();
                try { if (count == i) break; }
                finally { last = text.Trim(); }
            }
            last = "";
        }
        return last;
    }

    static void BadFinallyCatch(string text)
    {
        string? last;
        using (Temporary.Open()) last = text.Trim();
        try { Console.WriteLine("done"); last = null; }
        catch (Exception) { Console.WriteLine("failed"); }
        saved = last!;
    }

    static void BadCatchInFinally(string text)
    {
        string? last;
        using (Temporary.Open()) last = text.Trim();
        try { Console.WriteLine("done"); }
        finally
        {
            try { Console.WriteLine("end"); last = null; }
            catch (Exception) { Console.WriteLine("failed"); }
        }
        saved = last!;
    }

    static void BadReference(string text)
    {
        string last = "";
        ref string kept = ref last;
        using (Temporary.Open()) last = text.Trim();
        saved = kept;
    }

    // A helper's finally may only dispose the enumerator of a foreach.
    static int CountAndSave(List<string> words)
    {
        try { return words.Count; }
        finally { saved = words[0]; }
    }

    static int BadEachFinally(string text)
    {
        using var scope = Temporary.Open();
        var words = new List<string> { text.Trim() };
        return CountAndSave(words);
    }

    static BitArray BadBits(int n)
    {
        using var scope = Temporary.Open();
        return new BitArray(n, true);
    }

    static int[] BadCopy(int[] numbers)
    {
        using var scope = Temporary.Open();
        return numbers[1..3];
    }

    static ReadOnlySpan<float> BadSpan(int n)
    {
        using var scope = Temporary.Open();
        return new float[n];
    }

    static string[] BadStrings(string[] values)
    {
        using var scope = Temporary.Open();
        return values[1..3];
    }
#endif

    static int Main()
    {
        var primes = new BitArray(100);
        int[] numbers = { 10, 20, 30, 40, 50 };
        float[] cat = { 0.9f, 0.1f, 0.4f };
        float[] car = { -0.1f, 0.9f, -0.3f };
        float[] scores = { 1000, 1001, 1002 };
        var equal = new float[1024];
        if (CountBelow(50_000) != 5133) return 6;
        string text = "tea , coffee , milk";
        for (int i = 0; i < 5; i++) text += " , " + text;
        var sweet = new List<string> { "sugar", " mint " };
        string[] parts = { "a", "bc" };
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (CountPrimes(primes) != 25 || primes[0] || primes[1] ||
                !primes[97] || primes[91] ||
                CountBelow(0) != 0 || CountBelow(2) != 0 ||
                CountBelow(3) != 1 || CountBelow(100) != 25) return 1;
            if (!CheckCopy(numbers, "hello world") || numbers[1] != 20 ||
                CheckCopy(numbers, "hello there")) return 2;
            if (!CloserToKitten(cat) || CloserToKitten(car)) return 3;
            float best = Highest(scores);
            if (!(best > 0.6652f && best < 0.6653f) || scores[0] != 1000 ||
                Highest(equal) != 1f / 1024) return 4;
            if (LongestWord(text) != 6 || CountMixed(" tea ") != 3) return 7;
            if (EachWord("tea, coffee ,milk,stop,cake", sweet) != 339) return 8;
            if (EachAround(" tea ", sweet, parts) != 109) return 9;
            if (Cleared(" tea ", sweet) != 48) return 10;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 5;
        }
        Console.WriteLine("arrays passed");
        return 0;
    }
}
