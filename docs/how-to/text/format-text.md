---
title: Format text
index: 2
---

# Format text

Every program turns numbers into text: a total with two decimals, a table whose columns line up, a
log line with a time in it. In .NET you write `$"{total:F2}"`, `x.ToString("N0")` or
`string.Format`, and all of them work here, with .NET's format strings and .NET's output. Each makes a
new string, and with no garbage collector nothing frees it: it stays until the program ends, or, if
an [object scope](../../concepts/memory.html#ordinary-objects-in-an-arena) is open, until its arena
is reset. That is fine for a line printed once, and a leak in a loop that runs for hours.

`lib/` avoids the string where it can. It takes `$"..."` through its own interpolated string
handlers, and each hole is formatted as the compiler visits it, straight into wherever the text is
going: stdout, a new string in an arena, or a `StrBuilder`:

| In .NET | Here |
|---|---|
| `Console.WriteLine($"...")` builds a string, then writes it | writes each part into the output buffer: no string at all |
| `sb.Append($"...")` on a `StringBuilder` | the same on a `StrBuilder`, in an arena; `StringBuilder` works too |
| `string s = $"..."` | works and allocates; `Str.Format(arena, $"...")` puts the string in an arena you can reset |

This guide shows the three destinations, the formats a hole accepts, and
[.NET's format strings](#nets-format-strings-tostring-string.format-and-tryformat) for when a string
is what you need.

## Write to stdout: `Console.Write` and `Console.WriteLine`

`Console.WriteLine($"...")` writes the text and a newline into the output buffer, and no string is
built:

<!-- sample: samples/QuizStep2.cs ask -->
```csharp
// Console.Write shows the prompt at once, before the program
// waits for the answer.
Console.Write($"Q{i}: {a} + {b} = ");
int length = In.ReadLine(buffer);
if (length < 0)
{
    Console.WriteLine();
    Console.WriteLine("(end of input)");
    break;
}
asked++;
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep2.fs ask -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The answer to one question, or None at the end of the input.
let ask i a b =
    // printf shows the prompt at once, before the program waits.
    printf "Q%d: %d + %d = " i a b
    let length = In.ReadLine(Span<char>(buffer))
    if length < 0 then
        printfn ""
        printfn "(end of input)"
        None
    else
        Some(min length buffer.Length)
```

In F#, `printf` and `printfn` write straight to the output in the same way.

`Console.Write` leaves the line open, as for a prompt, and shows its text at once, as in .NET.
`Console.WriteLine` writes the whole line in one go. `Out`, the class `Console` writes through, is the
faster one for a lot of output: `Out.Write` keeps text without a newline until the buffer is full, until
`In.ReadLine` or `Console.ReadKey` writes it out before reading, until `Out.Flush()`, or until the
program ends or fails.

`Console.Write(x)` and `Console.WriteLine(x)` without `$"..."` take a string, a span, a `char`, a
`bool`, any number, or an `object`, whose `ToString()` allocates. `Console.WriteLine("{0,8:F2}", x)`
works, through `string.Format`, which allocates too.

## Write to stderr: `Console.Error`

A program's results and its complaints are different things. Someone who runs
`tool > results.txt` wants the results in the file, and a warning or an error
on the screen, where they'll see it. Standard error is the second stream for
that, and `Console.Error` writes to it, as in .NET:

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

`Console.Error` is a `TextWriter`. Each `Write` and `WriteLine` goes out at once, as in .NET, and
first writes out whatever `Out` still holds. So on a terminal, where both streams end up, the lines
come out in the order the program wrote them:

```text
 Out.Write("a\n")    Out's buffer: "a\n"        terminal:
 Console.Error       Out's buffer written ───►  a
   .WriteLine("b")   then "b\n" to stderr ───►  b
```

`Console.Error.Write` takes the same types as `Console.Write`, but not `$"..."` without an
allocation: .NET's `TextWriter` has no interpolated string handler, so `$"..."` builds a string,
which is never freed. Write the parts one at a time instead, as above. `Console.SetError(writer)` sends
`Console.Error` somewhere else, `Console.Out` is a `TextWriter` for standard output, and
`Console.OpenStandardError()` gives a `Stream` for bytes.

On DOS and the Commodore 64, which have no standard error of their own, `Console.Error` writes to the
screen, as `Console.WriteLine` does.

## Make a string: `Str.Format(arena, $"...")`

When you need a real `string` (to store, to pass on, to use as a key), format it into an arena:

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

F# writes `arena.Sprintf` for `Str.Format`, with `sprintf`'s format: `sprintf` itself makes a string
that is never freed, as `ToString` does.

The result is an ordinary string laid out in arena memory, so it works anywhere a string does, until
the arena is reset or destroyed. `Str.Format` returns null if the arena isn't created or is full. To
keep the string past a scratch arena, see [Keep a string](../memory/keep-a-string.html).

## Append to a builder: `StrBuilder.Append($"...")`

A `StrBuilder` collects text in its arena over several calls. `Append` takes `$"..."` too, and returns
false if the builder isn't created or the arena is full:

```csharp no-sample
sb.Append($"{count} items, {price:F2} each");
```

Read the result with `sb.AsSpan()` (valid until the next `Append`), or copy it into a string with
`sb.ToArenaString(target)`.

The text can be changed where it is, with `StringBuilder`'s names: `Replace` (of text or of a char,
optionally within a range), `Insert`, `Remove` and the indexer:

<!-- sample: samples/Strings.cs builder-edit -->
```csharp
StrBuilder text = StrBuilder.Create(s_arena);
text.Append("the cat sat on the mat");
text.Replace("at", "og");           // "the cog sog on the mog"
text.Insert(0, "Look: ");           // "Look: the cog sog on the mog"
text.Remove(10, 4);                 // "Look: the sog on the mog"
text[6] = 'T';                      // "Look: The sog on the mog"
```

They give .NET's results. `Replace` replaces left to right, and an index out of range or an empty
string to replace ends the program, as .NET throws. `Insert`, and a `Replace` that makes the text
longer, return false if the arena is full, leaving the text as it was. The text may come from the
builder itself, as in `sb.Insert(0, sb.AsSpan())`. A `ScratchText` has the same methods.

## Holes: values, alignment and format

A hole takes every number type, `bool`, `char`, strings and spans. After the value comes an optional
alignment, `{x,8}` or `{x,-8}`, and an optional format, `{x:F2}`, or both, `{x,6:F1}`:

| Hole | Result | Why |
|---|---|---|
| `{42,5}` | `   42` | a positive width pads on the left |
| `{42,-5}` | `42   ` | a negative width pads on the right |
| `{"toolong",3}` | `toolong` | a value wider than the width isn't cut |
| `{3.5,6:F1}` | `   3.5` | alignment and format together |
| `{0.1 + 0.2}` | `0.30000000000000004` | without a format, the shortest text that reads back as the same double |
| `{0.000001}` | `1E-06` | .NET's scientific form, below 0.0001 and above 10^17 |
| `{true}` | `True` | as in .NET |

The format is one of .NET's standard formats, the same a hole, `ToString` and `string.Format` take,
with .NET's output character for character. The examples are checked by `samples/Strings.cs` and
`samples/Formats.cs`:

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

On a Commodore 64, holes cost space. A program whose holes are all strings and integers without a
format stays small: lib prints those itself, the same text in less code. The first hole with a format
(`{x:X4}`), or of type `double` or `decimal`, brings in .NET's formatting, about 12 KB for integers
and 14 KB more for doubles. For hex, `Hex.Of` prints the same digits with a loop of its own, about
1.7 KB on a C64:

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

To line up a table, give every column a width. `samples/QuizStep1.cs` pads each number with `{a,2}` so
the questions line up, and `samples/Strings.cs` prints its table with
`{"apple",-8}|{3,5}|{1.25,9:F2}`.

## .NET's format strings: `ToString`, `string.Format` and `TryFormat`

Every number (the integers, `double`, `float`, `Half` and `decimal`) takes .NET's standard format
strings, with .NET's output character for character, in the current culture, which starts as the
invariant one. In these excerpts from `samples/Formats.cs`, `Is(text, expected)` checks that the two
strings are equal:

<!-- sample: samples/Formats.cs integers -->
```csharp
int count = 1234567;
Is(count.ToString("N0"), "1,234,567");
Is(count.ToString("D9"), "001234567");
Is(255.ToString("X4"), "00FF");
Is((-1).ToString("x"), "ffffffff");
Is(5.ToString("B8"), "00000101");
```

The formats are the ones in the [table above](#holes-values-alignment-and-format).

`double`, `float` and `Half` print the exact binary value, rounded to what the format asks for, ties to
the even digit. Without a format they print the shortest text that reads back, as .NET Core 3.0 and
later do:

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

`string.Format` and `StringBuilder.AppendFormat` take .NET's holes, `{index[,alignment][:format]}`, and
a plain `$"..."` kept as a string compiles to `string.Format`:

<!-- sample: samples/Formats.cs format -->
```csharp
string row = string.Format("[{0,5}][{0,-5}][{1,8:F2}]", 42, 3.14159);
Is(row, "[   42][42   ][    3.14]");
double celsius = 21.456;
Is($"{celsius:F1} °C", "21.5 °C");
Is($"|{255,-6:x}|{5,6:B4}|", "|ff    |  0101|");
```

`TryFormat` writes into a span you provide and allocates nothing. It returns false, having written
nothing, when the span is too short:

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

Every overload takes an `IFormatProvider`: `CultureInfo.InvariantCulture` gives the invariant
culture's text, a built-in culture such as `CultureInfo.GetCultureInfo("de-DE")` gives that
language's (see [Built-in cultures](use-cultures-and-sort-text.html#built-in-cultures)), and a
`NumberFormatInfo` of your own gives its separators, signs and patterns (see
[Formats of your own](use-cultures-and-sort-text.html#formats-of-your-own)). A custom format such
as `"0.00"` or `"#,##0"` isn't supported and throws a `FormatException`, as does a
malformed hole such as `"{0:F2"`. `samples/Formats.cs` checks these results on every target, and
`scripts/format-check/check-formats.sh` compares the formatting with .NET's over millions of values.

Even when `int.TryFormat` writes into an existing buffer without allocating, a method
marked [`[NoAlloc]`](../memory/check-a-method-never-allocates.html#other-library-calls)
can get warning ZERO027. The SDK can't follow the call that looks up the culture's number
format.

## Round a value: `Math.Round` and `decimal.Round`

A format rounds only the text; to round the value itself, for a total or a price, use `Math.Round`
or `decimal.Round`. They take a number of places and a `MidpointRounding`: `ToEven` (the default,
banker's rounding), `AwayFromZero`, or one of the directions `ToZero`, `ToNegativeInfinity` and
`ToPositiveInfinity`. As in .NET 11, a `double` is rounded from its exact binary value, so 2.675,
which a `double` holds as 2.67499999..., rounds down. A `decimal` holds 2.675 exactly, a tie:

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

Converting between the two is exact as well, as in .NET: a `double` becomes the decimal nearest
its binary value (up to 28 places), and a `decimal` the nearest `double`. `Convert.ToInt32` and the
other `Convert` methods round half to even, while a cast truncates:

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

`samples/Decimals.cs` checks these and the rest of `decimal`'s members (`Clamp`, `CopySign`,
`GetBits`, `IsInteger`, `ToOACurrency` and the others) on every target, and
`scripts/decimal-fuzz/fuzz-decimal.sh` compares them with .NET's over millions of values.

## What's not supported

- **No holes of other types.** A struct or class in a hole doesn't compile, unless it implements
  `ISpanFormattable`. Format its fields instead, or call its `ToString()`, which allocates.
- **No custom formats.** Without a culture or a `NumberFormatInfo` of your own, formatting is
  invariant: `.` as the decimal point, `,` between
  thousands. A custom format such as `{x:0.00}` throws a `FormatException`; use a
  standard one such as `{x:F2}`.
- **`ToString`, `string.Format`, plain `$"..."` and numbers in `+`** (`"n=" + 5`) work, but
  allocate a string each time, with calloc, never freed, or in the arena of an open
  [object scope](../../concepts/memory.html#ordinary-objects-in-an-arena). In a loop, use
  `Str.Format(arena, $"n={5}")`, or `TryFormat` into a span.
- **A hole longer than 64 characters** (`{x:F100}`) is formatted into a string of its own, which
  allocates.

## Watch out for

- **Temporary strings belong in scratch memory.** Every `Str.Format` takes memory from its arena until
  that arena is reset. Build text you only need for a while in a `ScratchText` inside `Arena.Scratch`,
  which frees it when the callback returns. A string you only print needs no arena at all: write it
  with `Console.WriteLine`.
- **Output is UTF-8.** `Console` encodes what you write as UTF-8, and an unpaired surrogate becomes U+FFFD.

See also: [Strings without a garbage collector](../../concepts/strings.html), and the reference pages for
[`Out`](../../reference/out.html), [`Str`](../../reference/str.html) and
[`StrBuilder`](../../reference/strbuilder.html).
