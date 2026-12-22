---
title: Keep a string
index: 15
---

# Keep a string

A program often reads text into a **buffer**, a fixed piece of memory that it uses again for every line. That
saves memory, but each line overwrites the one before. If you want to use a line later, you have to copy it out of
the buffer first.

This page shows how to make that copy, and how to choose where it lives, so that it stays as long as you need it
and no longer.

## Why the text changes

A quiz reads the answer `17` into its buffer, and then reads `42` for the next question. In between it keeps a
**span** of the first answer. A span is a view: it says "two characters, starting here", but the characters
themselves are still in the buffer. So after the second read, the span shows `42`:

```text
                         buffer                 span of the first answer
after the first read     [1][7]                 shows 17
after the second read    [4][2]                 shows 42
```

If you only want to check an answer, that is no problem: use the span at once and forget it. If you want to list
the wrong answers at the end, copy each wrong answer while it is still in the buffer.

## Copy it to a string

The simplest copy is the one you know from .NET. `ToString()` on a span makes a new string:

```csharp no-sample
Span<char> buffer = stackalloc char[32];
int length = In.ReadLine(buffer);
if (length < 0 || length > buffer.Length)
    return;   // no more input, or a line that didn't fit
string answer = buffer.Slice(0, length).ToString();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let buffer: char[] = Array.zeroCreate 32
let length = In.ReadLine(Span<char>(buffer))
if length >= 0 && length <= buffer.Length then
    let answer = String(buffer, 0, length)
    printfn "%s" answer
```

`In.ReadLine` puts the line into the buffer and returns its length. The length is negative at the end of the input.
It is larger than the buffer if the line didn't fit.

The new string is on the heap, and in a native Zero program nothing frees it until the program ends. If you keep a
few strings, for example the three wrong answers of a quiz, this is all you need.

If you keep strings again and again, for example some for every request of a server, they pile up. Then put them in
an arena.

## Copy it into an arena

An **arena** is a block of memory that you create, and that you can empty in one step. Strings in it are ordinary
strings, but you decide when they go. `Str.ToArenaString` makes the copy:

```csharp no-sample
Arena keep = Arena.Create(4096);
var answer = Str.ToArenaString(keep, buffer.Slice(0, length));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let keep = Arena.Create(4096un)
let answer = Str.ToArenaString(keep, ReadOnlySpan<char>(buffer, 0, length))
```

Now the next read can overwrite the buffer, and `answer` still says `17`:

```text
                         buffer                 keep
after the first read     [1][7]                 "17"
after the second read    [4][2]                 "17"
```

The result is null if the arena can't get more memory. On a desktop that is rare. On a small machine, or when the
arena has a limit, check for it. If you make the arena with `throwOnOutOfMemory: true`, it throws an
`OutOfMemoryException` instead, and you don't need to check.

You can pass a string instead of a span. That is how you move a string to another arena, before you empty the one it
is in.

When you no longer need the strings, empty the arena with `Reset()`, or give its memory back with `Destroy()`. Both
free every string in it at once, so make sure that nobody still uses one.

## Keep many strings in a list

.NET's `List<string>` works for this. If you want the list itself in the arena too, use `RefList<string>`. It is one
of Zero's [arena collections](choose-a-collection.html#when-to-use-an-arena-collection-instead). Here is how a quiz
keeps its mistakes, in three parts. First it makes the arena and the list:

<!-- sample: samples/Quiz.cs keep -->
```csharp
// Lives until the end: the mistakes are kept here, the list and its strings.
Arena keep = Arena.Create(4096);
RefList<string> mistakes = RefList<string>.Create(keep);
if (!mistakes.IsCreated)
{
    Console.WriteLine("Arena.Create failed");
    return 1;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Quiz.fs keep -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Lives until the end: the mistakes are kept here, the list and its strings.
let keep = Arena.Create(4096un)
let mistakes = RefList<string>.Create(keep)
if not mistakes.IsCreated then
    printfn "Arena.Create failed"
    exit 1
```

`IsCreated` is false if there was no memory for the list.

For each wrong answer, it adds a line of text. It doesn't need the buffer for that, because the numbers are already
in variables. `Str.Format(arena, $"...")` builds the text directly in the arena, so there is no second string to
copy. In F#, `arena.Sprintf` does the same with a `printf` format:

<!-- sample: samples/Quiz.cs record -->
```csharp
else
{
    Console.WriteLine($"no, it's {a + b}");
    // Kept until the end, so the string is built in `keep`, not in
    // the buffer the next answer overwrites.
    mistakes.Add(Str.Format(keep, $"  {a} + {b} = {a + b}, not {value}")!);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Quiz.fs record -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Kept until the end, so the line is made in `keep`, not on the heap for
// good (sprintf's) or in the buffer the next answer overwrites.
let remember a b (answer: int64) =
    let line = keep.Sprintf "  %d + %d = %d, not %d" a b (a + b) answer
    mistakes.Add(line) |> ignore
```

At the end it prints them:

<!-- sample: samples/Quiz.cs report -->
```csharp
Console.WriteLine($"{right} of {asked} right");
if (mistakes.Count > 0)
{
    Console.WriteLine("Mistakes:");
    foreach (string mistake in mistakes)
        Console.WriteLine(mistake);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Quiz.fs report -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
printfn "%d of %d right" right asked
if mistakes.Count > 0 then
    printfn "Mistakes:"
    for mistake in mistakes do
        printfn "%s" mistake
```

With one wrong answer, `7` for the question 5 + 0, the end of the output is:

```text
3 of 5 right
Mistakes:
  5 + 0 = 5, not 7
```

Remember that a list holds references to strings and not the characters. If you put a string from another arena into
the list, and then empty that arena, the list refers to freed memory. So copy the string into an arena that lives
as long as the list.

## Build a long text and keep only the result

When you build a text piece by piece, it outgrows its memory several times, and each time the old memory is left
behind. To keep that out of your arena, build the text in [scratch memory](use-scratch-memory.html), which is
freed when the function you pass to `Arena.Scratch` returns. Then copy only the finished text:

<!-- sample: samples/Strings.cs scratch -->
```csharp
// Or build in scratch memory and copy only the result out: the
// draft goes when the callback returns, the copy stays in s_arena.
string? kept = Arena.Scratch(ref s_arena,
    static (scoped ScratchScope scratch, scoped ref Arena keep) =>
    {
        ScratchText draft = scratch.Text();
        for (int i = 0; i < 50; i++)
            draft.Append($"{i} ");
        return draft.ToArenaString(keep);
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Strings.fs scratch -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Build in scratch memory and copy only the result out: the draft goes
// when the callback returns, the copy stays in `arena`.
let numbersInto =
    ScratchFuncIn<Arena, string>(fun scratch keep ->
        let draft = scratch.Text()
        for i in 0 .. 49 do
            draft.Append(i)
            draft.Append(' ')
        draft.ToArenaString(keep))
let kept = Arena.Scratch(arena, numbersInto)
```

`draft.ToArenaString(keep)` makes the copy. `kept` is a string with the numbers from 0 to 49. A
[`StrBuilder`](../../reference/strbuilder.html), the library's string builder for an arena of your own, has the same
method.

## Keep a string from a scope

If the text is made inside a scope, which frees its objects when it closes, copy it before that. How you do it
depends on the scope:

| Scope | How to keep a string |
|---|---|
| `Temporary.Run` in C#, `temporary { }` in F# | Return the string. It is copied for you ([Keep a receipt](temporary-scopes.html#keep-a-receipt)). |
| `OpenObjectScope()` | `scope.CopyOut(text)`, or in F# `return text` from `arena { }` ([an example](run-dotnet-code-in-an-arena.html#free-the-objects-of-every-round)). |
| Either kind of object scope, into an arena you choose | `Str.ToArenaString(keep, text)` |
| A list or an object with strings in it | `arena.CopyOut(value)` copies all of it ([Keep a result](run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout)). |

<a id="keys-are-copied-values-arent"></a>

## Count words without making strings

Sometimes the text is a key in a dictionary, for example when you count words. `StrDict<TValue>` is a dictionary for
that. You look things up with a span, and it copies the key into its own arena only when the key is new. So you can
read every word into the same buffer:

<!-- sample: samples/Collections.cs word-counts -->
```csharp
const string sentence = "the cat and the hat and the bat";
foreach (Range r in sentence.AsSpan().Split(' ')) // no allocation
{
    ReadOnlySpan<char> w = sentence.AsSpan()[r];
    for (int i = 0; i < w.Length; i++)
        wordBuffer[i] = w[i];
    ReadOnlySpan<char> key = wordBuffer.Slice(0, w.Length);
    counts.TryGet(key, out int n);
    counts.Set(key, n + 1);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let countWord (counts: StrDict<int>) (word: ReadOnlySpan<char>) =
    let mutable n = 0
    counts.TryGet(word, &n) |> ignore
    counts.Set(word, n + 1) |> ignore
```

In C#, `counts` is a `StrDict<int>`, and `wordBuffer` has room for 8 characters. The sentence has 8 words, 5 of them
different, and `counts` holds one copy of each: `the` has the count 3, `and` 2, and the others 1.

**The values are not copied.** If the values are strings too, the dictionary only refers to them, as a list does.
Put them in an arena that lives as long as the dictionary, for example in the same one:

<!-- sample: samples/Collections.cs labels -->
```csharp
var labels = StrDict<string>.Create(arena); // values can be references too
labels.Set("ok", "fine");
labels.Set("ok", Str.Format(arena, $"fine x{2}")!);
```

The word `"fine"` is written in the program, so it is always there. The second value is made in the same arena as the
dictionary, and both go together.

When you remove a key, its copy stays in the arena until you reset the arena.

## Mistakes to avoid

**Adding strings with `+` in a loop.** Each `+` makes a new string on the heap, and nothing frees it, unless a scope is
open. In a loop, use `Str.Concat(arena, a, b)`, or build the text in scratch memory as above.

**Using a string after its arena was emptied.** The memory of the string is used for something else, so the text is
suddenly different. A Debug build on a desktop stops at the first use of such a string:
[Catch arena mistakes](catch-arena-mistakes.html#use-after-free). A Release build doesn't check, and may simply print
the wrong text.

## See also

- [Strings without a GC](../../concepts/strings.html): when text needs memory at all.
- [Format text](../text/format-text.html): what you can write in `$"..."` and with `Str.Format`.
- [Keep the mistakes](../../tutorial/keep-the-mistakes.html): the quiz of the tutorial, which saves three numbers per
  mistake and needs no strings.
- The reference pages [`Str`](../../reference/str.html), [`StrBuilder`](../../reference/strbuilder.html),
  [`RefList`](../../reference/reflist.html) and [`StrDict`](../../reference/strdict.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The quiz is `samples/Quiz.cs` and `samples/Quiz.fs`. The other examples come from `samples/Strings.cs`,
`samples/Strings.fs` and `samples/Collections.cs`.
