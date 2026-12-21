---
title: Use scratch memory
index: 3
---

# Use scratch memory

Many calculations need some memory only while they run: a copy of an array to sort, a list to collect
things in, or a buffer to build a text. In .NET you make an array or a list and forget it, and the
garbage collector frees it later. A native Zero program has no garbage collector, so every such array
stays in memory until the program ends.

**Scratch memory** is for this case. You put the calculation in a function and pass it to
`Arena.Scratch`. The function gets memory to work with, returns its result, and everything else it used
is free again. The compiler checks that you don't keep any of that memory by mistake.

<a id="the-smallest-example"></a>

## Sort a copy

A scoreboard lists four players in the order they joined. You want the middle score, and for that you
have to sort the scores. But sorting the array itself would give the scores to the wrong players:

```text
Player             Ada   Bob   Cal   Dee
Scores              5     3     8     1      must stay in this order
Sorted copy         1     3     5     8      needed only for a moment
```

So copy the scores into scratch memory and sort the copy:

```csharp no-sample
int[] scores = { 5, 3, 8, 1 };
int median = Arena.Scratch((ReadOnlySpan<int>)scores,
    static (scoped ScratchScope scratch, ReadOnlySpan<int> input) =>
    {
        // A copy to sort, so the caller's array keeps its order.
        Span<int> copy = scratch.AllocSpan<int>(input.Length);
        input.CopyTo(copy);
        copy.Sort();
        return copy[copy.Length / 2];
    });
Console.WriteLine($"Median {median}, first score {scores[0]}");
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs scratch -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The data going in, by value: a span of the caller's array. The callback
// is made once, a module-level value, as C#'s static lambda is.
let medianOf =
    ScratchFuncIn<ReadOnlySpan<int>, int>(fun scratch input ->
        // A copy to sort, so the caller's array keeps its order.
        let copy = scratch.AllocSpan<int>(input.Length)
        input.CopyTo(copy)
        copy.Sort()
        copy[copy.Length / 2])

let scores = [| 5; 3; 8; 1 |]
let median = Arena.Scratch(ReadOnlySpan<int>(scores), medianOf)
```

The C# program prints:

```text
Median 5, first score 5
```

The median is 5, and the array still begins with Ada's 5. (With four scores there are two in the middle,
3 and 5. The code takes the larger one, at position `4 / 2 = 2`.)

## What each part does

`Arena.Scratch` takes two things: the data your function needs, here the scores, and the function itself.
It calls the function at once, and returns what the function returns.

Inside the function you have two parameters:

- **`scratch`** is where you get memory. `scratch.AllocSpan<int>(4)` gives you room for four numbers, all
  zero at first. The result is a `Span<int>`, which you use like an array: it has a `Length`, and
  `copy[0]` is the first number.
- **`input`** is the data you passed in. A `ReadOnlySpan<int>` lets the function read your array without
  copying it.

When the function returns, the memory of `copy` is free, and the next call uses it again. Only the
`int` comes back:

```text
 while the function runs                 after it returned

 scratch: | copy: 1 3 5 8 | free ...     scratch: | free ...             |
 scores:  5 3 8 1                        scores:  5 3 8 1
                                         median:  5
```

<div class="lang-text" data-lang="csharp">

**Why `static`?** A lambda that uses a variable from outside, such as `scores`, needs a new object on every
call to hold that variable. Nothing would free those objects. The word `static` makes the compiler refuse
such a lambda, so you pass the data as `input` instead. A `static` lambda is created once, on its first
call, and later calls allocate nothing.

**Why `scoped`?** It tells the compiler that `scratch` must not leave the function. You write it in front
of `ScratchScope` every time.

</div>

<div class="lang-text" data-lang="fsharp">

**Why is the function a value of its own?** `medianOf` is created once, when the program starts. If you wrote
the function inside the call, and it used a variable from outside such as `scores`, F# would create a new
object for it on every call, and nothing would free those. That is also why the data goes in as `input`.

`ScratchFuncIn<ReadOnlySpan<int>, int>` is the type of the function: it takes a `ReadOnlySpan<int>` and
returns an `int`. For a function that returns nothing, use `ScratchActionIn`.

</div>

## The compiler keeps scratch memory inside

What if you return the copy itself, or store it somewhere? Then your code would later read memory that is
used for something else. The compiler refuses that, so you find out during the build.

<div class="lang-text" data-lang="csharp">

For example, this function tries to hand the span to the caller:

```csharp no-sample
Span<int> sorted = default;
Arena.Scratch(ref sorted,
    static (scoped ScratchScope scratch, scoped ref Span<int> result) =>
    {
        result = scratch.AllocSpan<int>(4);   // error
    });
```

```text
error CS8352: Cannot use variable 'scoped ScratchScope scratch' in this context because it may
expose referenced variables outside of their declaration scope
```

You get an error too when you return a span or a `ref`, when you put one into a field or a static, and
when you pass on the `scratch` object itself. The reason is that a span and a `ScratchScope` are
`ref struct`s, types that C# allows only in local variables and parameters. If you forget the word
`scoped`, the lambda doesn't fit `Arena.Scratch` any more, and that is an error as well.

</div>

<div class="lang-text" data-lang="fsharp">

These are compile errors in F#:

- a function inside your function that uses the span,
- a field, a `ref` cell or a module-level value that holds the span,
- returning the span.

The reason is that a span and a `ScratchScope` are `ref struct`s, types that F# allows only in local values
and parameters.

</div>

If you want to keep something, return a number or a struct, or
[copy the result into an arena](#keep-a-text-or-a-list).

## Lists, text and dictionaries

Besides spans, `scratch` can make collections that grow as you add to them:

| In .NET you write | Inside the function you write |
|---|---|
| `new int[n]` or `ArrayPool.Rent(n)` | `scratch.AllocSpan<int>(n)` |
| `new List<int>()` | `scratch.List<int>()` |
| `new Dictionary<int, int>()` | `scratch.Dict<int, int>()` |
| `new HashSet<int>()` | `scratch.HashSet<int>()` |
| `new StringBuilder()` | `scratch.Text()` |

They hold numbers, enums, and structs made only of those. (Such types are called unmanaged.) A list of
strings or other objects is `scratch.RefList<string>()`. Only the list is in scratch memory then, and the
strings stay where they were made.

This example counts in a dictionary how often each number of a die came up, and returns the most common
one:

<div class="lang-text" data-lang="csharp">

`Job` is a small struct for the data that goes in. The program passes it by `ref`, which the
[next section](#pass-data-in) explains:

<!-- sample: samples/Scratch.cs state -->
```csharp
// What Arena.Scratch passes to its callback by ref: the data going in.
public ref struct Job
{
    public ReadOnlySpan<int> Input;
}
```

</div>

<!-- sample: samples/Scratch.cs dict -->
```csharp
// Count each roll in a dictionary that goes away with the scratch
// memory; only the most common roll comes out.
int[] rolls = { 3, 6, 3, 1, 6, 3 };
var dice = new Job { Input = rolls };
int mostCommon = Arena.Scratch(ref dice,
    static (scoped ScratchScope scratch, scoped ref Job state) =>
    {
        ScratchDict<int, int> counts = scratch.Dict<int, int>();
        int best = 0, bestCount = 0;
        foreach (int roll in state.Input)
        {
            counts.TryGet(roll, out int count);
            counts.Set(roll, ++count);
            if (count > bestCount)
                (best, bestCount) = (roll, count);
        }
        return best;
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs dict -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Count each roll in a dictionary that goes away with the scratch memory;
// only the most common roll comes out.
let mostCommonOf =
    ScratchFuncIn<ReadOnlySpan<int>, int>(fun scratch rolls ->
        let counts = scratch.Dict<int, int>()
        let mutable best = 0
        let mutable bestCount = 0
        for roll in rolls do
            let mutable count = 0
            counts.TryGet(roll, &count) |> ignore
            count <- count + 1
            counts.Set(roll, count) |> ignore
            if count > bestCount then
                best <- roll
                bestCount <- count
        best)

let rolls = [| 3; 6; 3; 1; 6; 3 |]
let mostCommon = Arena.Scratch(ReadOnlySpan<int>(rolls), mostCommonOf)
```

The result is 3, which came up three times. The dictionary is gone.

## Pass data in

<div class="lang-text" data-lang="csharp">

The two examples above gave their data to the function in two ways:

| Way | In the call | In the lambda | Use it when |
|---|---|---|---|
| By value | `Arena.Scratch(data, ...)` | `ReadOnlySpan<int> input` | the function only needs to read the data, or fills a span of yours |
| By `ref` | `Arena.Scratch(ref job, ...)` | `scoped ref Job state` | the function needs several things at once, or changes them |

By value, the function gets a copy of what you pass. By `ref`, it works with your variable itself, so you
see its changes afterwards. A `Job` like the one above can hold several spans and numbers. It has to be a
`ref struct` if it holds a span, because only a `ref struct` can have a span as a field.

</div>

<div class="lang-text" data-lang="fsharp">

F# passes the data by value, so the function gets a copy of it. To pass several things, put them in a
struct.

There is also a form that passes your variable itself, by reference, so that the function can change it. F#
can use it for a struct or a record of ordinary values. It can't use it for a `ref struct`, such as a span,
because F# doesn't check that the function doesn't store scratch memory in there. The build refuses that
with error [ZERO006](../../concepts/glossary.html#zero-warnings).
[Write F#](../fsharp/write-fsharp.html#temporary-memory-f-checks) has an example of both.

</div>

A copy of a span still shows the same items as the original. So a function can also fill an array of yours,
even when you pass the span by value:

<!-- sample: samples/Scratch.cs input -->
```csharp
// An input passed by value: the callback gets a copy of the span,
// which points at the same items, so it can fill them.
Span<int> squares = stackalloc int[4];
Arena.Scratch(squares,
    static (scoped ScratchScope scratch, Span<int> output) =>
    {
        ScratchList<int> work = scratch.List<int>();
        for (int i = 1; i <= output.Length; i++)
            work.Add(i * i);
        work.AsSpan().CopyTo(output);
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs input -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// An input passed by value: the callback gets a copy of the span, which
// points at the same items, so it can fill them.
let squaresInto =
    ScratchActionIn<Span<int>>(fun scratch output ->
        let work = scratch.List<int>()
        for i in 1 .. output.Length do
            work.Add(i * i)
        work.AsSpan().CopyTo(output))

let squares: int[] = Array.zeroCreate 4
Arena.Scratch(Span<int>(squares), squaresInto)
```

Afterwards `squares` holds 1, 4, 9 and 16.

## Keep a text or a list

A string or a list can't simply be returned, because its characters or items are in scratch memory. Copy it
to a place that lives longer. That place is an **arena**, a block of memory that you create, and that keeps
everything in it until you free it.

`ToArenaString(arena)` copies a text into an arena, and gives you an ordinary string:

<!-- sample: samples/Scratch.cs lists -->
```csharp
// Lists and text from the scope grow as needed and go away with the
// rest of the scratch memory. The string to keep is copied out into
// an arena of yours.
Arena keep = Arena.Create(4096);
string? report = Arena.Scratch(ref keep,
    static (scoped ScratchScope scratch, scoped ref Arena target) =>
    {
        ScratchList<int> evens = scratch.List<int>(4);
        for (int i = 18; i >= 0; i -= 2)
            evens.Add(i);
        evens.AsSpan().Sort();

        ScratchText text = scratch.Text();
        text.Append($"{evens.Count} evens:");
        foreach (int even in evens)
            text.Append($" {even}");
        return text.ToArenaString(target);
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs lists -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Lists and text from the scope grow as needed and go away with the rest
// of the scratch memory. The string to keep is copied out into an arena of
// yours.
let evensReport =
    ScratchFuncIn<Arena, string>(fun scratch target ->
        let evens = scratch.List<int>(4)
        for i in 18 .. -2 .. 0 do
            evens.Add(i)
        evens.AsSpan().Sort()

        let text = scratch.Text()
        text.Append(evens.Count)
        text.Append(" evens:")
        for even in evens do
            text.Append(' ')
            text.Append(even)
        text.ToArenaString(target))

let keep = Arena.Create(4096un)
let report = Arena.Scratch(keep, evensReport)
```

`report` is `10 evens: 0 2 4 6 8 10 12 14 16 18`. The list and the unfinished text are gone, and the string
is in `keep`. It is null if the arena couldn't get more memory.

`Clone(arena)` does the same for a collection:

<!-- sample: samples/Scratch.cs list-clone -->
```csharp
// Clone copies a scratch list into an arena of yours: the items
// to keep, without the scratch list's spare room.
ArenaList<int> squaresKept = Arena.Scratch(ref keep,
    static (scoped ScratchScope scratch, scoped ref Arena target) =>
    {
        ScratchList<int> squares = scratch.List<int>();
        for (int i = 1; i <= 5; i++)
            squares.Add(i * i);
        return squares.Clone(target);
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs list-clone -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Clone copies a scratch list into an arena of yours: the items to keep,
// without the scratch list's spare room.
let squaresList =
    ScratchFuncIn<Arena, ArenaList<int>>(fun scratch target ->
        let squares = scratch.List<int>()
        for i in 1 .. 5 do
            squares.Add(i * i)
        squares.Clone(target))

let keptList = Arena.Scratch(results, squaresList)
```

The copy has another type, because it is now one of the
[arena collections](use-arena-collections.html), which you can store and pass around freely:

| In scratch memory | `Clone(arena)` gives |
|---|---|
| `ScratchList<T>` | `ArenaList<T>` |
| `ScratchRefList<T>` | `RefList<T>` |
| `ScratchDict<TKey, TValue>` | `Dict<TKey, TValue>` |
| `ScratchHashSet<T>` | `ArenaHashSet<T>` |

There is a pool as well, `scratch.Pool<T>()`. You move its items out one by one:
[Keep a result from scratch memory](remove-items-one-by-one.html#keep-a-result-from-scratch-memory).

<a id="your-own-lists-are-safe-during-the-call"></a>

## Add to your own list in the function

Your function may add to a list that you made before the call. The list grows in its own arena and not in
scratch memory, so it is complete after the call:

<!-- sample: samples/Scratch.cs growing -->
```csharp
// A list of yours that grows during the callback grows in its own
// arena, so the scratch memory going away doesn't touch it.
Arena arena = Arena.Create(4096);
Arena.DebugChecks = true;
var growing = new Growing { Items = ArenaList<int>.Create(arena, 4) };
Arena.Scratch(ref growing,
    static (scoped ScratchScope scratch, scoped ref Growing state) =>
    {
        Span<int> temp = scratch.AllocSpan<int>(100);
        for (int i = 0; i < temp.Length; i++)
            state.Items.Add(i);
    });
Check("your list is intact",
    growing.Items.Count == 100 && growing.Items.Get(99) == 99);
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs growing -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A list of yours that grows during the callback grows in its own arena,
// so the scratch memory going away doesn't touch it. An ArenaList is a handle:
// the callback's copy adds to the same list.
let fillList =
    ScratchActionIn<ArenaList<int>>(fun scratch items ->
        let temp = scratch.AllocSpan<int>(100)
        for i in 0 .. temp.Length - 1 do
            items.Add(i) |> ignore)

let yours = Arena.Create(4096un)
let growing = ArenaList<int>.Create(yours, 4)
Arena.Scratch(growing, fillList)
check "your list is intact" (growing.Count = 100 && growing.Get(99) = 99)
```

<div class="lang-text" data-lang="csharp">

`Growing` is a struct with one field, the list `Items`. `Check` is a small method of the sample, which
reports a failure if the condition is false.

</div>

<div class="lang-text" data-lang="fsharp">

`check` is a small function of the sample, which reports a failure if the condition is false.

</div>

This is an advantage over freeing a part of your own arena with `OpenScope` or `Restore`. There, a list that
you made earlier and that grows in the meantime [loses its new
memory](catch-arena-mistakes.html#a-collection-that-grew-inside-a-scope).

<a id="nested-calls"></a>

## Call `Arena.Scratch` inside `Arena.Scratch`

The function may call a method that uses `Arena.Scratch` too. Each call then has its own part of the memory,
and frees only that:

```text
outer call     | outer's list |
inner call     | outer's list | inner's buffer |
inner returns  | outer's list | free ...
```

There is one rule: **while the inner function runs, don't make the outer call's list or text grow.** Its new
memory would be in the inner call's part, and would be freed when the inner call returns. The compiler can't
see this mistake, so the program checks it when it runs, and stops with a message such as:

```text
Arena.Scratch: a ScratchList added to inside a nested Arena.Scratch
```

To fix it, add to the outer list after the inner call has returned, for example with the value that the
inner function returns.

Reading the outer call's things is fine, and so is any change that needs no new memory:

| Made by the outer call | Fine in the inner function | Stops the program |
|---|---|---|
| `scratch` itself | | getting any memory from it |
| `ScratchList<T>`, `ScratchRefList<T>` | read, change an item | `Add`, `AddRange` |
| `ScratchText` | read, `Remove`, `Replace` of a single character | `Append`, `Insert`, `Replace` with text |
| `ScratchDict` | read, change the value of a key that is there | add a new key |
| `ScratchHashSet` | read | add a new item |
| `ScratchPool` | read | `Add` |

## What scratch memory can't hold

`scratch` never gives you an object of a class, or a struct with a string, an array or another object in it.
A reference to an object can be copied anywhere, so the compiler couldn't check that it is gone when the
function returns.

For the same reason, `Arena.Scratch` doesn't change what `new` does. If your function calls code that makes
ordinary objects or strings, they go on the heap as always, and stay there. To free those, use a
[temporary scope](temporary-scopes.html), or an [object scope](run-dotnet-code-in-an-arena.html) if the build
refuses that.

<a id="sizes-and-limits"></a>

## How much memory it uses

Each thread keeps 16 KB for scratch memory after its first call (2 KB on a microcontroller or a C64). A
function that needs more gets it from the system, and gives it back at the end. You can change both the size
and the limit, or use a buffer of your own: [Set the size of scratch memory](set-scratch-memory-size.html).

If you use `[NoAlloc]`, the attribute that makes the build warn about allocations, a call to `Arena.Scratch`
gets that warning (ZERO027). The build can't see that later calls need no new memory. Move the inner loop to
a method of its own, mark that method, and pass it the span
([an example](noalloc-library-calls.html#arenas-scopes-and-collections)). To check the whole call,
[measure it in a test](test-memory-usage.html#catch-an-accidental-heap-allocation).

## See also

- [Write types for scratch memory](write-types-for-scratch-memory.html): your own structs and collections in
  such a function.
- [Keep a string](keep-a-string.html): more ways to copy a text out.
- [Memory without a GC](../../concepts/memory.html): when to use scratch memory, and when something else.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Arena.Scratch` and the scratch collections are in `lib/Scratch.cs`. The examples on this page
  come from `samples/Scratch.cs` and `samples/Memory.fs`.
- `tests/must-not-compile/` holds one C# program for each way out of the lambda, and `test.sh` checks
  that the compiler refuses each.
- `sdk/test/fixtures/fs-must-not-compile/` holds the same for F#, and the SDK's tests check that the build
  refuses each.
- The nested-call cases are `scratch-outer-*`, `scratch-dict-outer`, `scratch-set-outer` and
  `scratch-pool-outer` in `samples/Guards.cs`. `tests/expected/Guards.fail` has their messages.
