using System;
using System.Collections.Generic;
using System.Globalization;

static class Program
{
    // docs:copy
    static Comparison<string> By(CompareInfo order, CompareOptions options)
    {
        return (a, b) => order.Compare(a, b, options);
    }

    static void PrintSorted(string[] words, CompareInfo order,
        CompareOptions options)
    {
        using var scope = Temporary.Open();
        var copy = new List<string>(words.Length);
        for (int i = 0; i < words.Length; i++)
            copy.Add(words[i]);
        copy.Sort(By(order, options));
        for (int i = 0; i < copy.Count; i++)
        {
            if (i > 0) Console.Write(" ");
            Console.Write(copy[i]);
        }
        Console.WriteLine();
    }
    // docs:end

    // docs:in-place
    static void SortNames(List<string> names, Comparison<string> compare)
    {
        names.Sort(compare);
        for (int i = 0; i < names.Count; i++)
        {
            if (i > 0) Console.Write(" ");
            Console.Write(names[i]);
        }
        Console.WriteLine();
    }
    // docs:end

    // docs:find
    static int Find(CompareInfo order, string line, string query)
    {
        var loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return order.IndexOf(line, query, loose);
    }
    // docs:end

    // docs:trim
    static int FindTrimmed(CompareInfo order, string line, string query)
    {
        using var scope = Temporary.Open();
        return order.IndexOf(line, query.Trim(), CompareOptions.IgnoreCase |
            CompareOptions.IgnoreNonSpace);
    }
    // docs:end

    // docs:case
    static bool SameName(CultureInfo culture, string a, string b)
    {
        return string.Compare(a, b, culture, CompareOptions.IgnoreCase) == 0;
    }
    // docs:end

    // docs:kana
    static int FindKana(CompareInfo japanese)
    {
        return japanese.IndexOf("ファイル名", "ｲﾙ", CompareOptions.IgnoreWidth);
    }
    // docs:end

    static bool CheckEnds(CompareInfo french, CultureInfo culture, string text)
    {
        using var scope = Temporary.Open();
        string word = " résumé ".Trim();
        var options = CompareOptions.IgnoreCase;
        return string.Compare(word, "RÉSUMÉ", culture, options) == 0 &&
            french.IsPrefix(text, word, options) &&
            french.IsSuffix(text, word, options) &&
            french.LastIndexOf(text, word, options) == text.Length - word.Length &&
            french.Compare(word, "résumé") == 0;
    }

#if REJECT
    static string saved;
    static int BadSaveWord(string a, string b)
    {
        saved = a;
        return 0;
    }

    static void BadSave(string[] words)
    {
        using var scope = Temporary.Open();
        var copy = new List<string> { words[0], words[1] };
        copy.Sort(new Comparison<string>(BadSaveWord));
    }

    static string BadItem(string word)
    {
        using var scope = Temporary.Open();
        var copy = new List<string> { word };
        return copy[0];
    }

    static List<string> BadReturn(CompareInfo order)
    {
        using var scope = Temporary.Open();
        var copy = new List<string>();
        copy.Sort(By(order, CompareOptions.None));
        return copy;
    }

    static void BadUnknown(Comparison<string> compare)
    {
        using var scope = Temporary.Open();
        var copy = new List<string>();
        copy.Sort(compare);
    }

    static void BadChoice(CompareInfo order, Comparison<string> other, bool flag)
    {
        using var scope = Temporary.Open();
        var copy = new List<string>();
        copy.Sort(flag ? By(order, CompareOptions.None) : other);
    }

    static void BadOuter(List<string> names, CompareInfo order)
    {
        using var scope = Temporary.Open();
        names.Sort(By(order, CompareOptions.None));
    }
#endif

    static int Main()
    {
        // docs:setup
        var swedish = CultureInfo.GetCultureInfo("sv-SE").CompareInfo;
        Comparison<string> bySwedish = (a, b) => swedish.Compare(a, b);
        var names = new List<string> { "zon", "öl", "ost" };
        // docs:end
        // docs:orders
        var german = CultureInfo.GetCultureInfo("de-DE").CompareInfo;
        var turkish = CultureInfo.GetCultureInfo("tr-TR");
        var american = CultureInfo.GetCultureInfo("en-US");
        var chinese = CultureInfo.GetCultureInfo("zh-CN").CompareInfo;
        var french = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;
        var japanese = CultureInfo.GetCultureInfo("ja-JP").CompareInfo;
        // docs:end
        // docs:words
        string[] words = { "ılık", "ilaç", "çay", "cami", "ısı", "İzmir" };
        string[] shortWords = { "zon", "öl", "ost" };
        string[] places = { "中国", "北京", "上海" };
        string[] files = { "file10", "file2", "File3", "file1" };
        // docs:end
        var longText = "RÉSUMÉ" + new string('x', 300) + "résumé";
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            // docs:sort
            SortNames(names, bySwedish);
            // docs:end
            // docs:show
            PrintSorted(words, turkish.CompareInfo, CompareOptions.None);
            PrintSorted(words, american.CompareInfo, CompareOptions.None);
            PrintSorted(shortWords, swedish, CompareOptions.None);
            PrintSorted(shortWords, german, CompareOptions.None);
            PrintSorted(places, chinese, CompareOptions.None);
            // docs:end
            // docs:files
            var numeric = CompareOptions.NumericOrdering;
            PrintSorted(files, american.CompareInfo, numeric);
            PrintSorted(files, american.CompareInfo, CompareOptions.None);
            // docs:end
            if (words[0] != "ılık" || shortWords[0] != "zon" || files[0] != "file10")
                return 1;
            if (!SameName(turkish, "İSTANBUL", "istanbul") ||
                SameName(american, "İSTANBUL", "istanbul")) return 2;
            if (Find(french, "Un résumé", "RESUME") != 3 ||
                FindTrimmed(french, "Un résumé", " RESUME ") != 3 ||
                Find(french, longText, "missing") != -1 ||
                !CheckEnds(french, american, longText)) return 3;
            if (FindKana(japanese) != 2) return 4;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        return GC.GetTotalAllocatedBytes() == before ? 0 : 5;
    }
}
