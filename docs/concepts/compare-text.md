---
title: Change case and compare text
index: 14
---

# Change case and compare text

People type `README.md` and `readme.MD` and mean the same file. An HTTP header may arrive as
`Content-Type` or `content-type`. To handle such text you change its case or compare it without
looking at case. .NET's methods for this are all here, with .NET's results: `ToUpper`, `ToLower`,
and the comparing methods that take a `StringComparison`.

This page shows how to use them, what happens when you don't say how to compare, and how to do it
without making a new string.

## Compare without looking at case

Pass `StringComparison.OrdinalIgnoreCase`. In the examples on this page, `Check` is a small
function of the sample program. It takes a name and a condition, and reports a failure if the
condition is false. So each line below is true. The methods have the same names in F#:

<!-- sample: samples/Casing.cs compare -->
```csharp
Check("Equals ignoring case", string.Equals("README.md", "readme.MD",
    StringComparison.OrdinalIgnoreCase));
Check("StartsWith", "Content-Type: text/html"
    .StartsWith("content-type", StringComparison.OrdinalIgnoreCase));
Check("IndexOf", "Hello World"
    .IndexOf("WORLD", StringComparison.OrdinalIgnoreCase) == 6);
Check("Contains",
    "Zero C#".Contains("c#", StringComparison.CurrentCultureIgnoreCase));
Check("Compare ignoring case", string.Compare("apple", "APPLE",
    StringComparison.InvariantCultureIgnoreCase) == 0);
// The culture compares by character code, as .NET's invariant mode.
Check("capitals first", string.Compare("Banana", "apple") < 0);
```

`Equals`, `Compare`, `StartsWith`, `EndsWith`, `Contains`, `IndexOf`, `LastIndexOf` and
`GetHashCode` all take a `StringComparison`. These are its values:

| `StringComparison` | How it compares |
|---|---|
| `Ordinal` | By the number of each character. `A` to `Z` come before `a` to `z`, so `"Banana"` is before `"apple"`. |
| `OrdinalIgnoreCase` | The same, after changing both texts to upper case. |
| `InvariantCulture` | The same as `Ordinal`. .NET does this too when it runs in its invariant mode. |
| `CurrentCulture` | The same as `Ordinal`, until the program sets a culture. Then in the order of that language. |
| `InvariantCultureIgnoreCase`, `CurrentCultureIgnoreCase` | Like the two above, without looking at case. |

A **culture** is .NET's word for the rules of a language and region: how it writes numbers and
dates, and how it sorts words. The **invariant culture** is the neutral one that belongs to no
language.

For file names, headers, keys and commands, use the two `Ordinal` values. They give the same
answer whatever the culture is.

### When you don't pass a StringComparison

As in .NET, methods differ in what they do when you leave it out:

| Call | How it compares |
|---|---|
| `StartsWith`, `EndsWith`, `IndexOf`, `LastIndexOf` with a `string` | By the current culture |
| `Contains` with a `string` | By the number of each character, always |
| any of them with a `char` or a `Rune` | By the number of each character, always |

## Set the culture

When a zero program starts, `CultureInfo.CurrentCulture` is the invariant culture. .NET instead
starts with the culture of the user's system. So the same zero program formats and compares in
the same way on every machine, until it chooses a culture itself.

About 80 cultures are built in (`de-DE`, `tr-TR`, `ja-JP` and so on), with .NET's own data for
numbers, dates, case and sort order. A program contains that data only if it asks for a culture
by name.
[Format numbers and dates for a culture](../how-to/text/use-cultures-and-sort-text.html) shows how, and lists
them.

## Change case

`ToUpper` and `ToLower` follow the current culture. `ToUpperInvariant` and `ToLowerInvariant`
don't, so prefer them for text that isn't shown to people:

<!-- sample: samples/Casing.cs casing -->
```csharp
Check("ToUpper", "Grüße, Ελλάδα!".ToUpper() == "GRÜßE, ΕΛΛΆΔΑ!");
Check("ToLower", "ÇAĞRI".ToLowerInvariant() == "çağri");
Check("one char to one: ß stays", "ß".ToUpperInvariant() == "ß");
Check("surrogate pairs", "𐐨".ToUpperInvariant() == "𐐀");
string done = "ALREADY";
Check("unchanged is the same string",
    ReferenceEquals(done.ToUpperInvariant(), done));
```

<div class="leak-note">

⚠️ **Each changed text is a new string.** If you only need to print it, call
`ToUpper()` or `ToLowerInvariant()` and print the result inside `Temporary.Open()`,
as in [Print an order](strings.html#print-an-order-before-the-scope-closes).
This needs a newer build than SDK 0.27.0. To avoid creating a string at all,
[write into a buffer](#change-case-without-a-new-string).

</div>

Two details, both as in .NET:

- Every character becomes exactly one character. The German `ß` therefore stays `ß` and doesn't
  become `SS`.
- If nothing changes, you get the same string back, and no memory is used. Otherwise you get a new
  string, which lives [as long as any new string](strings.html#which-operations-make-a-new-string).

`TextInfo.ToTitleCase` starts each word with a capital letter. Words in capitals stay as they
are, and an apostrophe doesn't start a new word. In this sample, `text` is a culture's
`TextInfo`:

<!-- sample: samples/Casing.cs title -->
```csharp
Check("title case", text.ToTitleCase("the lord of the rings")
    == "The Lord Of The Rings");
Check("acronyms stay",
    text.ToTitleCase("NASA and the ESA") == "NASA And The ESA");
Check("apostrophes", text.ToTitleCase("it's o'neil") == "It's O'neil");
```

Here too, each call makes a new string when something changes.

<a id="comparers-and-casing-into-a-buffer"></a>

## Dictionaries and sorting

A dictionary or a sort needs the comparison as an object. `StringComparer` has them:

- `new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)` finds `"KEY"` when you stored
  `"Key"`.
- `list.Sort(StringComparer.Ordinal)` sorts by the number of each character.
- `StringComparer.Create(culture, ignoreCase)` compares by the rules of a culture.
- `StringComparer.CurrentCulture` uses the culture that is current at the moment you ask for it.
  It doesn't change when the program sets another one later. This is also what .NET does.

`CompareInfo`, which you get from a culture, takes `CompareOptions`, as in .NET.

## Change case without a new string

In a loop you may not want a new string for every word. The versions for
[spans](glossary.html#span) write the result into a buffer that you give them, and return how many
characters they wrote. If the buffer is too small, they return -1. Comparing two spans needs no
buffer at all:

<!-- sample: samples/Casing.cs spans -->
```csharp
Span<char> buffer = stackalloc char[32];
ReadOnlySpan<char> word = "straße";
int length = word.ToUpperInvariant(buffer);
Check("into a buffer", buffer.Slice(0, length).SequenceEqual("STRAßE"));
Check("too small", word.ToUpperInvariant(buffer.Slice(0, 3)) == -1);
Check("span comparison",
    word.Equals("STRASSE", StringComparison.OrdinalIgnoreCase) == false
    && word.StartsWith("STR", StringComparison.OrdinalIgnoreCase));
```

In a function of your own, make the buffer with `stackalloc`. It then belongs to the method, and its
memory is free again when the method returns. This one prints a word of up to 32 characters in upper
case:

```csharp no-sample
static void PrintUpper(ReadOnlySpan<char> word)
{
    Span<char> buffer = stackalloc char[32];
    int length = word.ToUpperInvariant(buffer);
    if (length < 0)
        Console.WriteLine("The word is too long.");
    else
        Console.WriteLine(buffer.Slice(0, length));
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let printUpper (word: string) =
    let buffer = Span.stackalloc<char> 32
    let length = word.AsSpan().ToUpperInvariant(buffer)
    if length < 0 then
        Console.WriteLine("The word is too long.")
    else
        Console.WriteLine(Span.asReadOnly (buffer.Slice(0, length)))
```

Call it a million times, and the program uses no more memory than after the first call. With
`Console.WriteLine(word.ToUpperInvariant())`, each call for `straße` leaves a string of 34 bytes.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples are in `samples/Casing.cs`. `scripts/text-check` compares casing, comparing and
`Rune` with .NET's over every character and millions of strings.
