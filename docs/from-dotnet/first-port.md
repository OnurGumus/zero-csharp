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
| A thousand times in one process | Reuse the report. Make each personalized copy in a [temporary scope](../how-to/memory/temporary-scopes.html). |
| On a missing file | Recover explicitly so the program can keep running. |

Choose a language in any example to switch the whole page. The complete programs are
[FirstPort.cs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.cs) and
[FirstPort.fs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.fs).
Both write the same test file and check the total length of the personalized copies. To follow along, create a
[zero project](../get-started/install-with-dotnet.html) and replace its Program file with the
matching sample.

```bash
dotnet new zero -o Words
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet new zero -lang F# -o Words
```

Use Zero SDK 0.27.0 or later. Run `dotnet run` in the new directory.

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

### What stays in memory?

In zero mode the input text, words, dictionary, sorted entries and report stay allocated until
exit. This includes objects created inside LINQ or `Seq`. One call in the C# sample leaves about
3.5 KB on the heap. The F# implementation allocates a different amount.

For this one-shot program the operating system recovers the memory on exit. Leave the code alone.

## Step 2: free each round

Imagine sending the same report to 1,000 readers. Each copy starts with
a greeting. To check how much text we'd send, we only need the **length**
of each copy. Can we keep the word counter as it is?

### Find the repeated allocation

The sample prepares one 64-character report and alternates between two
greetings in `headings`, `"For Ann\n"` and `"For Ben\n"`. Each adds eight
characters. The first argument sets `copies` for both loops and defaults
to 1,000. In F# the caller passes the report as `text`.

<!-- sample: samples/FirstPort.cs loop-leaks -->
```csharp
long before = GC.GetTotalAllocatedBytes(true);
int length = 0;
for (int i = 0; i < copies; i++)
{
    string copy = headings[i % 2] + report;
    length += copy.Length;
}
long grew = GC.GetTotalAllocatedBytes(true) - before;
string growth = grew > 0 ? "every round" : "0";
Console.WriteLine($"{copies} reports: the heap grew {growth}");
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs loop-leaks -->
```fsharp no-check reason="The first_port SDK test builds and runs both programs"
let headings = [| "For Ann\n"; "For Ben\n" |]

let repeat copies (text: string) =
    let before = GC.GetTotalAllocatedBytes(true)
    let mutable length = 0
    for i in 0 .. copies - 1 do
        let copy = headings[i % 2] + text
        length <- length + copy.Length
    let grew = GC.GetTotalAllocatedBytes(true) - before
    let growth = if grew > 0L then "every round" else "0"
    printfn "%d reports: the heap grew %s" copies growth
    length
```

```text
1000 reports: the heap grew every round
```

The `true` argument asks .NET for a precise count. Its default estimate
can miss the allocation when you run the loop just once.

On native Zero, `GC.GetTotalAllocatedBytes(true)` counts ordinary heap
allocations. Each concatenation makes a new string there. The local
variable disappears at the end of the iteration, but the string's
storage stays allocated.

### Put the copy in a temporary scope

Keep the report, greetings and running total outside. Open
[`Temporary.Open()`](../how-to/memory/temporary-scopes.html) just before
building the copy. The sample runs this second loop after the first one
so you can compare the results. Use Zero SDK 0.27.0 or later.

<!-- sample: samples/FirstPort.cs loop-scope -->
```csharp
long before = GC.GetTotalAllocatedBytes(true);
int length = 0;
for (int i = 0; i < copies; i++)
{
    string heading = headings[i % 2];
    using var scope = Temporary.Open();
    string copy = heading + report;
    length += copy.Length;
}
long grew = GC.GetTotalAllocatedBytes(true) - before;
Console.WriteLine(
    $"{copies} reports in a scope: the heap grew {grew}");
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs loop-scope -->
```fsharp no-check reason="The first_port SDK test builds and runs both programs"
let repeatScoped copies (text: string) =
    let before = GC.GetTotalAllocatedBytes(true)
    let mutable length = 0
    for i in 0 .. copies - 1 do
        let heading = headings[i % 2]
        use scope = Temporary.Open()
        let copy = heading + text
        length <- length + copy.Length
    let grew = GC.GetTotalAllocatedBytes(true) - before
    printfn "%d reports in a scope: the heap grew %d" copies grew
    length
```

```text
1000 reports in a scope: the heap grew 0
```

Both loops add up to **72,000 characters**. The second loop still makes
1,000 strings. Each `using` or `use` ends at the bottom of the loop body,
so the next iteration can reuse the previous copy's space.

```text
Shared input     report, headings ---------------------------------->
Iteration 1      [For Ann + report] -> 72    close
Iteration 2                                  [For Ben + report] -> 72    close
Running total                          72                         144
```

**Why close the scope every time?** Moving `Temporary.Open()` before
this C# loop makes the native SDK reject the loop branch with `ZERO036`
before the program runs. Think of one scope around the loop as a
lifetime comparison. It would retain all the copies until the end,
even if the ordinary heap counter stayed at zero.

To try a larger batch, keep the scope inside the loop and run
`dotnet run -c Release -- 2000`. Both loops now check for 144,000
characters. [Compare the allocation reports](port-a-dotnet-program.html#step-5-measure)
to see which allocations grow with the batch.

The native SDK checks that a temporary reference can't outlive the
scope. Saving the copy in a static field would cause `ZERO035`. Trying
to put the entire file reader and word counter inside would cause
`ZERO036`. The checker can't follow all those calls. Here the file is
unchanged, so we can move that work outside. If each iteration reads a
different file, measure that work separately. This scope only reclaims
the personalized copy.

On the .NET target the GC still owns the strings and the counter
includes their allocations. Compare memory on the native target.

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
- [Try another temporary scope](../how-to/memory/temporary-scopes.html) with a list instead of a string.
