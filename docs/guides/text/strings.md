---
title: Strings without a GC
index: 1
---

# Strings without a GC

`string` works here as it does in .NET. You can join strings with `+`, split them, trim them and
use `$"..."`. One thing is different. In .NET the garbage collector frees a string you no longer
need. In [zero mode](../../reference/glossary.html#zero-mode) nothing does, so a new string normally keeps its
memory until the program ends.

For a few strings that doesn't matter. In a loop that runs for a long time, it does:

```csharp no-sample
for (int i = 0; i < 1_000_000; i++)
{
    string line = "n=" + i;   // a new string each time, never freed
    Console.WriteLine(line);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
for i in 0 .. 999_999 do
    let line = "n=" + string i   // a new string each time, never freed
    Console.WriteLine(line)
```

This page shows which operations make a new string, and four ways to avoid keeping strings you
don't need. Which one fits depends on what you do with the text:

| What you do with the text | Use |
|---|---|
| Print it once | [`Console.WriteLine($"...")` in C#, `Console.Write` in F#](#write-to-the-console-without-a-string) |
| Look at a part of a text you already have | [A span](#look-at-text-without-copying-it) |
| Work with strings for a moment, in a loop | [A temporary scope](#use-a-string-for-one-iteration) |
| Return one finished string | [`Temporary.Run` in C# or `temporary { ... }` in F#](../../memory/temporary/temporary-scopes.html#keep-a-receipt) |
| Keep many strings, and free them all together | [An arena](#strings-in-an-arena) |

<a id="what-allocates"></a>

## Which operations make a new string

To **allocate** is to take memory for something new. This table shows which string operations
allocate:

| Code | Allocates? | Where the new string goes |
|---|---|---|
| `==`, `Length`, `s[i]`, `IndexOf`, `StartsWith`, `Contains`, `switch` on a string | no | |
| `s.AsSpan(i, n)`, `s.AsSpan().Trim()`, `Split` on a span | no | it is a view of `s` |
| `Console.WriteLine($"...")` | no | straight to the output |
| a call that changes nothing, such as `"hi".Trim()` | no | it returns the same string |
| `a + b`, `$"..."` stored in a `string`, `string.Format`, `ToString("F2")`, `Substring`, `Split`, `Trim`, `Replace`, `ToUpper` | when they create text | the open scope, or the heap if there is none |

The **heap** is the memory where `new` puts objects, and what is there stays until the program
ends. F#'s `sprintf` and `$"..."` also make strings.

<a id="console-formatting-straight-to-stdout"></a>

## Write to the console without a string

In C#, give the `$"..."` directly to `Console.WriteLine`. The library then writes each piece
into the console's output, one after the other, and never builds the whole string. If you store
the text in a `string` variable first, the string is built, although the screen looks the same.

F#'s `printfn` makes no string either, but each call with a value leaves a small object on the
heap (88 bytes for `printfn "n=%d" i`, measured on a Mac with SDK 0.27.0). That is fine for a
report like the one below. In a loop that runs for a long time, use `Console.Write` for each piece
instead, which leaves nothing. [What printf leaves
behind](../../fsharp/fsharp-memory.html#what-printf-leaves-behind) has the details.

<!-- sample: samples/Strings.cs table -->
```csharp
Console.WriteLine($"{"item",-8}|{"qty",5}|{"price",9}");
Console.WriteLine($"{"apple",-8}|{3,5}|{1.25,9:F2}");
Console.WriteLine($"{"melon",-8}|{12,5}|{0.5,9:F2}");
```

<div class="fs-alt"></div>

<!-- sample: samples/Strings.fs table -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
printfn "%-8s|%5s|%9s" "item" "qty" "price"
printfn "%-8s|%5d|%9.2f" "apple" 3 1.25
printfn "%-8s|%5d|%9.2f" "melon" 12 0.5
```

Both print:

```text
item    |  qty|    price
apple   |    3|     1.25
melon   |   12|     0.50
```

In `{1.25,9:F2}`, `9` is the width of the column and `F2` is .NET's format for two decimals. A
negative width puts the text on the left. In F#, `%-8s` and `%9.2f` say the same. You can put
numbers, `bool`, `char`, strings and spans in the braces.
[Format text](format-text.html) has all the formats.

## Look at text without copying it

Often you need only a part of a string: the number after the comma, or a line without its spaces.
`Substring` and `Trim` make a new string for that. A **span** doesn't. A `ReadOnlySpan<char>`
says "start at this character, and take this many" of a text that already exists:

```text
 string:   a  p  p  l  e  ,     3
           ^-----------^        ^
           span: apple          span: 3
```

`s.AsSpan(i, n)` takes the place of `s.Substring(i, n)`, and `s.AsSpan().Trim()` takes the place
of `s.Trim()`. A span is good for searching, comparing, printing and reading numbers.
[Read text without making strings](read-text-with-spans.html) shows how to take a line of input
apart this way.

<a id="run-ordinary-string-code-in-an-object-scope"></a>
<a id="use-a-string-for-one-iteration"></a>

## Use strings for a moment: a temporary scope

Sometimes you do need real strings, but only for a moment. A **temporary scope** is a block of
code whose new objects are freed together when the block ends. One line opens it:
`Temporary.Open()`.

In this example, a label printer has room for ten characters. The program looks for labels that
are too long. A label is the name of a fruit, a comma, a space and a quantity. To try it, put
this in `Program.cs` or `Program.fs` of a [Zero SDK project](../../get-started/install-with-dotnet.html)
(SDK 0.27.0 or later) and run `dotnet run`:

<!-- sample: sdk/test/fixtures/temporarydocs/Labels.cs file -->
```csharp
using System;

static int LabelLength(string fruit, string quantity)
{
    using var scope = Temporary.Open();
    string label = fruit + ", " + quantity;
    return label.Length;
}

static void CheckLabel(string fruit, string quantity)
{
    int width = LabelLength(fruit, quantity);
    if (width > 10)
        Console.WriteLine($"{fruit} needs {width} columns");
}

CheckLabel("apple", "3");
CheckLabel("pineapple", "12");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Labels.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let labelLength (fruit: string) (quantity: string) =
    use scope = Temporary.Open()
    let label = fruit + ", " + quantity
    label.Length

let checkLabel fruit quantity =
    let width = labelLength fruit quantity
    if width > 10 then
        printfn "%s needs %d columns" fruit width

checkLabel "apple" "3"
checkLabel "pineapple" "12"
```

```text
pineapple needs 13 columns
```

`apple, 3` has eight characters, so it fits. `pineapple, 12` has thirteen.

`label` is a new string, and it goes into the scope. When the function returns, the scope closes
and the string's memory is free again for the next call. The function returns only the length,
which is a number, so nothing points at the string any more. The SDK checks this while it
builds: if you try to return `label` itself, you get error `ZERO035`.

To get the finished string out, use the form that copies it for you:
[`Temporary.Run` or `temporary { ... }`](../../memory/temporary/temporary-scopes.html#keep-a-receipt).

### Print an order before the scope closes

The same works for longer text code. Here a supplier sends one order per line, such as
`  apple, 3 `, and we want to print `APPLE: 3`. That takes an array and several strings, and all
of them are finished once the line is printed.

This example needs an SDK newer than 0.27.0, because the check for `Trim`, `Split`, `ToUpper` and
console output inside a scope was added after it.

<!-- sample: sdk/test/fixtures/temporarydocs/PrintOrder.cs file -->
```csharp
using System;

static void PrintOrder(string input)
{
    using var scope = Temporary.Open();
    string[] fields = input.Trim(' ', '\t').Split(',');
    Console.WriteLine($"{fields[0].ToUpper()}: {fields[1].Trim()}");
}

PrintOrder("  apple, 3 ");
PrintOrder("\tpear, 12 ");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/PrintOrder.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let printOrder (input: string) =
    use scope = Temporary.Open()
    let fields = input.Trim(' ', '\t').Split(',')
    Console.Write(fields[0].ToUpper())
    Console.Write(": ")
    Console.WriteLine(fields[1].Trim())

printOrder "  apple, 3 "
printOrder "\tpear, 12 "
```

```text
APPLE: 3
PEAR: 12
```

`Trim(' ', '\t')` removes spaces and tabs from both ends of the line, `Split(',')` cuts it at the
comma, and the last `Trim()` removes the space after the comma. The console has finished with the
text before the scope closes, so nothing is used too late.

C# gives the parts to the console with `$"..."`. F# uses three calls instead, because its `$"..."`
would make a string first.

[Process text inside a scope](../../memory/temporary/temporary-scopes.html#process-text-inside-a-scope)
lists which string and console calls the check accepts.

<a id="which-one"></a>
<a id="build-the-string-in-an-arena"></a>

## Strings in an arena

A temporary scope ends with its block. If you want to collect many strings and free them later,
all at once, put them in an **arena**. An arena is a piece of memory that you create, fill and
empty yourself ([Memory without a GC](../../memory/index.html#an-arena) introduces it).

`Str.Format(arena, $"...")` builds a string in the arena. In F#, use `arena.Sprintf`. This program
makes the labels for three boxes, prints them all, and then frees them together:

```csharp no-sample
Arena batch = Arena.Create(4096);
var labels = RefList<string>.Create(batch);
for (int box = 1; box <= 3; box++)
    labels.Add(Str.Format(batch, $"Box {box} of 3")!);

foreach (string label in labels)
    Console.WriteLine(label);
unsafe { batch.Reset(); } // SAFETY: no label is used after this.
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
let batch = Arena.Create(4096un)

[<Safety "no label is used after the Reset">]
let printLabels () =
    let labels = RefList<string>.Create(batch)
    for box in 1 .. 3 do
        labels.Add(batch.Sprintf "Box %d of 3" box) |> ignore
    for label in labels do
        Console.WriteLine(label)
    batch.Reset()

printLabels ()
```

```text
Box 1 of 3
Box 2 of 3
Box 3 of 3
```

`RefList<string>` is a list for strings that keeps its own memory in the arena too. The one rule
to remember is: **a string in an arena lives exactly as long as the arena's data**. After
`Reset()` you must not use it, and that is why the call is marked `unsafe`.

Two more ways to make a string in an arena:

- `Str.Concat(arena, a, b)` joins two texts.
- `Str.ToArenaString(arena, text)` copies a string or a span.

`Str.Format`, `Str.Concat` and `Str.ToArenaString` return null when the arena has no memory left.
In the example, the `!` tells the compiler that we don't expect that.

### Build a text in pieces

.NET's `StringBuilder` works here. `StrBuilder` is the library's own version, which keeps the
text in an arena:

```csharp no-sample
StrBuilder row = StrBuilder.Create(batch);
for (int seat = 1; seat <= 5; seat++)
    row.Append($"{seat} ");
row.Replace("3", "-");
Console.WriteLine(row.AsSpan());   // 1 2 - 4 5
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
let row = StrBuilder.Create(batch)
for seat in 1 .. 5 do
    row.Append(seat) |> ignore
    row.Append(' ') |> ignore
row.Replace("3", "-") |> ignore
Console.WriteLine(row.AsSpan())   // 1 2 - 4 5
```

Like the labels above, the text stays in `batch` until you call `batch.Reset()`. In a loop, do that
at the end of each round.

It also has `Insert` and `Remove`. `row.ToArenaString()` makes a string from the text. If you
write `var copy = row`, both names mean the same text, because a `StrBuilder` is only a
[handle](../../reference/glossary.html#handle), a small struct that points at it.
[Build a string](build-strings.html) shows more.

<a id="keeping-a-string-past-its-arena"></a>

### Keep one string longer than its arena

Build the string in an arena that lives long enough, or copy it there before you empty the first
one: `Str.ToArenaString(keep, s)`.

Be careful with collections. Adding a string to a `RefList<string>`, or as a value to a
`RefDict`, stores only a reference to it, so the string itself must live as long as the
collection uses it. `StrDict` is the exception: it copies each new key into its own arena.
[Keep a string](keep-a-string.html) goes through these cases with code.

<a id="what-string-has"></a>
<a id="new-strings"></a>

## What string can do here

The library's `string` has the members .NET code uses most, with .NET 11's results:

| For | Members |
|---|---|
| basics | `Length`, `s[i]`, `==`, `!=`, `+`, `Equals`, `string.Empty`, `IsNullOrEmpty`, `IsNullOrWhiteSpace`, `switch` on strings |
| searching, for a `char`, a `string` or a `Rune` | `Contains`, `StartsWith`, `EndsWith`, `IndexOf`, `LastIndexOf`, `IndexOfAny`, `LastIndexOfAny` |
| copying characters out | `CopyTo`, `TryCopyTo`, `ToCharArray` |
| making a new string | `Trim`, `TrimStart`, `TrimEnd`, `Split`, `Replace`, `ReplaceLineEndings`, `Insert`, `Remove`, `PadLeft`, `PadRight`, `Join`, `Concat`, `string.Format` |
| upper and lower case, comparing | see [Change case and compare text](compare-text.html#change-case-and-compare-text) |

The [Str reference](../../reference/library/str.html) has a full table of .NET calls and what to use here.

<a id="characters-and-encodings"></a>
<a id="cultures"></a>

Three related subjects have their own pages: [upper and lower case, and
comparing](compare-text.html#change-case-and-compare-text), [characters and encodings such as
UTF-8](compare-text.html#characters-and-encodings), and [the number formats and sort order of a
language](use-cultures-and-sort-text.html#format-numbers-and-dates-for-a-culture).

## Find the calls that allocate

You don't have to know the table above by heart. Mark a method with `[NoAlloc]`
(`[<NoAlloc>]` in F#), and the build warns about every call in it that may allocate.

It warns even if a call allocates only sometimes. `string.Trim()` gets a warning, because it makes
a new string when there is something to remove. `s.StartsWith("ab")` gets one too, because it
follows the current culture, and the check can't see through that. `s.AsSpan().Trim()` and
`s.AsSpan().StartsWith("ab")` pass.
[Check a method at build time](../../memory/checks/check-a-method-never-allocates.html#other-library-calls)
shows how to use it.

## Limits

A `StrBuilder` holds at most `int.MaxValue / 2` characters, about a billion. If you ask for a
larger size at the start, you get a builder whose `IsCreated` is `false`, and it takes nothing
from the arena.

## How it works

You don't need this part to use strings.

- A string in memory is a pointer to its type, its length, the characters and a zero at the end.
  `Str.Format` writes exactly that into the arena. So a string in an arena is a normal `string`,
  and you can pass it to any code that takes one.
- `Str.Format` writes into a `StrBuilder` whose memory already has this layout. At the end it
  becomes the string without another copy.
- A `StrBuilder` that is the newest thing in its arena grows where it is. Otherwise it moves to a
  bigger place.
- `Console.WriteLine($"...")` collects its output in a buffer, turns it into UTF-8 (the usual
  encoding for text files and terminals), and hands each line to the system in one call.
  `Console.Write` also shows its text at once, as in .NET.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `lib/Str.cs`, `lib/StrBuilder.cs` and `lib/Console.cs` add to the core library's `string`.
  `lib/Str.cs` has the span operations and `Str.Format`. `lib/Out.cs` is the buffered console
  writer.
- The table example comes from `samples/Strings.cs` and `samples/Strings.fs`. The label programs
  are `Labels` and `PrintOrder` in `sdk/test/fixtures/temporarydocs/`.
