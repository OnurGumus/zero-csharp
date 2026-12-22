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

`CultureInfo.GetCultureInfo` finds a culture by its name. The name has a language and a country, so
`de-DE` is German as used in Germany. Pass the culture to `ToString`, after the format:

```csharp no-sample
using System;
using System.Globalization;

var german = CultureInfo.GetCultureInfo("de-DE");
var day = new DateTime(2026, 3, 5);
Console.WriteLine(1234.5.ToString("N2", german));
Console.WriteLine(day.ToString("D", german));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Globalization

let german = CultureInfo.GetCultureInfo("de-DE")
let day = DateTime(2026, 3, 5)
Console.WriteLine((1234.5).ToString("N2", german))
Console.WriteLine(day.ToString("D", german))
```

```text
1.234,50
Donnerstag, 5. März 2026
```

`N2` means two decimals with thousands separators ([Format text](format-text.html#choose-a-format)
has the list), and `D` means a long date. The text is what .NET gives.

Here are more cultures. These lines come from a test program, where `Is(name, actual, expected)`
checks that the two texts are equal. So the last text in each line is what you get. `day` is now 5
March 2026, 14:07:09:

<!-- sample: samples/Locales.cs numbers -->
```csharp
var german = CultureInfo.GetCultureInfo("de-DE");
var hindi = CultureInfo.GetCultureInfo("hi-IN");
Is("German", 1234567.891.ToString("N2", german), "1.234.567,89");
Is("German euros", 1234.5m.ToString("C", german), "1.234,50 €");
Is("Indian grouping", 12345678.ToString("N0", hindi), "1,23,45,678");
Check("parse German", double.Parse("1.234,5", german) == 1234.5);
```

<!-- sample: samples/Locales.cs dates -->
```csharp
Is("German date", day.ToString("D", german), "Donnerstag, 5. März 2026");
Is("Japanese date", day.ToString("D", japanese), "2026年3月5日 木曜日");
Is("French short", day.ToString("d", french), "05/03/2026");
var american = CultureInfo.GetCultureInfo("en-US");
Is("US", day.ToString("g", american), "3/5/2026 2:07\u202FPM");
```

`japanese` and `french` are the cultures `ja-JP` and `fr-FR`. In the American time, `\u202F` is the
narrow space that Unicode's rules put before `PM`.

The `Check` line in the first group shows that `Parse` takes a culture too. Use it when the user types
numbers in their own way.

## Set the culture once

If a whole program works for one reader, you don't have to pass the culture to every call. Set
`CultureInfo.CurrentCulture`, and every call without a culture uses it: `ToString()`, `Parse`,
`ToUpper()` and `string.Compare`. Here `turkish` is `CultureInfo.GetCultureInfo("tr-TR")`:

<!-- sample: samples/Locales.cs current -->
```csharp
CultureInfo.CurrentCulture = turkish;
Is("ToUpper() follows the current culture", "i".ToUpper(), "İ");
Is("so does char.ToUpper", char.ToUpper('i').ToString(), "İ");
Is("and number text", 1.5.ToString(), "1,5");
Check("and string.Compare", string.Compare("ılık", "ilaç") < 0);
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
```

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
change:

<!-- sample: samples/Cultures.cs invariant -->
```csharp
CultureInfo invariant = CultureInfo.InvariantCulture;
Check("format", 1234.5.ToString("N1", invariant) == "1,234.5");
Check("parse", double.Parse("1,234.5", invariant) == 1234.5);
Check("string.Format",
    string.Format(invariant, "{0:F2}", 2.5) == "2.50");
Check("the current culture is the invariant one",
    CultureInfo.CurrentCulture.Name == ""
    && CultureInfo.CurrentCulture.Equals(invariant));
Check("its numbers",
    NumberFormatInfo.CurrentInfo.NumberDecimalSeparator == "."
    && invariant.NumberFormat.NumberGroupSeparator == ",");
```

It is what you have at the start of the program. But pass it explicitly in code that writes files, so
the file stays right when somebody later sets `CurrentCulture`.

## Upper and lower case

Turkish has two letters i, one with a dot (`i`, `İ`) and one without (`ı`, `I`). So the upper case of
`i` is `İ` in Turkish and Azerbaijani, and `I` everywhere else:

<!-- sample: samples/Locales.cs turkish -->
```csharp
var turkish = CultureInfo.GetCultureInfo("tr-TR");
Is("Turkish upper case", "istanbul".ToUpper(turkish), "İSTANBUL");
Is("Turkish lower case", "ISPARTA".ToLower(turkish), "ısparta");
Is("invariant upper case", "istanbul".ToUpperInvariant(), "ISTANBUL");
```

This breaks programs that use `ToUpper()` to compare a command or a file name while the current
culture is Turkish: `"file".ToUpper()` is `FİLE`, not `FILE`. For text that isn't meant for a reader,
use `ToUpperInvariant()` and `ToLowerInvariant()`.

<a id="formats-of-your-own"></a>

## Make your own rules

Sometimes you want your own separators, or a currency that no built-in culture has.
`NumberFormatInfo` holds the rules for numbers. A new one starts as a copy of the invariant culture's,
and you change what you need:

<!-- sample: samples/CustomFormats.cs numbers -->
```csharp
var turkish = new NumberFormatInfo
{
    NumberDecimalSeparator = ",",
    NumberGroupSeparator = ".",
    CurrencySymbol = "₺",
    CurrencyDecimalSeparator = ",",
    CurrencyGroupSeparator = ".",
    CurrencyPositivePattern = 2,
    CurrencyNegativePattern = 1,
};
Is("N", 1234567.891.ToString("N2", turkish), "1.234.567,89");
Is("C", 1234.5m.ToString("C", turkish), "₺ 1.234,50");
Is("negative C", (-5m).ToString("C", turkish), "-₺5,00");
Check("Parse", double.Parse("1.234,5", NumberStyles.Number, turkish) == 1234.5);
```

The two pattern numbers say where the currency sign goes. They have the same meaning as in .NET: here
2 puts the sign and a space before the number, and 1 puts the minus sign first.

To change dates as well, copy a whole culture with `Clone()`. A culture from `GetCultureInfo` can't be
changed, but your copy can. You can also make the copy current:

<!-- sample: samples/CustomFormats.cs culture -->
```csharp
CultureInfo mine = (CultureInfo)CultureInfo.InvariantCulture.Clone();
mine.NumberFormat.NumberDecimalSeparator = ",";
mine.DateTimeFormat.ShortDatePattern = "dd.MM.yyyy";
CultureInfo.CurrentCulture = mine;
Is("ToString follows the current culture", 3.25.ToString(), "3,25");
Is("so does a date", new DateTime(2026, 11, 28).ToString("d"), "28.11.2026");
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Is("and back", 3.25.ToString(), "3.25");
```

One exception: `Console.WriteLine($"{n}")` with a whole number and no format always writes `-` for a
negative number, even if your culture has another sign. Write `{n:D}` or `n.ToString()` to get the
culture's sign.

<a id="the-cultures-in-the-table"></a>

## Which cultures there are

The library has these languages, for their main countries: English, German, French, Spanish, Italian,
Portuguese, Dutch, the Nordic languages, Polish, Czech, Slovak, Hungarian, Romanian, Bulgarian, Greek,
Turkish, Azerbaijani, Russian, Ukrainian, Hebrew, Arabic (Egypt), Hindi, Japanese, Korean, Chinese,
Indonesian, Vietnamese and Malay. You can also ask for a language without a country, such as `de` or
`zh-Hans`. `CultureInfo.GetCultures` lists all of them.

Any other name throws `CultureNotFoundException`. That includes names .NET knows, such as `sw-KE`,
Swahili in Kenya:

<!-- sample: samples/Cultures.cs other -->
```csharp
CultureInfo german = new CultureInfo("de-DE");
Check("a culture from the table", german.EnglishName == "German (Germany)"
    && 1234.5.ToString("N1", german) == "1.234,5");
string? message = Thrown(() => new CultureInfo("@@"));
Check("a name it doesn't know throws", message == "Culture is not supported."
    + " (Parameter 'name')\n@@ is an invalid culture identifier.");
```

`Thrown` belongs to the sample. It runs the function in a
[`Catch.Run`](../../concepts/glossary.html#catch.run), which is how zero mode catches an exception, and
returns the message.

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

- `samples/Cultures.cs`, `samples/Locales.cs` and `samples/CustomFormats.cs` run the examples on this
  page, except the first program.
- `scripts/gen-cultures` makes the culture table and the sorting tables again.
- `scripts/cultures-check/check-cultures.sh` compares every culture in the table with .NET's.
- `scripts/culture-check/check-culture.sh` compares formats of your own with .NET's over millions of
  values.
