---
title: Read input from the user
index: 5
---

# Read input from the user

You want to ask the user a question and use the answer. `Console.ReadLine` does that as in .NET.
This page starts there. It then shows how to read many lines without using more memory for each one, how to read input that isn't text, and how to react to a single key.

<a id="parse-numbers"></a>

Two related tasks have pages of their own:

- [Turn text into numbers](parse-numbers.html), when the answer should be a number.
- [Read keys one at a time](#read-keys-one-at-a-time), further down, when the program should react to a key without waiting
  for Enter.

## Read a line

`Console.ReadLine()` waits for the user to press Enter and returns the line as a string.
Import `System` and call this function once for each answer. It returns
`false` when the input ends. A [temporary scope](../../memory/temporary/temporary-scopes.html)
frees the line, its trimmed copy and the greeting when the function returns.

<!-- sample: sdk/test/fixtures/temporaryconsole/Program.cs ask -->
```csharp
static bool Greet()
{
    using var scope = Temporary.Open();
    Console.Write("Your name? ");
    string? name = Console.ReadLine();
    if (name == null) return false;
    Console.WriteLine($"Hello, {name.Trim()}!");
    return true;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryconsole/Program.fs ask -->
```fsharp no-check reason="the temporary_console SDK test builds and runs it"
let greet () =
    use scope = Temporary.Open()
    Console.Write("Your name? ")
    let name = Console.ReadLine()
    if isNull name then false
    else
        Console.WriteLine("Hello, " + name.Trim() + "!")
        true
```

Give it two lines of input, `Ada` and `x`, from a file. One call prints
the greeting and leaves the second line for the next read.

```text
Your name? Hello, Ada!
```

`Console.Read()` reads a single character. If you call it after the
greeting, it reads `x`.

Every line of input ends with a **line ending**, which is what the Enter key sends. `ReadLine`
reads the line ending too, but leaves it out of the string. That is why the `Read` after it returns
the `x` and not the Enter key after `Ada`:

```text
Input            A   d   a   [line ending]   x   [line ending]
ReadLine reads   |-------------------------|
Read reads                                   ^
```

`Console.Write` shows the question at once, although the line isn't finished. The user sees it
before the program starts to wait.

### When the input ends

Input can end. A file has a last line, and in a terminal the user can press Ctrl-D (on Windows,
Ctrl-Z and then Enter). `ReadLine` then returns null, and `Read` returns -1, as in .NET. Check for
that in every loop that reads input, because otherwise the loop never stops.

## Read many lines without using more memory

Each `Console.ReadLine()` creates a string. In
[zero mode](../../reference/glossary.html#zero-mode), use a temporary scope
per line as above to free it promptly. For a long stream of input you can
also avoid creating the string in the first place.

The library's [`In`](../../reference/library/in.html) class solves this. You make one buffer, which is a
fixed space for some characters, and `In.ReadLine(buffer)` puts each line into it. The next line is
written over the one before, so the program needs the same memory for ten lines as for ten million.

This program adds up amounts until the input ends:

```csharp no-sample
using System;

Span<char> buffer = stackalloc char[16];
long total = 0;
while (true)
{
    Console.Write("Amount? ");
    int length = In.ReadLine(buffer);
    if (length < 0)
        break; // the end of the input
    if (length > buffer.Length)
    {
        Console.WriteLine($"{length} characters is too long.");
        continue;
    }
    ReadOnlySpan<char> line = buffer.Slice(0, length).Trim();
    if (long.TryParse(line, out long amount))
        total += amount;
    else
        Console.WriteLine($"\"{line}\" isn't a whole number.");
}
Console.WriteLine();
Console.WriteLine($"Total: {total}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let buffer: char[] = Array.zeroCreate 16
let mutable total = 0L

// Reads one amount. Returns false at the end of the input.
let readAmount () =
    Console.Write("Amount? ")
    let length = In.ReadLine(Span<char>(buffer))
    if length < 0 then
        false
    elif length > buffer.Length then
        Console.Write length
        Console.WriteLine " characters is too long."
        true
    else
        let line = ReadOnlySpan<char>(buffer, 0, length).Trim()
        match Int64.TryParse(line) with
        | true, amount -> total <- total + amount
        | _ ->
            Console.Write '"'
            Console.Out.Write line
            Console.WriteLine "\" isn't a whole number."
        true

while readAmount () do
    ()
Console.WriteLine()
Console.Write "Total: "
Console.WriteLine total
```

<div class="lang-text" data-lang="fsharp">

The program prints with `Console.Write` and not with `printfn`, because each `printfn` leaves a few small
objects in memory ([what `printf` leaves behind](../../fsharp/fsharp-memory.html#what-printf-leaves-behind)).

</div>

Put these four lines in a file, `amounts.txt`:

```text
12
abc
12345678901234567890
30
```

Then give the file to the program as its input. On Linux or macOS, in a project called `Amounts`, the command is
`bin/Debug/zero03/Amounts < amounts.txt`:

```text
Amount? Amount? "abc" isn't a whole number.
Amount? 20 characters is too long.
Amount? Amount? 
Total: 42
```

### Make the buffer

<div class="lang-text" data-lang="csharp">

`stackalloc char[16]` makes room for 16 characters that belongs to the running function and
disappears when the function returns, so nothing has to free it. `Span<char>` is the type you use
to reach those characters. A [span](../../reference/glossary.html#span) is a view of memory: it says
where some characters are and how many there are, without holding a copy.

</div>

<div class="lang-text" data-lang="fsharp">

The buffer is an array of 16 characters, made once when the program starts. `Span<char>(buffer)`
gives `In.ReadLine` a view of it. A [span](../../reference/glossary.html#span) says where some
characters are and how many there are, without holding a copy. F# doesn't let a module-level value
be a span, so keep the array and make the span where you need it.

</div>

Choose the size from the longest line you want to accept. A `long` has at most 20 characters with
its sign, so for real amounts you would use 32.

### Check the length

`In.ReadLine` returns a number, and it can mean three things:

| Return value | Meaning | The buffer holds |
|---|---|---|
| `-1` | the end of the input | nothing new |
| `0` to `buffer.Length` | a line of that length | the whole line |
| more than `buffer.Length` | a line that is too long for the buffer | its first `buffer.Length` characters |

Test for the first and the third before you use the line. A line that is too long is read to its
end, and the part that doesn't fit is dropped. So the next call starts at the next line, and you can
tell the user how long the line was.

If the last line of a file has no line ending, it still counts as a line. The call after it returns
`-1`.

### Use the line

<div class="lang-text" data-lang="csharp">

`buffer.Slice(0, length)` is the part of the buffer that this line filled. The rest may still hold
characters from a longer line before it.

</div>

<div class="lang-text" data-lang="fsharp">

`ReadOnlySpan<char>(buffer, 0, length)` is the part of the buffer that this line filled. The rest
may still hold characters from a longer line before it.

</div>

`Trim()` leaves out spaces at both ends. On a span it copies nothing: it only gives you a shorter
view. `TryParse` reads the number directly from that view, so no string is created here either.

The line is good only until the next `In.ReadLine` into the same buffer. When you want to keep the
text, copy it. With an [arena](../../reference/glossary.html#arena), which is a block of memory whose
contents you free all at once, that is `Str.ToArenaString(arena, line)`. [Keep a string](keep-a-string.html)
shows the choices.

The tutorial builds a whole quiz on this loop, starting at
[Read the answers](../../get-started/tutorial/read-answers.html).

## Read bytes instead of lines

Some input isn't text, for example an image that another program sends. `In.Read` fills a span with
bytes exactly as they arrive. It returns how many bytes it put there, and 0 at the end of the input.
Pass a reusable buffer to this function. It returns the number of bytes read,
or `-1` for an empty buffer. For example, a seven-byte buffer takes at least
two reads to count ten bytes. The function creates no strings or arrays.

<!-- sample: sdk/test/fixtures/temporarydocs/UserInput.cs bytes -->
```csharp
static long CountBytes(Span<byte> chunk)
{
    if (chunk.IsEmpty) return -1;
    long total = 0;
    int count;
    while ((count = In.Read(chunk)) > 0)
        total += count;
    return total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/UserInput.fs bytes -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let countBytes (chunk: Span<byte>) =
    if chunk.IsEmpty then -1L
    else
        let mutable total = 0L
        let mutable count = In.Read(chunk)
        while count > 0 do
            total <- total + int64 count
            count <- In.Read(chunk)
        total
```

`In.Read` may return fewer bytes than the span can hold although more are still to come. So don't
treat a short read as the end. Stop only at 0.

`In.ReadLine` and `In.Read` can be used together, for example when a line of text comes before the
data. `Read` continues right after the line that `ReadLine` returned. To write bytes to the output
unchanged, use `Out.WriteUtf8`.

## What the program receives

**Text is read as UTF-8.** Bytes that aren't valid UTF-8 become the character `�` (U+FFFD). An
emoji takes two `char` values, as in every .NET string, so it counts as 2 in the length.

**Windows and Unix line endings both work.** A line may end with `\n` or with `\r\n`. Neither is
stored, so a file written on Windows gives the same lines as one written on Linux.

**`In.Read` changes nothing.** Every byte, including `\r` and 0, arrives as it was sent. The one
exception is typing into a Windows console. It sends `\r\n` for the Enter key, and the `\r` is
dropped. A file or a pipe on Windows isn't changed.

**Input from a file works on every target.** Write `program < answers.txt` and the program reads the
file as if somebody typed it.

## Read only through `In` and `Console`

`In` asks the system for 256 bytes at a time and keeps what it hasn't given you yet. If you also call
the system's own `read()`, for example through a C library, that call misses the bytes `In` has
already taken. `Console` and `In` share the same store, so you can use both.

See also: the [`In` reference](../../reference/library/in.html), [Strings without a GC](strings.html)
and [Handle bad input](../../get-started/tutorial/handle-bad-input.html) in the tutorial.

## Read keys one at a time

A menu should react when the user presses `q`, without waiting for Enter. `Console.ReadLine` can't
do that, because it returns only after Enter. `Console.ReadKey` returns as soon as a key is pressed.
It works as in .NET, and it works on every target.

Call `ReadKeys` to print each key until the user presses `q`. The SDK
can't check `ConsoleKeyInfo.Modifiers` inside `Temporary.Open()` in 0.30.0
(`ZERO036`). Read the values first, then open a temporary scope for the
formatted output of just one key.

<!-- sample: sdk/test/fixtures/temporarydocs/UserInput.cs keys -->
```csharp
static int Has(ConsoleKeyInfo key, ConsoleModifiers modifier)
{
    return (key.Modifiers & modifier) != 0 ? 1 : 0;
}

static void PrintKey(ConsoleKeyInfo key)
{
    int shift = Has(key, ConsoleModifiers.Shift);
    int alt = Has(key, ConsoleModifiers.Alt);
    int ctrl = Has(key, ConsoleModifiers.Control);
    int code = (int)key.Key;
    int character = key.KeyChar;
    using var scope = Temporary.Open();
    Console.Write($"key {code,3} char {character,4} ");
    Console.WriteLine($"shift {shift} alt {alt} ctrl {ctrl}");
}

static void ReadKeys()
{
    while (true)
    {
        ConsoleKeyInfo key = Console.ReadKey(intercept: true);
        if (key.KeyChar == 'q') return;
        PrintKey(key);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/UserInput.fs keys -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let has (key: ConsoleKeyInfo) (modifier: ConsoleModifiers) =
    if key.Modifiers &&& modifier <> enum 0 then 1 else 0

let printKey (key: ConsoleKeyInfo) =
    let shift = has key ConsoleModifiers.Shift
    let alt = has key ConsoleModifiers.Alt
    let ctrl = has key ConsoleModifiers.Control
    let code = int key.Key
    let character = int key.KeyChar
    use scope = Temporary.Open()
    Console.Write($"key {code,3} char {character,4} ")
    Console.WriteLine($"shift {shift} alt {alt} ctrl {ctrl}")

let readKeys () =
    let mutable key = Console.ReadKey(true)
    while key.KeyChar <> 'q' do
        printKey key
        key <- Console.ReadKey(true)
```

`Has` returns 1 for each modifier held down with the key. Press Shift+Z,
the Up arrow and F1 to get these lines.

```text
key  90 char   90 shift 1 alt 0 ctrl 0
key  38 char    0 shift 0 alt 0 ctrl 0
key 112 char    0 shift 0 alt 0 ctrl 0
```

A key has two parts, and you need both:

- `KeyChar` is the character, for keys that have one. Use it for letters and digits. Here it is 90,
  the code of `Z`.
- `Key` is a `ConsoleKey` value, which names the key itself. Use it for keys without a character,
  such as `ConsoleKey.UpArrow` or `ConsoleKey.F1`. Their `KeyChar` is 0.

`intercept: true` means that the key isn't shown on the screen. Without it, the character appears as
the user types it.

The arrows, Home, End, Page Up, Page Down, Insert, Delete and F1 to F12 all have their `ConsoleKey`.

### Check for a key without waiting

A game can't stop at every frame to wait for a key. `Console.KeyAvailable` is true when a key is
already there. Call `ReadKey` only then, and it returns at once.

### When the input isn't a keyboard

If the input comes from a file or from another program, `ReadKey` returns its characters one by one.
Terminals send an arrow key as a few characters that start with the Escape character, such as
`ESC [ A` for the Up arrow. `ReadKey` recognizes these in a file too and returns the arrow key.

This is different on .NET. There, `ReadKey` and `KeyAvailable` throw an `InvalidOperationException` as soon
as the input isn't a keyboard.

When that input ends, `ReadKey` has no key to return. It throws `InvalidOperationException`, which
ends the program, unless you catch it, with the message `Console.ReadKey: the end of input`.

### What each target can report

| Target | Where `ReadKey` gets the key | Shift, Alt, Control |
|---|---|---|
| Linux, macOS, in a terminal | the terminal, which stops waiting for Enter during the call | yes |
| Windows | the console's key events | yes |
| DOS | the console's key events | yes |
| UEFI | the firmware's keyboard | no |
| Commodore 64 | the keyboard buffer of its built-in system, the KERNAL | no |
| WebAssembly, microcontrollers | no terminal: always the next character of the input | only if the input contains a terminal's codes for them |
| any target, input from a file or a program | the next character of the input | only if the input contains a terminal's codes for them |

On DOS, reading from a real keyboard hasn't been tested. The tests feed it input from a file, which
works as on any target.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `In` is `lib/In.cs`. `samples/Keys.cs` and `samples/Pipe.cs` hold the excerpts. The amounts program
  has no sample.
- `test.sh` feeds Pipe `tests/input/Pipe.txt` (`./run.sh Pipe < tests/input/Pipe.txt`) and Keys
  `tests/input/Keys.txt`. The quiz, `samples/Quiz.cs`, reads `tests/input/Quiz.txt`, which has a word,
  invalid UTF-8, a line that is too long, a `\r\n` line, an empty line and a last line without a line
  ending.
- Input from a file works with every target's flag: `./run.sh --wasm Quiz < answers.txt`,
  `./run.sh --dos Quiz < answers.txt`.

- `sdk/test/run.sh temporary_console` checks the greeting in C# and F#.
- `sdk/test/run.sh temporary_docs` checks the key loop and byte count in `UserInput.cs` and `UserInput.fs`.
