#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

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

    static int FirstByte(string name)
    {
        using var scope = Temporary.Open();
        Stream? stream = null;
        try
        {
            stream = File.OpenRead(name);
            return stream.ReadByte();
        }
        finally { stream?.Dispose(); }
    }

    // Null before the scope opens.
    static int LastByte(string name, int rounds)
    {
        int last = 0;
        for (int i = 0; i < rounds; i++)
        {
            Stream? stream = null;
            using var scope = Temporary.Open();
            try
            {
                stream = File.OpenRead(name);
                last = stream.ReadByte();
            }
            finally { stream?.Dispose(); }
        }
        return last;
    }

    // An out variable that is still null when the open fails.
    static int TryFirst(string name)
    {
        using var scope = Temporary.Open();
        FileStream? stream = null;
        try
        {
            if (!FileStream.TryOpen(name, FileMode.Open, FileAccess.Read, out stream, out _, 64)) return 0;
            return stream.ReadByte();
        }
        finally { stream?.Dispose(); }
    }

    // Two scopes use one variable, which is null again before the second.
    static int Twice(string name)
    {
        int total = 0;
        Stream? stream = null;
        using (Temporary.Open())
        {
            try
            {
                stream = File.OpenRead(name);
                total += stream.ReadByte();
            }
            finally { stream?.Dispose(); }
        }
        stream = null;
        using (Temporary.Open())
        {
            try
            {
                stream = File.OpenRead(name);
                total += stream.ReadByte();
            }
            finally { stream?.Dispose(); }
        }
        return total;
    }

    static string UsesNull(int number)
    {
        using var scope = Temporary.Open();
        var error = Catch.Run(() =>
        {
            string? line = null;
            Console.WriteLine(line!.Length + number);
        });
        return error == null ? "no error" : "an error";
    }

    static void Close(Stream? stream) => stream?.Dispose();

    static void Label(Box? box, string text)
    {
        if (box != null) box.Text = text.Trim();
    }

    // A helper gets the null, and a variable is cleared for the next round.
    static int Cleared(string name, string text, int[] numbers)
    {
        int total = 0;
        Stream? stream = null;
        string? line = null;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            Box? box = null;
            try
            {
                stream = File.OpenRead(name);
                line = text.Trim();
                box = new Box();
                total += stream.ReadByte() / number;
            }
            finally
            {
                Close(stream);
                Label(box, text);
                total += line == null ? 0 : line.Length;
                stream = null;
                line = null;
            }
        }
        return total;
    }

    static int Nulls(string text, int[] numbers, int at)
    {
        using var scope = Temporary.Open();
        Box? box = null;
        string? line = null;
        try
        {
            int number = numbers[at];
            box = new Box();
            line = text.Trim();
            return number;
        }
        finally
        {
            if (box != null) box.Text = text.Trim();
            if (!(line == null)) cleaned += line.Length;
        }
    }

    // Null in the finally only when it isn't used.
    static int Opened(string name)
    {
        using var scope = Temporary.Open();
        Stream stream = null!;
        bool opened = false;
        try
        {
            stream = File.OpenRead(name);
            opened = true;
            return stream.ReadByte();
        }
        finally { if (opened) stream.Dispose(); }
    }

    // The check has to finish with a variable that stays null in a loop.
    static int StaysNull(int count)
    {
        using var scope = Temporary.Open();
        string? label = null;
        for (int i = 0; i < count; i++) label = i % 2 == 0 ? label : null;
        return label == null ? count : 0;
    }

    // The inner finally always sets what the outer one uses.
    static void Inner(string text, int[] numbers, int at, Box outer)
    {
        using var scope = Temporary.Open();
        var mine = new Box();
        Box box = outer;
        try
        {
            try { cleaned += numbers[at]; }
            finally { box = mine; }
        }
        finally { box.Text = text.Trim(); }
    }

    // Nothing can throw before the box is replaced.
    static void Choice(string text, int count, Box outer)
    {
        using var scope = Temporary.Open();
        var first = new Box();
        var second = new Box();
        Box box = outer;
        try
        {
            if (count + 1 > 0) box = first;
            else box = second;
            cleaned += 100 / count;
        }
        finally { box.Text = text.Trim(); }
    }

    // The call is on one path only, and nothing throws on the other.
    static void Skips(string text, int count, Box outer)
    {
        using var scope = Temporary.Open();
        var first = new Box();
        var second = new Box();
        Box box = outer;
        try
        {
            if (count > 1)
            {
                box = first;
                Console.WriteLine("more than one");
            }
            box = second;
            cleaned += 100 / count;
        }
        finally { box.Text = text.Trim(); }
    }

    // Each round sets the line again before its scope opens.
    static int Reset(string text, int[] numbers)
    {
        int total = 0;
        foreach (int number in numbers)
        {
            string line = "none";
            using var scope = Temporary.Open();
            try
            {
                total += 100 / number;
                line = text.Trim();
            }
            finally { total += line.Length; }
        }
        return total;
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

    // The inner finally puts the older box back.
    static void BadPutBack(string text, int[] numbers, int at, Box outer)
    {
        using var scope = Temporary.Open();
        var mine = new Box();
        Box box = mine;
        try
        {
            try { Console.WriteLine(numbers[at]); }
            finally { box = outer; }
            box = mine;
        }
        finally { box.Text = text.Trim(); }
    }

    // One path through the loop doesn't set the line again.
    static void BadReset(string text, int[] numbers)
    {
        string line = "none";
        foreach (int number in numbers)
        {
            if (number != 0) line = "again";
            using var scope = Temporary.Open();
            try
            {
                Console.WriteLine(100 / number);
                line = text.Trim();
            }
            finally { Console.WriteLine(line); }
        }
    }

    // TryGetValue throws for a null key before it sets the variable.
    static void BadLookup(string text, string[] keys)
    {
        string? last = "";
        foreach (string key in keys)
        {
            using var scope = Temporary.Open();
            var words = new Dictionary<string, string>();
            words["a"] = text.Trim();
            try { words.TryGetValue(key, out last); }
            finally { Console.WriteLine(last); }
        }
    }

    // The box of the last round, which is only null in the first.
    static void BadBefore(string text, int[] numbers)
    {
        Box? box = null;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            if (box != null) Console.WriteLine(box.Text);
            box = new Box();
            box.Text = text.Trim();
        }
    }

    static void BadOut(string text, int[] numbers)
    {
        string? last = null;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            if (last != null) Console.WriteLine(last);
            var words = new Dictionary<string, string>();
            words["a"] = text.Trim();
            words.TryGetValue("a", out last);
        }
    }

    // The null is the key, not what the local gets.
    static string BadNullKey(string text)
    {
        string? found;
        using (Temporary.Open())
        {
            var words = new Dictionary<string, string>();
            words["a"] = text.Trim();
            words.TryGetValue(null!, out found);
        }
        return found ?? "";
    }

    static void BadKeyRound(string text, int[] numbers)
    {
        string? last = null;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            if (last != null) Console.WriteLine(last);
            var words = new Dictionary<string, string>();
            words["a"] = text.Trim();
            words.TryGetValue(null!, out last);
        }
    }

    // Null again on one of the two ways to the second scope.
    static void BadSecond(string text, bool clear, Box outer)
    {
        Box? box = null;
        using (Temporary.Open()) Console.WriteLine(text.Trim());
        box = outer;
        if (clear) box = null;
        using (Temporary.Open())
        {
            if (box != null) box.Text = text.Trim();
        }
    }

    // The finally uses the box when the try didn't get to make it.
    static void BadUnset(string text, int[] numbers, int at)
    {
        using var scope = Temporary.Open();
        Box box = null!;
        try
        {
            cleaned += numbers[at];
            box = new Box();
        }
        finally { box.Text = text.Trim(); }
    }

    static void BadStoreNull(string text)
    {
        Box box = null!;
        using (Temporary.Open()) box.Text = text.Trim();
        Console.WriteLine(box.Text);
    }

    // In a catch: the caller's box, last round's text, and what a filter
    // or a finally on the way there stored.
    static void BadCatchStore(string text, int[] numbers, int at, Box outer)
    {
        using var scope = Temporary.Open();
        Box box = outer;
        try { Console.WriteLine(numbers[at]); box = new Box(); }
        catch (IndexOutOfRangeException) { box.Text = text.Trim(); }
    }

    static void BadCatchAfter(string text, int[] numbers, int at, Box outer)
    {
        using var scope = Temporary.Open();
        Box box = outer;
        try { Console.WriteLine(numbers[at]); box = new Box(); }
        catch (IndexOutOfRangeException) { }
        box.Text = text.Trim();
    }

    static void BadCatchRound(string text, int[] numbers)
    {
        string? last = null;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            try { Console.WriteLine(100 / number); last = text.Trim(); }
            catch (DivideByZeroException) { if (last != null) Console.WriteLine(last); }
        }
    }

    static void BadCatchFilter(int[] numbers, int at)
    {
        Exception? keep = null;
        using (Temporary.Open())
        {
            try { Console.WriteLine(numbers[at]); }
            catch (Exception error) when ((keep = error) != null) { }
        }
        Console.WriteLine(keep == null ? "" : keep.Message);
    }

    static void BadCatchFinally(string text, int[] numbers, int at, Box outer)
    {
        using var scope = Temporary.Open();
        Box? box = null;
        try
        {
            try { Console.WriteLine(numbers[at]); box = new Box(); }
            finally { box ??= outer; }
        }
        catch (IndexOutOfRangeException) { if (box != null) box.Text = text.Trim(); }
    }

    static void BadNullList(string text)
    {
        List<string> words = null!;
        using (Temporary.Open()) words.Add(text.Trim());
        Console.WriteLine(words[0]);
    }

    static string saved = "";

    // On UEFI the program goes on after using a null.
    static void BadAfterNull(string text)
    {
        using var scope = Temporary.Open();
        Box box = null!;
        box.Text = "set";
        saved = text.Trim();
    }

    sealed class Keeper
    {
        public void Keep(string text) => saved = text;
    }

    static void BadNullKeeper(string text)
    {
        using var scope = Temporary.Open();
        Keeper keeper = null!;
        keeper.Keep(text.Trim());
    }

    sealed class Last<T>
    {
        static T? last;
        public void Keep(T value) => last = value;
        public void KeepAny<U>(U value) => Last<U>.last = value;
    }

    static void BadNullGeneric(string text)
    {
        using var scope = Temporary.Open();
        Last<string> keeper = null!;
        keeper.Keep(text.Trim());
    }

    static void BadNullMethod(string text)
    {
        using var scope = Temporary.Open();
        Last<int> keeper = null!;
        keeper.KeepAny(text.Trim());
    }

    static void Replace(Box? box, string text, Box outer)
    {
        box = box == null ? outer : box;
        if (box != null) box.Text = text.Trim();
    }

    static void BadHelper(string text, Box outer)
    {
        using var scope = Temporary.Open();
        Replace(null, text, outer);
    }

    // Cleared on one path only.
    static void BadClear(string text, int[] numbers)
    {
        string? line = null;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            try
            {
                Console.WriteLine(100 / number);
                line = text.Trim();
            }
            finally
            {
                Console.WriteLine(line ?? "none");
                if (number > 1) line = null;
            }
        }
    }

    // Cleared, and then set again by the same finally.
    static void BadAgain(string text, int[] numbers)
    {
        string? line = "";
        using (Temporary.Open())
        {
            try { Console.WriteLine(numbers[0]); }
            finally
            {
                line = null;
                line = text.Trim();
            }
        }
        Console.WriteLine(line);
    }

    static void BadSometimes(string text, int[] numbers)
    {
        string? line = null;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            if (line != null) Console.WriteLine(line);
            try { Console.WriteLine(100 / number); }
            finally
            {
                line = null;
                if (number > 1) line = text.Trim();
            }
        }
    }

    static bool Seen(Box box) => box.Text == "";

    // The filter runs, and stores, before the catch.
    static void BadFilter(string text, int[] numbers, int at, Box outer)
    {
        Box? box = null;
        try { Console.WriteLine(numbers[at]); }
        catch (Exception) when (Seen(box = outer)) { }
        using (Temporary.Open())
        {
            if (box != null) box.Text = text.Trim();
        }
    }

    static void BadLater(string text, int[] numbers, Box outer)
    {
        Box? box = null;
        foreach (int number in numbers)
        {
            using var scope = Temporary.Open();
            if (box != null) box.Text = text.Trim();
            box = outer;
        }
    }

    static void Grow(Dictionary<string, int> counts, int[] numbers, int at)
    {
        counts.EnsureCapacity(100);
        Console.WriteLine(numbers[at]);
    }

    // Grow moves the entries and then throws: the inner try, which starts
    // right after the call, never runs.
    static void BadGrow(int[] numbers, int at)
    {
        using var scope = Temporary.Open();
        var counts = new Dictionary<string, int>();
        var keys = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        ref int count = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, "a".AsSpan(), out _);
        try
        {
            Grow(counts, numbers, at);
            try { Console.WriteLine("grown"); }
            finally { count = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, "b".AsSpan(), out _); }
        }
        finally { count++; }
    }

    static bool Find(out Box box, Box outer) { box = outer; return true; }

    // Set through its address, so it isn't null any more.
    static void BadNull(string text, Box outer)
    {
        Box? box = null;
        Find(out box, outer);
        using var scope = Temporary.Open();
        if (box != null) box.Text = text.Trim();
    }

    // A boxed false isn't null.
    static void BadBoxed(string text, Box outer)
    {
        using var scope = Temporary.Open();
        string? line = null;
        bool set = line != null;
        if ((object)set != null) outer.Text = text.Trim();
    }

    static void BadMaybe(string text, bool mine, Box outer)
    {
        using var scope = Temporary.Open();
        Box? box = null;
        if (mine) box = new Box();
        else if (text.Length > 3) box = outer;
        if (box != null) box.Text = text.Trim();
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

    enum Size { Small, Large }

    // What a finally reads through a null is no temporary value, also when a
    // flag says that it isn't null.
    static int Ready(int[] numbers, int at, Box outer)
    {
        int first = 0, second = 0;
        var size = Size.Small;
        string? kept = null;
        using (Temporary.Open())
        {
            bool ready = false;
            List<int>? sizes = null;
            Dictionary<string, int>? counts = null;
            Size[]? all = null;
            Box? box = null;
            try
            {
                sizes = new List<int>();
                counts = new Dictionary<string, int>();
                all = new Size[1];
                sizes.Add(numbers[at]);
                counts["a"] = 2;
                all[0] = Size.Large;
                box = outer;
                ready = true;
            }
            finally
            {
                if (ready)
                {
                    first = sizes![0];
                    second = counts!["a"];
                    size = all![0];
                    kept = box!.Text;
                }
            }
        }
        return first + second + (size == Size.Large ? 100 : 0) + kept.Length;
    }

    // A catch finds the same nulls as a finally.
    static int CaughtByte(string name)
    {
        using var scope = Temporary.Open();
        Stream? stream = null;
        int first = -1;
        try
        {
            stream = File.OpenRead(name);
            first = stream.ReadByte();
            stream.Dispose();
        }
        catch (IOException)
        {
            if (stream != null) stream.Dispose();
            return -2;
        }
        return first;
    }

    static int CaughtLine(string text, int[] numbers, int at)
    {
        using var scope = Temporary.Open();
        string? line = null;
        Box? box = null;
        try
        {
            int number = numbers[at];
            line = string.Concat(text.Trim(), number.ToString());
            box = new Box();
            box.Text = line;
        }
        catch (IndexOutOfRangeException)
        {
            if (box != null) box.Text = text.Trim();
            line ??= text.Trim();
        }
        finally { cleaned += line == null ? 0 : line.Length; }
        return line.Length;
    }

    static void Negative(int n)
    {
        if (n < 0) throw new InvalidOperationException(n.ToString());
    }

    static void Show(int n)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(n.ToString());
    }

    static bool Actions(int n)
    {
        using var scope = Temporary.Open();
        var direct = Catch.Run(() => { if (n < 0) throw new InvalidOperationException(); });
        var helper = Catch.Run(() => Negative(n));
        var cached = Catch.Run(() => throw new InvalidOperationException());
        return direct != null && helper != null && cached != null;
    }

    static void ClearBeforeCatch(string text, int divisor)
    {
        string? x = null;
        try
        {
            using var scope = Temporary.Open();
            try { x = text.Trim(); Console.WriteLine(x.Length / divisor); }
            finally { x = null; }
        }
        catch { Console.WriteLine(x); }
    }

#if REJECT
    static Exception? BadAction(int n)
    {
        using var scope = Temporary.Open();
        return Catch.Run(() => Negative(n));
    }

    static Exception? BadCached()
    {
        using var scope = Temporary.Open();
        return Catch.Run(() => throw new InvalidOperationException());
    }

    static void BadBeforeClear(string text, int[] values)
    {
        string? x = null;
        try
        {
            using var scope = Temporary.Open();
            try { x = text.Trim(); Console.WriteLine(x.Length); }
            finally { Console.WriteLine(values[0]); x = null; }
        }
        catch { Console.WriteLine(x); }
    }

    struct Custom { public override string ToString() => "custom"; }
    static void BadAddress(Custom value)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(value.ToString());
    }
#endif

    static int Main()
    {
        Show(42);
        if (!Actions(-1) || !Actions(-2)) return 90;
        ClearBeforeCatch(" tea ", 0);
        int[] numbers = { 10, 20 };
        long before = 0;
        var kept = new Box();
        File.WriteAllText("byte.txt", "A");
        for (int i = 0; i <= 100; i++)
        {
            if (Work(" tea ", numbers, 0) != 10 || Work(" tea ", numbers, 1) != 6) return 1;
            if (Rounds(" tea ", numbers) != 21) return 2;
            if (FirstByte("byte.txt") != 65 || LastByte("byte.txt", 2) != 65 ||
                TryFirst("byte.txt") != 65 || TryFirst("missing.txt") != 0 || Twice("byte.txt") != 130 ||
                Cleared("byte.txt", " tea ", numbers) != 15 || Nulls(" tea ", numbers, 0) != 10) return 8;
            if (CaughtByte("byte.txt") != 65 || CaughtLine(" tea ", numbers, 0) != 5) return 20;
            if (Ready(numbers, 0, kept) != 112) return 22;
            if (Opened("byte.txt") != 65 || StaysNull(5) != 5) return 14;
            Inner(" tea ", numbers, 0, kept);
            Choice(" tea ", 1, kept);
            Skips(" tea ", 1, kept);
            if (kept.Text != "" || Reset(" tea ", numbers) != 21) return 9;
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
            try { Nulls(" tea ", numbers, 2); return 10; } catch (IndexOutOfRangeException) { }
            try { Inner(" tea ", numbers, 2, kept); return 11; } catch (IndexOutOfRangeException) { }
            try { FirstByte("missing.txt"); return 12; } catch (FileNotFoundException) { }
            if (kept.Text != "") return 13;
            try { Twice("missing.txt"); return 17; } catch (FileNotFoundException) { }
            try { Cleared("missing.txt", " tea ", numbers); return 19; } catch (FileNotFoundException) { }
            if (UsesNull(i) != "an error") return 18;
            if (CaughtByte("missing.txt") != -2 || CaughtLine(" tea ", numbers, 2) != 3) return 21;
            try { Opened("missing.txt"); return 15; } catch (FileNotFoundException) { }
            if (Caught(" tea ", numbers, 2) != "an error") return 7;
        }
        Console.WriteLine("finally passed");
        return 0;
    }
}
