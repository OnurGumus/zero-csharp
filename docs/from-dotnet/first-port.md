---
title: Your first port
index: 1
---

# Your first port

You have a small .NET console program and want to know what zero mode asks of it. Mostly, nothing:
written the .NET way, it builds and runs. What changes is that nothing frees memory and no `catch`
block runs, and you deal with each only where it matters. This page takes one ordinary program
through three steps:

```text
  step 1   the .NET code, built as it is     runs; leaks, which is fine once
  step 2   the work in a loop                add an object scope per round
  step 3   a file that isn't there           Catch.Run where .NET has catch
```

The program counts the words in a text file and prints the most common ones.
[`samples/FirstPort.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.cs)
holds every step; it builds for zero mode and for .NET, and the tests run it on both.

## Step 1: build the .NET code

Here is how the words are counted. It is .NET code: `File.ReadAllText`, `string.Split`, a
`Dictionary`, nothing written for zero mode. It compiles here unchanged:

<!-- sample: samples/FirstPort.cs count -->
```csharp
static readonly char[] s_separators = { ' ', '\n', '\r', ',', '.' };

static Dictionary<string, int> CountWords(string path)
{
    string text = File.ReadAllText(path);
    var counts = new Dictionary<string, int>();
    foreach (string word in text.Split(s_separators,
                 StringSplitOptions.RemoveEmptyEntries))
    {
        string key = word.ToLowerInvariant();
        counts.TryGetValue(key, out int n);
        counts[key] = n + 1;
    }
    return counts;
}
```

The report is where the one change is. On .NET you'd sort with LINQ:

```csharp no-sample
var sorted = counts.OrderByDescending(p => p.Value)
                   .ThenBy(p => p.Key, StringComparer.Ordinal)
                   .Take(top);
```

Zero mode has no `System.Linq`. `lib/`'s queries have `OrderByDescending` and `Take`
([Query data](../how-to/memory/query-data.html)), but they sort only items without references in
them, and a `KeyValuePair<string, int>` holds a string. So the port copies the pairs into a `List`
and sorts that, which builds for .NET too:

<!-- sample: samples/FirstPort.cs report -->
```csharp
static string Report(string path, int top)
{
    Dictionary<string, int> counts = CountWords(path);
    // .NET: counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key)
    var sorted = new List<KeyValuePair<string, int>>(counts);
    sorted.Sort(static (x, y) => x.Value != y.Value
        ? y.Value.CompareTo(x.Value)
        : string.CompareOrdinal(x.Key, y.Key));

    string report = $"{counts.Count} different words in {path}\n";
    for (int i = 0; i < top && i < sorted.Count; i++)
        report += $"  {sorted[i].Key,-5} {sorted[i].Value,2}\n";
    return report;
}
```

The rest is as in .NET too: `$"..."` with alignments, `+=` on a string, a `static` lambda. `Main` calls
it once:

<!-- sample: samples/FirstPort.cs run-once -->
```csharp
Console.Write(Report(Notes, 3));
```

```text
8 different words in notes.tmp
  the    5
  on     2
  sat    2
```

### It leaks, and here that's fine

Every object the program made with `new` is still there when it ends: the text, the words, the
dictionary and its arrays, the list, each piece of the report. There is no garbage collector, and
nothing else frees them. One call to `Report` leaves about 3 KB on the heap.

For a program that runs once and ends, that costs nothing: the system takes all of a program's
memory back when it ends, as it would from a .NET program. Don't add arenas to it.

## Step 2: free each round

The leak matters when the work repeats: a loop, a server that answers request after request, a
program that redoes the report each time the file changes. Each round leaves its 3 KB behind, and
the program grows until it ends or runs out of memory. `GC.GetTotalAllocatedBytes` shows it:

<!-- sample: samples/FirstPort.cs loop-leaks -->
```csharp
long before = GC.GetTotalAllocatedBytes();
int length = 0;
for (int round = 0; round < 1000; round++)
    length += Report(Notes, 3).Length;
long grew = GC.GetTotalAllocatedBytes() - before;
Console.WriteLine(
    $"1000 reports: the heap grew {(grew > 0 ? "every round" : "0")}");
```

To find which lines allocate, build with the allocation report (`dotnet build
-p:ZeroAllocationReport=true`; in the repository, `ZERO_ALLOCATION_REPORT=1 ./build.sh FirstPort`).
When the program ends it lists what was never freed, biggest first, with where it was made. For this
program on arm64 Linux, shortened:

```text
never freed: 2992472 bytes in 51112 allocations
  432000 bytes in 1000 allocations
   at ...Dictionary_2<System___Canon__Int32>__Resize +0x3c
   at FirstPort_FirstPortSample_Program__CountWords +0xc0
  388000 bytes in 14000 allocations
   at String__SplitWithOptions +0xc4
   at FirstPort_FirstPortSample_Program__CountWords +0x68
  384000 bytes in 3000 allocations
   at String__Concat_10 +0x50
   at FirstPort_FirstPortSample_Program__Report +0x1c8
```

([Objects that pile up on the heap](../how-to/memory/catch-arena-mistakes.html#objects-that-pile-up-on-the-heap) explains the report.
The Debug build's leak report is a different check: it lists arenas, scopes and native blocks lost
over and over, not objects made with `new`.)

All of it comes from one round's work, and nothing of a round is needed after it except a number.
So each round gets an object scope: while it is open, `new` allocates in an arena, and closing it
frees everything the round made. `Report` and `CountWords` don't change; the scope goes around the
call:

<!-- sample: samples/FirstPort.cs loop-scope -->
```csharp
Arena work = Arena.Create(16 * 1024);
before = GC.GetTotalAllocatedBytes();
length = 0;
for (int round = 0; round < 1000; round++)
{
    Arena.ObjectScope objects;
    // SAFETY: only a number leaves the block, nothing made in it.
    unsafe { objects = work.OpenObjectScope(); }
    using (objects)
    {
        length += Report(Notes, 3).Length;
    }   // the round's strings, dictionary and list are freed here
}
grew = GC.GetTotalAllocatedBytes() - before;
Console.WriteLine($"1000 reports in a scope: the heap grew {grew}");
```

```text
1000 reports: the heap grew every round
1000 reports in a scope: the heap grew 0
```

```text
  without a scope              with a scope per round
  heap: [r1][r2][r3]...[r1000]  arena: [round] freed, [round] freed, ...
        grows every round              stays at one round's size
```

Opening the scope is `unsafe`, because freeing is what can leave a reference to freed memory: if the
round stored its report in a list that lives outside the block, the list would point at memory the
next round reuses. The `SAFETY` comment says why that can't happen here. To keep something past the
block, copy it out first ([Keep a string](../how-to/memory/keep-a-string.html)).

Built for .NET (`ZeroTarget=dotnet`), the scope does nothing and the garbage collector frees the
rounds, so the same code is right on both. [Memory without a GC](../concepts/memory.html#ordinary-objects-in-an-arena)
explains object scopes and the other ways to give memory a lifetime.

## Step 3: recover with Catch.Run

On .NET, a missing file is a `try`/`catch`:

<!-- sample: samples/FirstPort.cs try-catch -->
```csharp
try
{
    Console.Write(Report(Missing, 3));
}
catch (FileNotFoundException)
{
    Console.WriteLine($"no report: {Missing} isn't there");
}
```

That compiles in zero mode, and `File.ReadAllText` throws the same `FileNotFoundException`. But the
`catch` block never runs: the `throw` prints its message and ends the program, with a trace of where
it was thrown:

```text
Unhandled exception: Could not find file '/w/missing.tmp'.
   at BflatLib_File__OpenToRead +0x90
   at BflatLib_File__ReadWhole +0x28
   at BflatLib_File__ReadAllText +0x1c
   at FirstPort_FirstPortSample_Program__CountWords +0x30
   ...
```

To get past it, run the code in `Catch.Run`. It returns the exception the code threw, or `null`
when it returned:

<!-- sample: samples/FirstPort.cs catch-run -->
```csharp
Exception error = Catch.Run(static () =>
    Console.Write(Report(Missing, 3)));
if (error is FileNotFoundException)
    Console.WriteLine($"no report: {Missing} isn't there");
else if (error != null)
    throw error;   // not the failure we expected: pass it on
```

```text
no report: missing.tmp isn't there
```

| .NET | zero mode |
|---|---|
| `try { work(); }` | `Exception error = Catch.Run(() => work());` |
| `catch (FileNotFoundException) { ... }` | `if (error is FileNotFoundException) { ... }` |
| an exception no `catch` takes goes on up | `else if (error != null) throw error;` |
| `finally { ... }` | the code after `Catch.Run`, which runs either way |

A `throw` jumps straight back to `Catch.Run`, so no `finally` block or `using` disposal between the
two runs; `Catch.Run` closes the files and sockets opened inside. Keep `Catch.Run` for failures of
the outside world (files, connections) and return errors you expect as values. WebAssembly can't jump
back, so there a `throw` always ends the program. On .NET, `Catch.Run` is a `try`/`catch`.
[Recover from errors](../how-to/errors/recover-from-errors.html) has the details.

## Next

- [Port a .NET program](port-a-dotnet-program.html): a bigger program, moved one component at a
  time, with NativeAOT first.
- [What to use instead](what-to-use-instead.html): the rest of what you know from .NET, and what
  compiles but behaves differently.
- [Memory without a GC](../concepts/memory.html): arenas and lifetimes in full.
