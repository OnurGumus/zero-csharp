---
title: Format text
index: 7
---

# Format text

You want to print a receipt with prices that show two decimals and line up in a column. This page
shows how to write numbers and other values as text, and how to control the width and the number of
decimals. The code is what you would write for .NET, and it gives the same text.

## Print a line with values in it

Put `$` before a string, and you can write values inside `{ }`. This is called an interpolated
string, and each `{ }` is a **hole**. You can also use numbered holes such as `{0}`.
These can create strings while printing. If the function runs often, open a
[temporary scope](../../memory/temporary/temporary-scopes-newer.html) for each call.

**The scoped formatting examples need a native SDK build newer than 0.27.0.**

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.cs write -->
```csharp
static void PrintValues()
{
    using var scope = Temporary.Open();
    Console.WriteLine("Hello, {0}!", "world");
    Console.WriteLine($"[{42,5}] [{3.14159:F2}] [{true}]");
    Console.Write(1.5m);
    Console.Write(' ');
    Console.Write(0.1f);
    Console.Write(' ');
    Console.WriteLine(ulong.MaxValue);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.fs write -->
```fsharp no-check reason="the temporary_builders SDK test builds and runs it"
let printValues () =
    use scope = Temporary.Open()
    Console.WriteLine("Hello, {0}!", "world")
    Console.WriteLine($"[{42,5}] [{3.14159:F2}] [{true}]")
    Console.Write(1.5m)
    Console.Write(' ')
    Console.Write(0.1f)
    Console.Write(' ')
    Console.WriteLine(UInt64.MaxValue)
```

Call `PrintValues()` in C# or `printValues ()` in F#.

```text
Hello, world!
[   42] [3.14] [True]
1.5 0.1 18446744073709551615
```

The scope frees the arguments array and the text made for the first line.
For the second line, C# writes directly to the console. F# makes intermediate
strings that are freed at the end of the call.

Look at the second line of the output. The brackets are there only to make the spaces visible.

- `{42,5}` writes 42 in a space that is 5 characters wide. 42 has two digits, so three spaces come
  before it. The number after the comma is the **width**.
- `{3.14159:F2}` writes the number with two decimals. The part after the colon is the **format**.
- `{true}` has neither, so it writes the value in the usual way.

A format changes only the text. The number in your program stays `3.14159`. To change the number
itself, [round it](parse-numbers.html#round-numbers).

`Console.WriteLine` ends the line. `Console.Write` doesn't, so the next output continues on the same
line. Both also take a plain value, such as `1.5m`, and the older style with `{0}` in the first line.

## Line up a table

Give every column a width. A positive width puts the spaces before the value, which is what you want
for numbers. A negative width puts them after it, which is what you want for names:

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

```text
item    |  qty|    price
apple   |    3|     1.25
melon   |   12|     0.50
```

F#'s `printfn` has its own notation for the same thing. `%-8s` is a string in 8 characters with the
spaces after it, and `%9.2f` is a number in 9 characters with two decimals.

Some more examples:

| You write | You get | Why |
|---|---|---|
| `{42,5}` | `   42` | a positive width puts spaces before the value |
| `{42,-5}` | `42   ` | a negative width puts them after it |
| `{"toolong",3}` | `toolong` | a value that is wider than the width isn't cut |
| `{3.5,6:F1}` | `   3.5` | width and format together: first the comma, then the colon |
| `{0.1 + 0.2}` | `0.30000000000000004` | without a format, a `double` shows enough digits to read the same value back |
| `{0.000001}` | `1E-06` | a `double` below 0.0001, or from 10^17 up, is written with an exponent |
| `{true}` | `True` | as in .NET |

### Print from a function that runs often

A program in [zero mode](../../reference/glossary.html#zero-mode) has no garbage collector. A string that you
create stays in memory until the program ends. So a function that prints a row a thousand times must not leave
strings behind:

```csharp no-sample
using System;

PrintRow("apple", 3, 1.25);
PrintRow("melon", 12, 0.5);

static void PrintRow(string item, int count, double price)
{
    Console.WriteLine($"{item,-8}|{count,5}|{price,9:F2}");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

[<Safety "nothing made in the scope is used after it">]
let printRow (work: Arena) (item: string) (count: int) (price: float) =
    arena work {
        printfn "%-8s|%5d|%9.2f" item count price
    }

let work = Arena.Create(4096un) // once, not in the function
printRow work "apple" 3 1.25
printRow work "melon" 12 0.5
```

```text
apple   |    3|     1.25
melon   |   12|     0.50
```

<div class="lang-text" data-lang="csharp">

This needs nothing special. `Console.WriteLine($"...")` writes each value directly to the output, and 100 calls
leave nothing in memory. But don't store the row first: with `string row = $"..."` and
`Console.WriteLine(row)`, each call would leave about 340 bytes.

</div>

<div class="lang-text" data-lang="fsharp">

`printfn` makes no string for the row, but it leaves a small object, 88 bytes in each call. In `arena work { }`,
that object goes into an [arena](../../reference/glossary.html#arena), a block of memory that you made before, and
is freed at the closing brace. So 100 calls leave nothing. (With SDK 0.29.0 or later, a
[temporary scope](../../memory/temporary/temporary-scopes-newer.html#read-a-line-and-print-the-answer) does the same without an
arena. Earlier versions refuse `printfn` there with error `ZERO036`.)

Calls that use the same arena must run one after another. Give each thread, and each task or fiber that
can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

</div>

<a id="holes-values-alignment-and-format"></a>

## Choose a format

A format is a letter, often followed by a number. These are .NET's **standard formats**:

| Format | Meaning | Without a number | Example |
|---|---|---|---|
| `F`n | n decimals | 2 | `{3.14159:F2}` is `3.14` |
| `N`n | n decimals, with thousands separators | 2 | `{1234567.891:N2}` is `1,234,567.89` |
| `D`n | a whole number with at least n digits; the sign doesn't count | | `{7:D3}` is `007`, `{-7:D3}` is `-007` |
| `P`n | a percentage: multiplied by 100, with ` %` after it | 2 | `{0.1234:P1}` is `12.3 %` |
| `C`n | money, with the culture's currency sign | 2 | `¤1,234.50`; negative: `(¤1,234.50)` |
| `X`n, `x`n | a whole number in hexadecimal, with upper-case or lower-case letters, at least n digits | | `{255:X}` is `FF`, `{-1:X}` is `FFFFFFFF` |
| `B`n | a whole number in binary, at least n digits | | `{5:B8}` is `00000101` |
| `E`n | with an exponent, n decimals | 6 | `{1234.56:E2}` is `1.23E+003` |
| `G`n | n digits in total, with an exponent when that is shorter | all digits | `{3.14159:G3}` is `3.14` |
| `R` | the shortest text that reads back as the same value | | |

`¤` is the currency sign of the [invariant culture](#other-languages-and-countries), which belongs to
no country. `-1` in hexadecimal is `FFFFFFFF` because an `int` has 32 bits and all of them are 1 in
-1.

When a value lies exactly between two possible results, the type decides. A `decimal` goes away from
zero, so `{2.5m:F0}` is `3`. A `double` goes to the even digit, so `{2.5:F0}` is `2`.

<a id="nets-format-strings-tostring-string.format-and-tryformat"></a>
<a id="what-makes-a-string-and-how-to-avoid-it"></a>

## Get the text as a string

The formats work outside `$"..."` too. `ToString` takes one, and `string.Format` takes a text with
numbered holes:

<!-- sample: samples/Formats.cs integers -->
```csharp
int count = 1234567;
Is(count.ToString("N0"), "1,234,567");
Is(count.ToString("D9"), "001234567");
Is(255.ToString("X4"), "00FF");
Is((-1).ToString("x"), "ffffffff");
Is(5.ToString("B8"), "00000101");
```

`Is(text, expected)` belongs to the sample. It checks that the two strings are equal, and they are,
so you can read each line as "this gives that". The same for `double`:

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

For `decimal`, which also keeps the zeros at the end of a number:

<!-- sample: samples/Formats.cs decimal -->
```csharp
decimal price = 2.675m;
Is(price.ToString("F2"), "2.68");
Is(1.50m.ToString(), "1.50");
Is(1234567.891m.ToString("N"), "1,234,567.89");
Is((-0.001m).ToString("F2"), "0.00");
```

And for whole texts. `{0,5}` means the first value after the text, in 5 characters:

<!-- sample: samples/Formats.cs format -->
```csharp
string row = string.Format("[{0,5}][{0,-5}][{1,8:F2}]", 42, 3.14159);
Is(row, "[   42][42   ][    3.14]");
double celsius = 21.456;
Is($"{celsius:F1} °C", "21.5 °C");
Is($"|{255,-6:x}|{5,6:B4}|", "|ff    |  0101|");
```

To use these strings for just one call, put the formatting and the code that
uses the result inside the same scope. For example, pass `1234567` and `0.1 + 0.2`
to this function.

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.cs format -->
```csharp
static void PrintFormats(int count, double sum)
{
    using var scope = Temporary.Open();
    Console.WriteLine(count.ToString("N0"));
    Console.WriteLine(sum.ToString("F2"));
    string row = string.Format("[{0,5}][{0,-5}][{1,8:F2}]", 42, 3.14159);
    Console.WriteLine(row);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.fs format -->
```fsharp no-check reason="the temporary_builders SDK test builds and runs it"
let printFormats (count: int) (sum: double) =
    use scope = Temporary.Open()
    Console.WriteLine(count.ToString("N0"))
    Console.WriteLine(sum.ToString("F2"))
    let row = String.Format("[{0,5}][{0,-5}][{1,8:F2}]", 42, 3.14159)
    Console.WriteLine(row)
```

```text
1,234,567
0.30
[   42][42   ][    3.14]
```

Pass the strings and numbers directly to `string.Format`. An `object[]` from
outside the scope could contain an object whose formatting code keeps a
reference, so the SDK refuses it. If you already have a buffer, you can also
[use `TryFormat`](#write-into-memory-you-already-have-tryformat).

`StringBuilder.AppendFormat` takes the same numbered holes.

### This creates a string, and printing doesn't

A program built in [zero mode](../../reference/glossary.html#zero-mode) has no garbage collector. By
default, a string you create stays in memory until the program ends. That is fine for a few
strings, but it matters in a loop that runs for hours.

In C#, `Console.WriteLine($"...")` creates no string. It writes each value directly to the output.
So when you only want to print, print directly, and don't store the text in a variable first.
F#'s `printfn` creates no string for the text either, but each call leaves a small object behind.
In a loop that runs for long, use `Console.Write` for each piece.

When you do need the string, [Build a string](build-strings.html) shows how to control where it is
kept and when it is freed.

## Other languages and countries

The point in `3.14` and the comma in `1,234` come from the invariant culture, the culture every zero
program starts with. For a German reader, who expects `1.234,50`, pass a culture:
`x.ToString("N2", CultureInfo.GetCultureInfo("de-DE"))`. `string.Format` and `TryFormat` take one
too. [Format numbers and dates for a culture](use-cultures-and-sort-text.html#format-numbers-and-dates-for-a-culture) explains this, and
shows how to [set your own separators and signs](use-cultures-and-sort-text.html#formats-of-your-own).

## Write into memory you already have: `TryFormat`

`TryFormat` puts the text into a [span](../../reference/glossary.html#span), which is a view of memory
that already exists. Here that is a buffer of 16 characters. Nothing new is allocated:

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

`written` tells you how many characters it used. If the text doesn't fit, `TryFormat` returns false
and writes nothing.

If you mark a method with [`[NoAlloc]`](../../memory/checks/check-a-method-never-allocates.html#other-library-calls),
the build checks that it never allocates memory. It can give warning ZERO027 for a call to
`int.TryFormat`, although the call allocates nothing. The reason is that the check can't follow the
step that looks up the culture.

## Print a lot of text quickly

`Console.Write` shows its text at once. The library's own `Out` class, which `Console` uses inside,
can wait. `Out.Write` collects text in a buffer of 256 bytes and sends it to the screen or file when
the buffer is full, which is faster when you write very much.

Text that is still in the buffer also appears when you write a whole line with `Out.Line` or
`Console.WriteLine`, when you call `Out.Flush()`, before the program reads input with `In.ReadLine`
or `Console.ReadKey`, and when the program ends or fails.

## When it doesn't work

**A format such as `0.00` or `#,##0`.** .NET calls these custom formats, and they aren't supported.
The program stops with a `FormatException`: `Custom numeric formats such as "0.00" aren't supported in
zero mode; use a standard one such as "F2".` Use `F2` for `0.00` and `N0` for `#,##0`.

**A missing brace**, as in `string.Format("{0:F2", x)`. This also throws a `FormatException`: `Input
string was not in a correct format.`

**An object or a struct in a hole.** `Console.WriteLine($"{point}")` with a struct of your own doesn't
compile. The error (CS0315) says that there is no conversion to `System.ISpanFormattable`. Holes take
numbers, `bool`, `char`, strings, spans and types that implement `ISpanFormattable`. For anything
else, write its fields, or call `ToString()`, which creates a string.

**An enum prints a number.** `{day}` with a `DayOfWeek` prints its name, such as `Monday`. On the C64, the
Commander X16 and microcontrollers, and in a native library, it prints the number. In SDK 0.27.0 an enum in a
hole doesn't compile, and its `ToString()` gives the number.

## Limits

- `{x:F100}`, or any other number longer than 64 characters, creates a string of its own. A long
  `BigInteger` or `Uri` doesn't.
- The output is always UTF-8. Half of a surrogate pair, which is not a valid character, becomes `�`
  (U+FFFD).
- `Console.Write(x)` for an `object`, and `Console.WriteLine("{0,8:F2}", x)`, create strings.

## Keep a small program small

This matters on a Commodore 64, where a program has about 50 KB. Holes with strings and whole numbers
cost little. The first hole with a format, such as `{x:X4}`, adds .NET's formatting code to the
program. That is about 12 KB for whole numbers. A `double` or `decimal` adds 14 KB more.

If hexadecimal is all you need, `Hex.Of(x, 4)` gives the same digits as `{x:X4}` with its own small
code, about 1.7 KB.

Create `Arena work = Arena.Create(4096);` once. Each call to `CheckHex(work)`
compares the string before freeing it and returns `true`.

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.cs hex -->
```csharp
static bool CheckHex(Arena work)
{
    using var scope = Temporary.Open(work);
    string? hex = Str.Format(work,
        $"{Hex.Of(255, 4)}|{Hex.Of(-1)}|{Hex.Of((sbyte)-2)}|"
        + $"{Hex.Of(171).Lower}|{Hex.Of(10, 4),6}");
    return hex == "00FF|FFFFFFFF|FE|ab|  000A";
}
```

`Hex.Of` prints negative numbers at the width of their type. `.Lower` selects
lowercase letters. The final 6 aligns the last number in a field six characters wide.

`Str.Format(work, ...)` creates the string in an [arena](../../reference/glossary.html#arena), as
[Build a string](build-strings.html) explains.

<a id="round-a-value-math.round-and-decimal.round"></a>
<a id="write-to-stderr-console.error"></a>
<a id="append-to-a-builder-strbuilder.append"></a>

See also: [Round numbers](parse-numbers.html#round-numbers), [Build a string](build-strings.html),
[Write errors to stderr](#write-errors-to-stderr), and the reference pages for
[`Out`](../../reference/library/out.html) and [`Str`](../../reference/library/str.html).

## Write errors to stderr

Your program prints results, and sometimes it also has to say that something went wrong. If you write
both with `Console.WriteLine`, a user who runs `tool > results.txt` gets the warnings inside the
results file and sees nothing on the screen.

That is why every program has two outputs. **Standard output** is for the results, and
`Console.WriteLine` writes to it. **Standard error**, or stderr, is for messages about how the work
went. `Console.Error` writes to it. The `>` in the command above sends only standard output to the
file, so what you write to `Console.Error` still appears on the screen:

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

Run it without `>`, and both lines appear on the screen, in the order the program wrote them:

```text
out 0: the results
err 0: lines skipped: 2
```

Run it with `> results.txt`, and the screen shows only the second line. The first is in the file.

### Write the parts one at a time

`Console.Error.Write` takes the same values as `Console.Write`. The example writes the text and the
number in two calls, and there is a reason for that. `Console.WriteLine($"...")` creates no string,
but `Console.Error.WriteLine($"...")` does. In
[zero mode](../../reference/glossary.html#zero-mode) there is no garbage collector, so by default the
string stays in memory until the program ends. One message doesn't matter. In a program that runs for
a long time and reports many errors, write the parts separately.

### The order of the two outputs

`Console.Error` shows its text at once. If you use the library's faster `Out.Write`, which collects
text before it sends it, `Console.Error` first sends what `Out` still holds. So the lines stay in
order on a screen:

```text
 Out.Write("a\n")    Out's buffer: "a\n"        terminal:
 Console.Error       Out's buffer written ───►  a
   .WriteLine("b")   then "b\n" to stderr ───►  b
```

### Related calls

- `Console.SetError(writer)` sends `Console.Error` to a `TextWriter` of your choice.
- `Console.Out` is a `TextWriter` for standard output, for code that wants one as an argument.
- `Console.OpenStandardError()` gives a `Stream`, for bytes.

DOS and the Commodore 64 have only one output. There `Console.Error` writes to the screen, as
`Console.WriteLine` does.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/Formats.cs` checks the formats on every target, and `scripts/format-check/check-formats.sh`
  compares them with .NET's over millions of values. `samples/Strings.cs` checks the holes in the
  tables.
- `sdk/test/run.sh temporary_builders` runs the scoped formatting examples and checks
  their output and memory use. `samples/SmallBuilders.cs` checks the hex digits on small targets.

- The example is `samples/SmallConsoleError.cs` and `samples/SmallConsoleError.fs`.
