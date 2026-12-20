---
title: Your first port
index: 2
---

# Your first port

A word counter reads a file, prints the three most common words and exits. It already works
on .NET. How much changes when you compile it for zero mode?

| Run the program | What changes in C# and F# |
|---|---|
| Once, on a file that exists | Keep the counting and sorting code. |
| A thousand times in one process | Try a [temporary scope](../how-to/memory/temporary-scopes.html). The report below needs an explicit arena. |
| On a missing file | Recover explicitly so the program can keep running. |

Choose a language in any example to switch the whole page. The complete programs are
[FirstPort.cs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.cs) and
[FirstPort.fs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.fs).
Both write the same test file and check the length of the reports. To follow along, create a
[zero project](../get-started/install-with-dotnet.html) and replace its Program file with the
matching sample.

```bash
dotnet new zero -o Words
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet new zero -lang F# -o Words
```

Run `dotnet run` in the new directory. The original typed F# handler in the full sample
needs SDK 0.24.0 or later. In SDK 0.22.0 and 0.23.0 the linker can report
a missing `RhpRethrow` symbol for that handler.

## Step 1: build the .NET code

Both versions read the whole file, split it into words and count the lowercase keys in a
dictionary. On the first occurrence of a word, `TryGetValue` gives zero for the previous count.
F# can take the return value and the `out` argument as a pair.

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

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs count -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
let separators = [| ' '; '\n'; '\r'; ','; '.' |]

let countWords (path: string) =
    let text = File.ReadAllText path
    let counts = Dictionary<string, int>()
    for word in text.Split(separators, StringSplitOptions.RemoveEmptyEntries) do
        let key = word.ToLowerInvariant()
        let _, n = counts.TryGetValue key
        counts[key] <- n + 1
    counts
```

Sort by descending count, then by word to break ties. C# uses LINQ (SDK 0.22.0 or later).
F# sorts by a pair with a negative count, then takes at most `top` entries with `Seq.truncate`.

<!-- sample: samples/FirstPort.cs report -->
```csharp
static string Report(string path, int top)
{
    Dictionary<string, int> counts = CountWords(path);
    var common = counts.OrderByDescending(p => p.Value)
                       .ThenBy(p => p.Key, StringComparer.Ordinal)
                       .Take(top);

    string report = $"{counts.Count} different words in {path}\n";
    foreach (var (word, n) in common)
        report += $"  {word,-5} {n,2}\n";
    return report;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs report -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
let report path top =
    let counts = countWords path
    let common =
        counts
        |> Seq.sortBy (fun p -> -p.Value, p.Key)
        |> Seq.truncate top

    let mutable text = sprintf "%d different words in %s\n" counts.Count path
    for p in common do
        text <- text + sprintf "  %-5s %2d\n" p.Key p.Value
    text
```

Print one report. The two versions produce the same text, including the order of the tied words.

<!-- sample: samples/FirstPort.cs run-once -->
```csharp
Console.Write(Report(Notes, 3));
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs run-once -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
Console.Write(report notes 3)
```

```text
8 different words in notes.tmp
  the    5
  on     2
  sat    2
```

### It leaks, and here that's fine

In zero mode the input text, words, dictionary, sorted entries and report stay allocated until
exit. This includes objects created inside LINQ or `Seq`. One call in the C# sample leaves about
3.5 KB on the heap. The F# implementation allocates a different amount.

For this one-shot program the operating system recovers the memory on exit. Leave the code alone.

## Step 2: free each round

Now imagine a process that refreshes the report whenever the file changes. Run the report a
thousand times and keep only the total length. In zero mode `GC.GetTotalAllocatedBytes` counts
bytes allocated on the heap outside arenas. Measure before and after the loop.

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

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs loop-leaks -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
let before = GC.GetTotalAllocatedBytes()
let mutable length = 0
for _ in 1 .. 1000 do
    length <- length + (report notes 3).Length
let grew = GC.GetTotalAllocatedBytes() - before
let growth = if grew > 0L then "every round" else "0"
printfn "1000 reports: the heap grew %s" growth
```

To find which lines allocate, build with the allocation report (`dotnet build
-p:ZeroAllocationReport=true`; in the repository, `ZERO_ALLOCATION_REPORT=1 ./build.sh FirstPort`).
When the program ends it lists what was never freed, biggest first, with where it was made. Here is part of the C# report on arm64 Linux.

```text
never freed: 3569680 bytes in 60131 allocations
  432000 bytes in 1000 allocations
   at ...Dictionary_2<System___Canon__Int32>__Resize +0x3c
   at FirstPort_FirstPortSample_Program__CountWords +0xc0
  388000 bytes in 14000 allocations
   at String__SplitWithOptions +0xc4
   at FirstPort_FirstPortSample_Program__CountWords +0x68
  384000 bytes in 3000 allocations
   at String__Concat_10 +0x50
   at FirstPort_FirstPortSample_Program__Report +0x21c
```

([Objects that pile up on the heap](../how-to/memory/find-memory-leaks.html#objects-that-pile-up-on-the-heap) explains the report.
The Debug build's leak report is a different check: it lists arenas, scopes and native blocks lost
over and over, not objects made with `new`.)

For a simple loop, the native SDK can [check the temporary scope](../how-to/memory/temporary-scopes.html).
The report helper here has exception handling the SDK cannot follow.
We use an explicit arena and review which values survive the call.

Only a number needs to survive a round. Open a scope around the call and close it at the end
of the iteration. The code that reads, counts and sorts stays unchanged. In C# `using` closes
the scope. In F# `use` does the same at the end of the loop body.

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

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs loop-scope -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
[<Safety "only a number leaves each scope, nothing made in it">]
let repeatScoped () =
    let work = Arena.Create(16384un)
    let before = GC.GetTotalAllocatedBytes()
    let mutable length = 0
    for _ in 1 .. 1000 do
        use _ = work.OpenObjectScope()
        length <- length + (report notes 3).Length
    let grew = GC.GetTotalAllocatedBytes() - before
    work.Destroy()
    printfn "1000 reports in a scope: the heap grew %d" grew
    length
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

This is the native output. On .NET the garbage collector still owns the objects, so the
second measurement includes allocations too. The counter measures allocated bytes, even if
the collector already reclaimed some. Compare the reports and lengths across builds.

The counter measures heap use. A scope still allocates, so marking the whole round
`[NoAlloc]` would trigger a warning. In zero mode you can
[mark an inner loop](../how-to/memory/check-a-method-never-allocates.html#arenas-scopes-and-collections)
that works on a span you pass in. The SDK then checks that loop at build time.

Opening the scope asks for a lifetime guarantee. A string saved in an outer list would point
into freed memory after that iteration. The C# `unsafe` block and F# `Safety` attribute mark
where we check that only the length escapes. To keep a string,
[copy it out](../how-to/memory/keep-a-string.html) first. When the arena itself is no longer
needed, call `Destroy`. See [Memory without a GC](../concepts/memory.html#ordinary-objects-in-an-arena).

## Step 3: recover with Catch.Run

On .NET the original code handles a missing file with `try/catch` or `try/with`.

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

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs try-catch -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
try
    Console.Write(report missing 3)
with :? FileNotFoundException ->
    printfn "no report: %s isn't there" missing
```

The native program raises the same `FileNotFoundException`, but skips both kinds of
synchronous handler. Run the original path with `dotnet run -- try`. The native process stops.
Here is part of the C# trace.

```text
Unhandled exception: Could not find file '/w/missing.tmp'.
   at BflatLib_File__OpenToRead +0x90
   at BflatLib_File__ReadWhole +0x28
   at BflatLib_File__ReadAllText +0x1c
   at FirstPort_FirstPortSample_Program__CountWords +0x30
   ...
```

Use `Catch.Run` in both languages. The callback either completes, giving `null`, or throws,
giving an exception to match. Handle only the missing file and pass other failures on.

<!-- sample: samples/FirstPort.cs catch-run -->
```csharp
Exception? error = Catch.Run(static () =>
    Console.Write(Report(Missing, 3)));
if (error is FileNotFoundException)
    Console.WriteLine($"no report: {Missing} isn't there");
else if (error != null)
    throw error;   // not the failure we expected: pass it on
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs catch-run -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
match Catch.Run(fun () -> Console.Write(report missing 3)) with
| null -> ()
| :? FileNotFoundException -> printfn "no report: %s isn't there" missing
| error -> raise error
```

```text
no report: missing.tmp isn't there
```

The sample uses `Catch.Run` because the same source also builds with `ZeroDotnetTypes=Net`.
In native F# you can use [`Catch.result`](../how-to/errors/recover-from-errors.html#in-f)
to get a `Result`. That helper lives in zero's printf library. For an expected error you
control, returning `Result` yourself works in both builds.

A throw jumps back to `Catch.Run`. Intervening `finally` blocks and `using` or `use` disposals
are skipped. Put cleanup that must run after `Catch.Run`. Files and sockets opened inside
are closed by `Catch.Run`.
Inside F# `async { }` and `task { }`, the builders handle `try/with` themselves.
[Recover from errors](../how-to/errors/recover-from-errors.html) covers these cases.

## Next

- [Port a .NET program](port-a-dotnet-program.html): a bigger program, moved one component at a
  time, with NativeAOT first.
- [What to use instead](what-to-use-instead.html): the rest of what you know from .NET, and what
  compiles but behaves differently.
- [Memory without a GC](../concepts/memory.html): arenas and lifetimes in full.
