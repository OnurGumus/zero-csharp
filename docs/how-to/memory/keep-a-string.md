---
title: Keep a string
index: 4
---

# Keep a string

In .NET, a string lives as long as something refers to it, and the garbage collector takes the ones
you drop. Building one per round of a loop is the normal thing to do:

```text
  .NET                                   here, if the rounds' strings are dropped
  ----                                   ----------------------------------------
  var sb = new StringBuilder();          the same code works, and every
  foreach (var item in items)            ToString() stays on the heap for good:
  {                                      a leak per round
      sb.Clear();
      sb.Append(item.Name).Append(':');  so build the text where it can be
      ...                                freed (scratch memory, an arena you
      string line = sb.ToString();       reset, an object scope) and copy out
      if (Matches(line))                 only the strings you keep, into an
          kept.Add(line);                arena that lives as long as they do
  }
```

Most text in a zero-mode program lives somewhere short-lived like that: a line read into a stack
buffer, text built in `Arena.Scratch`, the contents of a `StrBuilder`, a string made inside an
object scope. To keep one past that, copy it into an arena that lives as long as you need the text.
This guide shows the ways to make that copy and how to collect the results. (When every string is
kept anyway, plain `ToString()` and `+` are fine: there is nothing to free.)

## Decide where the string will live

Create an arena for the lifetime of what you keep. The quiz keeps its mistakes until the end of the
run, so it creates one arena for them, and the list that holds them lives there too:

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

`RefList<string>.Create` returns a not-created list if the arena couldn't be created or is full, which
`IsCreated` tells you.

## Copy a span: `Str.ToArenaString`

A line from `In.ReadLine` is a slice of your buffer and is overwritten by the next read.
`Str.ToArenaString(arena, span)` copies it into a new string in the arena:

```csharp no-sample
string kept = Str.ToArenaString(keep, buffer.Slice(0, length));
```

Any `ReadOnlySpan<char>` works, and a `string` converts to one implicitly, so the same call copies a
string out of an arena that is about to be reset.

## Format straight into the long-lived arena: `Str.Format`

When the string you keep is formatted anyway, format it in the arena it will live in. No copy is
needed:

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

`Str.Format(arena, $"...")` builds the string in that arena and returns it. The holes are formatted
straight into arena memory (see [Format text](../text/format-text.html)).

## Build in scratch, keep only the result: `ToArenaString`

Text that grows as it is built leaves its old buffers behind until its memory is freed. Build it in
`Arena.Scratch`, which frees everything when the callback returns, and copy only the finished text
into the arena that keeps it:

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

The compiler makes sure the draft isn't used after the callback, so there is nothing to reset and no
`unsafe`. A `StrBuilder` of yours has the same `ToArenaString(keep)`, for text built in an arena you
reset yourself; without an argument it copies into the builder's own arena. Each returns null if the
target arena is out of memory.

## Copy out of an object scope: `Str.ToArenaString` or `Arena.CopyOut`

Code run in an [object scope](run-dotnet-code-in-an-arena.html) makes its strings in the scope's
arena, and they die with it. Copy the one you keep before the scope ends: `Str.ToArenaString(keep,
s)` for a string. For a string that is part of something bigger, a `List<string>` or an object of
yours, `Arena.CopyOut` copies the whole value and the strings it reaches;
[Keep a result](run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout) shows it.

## Collect the strings

`ArenaList<T>` takes only unmanaged types, so strings go in a `RefList<string>` (or .NET's
`List<string>`, see [Choose a collection](choose-a-collection.html)), and `foreach` gives them back:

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

A `RefList` stores references, not copies. The list can live in one arena and the strings in another,
but every string must outlive the list's use of it. A string built in a scratch arena dangles once
that arena is reset, even if the list lives elsewhere. `RefDict<TKey, string>` follows the same rule
for its values.

### Keys are copied, values aren't

`StrDict<TValue>` looks up keys by their text and takes them as `ReadOnlySpan<char>`. A new key is
copied into the map's own arena, so a key read into a buffer that is then overwritten is safe. In
`samples/Collections.cs`, `counts` is a `StrDict<int>` and every word is copied into the same
8-character `wordBuffer` before it is counted:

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

The same holds for keys built in scratch memory: the sample formats 500 keys, one after another, into
the same `ScratchText` inside `Arena.Scratch`, sets each in the map, and later removes and finds them
by text with keys made the same way.

Values are stored as they are. A `StrDict<string>` holds references to its value strings, exactly like
`RefList`, so a value string must live as long as the map uses it:

<!-- sample: samples/Collections.cs labels -->
```csharp
var labels = StrDict<string>.Create(arena); // values can be references too
labels.Set("ok", "fine");
labels.Set("ok", Str.Format(arena, $"fine x{2}")!);
```

Here the formatted value lives in the same arena as the map, so they go together. The literal `"fine"`
isn't in any arena, and the sample stores it directly.

`Clone(target)` on a `StrDict` copies the keys into the target arena too; values, again, are copied as
they are.

## Watch out for

- **Check for null when memory can run out.** `Str.ToArenaString`, `Str.Format` and `Str.Concat` return
  null if the arena isn't created or is full. An arena created with `throwOnOutOfMemory: true` throws
  `OutOfMemoryException` instead, so nothing needs checking (see
  [Catch arena mistakes](catch-arena-mistakes.html)).
- **`a + b` never frees.** `+` on strings allocates with calloc, and nothing is ever freed (unless
  it runs inside an [object scope](run-dotnet-code-in-an-arena.html)).
  That is fine once; in a loop, use `Str.Concat(arena, a, b)`.
- **Freeing the arena frees the strings.** `Restore`, `Reset` and `Destroy` free the strings in an
  arena along with everything else. Under `Arena.DebugChecks` a stale string's memory reads `0xDD`
  bytes, but only collections check themselves; `PageProtection.UseAfterFree` stops the program at the first
  use of a stale string (see [Catch arena mistakes](catch-arena-mistakes.html#use-after-free)).
- **A removed key's copy stays.** `StrDict.Remove` leaves the copied key in the arena until the arena
  is reset.

See also: [Strings without a GC](../../concepts/strings.html),
[Memory without a GC](../../concepts/memory.html), the [`Str`](../../reference/str.html),
[`StrBuilder`](../../reference/strbuilder.html), [`RefList`](../../reference/reflist.html) and
[`StrDict`](../../reference/strdict.html) reference, and the tutorial's
[Keep the mistakes](../../tutorial/keep-the-mistakes.html).
