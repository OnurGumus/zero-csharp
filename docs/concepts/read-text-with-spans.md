---
title: Read text without making strings
index: 13
---

# Read text without making strings

A program reads lines such as `apple, 3` and needs the name and the number. In .NET you might
write `line.Split(',')` and `Trim()`, and get an array and some new strings for every line. In
[zero mode](glossary.html#zero-mode) no garbage collector frees them, so a program that reads
many lines grows and grows.

With **spans** you can take the same line apart without making anything new. This page shows how
to cut, search and split text, and how to read numbers from it.

## Take a line apart

A span is a view of characters that already exist. It stores where the text starts and how many
characters it has, and nothing else:

```text
 line:     a  p  p  l  e  ,     3
           ^-----------^  ^     ^
           fruit          comma quantity is read from here
```

<div class="lang-text" data-lang="csharp">

The type is `ReadOnlySpan<char>`, and a string turns into one by itself:

</div>

<div class="lang-text" data-lang="fsharp">

The type is `ReadOnlySpan<char>`, and `AsSpan()` makes one from a string:

</div>

```csharp no-sample
ReadOnlySpan<char> line = "apple, 3";
int comma = line.IndexOf(',');
ReadOnlySpan<char> fruit = line.Slice(0, comma);
int quantity = int.Parse(line.Slice(comma + 1));
Console.WriteLine($"{quantity} of {fruit}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
open System

let readLine (text: string) =
    let line = text.AsSpan()
    let comma = line.IndexOf(',')
    let fruit = line.Slice(0, comma)
    let quantity = Int32.Parse(line.Slice(comma + 1))
    Console.Write(quantity)
    Console.Write(" of ")
    Console.WriteLine(fruit)

readLine "apple, 3"
```

```text
3 of apple
```

- `Slice(start, length)` gives a part of the text. `Slice(start)` gives everything from there on.
  Neither copies a character.
- `int.Parse` accepts a span. The space before the `3` is no problem, as in .NET.
- The console can print a span directly.

We measured this code: it allocates nothing on the heap.

**What to watch for:** a span doesn't keep a text of its own. If the characters belong to a
buffer that you fill again for the next line, the span shows the new line. If you need the text
later, [copy it](../how-to/memory/keep-a-string.html) while it is still there. The compiler also
doesn't let you store a span in a field of a class.

## Split a line into parts

`Split` works on spans too. It describes each part as a `Range`, a start and an end in the
original text.

<div class="lang-text" data-lang="csharp">

You can go through the parts with `foreach`, and use each range to get its text:

```csharp no-sample
ReadOnlySpan<char> csv = "pear,12,crate";
foreach (Range part in csv.Split(','))
    Console.WriteLine(csv[part]);
```

```text
pear
12
crate
```

</div>

To reach the parts by number, let `Split` write the ranges into a place you made before. It
returns how many parts there are:

```csharp no-sample
Span<Range> ranges = stackalloc Range[8];
int count = csv.Split(ranges, ',');
Console.WriteLine($"{count} parts, the last is {csv[ranges[count - 1]]}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
let places: Range[] = Array.zeroCreate 8

let printFields (text: string) =
    let line = text.AsSpan()
    let count = line.Split(Span<Range>(places), ',')
    for i in 0 .. count - 1 do
        let struct (start, length) =
            places[i].GetOffsetAndLength(line.Length)
        Console.WriteLine(line.Slice(start, length))

printFields "pear,12,crate"
```

<div class="lang-text" data-lang="csharp">

```text
3 parts, the last is crate
```

`stackalloc` takes space for eight ranges from the stack, the memory for a method's local
variables, so this doesn't touch the heap either.

</div>

<div class="lang-text" data-lang="fsharp">

It prints `pear`, `12` and `crate`. The array `places` is made once, so calling `printFields`
again allocates nothing.

</div>

`Split` and `SplitAny` also take .NET's `StringSplitOptions`, for example to skip empty parts.

## Read numbers

`int.Parse`, `double.TryParse` and the other number types read a span exactly as they read a
string. They accept what .NET accepts in the invariant culture, .NET's neutral setting with a
point before the decimals.
[Turn text into numbers](../how-to/text/parse-numbers.html) has the details.

`Str.TryParse` is the library's own, stricter version for `int`, `long`, `ulong` and `double`. It
returns `false` for text with spaces around the number (call `Trim()` first) or with a separator
such as in `1,000`. `Str.TryParseHex` reads a hexadecimal number, with or without `0x` in front.

## From .NET code to span code

| .NET code that makes new strings | Span code that doesn't |
|---|---|
| `s.Substring(i, n)` | `s.AsSpan(i, n)` |
| `s.Trim()` | `s.AsSpan().Trim()` |
| `foreach (string p in s.Split(','))` | `foreach (Range r in s.AsSpan().Split(','))`, then `s.AsSpan()[r]` |
| `string[] parts = s.Split(',')` | `s.AsSpan().Split(ranges, ',')`, with `Span<Range> ranges = stackalloc Range[8]` |
| `s.ToUpperInvariant()` | `s.AsSpan().ToUpperInvariant(buffer)` ([Change case into a buffer](compare-text.html#change-case-without-a-new-string)) |
| `s.Replace('-', '+')` | `chars.Replace('-', '+')`, which changes a `Span<char>` where it is, or writes to another span |

## Everything a span of text can do

These have the names and results of .NET's `System.MemoryExtensions`:

| For | Members |
|---|---|
| comparing | `SequenceEqual`, `SequenceCompareTo`, `StartsWith`, `EndsWith`, `CommonPrefixLength` |
| searching | `IndexOf`, `LastIndexOf`, `Contains`, `Count` |
| searching for any of several | `IndexOfAny`, `IndexOfAnyExcept`, `IndexOfAnyInRange`, and their `LastIndexOf…` and `Contains…` forms |
| trimming | `Trim`, `TrimStart`, `TrimEnd`, with whitespace or with given characters |
| reading in pieces | `Split`, `SplitAny`, `EnumerateLines`, `EnumerateRunes` |
| other | `Replace`, `IsWhiteSpace` |

The searches work for other types as well: a `ReadOnlySpan<int>` has `Contains(7)`.

Any method that takes a span also takes a string, and a null string counts as an empty one. F#
makes this conversion too when it calls a method.

To read the bytes of a span as another type, `MemoryMarshal` has .NET's `Cast`, `AsBytes`,
`Read`, `Write`, `TryRead`, `TryWrite` and `AsRef`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The span operations are in `lib/Str.cs` and `lib/SpanSearch.cs` (the `…Any…` searches, `Count`,
`Replace`, `EnumerateLines` and the others). A string converts to a span because the library
defines `AsSpan(string)`, which switches on C# 14's conversion from `string` to
`ReadOnlySpan<char>`.
