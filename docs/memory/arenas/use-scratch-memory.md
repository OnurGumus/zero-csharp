---
title: Use scratch memory
index: 4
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
with error [ZERO006](../../reference/glossary.html#zero-warnings).
[Write F#](../../fsharp/fsharp-memory.html#use-scratch-memory-in-f) has an example of both.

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
[arena collections](../collections/use-arena-collections.html), which you can store and pass around freely:

| In scratch memory | `Clone(arena)` gives |
|---|---|
| `ScratchList<T>` | `ArenaList<T>` |
| `ScratchRefList<T>` | `RefList<T>` |
| `ScratchDict<TKey, TValue>` | `Dict<TKey, TValue>` |
| `ScratchHashSet<T>` | `ArenaHashSet<T>` |

There is a pool as well, `scratch.Pool<T>()`. You move its items out one by one:
[Keep a result from scratch memory](../collections/link-and-remove-items.html#keep-a-result-from-scratch-memory).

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
memory](../checks/catch-arena-mistakes.html#a-collection-that-grew-inside-a-scope).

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
[temporary scope](../temporary/temporary-scopes.html), or an [object scope](run-dotnet-code-in-an-arena.html) if the build
refuses that.

<a id="sizes-and-limits"></a>

## How much memory it uses

Each thread keeps 16 KB for scratch memory after its first call (2 KB on a microcontroller or a C64). A
function that needs more gets it from the system, and gives it back at the end. You can change both the size
and the limit, or use a buffer of your own, as shown [further down](#set-the-size-of-scratch-memory).

If you use `[NoAlloc]`, the attribute that makes the build warn about allocations, a call to `Arena.Scratch`
gets that warning (ZERO027). The build can't see that later calls need no new memory. Move the inner loop to
a method of its own, mark that method, and pass it the span
([an example](../checks/check-a-method-never-allocates.html#arenas-scopes-and-collections)). To check the whole call,
[measure it in a test](../checks/test-memory-usage.html#catch-an-accidental-heap-allocation).

## Set the size of scratch memory

On a desktop you don't have to think about how much there is, because a function that needs more gets
more. This part is for the cases where you do want to decide:

- a function that runs very often needs a lot of memory, and you don't want it to ask the system each time,
- many threads or fibers each keep scratch memory, and together that is too much,
- the program must never use more than a fixed amount, for example on a small machine.

### What happens without any setting

Each thread gets its own scratch memory when it first calls `Arena.Scratch`. So does each
[fiber](../../reference/glossary.html#fiber), the light kind of thread on which `Task.Run` and `await` run
here. The first block of that memory stays reserved until the thread or fiber ends:

| Where | Size of the first block |
|---|---|
| a microcontroller or a C64 | 2 KB |
| everywhere else | 16 KB |

When a function needs more than the first block, Zero takes the rest from the system with `malloc`, and
gives it back when the function returns. The next call that needs so much does the same again.

### Change the size, or set a limit

Two settings change this:

| Setting | What it does | Default |
|---|---|---|
| `Arena.ScratchSize` | The size of the first block, in bytes. | 0, which means the sizes above |
| `Arena.ScratchMaxCapacity` | The most bytes that the scratch memory of one thread or fiber may have, with the first block included. | 0, which means no limit |

Make `ScratchSize` larger so that your largest function fits into the first block. Then nothing is taken from
the system after the first call. Make it smaller when you have many fibers that each need only a little.

If both settings have the same value, there is one block that never grows. In this example it has 1024
bytes, and the function asks for 600 bytes twice:

<!-- sample: samples/Guards.cs scratch-limit -->
```csharp
// First thing in Main, before anything calls Arena.Scratch:
Arena.ScratchSize = 1024;         // a scratch arena's first block,
Arena.ScratchMaxCapacity = 1024;  // and the most it may grow to

Arena.Scratch(static (scoped ScratchScope scratch) =>
{
    scratch.AllocSpan<byte>(600);  // fits
    scratch.AllocSpan<byte>(600);  // past the limit
});
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
// First thing in the program, before anything calls Arena.Scratch:
Arena.ScratchSize <- 1024un         // a scratch arena's first block,
Arena.ScratchMaxCapacity <- 1024un  // and the most it may grow to

let twice =
    ScratchAction(fun scratch ->
        let first = scratch.AllocSpan<byte>(600)   // fits
        let second = scratch.AllocSpan<byte>(600)  // past the limit
        ())
Arena.Scratch(twice)
```

The second request goes over the limit and throws an `OutOfMemoryException`. You can
[catch it](../../errors/catch-null-references.html#survive-running-out-of-memory) around the call of `Arena.Scratch`. If nothing catches
it, the program ends with this message:

```text
Arena "scratch":
Arena: out of memory (it reached its maxCapacity)
```

Change the settings as the first thing in `Main`. They count only for scratch memory that is created later,
and a thread creates its own on its first call.

### Use memory from the stack for one call

`Arena.ScratchOnStack` works like `Arena.Scratch`, but you say how many bytes the function may use, and they
come from the stack. The **stack** is the memory in which a thread keeps the local variables of the methods
that are running. Taking memory from it costs almost nothing, and it is free again when the method returns.

<!-- sample: samples/Scratch.cs on-stack -->
```csharp
// The same in memory on ScratchOnStack's own stack frame: safe,
// since nothing but the scope sees it.
int sumOfSquares = Arena.ScratchOnStack(1024,
    static (scoped ScratchScope scratch) =>
    {
        ScratchList<int> items = scratch.List<int>(8);
        for (int i = 1; i <= 10; i++)
            items.Add(i * i);
        int sum = 0;
        foreach (int item in items)
            sum += item;
        return sum;
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs on-stack -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The same in memory on ScratchOnStack's own stack frame: safe, since
// nothing but the scope sees it.
let squaresSum =
    ScratchFunc<int>(fun scratch ->
        let items = scratch.List<int>(8)
        for i in 1 .. 10 do
            items.Add(i * i)
        let mutable sum = 0
        for item in items do
            sum <- sum + item
        sum)

let sumOfSquares = Arena.ScratchOnStack(1024, squaresSum)
```

`sumOfSquares` is 385, the sum of the squares of 1 to 10.

The stack is small, so ask for much less than it has. On a fiber it has this size, unless you chose another
when you started the fiber:

| Where | Stack of a fiber |
|---|---|
| a C64 | 2 KB |
| a microcontroller | 4 KB |
| DOS | 32 KB |
| everywhere else | 256 KB |

<a id="a-buffer-of-yours"></a>

### Use a buffer of your own for one call

You can also pass the memory in yourself, as a `Span<byte>`, before the function:

<!-- sample: samples/Scratch.cs buffer -->
```csharp
// Memory of yours instead of the thread's scratch arena, for one
// call and the Scratch calls nested in it: no malloc, and a fixed
// size (needing more than the buffer holds stops the program).
Span<byte> memory = stackalloc byte[2048];
int total;
// SAFETY: nothing else uses memory until the call returns.
unsafe
{
    total = Arena.Scratch(memory,
        static (scoped ScratchScope scratch) =>
        {
            Span<int> numbers = scratch.AllocSpan<int>(100);
            for (int i = 0; i < numbers.Length; i++)
                numbers[i] = i;
            int sum = 0;
            foreach (int n in numbers)
                sum += n;
            return sum;
        });
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs buffer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Memory of yours instead of the thread's scratch arena, for one call and
// the Scratch calls nested in it: no malloc, and a fixed size (needing more
// than the buffer holds stops the program).
let sumOfHundred =
    ScratchFunc<int>(fun scratch ->
        let numbers = scratch.AllocSpan<int>(100)
        for i in 0 .. numbers.Length - 1 do
            numbers[i] <- i
        let mutable sum = 0
        for n in numbers do
            sum <- sum + n
        sum)

[<Safety "nothing else uses memory until the call returns">]
let sumInBuffer (memory: byte[]) =
    Arena.Scratch(Span<byte>(memory), sumOfHundred)

let total = sumInBuffer (Array.zeroCreate 2048)
```

`total` is 4950, the sum of 0 to 99.

This call is marked [unsafe](../../reference/glossary.html#unsafe-and-safety-comments), because the compiler
can't check one thing: until the call returns, nothing else may read or write the buffer. Your function
mustn't either, so don't pass it the buffer as its input. The compiler still checks that nothing from
`scratch` leaves the function.

If you don't need the buffer to be in a certain place, prefer `ScratchOnStack`. It does the same without
`unsafe`, because nobody else can reach its buffer.

### When the buffer is too small

With `ScratchOnStack` and with your own buffer, the size is fixed. This includes every `Arena.Scratch` call
that your function makes, because those calls use the same buffer. A function that needs more throws an
`OutOfMemoryException`. If nothing catches it, the program ends with:

```text
Arena "scratch buffer":
Arena: out of memory (its buffer is full)
```

Zero keeps a few bytes of the memory for itself, so make the buffer a little larger than what you add up.

One detail matters if you use such a call inside another `Arena.Scratch`. The `scratch` parameter of the
outer function still works in the inner one, because its memory is somewhere else and the inner call doesn't
free it. In [ordinary nested calls](#nested-calls) that would stop the program.

## Write types for scratch memory

`scratch` gives you spans, lists, dictionaries and text. This part shows how to use
your own types there: a struct of yours, and a small collection that you write yourself.

<div class="lang-text" data-lang="csharp">

Which kind of type do you need?

| Your type holds | Make it | Where it can go |
|---|---|---|
| only numbers, enums, and structs of those | an ordinary struct | into scratch memory, and also into arrays, lists and fields |
| a span, or a list or text from `scratch` | a `ref struct` | only into local variables and parameters |

Take the first kind when you can. A `ref struct` is a type that C# keeps out of arrays, lists, class fields
and lambdas. That limit is what lets the compiler check that scratch memory doesn't leave the function.

</div>

### A struct with plain values

This struct holds three numbers and nothing else:

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Scratch.cs own-struct -->
```csharp
// Only unmanaged fields, so the scope can allocate one.
public struct Particle
{
    public float X;
    public float Y;
    public float Speed;
}
```

`scratch.Alloc<Particle>()` gives you one of them, and `scratch.AllocSpan<Particle>(100)` a hundred. All
fields start at zero. `Alloc` returns a `ref`, a name for the item in scratch memory. When you change a field
through it, you change that item and not a copy:

```csharp no-sample
ref Particle particle = ref scratch.Alloc<Particle>();
particle.Speed = 2;
```

You can also get the memory in a method of your own. Pass it `scratch`, and it may return the span:

<!-- sample: samples/Scratch.cs spawn -->
```csharp
// Scratch memory isn't on the stack: a helper can allocate it and hand it
// back, and it lives until the callback that called the helper returns.
static Span<Particle> Spawn(ScratchScope scratch, int count)
    => scratch.AllocSpan<Particle>(count);
```

This works because the memory lives until the function that you gave to `Arena.Scratch` returns, and not only
until `Spawn` does. With `stackalloc`, C#'s keyword for memory on the stack, it wouldn't: that memory is gone
when `Spawn` returns. Scratch memory can also be much larger.

</div>

<div class="lang-text" data-lang="fsharp">

`scratch.Alloc<Particle>()` gives you one of them, and `scratch.AllocSpan<Particle>(100)` a hundred. All
fields start at zero. Write `&` in front of the call, so that `particle` is a name for the item in scratch
memory and not a copy. The example also uses a list from `scratch` as a stack, on which the last item added is
the first one taken:

<!-- sample: samples/Memory.fs own-types -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Only unmanaged fields, so the scope can allocate one.
[<Struct>]
type Particle =
    val mutable X: float32
    val mutable Y: float32
    val mutable Speed: float32

let speeds =
    ScratchFunc<int>(fun scratch ->
        // An unmanaged struct comes from the scope, used through a byref.
        let particle = &scratch.Alloc<Particle>()
        particle.Speed <- 2.0f
        let stack = scratch.List<int>()
        for i in 1 .. 3 do
            stack.Add(i * int particle.Speed) |> ignore
        let top = stack[stack.Count - 1]
        stack.RemoveAt(stack.Count - 1) |> ignore
        top * 10 + stack.Count)

let popped = Arena.Scratch(speeds)
```

The list holds 2, 4 and 6. The function takes the 6 and leaves two items, so `popped` is `6 * 10 + 2 = 62`.

</div>

### A collection of your own

<div class="lang-text" data-lang="fsharp">

In F#, use one of the lists or dictionaries from `scratch` directly, as the example above does with its
stack. The C# tab shows how to put such a list into a type of its own.

</div>

<div class="lang-text" data-lang="csharp">

`scratch` has no stack, a collection that gives back the last item first. You can build one on top of a
`ScratchList`:

<!-- sample: samples/Scratch.cs own-collection -->
```csharp
// A collection of your own for scratch memory: a ref struct built on a
// ScratchList, so the compiler keeps it inside the callback too, and the
// list's own checks cover it in nested calls.
public ref struct ScratchStack<T> where T : unmanaged
{
    ScratchList<T> _items;

    public ScratchStack(ScratchScope scratch) => _items = scratch.List<T>();

    public int Count => _items.Count;

    public void Push(T item) => _items.Add(item);

    public T Pop()
    {
        int last = _items.Count - 1;
        T top = _items[last]; // an empty stack stops the program here
        _items.RemoveAt(last);
        return top;
    }
}
```

It has to be a `ref struct`, because it has a `ScratchList` as a field, and that is a `ref struct` itself. In
return, the compiler checks your type like the ready ones. You can't return it from the function or store it
outside. The rule for [a call inside a call](#nested-calls) is checked too, by the list
inside.

Here both types are used together:

<!-- sample: samples/Scratch.cs own-types -->
```csharp
int popped = Arena.Scratch(static (scoped ScratchScope scratch) =>
{
    // An unmanaged struct comes from the scope, used through a ref.
    ref Particle particle = ref scratch.Alloc<Particle>();
    particle.Speed = 2;

    // A ref struct of scratch pieces is an ordinary local.
    var stack = new ScratchStack<int>(scratch);
    for (int i = 1; i <= 3; i++)
        stack.Push(i * (int)particle.Speed);
    return stack.Pop() * 10 + stack.Count;
});
```

The stack holds 2, 4 and 6. `Pop` takes the 6 and leaves two items, so `popped` is `6 * 10 + 2 = 62`.

</div>

### What doesn't work

**Classes, and structs with a string, an array or another object in them.** `Alloc` and `AllocSpan` don't take
them. A reference can be copied to anywhere, so the compiler couldn't know that nobody uses the object after
the function returned. If you need objects that are freed after a piece of work, use a
[temporary scope](../temporary/temporary-scopes.html) or an [object scope](run-dotnet-code-in-an-arena.html).

**An `ArenaList<T>` from an arena that you create in your own type.** It compiles, but nothing frees that arena
when the function returns. Use `scratch.List<T>()` as the field instead, as above.

## See also

- [Keep a string](../../guides/text/keep-a-string.html): more ways to copy a text out.
- [Memory without a GC](../index.html): when to use scratch memory, and when something else.
- [Test memory usage](../checks/test-memory-usage.html): check in a test that a part of the program stays within its
  limit.
- [Build for microcontrollers](../../platforms/microcontrollers/build-for-microcontrollers.html) and
  [Build for the Commodore 64](../../platforms/c64/build-for-c64.html): how much memory there is in total.
- [Pass structs by reference](../collections/pass-structs-by-ref.html): more about `ref`.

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

The settings are in `lib/Scratch.cs`. The examples come from `samples/Scratch.cs`, `samples/Memory.fs` and
`samples/Guards.cs`. `tests/expected/Guards.fail` has the messages.

The examples come from `samples/Scratch.cs` and `samples/Memory.fs`.
