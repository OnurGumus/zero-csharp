---
title: Characters and encodings
index: 15
---

# Characters and encodings

A program often has to ask what kind of character it has: is this a letter, a digit, a space?
And when text goes to a file or over a network, it has to become bytes. .NET does the first with
the methods of `char`, and the second with `System.Text.Encoding`. Both are here, with .NET's
names and results.

In the examples on this page, `Check` (`check` in F#) is a small function of the sample program.
It takes a name and a condition, and reports a failure if the condition is false. So every
condition below is true.

## Ask what a character is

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
[current culture](compare-text.html#set-the-culture), which is the neutral one unless you set it.

### Characters that need two chars

A `char` has 16 bits, and there are more characters than that. An emoji such as `😀` therefore
takes two `char` values in a string, which are called a **surrogate pair**. Three ways to treat
the pair as one character:

- `System.Text.Rune` holds one whole character. You can read it, write it, change its case and ask
  what it is.
- The `char` methods that take a string and a position, such as `char.IsLetter(text, i)`, read
  both halves.
- `CharUnicodeInfo`, in `System.Globalization`, answers for such characters too.

## Turn text into bytes and back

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
[zero mode](glossary.html#zero-mode) that array keeps its memory until the program ends, unless
you make it in a [scope](memory.html#a-temporary-scope). The second writes into a buffer that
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

### Text or bytes that don't fit

ASCII has no `ï`, and some sequences of bytes aren't valid UTF-8. By default you get a
replacement, as in .NET: `?` for a character that ASCII doesn't have, and `U+FFFD` (often shown as
`�`) for bytes that aren't valid.

To get an error instead, create the encoding with
`new UTF8Encoding(false, throwOnInvalidBytes: true)`. It throws a `DecoderFallbackException` for
invalid bytes, and an `EncoderFallbackException` for half of a surrogate pair. In zero mode a
`catch` block doesn't run, so call it inside
[`Catch.Run`](../how-to/errors/recover-from-errors.html), which returns the exception to you. Its
`BytesUnknown` or `CharUnknown` says what was wrong, and `Index` says where.

UTF-32 can be strict in the same way.

## Limits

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

The examples are in `samples/Unicode.cs` and `samples/Unicode.fs`.
