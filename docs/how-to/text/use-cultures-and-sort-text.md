---
title: Format numbers and dates for a culture
index: 9
---

# Format numbers and dates for a culture

An American reads 1,234.50 as a little more than a thousand. A German writes the same number as
`1.234,50`. Dates differ too, and so do the names of the months. .NET calls such a set of rules a
**culture**, and gives you one as a `CultureInfo` object. The library has the same class, with about
80 cultures.

This page shows how to print and read numbers and dates for a culture, and how upper case works in
one. To put words into the right order for a language, see
[Sort text in a language's order](sort-text.html).

<a id="built-in-cultures"></a>

## Print a number and a date

To print prices for a German reader, look up `de-DE` once. The name means German as used
in Germany. Keep the culture and pass it to each call. The examples use `System` and `System.Globalization`.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs setup -->
```csharp
var german = CultureInfo.GetCultureInfo("de-DE");
var day = new DateTime(2026, 3, 5, 14, 7, 9);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs setup -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let german = CultureInfo.GetCultureInfo("de-DE")
let day = DateTime(2026, 3, 5, 14, 7, 9)
```

### Print without leaving strings behind

`ToString` makes a string for each date and price. In [zero mode](../../concepts/glossary.html#zero-mode)
there is no garbage collector to free them. Open a [temporary scope](../memory/temporary-scopes.html)
in the function that prints one price. Both strings go away when the function returns.

**The temporary examples here need a newer native SDK build than 0.27.0.** On 0.27.0 the
build reports `ZERO036`. You can still [write into a buffer with `TryFormat`](format-text.html#write-into-memory-you-already-have-tryformat)
or use an [object scope](../memory/run-dotnet-code-in-an-arena.html).

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs price -->
```csharp
static void PrintPrice(CultureInfo culture, DateTime day, decimal price)
{
    using var scope = Temporary.Open();
    Console.WriteLine(day.ToString("D", culture));
    Console.WriteLine(price.ToString("N2", culture));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs price -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let printPrice (culture: CultureInfo) (day: DateTime) (price: decimal) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString("D", culture))
    Console.WriteLine(price.ToString("N2", culture))
```

Here are two calls using the same culture.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs prices -->
```csharp
PrintPrice(german, day, 1234.5m);
PrintPrice(german, day.AddDays(1), 1250m);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs prices -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
printPrice german day 1234.5M
printPrice german (day.AddDays(1.0)) 1250M
```

```text
Donnerstag, 5. März 2026
1.234,50
Freitag, 6. März 2026
1.250,00
```

`D` means a long date. `N2` means a number with thousands separators and two decimal places.
[Format text](format-text.html#choose-a-format) lists the other formats.

Keep the text inside the scope. The SDK rejects returning it or storing it in a field. If you
only need a number or a Boolean, you can return that. Give the culture parameter the type
`CultureInfo`. A parameter typed as `IFormatProvider` could call user code through `GetFormat`,
so the checker refuses it even when you pass a built-in culture.

The checker recognizes `ToString(format)` and `ToString(format, culture)` on `DateTime`,
`decimal`, `double`, `float` and signed or unsigned 32-bit and 64-bit integers. Use a literal,
a local variable or a parameter for the format. Pass the settings as a local variable or a
parameter, or use `CultureInfo.InvariantCulture` directly.

### Use several cultures

Here are four more cultures. Look these up before the loop too.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs others -->
```csharp
var hindi = CultureInfo.GetCultureInfo("hi-IN");
var japanese = CultureInfo.GetCultureInfo("ja-JP");
var french = CultureInfo.GetCultureInfo("fr-FR");
var american = CultureInfo.GetCultureInfo("en-US");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs others -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let hindi = CultureInfo.GetCultureInfo("hi-IN")
let japanese = CultureInfo.GetCultureInfo("ja-JP")
let french = CultureInfo.GetCultureInfo("fr-FR")
let american = CultureInfo.GetCultureInfo("en-US")
```

Pass the culture after the format. `C` uses the local currency sign, and `N0` prints whole numbers
with the local grouping. For dates, `d` gives the short date and `g` includes the time.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs numbers -->
```csharp
static void PrintNumbers(CultureInfo german, CultureInfo hindi)
{
    using var scope = Temporary.Open();
    Console.WriteLine(1234567.891.ToString("N2", german));
    Console.WriteLine(1234.5m.ToString("C", german));
    Console.WriteLine(12345678.ToString("N0", hindi));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs numbers -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let printNumbers (german: CultureInfo) (hindi: CultureInfo) =
    use scope = Temporary.Open()
    Console.WriteLine((1234567.891).ToString("N2", german))
    Console.WriteLine((1234.5M).ToString("C", german))
    Console.WriteLine((12345678).ToString("N0", hindi))
```

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs date -->
```csharp
static void PrintDate(DateTime day, string format, CultureInfo culture)
{
    using var scope = Temporary.Open();
    Console.WriteLine(day.ToString(format, culture));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs date -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let printDate (day: DateTime) (format: string) (culture: CultureInfo) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString(format, culture))
```

These calls use the same day as before, 5 March 2026 at 14:07:09.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs locales -->
```csharp
PrintNumbers(german, hindi);
PrintDate(day, "D", japanese);
PrintDate(day, "d", french);
PrintDate(day, "g", american);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs locales -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
printNumbers german hindi
printDate day "D" japanese
printDate day "d" french
printDate day "g" american
```

```text
1.234.567,89
1.234,50 €
1,23,45,678
2026年3月5日 木曜日
05/03/2026
3/5/2026 2:07 PM
```

The space before `PM` is a narrow no-break space (U+202F). Notice how the Indian grouping
uses two digits at a time after the first three from the right.

`Parse` takes a culture too. Here the German input gives the number 1234.5. This call
doesn't create a string, so it needs no scope.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs parse -->
```csharp
double value = double.Parse("1.234,5", german);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs parse -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let value = Double.Parse("1.234,5", german)
```

## Set the culture once

If a whole program works for one reader, set `CultureInfo.CurrentCulture` once, outside the
temporary scope. Keep the previous culture if you want to restore it afterwards.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs set -->
```csharp
var previous = CultureInfo.CurrentCulture;
var turkish = CultureInfo.GetCultureInfo("tr-TR");
CultureInfo.CurrentCulture = turkish;
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs set -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let previous = CultureInfo.CurrentCulture
let turkish = CultureInfo.GetCultureInfo("tr-TR")
CultureInfo.CurrentCulture <- turkish
```

Calls without a culture now use Turkish rules. With `"i"` and `1.5`, this prints `İ` and
`1,5`. The temporary scope frees both strings. The culture stays current after the call.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs current -->
```csharp
static void PrintCurrent(string word, double number)
{
    using var scope = Temporary.Open();
    Console.WriteLine(word.ToUpper());
    Console.WriteLine(number.ToString("G"));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs current -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let printCurrent (word: string) (number: double) =
    use scope = Temporary.Open()
    Console.WriteLine(word.ToUpper())
    Console.WriteLine(number.ToString("G"))
```

`Parse`, `char.ToUpper` and `string.Compare` also follow the current culture. When you're done,
restore `previous` by assigning it back to `CultureInfo.CurrentCulture`.

**A zero program doesn't look up the culture of the computer it runs on.** In .NET, `CurrentCulture`
starts as the user's own. Here it always starts as the invariant culture, explained next, until your
program sets another one.

The setting belongs to the thread that set it. It also follows an
[async operation](../concurrency/use-async-and-await.html) across its waits. An async method starts
with the culture of its caller, and if it changes the culture, the caller's stays as it was. The same
is true for `CurrentUICulture`.

## Write data for other programs: the invariant culture

A file must look the same whoever runs your program. If a German computer writes `1,5` and an
American one reads it, the number is wrong. For files, network messages and anything else that a
program reads, use `CultureInfo.InvariantCulture`. It belongs to no country, and its rules never
change. This prints `1,234.5` for 1234.5 even when the current culture is Turkish.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs invariant -->
```csharp
static void PrintInvariant(double number)
{
    using var scope = Temporary.Open();
    Console.WriteLine(number.ToString("N1", CultureInfo.InvariantCulture));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs invariant -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let printInvariant (number: double) =
    use scope = Temporary.Open()
    Console.WriteLine(number.ToString("N1", CultureInfo.InvariantCulture))
```

When you read the file, pass the same invariant culture to `Parse`. For a file you write
directly from a buffer, [`TryFormat`](format-text.html#write-into-memory-you-already-have-tryformat)
also accepts the invariant culture.

## Upper and lower case

Turkish has two letters i, one with a dot (`i`, `İ`) and one without (`ı`, `I`). Pass the
Turkish culture to `ToUpper` and `ToLower` to get those rules regardless of the thread's
current culture. Even if a word needs no changes, use the result inside the scope.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs casing -->
```csharp
static void PrintCase(CultureInfo turkish)
{
    using var scope = Temporary.Open();
    Console.WriteLine("istanbul".ToUpper(turkish));
    Console.WriteLine("ISPARTA".ToLower(turkish));
    Console.WriteLine("istanbul".ToUpperInvariant());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs casing -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let printCase (turkish: CultureInfo) =
    use scope = Temporary.Open()
    Console.WriteLine("istanbul".ToUpper(turkish))
    Console.WriteLine("ISPARTA".ToLower(turkish))
    Console.WriteLine("istanbul".ToUpperInvariant())
```

```text
İSTANBUL
ısparta
ISTANBUL
```

When the current culture is Turkish, `"file".ToUpper()` produces `FİLE`. That can break
a comparison with the command `FILE`. For an ordinal comparison ignoring case, use
`string.Equals(a, b, StringComparison.OrdinalIgnoreCase)`. It creates no strings.
If you need the converted text itself, `ToUpperInvariant()` and `ToLowerInvariant()`
give the same result in every culture.

<a id="formats-of-your-own"></a>

## Make your own rules

Make a `NumberFormatInfo` once if you want your own separators or currency sign. It starts
with the invariant rules. Here the two pattern numbers choose where the sign goes. A positive
amount gets the sign and a space before the number. A negative one starts with the minus sign.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs rules -->
```csharp
var rules = new NumberFormatInfo
{
    NumberDecimalSeparator = ",",
    NumberGroupSeparator = ".",
    CurrencySymbol = "₺",
    CurrencyDecimalSeparator = ",",
    CurrencyGroupSeparator = ".",
    CurrencyPositivePattern = 2,
    CurrencyNegativePattern = 1
};
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs rules -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let rules = NumberFormatInfo()
rules.NumberDecimalSeparator <- ","
rules.NumberGroupSeparator <- "."
rules.CurrencySymbol <- "₺"
rules.CurrencyDecimalSeparator <- ","
rules.CurrencyGroupSeparator <- "."
rules.CurrencyPositivePattern <- 2
rules.CurrencyNegativePattern <- 1
```

Use the same rules for each price. With 1234.5 and −5 you get `₺ 1.234,50` and `-₺5,00`.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs money -->
```csharp
static void PrintMoney(NumberFormatInfo rules, decimal amount)
{
    using var scope = Temporary.Open();
    Console.WriteLine(amount.ToString("C", rules));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs money -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let printMoney (rules: NumberFormatInfo) (amount: decimal) =
    use scope = Temporary.Open()
    Console.WriteLine(amount.ToString("C", rules))
```

To change dates as well, make a writable copy of a culture once. A culture from
`GetCultureInfo` is read-only. Its clone has its own settings.

<!-- sample: sdk/test/fixtures/temporaryculture/Program.cs clone -->
```csharp
var mine = (CultureInfo)CultureInfo.InvariantCulture.Clone();
mine.NumberFormat.NumberDecimalSeparator = ",";
mine.DateTimeFormat.ShortDatePattern = "dd.MM.yyyy";
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryculture/Program.fs clone -->
```fsharp no-check reason="the temporary_culture SDK test builds and runs it"
let mine = CultureInfo.InvariantCulture.Clone() :?> CultureInfo
mine.NumberFormat.NumberDecimalSeparator <- ","
mine.DateTimeFormat.ShortDatePattern <- "dd.MM.yyyy"
```

Pass `mine` to the functions above. For 5 March 2026, the short format `"d"` now prints
`05.03.2026`. The long date still reads `Thursday, 05 March 2026`. You can also pass a
`DateTimeFormatInfo` directly when formatting dates.

In C#, `Console.WriteLine($"{n}")` with a whole number and no format always writes `-` for a
negative number, even if your culture has another sign. Write `{n:D}` or `n.ToString()` to get the
culture's sign.

<a id="the-cultures-in-the-table"></a>

## Which cultures there are

The library has these languages, for their main countries: English, German, French, Spanish, Italian,
Portuguese, Dutch, the Nordic languages, Polish, Czech, Slovak, Hungarian, Romanian, Bulgarian, Greek,
Turkish, Azerbaijani, Russian, Ukrainian, Hebrew, Arabic (Egypt), Hindi, Japanese, Korean, Chinese,
Indonesian, Vietnamese and Malay. You can also ask for a language without a country, such as `de` or
`zh-Hans`. `CultureInfo.GetCultures` lists all of them.

An unknown name throws `CultureNotFoundException`. That includes names .NET knows, such as
`sw-KE` for Swahili in Kenya. If the name comes from a user, handle the exception with
[`Catch.Run`](../../concepts/glossary.html#catch.run) when you look up the culture.

`GetCultureInfo("de-DE")` returns the same read-only object on later calls.
`new CultureInfo("de-DE")` makes a separate writable object each time. Keep that object
outside the loop if you need to change its settings.

The only calendar is the Gregorian one, so countries that use another calendar by default (Saudi
Arabia, Thailand, Iran) aren't in the list.

<a id="what-it-costs"></a>

## How much a culture adds to your program

The data for all cultures is one table. A program that asks for any culture by name contains the whole
table, about 35 KB. A program that uses only `CultureInfo.InvariantCulture` doesn't contain it. On a
desktop you won't notice the difference, but on a small device you may.

Comparing text in a culture's order needs a second, larger set of tables, up to 800 KB. These sizes
are from small programs built with SDK 0.25.0 in Release mode on macOS ARM64. They count only the data
tables, in bytes, and not the code:

| What the program does | Culture table | Sorting tables |
|---|---:|---:|
| Uses only `CultureInfo.InvariantCulture` | 0 | 0 |
| Looks up `"de-DE"` and reads its name | 34,697 | 0 |
| Compares two strings with the German culture's `CompareInfo.Compare` | 34,697 | 798,339 |
| Does the same with `ZeroIdeographOrders` set to `false` | 34,697 | 496,413 |

You can need the sorting tables without sorting anything. `string.Compare`, `CompareTo`,
`StartsWith(string)` and `IndexOf(string)` all follow the current culture. If your program looks up a
culture only to format numbers, use `string.CompareOrdinal`, or `==` for equality. These compare
character codes and don't bring in the sorting tables.

[Leave out the Chinese, Japanese and Korean orders](sort-text.html#leave-out-the-chinese-japanese-and-korean-orders)
explains the last row.

A `NumberFormatInfo` or `DateTimeFormatInfo` of your own also adds code, but only to programs that make
one.

<a id="what-differs-from.net"></a>

## Differences from .NET

- `CurrentCulture` starts as the invariant culture, not as the computer's.
- About 80 cultures exist. .NET gets its cultures from ICU, a library that knows many more.
- `new CultureInfo("de-DE")` gives a culture you can change. `GetCultureInfo("de-DE")` gives one you
  can't change, and it is the same object each time. Both are as in .NET.
- The formats are a copy of what .NET gave on the machine where the table was made. Other versions of
  ICU can have small differences.

See also: [Work with dates and times](../system/work-with-dates-and-times.html) and
[Format text](format-text.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_culture` checks the C# and F# output with optimization on and off.
  After a warm-up, it checks that 100 more rounds leave no additional object allocations.
- `samples/Cultures.cs`, `samples/Locales.cs` and `samples/CustomFormats.cs` cover more formats and errors.
- `scripts/gen-cultures` makes the culture table and the sorting tables again.
- `scripts/cultures-check/check-cultures.sh` compares every culture in the table with .NET's.
- `scripts/culture-check/check-culture.sh` compares formats of your own with .NET's over millions of
  values.
