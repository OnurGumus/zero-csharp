---
title: Build a string
index: 7
---

# Build a string

You need a text that is made of several parts, and you want to keep it, not just print it. In .NET you
would write `string s = $"..."` or use a `StringBuilder`. Both work here too. This page explains what
they cost in a program without a garbage collector, and shows the library's own ways, which let you
free the text when you are done.

If you only want to print, you don't need a string at all. `Console.WriteLine($"...")` in C# writes the
values directly to the output. See [Format text](format-text.html).

## Which calls create a string

In .NET the garbage collector removes strings you no longer use. In
[zero mode](../../concepts/glossary.html#zero-mode) there is none, so by default a new string stays in
memory until the program ends. For a few strings, that is fine and you need nothing from this page.
In a loop that runs for hours, it uses more and more memory.

This table says which calls create a string, and what to write in such a loop:

| Code | Creates a string? | In a long loop, use |
|---|---|---|
| `Console.WriteLine($"...")`, `Console.Write($"...")` in C# | no | |
| `x.TryFormat(span, ...)` | no | |
| F#'s `printf` and `printfn` | no, but every call leaves a small object, and more from the fourth value on | `Console.Write` for each piece ([the tutorial](../../tutorial/print-questions.html) measures it) |
| `x.ToString("F2")`, `string.Format(...)`, `Console.WriteLine("{0}", x)` | yes | `TryFormat`, or `Str.Format` |
| `string s = $"..."`, `"n=" + 5`, F#'s `sprintf` | yes | `Str.Format(arena, $"n={5}")`, F#'s `arena.Sprintf` |
| `Console.Error.WriteLine($"...")` | yes | [write the parts one at a time](write-to-stderr.html) |
| `sb.Append($"...")` and `sb.Append(5)` on a `StringBuilder` | yes, one for the piece, which is then copied | the same calls on a `StrBuilder` |

If you need ordinary strings for one turn of a loop, a
[temporary scope](../../concepts/strings.html#use-a-string-for-one-iteration) may be all you need. You
open it at the start of the turn, and all new objects are freed at its end. The SDK checks that no
string leaves the scope. It can check joining strings with `+`, but not every formatting call.

### Example: a string that you need for a moment

This function joins a name and a unit only to find out how wide the column must be. The text itself isn't
needed any more when the function returns:

```csharp no-sample
using System;

int width = 0;
foreach (string name in new[] { "Rope", "Ladder" })
    width = Math.Max(width, LabelWidth(name, "m"));
Console.WriteLine(width);

static int LabelWidth(string name, string unit)
{
    using var scope = Temporary.Open();
    string label = name + " (" + unit + ")";
    return label.Length;
}   // label is freed here
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let labelWidth (name: string) (unit: string) =
    use scope = Temporary.Open()
    let label = name + " (" + unit + ")"
    label.Length    // label is freed when the function returns

let mutable width = 0
for name in [ "Rope"; "Ladder" ] do
    width <- max width (labelWidth name "m")
Console.WriteLine(width)
```

```text
10
```

`Ladder (m)` has 10 characters. The number can leave the function, and the string can't. Without the line with
`Temporary.Open()`, each call would leave its string behind: 38 bytes for `Rope (m)`. With it, 100 calls leave
nothing.

The rest of this page uses an arena.

## Format a string into an arena: `Str.Format`

An [arena](../../concepts/glossary.html#arena) is a block of memory that you create yourself. You put
things into it one after another, and you free all of them at once. `Str.Format(arena, $"...")` builds
the string there:

```csharp no-sample
using System;

Arena arena = Arena.Create(4096);
string? line = Str.Format(arena, $"{3} x {"apple"}");
Console.WriteLine(line);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let arena = Arena.Create(4096un)
let line = arena.Sprintf "%d x %s" 3 "apple"
printfn "%s" line
```

```text
3 x apple
```

`Arena.Create(4096)` starts with room for 4096 bytes, and the arena grows when it needs more. In F# the same operation is called
`arena.Sprintf`, and it takes the same `%d` and `%s` as `sprintf`.

The result is a normal .NET string, so you can pass it to any code that takes one. It is good for as
long as the arena keeps it. After you empty the arena with `Reset`, or give it back with `Destroy`,
you must not use the string any more. `Str.Format` returns null if the arena wasn't created or can't
get more memory.

### Empty the arena after each string

An arena frees nothing by itself. If a function builds a string for each order, the arena grows with each order,
until you call `Reset`. So call it when you have used the string:

```csharp no-sample
using System;

Arena work = Arena.Create(4096); // once, not in the function
PrintLine(work, 3, "apple");
PrintLine(work, 12, "melon");
Console.WriteLine($"in use: {work.Used}");

static void PrintLine(Arena work, int count, string item)
{
    string line = Str.Format(work, $"{count} x {item}")!;
    Console.WriteLine(line);
    unsafe { work.Reset(); } // SAFETY: line isn't used after this.
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

[<Safety "line isn't used after Reset">]
let printLine (work: Arena) (count: int) (item: string) =
    let line = work.Sprintf "%d x %s" count item
    Console.WriteLine(line)
    work.Reset()

let work = Arena.Create(4096un) // once, not in the function
printLine work 3 "apple"
printLine work 12 "melon"
Console.Write("in use: ")
Console.WriteLine(uint64 work.Used)
```

```text
3 x apple
12 x melon
in use: 0
```

<div class="lang-text" data-lang="csharp">

With `string line = $"..."` instead, each call would leave about 190 bytes in memory. Here 100 calls leave
nothing.

</div>

<div class="lang-text" data-lang="fsharp">

With `sprintf` instead, each call would leave about 130 bytes in memory. Here 100 calls leave nothing in a
Release build. (In a Debug build, each `Sprintf` leaves 40 bytes.)

</div>

`Reset` empties the whole arena, so use this arena only for text that you need for a moment.
Calls that use the same arena must run one after another. Give each thread, and each task or fiber that
can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

### Example: keep lines for a report

The tutorial's quiz lists all wrong answers at the end. It creates an arena called `keep` when the
program starts, which lasts as long as the program. For each wrong answer it builds one line there and
adds it to a list:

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

One of these strings is `  5 + 0 = 5, not 7`. The numbers are copied into it, so it doesn't matter
that the next answer is read over the previous one.

If a string must live longer than the arena it is in, [Keep a string](../memory/keep-a-string.html)
shows how to copy it.

<a id="append-to-a-builder-strbuilder.append"></a>

## Add text piece by piece: `StrBuilder`

When you don't have all the parts at once, for example in a loop, use a `StrBuilder`. It does the job
of .NET's `StringBuilder`, but its text is in an arena, and adding a number creates no string on the
way:

```csharp no-sample
using System;

Arena arena = Arena.Create(4096);
StrBuilder letter = StrBuilder.Create(arena);
letter.Append("Dear Ada,\n");
letter.Append($"You owe {12.5m:F2}.");
Console.WriteLine(letter.AsSpan());
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let arena = Arena.Create(4096un)
let letter = StrBuilder.Create(arena)
letter.Append("Dear Ada,\n") |> ignore
letter.Append("You owe ") |> ignore
letter.Append(12) |> ignore
letter.Append('.') |> ignore
Console.WriteLine(letter.AsSpan())
```

<div class="lang-text" data-lang="csharp">

```text
Dear Ada,
You owe 12.50.
```

</div>

<div class="lang-text" data-lang="fsharp">

```text
Dear Ada,
You owe 12.
```

</div>

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The text stays in the arena until you empty it, and an `Arena.Create` in a function takes new memory with each call. Create the arena once, and call `Reset` when you have used the text, as `PrintLine` does [above](#empty-the-arena-after-each-string).

</div>

The builder grows when it needs more room. You can read the text in two ways:

- `letter.AsSpan()` gives a view of the text without copying it (a
  [span](../../concepts/glossary.html#span)). It is good until the next `Append`, because the builder
  may move its text when it grows.
- `letter.ToArenaString(arena)` copies the text into a string in the arena you name.

`Append` returns false if the builder wasn't created or its arena can't get more memory. That is why F# needs
`|> ignore` when you don't look at the result.

### Change text that is already there

`Replace`, `Insert`, `Remove` and the indexer have the names and the results of .NET's `StringBuilder`.
The comments show the text after each line:

<!-- sample: samples/Strings.cs builder-edit -->
```csharp
StrBuilder text = StrBuilder.Create(s_arena);
text.Append("the cat sat on the mat");
text.Replace("at", "og");           // "the cog sog on the mog"
text.Insert(0, "Look: ");           // "Look: the cog sog on the mog"
text.Remove(10, 4);                 // "Look: the sog on the mog"
text[6] = 'T';                      // "Look: The sog on the mog"
```

<div class="leak-note">

⚠️ **The text stays in `s_arena`**, the arena of this sample, until you empty it. If you do this for one text after another, call `Reset` after [each of them](#empty-the-arena-after-each-string).

</div>

`Replace` works from left to right. It takes text or a single character, and you can limit it to a
range. `Insert`, and a `Replace` that makes the text longer, return false if the arena can't get
more memory, and leave the text as it was. An index outside the text, or an empty text to replace, ends the program,
where .NET throws an exception. You may insert a builder's own text into it, as in
`sb.Insert(0, sb.AsSpan())`.

## Build a draft and keep only the result

Suppose you add 50 pieces to a builder and then need only the finished string. The builder's own
memory would stay in the arena until you free the whole arena. `Arena.Scratch` avoids that. It gives
you **scratch memory**, which exists only while a function you pass to it runs:

<!-- sample: samples/Strings.cs scratch -->
```csharp
// Or build in scratch memory and copy only the result out: the
// draft goes when the callback returns, the copy stays in s_arena.
string? kept = Arena.Scratch(ref s_arena,
    static (scoped ScratchScope scratch, scoped ref Arena keep) =>
    {
        ScratchText draft = scratch.Text();
        for (int i = 0; i < 50; i++)
            draft.Append($"{i} ");
        return draft.ToArenaString(keep);
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Strings.fs scratch -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Build in scratch memory and copy only the result out: the draft goes
// when the callback returns, the copy stays in `arena`.
let numbersInto =
    ScratchFuncIn<Arena, string>(fun scratch keep ->
        let draft = scratch.Text()
        for i in 0 .. 49 do
            draft.Append(i)
            draft.Append(' ')
        draft.ToArenaString(keep))
let kept = Arena.Scratch(arena, numbersInto)
```

<div class="leak-note">

⚠️ **The result stays in the arena**, only the draft is freed. That is right for a text that you want to keep. In a loop, call `Reset` on that arena when you no longer need [the results](#empty-the-arena-after-each-string).

</div>

`scratch.Text()` makes a `ScratchText`, which has the same methods as a `StrBuilder`. The last line
copies the finished text into the arena called `keep` inside the function, which is the arena passed to
`Arena.Scratch`. When the function returns, the draft is freed and the copy stays.
[Use scratch memory](../memory/use-scratch-memory.html) has more about this.

See also: [Strings without a GC](../../concepts/strings.html), and the reference pages for
[`Str`](../../reference/str.html) and [`StrBuilder`](../../reference/strbuilder.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The excerpts come from `samples/Strings.cs`, `samples/Strings.fs`, `samples/Quiz.cs` and
  `samples/Quiz.fs`.
