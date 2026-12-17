---
title: Use cultures and sort text
index: 9
---

# Use cultures and sort text

A German reader expects 1234.5 written as `1.234,5` and a date as `Donnerstag, 5. März 2026`. A
Swedish reader expects `öl` after `zon` in a sorted list, where a German one expects it before
`ost`. .NET handles both with cultures (`CultureInfo`), and so does the library, with .NET's API:
about 80 common cultures built from .NET's own data, plus the invariant culture for text that
must not depend on where the program runs.

A program carries a culture's data only if it asks for that culture by name. Unlike .NET, a
program doesn't start in the system's culture: `CultureInfo.CurrentCulture` starts as the
invariant one.

<a id="built-in-cultures"></a>

## Format numbers and dates for a culture

`CultureInfo.GetCultureInfo("de-DE")` or `new CultureInfo("de-DE")` gives a culture: its numbers,
dates, names and casing, as .NET gives them with ICU. Pass it to `ToString`, `Parse` or
`string.Format` as the `IFormatProvider`:

<!-- sample: samples/Locales.cs numbers -->
```csharp
var german = CultureInfo.GetCultureInfo("de-DE");
var hindi = CultureInfo.GetCultureInfo("hi-IN");
Is("German", 1234567.891.ToString("N2", german), "1.234.567,89");
Is("German euros", 1234.5m.ToString("C", german), "1.234,50 €");
Is("Indian grouping", 12345678.ToString("N0", hindi), "1,23,45,678");
Check("parse German", double.Parse("1.234,5", german) == 1234.5);
```

`Is(name, actual, expected)` is the sample's check that `actual` is the text `expected`; that
text is what the program gets, the same as .NET gives with ICU. So `1234.5m.ToString("C", german)`
is `1.234,50 €`, and `double.Parse("1.234,5", german)` is 1234.5.

Dates follow the culture too. Here `day` is 5 March 2026, 14:07:09, and `japanese` and `french`
are `ja-JP` and `fr-FR`:

<!-- sample: samples/Locales.cs dates -->
```csharp
Is("German date", day.ToString("D", german), "Donnerstag, 5. März 2026");
Is("Japanese date", day.ToString("D", japanese), "2026年3月5日 木曜日");
Is("French short", day.ToString("d", french), "05/03/2026");
var american = CultureInfo.GetCultureInfo("en-US");
Is("US", day.ToString("g", american), "3/5/2026 2:07\u202FPM");
```

A culture also brings its names (`EnglishName` is `German (Germany)`) and its casing (see
[Upper and lower case](#upper-and-lower-case)). [The cultures in the table](#the-cultures-in-the-table)
lists them.

## Make a culture the default

Making a culture current makes it the default for `ToString()`, `Parse`, `ToUpper()` and
`string.Compare`, on that thread. Here `turkish` is `CultureInfo.GetCultureInfo("tr-TR")`:

<!-- sample: samples/Locales.cs current -->
```csharp
CultureInfo.CurrentCulture = turkish;
Is("ToUpper() follows the current culture", "i".ToUpper(), "İ");
Is("so does char.ToUpper", char.ToUpper('i').ToString(), "İ");
Is("and number text", 1.5.ToString(), "1,5");
Check("and string.Compare", string.Compare("ılık", "ilaç") < 0);
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
```

`CurrentCulture` and `CurrentUICulture` also follow the
[async operation](../concurrency/use-async-and-await.html#keep-a-value-across-awaits). A child
inherits both. Changing either setting in the child leaves the caller's setting alone, even if
they resume on the same [fiber](../../concepts/glossary.html#fiber).

## Sorting in a language's order

Sorting by character code puts every capital before every small letter (`"Zebra"` before
`"apple"`), and every accented letter after `z`. Each language also has its own alphabet: Turkish
has a dotless `ı` before `i`, Swedish puts `ö` after `z` where German sorts it with `o`, Czech puts
`ch` after `h`, and Chinese sorts by pinyin. A list sorted by code looks wrong to all of them.

A culture's `CompareInfo` compares in its order. The sample's `Sorted(culture, words)` sorts a
copy of the words with it:

<!-- sample: samples/Sorting.cs sort-copy -->
```csharp
var compare = CultureInfo.GetCultureInfo(culture).CompareInfo;
string[] sorted = new string[words.Length];
for (int i = 0; i < words.Length; i++)
    sorted[i] = words[i];
new Span<string>(sorted).Sort((a, b) => compare.Compare(a, b, options));
```

and joins them with spaces. The same words come out in a different order in each language:

<!-- sample: samples/Sorting.cs sorting -->
```csharp
string[] words = { "ılık", "ilaç", "çay", "cami", "ısı", "İzmir" };
Is("Turkish", Sorted("tr-TR", words), "cami çay ılık ısı ilaç İzmir");
Is("English", Sorted("en-US", words), "cami çay ilaç İzmir ılık ısı");
Is("Swedish", Sorted("sv-SE", "öl", "zon", "ost"), "ost zon öl");
Is("German", Sorted("de-DE", "öl", "zon", "ost"), "öl ost zon");
Is("pinyin", Sorted("zh-CN", "中国", "北京", "上海"), "北京 上海 中国");
```

`string.Compare(a, b, culture, CompareOptions.None)` compares the same way. Once you make the culture current, so do
`string.Compare(a, b)`, `CompareTo`, `StartsWith` and `IndexOf`.

### Letters, then accents, then case

The order comes in levels, as in Unicode's collation algorithm, which .NET uses through ICU. Texts
are compared by their letters first; only if those are the same do the accents decide, and only
if those are the same too, the case:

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

The options leave levels out: `IgnoreNonSpace` the accents, `IgnoreCase` the case, and
`IgnoreSymbols` the spaces, punctuation and symbols. Ignoring case follows the language too
(`turkish`, `american` and `french` are `tr-TR`, `en-US` and `fr-FR`):

<!-- sample: samples/Sorting.cs ignorecase -->
```csharp
var ignoreCase = CompareOptions.IgnoreCase;
Check("Turkish İ is i, ignoring case",
    string.Compare("İSTANBUL", "istanbul", turkish, ignoreCase) == 0);
Check("but not in English",
    string.Compare("İSTANBUL", "istanbul", american, ignoreCase) != 0);
var loose = CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreCase;
Check("accents ignored",
    french.CompareInfo.IndexOf("Un résumé", "RESUME", loose) == 3);
```

The order is .NET's with ICU, for every character Unicode assigns:

- each culture's own letters, including contractions such as Czech `ch` and Danish `aa`;
- accents compared from the end in French (Canada);
- upper case first in Danish;
- ideographs by pinyin in Chinese, by strokes in Chinese (Taiwan and Hong Kong), in Japan's
  order in Japanese, and with the Hangul syllable of their reading in Korean.

### Numbers in text

`NumericOrdering` compares runs of digits by their value, as ICU does: digits of any script,
leading zeros not counted, a decimal point not part of a number:

<!-- sample: samples/Sorting.cs numeric -->
```csharp
var numeric = CompareOptions.NumericOrdering;
string[] files = { "file10", "file2", "File3", "file1" };
Is("by value", Sorted("en-US", numeric, files), "file1 file2 File3 file10");
Is("digit by digit", Sorted("en-US", CompareOptions.None, files),
    "file1 file10 file2 File3");
Check("leading zeros don't count",
    american.CompareInfo.Compare("file02", "file2", numeric) == 0);
```

### Japanese kana and full-width letters

`IgnoreKanaType` and `IgnoreWidth` treat hiragana and katakana, and the full and half width forms
of letters, digits, punctuation, katakana and Hangul, as the same:

<!-- sample: samples/Sorting.cs kana -->
```csharp
var japanese = CultureInfo.GetCultureInfo("ja-JP").CompareInfo;
var noCase = CompareOptions.IgnoreCase;
Check("hiragana and katakana apart",
    japanese.Compare("あい", "アイ", noCase) < 0);
Check("alike with IgnoreKanaType",
    japanese.Compare("あい", "アイ", noCase | CompareOptions.IgnoreKanaType) == 0);
Check("full width alike with IgnoreWidth",
    japanese.Compare("ＡＢＣ", "abc", noCase | CompareOptions.IgnoreWidth) == 0);
Check("half width katakana found",
    japanese.IndexOf("ファイル名", "ｲﾙ", CompareOptions.IgnoreWidth) == 2);
```

## Upper and lower case

Turkish and Azerbaijani have their own casing: the dotted and dotless i are separate letters, so
`i` becomes `İ`. Code that lowercases a keyword with the current culture breaks in Turkey for that
reason, which is why `ToUpperInvariant` exists:

<!-- sample: samples/Locales.cs turkish -->
```csharp
var turkish = CultureInfo.GetCultureInfo("tr-TR");
Is("Turkish upper case", "istanbul".ToUpper(turkish), "İSTANBUL");
Is("Turkish lower case", "ISPARTA".ToLower(turkish), "ısparta");
Is("invariant upper case", "istanbul".ToUpperInvariant(), "ISTANBUL");
```

## The invariant culture

Text for a file or another program must come out the same wherever the program runs. Pass
`CultureInfo.InvariantCulture` for it. This is where `CurrentCulture` starts. Using
`InvariantCulture` alone leaves out the [named culture tables](#what-it-costs).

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

The invariant culture compares by character code, as .NET's invariant mode does (see
[What differs from .NET](#what-differs-from.net)).

## Formats of your own

Any culture's formats can also be your own. A `NumberFormatInfo` you make starts as a copy of the
invariant one, and every property can be set: separators, signs, group sizes, the currency and
percent symbols and patterns. `ToString`, `TryFormat` and `Parse` given it use them,
with .NET's results:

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

A culture you make with `new CultureInfo("")` or `Clone()` has writable formats of its own (a
`DateTimeFormatInfo` for dates too), and once it is `CurrentCulture`, `ToString()` and `Parse`
without a provider follow it:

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

- A program that never makes a writable `NumberFormatInfo` or `DateTimeFormatInfo` doesn't carry
  the code that reads them: making one is what links it.
- `Console.WriteLine($"{n}")` with an integer and no format writes the digits itself, with `-`,
  whatever the current culture. Give it a format (`{n:D}`) or call `n.ToString()` for the
  culture's negative sign.

## The cultures in the table

The table has about 80 cultures: English, German, French, Spanish, Italian, Portuguese, Dutch, the
Nordic languages, Polish, Czech, Slovak, Hungarian, Romanian, Bulgarian, Greek, Turkish,
Azerbaijani, Russian, Ukrainian, Hebrew, Arabic (Egypt), Hindi, Japanese, Korean, Chinese,
Indonesian, Vietnamese and Malay, in their main countries, and their neutral cultures (`de`,
`zh-Hans`). `CultureInfo.GetCultures` lists them. A name that isn't in the table throws
`CultureNotFoundException`:

<!-- sample: samples/Cultures.cs other -->
```csharp
CultureInfo german = new CultureInfo("de-DE");
Check("a culture from the table", german.EnglishName == "German (Germany)"
    && 1234.5.ToString("N1", german) == "1.234,5");
string? message = Thrown(() => new CultureInfo("@@"));
Check("a name it doesn't know throws", message == "Culture is not supported."
    + " (Parameter 'name')\n@@ is an invalid culture identifier.");
```

`Thrown` is the sample's helper: it runs the lambda in a
[`Catch.Run`](../../concepts/glossary.html#catch.run) and returns the message of what it threw.

Only the Gregorian calendar exists, so cultures whose default calendar is another one (Saudi
Arabia, Thailand, Iran) aren't in the table.

## What it costs

Looking up even one culture by name or number links the shared table for all 81 cultures.
That takes about 35 KB before any sorting tables. On a small target, use
`CultureInfo.InvariantCulture` directly if you only need invariant formatting.

Here are the table sizes in bytes for four small programs built with SDK 0.25.0 in
Release mode on macOS ARM64. These count the table data in the executable. Code, alignment
and memory used at run time cost extra. For example, the first comparison that needs
an ideograph order unpacks it into an array and keeps it for later comparisons.

| What the program does | Culture table | Sorting tables |
|---|---:|---:|
| Uses only `CultureInfo.InvariantCulture` | 0 | 0 |
| Looks up `"de-DE"` and reads its name | 34,697 | 0 |
| Compares two strings with the German culture's `CompareInfo.Compare` | 34,697 | 798,339 |
| Makes the same comparison with `ZeroIdeographOrders` set to `false` | 34,697 | 496,413 |

The switch saves 301,926 bytes of sorting data. It leaves the shared culture table intact.
Chinese, Japanese and Korean then sort ideographs by radical and stroke count.

A program that never sorts Chinese, Japanese or Korean text in its own order can leave those
orders out with a property in its project:

```xml
<ZeroIdeographOrders>false</ZeroIdeographOrders>
```

Even if you set `CurrentCulture` just for formatting, the program can still need the
sorting tables. Calls to `string.Compare`, `CompareTo`, `StartsWith(string)` or `IndexOf(string)`
follow the current culture. For ordinal comparisons, use `string.CompareOrdinal` or `==`
for equality. Those calls alone leave the sorting tables out.

## What differs from .NET

```text
  what you write                      what zero mode does
  ----------------------------------  ---------------------------------------
  CultureInfo.InvariantCulture        the invariant culture
  CultureInfo.CurrentCulture          the invariant culture, until you set it
                                      (not the system's, as .NET would)
  new CultureInfo("de-DE")            German, from the table (writable)
  CultureInfo.GetCultureInfo("de-DE") German, read-only, the same object
                                      each time
  new CultureInfo("sw-KE")            CultureNotFoundException: not in the
                                      table (.NET with ICU knows it)
  x.ToString(provider)                the provider's formats
  "i".ToUpper(turkish)                "İ"
  string.Compare(a, b, turkish,       Turkish order: ı before i
      CompareOptions.None)
  string.Compare(a, b, invariant,     by character code (.NET's invariant
      CompareOptions.None)            mode)
```

- **The invariant culture** still compares by character code, as in .NET's invariant mode (with
  ICU, .NET sorts it in the root order), so programs that don't use cultures stay small. It also
  ignores `NumericOrdering`, as .NET's invariant mode does.
- **Unassigned and private-use characters** sort after all the others.
- **Rare cases:** a few rare runs of combining marks in unusual orders, and a few Japanese
  compatibility characters under `IgnoreCase`, compare differently (the check against .NET
  finds about one text in 300,000).
- **One ICU's snapshot.** The order is a snapshot of one ICU: the one .NET used on the machine
  that generated the tables. macOS, Linux and Windows ship their own ICU, and each version
  changes some rules, so .NET elsewhere can sort rare characters, new emoji or some Asian
  scripts differently. The cultures' formats are a snapshot in the same way.

See also: [Strings without a GC](../../concepts/strings.html) for casing and comparing in the
invariant culture, and [Format text](format-text.html) for .NET's format strings.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/Cultures.cs`, `samples/Locales.cs`, `samples/Sorting.cs` and
  `samples/CustomFormats.cs` run the examples on this page.
- `scripts/gen-cultures` regenerates the culture table and the sorting tables, reading the
  orders from .NET's own comparisons. Running it on another machine can change the tables: the
  generated `CollationData.cs` names the ICU they came from.
- `scripts/cultures-check/check-cultures.sh` compares every culture in the table with .NET's.
- `scripts/collation-check/check-collation.sh` compares millions of random texts in every
  culture with .NET's: comparing, `IsPrefix`, `IsSuffix`, `IndexOf` and `LastIndexOf`.
- `scripts/culture-check/check-culture.sh` compares formats of your own with .NET's over
  millions of values.
- With `./build.sh`, `ZeroIdeographOrders=false` is bflat's
  `--feature Zero.Globalization.IdeographOrders=false`.
