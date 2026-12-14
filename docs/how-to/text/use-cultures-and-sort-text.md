---
title: Use cultures and sort text
index: 9
---

# Use cultures and sort text

A program that formats a number for a person and the same number for a file has to know which rules
each one uses: in German, 1234.5 is written `1.234,5`. .NET handles this with cultures, and code
that must not depend on where it runs passes `CultureInfo.InvariantCulture` everywhere. Zero mode has
both: the invariant culture, which costs nothing, and about 80 common cultures built from .NET's own
data, which a program carries only if it asks for one by name.

The invariant culture works as in .NET, and `CurrentCulture` starts as the invariant culture:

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

## Built-in cultures

`new CultureInfo("de-DE")` and `CultureInfo.GetCultureInfo("de-DE")` give the culture's numbers,
dates, names and casing, as .NET gives them with ICU:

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

Making a culture current makes it the default for `ToString()`, `Parse`, `ToUpper()` and
`string.Compare`, on that thread:

<!-- sample: samples/Locales.cs current -->
```csharp
CultureInfo.CurrentCulture = turkish;
Is("ToUpper() follows the current culture", "i".ToUpper(), "İ");
Is("so does char.ToUpper", char.ToUpper('i').ToString(), "İ");
Is("and number text", 1.5.ToString(), "1,5");
Check("and string.Compare", string.Compare("ılık", "ilaç") < 0);
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
```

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
  string.Compare(a, b, turkish)       Turkish order: ı before i
  string.Compare(a, b, invariant)     by character code (.NET's invariant
                                      mode)
```

Only the Gregorian calendar exists, so cultures whose default calendar is another one (Saudi Arabia,
Thailand, Iran) aren't in the table. `scripts/cultures-check/check-cultures.sh` compares every
culture in the table with .NET's, and `scripts/gen-cultures` regenerates it.

## Sorting in a language's order

Sorting by character code puts every capital before every small letter (`"Zebra"` before
`"apple"`), and every accented letter after `z`. Each language also has its own alphabet: Turkish
has a dotless `ı` before `i`, Swedish puts `ö` after `z` where German sorts it with `o`, Czech puts
`ch` after `h`, and Chinese sorts by pinyin. A list sorted by code looks wrong to all of them.

A culture from the table compares in its own order: `string.Compare(a, b, culture)`, its
`CompareInfo`, and, once you make it current, `string.Compare(a, b)`, `CompareTo`, `StartsWith` and
`IndexOf`:

<!-- sample: samples/Sorting.cs sorting -->
```csharp
string[] words = { "ılık", "ilaç", "çay", "cami", "ısı", "İzmir" };
Is("Turkish", Sorted("tr-TR", words), "cami çay ılık ısı ilaç İzmir");
Is("English", Sorted("en-US", words), "cami çay ilaç İzmir ılık ısı");
Is("Swedish", Sorted("sv-SE", "öl", "zon", "ost"), "ost zon öl");
Is("German", Sorted("de-DE", "öl", "zon", "ost"), "öl ost zon");
Is("pinyin", Sorted("zh-CN", "中国", "北京", "上海"), "北京 上海 中国");
```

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
`IgnoreSymbols` the spaces, punctuation and symbols. Ignoring case follows the language too:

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

The order is .NET's with ICU, for every character Unicode assigns: each culture's own letters
(contractions such as Czech `ch` and Danish `aa`), accents compared from the end in French
(Canada), upper case first in Danish, ideographs by pinyin in Chinese, by strokes in Chinese
(Taiwan and Hong Kong), in Japan's order in Japanese, and with the Hangul syllable of their reading
in Korean. The tables come from `scripts/gen-cultures`, which reads them from .NET's own comparisons,
and `scripts/collation-check/check-collation.sh` compares millions of random texts in every culture
with .NET's: comparing, `IsPrefix`, `IsSuffix`, `IndexOf` and `LastIndexOf`.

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

```text
  what costs what
  ------------------------------------  ----------------------------------
  a program that never compares with    nothing: the tables aren't linked
  a culture from the table
  one that does, or that sets           about 740 KB of tables, read in
  CurrentCulture to one and calls
                                        place; the ideograph orders are
                                        unpacked (up to 0.5 MB) the first
  string.Compare or CompareTo           time ideographs are compared
  ZeroIdeographOrders false             about 300 KB less: Chinese,
                                        Japanese and Korean sort
                                        ideographs by radical and strokes,
                                        as the other cultures do
```

A program that never sorts Chinese, Japanese or Korean text in its own order can leave those
orders out with a property in its project:

```xml
<ZeroIdeographOrders>false</ZeroIdeographOrders>
```

(With `./build.sh`, it's bflat's `--feature Zero.Globalization.IdeographOrders=false`.)

Setting `CurrentCulture` only to format numbers and dates still links the tables if the program
calls `string.Compare`, `CompareTo`, `StartsWith(string)` or `IndexOf(string)`: those follow the
current culture, as in .NET, so they have to be able to sort in it. Code that wants the order of
character codes and none of that cost calls `string.CompareOrdinal`, or `==` for equality.

What differs from .NET: the invariant culture still compares by character code, as in .NET's
invariant mode (with ICU, .NET sorts it in the root order), so programs that don't use cultures
stay small (and ignores `NumericOrdering`, as .NET's invariant mode does). Unassigned and private-use
characters sort after all the others. And a few rare runs of combining marks in unusual orders, and
a few Japanese compatibility characters under `IgnoreCase`, compare differently (the check finds
about one text in 300,000).

The order is a snapshot of one ICU: the one .NET used on the machine that ran
`scripts/gen-cultures` (the generated `CollationData.cs` names it). macOS, Linux and Windows ship
their own ICU, and each version changes some rules, so .NET elsewhere can sort rare characters, new
emoji or some Asian scripts differently, and running the generator elsewhere can change the tables.
The cultures' formats are a snapshot in the same way.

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
without a provider follow it. `CurrentCulture` and `CurrentUICulture` follow the
[async operation](../concurrency/use-async-and-await.html#keep-a-value-across-awaits).
A child inherits both. Changing either setting in the child leaves the caller's
setting alone, even if they resume on the same fiber.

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

A program that never makes a writable `NumberFormatInfo` or `DateTimeFormatInfo` doesn't carry the
code that reads them: making one is what links it. `Console.WriteLine($"{n}")` with an integer and no
format writes the digits itself, with `-`, whatever the current culture; give it a format
(`{n:D}`) or call `n.ToString()` for the culture's negative sign.
`scripts/culture-check/check-culture.sh` compares formats of your own with .NET's over millions of
values.

See also: [Strings without a GC](../../concepts/strings.html) for casing and comparing in the
invariant culture, and [Format text](format-text.html) for .NET's format strings.
