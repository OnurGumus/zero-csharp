#nullable enable
using System.Collections.Generic;
using System;
using System.Text;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

static class Program
{
#if LEAK || (NATIVE_LEAK && BFLAT) || BRANCH_LEAK || LOOP_LEAK || CALLBACK_STORE || CALLBACK_RESULT
    static int[]? s_cache;
#endif
    sealed class Config
    {
#if OUTER
        public int[]? Saved;
#endif
#if CTOR_ARGUMENT || CTOR_ALIAS
        public Uri? Address;
#endif
#if CTOR_LIST
        public readonly List<int> Numbers = new List<int>();
#endif
        public int Count = 16;
    }

    sealed class Endpoint
    {
        public readonly Uri Address;
        public readonly int Port;
#if CTOR_THIS
        static Endpoint? s_endpoint;
#elif CTOR_ALIAS || CTOR_LIST
        readonly Config _owner;
#endif

        public Endpoint(Config owner, Uri address)
        {
            Address = address;
            Port = address.Port;
#if CTOR_THIS
            s_endpoint = this;
#elif CTOR_ARGUMENT
            owner.Address = address;
#elif CTOR_ALIAS
            _owner = owner;
            _owner.Address = address;
#elif CTOR_LIST
            _owner = owner;
            _owner.Numbers.Add(1);
#elif CTOR_CALL
            Console.WriteLine((object)this);
#endif
        }
    }

#if URI_STRING
    static string? s_host;
#endif
    static int ReadEndpoint(Config owner)
    {
        Endpoint endpoint;
        using (Temporary.Open())
        {
            var root = new Uri("https://example.org/", UriKind.Absolute);
            endpoint = new Endpoint(owner, new Uri(root, "path"));
#if URI_STRING
            s_host = endpoint.Address.Host;
#endif
#if !URI_LATE
            return endpoint.Port + endpoint.Address.Host.Length +
                endpoint.Address.GetComponents(UriComponents.Path, UriFormat.UriEscaped).Length;
#endif
        }
#if URI_LATE
        return endpoint.Port;
#endif
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int[] Receive(int count) => new int[count];

#if LEAK || (NATIVE_LEAK && BFLAT)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Remember(int[] value) => s_cache = value;

#endif
    [NoEscape]
    // docs:temporary-loop
    static int CountDigits(int[] digits)
    {
        using var scope = Temporary.Open();
        var seen = new bool[10];
        int count = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int digit = digits[i];
            if (digit < 0 || digit > 9) return -1;
            if (seen[digit]) continue;
            seen[digit] = true;
            count++;
        }
        return count;
    }
    // docs:end

    // docs:temporary-callback
    static int SumPair(Func<int, int> read) => read(0) + read(1);

    static int ReadPair()
    {
        using (Temporary.Open())
        {
            var cells = new int[2];
            cells[0] = 7;
            cells[1] = 9;
            return SumPair(i => cells[i]);
        }
    }
    // docs:end

    static int FillPair()
    {
        using (Temporary.Open())
        {
            var cells = new int[2];
            Action<int> fill = n => cells[1] = n;
            fill(42);
            return cells[1];
        }
    }

#if CALLBACK_STORE
    static void Publish()
    {
        using (Temporary.Open())
        {
            var cells = new int[2];
            Action save = () => s_cache = cells;
            save();
        }
    }
#elif CALLBACK_ARRAY
    static void StoreInOlderArray(int[][] older)
    {
        using (Temporary.Open())
        {
            var cells = new int[2];
            Action<int[][]> store = rows => rows[0] = cells;
            store(older);
        }
    }
#elif CALLBACK_RESULT
    static void SaveResult()
    {
        using (Temporary.Open())
        {
            var cells = new int[2];
            Func<int[]> read = () => cells;
            s_cache = read();
        }
    }
#elif CALLBACK_TARGET
    sealed class Receiver
    {
        public int[]? Saved;
        public void Set(int[] cells) => Saved = cells;
    }
    static void Send(Receiver older, bool choose)
    {
        using var scope = Temporary.Open();
        var local = new Receiver();
        var set = choose ? new Action<int[]>(local.Set) : new Action<int[]>(older.Set);
        set(new int[2]);
    }
#elif CALLBACK_UNKNOWN
    static void Unknown(Action<int[]> save)
    {
        using var scope = Temporary.Open();
        save(new int[1]);
    }
#elif CALLBACK_MIX
    static int Pick(bool choose)
    {
        using (Temporary.Open())
        {
            var cells = new int[2];
            Func<int> read = choose ? () => cells[0] : () => cells[1];
            return read();
        }
    }
#elif CALLBACK_LATE
    static int Late()
    {
        Func<int> read;
        using (Temporary.Open())
        {
            var cells = new int[2];
            read = () => cells.Length;
        }
        return read();
    }
#endif

    // docs:temporary-builders
    static int RequestLength()
    {
        using var scope = Temporary.Open();
        var counts = new Dictionary<string, int>();
        counts.Add("n", 1);
        counts["n"]++;
        if (!counts.TryGetValue("n", out int n)) return -1;
        var text = new StringBuilder().Append("n=").Append(n);
        var url = new UriBuilder("https", "example.org");
        url.Path = "/a";
        url.Query = text.ToString();
        return url.Uri.PathAndQuery.Length;
    }
    // docs:end

    static int CountWords(string line)
    {
        using var scope = Temporary.Open();
        var counts = new Dictionary<string, int>();
        var keys = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        CollectionsMarshal.GetValueRefOrAddDefault(keys, line.AsSpan(0, 3), out bool found)++;
        if (found) return -1;
        ref int count = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, line.AsSpan(4), out found);
        count++;
        if (!found) return -1;
        ref int result = ref CollectionsMarshal.GetValueRefOrNullRef(keys, line.AsSpan(0, 3));
        return Unsafe.IsNullRef(ref result) ? -1 : result;
    }

#if SLOT_LATE
    static int LateSlot()
    {
        ref int saved = ref Unsafe.NullRef<int>();
        using (Temporary.Open())
        {
            var counts = new Dictionary<string, int>();
            var keys = counts.GetAlternateLookup<ReadOnlySpan<char>>();
            saved = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, "a".AsSpan(), out _);
        }
        return saved;
    }
#elif SLOT_EDIT || SLOT_STACK || SLOT_OUTER
    static int StaleSlot(Dictionary<string, int> outer, bool edit)
    {
#if SLOT_OUTER
        var keys = outer.GetAlternateLookup<ReadOnlySpan<char>>();
        using var scope = Temporary.Open();
        return CollectionsMarshal.GetValueRefOrAddDefault(keys, "a".AsSpan(), out _);
#else
        using var scope = Temporary.Open();
        var counts = new Dictionary<string, int>();
        var keys = counts.GetAlternateLookup<ReadOnlySpan<char>>();
#if SLOT_STACK
        CollectionsMarshal.GetValueRefOrAddDefault(keys, "a".AsSpan(), out _) = counts.EnsureCapacity(100);
        return 0;
#else
        ref int saved = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, "a".AsSpan(), out _);
        var alias = counts;
        if (edit) alias.EnsureCapacity(100);
        return saved;
#endif
#endif
    }
#endif

    static int Labels()
    {
        using var scope = Temporary.Open();
        var text = new StringBuilder(8);
        text.Append('a', 2).AppendLine("bc").Replace('a', 'x');
        var labels = new Dictionary<int, string>(1);
        if (!labels.TryAdd(1, text.ToString())) return -1;
        if (!labels.TryGetValue(1, out var label)) return -1;
        var url = new UriBuilder(new Uri("https://example.org"));
        url.Port = 8080;
        url.Fragment = text.Clear().Append("id").ToString();
        if (!labels.ContainsKey(1) || url.Uri.Port != 8080) return -1;
        return labels[1].Length + label.Length + url.Fragment.Length;
    }

#if DICT_LEAK || LOOKUP_LEAK || TEXT_LEAK || URI_LEAK
    static string? s_text;
#endif
#if LOOKUP_LATE
    static string? LateLookup()
    {
        string? value;
        using (Temporary.Open())
        {
            var d = new Dictionary<int, string>();
            d.Add(1, new StringBuilder("a").ToString());
            d.TryGetValue(1, out value);
        }
        return value;
    }
#endif
#if DICT_LEAK || LOOKUP_LEAK || TEXT_LEAK || URI_LEAK || DICT_ALIAS || TEXT_OUTER || URI_OUTER || DICT_OUTER || CUSTOM_KEY || OBJECT_APPEND || CUSTOM_COMPARER || URI_CACHE
    static void Reject(StringBuilder oldText, UriBuilder oldUri,
        Dictionary<string, int> oldCounts, object item, IEqualityComparer<int> comparer)
    {
        using var scope = Temporary.Open();
#if DICT_LEAK
        var d = new Dictionary<int, string>();
        d.Add(1, new StringBuilder("a").ToString());
        s_text = d[1];
#elif LOOKUP_LEAK
        var d = new Dictionary<int, string>();
        d.Add(1, new StringBuilder("a").ToString());
        if (d.TryGetValue(1, out var value)) s_text = value;
#elif TEXT_LEAK
        s_text = new StringBuilder().Append("hello").ToString();
#elif URI_LEAK
        s_text = new UriBuilder("https://example.org").Uri.Host;
#elif DICT_ALIAS
        var d = new Dictionary<int, StringBuilder>();
        d.Add(1, oldText);
        d[1].Append("!");
#elif TEXT_OUTER
        oldText.Append("!");
#elif URI_OUTER
        oldUri.Query = new StringBuilder("n=1").ToString();
#elif DICT_OUTER
        oldCounts.Add("n", 1);
#elif CUSTOM_COMPARER
        _ = new Dictionary<int, int>(comparer);
#elif URI_CACHE
        _ = oldUri.Uri;
#elif CUSTOM_KEY
        _ = new Dictionary<object, int>();
#elif OBJECT_APPEND
        new StringBuilder().Append(item);
#endif
    }
#endif

    // The starting array belongs to the caller's allocator. Its replacements
    // stay alive until the entire loop has finished.
    [NoEscape, CheckOwnership]
    static int SumLengths(int size)
    {
        var data = new int[1];
        int sum = 0;
        using (Temporary.Open())
        {
            for (int i = 0; i < size; i++)
            {
                sum += data.Length;
                data = new int[2];
            }
        }
        return sum;
    }

#if CARRY_DIRECT
    static void Reopen(int n)
    {
        var data = new int[1];
        while (true)
        {
            using var scope = Temporary.Open();
            if (data.Length >= n) return;
            data = new int[n];
        }
    }
#endif

    static int SizeFor(int n)
    {
        using var scope = Temporary.Open();
        int[] cells;
        switch (n % 10)
        {
            case 0: cells = Receive(8); break;
            case 1: cells = Receive(4); break;
            case 2: cells = Receive(2); break;
            case 3: cells = Receive(1); break;
            case 4: cells = Receive(0); break;
            default: return -1;
        }
        return cells.Length;
    }

#if BRANCH_LEAK || LOOP_LEAK || EARLY_LEAK
    static int[] Choose(int[] outside, int n)
    {
        using var scope = Temporary.Open();
#if BRANCH_LEAK
        s_cache = n > 0 ? outside : Receive(2);
#elif LOOP_LEAK
        var current = outside;
        for (int i = 0; i < n; i++)
        {
            // Only the second iteration can publish a temporary.
            s_cache = current;
            current = Receive(2);
        }
#elif EARLY_LEAK
        if (n < 0) return Receive(1);
#endif
        return outside;
    }
#elif MIXED_OWNER
    static List<int> Select(List<int> outside, int n)
    {
        if (n > 0) return new List<int>();
        return outside;
    }

    static void Append(List<int> outside, int n)
    {
        using var scope = Temporary.Open();
        Select(outside, n).Add(1);
    }
#endif

    // docs:temporary
    static int CountDishes()
    {
        using var scope = Temporary.Open();
        var order = new List<string> { "Soup", "Bread" };
        return order.Count;
    }
    // docs:end

    static int CountItems([Borrowed] List<string> order) => order.Count;

    // An if, an early return and a value that only one branch makes.
    static int Width(string row, bool trim)
    {
        using var scope = Temporary.Open();
        string text = trim ? row.Trim() : row;
        if (text == "") return 0;
        if (text.Length > 100) text = text.Substring(0, 100);
        return text.Length;
    }

    // The end of each round runs after a continue and a return, too.
    static int s_rounds;

    static void PrintTrimmed(string row)
    {
        using var scope = Temporary.Open();
        try { Console.Write(row.Trim()); }
        finally { s_rounds++; }
    }

    static int WidthUntilStop(string[] rows)
    {
        using var scope = Temporary.Open();
        int total = 0;
        string text = "none";
        foreach (string row in rows)
        {
            try
            {
                if (row.Length == 0) continue;
                text = row.Trim();
                if (text == "stop") return total;
                total += text.Length;
            }
            finally { s_rounds++; }
        }
        return total + text.Length;
    }

#if BRANCH_LATE
    static string LateOnOnePath(string row, bool trim)
    {
        using var scope = Temporary.Open();
        string text = row;
        if (trim) text = row.Trim();
        return text;
    }
#elif BRANCH_CARRY
    static void CarryOnOnePath(string[] rows)
    {
        string last = "none";
        foreach (string row in rows)
        {
            using var scope = Temporary.Open();
            if (row.Length > 3) last = row.Trim();
            Console.WriteLine(last);
        }
    }
#elif FINALLY_FIELD
    static string? s_text;
    static void SaveInFinally(string row)
    {
        using var scope = Temporary.Open();
        string text = "none";
        try { text = row.Trim(); }
        finally { s_text = text; }
    }
#elif FINALLY_LOOP
    static string? s_text;
    static void SaveNextTime(string[] rows)
    {
        using var scope = Temporary.Open();
        string text = "none";
        foreach (string row in rows)
        {
            // Only the second iteration can publish a temporary.
            try { Console.WriteLine(row); }
            finally { s_text = text; }
            text = row.Trim();
        }
    }
#endif

#if SAVE_FIELD
    static string? s_item;
#elif SAVE_ARRAY
    static string[]? s_parts;
#elif SAVE_HELPER
    static string? s_saved;
    static string First(string row) => row.Split(',')[0].Trim();
    static void SaveFirst(string row)
    {
        using var scope = Temporary.Open();
        string first = First(row);
        Console.WriteLine($"First: {first}");
        s_saved = first;
    }
#elif COMPOSITE
    static void Format(string row, object[] values)
    {
        using var scope = Temporary.Open();
        Console.Write(row.Trim(), values);
    }
#elif CUSTOM_FORMAT
    static void PrintCustom(ISpanFormattable value)
    {
        using var scope = Temporary.Open();
        Console.WriteLine($"Item: {value}");
    }
#elif LATE_VIEW
    static ReadOnlySpan<char> LateView(string row)
    {
        using var scope = Temporary.Open();
        return row.Trim().AsSpan();
    }
#elif LATE_TEXT
    static string LateText(string source)
    {
        using var scope = Temporary.Open();
        return source.Trim().ToUpper();
    }
#endif

    static int ItemLength(string row)
    {
        using var scope = Temporary.Open();
        var fields = row.Trim().Replace(';', ',').Split(',');
#if SAVE_FIELD
        s_item = fields[0];
#elif SAVE_ARRAY
        s_parts = fields;
#endif
        string item = fields[0].Substring(1).Replace("_", " ").ToUpper();
        return item.Length;
    }

    static void PrintSummary(string row)
    {
        using var scope = Temporary.Open();
        string[] parts = row.TrimStart(' ', '\t').TrimEnd(' ', '\t').Split(":", 2);
        Console.Write(parts[0].Substring(0, 5).ToLowerInvariant());
        Console.Write(':');
        Console.WriteLine(parts[1].Split(',').Length);
        Console.WriteLine(1.5m);
        Console.WriteLine($"Price: {1.5m:F2}");
    }

    [NoEscape, CheckOwnership]
    static int CountLunch()
    {
#if LATE
        List<string> order;
        {
            using var scope = Temporary.Open();
            order = new List<string> { "Soup", "Bread" };
        }
#else
        using var scope = Temporary.Open();
        var order = new List<string> { "Soup", "Bread" };
#endif
        return CountItems(order);
    }

#if CAPTURE
    static Func<int>? s_read;
#endif

#if START_TASK
    static void StartTask(Action work)
    {
        using var scope = Temporary.Open();
        System.Threading.Tasks.Task.Run(work);
    }
#elif START_FIBER
    static void StartFiber(Action<int> work)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(42, work);
    }
#endif

    static int Main()
    {
        var config = new Config();
        if (ReadPair() != 16 || FillPair() != 42) return 1;
        if (RequestLength() != 6 || Labels() != 13) return 1;
        if (CountWords("red red") != 2) return 1;
        if (SumLengths(0) != 0 || SumLengths(3) != 5) return 1;
        if (SizeFor(1) != 4 || SizeFor(9) != -1) return 1;
        if (CountDigits([]) != 0 || CountDigits([1, 2, 1, 0]) != 3 ||
            CountDigits([9, 10]) != -1 || CountDigits([-1]) != -1) return 1;
        if (ReadEndpoint(config) != 443 + 11 + 4) return 1;
        const string row = " #green_tea; 2 ";
        PrintSummary("\t FRUIT:apple,pear,plum \t");
        if (ItemLength(row) != 9) return 1;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++)
            if (ItemLength(row) != 9) return 1;
        if (GC.GetTotalAllocatedBytes() != before) return 1;
        if (Width("  ab ", true) != 2 || Width("  ab ", false) != 5 || Width(" ", true) != 0) return 1;
        if (WidthUntilStop([" ab", "", "c "]) != 4 || WidthUntilStop([" ab", "", "stop ", "c"]) != 2 || s_rounds != 6) return 1;
        PrintTrimmed("  ");
        if (s_rounds != 7) return 1;
        if (CountDishes() != 2 || CountLunch() != 2) return 1;
        if (Temporary.Run(static () => Receive(8).Length) != 8) return 1;
        if (Temporary.Run(static () => Receive(4)).Length != 4) return 1;
#if UNPAIRED
        var unpaired = Temporary.Open();
        unpaired.Dispose();
#endif
        int total = 0;
#if CARRY
        var previous = new int[1];
#endif
        for (int i = 0; i < 1000; ++i)
        {
            using var round = Temporary.Open();
            var cells = Receive(config.Count);
#if LEAK || (NATIVE_LEAK && BFLAT)
            Remember(cells);
#elif CARRY
            total += previous.Length;
            previous = cells;
#elif OUTER
            config.Saved = cells;
#elif OPAQUE
            Console.WriteLine((object)cells);
#elif CAPTURE
            s_read = () => cells.Length;
#endif
            total += cells.Length;
        }
        return total == 1000 * config.Count ? 0 : 1;
    }
}
