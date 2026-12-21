---
title: Read input from the user
index: 1
---

# Read input from the user

You want to ask the user a question and use the answer. `Console.ReadLine` does that as in .NET.
This page starts there. It then shows how to read many lines without using more memory for each
one, and how to read input that isn't text.

<a id="parse-numbers"></a>
<a id="read-keys-one-at-a-time"></a>

Two related tasks have pages of their own:

- [Turn text into numbers](parse-numbers.html), when the answer should be a number.
- [Read keys one at a time](read-keys.html), when the program should react to a key without waiting
  for Enter.

## Read a line

`Console.ReadLine()` waits for the user to press Enter and returns the line as a string.
`Console.Read()` returns one character. This example uses both:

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

Give it two lines of input, `Ada` and `x`, from a file. It prints:

```text
Your name? Hello, Ada.
Read: x
```

The answers aren't in the output because the terminal shows only what somebody types into it, and
here nobody did.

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

Each `Console.ReadLine()` creates a new string. In .NET the garbage collector removes strings you
no longer use. A program built in [zero mode](../../concepts/glossary.html#zero-mode) has no
garbage collector, so by default every string stays in memory until the program ends. For a few
answers that doesn't matter. A program that reads lines for hours should not create a string for
each one.

The library's [`In`](../../reference/in.html) class solves this. You make one buffer, which is a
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
objects in memory ([what `printf` leaves behind](../fsharp/fsharp-memory.html#what-printf-leaves-behind)).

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
to reach those characters. A [span](../../concepts/glossary.html#span) is a view of memory: it says
where some characters are and how many there are, without holding a copy.

</div>

<div class="lang-text" data-lang="fsharp">

The buffer is an array of 16 characters, made once when the program starts. `Span<char>(buffer)`
gives `In.ReadLine` a view of it. A [span](../../concepts/glossary.html#span) says where some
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
text, copy it. With an [arena](../../concepts/glossary.html#arena), which is a block of memory whose
contents you free all at once, that is `Str.ToArenaString(arena, line)`. [Keep a string](../memory/keep-a-string.html)
shows the choices.

The tutorial builds a whole quiz on this loop, starting at
[Read the answers](../../tutorial/read-answers.html).

## Read bytes instead of lines

Some input isn't text, for example an image that another program sends. `In.Read` fills a span with
bytes exactly as they arrive. It returns how many bytes it put there, and 0 at the end of the input.
This loop reads everything in pieces of 7 bytes. `Take` stands for whatever you do with a byte:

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

See also: the [`In` reference](../../reference/in.html), [Strings without a GC](../../concepts/strings.html)
and [Handle bad input](../../tutorial/handle-bad-input.html) in the tutorial.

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
