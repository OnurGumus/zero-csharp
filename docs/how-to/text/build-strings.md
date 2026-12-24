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
| `x.ToString("F2")`, `string.Format(...)`, `Console.WriteLine("{0}", x)` | yes | [a temporary scope](format-text.html#get-the-text-as-a-string), `TryFormat` or `Str.Format` |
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

<a id="empty-the-arena-after-each-string"></a>

### Free each line after printing

Create the arena once. Pass it to a function that opens a
[temporary scope](../memory/temporary-scopes-newer.html) for each line.
When the function returns, the arena goes back to its previous position.
Anything you put in it before the call is still there.

**The scoped builder and formatting examples need a native SDK build newer than 0.27.0.**

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.cs line -->
```csharp
static void PrintLine(Arena work, int count, string item)
{
    using var scope = Temporary.Open(work);
    string? line = Str.Format(work, $"{count} x {item}");
    if (line != null) Console.WriteLine(line);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.fs line -->
```fsharp no-check reason="the temporary_builders SDK test builds and runs it"
let printLine (work: Arena) (count: int) (item: string) =
    use scope = Temporary.Open(work)
    let line = String.Format("{0} x {1}", count, item)
    Console.WriteLine(line)
```

<div class="lang-text" data-lang="csharp">

Create `Arena work = Arena.Create(4096);` before the loop. Call
`PrintLine(work, 3, "apple")` and `PrintLine(work, 12, "melon")`.

</div>

<div class="lang-text" data-lang="fsharp">

Create `let work = Arena.Create(4096un)` before the loop. Call
`printLine work 3 "apple"` and `printLine work 12 "melon"`.
`String.Format` allocates in the open scope. The checker still refuses
`work.Sprintf` because it can't verify the F# formatting callback.

</div>

```text
3 x apple
12 x melon
```

In C#, use the same arena parameter for `Temporary.Open` and `Str.Format`. The SDK checks
that the string stays in the scope. You don't need to call `Reset`, which would
also discard anything you stored in the arena before the call. When you have finished with all the
strings and builders in the arena, call `work.Destroy()` once.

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

When the parts arrive one at a time, append them to a `StrBuilder`. To print a letter
for each customer, pass in [the arena you created before the loop](#free-each-line-after-printing).
Create the builder inside the scope so the text and any larger buffers it needs
are freed together. Pass `12.5m` as the amount.

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.cs letter -->
```csharp
static void PrintLetter(Arena work, decimal amount)
{
    using var scope = Temporary.Open(work);
    StrBuilder letter = StrBuilder.Create(work);
    letter.Append("Dear Ada,\n");
    letter.Append($"You owe {amount:F2}.");
    Console.WriteLine(letter.AsSpan());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.fs letter -->
```fsharp no-check reason="the temporary_builders SDK test builds and runs it"
let printLetter (work: Arena) (amount: decimal) =
    use scope = Temporary.Open(work)
    let mutable letter = StrBuilder.Create(work)
    letter.Append("Dear Ada,\n") |> ignore
    letter.Append("You owe ") |> ignore
    letter.Append(amount.ToString("F2")) |> ignore
    letter.Append('.') |> ignore
    Console.WriteLine(letter.AsSpan())
```

```text
Dear Ada,
You owe 12.50.
```

In C#, `Append` formats the amount directly into the builder. The F# example
creates a string for the amount and frees it when the function returns.

The builder grows when it needs more room. You can read the text in two ways:

- `letter.AsSpan()` gives a view of the text without copying it (a
  [span](../../concepts/glossary.html#span)). It is good until the next `Append`, because the builder
  may move its text when it grows.
- `letter.ToArenaString(arena)` copies the text into a string in the arena you name.

`Append` returns false if the builder wasn't created or its arena can't get more memory. That is why F# needs
`|> ignore` when you don't look at the result.

### Change text that is already there

`Replace`, `Insert`, `Remove` and the indexer have the names and the results of .NET's `StringBuilder`.
Here the function changes every `at` to `og`, adds a prefix, removes `cog ` and
capitalizes the first letter after the prefix. Print the span before the scope closes.

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.cs edit -->
```csharp
static void Edit(Arena work)
{
    using var scope = Temporary.Open(work);
    StrBuilder text = StrBuilder.Create(work);
    text.Append("the cat sat on the mat");
    text.Replace("at", "og");
    text.Insert(0, "Look: ");
    text.Remove(10, 4);
    text[6] = 'T';
    Console.WriteLine(text.AsSpan());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.fs edit -->
```fsharp no-check reason="the temporary_builders SDK test builds and runs it"
let edit (work: Arena) =
    use scope = Temporary.Open(work)
    let mutable text = StrBuilder.Create(work)
    text.Append("the cat sat on the mat") |> ignore
    text.Replace("at", "og") |> ignore
    text.Insert(0, "Look: ") |> ignore
    text.Remove(10, 4) |> ignore
    text[6] <- 'T'
    Console.WriteLine(text.AsSpan())
```

```text
Look: The sog on the mog
```

`Replace` works from left to right. It takes text or a single character, and you can limit it to a
range. `Insert`, and a `Replace` that makes the text longer, return false if the arena can't get
more memory, and leave the text as it was. An index outside the text, or an empty text to replace, ends the program,
where .NET throws an exception. You may insert a builder's own text into it, as in
`sb.Insert(0, sb.AsSpan())`.

## Build a draft and keep only the result

Suppose you add 50 pieces to a builder and then need only the finished string. The builder's own
memory would stay in the arena until you free the whole arena. `Arena.Scratch` avoids that. It gives
you **scratch memory**, which exists only while the function you pass to it runs.
Create the arena for the finished strings once, before the loop. The example calls
it `s_arena` in C# and `arena` in F#.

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

`scratch.Text()` makes a `ScratchText`, which has the same methods as a `StrBuilder`. The last line
copies the finished text into the arena called `keep` inside the function, which is the arena passed to
`Arena.Scratch`. When the function returns, the draft is freed and the copy stays.
[Use scratch memory](../memory/use-scratch-memory.html) has more about this.

### Use the result for just one call

When the finished string is also temporary, build and use it in one scope.
This example copies the draft into a string and returns only its length.
The scope frees both the draft and the string, including buffers the builder
outgrew along the way.

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.cs draft -->
```csharp
static int DraftLength(Arena work)
{
    using var scope = Temporary.Open(work);
    StrBuilder draft = StrBuilder.Create(work);
    for (int i = 0; i < 50; i++)
    {
        draft.Append(i);
        draft.Append(' ');
    }
    string? text = draft.ToArenaString(work);
    return text == null ? 0 : text.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.fs draft -->
```fsharp no-check reason="the temporary_builders SDK test builds and runs it"
let draftLength (work: Arena) =
    use scope = Temporary.Open(work)
    let mutable draft = StrBuilder.Create(work)
    for i in 0 .. 49 do
        draft.Append(i) |> ignore
        draft.Append(' ') |> ignore
    let text = draft.ToArenaString(work)
    if isNull text then 0 else text.Length
```

The numbers from 0 through 49 and the space after each take 140 characters.
Use the scratch example above when you want the finished string to outlive the draft.

See also: [Strings without a GC](../../concepts/strings.html), and the reference pages for
[`Str`](../../reference/str.html) and [`StrBuilder`](../../reference/strbuilder.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_builders` runs the C# and F# examples with a nonempty
  arena and checks that 100 calls preserve its contents and usage.
- The other excerpts come from `samples/Strings.cs`, `samples/Strings.fs`, `samples/Quiz.cs` and
  `samples/Quiz.fs`.
