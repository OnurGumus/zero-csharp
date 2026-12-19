---
title: Read input from the user
index: 1
---

# Read input from the user

Type `Ada`, press Enter, then type `x` and press Enter. A program wants
the whole name but only the first letter on the next line. Should the
second read give it `x` or the Enter key after `Ada`?

```text
Input            A   d   a   [end of line]   x   [end of line]
ReadLine         |-------- consumed ------|   |
Read                                          ^
```

A **line ending** is the character or pair of characters that separates
one line of input from the next. `ReadLine` consumes the ending and leaves
it out of the returned text. The next read starts at `x`.

We'll use that behavior to greet someone, then read a number. For a long
session, we'll reuse the same space for each line so the program doesn't
keep allocating strings.

## Read a line

`Console.ReadLine()` returns the next line without its line ending, and `Console.Read()` the
next character:

<!-- sample: samples/Keys.cs read -->
```csharp
Console.Write("Your name? ");
string? name = Console.ReadLine();
Console.WriteLine($"Hello, {name}.");
int c = Console.Read();
Console.WriteLine($"Read: {(char)c}");
```

<div class="fs-alt"></div>

<!-- sample: samples/Keys.fs read -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
Console.Write("Your name? ")
let name = Console.ReadLine()
printfn "Hello, %s." name
let c = Console.Read()
printfn "Read: %c" (char c)
```

With `Ada`, then `x` on the next line, as input, it prints:

```text
Your name? Hello, Ada.
Read: x
```

- At the end of the input, `ReadLine` returns null and `Read` returns -1, as in .NET.
- `Console.Write` shows the prompt at once, before the program waits.
- Each `ReadLine` makes a new string, and nothing frees it. For a few answers that doesn't
  matter. A program that reads lines for hours should read them into a buffer instead (see
  [Read lines without making strings](#read-lines-without-making-strings)).

## Parse numbers

`int.Parse`, `double.TryParse` and the rest work as in .NET. They work on every integer type,
`double`, `float`, `Half` and `decimal`, with every overload:

- a `string` or a `ReadOnlySpan<char>`, so a piece of a buffer goes straight in;
- a `NumberStyles`;
- an `IFormatProvider`.

By default the culture is the invariant one: the decimal point is `.` and the group separator
`,`. A `NumberFormatInfo` of your own changes them (see
[Formats of your own](use-cultures-and-sort-text.html#formats-of-your-own)).

In these excerpts, `Check(name, condition)` is the sample's own helper: it reports whether the
condition holds (see [Check()](../../concepts/glossary.html#opaque-and-check)). Every check
passes:

<!-- sample: samples/Parsing.cs integers -->
```csharp
int answer = int.Parse("42");
Check("int.Parse", answer == 42);
Check("whitespace and a sign", int.Parse(" -17 ") == -17);
Check("thousands", int.Parse("1,234,567", NumberStyles.Number) == 1234567);
Check("hex", int.Parse("ff", NumberStyles.HexNumber) == 255);
Check("hex is the bits", sbyte.Parse("FF", NumberStyles.HexNumber) == -1);

Check("TryParse", int.TryParse("12345", out int parsed) && parsed == 12345);
Check("not a number", !int.TryParse("12a", out parsed) && parsed == 0);
Check("too large", !int.TryParse("2147483648", out parsed));
Check("null", !int.TryParse((string?)null, out parsed));
```

<div class="fs-alt"></div>

<!-- sample: samples/Parsing.fs integers -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let answer = Int32.Parse("42")
check "Int32.Parse" (answer = 42)
check "whitespace and a sign" (Int32.Parse(" -17 ") = -17)
check "thousands" (Int32.Parse("1,234,567", NumberStyles.Number) = 1234567)
check "hex" (Int32.Parse("ff", NumberStyles.HexNumber) = 255)
check "hex is the bits" (SByte.Parse("FF", NumberStyles.HexNumber) = -1y)

// TryParse's out value comes back with the result, as a pair.
check "TryParse"
    (match Int32.TryParse("12345") with
     | true, parsed -> parsed = 12345
     | false, _ -> false)
check "not a number" (Int32.TryParse("12a") = (false, 0))
check "too large" (not (fst (Int32.TryParse("2147483648"))))
check "null" (not (fst (Int32.TryParse(null: string))))
```

In F#, `Int32.TryParse("12a")` returns the result and the value as a pair, `(false, 0)`, as it
does in .NET.

### Bad input

| Input | `Parse` | `TryParse` |
|---|---|---|
| a number that fits | returns it | returns `true` and sets the value |
| text that isn't a number | throws `FormatException` | returns `false`, value 0 |
| a number too large for the type | throws `OverflowException` | returns `false`, value 0 |

A throw ends the program unless a [`Catch.Run`](../../concepts/glossary.html#catch.run) is
waiting for it (see [Recover from errors](../errors/recover-from-errors.html)). So for input,
use `TryParse`. Only a `NumberStyles` .NET refuses, such as `AllowHexSpecifier` for a `double`,
makes `TryParse` throw.

### Doubles and decimals

`double`, `float` and `Half` are correctly rounded from every digit given, as in .NET, so the
text `ToString` writes reads back to the same value:

<!-- sample: samples/Parsing.cs doubles -->
```csharp
double pi = double.Parse("3.14159");
Check("double.Parse", pi == 3.14159);
Check("exponent", double.Parse("6.02e23") == 6.02e23);
Check("thousands by default", double.Parse("1,000.5") == 1000.5);
Check("too large is Infinity",
    double.Parse("1e400") == double.PositiveInfinity);
Check("too small is 0", double.Parse("1e-400") == 0);
Check("symbols", double.IsNaN(double.Parse("NaN"))
    && double.Parse("-Infinity") == double.NegativeInfinity);
Check("TryParse", double.TryParse("2.5", out double half) && half == 2.5);
Check("not a number", !double.TryParse("2.5.1", out half));
```

<div class="fs-alt"></div>

<!-- sample: samples/Parsing.fs doubles -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let pi = Double.Parse("3.14159")
check "Double.Parse" (pi = 3.14159)
check "exponent" (Double.Parse("6.02e23") = 6.02e23)
check "thousands by default" (Double.Parse("1,000.5") = 1000.5)
check "too large is Infinity" (Double.Parse("1e400") = infinity)
check "too small is 0" (Double.Parse("1e-400") = 0.0)
check "symbols"
    (Double.IsNaN(Double.Parse("NaN"))
     && Double.Parse("-Infinity") = -infinity)
check "TryParse" (Double.TryParse("2.5") = (true, 2.5))
check "not a number" (not (fst (Double.TryParse("2.5.1"))))
```

`decimal.Parse` reads money as .NET's does, with `NumberStyles.Number` by default:

- group separators and a trailing sign are fine;
- an exponent isn't (`NumberStyles.Float` allows one);
- it keeps every digit given, trailing zeros too;
- it rounds past the 28th place, half to even.

<!-- sample: samples/Parsing.cs decimals -->
```csharp
decimal price = decimal.Parse("1,234.50");
Check("decimal.Parse", price == 1234.50m);
Check("keeps the scale", price.ToString() == "1234.50");
Check("trailing sign", decimal.Parse("5-") == -5m);
Check("no exponent by default", !decimal.TryParse("1e3", out _));
Check("exponent with Float",
    decimal.Parse("1e3", NumberStyles.Float) == 1000m);
// Past 28 places, rounded half to even.
Check("rounded", decimal.Parse("0.12345678901234567890123456785")
    == 0.1234567890123456789012345678m);
Check("too large", !decimal.TryParse("1e29",
    NumberStyles.Float, null, out _));
```

<div class="fs-alt"></div>

<!-- sample: samples/Parsing.fs decimals -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let price = Decimal.Parse("1,234.50")
check "Decimal.Parse" (price = 1234.50M)
check "keeps the scale" (string price = "1234.50")
check "trailing sign" (Decimal.Parse("5-") = -5M)
check "no exponent by default" (not (fst (Decimal.TryParse("1e3"))))
check "exponent with Float"
    (Decimal.Parse("1e3", NumberStyles.Float) = 1000M)
// Past 28 places, rounded half to even.
check "rounded"
    (Decimal.Parse("0.12345678901234567890123456785") =
        0.1234567890123456789012345678M)
check "too large"
    (not (fst (Decimal.TryParse("1e29", NumberStyles.Float, null))))
```

### A stricter parser: `Str.TryParse`

The library's `Str.TryParse` reads `int`, `long`, `ulong` and `double`, and accepts less than
`TryParse` does:

- no whitespace around the number, so call `Trim()` first;
- no thousands separators.

`Str.TryParseHex` reads hex digits, with an optional `0x`. The quiz below uses `Str.TryParse`.

## Read lines without making strings

The library's `In` class (see [Out and In](../../concepts/glossary.html#out-and-in)) reads a
line into a `Span<char>` you pass. Nothing is allocated per line, which matters when nothing is
ever freed. The rest of this section builds the answer loop of the tutorial's quiz this way.

### Give the line somewhere to go

A buffer on the stack is enough for short answers:

<!-- sample: samples/QuizStep2.cs buffer -->
```csharp
// Each answer is read into this; nothing is allocated per question.
Span<char> buffer = stackalloc char[32];
int right = 0, asked = 0;
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep2.fs buffer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Each answer is read into this, made once: nothing is allocated per
// question. A span can't be a module-level value, so the array is.
let buffer: char[] = Array.zeroCreate 32
```

- The buffer's size is the longest line you accept, in UTF-16 characters. The quiz takes
  numbers, so 32 is plenty.
- `stackalloc` is safe code under the updated memory safety rules; only dereferencing a pointer
  needs `unsafe`.
- In F#, make an array once and pass `Span<char>(buffer)`: a span can't be a module-level
  value, and F#'s `stackalloc` gives a pointer.

### Prompt, then read

<!-- sample: samples/QuizStep2.cs ask -->
```csharp
// Console.Write shows the prompt at once, before the program
// waits for the answer.
Console.Write($"Q{i}: {a} + {b} = ");
int length = In.ReadLine(buffer);
if (length < 0)
{
    Console.WriteLine();
    Console.WriteLine("(end of input)");
    break;
}
asked++;
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep2.fs ask -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The answer to one question, or None at the end of the input.
let ask i a b =
    // printf shows the prompt at once, before the program waits.
    printf "Q%d: %d + %d = " i a b
    let length = In.ReadLine(Span<char>(buffer))
    if length < 0 then
        printfn ""
        printfn "(end of input)"
        None
    else
        Some(min length buffer.Length)
```

`In.ReadLine(buffer)` returns one of three things:

| Return value | Meaning | The buffer holds |
|---|---|---|
| `-1` | the end of input: Ctrl-D in a terminal, or the end of a file | nothing new |
| `0` to `buffer.Length` | a line of that length | the whole line |
| more than `buffer.Length` | a line too long for the buffer | its first `buffer.Length` characters |

- A last line without a newline at the end is still returned as a line; the next call returns
  `-1`.
- `Console.Write` shows the prompt at once, as in .NET. `Out.Write`, the faster one for output
  in bulk, keeps text in a buffer until a newline, a full buffer or `Out.Flush()`. `In.ReadLine`
  writes that out before it reads too, so a prompt is on the screen before the program waits
  either way.

### Handle every case

The quiz's final loop asks again when the answer doesn't fit or isn't a number, and lets an
empty answer skip the question:

<!-- sample: samples/QuizStep3.cs loop -->
```csharp
while (true)
{
    Console.Write($"Q{i}: {a} + {b} = ");
    int length = In.ReadLine(buffer);
    if (length < 0)
    {
        Console.WriteLine();
        Console.WriteLine("(end of input)");
        asked--;
        goto Done;
    }
    // A line longer than the buffer returns its full length; the
    // buffer holds only its start, so ask again.
    if (length > buffer.Length)
    {
        Console.Write($"that's {length} characters; ");
        Console.WriteLine($"answers are at most {buffer.Length}");
        continue;
    }

    ReadOnlySpan<char> answer = buffer.Slice(0, length).Trim();
    if (answer.Length == 0)
    {
        Console.WriteLine("skipped");
        break;
    }
    if (!Str.TryParse(answer, out long value))
    {
        Console.WriteLine($"\"{answer}\" isn't a number");
        continue;
    }

    if (value == a + b)
    {
        right++;
        Console.WriteLine("right");
    }
    else
    {
        Console.WriteLine($"no, it's {a + b}");
    }
    break;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep3.fs loop -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
type Outcome =
    | Right
    | Wrong
    | Skipped
    | EndOfInput

// Asks until the answer is a number, empty, or the input ends.
let rec ask i a b =
    printf "Q%d: %d + %d = " i a b
    let length = In.ReadLine(Span<char>(buffer))
    if length < 0 then
        printfn ""
        printfn "(end of input)"
        EndOfInput
    // A line longer than the buffer returns its full length; the buffer
    // holds only its start, so ask again.
    elif length > buffer.Length then
        printf "that's %d characters; " length
        printfn "answers are at most %d" buffer.Length
        ask i a b
    else
        let answer = ReadOnlySpan<char>(buffer, 0, length).Trim()
        let mutable value = 0L
        if answer.Length = 0 then
            printfn "skipped"
            Skipped
        elif not (Str.TryParse(answer, &value)) then
            printfn "\"%s\" isn't a number" (answer.ToString())
            ask i a b
        elif value = int64 (a + b) then
            printfn "right"
            Right
        else
            printfn "no, it's %d" (a + b)
            Wrong
```

- **Too long:** `In` has already read and dropped the rest of the line, so the next call starts
  on a fresh line. The return value is the full length, so you can say how long the line was.
- **The line itself** is `buffer.Slice(0, length)` (`ReadOnlySpan<char>(buffer, 0, length)` in
  F#). Only slice after checking both `length < 0` and `length > buffer.Length`. The tutorial's
  step 2 takes `Math.Min(length, buffer.Length)` instead, which accepts the start of a long
  line.
- **Whitespace:** `Trim()` on a span returns a span; nothing is copied.

Fed a file with a word, bad UTF-8, an over-long line, a CRLF line, an empty line and a last line
without a newline, the finished quiz prints:

```text
6 questions. An empty answer skips one.
Q1: 38 + 8 = "abc" isn't a number
Q1: 38 + 8 = right
Q2: 5 + 0 = "é😀" isn't a number
Q2: 5 + 0 = "��(" isn't a number
Q2: 5 + 0 = no, it's 5
Q3: 12 + 5 = that's 40 characters; answers are at most 32
Q3: 12 + 5 = right
Q4: 2 + 43 = skipped
Q5: 27 + 8 = right
Q6: 38 + 36 = 
(end of input)
3 of 5 right
Mistakes:
  5 + 0 = 5, not 7
```

The answers from the file aren't echoed, which is why each prompt runs into the reply.

## What reaches the program

- **UTF-8.** Input is decoded as UTF-8. An invalid byte becomes U+FFFD (`�`). A character
  outside the Basic Multilingual Plane, such as an emoji, takes two `char`s in the buffer, so it
  counts as 2 towards the length.
- **Line endings.** Both `\n` and `\r\n` end a line, and neither is stored. A file written on
  Windows reads the same as one written on Linux.
- **Input from a file.** Every target passes standard input through. A program built with the
  SDK reads a file like any other input: `bin/Debug/zero03/Quiz < answers.txt`.

## Read bytes instead of lines

For input that isn't text, or that you decode yourself, `In.Read` fills a `Span<byte>` with the
bytes as they arrived. It returns how many it put there, and 0 at the end of input. It may
return fewer than the span holds before the end, so loop until it returns 0. This reads standard
input in pieces of 7 bytes:

<!-- sample: samples/Pipe.cs read -->
```csharp
Span<byte> chunk = stackalloc byte[7];
int count;
while ((count = In.Read(chunk)) > 0)
{
    for (int i = 0; i < count; i++)
        Take(chunk[i]);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Pipe.fs read -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let chunk: byte[] = Array.zeroCreate 7
let mutable count = In.Read(Span<byte>(chunk))
while count > 0 do
    for i in 0 .. count - 1 do
        take chunk[i]
    count <- In.Read(Span<byte>(chunk))
```

`Out.WriteUtf8` writes bytes out the same way, without encoding them as `Console` does, so a
program can sit in a pipe.

- Nothing is decoded or translated, on any target: a `\r` or a NUL byte arrives as it was sent.
- The one exception is typing into a Windows console, which hands over `\r\n` at the end of
  each line and so has its `\r` dropped. A file or a pipe on Windows is passed through
  untouched.
- `In.ReadLine` and `In.Read` can be mixed: `Read` starts with whatever `ReadLine` had read
  ahead of the line it returned.

## Read keys one at a time

`Console.ReadKey` returns a key as soon as it is pressed, without waiting for Enter, as a
`ConsoleKeyInfo`: its character, its `ConsoleKey` and its modifiers. `ReadKey(intercept: true)`
doesn't show the key. `Console.KeyAvailable` says whether one waits, without waiting:

<!-- sample: samples/Keys.cs readkey -->
```csharp
while (true)
{
    ConsoleKeyInfo key = Console.ReadKey(intercept: true);
    if (key.KeyChar == 'q')
        break;
    Console.WriteLine($"key {(int)key.Key,3} char {(int)key.KeyChar,4} "
        + $"shift {Has(key, ConsoleModifiers.Shift)} "
        + $"alt {Has(key, ConsoleModifiers.Alt)} "
        + $"ctrl {Has(key, ConsoleModifiers.Control)}");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Keys.fs readkey -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let rec readKeys () =
    let key = Console.ReadKey(true)
    if key.KeyChar <> 'q' then
        printfn "key %3d char %4d shift %d alt %d ctrl %d"
            (int key.Key) (int key.KeyChar)
            (has key ConsoleModifiers.Shift) (has key ConsoleModifiers.Alt)
            (has key ConsoleModifiers.Control)
        readKeys ()
readKeys ()
```

`Has` returns 1 when the key has that modifier. Given Shift+Z, then the Up arrow, then F1, the
loop prints:

```text
key  90 char   90 shift 1 alt 0 ctrl 0
key  38 char    0 shift 0 alt 0 ctrl 0
key 112 char    0 shift 0 alt 0 ctrl 0
```

- `ReadKey` works on every target; the table at the end of the page says how each one reads.
- Arrows, Home, End, Page Up and Down, Insert, Delete and F1-F12 come as their `ConsoleKey`,
  with Shift, Alt and Control where the system reports them.
- When standard input isn't a terminal (a pipe or a file), a key is the next character of the
  input. A terminal's escape sequences in it (`ESC [ A`) are keys too, as on .NET for Unix.
- At the end of that input, `ReadKey` ends the program with `InvalidOperationException`.

## Watch out for

- **The line lives only until the next read.** The next `In.ReadLine` into the same buffer
  overwrites it. To keep a line, copy it into an [arena](../../concepts/glossary.html#arena):
  `Str.ToArenaString(arena, line)`. See [Keep a string](../memory/keep-a-string.html).
- **Read standard input only through `In` or `Console`.** `In` reads it 256 bytes at a time
  into a buffer of its own, so a direct `read()` call elsewhere would miss the bytes `In` has
  already taken. For raw bytes, use `In.Read`.

## How each target reads keys

| Target | `ReadKey` reads | Shift, Alt, Control |
|---|---|---|
| Linux, macOS, in a terminal | the terminal, put in raw mode for the one read | yes |
| Windows | the console's key events | yes |
| DOS | the console's key events; reading from the keyboard is untested (the tests feed it input from a file, which works as on any target) | yes |
| UEFI | the firmware's keyboard | no |
| Commodore 64 | the KERNAL's keyboard buffer | no |
| WebAssembly, microcontrollers | no terminal: always the next character of standard input | as escape sequences in the input |
| any target, input from a pipe or a file | the next character of the input | as escape sequences in the input |

See also: [`In` reference](../../reference/in.html), [`Str` reference](../../reference/str.html),
[Strings without a GC](../../concepts/strings.html), [Build for DOS](../retro/build-for-dos.html),
and the tutorial pages [Read the answers](../../tutorial/read-answers.html) and
[Handle bad input](../../tutorial/handle-bad-input.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `In` is `lib/In.cs`. The quiz is `samples/Quiz.cs`, built up in `samples/QuizStep1.cs` to
  `QuizStep3.cs`; `samples/Keys.cs`, `samples/Parsing.cs` and `samples/Pipe.cs` hold the other
  excerpts.
- Run with input from a file: `./run.sh Quiz < answers.txt`, `./run.sh --wasm Quiz < answers.txt`,
  and on DOS `./run.sh --dos Quiz < answers.txt`.
- `test.sh` feeds Quiz `tests/input/Quiz.txt`, the file the output above comes from:
  `./run.sh Quiz < tests/input/Quiz.txt`. Pipe reads `tests/input/Pipe.txt`
  (`./run.sh Pipe < tests/input/Pipe.txt`), and Keys reads its keys from `tests/input/Keys.txt`.
- `scripts/parse-check/check-parsing.sh` compares the parsing with .NET's over millions of
  strings.
