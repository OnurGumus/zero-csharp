---
title: Strings without a GC
index: 3
---

# Strings without a GC

A counter prints `n=1`, then `n=2`, then `n=3`. Does it need to keep a
copy of the previous lines? The terminal has already received them. Yet
a program that builds a new string for each line on the ordinary heap in
[zero mode](glossary.html#zero-mode) leaves that memory allocated.

```text
What the user sees       What the program needs after printing
n=1                      the next number
n=2                      the next number
n=3                      the next number
```

Where the text goes determines how to write the code.

- **Show it once.** In C#, pass the interpolated text directly to
  `Console.WriteLine`. It can write the pieces without building the whole
  string first. Assigning that text to a string variable first creates a
  string even though the screen looks the same.
- **Read part of it.** A span is a view of existing characters. Use one to
  parse the number while the original text is available.
- **Keep it for a report.** Make a string in an arena that lasts until you
  print the report. [Keep a string](../how-to/memory/keep-a-string.html)
  shows why saving a view of a reusable buffer can lose the answer.

## What allocates

| Code | Allocates? | Where a new string goes |
|---|---|---|
| `==`, `Length`, `s[i]`, `IndexOf`, `StartsWith`, `Contains`, `switch` on a string | no | |
| `s.AsSpan(i, n)`, `s.AsSpan().Trim()`, `Split` on a span | no | it is a view of `s` |
| `Console.WriteLine($"...")` | no | straight to the output |
| a call that changes nothing, such as `"hi".Trim()` | no | it returns the same string |
| `a + b`, `$"..."` stored in a `string`, `string.Format`, `ToString("F2")`, `Substring`, `Split`, `Trim`, `Replace`, `ToUpper` | yes | the heap, never freed; or the arena of an open object scope |
| `Str.Format(arena, $"...")`, `Str.Concat(arena, a, b)`, F#'s `arena.Sprintf` | yes | the arena you name |

The allocating calls in the fifth row work with .NET's results and format strings (see
[Format text](../how-to/text/format-text.html#nets-format-strings-tostring-string.format-and-tryformat)).
Outside an object scope, the new strings stay on the heap. That is fine for strings made
once, and for a program that runs and ends. In F#, `sprintf` and an interpolated string are the
same: a string on the heap for good.

For a long-running loop, pick one of the three approaches below. The SDK can also
[check a method at build time](../how-to/memory/check-a-method-never-allocates.html#other-library-calls)
with `[NoAlloc]`. It warns even if a call allocates only for some inputs, as `string.Trim()`
does, or reaches culture-specific code the check can't follow, as `s.StartsWith("ab")`
does. Both `s.AsSpan().Trim()` and `s.AsSpan().StartsWith("ab")` pass.

### Read through a span instead

A [span](glossary.html#span) (`ReadOnlySpan<char>`) is a view of characters that something else
owns. Taking one allocates nothing. `s.AsSpan(i, n)` takes the place of `s.Substring(i, n)`, and
`Split` on a span gives each part as a `Range` into the original text:

<!-- sample: samples/Strings.cs split -->
```csharp
int parts = 0;
ReadOnlySpan<char> csv = "x,y,z";
foreach (Range part in csv.Split(',')) // no allocation
    if (!csv[part].IsEmpty)
        parts++;
Check("Split count", parts == 3);
```

<div class="fs-alt"></div>

<!-- sample: samples/Strings.fs split -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let mutable parts = 0
for part in "x,y,z".Split(',') do
    parts <- parts + 1
check "Split count" (parts = 3)
```

`parts` ends up 3, and no string was made. (The F# example uses `string`'s own `Split`, which
makes each part as a new string, as it does in .NET.) [Spans](#spans-reading-without-allocating)
below lists what else works on spans.

### Build the string in an arena

When you need a real `string`, to store it or to pass it to something that takes one, build it
in an [arena](glossary.html#arena): a block of memory that frees everything in it at once.
`Str.Format(arena, $"...")` formats into the arena. In F#, `arena.Sprintf` does the same, as
`sprintf` would:

<!-- sample: samples/Strings.cs real-string -->
```csharp
string? s = Str.Format(s_arena, $"n={5}");
Check("Length", s!.Length == 3);
Check("indexer", s[0] == 'n' && s[2] == '5');
unsafe
{
    // SAFETY: s has Length chars plus a terminator.
    fixed (char* p = s)
        Check("null-terminated like a literal", p[3] == '\0');
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Strings.fs real-string -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let s = arena.Sprintf "n=%d" 5
check "Length" (s.Length = 3)
check "indexer" (s[0] = 'n' && s[2] = '5')
check "null-terminated like a literal" (terminator s = '\000')
```

`s` is `"n=5"`, an ordinary string that works anywhere a string does. It is freed when the arena
is reset. [Strings in an arena](#strings-in-an-arena) has the rest.

### Run ordinary string code in an object scope

An [object scope](glossary.html#object-scope) is a `using` block inside which every `new` takes
its memory from an arena. String code inside it stays as it is, and its strings are freed when
the block ends:

```csharp no-sample
Arena frame = Arena.Create(4096);
Arena.ObjectScope objects;
// SAFETY: nothing made in the block is used after it.
unsafe { objects = frame.OpenObjectScope(); }
using (objects)
{
    string line = "  apple, 3 ".Trim();   // a new string, in frame
    Console.WriteLine(line.ToUpper());     // prints APPLE, 3
}   // both strings are freed here
```

[Run ordinary .NET code in an arena](../how-to/memory/run-dotnet-code-in-an-arena.html) explains
object scopes, and how to keep a result past the block.

### Which one

| You have | Use |
|---|---|
| text you only read, search or cut up | a span |
| a string you keep, or pass to code that takes `string` | `Str.Format` or `Str.Concat` into an arena |
| existing .NET code you don't want to change | an object scope around it |

<a id="console-formatting-straight-to-stdout"></a>

## Write to the console without a string

`Console.WriteLine($"...")` in C# builds no string. Each hole is formatted straight into the
console's output buffer:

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

Both print:

```text
item    |  qty|    price
apple   |    3|     1.25
melon   |   12|     0.50
```

Holes take every number type, `bool`, `char`, strings and spans, with an optional alignment
(`{x,8}`, `{x,-8}`) and one of .NET's format strings (`{x:X4}`, `{x:F2}`, `{x:N0}`), with .NET's
output. `printf`'s specifiers take the same widths: `%-8s`, `%5d`, `%9.2f`. F#'s `printf` formats
in a small buffer of its own that it takes back as it returns
([what printf leaves behind](../how-to/fsharp/write-fsharp.html#what-printf-leaves-behind)).
[Format text](../how-to/text/format-text.html) covers the details.

Text goes out as UTF-8. `Console.Write` shows what it has at once, as in .NET.

## Spans: reading without allocating

`string`'s own `Trim`, `Split`, `Substring` and `Replace` make new strings, as in .NET. The span
versions have the same names as .NET's `System.MemoryExtensions` and allocate nothing. They answer
with a span over the original characters, or a `Range` into them:

| .NET code that allocates | Span code that doesn't |
|---|---|
| `s.Substring(i, n)` | `s.AsSpan(i, n)` |
| `s.Trim()` | `s.AsSpan().Trim()` |
| `foreach (string p in s.Split(','))` | `foreach (Range r in s.AsSpan().Split(','))`, then `s.AsSpan()[r]` |
| `string[] parts = s.Split(',')` | `s.AsSpan().Split(ranges, ',')`, into a `Span<Range> ranges = stackalloc Range[8]` |
| `s.ToUpperInvariant()` | `s.AsSpan().ToUpperInvariant(buffer)` (see [Change case and compare](#change-case-and-compare)) |
| `s.Replace('-', '+')` | `chars.Replace('-', '+')` in place, or into another span |

Every string converts to a `ReadOnlySpan<char>` on its own, so any span parameter takes a string.
A null string acts as an empty one. F# converts a string to a span where a method takes one,
through the same conversion (`op_Implicit`).

`Split` and `SplitAny` into a `Span<Range>` take .NET's `StringSplitOptions`. The other span
members, which work as in .NET:

| For | Members |
|---|---|
| comparing | `SequenceEqual`, `SequenceCompareTo`, `StartsWith`, `EndsWith`, `CommonPrefixLength` |
| searching | `IndexOf`, `LastIndexOf`, `Contains`, `Count` |
| searching for any of several | `IndexOfAny`, `IndexOfAnyExcept`, `IndexOfAnyInRange`, and their `LastIndexOf…` and `Contains…` forms |
| trimming | `Trim`, `TrimStart`, `TrimEnd`, with whitespace or with given characters |
| reading in pieces | `Split`, `SplitAny`, `EnumerateLines`, `EnumerateRunes` |
| other | `Replace`, `IsWhiteSpace` |

The searches work on spans of any type, not only `char`: `ReadOnlySpan<int>.Contains(7)`.
`MemoryMarshal` has .NET's `Cast`, `AsBytes`, `Read`, `Write`, `TryRead`, `TryWrite` and `AsRef`,
to see a span's bytes as other types in place.

## New strings

`string` has .NET 11's members that make a new string: `Trim`, `TrimStart` and `TrimEnd`, `Split`,
`Replace`, `ReplaceLineEndings`, `Insert`, `Remove`, `PadLeft`, `PadRight`, `Join` and `Concat`,
with their overloads and .NET's answers.

- A call that changes nothing returns the string itself and allocates nothing, as in .NET.
- A new string goes where `+` puts one: on the heap for good, or, inside an
  [object scope](../how-to/memory/run-dotnet-code-in-an-arena.html), in that scope's arena,
  which frees it with everything else.

So `s.Trim()` or `line.Split(',')` in a loop that runs for the program's life should either work
on spans (`s.AsSpan().Trim()`, `line.AsSpan().Split(',')`) or put each round's strings in an
arena it resets.

## Parse numbers from text

`int.Parse`, `double.TryParse` and the other numbers' `Parse` and `TryParse` take a
`ReadOnlySpan<char>` as well as a string. They read what .NET reads in the invariant culture (see
[Read input](../how-to/text/read-input.html#parse-numbers)). So a number can be read without
making a string at all. The tutorial's quiz puts the typed line in a stack buffer and parses a
slice of it:

<!-- sample: samples/QuizStep2.cs check -->
```csharp
ReadOnlySpan<char> answer = buffer.Slice(0, Math.Min(length, buffer.Length));
if (Str.TryParse(answer.Trim(), out long value) && value == a + b)
{
    right++;
    Console.WriteLine("right");
}
else
{
    Console.WriteLine($"no, it's {a + b}");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep2.fs check -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Whether the answer in the buffer is a + b. Says which, as it checks.
let check length a b =
    let answer = ReadOnlySpan<char>(buffer, 0, length)
    let mutable value = 0L
    if Str.TryParse(answer.Trim(), &value) && value = int64 (a + b) then
        printfn "right"
        true
    else
        printfn "no, it's %d" (a + b)
        false

let rec quiz i right asked =
    if i > Questions then
        right, asked
    else
        let a = next 50
        let b = next 50
        match ask i a b with
        | None -> right, asked
        | Some length ->
            let gained = if check length a b then 1 else 0
            quiz (i + 1) (right + gained) (asked + 1)
```

`Str.TryParse` is a stricter parser for `int`, `long`, `ulong` and `double`:

- no surrounding whitespace, so call `Trim()` first, as above;
- no thousands separators;
- `double` is correctly rounded.

`Str.TryParseHex` reads hex, with or without `0x`.

## Strings in an arena

`Str.Format(arena, $"...")` formats into the arena with the same holes as `Console.WriteLine`.
`Str.Concat(arena, a, b)` joins spans. Both return null if the arena isn't created or is full.
In F#, `arena.Sprintf "n=%d" 5` formats into the arena: C#'s `$"..."` handler isn't one F# can
call.

For text built up in pieces, `StrBuilder.Create(arena)` takes the place of `StringBuilder`, with
`Append($"...")`, `Insert`, `Remove` and `Replace`. `sb.ToArenaString()` copies the text into a
new string. A `StrBuilder` is a [handle](glossary.html#handle): copies of it share the same
contents. [Format text](../how-to/text/format-text.html#append-to-a-builder-strbuilder.append)
shows it in use.

An arena string is freed with the rest of its arena, by `Restore`, `Reset` or `Destroy`. After
that it must not be used. This is the one rule that replaces the garbage collector for strings:
**a string lives exactly as long as its arena**.

## Keeping a string past its arena

That rule decides where to build a string:

| The string is | Build it in |
|---|---|
| temporary | [scratch memory](glossary.html#scratch-memory) (`Arena.Scratch`, with a `ScratchText`), whose memory the compiler keeps you from using after the callback; or an arena you free yourself |
| kept | the arena that lives long enough, or copy it there with `Str.ToArenaString(keep, s)` (or `ToArenaString(keep)` on a `ScratchText` or `StrBuilder`) |

Copies are always explicit. Collections of strings follow the same rule:

- `RefList<string>` and `RefDict` hold references, so their strings must outlive the
  collection's use of them.
- `StrDict` copies each new key into its own arena.

[Keep a string](../how-to/memory/keep-a-string.html) walks through each of these with code.

## Change case and compare

Comparing text people typed usually has to ignore case: a file called `README.md` or `readme.MD`,
an HTTP header written `Content-Type` or `content-type`. .NET does that with `ToUpper`, `ToLower`
and the `StringComparison` overloads, and they are all here, with .NET's results:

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

Casing maps one character to one, surrogate pairs included, as .NET does in invariant mode, so
`ß` stays `ß` instead of becoming `SS`. A string that doesn't change comes back as itself. One
that does is a new string, which like every string the library makes outside an arena is never
freed. `TextInfo.ToTitleCase` follows .NET's rules, which keep acronyms and don't start a word
after an apostrophe:

<!-- sample: samples/Casing.cs title -->
```csharp
Check("title case", text.ToTitleCase("the lord of the rings")
    == "The Lord Of The Rings");
Check("acronyms stay",
    text.ToTitleCase("NASA and the ESA") == "NASA And The ESA");
Check("apostrophes", text.ToTitleCase("it's o'neil") == "It's O'neil");
```

`Equals`, `Compare`, `StartsWith`, `EndsWith`, `Contains`, `IndexOf`, `LastIndexOf` and
`GetHashCode` take a `StringComparison`, and `CompareInfo` takes `CompareOptions`:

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

```text
  StringComparison                   compares
  ---------------------------------  ----------------------------------------
  Ordinal                            UTF-16 code units
  OrdinalIgnoreCase                  their upper cases
  InvariantCulture                   the same as Ordinal, as in .NET's
                                     invariant mode ("Banana" before "apple")
  CurrentCulture                     the same, until the program sets a
                                     culture; then that culture's collation
  ...IgnoreCase                      the same as OrdinalIgnoreCase, until
                                     then
```

### When you pass no StringComparison

As in .NET, the overloads without a `StringComparison` don't all compare the same way:

| Call | Compares |
|---|---|
| `StartsWith`, `EndsWith`, `IndexOf`, `LastIndexOf` with a `string` | by the current culture, which is ordinal until the program sets `CultureInfo.CurrentCulture` |
| `Contains(string)` | ordinally, always |
| any overload with a `char` or a `Rune` | ordinally, always |

Pass `StringComparison.Ordinal` to compare char by char whatever the culture.

### Comparers, and casing into a buffer

`StringComparer` gives the same comparisons as objects, for collections and sorting:

- `new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)` finds `"KEY"` under `"Key"`.
- `list.Sort(StringComparer.Ordinal)` sorts by code unit.
- `StringComparer.Create(culture, ignoreCase)` compares by a culture.
- `StringComparer.CurrentCulture` keeps the culture that was current when it was made, as in
  .NET. A program that has set no culture gets the invariant comparer from it, not a new object
  each time.

To change case without allocating, `MemoryExtensions.ToUpperInvariant` and its siblings write
into a span you pass, and the span overloads compare in place. A buffer that is too small gives
-1:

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

`System.Text.Rune` reads, writes, cases and classifies a whole code point.

## Characters and encodings

`char`'s methods and `System.Text.Encoding` have .NET's names and results. `char.IsLetter`,
`IsDigit`, `IsUpper`, `ToUpper`, `GetNumericValue`, `GetUnicodeCategory` and the others know
every character, not only ASCII, from .NET 10's Unicode data (Unicode 16.0):

<!-- sample: samples/Unicode.cs char-methods -->
```csharp
Check("letters in any script",
    char.IsLetter('é') && char.IsLetter('ж') && char.IsLetter('中'));
Check("digits in any script",
    char.IsDigit('٣') && char.GetNumericValue('٣') == 3);
Check("numbers that aren't digits", char.IsNumber('½') && !char.IsDigit('½')
    && char.GetNumericValue('½') == 0.5 && char.GetNumericValue('Ⅻ') == 12);
Check("case", char.ToUpper('ж') == 'Ж' && char.ToLower('Σ') == 'σ'
    && char.IsUpper('Σ'));
Check("invariant case: one char to one",
    char.ToUpper('ß') == 'ß' && char.ToUpper('ı') == 'ı');
Check("categories",
    char.GetUnicodeCategory('€') == UnicodeCategory.CurrencySymbol
    && char.IsPunctuation('¿') && char.IsSymbol('+')
    && char.IsWhiteSpace('\u00A0'));
```

<div class="fs-alt"></div>

<!-- sample: samples/Unicode.fs char-methods -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
check "letters in any script"
    (Char.IsLetter 'é' && Char.IsLetter 'ж' && Char.IsLetter '中')
check "digits in any script"
    (Char.IsDigit '٣' && Char.GetNumericValue '٣' = 3.0)
check "numbers that aren't digits"
    (Char.IsNumber '½' && not (Char.IsDigit '½')
     && Char.GetNumericValue '½' = 0.5 && Char.GetNumericValue 'Ⅻ' = 12.0)
check "case"
    (Char.ToUpper 'ж' = 'Ж' && Char.ToLower 'Σ' = 'σ' && Char.IsUpper 'Σ')
check "invariant case: one char to one"
    (Char.ToUpper 'ß' = 'ß' && Char.ToUpper 'ı' = 'ı')
check "categories"
    (Char.GetUnicodeCategory '€' = UnicodeCategory.CurrencySymbol
     && Char.IsPunctuation '¿' && Char.IsSymbol '+'
     && Char.IsWhiteSpace ' ')
```

`char.ToUpper` and `ToLower` follow the current culture (see [Cultures](#cultures)), which is the
invariant one unless you set it: each char maps to one char, as in .NET. `CharUnicodeInfo` (in
`System.Globalization`) answers for code points above U+FFFF too, and the
`(string s, int index)` overloads read a surrogate pair as one character.

`Encoding.UTF8`, `ASCII`, `Latin1`, `Unicode` (UTF-16), `BigEndianUnicode` and `UTF32` convert
text to bytes and back. Input that doesn't fit becomes what .NET makes of it: U+FFFD for invalid
bytes and lone surrogates, `?` for what ASCII can't hold. The overloads that return a `byte[]`,
`char[]` or `string` allocate it and never free it, so in a loop use the span ones, which
allocate nothing:

<!-- sample: samples/Unicode.cs encoding -->
```csharp
string text = "naïve ☕ 😀";
byte[] utf8 = Encoding.UTF8.GetBytes(text); // allocated
Check("UTF-8 bytes",
    utf8.Length == 15 && Encoding.UTF8.GetString(utf8) == text);

// Into a buffer: nothing allocated.
Span<byte> buffer = stackalloc byte[64];
int written = Encoding.UTF8.GetBytes(text, buffer);
Span<char> chars = stackalloc char[64];
int read = Encoding.UTF8.GetChars(buffer.Slice(0, written), chars);
Check("into a span and back", written == 15 && read == text.Length
    && Encoding.UTF8.GetByteCount(text) == 15);

// What doesn't fit becomes '?' in ASCII, a close letter in Latin-1.
byte[] ascii = Encoding.ASCII.GetBytes("naïve");
Check("ASCII", Encoding.ASCII.GetString(ascii) == "na?ve");
byte[] latin1 = Encoding.Latin1.GetBytes("Āb");
Check("Latin-1", Encoding.Latin1.GetString(latin1) == "Ab");
```

<div class="fs-alt"></div>

<!-- sample: samples/Unicode.fs encoding -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let text = "naïve ☕ 😀"
let utf8 = Encoding.UTF8.GetBytes(text) // allocated
check "UTF-8 bytes"
    (utf8.Length = 15 && Encoding.UTF8.GetString(utf8) = text)

// Into buffers made once: the span overloads allocate nothing.
let bytes: byte[] = Array.zeroCreate 64
let chars: char[] = Array.zeroCreate 64
let written = Encoding.UTF8.GetBytes(text, Span<byte>(bytes))
let read =
    Encoding.UTF8.GetChars(
        ReadOnlySpan<byte>(bytes, 0, written), Span<char>(chars))
check "into a span and back"
    (written = 15 && read = text.Length
     && Encoding.UTF8.GetByteCount(text) = 15)

// What doesn't fit becomes '?' in ASCII, a close letter in Latin-1.
let ascii = Encoding.ASCII.GetBytes("naïve")
check "ASCII" (Encoding.ASCII.GetString(ascii) = "na?ve")
let latin1 = Encoding.Latin1.GetBytes("Āb")
check "Latin-1" (Encoding.Latin1.GetString(latin1) = "Ab")
```

To stop at invalid input instead of replacing it, create the encoding with
`new UTF8Encoding(false, throwOnInvalidBytes: true)` and run the call in a
[`Catch.Run`](../how-to/errors/recover-from-errors.html). It catches
`DecoderFallbackException` for invalid bytes and `EncoderFallbackException` for a lone
surrogate. `BytesUnknown` or `CharUnknown` tells you what failed, and `Index` gives the position
.NET reports. UTF-32 also supports strict decoding and encoding.

Limits of encodings:

- There are no `Encoder` or `Decoder` objects, no fallback objects and no other code pages.
- When a UTF-16 decoder looks ahead for a low surrogate, the reported `Index` can be one or two
  bytes past the start of the invalid sequence, as in .NET.

## Cultures

`CultureInfo.CurrentCulture` starts as the invariant culture, not the system's, so casing,
`string.Compare` and number formats are the same on every machine until a program sets it. About
80 cultures from .NET's own data (`de-DE`, `tr-TR`, `ja-JP` and the rest) give their numbers,
dates, casing and sort order, as .NET does with ICU. A program carries their tables only if it
asks for one. [Use cultures and sort text](../how-to/text/use-cultures-and-sort-text.html) shows
them, sorting in a language's order, and formats of your own.

## What `string` has

The library's `string` has the members .NET code uses most. The
[Str reference](../reference/str.html) has the full table of .NET calls and their counterparts.

| For | Members |
|---|---|
| basics | `Length`, the indexer, `==`, `!=`, `+`, `Equals`, `string.Empty`, `IsNullOrEmpty`, `IsNullOrWhiteSpace`, `switch` on strings |
| searching (with `char`, `string` and `Rune` overloads) | `Contains`, `StartsWith`, `EndsWith`, `IndexOf`, `LastIndexOf`, `IndexOfAny`, `LastIndexOfAny` |
| copying out | `CopyTo`, `TryCopyTo`, `ToCharArray` |
| making a new string | see [New strings](#new-strings) |
| casing and comparing | see [Change case and compare](#change-case-and-compare) |

String literals, static string fields and static string arrays work. So do `a + b`, `$"..."` and
`string.Format`, which make a new string that is never freed (see [What allocates](#what-allocates)).

## Limits

- **`StrBuilder` size.** A builder holds at most `int.MaxValue / 2` UTF-16 code units. Asking
  for a larger starting capacity gives a builder with `IsCreated == false`, and uses no arena
  space.
- **Unicode table sizes.** The character tables are linked only into programs that use them:
  categories take about 16 KB, casing 1.6 KB and numeric values 3 KB. `IsAsciiDigit`,
  `IsAsciiLetter` and the other ASCII methods, `IsWhiteSpace` and `IsControl` are plain
  comparisons and need no table, which matters on a Commodore 64.

## How it works

- A string object is a method-table pointer, a length and the characters. `Str.Format` (or
  F#'s `Sprintf`) lays one out in arena memory, followed by a terminator like a literal's. That
  is why an arena string works anywhere a string does.
- A `StrBuilder` is a handle to a header in the arena. It grows its buffer in place while that
  buffer is still the arena's newest allocation.
- The builder's buffer is laid out like a string object, which is how `Str.Format` turns its
  finished buffer into a string without copying.
- `Console.WriteLine($"...")` uses a custom interpolated string handler. The console writer is
  buffered, encodes text as UTF-8 and hands each line to the system's `write()` in one call.
- Every string converts to a span because the library defines `AsSpan(string)`, which switches
  on C# 14's implicit conversion from `string` to `ReadOnlySpan<char>`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `lib/Str.cs`, `lib/StrBuilder.cs` and `lib/Console.cs` add to the core library's `string`.
  `lib/Str.cs` has the span operations and `Str.Format`; `lib/SpanSearch.cs` has the rest of
  `MemoryExtensions` (the `…Any…` searches, `Count`, `Replace`, `EnumerateLines` and the
  others).
- `lib/Out.cs` is the buffered console writer.
- `scripts/text-check` compares casing, comparing and `Rune` with .NET's over every code point
  and millions of strings.
- The examples on this page come from `samples/Strings.cs`, `samples/Casing.cs` and
  `samples/Unicode.cs`, with F# twins in `samples/Strings.fs` and `samples/Unicode.fs`.
