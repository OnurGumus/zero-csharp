---
title: Turn text into numbers, and round them
index: 6
---

# Turn text into numbers, and round them

The user typed `21`, or a file contains `1,234.50`. You have text, and you want to calculate with
it. `TryParse` and `Parse` do this for every number type, with the same names and the same results
as in .NET.

Use `TryParse` for text that comes from outside your program. It tells you when the text isn't a
number. This program asks for one:

```csharp no-sample
using System;

Console.Write("How many? ");
if (int.TryParse(Console.ReadLine(), out int count))
    Console.WriteLine($"Twice that is {count * 2}.");
else
    Console.WriteLine("That isn't a whole number.");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

printf "How many? "
match Int32.TryParse(Console.ReadLine()) with
| true, count -> printfn "Twice that is %d." (count * 2)
| _ -> printfn "That isn't a whole number."
```

Type `21` and press Enter:

```text
How many? 21
Twice that is 42.
```

`TryParse` gives you two results: whether the text was a number, and the number itself. In C# the
number comes back through the `out` parameter. In F# the two come back as a pair, so you can match
on them. If you type `abc`, or nothing, the first result is `false` and the number is 0.

## When the text isn't a number

`Parse` returns the number directly and throws an exception when it can't:

| Text | `int.Parse` | `int.TryParse` |
|---|---|---|
| `42` | returns 42 | returns `true`, sets 42 |
| `12a` | throws `FormatException` | returns `false`, sets 0 |
| `2147483648`, one more than an `int` can hold | throws `OverflowException` | returns `false`, sets 0 |

An exception that nothing catches ends the program with a message, for example:

```text
Unhandled exception: The input string '12a' was not in a correct format.
```

You can [catch it](../../errors/recover-from-errors.html) with `try` and `catch`, as in .NET. For input,
`TryParse` is simpler, and it makes no exception object. Use
`Parse` for text you know is right, such as a constant in your own program.

`TryParse` itself throws only when you ask for a style that .NET doesn't allow, such as
hexadecimal digits for a `double`.

## What whole numbers can look like

By default a whole number may have spaces around it and a sign in front. For anything else, such as
thousands separators or hexadecimal digits, pass a `NumberStyles` value from
`System.Globalization`.

The next examples come from a test program. In each line, `Check("name", condition)` reports an error
if the condition is false. All of them are true, so read each condition as a fact:

<!-- sample: samples/Parsing.cs integers -->
```csharp
int answer = int.Parse("42");
Check("int.Parse", answer == 42);
Check("whitespace and a sign", int.Parse(" -17 ") == -17);
Check("thousands", int.Parse("1,234,567", NumberStyles.Number) == 1234567);
Check("hex", int.Parse("ff", NumberStyles.HexNumber) == 255);
Check("hex is the bits", sbyte.Parse("FF", NumberStyles.HexNumber) == -1);

Check("TryParse", int.TryParse("12345", out int parsed) && parsed == 12345);
Check("not a number", !int.TryParse("12a", out parsed) && parsed == 0);
Check("too large", !int.TryParse("2147483648", out parsed));
Check("null", !int.TryParse((string?)null, out parsed));
```

<div class="fs-alt"></div>

<!-- sample: samples/Parsing.fs integers -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let answer = Int32.Parse("42")
check "Int32.Parse" (answer = 42)
check "whitespace and a sign" (Int32.Parse(" -17 ") = -17)
check "thousands" (Int32.Parse("1,234,567", NumberStyles.Number) = 1234567)
check "hex" (Int32.Parse("ff", NumberStyles.HexNumber) = 255)
check "hex is the bits" (SByte.Parse("FF", NumberStyles.HexNumber) = -1y)

// TryParse's out value comes back with the result, as a pair.
check "TryParse"
    (match Int32.TryParse("12345") with
     | true, parsed -> parsed = 12345
     | false, _ -> false)
check "not a number" (Int32.TryParse("12a") = (false, 0))
check "too large" (not (fst (Int32.TryParse("2147483648"))))
check "null" (not (fst (Int32.TryParse(null: string))))
```

`sbyte` is an 8-bit number with a sign. Hexadecimal digits give its bits, and eight 1 bits mean -1.
That is why `FF` becomes -1 there and `ff` becomes 255 as an `int`.

## Numbers with a decimal point

`double.Parse` accepts a decimal point, an exponent such as `e23`, and thousands separators. A
number too large for a `double` becomes infinity, and it isn't an error:

<!-- sample: samples/Parsing.cs doubles -->
```csharp
double pi = double.Parse("3.14159");
Check("double.Parse", pi == 3.14159);
Check("exponent", double.Parse("6.02e23") == 6.02e23);
Check("thousands by default", double.Parse("1,000.5") == 1000.5);
Check("too large is Infinity",
    double.Parse("1e400") == double.PositiveInfinity);
Check("too small is 0", double.Parse("1e-400") == 0);
Check("symbols", double.IsNaN(double.Parse("NaN"))
    && double.Parse("-Infinity") == double.NegativeInfinity);
Check("TryParse", double.TryParse("2.5", out double half) && half == 2.5);
Check("not a number", !double.TryParse("2.5.1", out half));
```

<div class="fs-alt"></div>

<!-- sample: samples/Parsing.fs doubles -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let pi = Double.Parse("3.14159")
check "Double.Parse" (pi = 3.14159)
check "exponent" (Double.Parse("6.02e23") = 6.02e23)
check "thousands by default" (Double.Parse("1,000.5") = 1000.5)
check "too large is Infinity" (Double.Parse("1e400") = infinity)
check "too small is 0" (Double.Parse("1e-400") = 0.0)
check "symbols"
    (Double.IsNaN(Double.Parse("NaN"))
     && Double.Parse("-Infinity") = -infinity)
check "TryParse" (Double.TryParse("2.5") = (true, 2.5))
check "not a number" (not (fst (Double.TryParse("2.5.1"))))
```

`double`, `float` and `Half` give the closest value they can hold, whatever the number of digits in
the text. So a `double` that you write with `ToString()` and read back is the same value again.

## Money

Use `decimal` for money, because it stores decimal digits exactly. `decimal.Parse` accepts
thousands separators and a sign, which may also come after the number. It keeps the zeros at the
end, so `1,234.50` stays `1234.50`:

<!-- sample: samples/Parsing.cs decimals -->
```csharp
decimal price = decimal.Parse("1,234.50");
Check("decimal.Parse", price == 1234.50m);
Check("keeps the scale", price.ToString() == "1234.50");
Check("trailing sign", decimal.Parse("5-") == -5m);
Check("no exponent by default", !decimal.TryParse("1e3", out _));
Check("exponent with Float",
    decimal.Parse("1e3", NumberStyles.Float) == 1000m);
// Past 28 places, rounded half to even.
Check("rounded", decimal.Parse("0.12345678901234567890123456785")
    == 0.1234567890123456789012345678m);
Check("too large", !decimal.TryParse("1e29",
    NumberStyles.Float, null, out _));
```

<div class="fs-alt"></div>

<!-- sample: samples/Parsing.fs decimals -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let price = Decimal.Parse("1,234.50")
check "Decimal.Parse" (price = 1234.50M)
check "keeps the scale" (string price = "1234.50")
check "trailing sign" (Decimal.Parse("5-") = -5M)
check "no exponent by default" (not (fst (Decimal.TryParse("1e3"))))
check "exponent with Float"
    (Decimal.Parse("1e3", NumberStyles.Float) = 1000M)
// Past 28 places, rounded half to even.
check "rounded"
    (Decimal.Parse("0.12345678901234567890123456785") =
        0.1234567890123456789012345678M)
check "too large"
    (not (fst (Decimal.TryParse("1e29", NumberStyles.Float, null))))
```

An exponent isn't accepted unless you pass `NumberStyles.Float`. A `decimal` has room for 28 digits
after the point. Longer text is rounded, and a value exactly in the middle goes to the even digit.

### Check the trailing zero in a loop

`Parse` and `TryParse` allocate nothing here. The scale check creates a string
each time. If you repeat it, pass the parsed price to a function that opens a
[temporary scope](../../memory/temporary/temporary-scopes-newer.html). Only the answer
leaves the function. This needs a native SDK build newer than 0.27.0.

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.cs scale -->
```csharp
static bool KeepsScale(decimal price)
{
    using var scope = Temporary.Open();
    return price.ToString() == "1234.50";
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarybuilders/Program.fs scale -->
```fsharp no-check reason="the temporary_builders SDK test builds and runs it"
let keepsScale (price: decimal) =
    use scope = Temporary.Open()
    price.ToString() = "1234.50"
```

For the price above the function returns `true`. If you only want to print
the price, [write the number directly](format-text.html#print-from-a-function-that-runs-often).

## Which decimal separator is used

Unless you say otherwise, `.` is the decimal point and `,` separates thousands. These are the rules
of the **invariant culture**, which belongs to no country. A zero program always starts with it,
where a .NET program starts with the culture of the computer it runs on.

For German text such as `1.234,5`, pass the German culture:
`double.Parse(text, CultureInfo.GetCultureInfo("de-DE"))`. See
[Format numbers and dates for a culture](use-cultures-and-sort-text.html#format-numbers-and-dates-for-a-culture), or
[make your own rules](use-cultures-and-sort-text.html#formats-of-your-own) with a `NumberFormatInfo`.

## Parse part of a text without copying it

Every `Parse` and `TryParse` also takes a `ReadOnlySpan<char>`. A
[span](../../reference/glossary.html#span) is a view of characters that already exist somewhere, such
as a few characters in the middle of a line. So you can read a number out of a longer text without
creating a string for it first. [Read many lines](read-input.html#read-many-lines-without-using-more-memory)
uses this for its input.

This function adds up the numbers in a line:

```csharp no-sample
using System;

Console.WriteLine(Sum("10,20,30"));

static int Sum(string line)
{
    int sum = 0;
    ReadOnlySpan<char> text = line;
    foreach (Range part in text.Split(','))
        if (int.TryParse(text[part], out int number))
            sum += number;
    return sum;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let sum (line: string) =
    let mutable sum = 0
    let text = line.AsSpan()
    for part in text.Split(',') do
        let struct (start, length) = part.GetOffsetAndLength(text.Length)
        match Int32.TryParse(text.Slice(start, length)) with
        | true, number -> sum <- sum + number
        | _ -> ()
    sum

Console.WriteLine(sum "10,20,30")
```

```text
60
```

`Split` on a span doesn't create the pieces. It only tells you where each one is, as a `Range`. So you can call
this function for a million lines, and it leaves nothing in memory. That matters in
[zero mode](../../reference/glossary.html#zero-mode), which has no garbage collector: with `line.Split(',')` on
the string, each call would create an array and three strings, and leave 126 bytes behind.

## A stricter parser: `Str.TryParse`

The library's own `Str.TryParse` reads `int`, `long`, `ulong` and `double`. It accepts less than
`TryParse` does. Spaces around the number are refused, so call `Trim()` first if they may be there.
Thousands separators are refused too. `Str.TryParseHex` reads hexadecimal digits, with or without
`0x` in front.

## Round numbers

Three people share 10 euros. Each pays 3.3333..., so you have to round. If you only want to show
`3.33`, use a format such as `{x:F2}` ([Format text](format-text.html)). It changes the text and
leaves the number alone. This part is about changing the number itself, for example because you add
up the rounded prices afterwards.

`Math.Round(x, 2)` rounds to two decimals, for `double` and `decimal`, as in .NET:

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

`Check("name", condition)` belongs to the sample and reports a condition that is false. All of these
are true. `2.675` alone is a `double`, and `2.675m` (`2.675M` in F#) is a `decimal`.

### Why a double and a decimal give different results

The first two lines round the same number, 2.675, and get 2.67 and 2.68.

A `double` stores binary digits, and most decimal fractions don't fit in them exactly. What it holds
for 2.675 is slightly less, 2.67499999..., so it rounds down. A `decimal` stores decimal digits. It
holds exactly 2.675, which lies in the middle between 2.67 and 2.68.

For money, use `decimal`.

### What happens in the middle

For a value exactly in the middle, `Math.Round` picks the even digit: 2.675 becomes 2.68, and 2.665
becomes 2.66. This is called banker's rounding. Over many numbers it goes up about as often as down,
so sums don't slowly grow.

At school you probably learned to always go up from the middle. For that, pass
`MidpointRounding.AwayFromZero` as the third argument. These are the possible values:

| Value | What it does |
|---|---|
| `ToEven` | in the middle, goes to the even digit; the default |
| `AwayFromZero` | in the middle, goes away from zero: 2.5 to 3, and -2.5 to -3 |
| `ToZero` | always drops the extra digits |
| `ToNegativeInfinity` | always goes down, so -2.341 becomes -2.35 |
| `ToPositiveInfinity` | always goes up |

`decimal.Round` does the same as `Math.Round` for a `decimal`.

### Convert to another number type

A cast such as `(int)3.9m` drops the decimals and gives 3. `Convert.ToInt32` rounds a `decimal`
first, with the middle going to the even number:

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

The first line shows the exact value that a `double` holds for 1.23, which isn't 1.23. A `double`
becomes a `decimal` with all its digits, up to 28 after the point. A `decimal` becomes the closest
`double`.

The rest of `decimal`'s members, such as `Clamp`, `CopySign`, `GetBits`, `IsInteger` and
`ToOACurrency`, are there too.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/Parsing.cs` and `samples/Parsing.fs` hold the excerpts.
- `scripts/parse-check/check-parsing.sh` compares the parsing with .NET's over millions of strings.

- `samples/Decimals.cs` checks rounding, conversions and the rest of `decimal`'s members on every
  target. `scripts/decimal-fuzz/fuzz-decimal.sh` compares them with .NET's over millions of values.
