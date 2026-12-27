---
title: Compare text, change its case and encode it
index: 9
---

# Compare text, change its case and encode it

`string.Equals`, `ToUpper`, `char.IsDigit` and `Encoding.UTF8` have the same names and give the same results as in
.NET. This page shows how to compare text and change its case, and then how to look at single characters and turn
text into bytes. It also says where a call makes a new string, because nothing frees it for you.

## Change case and compare text

People type `README.md` and `readme.MD` and mean the same file. An HTTP header may arrive as
`Content-Type` or `content-type`. To handle such text you change its case or compare it without
looking at case. .NET's methods for this are all here, with .NET's results: `ToUpper`, `ToLower`,
and the comparing methods that take a `StringComparison`.

This part shows how to use them, what happens when you don't say how to compare, and how to do it
without making a new string.

### Compare without looking at case

Pass `StringComparison.OrdinalIgnoreCase`. In the examples in this part, `Check` is a small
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

#### When you don't pass a StringComparison

As in .NET, methods differ in what they do when you leave it out:

| Call | How it compares |
|---|---|
| `StartsWith`, `EndsWith`, `IndexOf`, `LastIndexOf` with a `string` | By the current culture |
| `Contains` with a `string` | By the number of each character, always |
| any of them with a `char` or a `Rune` | By the number of each character, always |

### Set the culture

When a zero program starts, `CultureInfo.CurrentCulture` is the invariant culture. .NET instead
starts with the culture of the user's system. So the same zero program formats and compares in
the same way on every machine, until it chooses a culture itself.

About 80 cultures are built in (`de-DE`, `tr-TR`, `ja-JP` and so on), with .NET's own data for
numbers, dates, case and sort order. A program contains that data only if it asks for a culture
by name.
[Format numbers and dates for a culture](use-cultures-and-sort-text.html#format-numbers-and-dates-for-a-culture) shows how, and lists
them.

### Change case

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

As on .NET, these calls change one character into one character. The German `ß`
stays `ß`. When nothing changes, you get the original string back.

**When the case changes, each call makes a new string.** In a native loop that
prints the result, call `Temporary.Open()` before changing the case and print
before closing the scope. [Print an order](strings.html#print-an-order-before-the-scope-closes)
shows this in C# and F# with a build newer than SDK 0.27.0.
If you can use a span, [write into a buffer](#change-case-without-a-new-string)
to avoid creating the string altogether.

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

### Dictionaries and sorting

A dictionary or a sort needs the comparison as an object. `StringComparer` has them:

- `new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)` finds `"KEY"` when you stored
  `"Key"`.
- `list.Sort(StringComparer.Ordinal)` sorts by the number of each character.
- `StringComparer.Create(culture, ignoreCase)` compares by the rules of a culture.
- `StringComparer.CurrentCulture` uses the culture that is current at the moment you ask for it.
  It doesn't change when the program sets another one later. This is also what .NET does.

`CompareInfo`, which you get from a culture, takes `CompareOptions`, as in .NET.

### Change case without a new string

In a loop you may not want a new string for every word. The versions for
[spans](../../reference/glossary.html#span) write the result into a buffer that you give them, and return how many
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

## Characters and encodings

A program often has to ask what kind of character it has: is this a letter, a digit, a space?
And when text goes to a file or over a network, it has to become bytes. .NET does the first with
the methods of `char`, and the second with `System.Text.Encoding`. Both are here, with .NET's
names and results.

In the examples in this part, `Check` (`check` in F#) is a small function of the sample program.
It takes a name and a condition, and reports a failure if the condition is false. So every
condition below is true.

### Ask what a character is

`char.IsLetter`, `IsDigit`, `IsUpper`, `ToUpper` and the others know the characters of every
language, not only English:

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

`IsDigit` accepts the digits of all scripts, such as the Arabic `٣` above. If you mean only `0`
to `9`, use `char.IsAsciiDigit`.

`char.ToUpper` and `char.ToLower` follow the
[current culture](#set-the-culture), which is the neutral one unless you set it.

#### Characters that need two chars

A `char` has 16 bits, and there are more characters than that. An emoji such as `😀` therefore
takes two `char` values in a string, which are called a **surrogate pair**. Three ways to treat
the pair as one character:

- `System.Text.Rune` holds one whole character. You can read it, write it, change its case and ask
  what it is.
- The `char` methods that take a string and a position, such as `char.IsLetter(text, i)`, read
  both halves.
- `CharUnicodeInfo`, in `System.Globalization`, answers for such characters too.

### Turn text into bytes and back

An **encoding** says which bytes stand for which character. `Encoding.UTF8` is the usual choice
for files and networks. `Encoding.ASCII`, `Latin1`, `Unicode` (UTF-16), `BigEndianUnicode` and
`UTF32` are here too.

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

The example shows two ways to call `GetBytes`. The first returns a new array. In
[zero mode](../../reference/glossary.html#zero-mode) that array keeps its memory until the program ends, unless
you make it in a [scope](../../memory/index.html#a-temporary-scope). The second writes into a buffer that
you give it and makes nothing new, so it is the better one in a loop.

`GetString` has the same problem: every call makes a new string. If you only want to print the
text, turn the bytes into characters in a buffer:

```csharp no-sample
static void PrintUtf8(ReadOnlySpan<byte> utf8)
{
    Span<char> text = stackalloc char[64];
    int length = Encoding.UTF8.GetChars(utf8, text);
    Console.WriteLine(text.Slice(0, length));
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let printUtf8 (utf8: byte[]) =
    let text = Span.stackalloc<char> 64
    let length = Encoding.UTF8.GetChars(ReadOnlySpan<byte>(utf8), text)
    Console.WriteLine(Span.asReadOnly (text.Slice(0, length)))
```

`stackalloc` takes the buffer from the method's own memory, which is free again when the method
returns. So a call leaves nothing behind. With `GetString`, each call for the text above leaves a
string of 42 bytes. The buffer must have room for the whole text, or the program ends with an
`ArgumentException`. One character per byte is always enough.

#### Text or bytes that don't fit

ASCII has no `ï`, and some sequences of bytes aren't valid UTF-8. By default you get a
replacement, as in .NET: `?` for a character that ASCII doesn't have, and `U+FFFD` (often shown as
`�`) for bytes that aren't valid.

To get an error instead, create the encoding with
`new UTF8Encoding(false, throwOnInvalidBytes: true)`. It throws a `DecoderFallbackException` for
invalid bytes, and an `EncoderFallbackException` for half of a surrogate pair. The
exception's `BytesUnknown` or `CharUnknown` says what was wrong, and `Index` says where.

UTF-32 can be strict in the same way.

### Limits

- There are no `Encoder` and `Decoder` objects, no fallback objects of your own, and no encodings
  other than the ones above.
- When the UTF-16 decoder looks for the second half of a pair, the `Index` it reports can be one or
  two bytes after the start of the bad sequence, as in .NET.
- **Size, on small machines.** The tables behind these methods are added only to programs that use
  them. The table of character kinds takes about 16 KB, upper and lower case 1.6 KB, and numeric
  values 3 KB. That matters on a Commodore 64. The ASCII methods (`IsAsciiDigit`, `IsAsciiLetter`
  and so on), `IsWhiteSpace` and `IsControl` need no table.

The character data is .NET 10's, which is Unicode 16.0.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples are in `samples/Casing.cs`. `scripts/text-check` compares casing, comparing and
`Rune` with .NET's over every character and millions of strings.

The examples are in `samples/Unicode.cs` and `samples/Unicode.fs`.
