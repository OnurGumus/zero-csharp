---
title: Sort text in a language's order
index: 10
---

# Sort text in a language's order

You have a list of names to show to a reader, and it must be in the order they know from a
dictionary. That order depends on the language. A Swedish dictionary has `ö` after `z`. A German one
puts `ö` next to `o`.

Give `Sort` a comparison that uses the reader's **culture**, the .NET name for the rules of a language
and country:

```csharp no-sample
using System;
using System.Collections.Generic;
using System.Globalization;

var swedish = CultureInfo.GetCultureInfo("sv-SE");
var words = new List<string> { "zon", "öl", "ost" };
words.Sort((a, b) =>
    string.Compare(a, b, swedish, CompareOptions.None));
Console.WriteLine(string.Join(" ", words));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Globalization

let swedish = CultureInfo.GetCultureInfo("sv-SE")
let words =
    [ "zon"; "öl"; "ost" ]
    |> List.sortWith (fun a b ->
        String.Compare(a, b, swedish, CompareOptions.None))
Console.WriteLine(String.Join(" ", words))
```

```text
ost zon öl
```

With `de-DE` instead of `sv-SE`, the result is `öl ost zon`.

`string.Compare` returns a negative number if `a` comes first, a positive number if `b` comes first,
and 0 if the two are equal. The results are .NET's.

### Sort in a function that runs often

The comparison above uses the local variable `swedish`. For that, C# makes a new object each time the line runs.
[Zero mode](../../concepts/glossary.html#zero-mode) has no garbage collector, so these objects stay in memory until
the program ends. Put the culture and the comparison where they are made only once:

```csharp no-sample
using System;
using System.Collections.Generic;
using System.Globalization;

static class Program
{
    static readonly CultureInfo s_swedish =
        CultureInfo.GetCultureInfo("sv-SE");

    static readonly Comparison<string> s_bySwedish =
        static (a, b) =>
            string.Compare(a, b, s_swedish, CompareOptions.None);

    static void SortNames(List<string> names) => names.Sort(s_bySwedish);

    static void Main()
    {
        var names = new List<string> { "zon", "öl", "ost" };
        SortNames(names);
        Console.WriteLine($"{names[0]} {names[1]} {names[2]}");
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Collections.Generic
open System.Globalization

let swedish = CultureInfo.GetCultureInfo("sv-SE")
let bySwedish =
    Comparison<string>(fun a b ->
        String.Compare(a, b, swedish, CompareOptions.None))

let sortNames (names: List<string>) = names.Sort(bySwedish)

let names = List<string>()
names.Add("zon")
names.Add("öl")
names.Add("ost")
sortNames names
Console.WriteLine(String.Join(" ", names))
```

```text
ost zon öl
```

<div class="lang-text" data-lang="csharp">

`s_bySwedish` is a static field, so the comparison is made only once. `Sort` changes the list itself and makes no
copy. So 100 calls leave nothing in memory. With the lambda from the first program, each call leaves 72 bytes.

</div>

<div class="lang-text" data-lang="fsharp">

`bySwedish` is a value of the module, so it is made only once. `Sort` changes the list itself and makes no copy. So
100 calls leave nothing in memory. `List.sortWith` makes a new list, and leaves 192 bytes for each call with these
three words.

</div>

This is so for short names. Comparing two texts of more than 64 letters in a culture's order takes memory that isn't
freed, about 3,000 bytes for each comparison. With accents, that begins at about half the length. If you sort such
texts often, call `SortNames` in an [object scope](../memory/run-dotnet-code-in-an-arena.html).

## Why a simple sort isn't enough

Without a culture, text is compared by the codes of its characters. In that order all capital letters
come before all small ones, so `"Zebra"` comes before `"apple"`. All letters with accents come after
`z`.

This happens easily in a zero program. It starts with the invariant culture, and that culture compares
by character code here. So `string.Compare(a, b)` and `Sort()` without a comparison do the same, until
you pass a culture or
[set `CultureInfo.CurrentCulture`](use-cultures-and-sort-text.html#set-the-culture-once). Once you set
it, `string.Compare(a, b)`, `CompareTo`, `StartsWith` and `IndexOf` use its order.

Sorting by character code is the right choice when no person reads the result, for example to find
words quickly. Use `string.CompareOrdinal` for that.

## The same words in several languages

These lines are from a test program. `Sorted(culture, words)` sorts the words in that culture and joins
them with spaces. `Is(name, actual, expected)` checks the result, so the last text in each line is what
you get:

<!-- sample: samples/Sorting.cs sorting -->
```csharp
string[] words = { "ılık", "ilaç", "çay", "cami", "ısı", "İzmir" };
Is("Turkish", Sorted("tr-TR", words), "cami çay ılık ısı ilaç İzmir");
Is("English", Sorted("en-US", words), "cami çay ilaç İzmir ılık ısı");
Is("Swedish", Sorted("sv-SE", "öl", "zon", "ost"), "ost zon öl");
Is("German", Sorted("de-DE", "öl", "zon", "ost"), "öl ost zon");
Is("pinyin", Sorted("zh-CN", "中国", "北京", "上海"), "北京 上海 中国");
```

Turkish has `ı` as a letter of its own before `i`, so `ılık` comes before `ilaç`. English
puts `ı` after `i` instead. Chinese is sorted by pinyin, the way words are written with Latin
letters.

This is the part of `Sorted` that sorts. It uses the culture's `CompareInfo`, the object that
`string.Compare` uses inside:

<!-- sample: samples/Sorting.cs sort-copy -->
```csharp
var compare = CultureInfo.GetCultureInfo(culture).CompareInfo;
string[] sorted = new string[words.Length];
for (int i = 0; i < words.Length; i++)
    sorted[i] = words[i];
new Span<string>(sorted).Sort((a, b) => compare.Compare(a, b, options));
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** It makes a copy of the array and a lambda, and `Sorted` then makes strings. Sort the array itself if you can, with a comparison that is [made only once](#sort-in-a-function-that-runs-often). If you need the copy, free it with an [object scope](../memory/run-dotnet-code-in-an-arena.html).

</div>

To sort an array, take a `Span<string>` over it, as here. A
[span](../../concepts/glossary.html#span) is a view of the array, so this sorts the array itself.

## Ignore case or accents

`CompareOptions` tells the comparison what to ignore:

| Option | Ignores |
|---|---|
| `IgnoreCase` | the difference between small and capital letters |
| `IgnoreNonSpace` | accents |
| `IgnoreSymbols` | spaces, punctuation and symbols |

Combine them with `|`. The options work for searching too. Here `turkish`, `american` and `french` are
`tr-TR`, `en-US` and `fr-FR`:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `IndexOf` with a culture leaves about 540 bytes here. `string.Compare` leaves nothing for short texts. Search in an [object scope](../memory/run-dotnet-code-in-an-arena.html), and return the number.

</div>

The first two lines show that ignoring case also depends on the language. The capital of `i` is `İ` in
Turkish and `I` in English.

### Which difference counts most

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

## Sort numbers inside text by their value

File names often contain numbers, and people expect `file2` before `file10`. Character by character,
`1` comes before `2`, so `file10` would be first. `CompareOptions.NumericOrdering` compares the whole
number:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `Sorted` makes a copy and strings, as [above](#the-same-words-in-several-languages). `Compare` alone makes nothing here. Pass `NumericOrdering` to a comparison that is [made only once](#sort-in-a-function-that-runs-often).

</div>

Zeros in front don't count, and the digits can be from any script. A decimal point isn't part of a
number, so `1.5` comes before `1.10`: 5 is less than 10.

`NumericOrdering` needs a culture with a language. The invariant culture ignores it, as .NET's
invariant mode does.

## Japanese kana, and full-width letters

Japanese has two sets of kana, hiragana and katakana, for the same sounds. Many characters also exist
in a wide and a narrow form. `IgnoreKanaType` treats the two kana sets as the same. `IgnoreWidth`
does that for the wide and narrow forms of letters, digits, punctuation, katakana and Hangul:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `GetCultureInfo` leaves about 70 bytes and `IndexOf` about 320 here. Look up the culture once, and search in an [object scope](../memory/run-dotnet-code-in-an-arena.html).

</div>

## Special rules of some languages

You get all of these by choosing the culture. They are .NET's rules:

- Czech treats `ch` as one letter, after `h`. Danish treats `aa` as `å`, at the end of the alphabet,
  and puts capital letters first.
- French as used in Canada compares accents from the end of the word.
- Chinese characters are sorted by pinyin in China, and by the number of strokes in Taiwan and Hong
  Kong. Japanese has its own order for them. In Korean they are sorted with the Hangul syllable of
  their reading.

<a id="leave-out-the-chinese-japanese-and-korean-orders"></a>

## Leave out the Chinese, Japanese and Korean orders

The tables for sorting add up to 800 KB to a program that uses them
([sizes](use-cultures-and-sort-text.html#what-it-costs)). About 300 KB of that is for Chinese
characters in the order of these languages. If you never sort such text, leave them out with a property
in the project file:

```xml
<ZeroIdeographOrders>false</ZeroIdeographOrders>
```

Chinese characters are then sorted by radical (the main part of the character) and the number of
strokes. All other languages stay the same.

The first comparison that needs one of these orders also unpacks it into memory and keeps it for the
next comparisons.

## Differences from .NET

- **The invariant culture** compares by character code, as .NET's invariant mode does. In its usual
  mode, .NET sorts the invariant culture in a general order for all languages. This keeps programs
  small that don't use cultures.
- **Characters without a meaning in Unicode**, and those for private use, come after all others.
- **Rare cases.** Unusual combinations of several accents, and a few Japanese characters with
  `IgnoreCase`, can compare differently. A check against .NET finds about one such text in 300,000.
- **Versions.** .NET takes its order from ICU, a library that comes with the system. The tables here
  are a copy from one version of it. .NET on another system can sort rare characters, new emoji or
  some Asian scripts differently.

See also: [Format numbers and dates for a culture](use-cultures-and-sort-text.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/Sorting.cs` runs the examples on this page, except the first program.
- `scripts/gen-cultures` makes the sorting tables from .NET's own comparisons. Running it on another
  machine can change them. The generated `CollationData.cs` names the ICU they came from.
- `scripts/collation-check/check-collation.sh` compares millions of random texts in every culture with
  .NET's: comparing, `IsPrefix`, `IsSuffix`, `IndexOf` and `LastIndexOf`.
- With `./build.sh`, `ZeroIdeographOrders=false` is bflat's
  `--feature Zero.Globalization.IdeographOrders=false`.
