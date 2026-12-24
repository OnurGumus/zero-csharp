---
title: Sort text in a language's order
index: 10
---

# Sort text in a language's order

You have a list of names to show to a reader, and it must be in the order they know from a
dictionary. That order depends on the language. A Swedish dictionary has `ö` after `z`. A German one
puts `ö` next to `o`.

If you can change the list, sort it in place. If you need the original order too,
[sort a temporary copy](#the-same-words-in-several-languages).

## Sort in a function that runs often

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

## Why a simple sort isn't enough

Sorting by character code puts the ASCII capital letters before the lowercase ones,
so `"Zebra"` comes before `"apple"`. It also puts `ö` after `z` even for a German reader.

This happens easily in a zero program. It starts with the invariant culture, and that culture compares
by character code here. So `string.Compare(a, b)` and `Sort()` without a comparison do the same, until
you pass a culture or
[set `CultureInfo.CurrentCulture`](use-cultures-and-sort-text.html#set-the-culture-once). Once you set
it, `string.Compare(a, b)`, `CompareTo`, `StartsWith` and `IndexOf` use its order.

Sorting by character code is the right choice when no person reads the result, for example to find
words quickly. Use `string.CompareOrdinal` for that.

## The same words in several languages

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

Open a [temporary scope](../memory/temporary-scopes-newer.html) for each copy.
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
[object scope](../memory/run-dotnet-code-in-an-arena.html) for a copy.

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

## Ignore case or accents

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

## Japanese kana, and full-width letters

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
- **Accents and other marks.** With the Arabic culture (`ar`) and `IgnoreCase`,
  zero distinguishes `"بٍ"` (the letter beh with the mark `U+064D`) from `"ب"`.
  On macOS, .NET 11 treats them as equal. With `IgnoreNonSpace` both treat them as equal.
- **Other differences.** Some Japanese characters compare differently with `IgnoreCase`.
  Searches with `IgnoreSymbols` can also differ from .NET.
- **Versions.** .NET takes its order from ICU, a library that comes with the system. The tables here
  are a copy from one version of it. .NET on another system can sort rare characters, new emoji or
  some Asian scripts differently.

See also: [Format numbers and dates for a culture](use-cultures-and-sort-text.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_sorting` runs both versions of these examples. After one warm-up
  round it checks that another 100 rounds leave no extra allocated bytes.
- `samples/Sorting.cs` checks the language rules and comparisons of long strings.
- `scripts/gen-cultures` makes the sorting tables from .NET's own comparisons. Running it on another
  machine can change them. The generated `CollationData.cs` names the ICU they came from.
- `scripts/collation-check/check-collation.sh` compares millions of random texts in every culture with
  .NET's: comparing, `IsPrefix`, `IsSuffix`, `IndexOf` and `LastIndexOf`.
- With `./build.sh`, `ZeroIdeographOrders=false` is bflat's
  `--feature Zero.Globalization.IdeographOrders=false`.
