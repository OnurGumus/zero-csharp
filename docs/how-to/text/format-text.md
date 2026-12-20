---
title: Format text
index: 2
---

# Format text

You're printing a table. The quantities 7, 42 and 100 should line up on
the right, and every price should show two decimal places. Before picking
a format, sketch the text you want.

```text
[    7] [3.00]
[   42] [3.14]
[  100] [3.50]
```

The brackets make spaces easy to count. In `{42,5}`, the 5 reserves at
least five places. Two digits leave three spaces on the left. In
`{3.14159:F2}`, `F2` rounds the displayed number to two decimal places.
The number you calculate with stays the same.

You can send the result straight to the screen or keep a string for later.
That choice matters in [a loop without a garbage collector](../../concepts/strings.html).

## Write to stdout: `Console.Write` and `Console.WriteLine`

`Console.WriteLine` takes a string, a format string with `{0}` holes, an interpolated string or
a plain value, as in .NET:

<!-- sample: samples/Keys.cs write -->
```csharp
Console.WriteLine("Hello, {0}!", "world");
Console.WriteLine($"[{42,5}] [{3.14159:F2}] [{true}]");
Console.Write(1.5m);
Console.Write(' ');
Console.Write(0.1f);
Console.Write(' ');
Console.WriteLine(ulong.MaxValue);
```

<div class="fs-alt"></div>

<!-- sample: samples/Keys.fs write -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
Console.WriteLine("Hello, {0}!", "world")
Console.WriteLine($"[{42,5}] [{3.14159:F2}] [{true}]")
Console.Write(1.5m)
Console.Write(' ')
Console.Write(0.1f)
Console.Write(' ')
Console.WriteLine(UInt64.MaxValue)
```

It prints:

```text
Hello, world!
[   42] [3.14] [True]
1.5 0.1 18446744073709551615
```

In C#, `Console.WriteLine($"...")` builds no string. Each hole is formatted straight into the
output buffer, so it costs no memory however often it runs. In F#, `printf` and `printfn` write
straight to the output too, and build no string. What the F# compiler makes at the call, the
format object, does stay on the heap, so in a loop that runs for hours print the pieces with
`Console.Write` ([What makes a string, and how to avoid it](#what-makes-a-string-and-how-to-avoid-it)).

- `Console.Write` leaves the line open, as for a prompt, and shows its text at once, as in .NET.
  `Console.WriteLine` writes the whole line in one go.
- `Console.Write(x)` and `Console.WriteLine(x)` without `$"..."` take a string, a span, a
  `char`, a `bool`, any number, or an `object`, whose `ToString()` allocates.
- `Console.WriteLine("{0,8:F2}", x)` works through `string.Format`, which allocates too.
- `Out`, the library class `Console` writes through (see
  [Out and In](../../concepts/glossary.html#out-and-in)), is faster for a lot of output.
  `Out.Write` keeps text without a newline until the buffer is full, until `In.ReadLine` or
  `Console.ReadKey` writes it out before reading, until `Out.Flush()`, or until the program
  ends or fails.

## Holes: values, alignment and format

A hole takes every number type, `bool`, `char`, strings and spans. After the value comes an
optional alignment, `{x,8}` or `{x,-8}`, and an optional format, `{x:F2}`, or both,
`{x,6:F1}`. To line up a table, give every column a width:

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

| Hole | Result | Why |
|---|---|---|
| `{42,5}` | `   42` | a positive width pads on the left |
| `{42,-5}` | `42   ` | a negative width pads on the right |
| `{"toolong",3}` | `toolong` | a value wider than the width isn't cut |
| `{3.5,6:F1}` | `   3.5` | alignment and format together |
| `{0.1 + 0.2}` | `0.30000000000000004` | without a format, the shortest text that reads back as the same double |
| `{0.000001}` | `1E-06` | .NET's scientific form, below 0.0001 and above 10^17 |
| `{true}` | `True` | as in .NET |

The format is one of .NET's standard formats, the same a hole, `ToString` and `string.Format`
take, with .NET's output character for character:

| Format | Means | Default precision | Example |
|---|---|---|---|
| `D`n | integers: at least n digits; the sign doesn't count | | `{7:D3}` is `007`, `{-7:D3}` is `-007` |
| `X`n, `x`n | integers: hex, upper or lower case, at least n digits; a negative value prints its two's complement at the type's width | | `{255:X}` is `FF`, `{-1:X}` is `FFFFFFFF` |
| `B`n | integers: binary | | `{5:B8}` is `00000101` |
| `F`n | n decimals | 2 | `{3.14159:F2}` is `3.14`; `{2.5:F0}` is `2`, a tie to the even digit |
| `N`n | n decimals, with thousands separators | 2 | `{1234567.891:N2}` is `1,234,567.89` |
| `E`n | scientific, n decimals | 6 | `{1234.56:E2}` is `1.23E+003` |
| `G`n | n significant digits, scientific when that's shorter | all digits | |
| `P`n | multiplied by 100, with ` %` | 2 | `{0.1234:P1}` is `12.3 %` |
| `C`n | the invariant currency sign | 2 | `¤1,234.50`, `(¤1,234.50)` |
| `R` | the shortest text that reads back as the same value | | |

## .NET's format strings: `ToString`, `string.Format` and `TryFormat`

Every number (the integers, `double`, `float`, `Half` and `decimal`) takes .NET's standard
format strings, the ones in the [table above](#holes-values-alignment-and-format). The output is
.NET's, character for character, in the current culture, which starts as the invariant one. In
these excerpts, `Is(text, expected)` is the sample's own helper; it checks that the two strings
are equal, and every check passes:

<!-- sample: samples/Formats.cs integers -->
```csharp
int count = 1234567;
Is(count.ToString("N0"), "1,234,567");
Is(count.ToString("D9"), "001234567");
Is(255.ToString("X4"), "00FF");
Is((-1).ToString("x"), "ffffffff");
Is(5.ToString("B8"), "00000101");
```

`double`, `float` and `Half` print the exact binary value, rounded to what the format asks for,
ties to the even digit. Without a format they print the shortest text that reads back, as .NET
Core 3.0 and later do:

<!-- sample: samples/Formats.cs doubles -->
```csharp
double sum = 0.1 + 0.2;
Is(sum.ToString(), "0.30000000000000004");
Is(sum.ToString("F2"), "0.30");
Is(1234.5678.ToString("N2"), "1,234.57");
Is(0.1234.ToString("P1"), "12.3 %");
Is(1234.56.ToString("E2"), "1.23E+003");
// 0.125 is exact in binary: a tie, so the even digit.
Is(0.125.ToString("F2"), "0.12");
```

`decimal` and the integers round ties away from zero, and `decimal` keeps its trailing zeros:

<!-- sample: samples/Formats.cs decimal -->
```csharp
decimal price = 2.675m;
Is(price.ToString("F2"), "2.68");
Is(1.50m.ToString(), "1.50");
Is(1234567.891m.ToString("N"), "1,234,567.89");
Is((-0.001m).ToString("F2"), "0.00");
```

`string.Format` and `StringBuilder.AppendFormat` take .NET's holes,
`{index[,alignment][:format]}`. A plain `$"..."` kept as a string compiles to `string.Format`:

<!-- sample: samples/Formats.cs format -->
```csharp
string row = string.Format("[{0,5}][{0,-5}][{1,8:F2}]", 42, 3.14159);
Is(row, "[   42][42   ][    3.14]");
double celsius = 21.456;
Is($"{celsius:F1} °C", "21.5 °C");
Is($"|{255,-6:x}|{5,6:B4}|", "|ff    |  0101|");
```

`TryFormat` writes into a span you provide and allocates nothing. It returns false, having
written nothing, when the span is too short:

<!-- sample: samples/Formats.cs tryformat -->
```csharp
Span<char> buffer = stackalloc char[16];
bool fits = 1234.5.TryFormat(buffer, out int written, "N1");
Check("TryFormat writes into the span",
    fits && buffer.Slice(0, written).SequenceEqual("1,234.5"));
Check("TryFormat that doesn't fit writes nothing",
    !long.MinValue.TryFormat(buffer.Slice(0, 8), out written, "N0")
    && written == 0);
```

Every overload takes an `IFormatProvider`:

| Provider | Gives |
|---|---|
| `CultureInfo.InvariantCulture` | the invariant culture's text |
| a built-in culture such as `CultureInfo.GetCultureInfo("de-DE")` | that language's text (see [Built-in cultures](use-cultures-and-sort-text.html#built-in-cultures)) |
| a `NumberFormatInfo` of your own | its separators, signs and patterns (see [Formats of your own](use-cultures-and-sort-text.html#formats-of-your-own)) |

A custom format such as `"0.00"` or `"#,##0"` isn't supported and throws a `FormatException`,
as does a malformed hole such as `"{0:F2"`.

Even when `int.TryFormat` writes into an existing buffer without allocating, a method
marked [`[NoAlloc]`](../memory/check-a-method-never-allocates.html#other-library-calls)
can get warning ZERO027. The SDK can't follow the call that looks up the culture's number
format.

## Round a value: `Math.Round` and `decimal.Round`

A format rounds only the text. To round the value itself, for a total or a price, use
`Math.Round` or `decimal.Round`. They take a number of places and a `MidpointRounding`:

- `ToEven`, the default (banker's rounding);
- `AwayFromZero`;
- one of the directions `ToZero`, `ToNegativeInfinity` and `ToPositiveInfinity`.

As in .NET 11, a `double` is rounded from its exact binary value. So 2.675, which a `double`
holds as 2.67499999..., rounds down. A `decimal` holds 2.675 exactly, a tie:

<!-- sample: samples/Decimals.cs rounding -->
```csharp
// 2.675 as a double is really 2.67499999999999982236431605997...
Check("double", Math.Round(2.675, 2) == 2.67);
// As a decimal it is exactly 2.675: a tie, to the even digit.
Check("decimal tie", Math.Round(2.675m, 2) == 2.68m);
Check("decimal tie, even", Math.Round(2.665m, 2) == 2.66m);
Check("away from zero",
    Math.Round(2.665m, 2, MidpointRounding.AwayFromZero) == 2.67m);
Check("down", decimal.Round(-2.341m, 2,
    MidpointRounding.ToNegativeInfinity) == -2.35m);
Check("to an integer", Math.Round(2.5m) == 2m
    && Math.Round(2.5m, MidpointRounding.AwayFromZero) == 3m);
```

<div class="fs-alt"></div>

<!-- sample: samples/Decimals.fs rounding -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// 2.675 as a double is really 2.67499999999999982236431605997...
check "double" (Math.Round(2.675, 2) = 2.67)
// As a decimal it is exactly 2.675: a tie, to the even digit.
check "decimal tie" (Math.Round(2.675M, 2) = 2.68M)
check "decimal tie, even" (Math.Round(2.665M, 2) = 2.66M)
check "away from zero"
    (Math.Round(2.665M, 2, MidpointRounding.AwayFromZero) = 2.67M)
check "down"
    (Decimal.Round(-2.341M, 2, MidpointRounding.ToNegativeInfinity) = -2.35M)
check "to an integer"
    (Math.Round 2.5M = 2M
     && Math.Round(2.5M, MidpointRounding.AwayFromZero) = 3M)
```

Converting between the two is exact as well, as in .NET. A `double` becomes the decimal nearest
its binary value (up to 28 places), and a `decimal` the nearest `double`. `Convert.ToInt32` and
the other `Convert` methods round half to even, while a cast truncates:

<!-- sample: samples/Decimals.cs conversions -->
```csharp
// A double becomes its exact value, to 28 places at most. (Not
// (decimal)1.23: the compiler converts a constant itself.)
double rate = 1.23;
Check("from double",
    (decimal)rate == 1.2299999999999999822364316060m);
Check("to double", (double)0.1m == 0.1);
Check("Convert rounds", Convert.ToInt32(2.5m) == 2
    && Convert.ToInt32(3.5m) == 4);
Check("a cast truncates", (int)3.9m == 3);
```

<div class="fs-alt"></div>

<!-- sample: samples/Decimals.fs conversions -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A double becomes its exact value, to 28 places at most.
let rate = 1.23
check "from double" (decimal rate = 1.2299999999999999822364316060M)
check "to double" (float 0.1M = 0.1)
check "Convert rounds"
    (Convert.ToInt32 2.5M = 2 && Convert.ToInt32 3.5M = 4)
check "int truncates" (int 3.9M = 3)
```

The rest of `decimal`'s members (`Clamp`, `CopySign`, `GetBits`, `IsInteger`, `ToOACurrency`
and the others) are there too, and are checked on every target.

## Write to stderr: `Console.Error`

A program's results and its complaints are different things. Someone who runs
`tool > results.txt` wants the results in the file, and a warning or an error on the screen,
where they'll see it. Standard error is the second stream for that, and `Console.Error` writes
to it, as in .NET:

<!-- sample: samples/SmallConsoleError.cs error -->
```csharp
// The program's output goes to standard output; messages about
// how it went, to standard error, which a pipe or a > leaves on
// the terminal.
Console.WriteLine("out 0: the results");
Console.Error.Write("err 0: lines skipped: ");
Console.Error.WriteLine(skipped);
```

<div class="fs-alt"></div>

<!-- sample: samples/SmallConsoleError.fs error -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The program's output goes to standard output; messages about
// how it went, to standard error, which a pipe or a > leaves on
// the terminal.
printfn "out 0: the results"
eprintfn "err 0: lines skipped: %d" skipped
```

On a terminal it prints:

```text
out 0: the results
err 0: lines skipped: 2
```

`Console.Error` is a `TextWriter`. Each `Write` and `WriteLine` goes out at once, as in .NET,
and first writes out whatever `Out` still holds. So on a terminal, where both streams end up,
the lines come out in the order the program wrote them:

```text
 Out.Write("a\n")    Out's buffer: "a\n"        terminal:
 Console.Error       Out's buffer written ───►  a
   .WriteLine("b")   then "b\n" to stderr ───►  b
```

- `Console.Error.Write` takes the same types as `Console.Write`, but `$"..."` allocates there:
  .NET's `TextWriter` has no interpolated string handler, so `$"..."` builds a string, which is
  never freed. Write the parts one at a time instead, as above.
- `Console.SetError(writer)` sends `Console.Error` somewhere else.
- `Console.Out` is a `TextWriter` for standard output, and `Console.OpenStandardError()` gives a
  `Stream` for bytes.
- On DOS and the Commodore 64, which have no standard error of their own, `Console.Error`
  writes to the screen, as `Console.WriteLine` does.

## What makes a string, and how to avoid it

In native Zero, formatting a new string on the default heap leaves it
there until exit. For output, write directly. For a calculation that
joins existing strings and reads the result's length, start with
[a temporary scope](../../concepts/strings.html#use-a-string-for-one-iteration).
The SDK can check that concatenation. It can't verify every formatting
helper inside a scope.

| Code | Makes a string? | In a loop, use instead |
|---|---|---|
| `Console.WriteLine($"...")`, `Console.Write($"...")` | no | |
| F#'s `printf` and `printfn` | no, but each call leaves its format object on the heap (and a closure per value from the fourth on) | `Console.Write`, piece by piece ([the tutorial](../../tutorial/print-questions.html) measures it) |
| `x.TryFormat(span, ...)` | no | |
| `x.ToString("F2")`, `string.Format(...)`, `Console.WriteLine("{0}", x)` | yes | `TryFormat` into a span, or `Str.Format` |
| `string s = $"..."`, numbers in `+` (`"n=" + 5`), F#'s `sprintf` | yes | `Str.Format(arena, $"n={5}")`, F#'s `arena.Sprintf` |
| `Console.Error.WriteLine($"...")` | yes | write the parts one at a time |
| `sb.Append($"...")` and `sb.Append(5)` on a `StringBuilder` | yes: the text is made as a string first, then copied in | the same calls on a `StrBuilder`, which formats straight into its arena |

The library's `$"..."` handlers format each hole as the compiler visits it, straight into
wherever the text is going: stdout, a new string in an arena, or a `StrBuilder`. The next two
sections show the last two. An [arena](../../concepts/glossary.html#arena) is a block of memory
that frees everything in it at once.

## Make a string: `Str.Format(arena, $"...")`

The quiz keeps a line for every wrong answer. The player needs all
those lines together at the end, so a scope per question would close
too soon. The sample creates an arena named `keep` before the first
question and formats each line directly into it.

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

Here `keep` is an arena that lasts until the program ends. One of the strings it keeps is
printed at the end of the quiz as `  5 + 0 = 5, not 7`.

- The result is an ordinary string laid out in arena memory, so it works anywhere a string
  does, until the arena is reset or destroyed.
- `Str.Format` returns null if the arena isn't created or is full.
- F# writes `arena.Sprintf` for `Str.Format`, with `sprintf`'s format. `sprintf` itself makes a
  string that is never freed, as `ToString` does.
- To keep the string past a scratch arena, see [Keep a string](../memory/keep-a-string.html).

## Append to a builder: `StrBuilder.Append($"...")`

A `StrBuilder` takes the place of `StringBuilder`. It collects text in its arena over several
calls, and grows as it needs to. `Append` takes `$"..."` too:

<!-- sample: samples/Strings.cs builder-append -->
```csharp
StrBuilder sb = StrBuilder.Create(s_arena, 16);
for (int i = 0; i < 200; i++)
    sb.Append($"{i},");
Check("grows past capacity: 690 chars", sb.Length == 690);
Check("contents start", sb.AsSpan().StartsWith("0,1,2,3,"));
Check("contents end", sb.AsSpan().EndsWith("198,199,"));
```

- `Append` returns false if the builder isn't created or the arena is full.
- Read the result with `sb.AsSpan()` (valid until the next `Append`), or copy it into a string
  with `sb.ToArenaString(target)`.

The text can be changed where it is, with `StringBuilder`'s names: `Replace` (of text or of a
char, optionally within a range), `Insert`, `Remove` and the indexer:

<!-- sample: samples/Strings.cs builder-edit -->
```csharp
StrBuilder text = StrBuilder.Create(s_arena);
text.Append("the cat sat on the mat");
text.Replace("at", "og");           // "the cog sog on the mog"
text.Insert(0, "Look: ");           // "Look: the cog sog on the mog"
text.Remove(10, 4);                 // "Look: the sog on the mog"
text[6] = 'T';                      // "Look: The sog on the mog"
```

They give .NET's results:

- `Replace` replaces left to right.
- An index out of range, or an empty string to replace, ends the program, as .NET throws.
- `Insert`, and a `Replace` that makes the text longer, return false if the arena is full,
  leaving the text as it was.
- The text may come from the builder itself, as in `sb.Insert(0, sb.AsSpan())`.
- A `ScratchText` has the same methods.

## Text you need only for a while

Every `Str.Format` takes memory from its arena until that arena is reset. Build text you only
need for a while in a `ScratchText` inside `Arena.Scratch`, which frees it when the callback
returns (see [scratch memory](../../concepts/glossary.html#scratch-memory)). Copy out only the
result:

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

A string you only print needs no arena at all: write it with `Console.WriteLine`.

## Smaller programs: `Hex.Of`

On a Commodore 64, holes cost space. A program whose holes are all strings and integers without
a format stays small: the library prints those itself, the same text in less code. The first
hole with a format (`{x:X4}`), or of type `double` or `decimal`, brings in .NET's formatting,
about 12 KB for integers and 14 KB more for doubles.

For hex, `Hex.Of` prints the same digits as `{x:X4}` with a loop of its own, about 1.7 KB on a
C64:

<!-- sample: samples/SmallBuilders.cs hex -->
```csharp
// Hex.Of(x, 4) prints what {x:X4} does, without .NET's
// formatting: a negative value at its type's width, .Lower for
// lower case, and an alignment as for any hole.
string? hex = Str.Format(arena,
    $"{Hex.Of(255, 4)}|{Hex.Of(-1)}|{Hex.Of((sbyte)-2)}|"
    + $"{Hex.Of(171).Lower}|{Hex.Of(10, 4),6}");
Check("Hex.Of", hex == "00FF|FFFFFFFF|FE|ab|  000A");
```

## What's not supported

- **No holes of other types.** A struct or class in a hole doesn't compile, unless it
  implements `ISpanFormattable`. Format its fields instead, or call its `ToString()`, which
  allocates.
- **No custom formats.** Without a culture or a `NumberFormatInfo` of your own, formatting is
  invariant: `.` as the decimal point, `,` between thousands. A custom format such as
  `{x:0.00}` throws a `FormatException`; use a standard one such as `{x:F2}`.
- **A hole longer than 64 characters** (`{x:F100}`) is formatted into a string of its own, which
  allocates.
- **Output is UTF-8.** `Console` encodes what you write as UTF-8, and an unpaired surrogate
  becomes U+FFFD.

See also: [Strings without a GC](../../concepts/strings.html), and the reference pages for
[`Out`](../../reference/out.html), [`Str`](../../reference/str.html) and
[`StrBuilder`](../../reference/strbuilder.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/Formats.cs` checks the format results on every target, and
  `scripts/format-check/check-formats.sh` compares the formatting with .NET's over millions of
  values.
- `samples/Decimals.cs` checks rounding, conversions and the rest of `decimal`'s members on
  every target, and `scripts/decimal-fuzz/fuzz-decimal.sh` compares them with .NET's over
  millions of values.
- `samples/Strings.cs` and `samples/Formats.cs` check the hole and format examples in the
  tables. `samples/QuizStep1.cs` pads each number with `{a,2}` so the questions line up.
- The other excerpts come from `samples/Keys.cs`, `samples/SmallConsoleError.cs`,
  `samples/Quiz.cs` and `samples/SmallBuilders.cs`.
