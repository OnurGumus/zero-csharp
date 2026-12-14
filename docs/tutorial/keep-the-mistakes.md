---
title: Keep the mistakes
index: 4
---

# Step 4: keep the mistakes

The quiz now prints a report. Try `0`, `5` and `9` for the first three sums.
Which two lines should appear under **Mistakes**? Change the last answer to
`17` and run it again. Should the first mistake change?

<div class="wasm-runner not-prose" data-wasm-runner="../wasm/" data-exercise="Quiz" data-stdin="0&#10;5&#10;9&#10;">Run the complete sample locally below if JavaScript is unavailable.</div>

<details class="lesson">
<summary>Check your prediction</summary>

Both `38 + 8 = 46, not 0` and `12 + 5 = 17, not 9` appear in the first report.
Correcting the third answer removes only the second line. The first line still
contains `0`, even though the quiz has reused the input buffer twice.

</details>

## Choose a lifetime

This step lists the wrong answers at the end. That is the first time the program has to keep
text: each mistake is known when it's made, and printed only after the last question. The buffer
can't hold it, since the next answer overwrites it. A string made with `new` would never be freed.
The program needs memory that lives exactly as long as the list of mistakes.

Written as for .NET, with `var mistakes = new List<string>();` and
`mistakes.Add($"  {a} + {b} = {a + b}, not {value}");`, the program would work here too and print the
same list. But the list and each string are made with `new`, which nothing frees. For one quiz that
costs nothing, since the system takes the memory back when the program ends; a quiz that went round
after round would grow with every mistake. This step uses an arena, a `RefList` and `Str.Format`
instead, so that the list and its strings can be freed together.

That is what an arena is for. An arena hands out memory from blocks it allocates as needed, and frees
it all at once. One arena per lifetime is the pattern: here, one for the data that lasts until the end
of the program.

<!-- sample: samples/Quiz.cs keep -->
```csharp
// Lives until the end: the mistakes are kept here, the list and its strings.
Arena keep = Arena.Create(4096);
RefList<string> mistakes = RefList<string>.Create(keep);
if (!mistakes.IsCreated)
{
    Console.WriteLine("Arena.Create failed");
    return 1;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Quiz.fs keep -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Lives until the end: the mistakes are kept here, the list and its strings.
let keep = Arena.Create(4096un)
let mistakes = RefList<string>.Create(keep)
if not mistakes.IsCreated then
    printfn "Arena.Create failed"
    exit 1
```

`Arena.Create` makes the arena, with a first block of 4 KB that grows if needed.
`RefList<string>.Create(keep)` makes an empty list in it. The list holds references, which the plain
`ArenaList<T>` can't: `ArenaList<T>` stores items by value and only takes types without references.

If the arena couldn't be created, nothing built on it can be either, so checking the list is enough.
C# returns 1 from `Main`; F# calls `exit 1`.

## Record a mistake

<!-- sample: samples/Quiz.cs record -->
```csharp
else
{
    Console.WriteLine($"no, it's {a + b}");
    // Kept until the end, so the string is built in `keep`, not in
    // the buffer the next answer overwrites.
    mistakes.Add(Str.Format(keep, $"  {a} + {b} = {a + b}, not {value}")!);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Quiz.fs record -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Kept until the end, so the line is made in `keep`, not on the heap for
// good (sprintf's) or in the buffer the next answer overwrites.
let remember a b (answer: int64) =
    let line = keep.Sprintf "  %d + %d = %d, not %d" a b (a + b) answer
    mistakes.Add(line) |> ignore
```

<div class="lang-text" data-lang="csharp">

`Str.Format(keep, $"...")` is the one place in the program that builds a string. It formats the line,
like `Console.WriteLine` would, into a new string allocated in `keep`. The string lives as long as the arena,
and the list holds a reference to it.

</div>

<div class="lang-text" data-lang="fsharp">

`keep.Sprintf "..."` is the one place in the program that keeps a string. It formats the line, as
`sprintf` would, into a new string allocated in `keep`, where `sprintf`'s would go on the heap for
good. The string lives as long as the arena, and the list holds a reference to it. (C#'s
`Str.Format` takes its text through a C# interpolated string handler, which F# can't call, hence a
method of its own.)

</div>

Both must live in an arena that outlives their use. The list could live in `keep` while its strings
lived in a scratch arena that was reset: the list would then point at freed memory. Keeping the list
and its strings in the same arena avoids that.

## Report

<!-- sample: samples/Quiz.cs report -->
```csharp
Console.WriteLine($"{right} of {asked} right");
if (mistakes.Count > 0)
{
    Console.WriteLine("Mistakes:");
    foreach (string mistake in mistakes)
        Console.WriteLine(mistake);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Quiz.fs report -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
printfn "%d of %d right" right asked
if mistakes.Count > 0 then
    printfn "Mistakes:"
    for mistake in mistakes do
        printfn "%s" mistake
```

`foreach` (F#'s `for ... in`) works on `RefList`, as it does on `Dict`, `StrDict` and `RefDict`; an
`ArenaList` is looped over with `Count` and `Get`. When the program ends, the operating system takes back
its memory, arena included. A program that kept running would free it once it no longer needs the
mistakes, with `keep.Destroy()`, or call `Reset()` to reuse the memory for the next round. Both are
`unsafe`: they leave every pointer into the arena dangling, so the call has to say why nothing uses
the mistakes afterwards. In C# that's an `unsafe { }` block with a comment; in F#, a `[<Safety
"...">]` attribute on the function that calls it ([the memory safety
rules](../concepts/safety-rules.html), [Write a program in
F#](../how-to/fsharp/write-fsharp.html#say-why-an-unsafe-call-is-safe)).

## Follow the first mistake

```text
                   input buffer      arena called keep
first answer       [0]               list -> "38 + 8 = 46, not 0"
second answer      [5]               list -> "38 + 8 = 46, not 0"
third answer       [9]               list -> "38 + 8 = 46, not 0"
                                          -> "12 + 5 = 17, not 9"
```

The list holds references. If you put only the list in `keep`, could you make
its strings in a temporary arena and reset that arena after each question?

<details class="lesson">
<summary>Check which memory the list owns</summary>

No. Adding a reference to the list leaves the string where it was made.
Resetting the temporary arena would invalidate that string before the report.
Make each line in `keep` so it survives as long as the list needs it.

</details>

<details class="lesson" id="run-locally">
<summary>Run locally with the complete C# or F# program</summary>

Use the [Quiz project](index.html#before-you-start) for this step.

Put [`samples/Quiz.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Quiz.cs) in `Program.cs`, or [`samples/Quiz.fs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Quiz.fs) in `Program.fs`, build, and give it step 3's answers:

```bash
dotnet build
printf 'abc\n  46 \n\xc3\xa9\xf0\x9f\x98\x80\n\xff\xc3(\n7\n1234567890123456789012345678901234567890\n17\r\n\n35' \
  | bin/Debug/zero03/Quiz
```

In PowerShell, use the answers file instead ([Before you start](index.html#before-you-start)).

The output ends with the list:

```text
3 of 5 right
Mistakes:
  5 + 0 = 5, not 7
```

</details>

## Play again

[Play another round](another-round.html) in the same process. Decide what to keep,
what to reset and how to prove the second report starts empty.

## Further reading

- [Memory without a garbage collector](../concepts/memory.html) explains arenas and lifetimes,
  including how to free temporary work inside a longer-lived arena.
- [Keep a string](../how-to/memory/keep-a-string.html) and [choose a collection](../how-to/memory/choose-a-collection.html)
  cover the other ways to hold on to text.
- The [reference](../reference/index.html) lists everything in `In`, `Out`, `Arena` and `RefList`.
