#nullable enable
using System;

// An exception runs a finally in a scope with the locals as they were where
// it was thrown, not as they are at the end of the try.
sealed class Box { public string Text = ""; }

static class Program
{
    static int cleaned;

    static int Work(string text, int[] numbers, int at)
    {
        using var scope = Temporary.Open();
        string? last = null;
        var box = new Box();
        try
        {
            box.Text = text.Trim();
            int number = numbers[at];
            last = string.Concat(box.Text, " ", number.ToString());
            try { if (number == 20) return last.Length; }
            finally { box.Text = last + "!"; }
            Console.WriteLine(box.Text);
            return number;
        }
        finally
        {
            cleaned += box.Text.Length;
            Console.WriteLine(last ?? "nothing read");
        }
    }

    // Every round stores its own value before anything can throw.
    static int Rounds(string text, int[] numbers)
    {
        int total = 0;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            string line = text.Trim();
            try { total += 100 / number; }
            finally { total += line.Length; }
        }
        return total;
    }

    static string Caught(string text, int[] numbers, int at)
    {
        using var scope = Temporary.Open();
        int length = 0;
        var error = Catch.Run(() =>
        {
            string line = text.Trim();
            try { length = numbers[at]; }
            finally { length += line.Length; }
        });
        return error == null ? "no error" : "an error";
    }

#if REJECT
    static void BadStore(string text, int[] numbers, int at, Box outer)
    {
        using var scope = Temporary.Open();
        Box box = outer;
        try
        {
            Console.WriteLine(numbers[at]);
            box = new Box();
        }
        finally { box.Text = text.Trim(); }
    }

    static void BadRound(string text, int[] numbers)
    {
        string last = "";
        for (int i = 0; ; i++)
        {
            using var scope = Temporary.Open();
            try
            {
                Console.WriteLine(numbers[i]);
                last = text.Trim();
            }
            finally { Console.WriteLine(last); }
        }
    }

    // The exception comes out of an inner finally.
    static void BadInner(string text, int[] numbers, int at, Box outer)
    {
        using var scope = Temporary.Open();
        Box box = outer;
        try
        {
            try { Console.WriteLine("try"); }
            finally
            {
                Console.WriteLine(numbers[at]);
                box = new Box();
            }
        }
        finally { box.Text = text.Trim(); }
    }

    static void BadCaught(string text, int[] numbers, int at, Box outer)
    {
        using var scope = Temporary.Open();
        Catch.Run(() =>
        {
            Box box = outer;
            try
            {
                Console.WriteLine(numbers[at]);
                box = new Box();
            }
            finally { box.Text = text.Trim(); }
        });
    }
#endif

    static int Main()
    {
        int[] numbers = { 10, 20 };
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (Work(" tea ", numbers, 0) != 10 || Work(" tea ", numbers, 1) != 6) return 1;
            if (Rounds(" tea ", numbers) != 21) return 2;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 4;
        }
        // Not measured: a lambda that uses the method's parameters is made
        // before the scope opens.
        if (Caught(" tea ", numbers, 1) != "no error") return 3;
        for (int i = 0; i < 3; i++)
        {
            int cleanedBefore = cleaned;
            try { Work(" tea ", numbers, 2); return 5; }
            catch (IndexOutOfRangeException) { }
            if (cleaned != cleanedBefore + 3) return 6;
            if (Caught(" tea ", numbers, 2) != "an error") return 7;
        }
        Console.WriteLine("finally passed");
        return 0;
    }
}
