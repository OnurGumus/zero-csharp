// Example: Arena.CopyOut, which copies what a value reaches out of an arena,
// so the arena can be emptied while the value lives on.
// Build: ./build.sh ArenaCopies
//
// Immutable data (an F# record, a persistent list) makes a new version on
// every change and leaves the old one behind. Without a garbage collector
// nothing frees it. Two arenas taking turns keep it bounded: changes allocate
// in the live one, and now and then the value is copied into the other and
// the live one is emptied, garbage and all.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ArenaCopiesSample;

sealed class Node
{
    public int Value;
    public string? Name;
    public Node? Next;
}

struct Entry
{
    public string Key;
    public int Count;
    public object Extra;
}

// An immutable board, as an F# record would be: every change makes a new one.
sealed class Board
{
    public readonly Node? Cards;      // a persistent list, newest first
    public readonly Board? Previous;  // undo, as long as Depth allows
    public readonly int Count;

    public Board(Node? cards, Board? previous, int count)
    {
        Cards = cards;
        Previous = previous;
        Count = count;
    }

    // At most this many boards back, and this many cards.
    public const int Depth = 10;
    public const int MaxCards = 50;

    // The new card in front of the newest others, rebuilt as F#'s
    // List.truncate would: every change leaves the old nodes behind.
    public Board Add(int value)
        => new Board(new Node { Value = value, Name = "card " + value, Next = Truncate(Cards, MaxCards - 1) },
                     Trim(this, Depth - 1), Math.Min(Count + 1, MaxCards));

    static Node? Truncate(Node? cards, int keep)
        => cards == null || keep == 0 ? null : new Node { Value = cards.Value, Name = cards.Name, Next = Truncate(cards.Next, keep - 1) };

    static Board? Trim(Board? board, int keep)
        => board == null || keep == 0 ? null : new Board(board.Cards, Trim(board.Previous, keep - 1), board.Count);

    public int Sum()
    {
        int sum = 0;
        for (Node? n = Cards; n != null; n = n.Next)
            sum += n.Value;
        return sum;
    }
}

public static class Program
{
    static Arena s_first = Arena.Create(4096, "first");
    static Arena s_second = Arena.Create(4096, "second");

    // docs:copy-out-move
    // The value copied out of `from` into `to`, then `from` emptied,
    // old versions and all.
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
    static T? Move<T>(ref Arena from, ref Arena to, T? value) where T : class
    {
        Arena.ObjectScope objects;
        // SAFETY: what is made here is the copy, which is kept; `to`
        // isn't emptied while the caller keeps it.
        unsafe { objects = to.AllocateObjectsHere(); }
        T? copy;
        using (objects)
            copy = from.CopyOut(value);
        // SAFETY: nothing from `from` is used after the copy.
        unsafe { from.Reset(); }
        return copy;
    }
    // docs:end

    // Whether value lives in arena. On .NET objects aren't in arenas (the
    // collector has them), and the copy is the value itself: true there, so
    // both print the same.
    static bool In(Arena arena, object value)
    {
#if ZERO_DOTNET
        return arena.IsCreated;
#else
        // SAFETY: only compares the address.
        unsafe { return arena.IsLive((void*)Unsafe.As<object, nint>(ref value)); }
#endif
    }

    static bool NotIn(Arena arena, object value)
    {
#if ZERO_DOTNET
        return arena.IsCreated;
#else
        return !In(arena, value);
#endif
    }

    // docs:copy-out-into
    static Arena.ObjectScope Into(Arena arena)
    {
        // SAFETY: each caller keeps only what it copies out before a Reset.
        unsafe { return arena.AllocateObjectsHere(); }
    }
    // docs:end

    public static void Main()
    {
        LongList();
        SharingAndCycles();
        OutsideIsShared();
        Arrays();
        Collections();
        IdentityKeys();
        Closure();
        Model();
        Edges();
        CopiedPool();
        TemporaryResults();
        BorrowedRounds();
        LazyFailure();
    }

    // Ten thousand nodes: deep, so a copy by recursion would need ten
    // thousand frames; CopyOut keeps a list instead.
    static void LongList()
    {
        Node? head = null;
        using (Into(s_first))
            for (int i = 1; i <= 10000; i++)
                head = new Node { Value = i, Next = head };
        head = Move(ref s_first, ref s_second, head);

        int count = 0, sum = 0;
        bool allMoved = true;
        for (Node? n = head; n != null; n = n.Next)
        {
            count++;
            sum += n.Value;
            allMoved &= In(s_second, n) && NotIn(s_first, n);
        }
        Console.WriteLine($"Long list: {count} nodes, sum {sum}, all in the new arena: {allMoved}");
    }

    static void SharingAndCycles()
    {
        Node[] holder;
        using (Into(s_second))
        {
            Node a = new Node { Value = 1 }, b = new Node { Value = 2 };
            a.Next = b;
            b.Next = a; // a cycle
            holder = new[] { a, a, b };
        }
        holder = Move(ref s_second, ref s_first, holder);
        Console.WriteLine($"Shared stays shared: {ReferenceEquals(holder[0], holder[1])}");
        Console.WriteLine($"Cycle kept: {ReferenceEquals(holder[0].Next!.Next, holder[0])}, {ReferenceEquals(holder[0].Next, holder[2])}");
    }

    // Only what lives in the arena is copied: a literal and an object from
    // the heap are the same objects afterwards.
    static void OutsideIsShared()
    {
        Node outside = new Node { Value = 7 };
        Node inside;
        string made;
        using (Into(s_first))
        {
            inside = new Node { Name = "literal", Next = new Node { Name = "made " + Echo(42), Next = outside } };
            made = inside.Next!.Name;
        }
        bool madeIn = In(s_first, made);
        inside = Move(ref s_first, ref s_second, inside);
        Console.WriteLine($"Literal shared: {ReferenceEquals(inside.Name, "literal")}, heap object shared: {ReferenceEquals(inside.Next!.Next, outside)}");
        Console.WriteLine($"String made in the arena copied: {madeIn && In(s_second, inside.Next!.Name!)}, \"{inside.Next!.Name}\"");
    }

    static void Arrays()
    {
        object[] all;
        using (Into(s_second))
        {
            int[] numbers = { 3, 1, 4, 1, 5 };
            var entries = new Entry[3];
            for (int i = 0; i < entries.Length; i++)
                entries[i] = new Entry { Key = "key " + i, Count = i * 10, Extra = new Node { Value = i } };
            all = new object[] { numbers, entries, 1234567890123L, 3.25, "text " + Echo(9), null! };
        }
        all = Move(ref s_second, ref s_first, all);

        int[] n = (int[])all[0];
        var e = (Entry[])all[1];
        bool entriesOk = e.Length == 3 && In(s_first, e);
        for (int i = 0; i < e.Length; i++)
            entriesOk &= e[i].Key == "key " + i && e[i].Count == i * 10 && ((Node)e[i].Extra).Value == i && In(s_first, e[i].Key) && In(s_first, e[i].Extra);
        Console.WriteLine($"int[]: {string.Join(",", n)}");
        Console.WriteLine($"Structs with references: {entriesOk}");
        Console.WriteLine($"Boxed long and double: {(long)all[2]}, {(double)all[3]}; string: {(string)all[4]}; null: {all[5] == null}");
    }

    // A collection's arrays come from where it was made. A copy grows where
    // the copy is, not in the emptied arena.
    static void Collections()
    {
        List<string> list;
        Dictionary<string, int> counts;
        object[] both;
        using (Into(s_first))
        {
            list = new List<string> { "a", "b" };
            counts = new Dictionary<string, int>();
            for (int i = 0; i < 20; i++)
                counts["w" + i] = i;
            both = new object[] { list, counts };
        }
        both = Move(ref s_first, ref s_second, both);
        list = (List<string>)both[0];
        counts = (Dictionary<string, int>)both[1];

        // Grow both, then empty the arena they came from once more: their
        // new arrays must not have gone there.
        nuint before = s_first.Used;
        for (int i = 0; i < 100; i++)
        {
            list.Add("x" + i);
            counts["more" + i] = i;
        }
        bool grewElsewhere = s_first.Used == before;
        // SAFETY: nothing lives in s_first now.
        unsafe { s_first.Reset(); }
        Console.WriteLine($"List: {list.Count} items, [{list[0]}, {list[1]}, {list[101]}]; dictionary: {counts.Count} keys, w7 = {counts["w7"]}, more99 = {counts["more99"]}");
        Console.WriteLine($"Copies grow where they are: {grewElsewhere}");
    }

    // Keys hashed by identity: an object's default hash is its address, so
    // a copied Dictionary or HashSet must hash its copied keys again.
    static void IdentityKeys()
    {
        Dictionary<Node, int> byNode;
        HashSet<Node?> nodes;
        object[] both;
        using (Into(s_first))
        {
            byNode = new Dictionary<Node, int>();
            nodes = new HashSet<Node?> { null };
            for (int i = 0; i < 50; i++)
            {
                Node node = new Node { Value = i };
                byNode[node] = i;
                nodes.Add(node);
            }
            both = new object[] { byNode, nodes };
        }
        both = Move(ref s_first, ref s_second, both);
        byNode = (Dictionary<Node, int>)both[0];
        nodes = (HashSet<Node?>)both[1];
        int found = 0;
        Node? any = null;
        foreach (KeyValuePair<Node, int> pair in byNode)
        {
            if (byNode.TryGetValue(pair.Key, out int value) && value == pair.Value && nodes.Contains(pair.Key))
                found++;
            any = pair.Key;
        }
        Console.WriteLine($"Identity keys: {found} of {byNode.Count} found after the copy, null kept: {nodes.Contains(null)}, no duplicate: {!nodes.Add(any)}");
    }

    static void Closure()
    {
        Func<int, int> add;
        using (Into(s_second))
        {
            Node captured = new Node { Value = 100 };
            add = x => x + captured.Value;
        }
        add = Move(ref s_second, ref s_first, add);
        Console.WriteLine($"Closure: {add(5)}");
    }

    // The pattern: 20000 changes to an immutable board, which keeps ten
    // boards of undo. Every change leaves garbage; the arenas take turns.
    static void Model()
    {
        const nuint Limit = 64 * 1024;
        Board board = new Board(null, null, 0);
        nuint peak = 0;
        int moves = 0;
        for (int i = 1; i <= 20000; i++)
        {
            // docs:copy-out-loop
            // Every change makes a new board in the live arena, s_first.
            // Past the limit, the board moves to s_second, and the two
            // swap: the copy's arena is the live one now.
            using (Into(s_first))
                board = board.Add(i % 7);
            if (s_first.Used > Limit)
            {
                board = Move(ref s_first, ref s_second, board);
                (s_first, s_second) = (s_second, s_first);
                moves++;
            }
            // docs:end
            nuint used = s_first.Used + s_second.Used;
            if (used > peak)
                peak = used;
        }
        int depth = 0;
        for (Board? b = board; b != null; b = b.Previous)
            depth++;
        Console.WriteLine($"Model: {board.Count} cards, sum {board.Sum()}, {depth} boards of undo, undo sum {board.Previous!.Sum()}");
#if ZERO_DOTNET
        moves = int.MaxValue; // .NET's collector frees the old boards; the arenas stay empty
#endif
        Console.WriteLine($"Memory stayed bounded: {moves > 10 && peak < 2 * Limit}");
    }

    // These delegates must exist before any temporary scope opens.
    static readonly int[] s_input = { 7, 8 };
    static readonly Func<int[]> s_row = static () => new[] { Echo(10), 12, 20 };
    static readonly Func<string> s_name = static () => "Ada " + Echo(42);
    static readonly Func<int> s_failure = static () =>
        throw new InvalidOperationException("bad row " + Echo(42));

    static int Nested()
    {
        // SAFETY: the inner results are read only inside the outer call.
        unsafe
        {
            int[] row = Temporary.Run(s_row);
            string name = Temporary.Run(s_name);
            return name == "Ada 42" ? row[0] + row[1] + row[2] : -1;
        }
    }

    static void FailingRound()
    {
        // SAFETY: only the exception crosses the two scope boundaries.
        unsafe
        {
            using var outer = Temporary.Open();
            string message = "outer " + Echo(42);
            using var inner = Temporary.Open();
            throw new InvalidOperationException(message);
        }
    }

    static void ReadClosedArena()
    {
        // SAFETY: the stale scope must refuse access before returning a handle.
        unsafe
        {
            var round = Temporary.Open();
            var copy = round;
            round.Dispose();
            using var next = Temporary.Open();
            _ = copy.Arena;
        }
    }

#if ZERO_DOTNET
    static void CheckArenaStrings(Arena arena)
    {
        // Explicit strings can live outside the GC heap, even on .NET.
        string input = Str.ToArenaString(arena, "old".AsSpan())!;
        nuint before = arena.Used;
        string saved = Temporary.Run(arena, () => Str.ToArenaString(arena, "Ada".AsSpan())!);
        if (arena.Used != before || !ReferenceEquals(input, Temporary.Run(arena, () => input)))
            Environment.FailFast("arena string input changed");
        string replacement = Str.ToArenaString(arena, "Eve".AsSpan())!;
        if (ReferenceEquals(saved, replacement) || saved != "Ada" || replacement != "Eve")
            Environment.FailFast("temporary arena string overwritten");
        var pattern = Regex.Create(arena, "x");
        string result = Temporary.Run(arena, () => pattern.Replace(arena, "x", "Ada")!);
        _ = pattern.Replace(arena, "x", "Eve");
        if (result != "Ada") Environment.FailFast("temporary regex result overwritten");

        // Everything an exception carries leaves the round with it, from
        // Run and from a scope that using closes on the way out.
        CheckThrownStrings(arena, static work => Temporary.Run(work, () => Fail(work)));
        CheckThrownStrings(arena, static work =>
        {
            using var round = Temporary.Open(work);
            Fail(round.Arena);
        });
        CheckThrownStrings(arena, static work =>
        {
            using var round = Temporary.Open();
            Fail(round.Arena);
        });

        // A map's keys and a pattern's group names are in the arena too.
        string key = Temporary.Run(arena, () =>
        {
            var map = StrDict<int>.Create(arena);
            map.Set("Ada", 1);
            foreach (var pair in map) return pair.Key;
            return "";
        });
        string group = Temporary.Run(arena, () => Regex.Create(arena, "(?<Ada>x)").GroupNameFromNumber(1)!);
        // Workers read the keys on threads where no round is open.
        Temporary.Run(arena, () => CheckWorkerKeys(arena));
        using (var round = Temporary.Open()) CheckWorkerKeys(round.Arena);
        Overwrite(arena);
        if (key != "Ada" || group != "Ada") Environment.FailFast("temporary key overwritten");
    }

    // A throw can leave a scope open that no using closes. Catch.Run ends
    // the round then, as natively, and the scopes around it still close.
    static void CheckAbandoned(Arena owner)
    {
        nuint before = owner.Used;
        Arena saved = default;
        for (int i = 0; i < 2; i++)
        {
            using var outer = Temporary.Open();
            var error = Catch.Run(() =>
            {
                // SAFETY: Catch.Run closes both rounds.
                unsafe
                {
                    var first = Temporary.Open(owner);
                    saved = first.Arena;
                    _ = StrBuilder.Create(saved).Append(42);
                    var second = Temporary.Open();
                    throw new InvalidOperationException(Str.Format(second.Arena, $"left {42}"));
                }
            });
            if (error?.Message != "left 42" || owner.Used != before || !StrBuilder.Create(outer.Arena).Append(42))
                Environment.FailFast("a scope left open by a throw");
            if (Catch.Run(() => { _ = saved.Used; }) is not ObjectDisposedException)
                Environment.FailFast("a handle outlived the scope a throw left open");
        }
    }

    // Debug builds check that a collection's memory is live on every read,
    // also on threads other than the one that opened the round.
    static void CheckWorkerReads()
    {
        bool checks = Arena.DebugChecks;
        Arena.DebugChecks = true;
        try
        {
            using var round = Temporary.Open();
            var map = Dict<int, int>.Create(round.Arena);
            var names = StrDict<int>.Create(round.Arena);
            map.Set(1, 2);
            names.Set("Ada", 3);
            int wrong = 0;
            var worker = new System.Threading.Thread(() =>
            {
                if (!map.TryGet(1, out int two) || two != 2 || !names.TryGet("Ada", out int three) || three != 3)
                    wrong++;
                // Its arena is the opening thread's, and still open.
                if (Catch.Run(() => { names.Set("Eve", 4); }) is not InvalidOperationException error ||
                    error is ObjectDisposedException)
                    wrong++;
            });
            worker.Start();
            worker.Join();
            if (wrong != 0) Environment.FailFast("a worker read the wrong value");
        }
        finally { Arena.DebugChecks = checks; }
    }

    static int CheckWorkerKeys(Arena arena)
    {
        var map = StrDict<int>.Create(arena);
        for (int i = 0; i < 5000; i++) map.Set($"key {i}", i);
        var keys = new string[5000];
        map.AsParallel().Where(pair => { keys[pair.Value] = pair.Key; return true; }).Count();
        for (int i = 0; i < keys.Length; i++)
        {
            // SAFETY: only compares the address, of a string held in place.
            unsafe
            {
                fixed (char* chars = keys[i])
                    if (arena.IsLive(chars)) Environment.FailFast("a worker's key is in the round's arena");
            }
            if (keys[i] != $"key {i}") Environment.FailFast("a worker's key is wrong");
        }
        return keys.Length;
    }

    static int Fail(Arena arena)
    {
        var map = StrDict<int>.Create(arena);
        map.Set("key", 1);
        string key = "";
        foreach (var pair in map) key = pair.Key;
        var text = StrBuilder.Create(arena);
        text.Append("inner");
        var inner = new FormatException(text.ToArenaString());
        var error = new ArgumentException(Str.Format(arena, $"outer {42}"), Str.ToArenaString(arena, "name".AsSpan()), inner);
        error.Data["key"] = key;
        throw error;
    }

    static void CheckThrownStrings(Arena arena, Action<Arena> round)
    {
        nuint before = arena.Used;
        try
        {
            round(arena);
            Environment.FailFast("nothing thrown");
        }
        catch (ArgumentException error)
        {
            if (arena.Used != before) Environment.FailFast("owner not restored after a throw");
            Overwrite(arena);
            if (!error.Message.StartsWith("outer 42") || error.ParamName != "name" ||
                error.InnerException!.Message != "inner" || (string?)error.Data["key"] != "key")
                Environment.FailFast("thrown arena string overwritten");
        }
    }

    // Fills what the closed rounds used, the caller's arena and the pool's.
    static void Overwrite(Arena arena)
    {
        for (int i = 0; i < 2; i++)
        {
            using var round = i == 0 ? Temporary.Open(arena) : Temporary.Open();
            // SAFETY: 4096 bytes just allocated, filled before the round ends.
            unsafe { new Span<byte>(round.Arena.Alloc(4096), 4096).Fill(0x5A); }
        }
    }

    // .NET doesn't run the SDK lifetime check. Even a handle obtained
    // before disposal must refuse access once its record is reused.
    static void CheckClosedHandle(Arena owner)
    {
        Arena saved;
        using (var round = owner.IsCreated ? Temporary.Open(owner) : Temporary.Open())
            saved = round.Arena;
        using var next = owner.IsCreated ? Temporary.Open(owner) : Temporary.Open();
        Arena current = next.Arena;
        nuint before = current.Used;
        try
        {
            _ = StrBuilder.Create(saved);
            Environment.FailFast("accepted a closed arena handle");
        }
        catch (ObjectDisposedException) { }
        using (var inner = Temporary.Open())
        {
            nuint innerBefore = inner.Arena.Used;
            if (current.Used != before || !StrBuilder.Create(current).Append(42) ||
                next.Arena.Used <= before || inner.Arena.Used != innerBefore)
                Environment.FailFast("wrong arena in nested round");
        }
        if (current.Used <= before) Environment.FailFast("outer handle expired");
    }
#endif

    static void TemporaryResults()
    {
        // SAFETY: all delegates already exist or are created outside Run.
        // Only flat results and the copied exception survive a call.
        unsafe
        {
            Func<int[]> input = static () => s_input;
            Func<int> nested = Nested;
            Action failNested = FailingRound;
            Action fail = static () => { Temporary.Run(s_failure); };
            if (Catch.Run(ReadClosedArena) is not ObjectDisposedException)
                Environment.FailFast("stale temporary arena");
            if (!ReferenceEquals(Temporary.Run(input), s_input))
                Environment.FailFast("input identity");
            Temporary.Run(nested);
            long before = GC.GetTotalAllocatedBytes();
            int result = Temporary.Run(nested);
#if !ZERO_DOTNET
            if (GC.GetTotalAllocatedBytes() != before)
                Environment.FailFast("inner results escaped to the heap");
#endif
            if (result != 42)
                Environment.FailFast("nested result");
            using (Into(s_first))
            {
                var first = Temporary.Open();
                var copy = first;
                first.Dispose();
                using (Temporary.Open())
                {
                    copy.Dispose();
                    int[] scratch = new int[3];
#if !ZERO_DOTNET
                    if (In(s_first, scratch))
                        Environment.FailFast("a stale scope closed a newer round");
#endif
                }
                Exception? nestedError = Catch.Run(failNested);
                using (Temporary.Open())
                    Nested();
                if (nestedError is not InvalidOperationException
                    || !In(s_first, nestedError) || !In(s_first, nestedError.Message)
                    || nestedError.Message != "outer 42")
                    Environment.FailFast("nested exception after reuse");
                int[] row = Temporary.Run(s_row);
                string name = Temporary.Run(s_name);
                Exception? error = Catch.Run(fail);
                if (Temporary.Run(nested) != 42 || !In(s_first, row)
                    || !In(s_first, name) || row[2] != 20 || name != "Ada 42"
                    || error is not InvalidOperationException
                    || !In(s_first, error) || error.Message != "bad row 42")
                    Environment.FailFast("temporary result after reuse");
            }
        }
    }

    // A caller-owned round gives back only the suffix, including its
    // exception ticket. Earlier objects must still be usable after reuse.
    static void BorrowedRounds()
    {
        var scratch = Arena.Create(1024);
#if ZERO_DOTNET
        CheckClosedHandle(default);
        CheckClosedHandle(scratch);
        if (scratch.Used != 0) Environment.FailFast("owner not restored");
        CheckArenaStrings(scratch);
        CheckAbandoned(scratch);
        CheckWorkerReads();
#endif
        Func<int> count = () => In(scratch, new int[1]) ? 42 : -1;
        Func<int[]> input = static () => s_input;
        CatchAction<Arena> fail = static (ref Arena arena) =>
        {
            // SAFETY: only the promoted exception leaves this scope.
            unsafe
            {
                using var round = Temporary.Open(arena);
                throw new InvalidOperationException("borrowed " + Echo(42));
            }
        };
        // SAFETY: the sentinel predates every mark. Nothing in scratch is
        // read after destruction. A copied scope may be disposed only once.
        unsafe
        {
            int[] sentinel;
            using (Into(scratch))
            {
                sentinel = new int[] { Echo(42) };
                string original = s_name();
                Func<int[]> existingArray = () => sentinel;
                Func<string> existingString = () => original;
                if (!ReferenceEquals(Temporary.Run(scratch, existingArray), sentinel) ||
                    !ReferenceEquals(Temporary.Run(scratch, existingString), original))
                    Environment.FailFast("copied an input older than the mark");
            }
            nuint before = scratch.Used;
            using (Into(s_first))
            {
                var first = Temporary.Open(scratch);
                var stale = first;
                nuint used = scratch.Used;
                var text = StrBuilder.Create(first.Arena);
                if (!text.Append(42) || scratch.Used <= used)
                    Environment.FailFast("wrong borrowed arena");
                if (!In(scratch, new byte[2048])) Environment.FailFast("wrong arena");
                first.Dispose();
                using (Temporary.Open(scratch))
                {
                    stale.Dispose();
                    if (!In(scratch, new int[1])) Environment.FailFast("stale round");
                }
                if (!In(s_first, new int[1]) || scratch.Used != before)
                    Environment.FailFast("borrowed allocator restoration");

                int[] row = Temporary.Run(scratch, s_row);
                string name = Temporary.Run(scratch, s_name);
                if (Temporary.Run(scratch, count) != 42 || scratch.Used != before ||
                    !In(s_first, row) || !In(s_first, name) ||
                    !ReferenceEquals(Temporary.Run(scratch, input), s_input))
                    Environment.FailFast("borrowed result destination");

                var error = Catch.Run(ref scratch, fail);
                if (error is not InvalidOperationException || !In(s_first, error) ||
                    !In(s_first, error.Message) || scratch.Used != before)
                    Environment.FailFast("borrowed exception destination");
                using (Temporary.Open(scratch)) _ = new byte[2048];
                if (error.Message != "borrowed 42") Environment.FailFast("borrowed message");
                if (row[2] != 20 || name != "Ada 42")
                    Environment.FailFast("borrowed result after reuse");
            }
            using (Into(scratch))
            {
                string name = Temporary.Run(scratch, s_name);
                if (!NotIn(scratch, name) || name != "Ada 42" || scratch.Used != before)
                    Environment.FailFast("borrowed result with same parent");
                var error = Catch.Run(ref scratch, fail);
                if (error is not InvalidOperationException || error.Message != "borrowed 42" ||
                    !NotIn(scratch, error) || scratch.Used != before || !In(scratch, new int[1]))
                    Environment.FailFast("borrowed exception with same parent");
            }
            if (sentinel[0] != 42 || !In(scratch, sentinel))
                Environment.FailFast("previous allocation lost");
            scratch.Destroy();

            Arena missing = default;
            if (Catch.Run(ref missing, fail) is not ArgumentException)
                Environment.FailFast("accepted an uncreated arena");
#if !ZERO_DOTNET
            // Exceed the worker's budget, then reuse the same arena.
            var budget = Arena.Create(1024, maxCapacity: 4096);
            Exception? tooBig = Catch.Run(ref budget, static (ref Arena a) =>
            {
                using var round = Temporary.Open(a);
                _ = new byte[Echo(8192)];
            });
            if (tooBig is not OutOfMemoryException || budget.Used != 0)
                Environment.FailFast("failed round consumed the worker's budget");
            using (Temporary.Open(budget)) _ = new byte[32];
            if (budget.Used != 0) Environment.FailFast("budget was not reusable");
            budget.Destroy();
#endif
        }
    }

    static int ThrowInFactory()
    {
        // SAFETY: only the promoted exception leaves the temporary scope.
        unsafe
        {
            using var scope = Temporary.Open();
            return new List<int>(Echo(-1)).Count;
        }
    }

    static void LazyFailure()
    {
        // Lazy must cache the promoted exception before rethrowing it.
        var lazy = new Lazy<int>(ThrowInFactory);
        Action read = () => { _ = lazy.Value; };
        Exception? first = Catch.Run(read);
        if (first is not ArgumentOutOfRangeException)
            Environment.FailFast("temporary factory did not throw");
        // Reuse the round before the second read, even without guard pages.
        unsafe
        {
            // SAFETY: the array is discarded before disposal.
            using var scope = Temporary.Open();
            _ = new int[128];
        }
        Exception? second = Catch.Run(read);
        if (!ReferenceEquals(first, second) || second is not ArgumentOutOfRangeException)
            Environment.FailFast("Lazy cached an expired temporary exception");
    }

    // A pool notes each long loan where it was made: after a copy, in the
    // copy's memory, not in the arena's.
    static void CopiedPool()
    {
        var arena = Arena.Create(4096);
        ArrayPool<byte> pool;
        // SAFETY: only the copy is used after the arena is gone.
        unsafe
        {
            ArrayPool<byte> source;
            using (arena.AllocateObjectsHere())
                source = ArrayPool<byte>.Create(16, 1);
            pool = arena.CopyOut(source)!;
            arena.Destroy();
        }
        for (int i = 0; i < 3; i++)
        {
            byte[] first = pool.Rent(100), second = pool.Rent(200);
            if (first.Length < 100 || second.Length < 200)
                Environment.FailFast("copied pool lent a short array");
            pool.Return(first);
            pool.Return(second);
        }
    }

    static void Edges()
    {
        Node outside = new Node { Value = 1 };
        Console.WriteLine($"Not in the arena: same object {ReferenceEquals(s_first.CopyOut(outside), outside)}; null: {s_first.CopyOut<Node>(null) == null}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Echo(int value) => value;
}
