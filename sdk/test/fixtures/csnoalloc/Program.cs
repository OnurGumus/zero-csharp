// The examples of the docs page "Check that a method never allocates or
// waits" (docs/how-to/memory/check-a-method-never-allocates.md).
// Only lines with a warns comment get ZERO027 in a host build.
using System;
using System.Collections.Generic;
using System.Numerics.Tensors;
using System.Threading;

interface ISensor { int Read(); }

static class Program
{
    static readonly int[] s_samples = new int[64];
    static readonly List<int> s_history = new();
    static readonly object s_gate = new();
    static readonly Func<int, int> s_scale = x => x * 2;
    static int s_count, s_total;

    // docs:first
    [NoAlloc]
    static string Label(int frame) => "frame " + frame; // warns
    // docs:end

    // docs:clean
    [NoAlloc]
    static int Average()
    {
        int sum = 0;
        for (int i = 0; i < s_count; i++) sum += s_samples[i];
        return s_count == 0 ? 0 : sum / s_count;
    }
    // docs:end

    // docs:through-a-helper
    static int[] Snapshot() => s_samples.AsSpan().ToArray();

    [NoAlloc]
    static int Largest()
    {
        int[] copy = Snapshot(); // warns
        int best = 0;
        foreach (int x in copy) if (x > best) best = x;
        return best;
    }
    // docs:end

    // docs:in-place
    [NoAlloc]
    static int LargestInPlace()
    {
        int best = 0;
        foreach (int x in s_samples) if (x > best) best = x;
        return best;
    }
    // docs:end

    // #480: a reachable typeof still has a first-use cost.
    [NoAlloc]
    static Type RuntimeType<T>() => typeof(T); // warns

    // docs:allocates
    [NoAlloc]
    static void Keep(int x) => s_history.Add(x); // warns

    [NoAlloc]
    static void KeepInArena(ref ArenaList<int> list, int x)
        => list.Add(x); // warns

    [NoAlloc]
    static object Boxed(int x) => x; // warns

    [NoAlloc]
    static string Text(int x) => $"x = {x}"; // warns

    [NoAlloc]
    static int Three() => Count(1, 2, 3); // warns

    static int Count(params int[] values) => values.Length;
    // docs:end

    // docs:allowed
    [NoAlloc]
    static int Allowed(int n)
    {
        if (n < 0) return 0;
        Span<int> scratch = stackalloc int[16];
        scratch[0] = n;
        s_samples[n & 63] = scratch[0];
        Console.WriteLine($"sample {n}");
        return s_history.Count > 0 ? s_history[0] : 0;
    }
    // docs:end

    // docs:lock
    [NoLock]
    static void AddLocked(int x) { lock (s_gate) s_total += x; } // warns

    [NoAlloc, NoLock]
    static void AddAtomic(int x) => Interlocked.Add(ref s_total, x);
    // docs:end

    // docs:waits
    [NoLock]
    static void Pause() => Fiber.Sleep(1); // warns

    [NoLock]
    static void Turn() => Fiber.Yield(); // warns

    [NoLock]
    static void Take(SemaphoreSlim permits) => permits.Wait(); // warns
    // docs:end

    // docs:unseen
    [NoAlloc]
    static int Scaled(int x) => s_scale(x); // warns

    [NoAlloc]
    static int ReadFrom(ISensor sensor) => sensor.Read(); // warns
    // docs:end

    // docs:seen
    [NoAlloc]
    static void AddHistory()
    {
        foreach (int x in s_history) s_total += x; // warns
    }

    [NoAlloc]
    static int Doubled(int x) => Twice(x);

    static int Twice(int x) => x * 2;

    [NoAlloc]
    static void AddHistoryByIndex()
    {
        for (int i = 0; i < s_history.Count; i++) s_total += s_history[i];
    }
    // docs:end

    // docs:frame
    struct Particle { public int X, Dx; }

    // The SDK checks this loop at build time.
    [NoAlloc]
    static void Step(Span<Particle> particles)
    {
        foreach (ref Particle p in particles) p.X += p.Dx;
    }

    // In a test, check a frame after warming up the list.
    static void Frame(Arena arena, ref ArenaList<Particle> particles)
    {
        using var check = arena.AssertNoGrowth();
        Span<Particle> all;
        // SAFETY: the list and its arena stay intact until Step returns.
        unsafe { all = particles.AsSpan(); }
        Step(all);
    }
    // docs:end

    // docs:arena-marked
    // Reading a list that was made beforehand is reported too.
    [NoAlloc]
    static void StepInList(ref ArenaList<Particle> particles)
    {
        for (int i = 0; i < particles.Count; i++)
        {
            Particle p = particles.Get(i); // warns
            p.X += p.Dx;
            particles.Set(i, p);
        }
    }

    [NoAlloc]
    static int Temporary(Arena frame)
    {
        Span<int> work;
        // SAFETY: work isn't used after the arena is reset.
        unsafe { work = frame.AllocSpan<int>(16); } // warns
        return work.Length;
    }

    [NoAlloc]
    static int InScratch() // the lambda's delegate is made on first use
        => Arena.Scratch(static (scoped ScratchScope scratch) // warns
            => scratch.AllocSpan<int>(32).Length);
    // docs:end

    // The page's lists of calls into the library, so that a change to what
    // they do shows up here. These get no warning:
    [NoAlloc]
    static void OnSpans(ReadOnlySpan<int> from, Span<int> to)
    {
        from.CopyTo(to);
        to.Fill(1);
        to.Clear();
    }

    [NoAlloc]
    static bool OnSpanText(ReadOnlySpan<char> s)
        => s.StartsWith("ab") && s.IndexOf('x') >= 0
            && s.Trim().SequenceEqual("ab");

    [NoAlloc]
    static int OnStrings(string s)
        => (s == "one" ? 1 : 0) + s.Length + s[0] + s.IndexOf('x')
            + (s.Contains("ab") ? 1 : 0) + (s switch { "one" => 1, _ => 0 });

    [NoAlloc]
    static double OnNumbers(double x, Span<float> v)
    {
        TensorPrimitives.Multiply(v, 10, v);
        TensorPrimitives.SoftMax(v, v);
        return Math.Sqrt(x) + Math.Sin(x)
            + TensorPrimitives.Sum(v) + TensorPrimitives.Dot(v, v);
    }

    [NoAlloc]
    static void Prints(int n) => Console.WriteLine($"n = {n}");

    [NoAlloc]
    static nuint UsedOf(Arena arena) => arena.Used;

    // Calls with a first-use cost, indirect dispatch or a known allocation,
    // and their checked alternatives.
    [NoAlloc]
    static int Formats(int n, Span<char> to)
        => n.TryFormat(to, out int written) ? written : 0; // warns

    [NoAlloc]
    static int Parses(ReadOnlySpan<char> s)
        => int.TryParse(s, out int value) ? value : 0; // warns

    [NoAlloc]
    static bool StartsText(string s)
        => s.StartsWith("ab", StringComparison.Ordinal);

    [NoAlloc]
    static bool StartsDynamic(string s, StringComparison mode)
        => s.StartsWith("ab", mode); // warns

    [NoAlloc]
    static int FindsText(string s) => s.IndexOf("ab"); // warns

    [NoAlloc]
    static void Sorts(Span<int> values) => values.Sort(); // warns

    [NoAlloc]
    static int Searches(ReadOnlySpan<int> v) => v.BinarySearch(3);

    [NoAlloc]
    static int LooksUp(Dictionary<int, int> map)
        => map.TryGetValue(1, out int value) ? value : 0; // warns

    [NoAlloc]
    static int LooksUpDict(ref Dict<int, int> map)
        => map.TryGet(1, out int value) ? value : 0; // warns

    [NoAlloc]
    static void Resets(Arena arena)
    {
        unsafe { arena.Reset(); } // warns; SAFETY: nothing in it is in use.
    }

    [NoAlloc]
    static void Appends(ref StrBuilder text) => text.Append(3); // warns

    [NoAlloc]
    static int ReadsScratch(ref ScratchList<int> list)
        => list[0]; // warns

    [NoAlloc]
    static void AddsToScratch(ref ScratchList<int> list)
        => list.Add(1); // warns

    // Even with a cached delegate, the scratch arena can grow.
    static readonly ScratchFunc<int> s_inScratch =
        static (scoped ScratchScope scratch)
            => scratch.AllocSpan<int>(8).Length;

    [NoAlloc]
    static int InScratchMadeBefore() => Arena.Scratch(s_inScratch); // warns

    // The actual comparison is Int32.Equals.
    [NoAlloc]
    static int FindsInInts(ReadOnlySpan<int> a) => a.IndexOf(3);

    [NoAlloc]
    static bool SameInts(ReadOnlySpan<int> a, ReadOnlySpan<int> b)
        => a.SequenceEqual(b);

    // Printing an int passes. These overloads warn.
    [NoAlloc]
    static void PrintsFraction(double x)
        => Console.WriteLine($"x = {x}"); // warns

    [NoAlloc]
    static void PrintsDouble(double x) => Console.WriteLine(x); // warns

    [NoAlloc]
    static void PrintsUnsignedLong(ulong n) => Console.WriteLine(n); // warns

    [NoAlloc]
    static int FormatsInArena(Arena arena, int n)
        => Str.Format(arena, $"n = {n}").Length; // warns

    [NoAlloc]
    static int Queries(int[] data)
        => data.AsQuery().Where(static x => x > 3).Count(); // warns

    [NoAlloc]
    static int GetsFromList(ref ArenaList<Particle> list)
        => list.Get(0).X; // warns

    [NoAlloc]
    static void SetsInList(ref ArenaList<Particle> list)
        => list.Set(0, default); // warns

    [NoAlloc]
    static int SpanOfList(ref ArenaList<Particle> list)
    {
        // SAFETY: nothing is added to the list while the span is in use.
        unsafe { return list.AsSpan().Length; } // warns
    }

    [NoAlloc]
    static void ClearsList(ref ArenaList<Particle> list)
        => list.Clear(); // warns

    [NoAlloc]
    static bool StartsTextByCulture(string s) => s.StartsWith("ab"); // warns

    [NoAlloc]
    static string TrimsText(string s) => s.Trim(); // warns

    [NoAlloc]
    static void OpensScope(Arena arena)
    {
        Arena.Scope scope;
        // SAFETY: nothing is made in the scope.
        unsafe { scope = arena.OpenScope(); } // warns
        scope.Dispose();
    }

    [NoAlloc]
    static void OpensObjectScope(Arena arena)
    {
        Arena.ObjectScope objects;
        // SAFETY: nothing is made in the scope.
        unsafe { objects = arena.OpenObjectScope(); } // warns
        objects.Dispose();
    }

    // docs:accepted
    [NoAlloc, HandlerSafe("Only Seven is passed here", "ISensor.Read")]
    static int ReadSeven(ISensor sensor) => sensor.Read();
    // docs:end

    [NoAlloc, HandlerSafe("Only Seven is passed here", "ISensor.Read")]
    static int AlsoInvokes(ISensor sensor)
    {
        int n = sensor.Read();
        return s_scale(n); // warns
    }

    [NoAlloc, HandlerSafe(" ", "ISensor.Read")]
    static int MissingReason(ISensor sensor) => sensor.Read(); // warns

    [NoAlloc, HandlerSafe("Only Seven is passed here", "ISensor.Read")]
    static int[] AlsoAllocates(ISensor sensor)
    {
        int n = sensor.Read();
        return new int[n]; // warns
    }

    [NoAlloc]
    static int FormatsThenReads(ISensor sensor, int n)
    {
        string text = n.ToString(); // warns
        return text.Length + sensor.Read(); // warns
    }

    static int ReadHelper(ISensor sensor) => sensor.Read();

    [NoAlloc]
    static int FormatsThenCallsHelper(ISensor sensor, int n)
    {
        string text = n.ToString(); // warns
        return text.Length + ReadHelper(sensor); // warns
    }

    [NoAlloc]
    static object ReadsAndBoxes(ISensor sensor)
    {
        int n = sensor.Read(); // warns
        return n; // warns
    }

    [NoAlloc, HandlerSafe("No culture is installed", "Int32.TryParse")]
    static bool ParseInvariant(ReadOnlySpan<char> text) => int.TryParse(text, out _);

    [NoLock, HandlerSafe("Cannot accept a known wait", "Fiber.Sleep")]
    static void StillWaits() => Fiber.Sleep(1); // warns

    [NoAlloc]
    static void DisposeUnknown<T>(T item) where T : IDisposable
        => item.Dispose(); // warns

    [NoAlloc]
    static int Captures(int[] data, int limit)
        => data.AsQuery().Where(x => x > limit).Count(); // warns

    [NoAlloc, NoLock]
    static object Both()
    {
        s_count++;
        object value = s_count; // warns
        lock (s_gate) s_count++; // warns
        return value;
    }

    [NoAlloc, HandlerSafe("The thread record exists", "ArenaList.Get")]
    static int WarmList(ref ArenaList<int> list) => list.Get(0);

    [NoAlloc, HandlerSafe("The comparer is ready", "MemoryExtensions.Sort")]
    static void WarmSort(Span<int> data) => data.Sort();

    [NoAlloc, HandlerSafe("This still grows", "List.Add")]
    static void StillGrows() => s_history.Add(1); // warns

    [NoAlloc]
    static void CustomSort(Span<int> data, Comparison<int> compare)
        => data.Sort(compare); // warns

    [NoAlloc]
    static bool GenericSearch<T>(ReadOnlySpan<T> data, T item)
        where T : IEquatable<T> => data.IndexOf(item) >= 0; // warns

    sealed class Seven : ISensor { public int Read() => 7; }

    static int Main()
    {
        s_samples[s_count++] = 3;
        Arena arena = Arena.Create();
        ArenaList<int> list = ArenaList<int>.Create(arena);
        KeepInArena(ref list, 1);
        ArenaList<Particle> particles = ArenaList<Particle>.Create(arena);
        particles.Add(new Particle { X = 1, Dx = 2 });
        Frame(arena, ref particles);
        StepInList(ref particles);
        s_total += Temporary(arena) + InScratch() + particles.Get(0).X;
        Span<int> four = stackalloc int[4];
        Span<float> floats = stackalloc float[4];
        Span<char> chars = stackalloc char[12];
        OnSpans(s_samples.AsSpan(0, 4), four);
        floats.Clear();
        Prints(OnStrings("one") + (OnSpanText("abx") ? 1 : 0));
        s_total += (int)OnNumbers(2, floats) + (int)UsedOf(arena);
        s_total += Formats(3, chars) + Parses("12") + FindsText("cab");
        s_total += StartsText("ab") ? 1 : 0;
        Sorts(four);
        s_total += Searches(four);
        var map = new Dictionary<int, int> { [1] = 2 };
        Dict<int, int> dict = Dict<int, int>.Create(arena);
        dict.Set(1, 2);
        s_total += LooksUp(map) + LooksUpDict(ref dict);
        StrBuilder text = StrBuilder.Create(arena);
        Appends(ref text);
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            ScratchList<int> list = scratch.List<int>();
            AddsToScratch(ref list);
            s_total += ReadsScratch(ref list);
        });
        s_total += FormatsInArena(arena, 3) + Queries(s_samples);
        s_total += InScratchMadeBefore();
        s_total += FindsInInts(four) + (SameInts(four, four) ? 1 : 0);
        PrintsFraction(1.5);
        PrintsDouble(2.5);
        PrintsUnsignedLong(3);
        s_total += GetsFromList(ref particles) + SpanOfList(ref particles);
        SetsInList(ref particles);
        ClearsList(ref particles);
        s_total += TrimsText(" ab ").Length;
        s_total += StartsTextByCulture("ab") ? 1 : 0;
        Arena spare = Arena.Create();
        OpensScope(spare);
        OpensObjectScope(spare);
        Resets(spare);
        unsafe { spare.Destroy(); } // SAFETY: both scopes have closed.
        Keep(2);
        AddLocked(1);
        AddAtomic(2);
        Pause();
        Turn();
        var permits = new SemaphoreSlim(1);
        Take(permits);
        int sum = Label(1).Length + Average() + Largest() + LargestInPlace()
            + Text(1).Length + Three() + Allowed(1) + Scaled(1)
            + ReadFrom(new Seven()) + Doubled(1)
            + (Boxed(1) is int ? 1 : 0) + list.Count;
        AddHistory();
        AddHistoryByIndex();
        unsafe { arena.Destroy(); } // SAFETY: list isn't used after this.
        return sum > 0 ? 0 : 1;
    }
}
