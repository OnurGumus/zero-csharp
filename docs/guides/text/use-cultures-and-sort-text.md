---
title: Format and sort for a language
index: 10
---

# Format and sort for a language

A German reader expects `1.234,50` and a Swedish one looks for `ö` at the end of the alphabet. .NET calls such a set
of rules a **culture**, and it works the same way here. This page first
[formats numbers and dates](#format-numbers-and-dates-for-a-culture) for a culture, and then
[sorts text](#sort-text-in-a-languages-order) in the order that a language uses.

## Format numbers and dates for a culture

An American reads 1,234.50 as a little more than a thousand. A German writes the same number as
`1.234,50`. Dates differ too, and so do the names of the months. .NET calls such a set of rules a
**culture**, and gives you one as a `CultureInfo` object. The library has the same class, with about
80 cultures.

This part shows how to print and read numbers and dates for a culture, and how upper case works in
one. 

<a id="built-in-cultures"></a>

### Print a number and a date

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

#### Print without leaving strings behind

`ToString` makes a string for each date and price. In [zero mode](../../reference/glossary.html#zero-mode)
there is no garbage collector to free them. Open a [temporary scope](../../memory/temporary/temporary-scopes.html)
in the function that prints one price. Both strings go away when the function returns.

**The temporary examples here need a newer native SDK build than 0.27.0.** On 0.27.0 the
build reports `ZERO036`. You can still [write into a buffer with `TryFormat`](format-text.html#write-into-memory-you-already-have-tryformat)
or use an [object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html).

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

#### Use several cultures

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

### Set the culture once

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

### Write data for other programs: the invariant culture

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

### Upper and lower case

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

### Make your own rules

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

### Which cultures there are

The library has these languages, for their main countries: English, German, French, Spanish, Italian,
Portuguese, Dutch, the Nordic languages, Polish, Czech, Slovak, Hungarian, Romanian, Bulgarian, Greek,
Turkish, Azerbaijani, Russian, Ukrainian, Hebrew, Arabic (Egypt), Hindi, Japanese, Korean, Chinese,
Indonesian, Vietnamese and Malay. You can also ask for a language without a country, such as `de` or
`zh-Hans`. `CultureInfo.GetCultures` lists all of them.

An unknown name throws `CultureNotFoundException`. That includes names .NET knows, such as
`sw-KE` for Swahili in Kenya. If the name comes from a user, [catch the exception](../../errors/recover-from-errors.html)
when you look up the culture.

`GetCultureInfo("de-DE")` returns the same read-only object on later calls.
`new CultureInfo("de-DE")` makes a separate writable object each time. Keep that object
outside the loop if you need to change its settings.

The only calendar is the Gregorian one, so countries that use another calendar by default (Saudi
Arabia, Thailand, Iran) aren't in the list.

<a id="what-it-costs"></a>

### How much a culture adds to your program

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

[Leave out the Chinese, Japanese and Korean orders](#leave-out-the-chinese-japanese-and-korean-orders)
explains the last row.

A `NumberFormatInfo` or `DateTimeFormatInfo` of your own also adds code, but only to programs that make
one.

<a id="what-differs-from.net"></a>

### Differences from .NET

- `CurrentCulture` starts as the invariant culture, not as the computer's.
- About 80 cultures exist. .NET gets its cultures from ICU, a library that knows many more.
- `new CultureInfo("de-DE")` gives a culture you can change. `GetCultureInfo("de-DE")` gives one you
  can't change, and it is the same object each time. Both are as in .NET.
- The formats are a copy of what .NET gave on the machine where the table was made. Other versions of
  ICU can have small differences.

See also: [Work with dates and times](../system/work-with-dates-and-times.html) and
[Format text](format-text.html).

## Sort text in a language's order

You have a list of names to show to a reader, and it must be in the order they know from a
dictionary. That order depends on the language. A Swedish dictionary has `ö` after `z`. A German one
puts `ö` next to `o`.

If you can change the list, sort it in place. If you need the original order too,
[sort a temporary copy](#the-same-words-in-several-languages).

### Sort in a function that runs often

Import `System`, `System.Collections.Generic` and `System.Globalization`.
Look up the reader's culture once and make a comparison to use each time you sort.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs setup -->
```csharp
var swedish = CultureInfo.GetCultureInfo("sv-SE").CompareInfo;
Comparison<string> bySwedish = (a, b) => swedish.Compare(a, b);
var names = new List<string> { "zon", "öl", "ost" };
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs setup -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let swedish = CultureInfo.GetCultureInfo("sv-SE").CompareInfo
let bySwedish = Comparison<string>(fun a b -> swedish.Compare(a, b))
let names = List<string>()
names.Add("zon")
names.Add("öl")
names.Add("ost")
```

`Compare` returns a negative number if the first word comes first, a positive number
if the second comes first, and zero if the two compare equal. Give that comparison
to `Sort` and print the words one at a time.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs in-place -->
```csharp
static void SortNames(List<string> names, Comparison<string> compare)
{
    names.Sort(compare);
    for (int i = 0; i < names.Count; i++)
    {
        if (i > 0) Console.Write(" ");
        Console.Write(names[i]);
    }
    Console.WriteLine();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs in-place -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let sortNames (names: List<string>) (compare: Comparison<string>) =
    names.Sort(compare)
    for i = 0 to names.Count - 1 do
        if i > 0 then Console.Write(" ")
        Console.Write(names[i])
    Console.WriteLine()
```

Now you can call the function whenever the list changes.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs sort -->
```csharp
SortNames(names, bySwedish);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs sort -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
sortNames names bySwedish
```

```text
ost zon öl
```

With `de-DE` in place of `sv-SE`, the result is `öl ost zon`.

**You don't need a scope here.** Each call reuses the list and the comparison.
Writing one word at a time avoids making a string for the whole line.
Even for long words, `Compare` releases its working memory before it returns.
The first comparison can load [tables](#leave-out-the-chinese-japanese-and-korean-orders)
that later calls share.

### Why a simple sort isn't enough

Sorting by character code puts the ASCII capital letters before the lowercase ones,
so `"Zebra"` comes before `"apple"`. It also puts `ö` after `z` even for a German reader.

This happens easily in a zero program. It starts with the invariant culture, and that culture compares
by character code here. So `string.Compare(a, b)` and `Sort()` without a comparison do the same, until
you pass a culture or
[set `CultureInfo.CurrentCulture`](#set-the-culture-once). Once you set
it, `string.Compare(a, b)`, `CompareTo`, `StartsWith` and `IndexOf` use its order.

Sorting by character code is the right choice when no person reads the result, for example to find
words quickly. Use `string.CompareOrdinal` for that.

### The same words in several languages

Suppose you want to print the same words in several orders and keep the original
array unchanged. Look up the cultures once, alongside the Swedish one above.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs orders -->
```csharp
var german = CultureInfo.GetCultureInfo("de-DE").CompareInfo;
var turkish = CultureInfo.GetCultureInfo("tr-TR");
var american = CultureInfo.GetCultureInfo("en-US");
var chinese = CultureInfo.GetCultureInfo("zh-CN").CompareInfo;
var french = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;
var japanese = CultureInfo.GetCultureInfo("ja-JP").CompareInfo;
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs orders -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let german = CultureInfo.GetCultureInfo("de-DE").CompareInfo
let turkish = CultureInfo.GetCultureInfo("tr-TR")
let american = CultureInfo.GetCultureInfo("en-US")
let chinese = CultureInfo.GetCultureInfo("zh-CN").CompareInfo
let french = CultureInfo.GetCultureInfo("fr-FR").CompareInfo
let japanese = CultureInfo.GetCultureInfo("ja-JP").CompareInfo
```

Here are the words and the file names we'll use.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs words -->
```csharp
string[] words = { "ılık", "ilaç", "çay", "cami", "ısı", "İzmir" };
string[] shortWords = { "zon", "öl", "ost" };
string[] places = { "中国", "北京", "上海" };
string[] files = { "file10", "file2", "File3", "file1" };
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs words -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let words = [| "ılık"; "ilaç"; "çay"; "cami"; "ısı"; "İzmir" |]
let shortWords = [| "zon"; "öl"; "ost" |]
let places = [| "中国"; "北京"; "上海" |]
let files = [| "file10"; "file2"; "File3"; "file1" |]
```

Open a [temporary scope](../../memory/temporary/temporary-scopes-newer.html) for each copy.
Copy only the references to the words. Sort the list and print it before the scope
closes. That frees the list, its backing array and the comparison together.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs copy -->
```csharp
static Comparison<string> By(CompareInfo order, CompareOptions options)
{
    return (a, b) => order.Compare(a, b, options);
}

static void PrintSorted(string[] words, CompareInfo order,
    CompareOptions options)
{
    using var scope = Temporary.Open();
    var copy = new List<string>(words.Length);
    for (int i = 0; i < words.Length; i++)
        copy.Add(words[i]);
    copy.Sort(By(order, options));
    for (int i = 0; i < copy.Count; i++)
    {
        if (i > 0) Console.Write(" ");
        Console.Write(copy[i]);
    }
    Console.WriteLine();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs copy -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let printSorted (words: string[]) (order: CompareInfo) options =
    use scope = Temporary.Open()
    let copy = List<string>(words.Length)
    for i = 0 to words.Length - 1 do
        copy.Add(words[i])
    copy.Sort(Comparison<string>(fun a b -> order.Compare(a, b, options)))
    for i = 0 to copy.Count - 1 do
        if i > 0 then Console.Write(" ")
        Console.Write(copy[i])
    Console.WriteLine()
```

<div class="lang-text" data-lang="csharp">

Why put the lambda in `By`? C# can make the object that holds `order` and `options`
as soon as the function starts. Calling `By` after `Temporary.Open()` puts that
object inside the scope too.

</div>

This example and the trimmed search below need a **native SDK build newer than 0.27.0**.
The build checks the comparison. It refuses a comparison that saves a word in a static
field, or a function that returns the temporary list. With 0.27.0, use the
[in-place sort](#sort-in-a-function-that-runs-often) or an
[object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html) for a copy.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs show -->
```csharp
PrintSorted(words, turkish.CompareInfo, CompareOptions.None);
PrintSorted(words, american.CompareInfo, CompareOptions.None);
PrintSorted(shortWords, swedish, CompareOptions.None);
PrintSorted(shortWords, german, CompareOptions.None);
PrintSorted(places, chinese, CompareOptions.None);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs show -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
printSorted words turkish.CompareInfo CompareOptions.None
printSorted words american.CompareInfo CompareOptions.None
printSorted shortWords swedish CompareOptions.None
printSorted shortWords german CompareOptions.None
printSorted places chinese CompareOptions.None
```

```text
cami çay ılık ısı ilaç İzmir
cami çay ilaç İzmir ılık ısı
ost zon öl
öl ost zon
北京 上海 中国
```

Turkish has `ı` as a letter of its own before `i`, so `ılık` comes before `ilaç`.
English puts `ı` after `i`. The last line uses pinyin, the way Chinese words
are written with Latin letters.

### Ignore case or accents

`CompareOptions` tells the comparison what to ignore:

| Option | Ignores |
|---|---|
| `IgnoreCase` | the difference between small and capital letters |
| `IgnoreNonSpace` | accents |
| `IgnoreSymbols` | spaces, punctuation and symbols |

Ignoring case still depends on the language. This function treats `İSTANBUL` and
`istanbul` as the same name in Turkish and as different names in American English.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs case -->
```csharp
static bool SameName(CultureInfo culture, string a, string b)
{
    return string.Compare(a, b, culture, CompareOptions.IgnoreCase) == 0;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs case -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let sameName (culture: CultureInfo) (a: string) (b: string) =
    String.Compare(a, b, culture, CompareOptions.IgnoreCase) = 0
```

Combine options with `|` in C# or `|||` in F#. To find `RESUME` in `Un résumé`,
ignore both case and accents.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs find -->
```csharp
static int Find(CompareInfo order, string line, string query)
{
    var loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    return order.IndexOf(line, query, loose);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs find -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let find (order: CompareInfo) (line: string) (query: string) =
    let loose = CompareOptions.IgnoreCase ||| CompareOptions.IgnoreNonSpace
    order.IndexOf(line, query, loose)
```

With the French comparison, the result is `3`, the position of the first `r`,
counting from zero. If the word is missing, the result is `-1`.
`IndexOf` releases its working memory before returning, so this search needs no scope.

If the reader enters ` RESUME ` with spaces on either side, `Trim` makes a new string.
Open a temporary scope for that string and return just the position.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs trim -->
```csharp
static int FindTrimmed(CompareInfo order, string line, string query)
{
    using var scope = Temporary.Open();
    return order.IndexOf(line, query.Trim(), CompareOptions.IgnoreCase |
        CompareOptions.IgnoreNonSpace);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs trim -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let findTrimmed (order: CompareInfo) (line: string) (query: string) =
    use scope = Temporary.Open()
    let loose = CompareOptions.IgnoreCase ||| CompareOptions.IgnoreNonSpace
    order.IndexOf(line, query.Trim(), loose)
```

The result is still `3`. You can also use a trimmed word with `IsPrefix`, `IsSuffix`
or `LastIndexOf` inside the scope.

#### Which difference counts most

When you ignore nothing, the comparison still looks at letters first. Only if all letters are the same
does it look at the accents, and only if those are the same too, at the case. Read the French example
from top to bottom, which is the sorted order:

```text
  French:  cote < Cote < coté < côte < Côte

           letters    accents    case
  cote     c o t e    . . . .    small
  Cote     c o t e    . . . .    capital    same letters and accents:
  coté     c o t e    . . . ´               the case decides
  côte     c o t e    . ^ . .    small      an accent nearer the start
  Côte     c o t e    . ^ . .    capital    weighs more: côte > coté

  French (Canada) reads the accents from the end: coté > côte
```

### Sort numbers inside text by their value

People expect `file2` before `file10`. Pass `CompareOptions.NumericOrdering` to the
[same function](#the-same-words-in-several-languages) to compare whole numbers.
The second call compares one digit at a time.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs files -->
```csharp
var numeric = CompareOptions.NumericOrdering;
PrintSorted(files, american.CompareInfo, numeric);
PrintSorted(files, american.CompareInfo, CompareOptions.None);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs files -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
printSorted files american.CompareInfo CompareOptions.NumericOrdering
printSorted files american.CompareInfo CompareOptions.None
```

```text
file1 file2 File3 file10
file1 file10 file2 File3
```

Zeros in front don't count, and the digits can be from any script. A decimal point isn't part of a
number, so `1.5` comes before `1.10`: 5 is less than 10.

`NumericOrdering` needs a culture with a language. The invariant culture ignores it, as .NET's
invariant mode does.

### Japanese kana, and full-width letters

Japanese has two sets of kana, hiragana and katakana, for the same sounds. Many characters also exist
in a wide and a narrow form. `IgnoreKanaType` treats the two kana sets as the same. `IgnoreWidth`
does that for the wide and narrow forms of letters, digits, punctuation, katakana and Hangul.
For example, this finds the narrow `ｲﾙ` at position `2` in `ファイル名`.

<!-- sample: sdk/test/fixtures/temporarysorting/Program.cs kana -->
```csharp
static int FindKana(CompareInfo japanese)
{
    return japanese.IndexOf("ファイル名", "ｲﾙ", CompareOptions.IgnoreWidth);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysorting/Program.fs kana -->
```fsharp no-check reason="the temporary_sorting SDK test builds and runs it"
let findKana (japanese: CompareInfo) =
    japanese.IndexOf("ファイル名", "ｲﾙ", CompareOptions.IgnoreWidth)
```

Reuse the Japanese comparison for each search. As with the French search, you only
need a scope if you make a temporary string.

### Special rules of some languages

You get all of these by choosing the culture. They are .NET's rules:

- Czech treats `ch` as one letter, after `h`. Danish treats `aa` as `å`, at the end of the alphabet,
  and puts capital letters first.
- French as used in Canada compares accents from the end of the word.
- Chinese characters are sorted by pinyin in China, and by the number of strokes in Taiwan and Hong
  Kong. Japanese has its own order for them. In Korean they are sorted with the Hangul syllable of
  their reading.

<a id="leave-out-the-chinese-japanese-and-korean-orders"></a>

### Leave out the Chinese, Japanese and Korean orders

The tables for sorting add up to 800 KB to a program that uses them
([sizes](#what-it-costs)). About 300 KB of that is for Chinese
characters in the order of these languages. If you never sort such text, leave them out with a property
in the project file:

```xml
<ZeroIdeographOrders>false</ZeroIdeographOrders>
```

Chinese characters are then sorted by radical (the main part of the character) and the number of
strokes. All other languages stay the same.

The first comparison that needs one of these orders also unpacks it into memory and keeps it for the
next comparisons.

<a id="sort-text-differences-from.net"></a>

### Differences from .NET

- **The invariant culture** compares by character code, as .NET's invariant mode does. In its usual
  mode, .NET sorts the invariant culture in a general order for all languages. This keeps programs
  small that don't use cultures.
- **Characters without a meaning in Unicode**, and those for private use, come after all others.
- **Accents and other marks.** With the Arabic culture (`ar`) and `IgnoreCase`,
  zero distinguishes `"بٍ"` (the letter beh with the mark `U+064D`) from `"ب"`.
  On macOS, .NET 11 treats them as equal. With `IgnoreNonSpace` both treat them as equal.
- **Other differences.** Some Japanese characters compare differently with `IgnoreCase`.
  Searches with `IgnoreSymbols` can also differ from .NET.
- **Versions.** .NET takes its order from ICU, a library that comes with the system. The tables here
  are a copy from one version of it. .NET on another system can sort rare characters, new emoji or
  some Asian scripts differently.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_culture` checks the C# and F# output with optimization on and off.
  After a warm-up, it checks that 100 more rounds leave no additional object allocations.
- `samples/Cultures.cs`, `samples/Locales.cs` and `samples/CustomFormats.cs` cover more formats and errors.
- `scripts/gen-cultures` makes the culture table and the sorting tables again.
- `scripts/cultures-check/check-cultures.sh` compares every culture in the table with .NET's.
- `scripts/culture-check/check-culture.sh` compares formats of your own with .NET's over millions of
  values.

- `sdk/test/run.sh temporary_sorting` runs both versions of these examples. After one warm-up
  round it checks that another 100 rounds leave no extra allocated bytes.
- `samples/Sorting.cs` checks the language rules and comparisons of long strings.
- `scripts/gen-cultures` makes the sorting tables from .NET's own comparisons. Running it on another
  machine can change them. The generated `CollationData.cs` names the ICU they came from.
- `scripts/collation-check/check-collation.sh` compares millions of random texts in every culture with
  .NET's: comparing, `IsPrefix`, `IsSuffix`, `IndexOf` and `LastIndexOf`.
- With `./build.sh`, `ZeroIdeographOrders=false` is bflat's
  `--feature Zero.Globalization.IdeographOrders=false`.
