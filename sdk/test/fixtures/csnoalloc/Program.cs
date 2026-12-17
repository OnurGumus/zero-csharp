// The examples of the docs page "Check that a method never allocates or
// waits" (docs/how-to/memory/check-a-method-never-allocates.md): methods
// marked [NoAlloc] or [NoLock] in a program for the host. Each line with
// the warns comment gets warning ZERO027, and no other line does.
using System;
using System.Collections.Generic;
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
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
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

    [NoAlloc]
    static void AddHistory()
    {
        foreach (int x in s_history) s_total += x; // warns
    }
    // docs:end

    // docs:seen
    [NoAlloc]
    static int Doubled(int x) => Twice(x);

    static int Twice(int x) => x * 2;

    [NoAlloc]
    static void AddHistoryByIndex()
    {
        for (int i = 0; i < s_history.Count; i++) s_total += s_history[i];
    }
    // docs:end

    sealed class Seven : ISensor { public int Read() => 7; }

    static int Main()
    {
        s_samples[s_count++] = 3;
        Arena arena = Arena.Create();
        ArenaList<int> list = ArenaList<int>.Create(arena);
        KeepInArena(ref list, 1);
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
