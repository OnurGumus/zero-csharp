---
title: Your first port
index: 1
---

# Your first port

This page takes a small .NET program to [zero mode](../concepts/zero-mode.html), where it runs as one file
without .NET. The program reads a text file, counts the words, and prints the three most common ones:

```text
8 different words in notes.tmp
  the    5
  on     2
  sat    2
```

We look at it in three situations, because each one needs a different amount of work:

| Situation | What has to change |
|---|---|
| Step 1: the program runs once and ends | nothing |
| Step 2: it does similar work 1,000 times | the work inside the loop becomes temporary |
| Step 3: the file is missing | `try`/`catch` becomes `Catch.Run` |

## Run the finished program

Make a [zero project](../get-started/install-with-dotnet.html) called `Words`:

```bash
dotnet new zero -o Words
cd Words
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet new zero -lang F# -o Words
cd Words
```

The project needs Zero SDK 0.27.0 or later. The version is in the first line of `Words.csproj` or
`Words.fsproj`.

The complete program is one file, in
[C#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.cs) or
[F#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.fs). Copy it into `Program.cs` or
`Program.fs` and run it:

```bash
dotnet run
```

```text
8 different words in notes.tmp
  the    5
  on     2
  sat    2
1000 reports: the heap grew every round
1000 reports in a scope: the heap grew 0
no report: missing.tmp isn't there
```

The first four lines are step 1, the next two are step 2, and the last one is step 3. The program writes its own
small text file, `notes.tmp`, and deletes it at the end.

<a id="step-1-build-the-net-code"></a>

## Step 1: compile the .NET code

This is ordinary .NET code. It reads the file, splits the text into words, and counts them in a dictionary. A
word that isn't in the dictionary yet starts at 0:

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

The second function sorts the words, highest count first. Words with the same count are sorted by name, so that
the order is always the same. Then it writes the report into one string:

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

Print one report:

<!-- sample: samples/FirstPort.cs run-once -->
```csharp
Console.Write(Report(Notes, 3));
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs run-once -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
Console.Write(report notes 3)
```

All of this compiles in zero mode without a change, including the LINQ calls in C# and the `Seq` functions in
F#. It prints the same text as on .NET.

<a id="what-stays-in-memory"></a>

### Is it a problem that nothing is removed?

On .NET, the garbage collector removes objects that the program doesn't use any more. Zero mode has no garbage
collector. The text of the file, every word, the dictionary and the report all stay in memory until the program
ends. For one report, that is a little more than 4 KB in C# and in F#.

This program prints its report and ends. The operating system then takes back all of its memory. So there is
nothing to fix, and if your own program works like this, your port may be finished here.

## Step 2: free each round

Now imagine that we send the report to 1,000 readers, and each copy starts with the reader's name. We want to
know how many characters we will send. For that we need the length of each copy, but not the copy itself.

### Find what grows

In this loop, `headings` holds two texts, `"For Ann\n"` and `"For Ben\n"`, and `report` (`text` in F#) is the
finished report from step 1. Each pass joins the two and adds the length:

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

Each `+` makes a new string. The variable `copy` is gone at the end of the pass, but the string isn't. After the
loop, 1,000 strings that nobody needs are still in memory.

The other lines measure this. `GC.GetTotalAllocatedBytes(true)` returns how many bytes the program has taken so
far for ordinary objects. The program asks before and after the loop, and the difference is what the loop added.
The memory for ordinary objects is called the **heap**, which is why the output says that the heap grew.
(On .NET, `true` asks for an exact count. Without it, .NET may miss a small amount.)

### Put the copy in a temporary scope

A **temporary scope** marks a part of the program. Objects that are made inside it go into temporary memory. When
the scope ends, that memory can be used again. Open one in each pass, just before the copy is made:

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

`Temporary.Open()` starts the scope. `using var` in C# and `use` in F# end it at the bottom of the loop body, so
every pass has its own scope. The loop still makes 1,000 strings, but each one uses the memory of the one before:

```text
 kept for the whole loop    report, headings, length

 pass 1    open   "For Ann" + report   add 72 to length   close
 pass 2    open   "For Ben" + report   add 72 to length   close
                  ^ the same memory as in pass 1
```

`length` was created before the scope and holds only a number, so it is not affected. Both loops count 72,000
characters.

### Where to open the scope

Open it **inside** the loop. If you open it before the loop, all 1,000 copies stay until the loop is over, which
is the problem we wanted to solve. In our program the build stops you, if only by accident. The scope is then still
open at the line after the loop that measures the heap, and the build can't check that call:

```text
error ZERO036: Program.Main IL_01d4: cannot verify temporary scope through
GC.GetTotalAllocatedBytes. Move it outside the scope or use an explicit arena.
```

Without such a line the program builds and is correct. It only uses more memory, and the build doesn't warn you.
(SDK 0.27.0 can't check a scope that contains a loop, so it always stops with `ZERO036`.)

The build also stops if a temporary object could still be used after its scope has ended, for example because you
store the copy in a static field `s_last`:

```text
error ZERO035: Program.Main IL_01be: 'copy' can outlive its temporary scope
through field 's_last'. Keep it local or copy it to longer-lived storage.
```

Keep the scope small. If you put the whole word counter inside, with its file reading and sorting, you get
error `ZERO036`, because the build can't check all of those calls. In our program the file doesn't change, so we
read it once, before the loop.
[When the SDK refuses a scope](../how-to/memory/temporary-scopes.html#when-the-sdk-refuses-a-scope) lists what
works inside a scope and what to do with the rest.

### Free a whole report

What if the file changes, and the program has to make a new report every minute? Then all of `Report` belongs in the
scope, and a temporary scope can't do that. Use an **object scope**. It works in the same way, but the build doesn't check
it, so it accepts any code. The objects go into an [arena](../concepts/glossary.html#arena), a block of memory that you
make once:

```csharp no-sample
static void PrintReport(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: the report is printed here, and nothing keeps it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        Console.Write(Report(path, 3));
}   // the text, the words and the report are freed here
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "the report is printed here, and nothing keeps it">]
let printReport (work: Arena) (path: string) =
    arena work {
        Console.Write(report path 3)
    }   // the text, the words and the report are freed here
```

Make the arena outside the loop and pass it in:

```csharp no-sample
Arena work = Arena.Create(16 * 1024);   // made once
Console.Write(Report(Notes, 3));        // the first report, without a scope
for (int i = 0; i < 100; i++)
    PrintReport(work, Notes);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(16un * 1024un)   // made once
for _ in 1 .. 100 do
    printReport work notes
```

We measured 100 reports: the heap grew 0 bytes. Without the scope, each report left a little more than 4 KB.

<div class="lang-text" data-lang="csharp">

The first report is made without a scope for a reason. `Report` contains lambdas such as `p => p.Value`. The compiler
makes each of these objects at its first use and keeps it for the whole program, so it must not be made inside a scope.
If you forget this, a Release build crashes, and a Debug build stops with `a static field points at an object it is about to free`
([why](../how-to/memory/fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope)).

</div>

- **You check it, not the build.** Nothing made in the scope may be used after it. To return a string,
  [copy it out](../how-to/memory/run-dotnet-code-in-an-arena.html#free-the-objects-of-every-round).
- **Calls that use the same arena must run one after another.** Give each thread, and each task that can wait in the
  middle, [an arena of its own](../how-to/concurrency/protect-shared-data.html#give-each-thread-its-own-arena).
- **An exception must not leave the scope.** If the work can fail, call `Catch.Run` ([step 3](#step-3-recover-with-catch.run))
  inside the scope, as below. If it is around the scope, what the failed report made stays in the arena.

```csharp no-sample
static void PrintOrExplain(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: only text is printed here, and nothing is kept.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        TryPrint(path);
}

static void TryPrint(string path)
{
    // Uses path, so the compiler doesn't keep this lambda.
    Exception error = Catch.Run(() => Console.Write(Report(path, 3)));
    if (error != null)
        Console.WriteLine(error.Message);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "only text is printed here, and nothing is kept">]
let printOrExplain (work: Arena) (path: string) =
    arena work {
        let error = Catch.Run(fun () -> Console.Write(report path 3))
        if not (isNull error) then
            Console.WriteLine(error.Message)
    }
```

<div class="lang-text" data-lang="csharp">

Don't write this lambda as `static () => ...`, as in step 3. The compiler would make it once and keep it, like the
lambdas in `Report`.

The first report without a scope must also have **succeeded** before you call `PrintOrExplain`. If the file was missing,
`Report` stopped at `File.ReadAllText`, before it came to its lambdas, so they don't exist yet. If the file can be
missing at the start, make the lambdas yourself, outside every scope: put each one in a `static readonly` field, and
give the field to `OrderByDescending` and `ThenBy`.

</div>

### Try more copies

The program takes the number of copies as an argument. With 2,000 copies, the second number must still be 0:

```bash
dotnet run -c Release -- 2000
```

```text
2000 reports: the heap grew every round
2000 reports in a scope: the heap grew 0
```

In your own program you may not know which loop grows. The build can add a report that lists it.
[Port a .NET program](port-a-dotnet-program.html#step-5-measure) shows how to read that report.

## Step 3: recover with Catch.Run

If the file is missing, `File.ReadAllText` throws `FileNotFoundException`. On .NET you would catch it:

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

This compiles in zero mode, but the handler never runs. The program contains this version too, so you can try it:

```bash
dotnet run -- try
```

The program stops with the message of the exception, followed by the calls that led to it. This is part of the
output of the C# program. The path and the numbers will be different on your computer:

```text
Unhandled exception: Could not find file '/w/missing.tmp'.
   at BflatLib_File__OpenToRead +0x90
   at BflatLib_File__ReadWhole +0x28
   at BflatLib_File__ReadAllText +0x1c
   at FirstPort_FirstPortSample_Program__CountWords +0x30
   ...
```

To go on after the error, give the work to `Catch.Run`. It runs your function. If the function throws, `Catch.Run`
returns the exception, and otherwise it returns `null`:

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

Always look at the result, and throw again what you didn't expect, as the last line does. `Catch.Run` prints
nothing itself, so an error that you don't look at is lost.

### Cleanup code is skipped

On .NET, `finally` blocks and `using` statements between the `throw` and the `catch` still run. In zero mode they
don't: a throw goes directly back to `Catch.Run`. If something must happen in every case, put it after the call to
`Catch.Run`:

```csharp no-sample
Exception? error = Catch.Run(static () => Work());
CleanUp();          // runs whether Work threw or not
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="an outline: work and cleanUp stand for your own functions"
let error = Catch.Run(fun () -> work ())
cleanUp ()          // runs whether work threw or not
```

You don't have to close files and sockets that were opened inside. `Catch.Run` closes those when it catches an
error. [Recover from errors](../how-to/errors/recover-from-errors.html) has the details.

<div class="lang-text" data-lang="fsharp">

### Other ways in F#

- `Catch.result` does the same as `Catch.Run`, but returns an F# `Result`. It exists only in the native build. The
  sample uses `Catch.Run` because the same file is also built for .NET, with .NET's own types.
- For an error that you expect, your own function can return a `Result`. That works in both builds and throws
  nothing.
- Inside `async { }` and `task { }`, `try/with` works as on .NET, because those builders handle it themselves.

</div>

## What you learned

- A program that does its work once can often be compiled as it is.
- In a loop that runs for a long time, make the temporary objects inside a scope that opens and closes in every pass.
- If the build refuses a temporary scope, use an object scope on an arena that you pass in.
- `Catch.Run` takes the place of `try`/`catch`, and cleanup code goes after it.

You can also build this program for .NET, to compare the results. There the garbage collector removes the strings,
and the scope changes nothing, so measure memory only in the zero build.

## Next

- [Check compatibility](check-compatibility.html) lists the places in your own project that need attention.
- [Port a .NET program](port-a-dotnet-program.html) goes through a whole port, starting with the project file.
- [What to use instead](what-to-use-instead.html) says for each .NET type what to use here.
