---
title: Use scratch memory
index: 3
---

# Use scratch memory

Most methods need some memory only while they run: a copy to sort, a list of candidates, a
dictionary of counts, text built up before the one string you return. In .NET you write
`new List<int>()` or rent from `ArrayPool<T>.Shared`, and the garbage collector (or `Return`) takes
it back. Here a `new` in such a method is never freed, so a method called in a loop leaks on every
call; and an arena of your own that you `Restore` needs `unsafe` and care.

**`Arena.Scratch`** is made for this. It runs a callback with a `ScratchScope` to allocate from,
frees everything the callback allocated when it returns, and the compiler makes sure nothing
allocated is still reachable then (with one exception,
[checked when the program runs](#nested-calls)). No `unsafe`, nothing to reset:

```text
  .NET, inside one method              here, inside Arena.Scratch's callback
  -----------------------              -------------------------------------
  new int[n], ArrayPool.Rent(n)        scratch.AllocSpan<int>(n)
  new List<int>()                      scratch.List<int>()
  new Dictionary<int, int>()           scratch.Dict<int, int>()
  new HashSet<int>()                   scratch.HashSet<int>()
  new StringBuilder() ... ToString()   scratch.Text() ... ToArenaString(arena)
  the GC frees them later              freed when the callback returns
```

## Pass data in and out

Data goes in and out through a state passed by `ref` and through the callback's return value, so the
lambda can be `static` and allocates nothing after its first call. The state is usually a small
`ref struct` of your own, which may hold spans of yours:

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Scratch.cs state -->
```csharp
// What Arena.Scratch passes to its callback by ref: the data going in.
public ref struct Job
{
    public ReadOnlySpan<int> Input;
}
```

</div>

<div class="lang-text" data-lang="fsharp">

F# passes the data in by value instead, `ScratchFuncIn` with a `ReadOnlySpan<int>` here: F# has no `scoped`, so the SDK refuses a `ref struct` state passed by `ref` (ZERO006). The callback is a module-level value, made once, as C#'s `static` lambda is.

</div>

<!-- sample: samples/Scratch.cs scratch -->
```csharp
int[] scores = { 5, 3, 8, 1 };
var job = new Job { Input = scores };
int median = Arena.Scratch(ref job,
    static (scoped ScratchScope scratch, scoped ref Job state) =>
    {
        // A copy to sort, so the caller's array keeps its order.
        Span<int> copy = scratch.AllocSpan<int>(state.Input.Length);
        state.Input.CopyTo(copy);
        copy.Sort();
        return copy[copy.Length / 2];
    });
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

<div class="lang-text" data-lang="csharp">

The scope is a `ref struct` passed as a `scoped` parameter, so C#'s own escape rules apply to
everything it hands out. Returning a span or a ref from the callback, putting it in the state, in a
field or a static, handing the scope itself out: each is a compile error, not a dangling pointer.
Leaving out `scoped` doesn't open a way out, since a lambda that could leak no longer matches the
delegate. `tests/must-not-compile/` holds one program per way, and `test.sh` checks that the compiler
refuses each. No `unsafe` is needed anywhere.

</div>

<div class="lang-text" data-lang="fsharp">

In F#, the scope is a `ref struct` too, and F#'s rules for them keep everything it hands out inside the
callback: a closure can't capture a span, a field, a ref cell or a module-level value can't hold one,
and the callback can't return one. Each is a compile error. F# has no `scoped`, which is why the
by-ref state form refuses a `ref struct` state (ZERO006); the by-value forms are the ones F# uses.
`sdk/test/fixtures/fs-must-not-compile/` holds one program per way out, and the SDK's tests check
that the build refuses each.

</div>

When the data only goes in, or is a span the callback fills, pass it by value instead: the callback
gets a copy, which for a span still points at your items:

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

The memory comes from a scratch arena of the thread's own, not from one of yours, so the Restore hazard
can't happen: an `ArenaList` of yours that grows during the callback grows in its own arena. Calls nest.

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

**Checking scratch code.** A method marked `[NoAlloc]` can warn about the delegate
created for a `static` lambda on first use. Even with a cached delegate, the SDK can't
follow the call through it. [Check the warmed-up call](test-memory-usage.html#catch-an-accidental-heap-allocation)
for heap allocations. Inside the callback, pass a scratch span to a
[marked loop](check-a-method-never-allocates.html#arenas-scopes-and-collections)
and finish using it before the callback returns.

## Lists, text and dictionaries

Besides spans, the scope makes lists and text that grow as needed, `ScratchList<T>` and
`ScratchText`. They are `ref struct`s too, so the same rules keep them inside the callback. What you
keep is copied out into an arena of yours: a string with `ToArenaString(arena)`, a list with
`Clone(arena)` (below, with the dictionary):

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

`scratch.Dict<TKey, TValue>()` and `scratch.HashSet<T>()` are the dictionary and set for scratch
work, compared as `Dict` and `ArenaHashSet` are:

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

`Clone(arena)` copies a scratch collection into an arena of yours, to keep after the callback: a
`ScratchDict` becomes a `Dict`, a `ScratchHashSet` an `ArenaHashSet` and a `ScratchList` an
`ArenaList`. Only the copy's memory comes from your arena; the scratch one goes as usual:

<!-- sample: samples/Scratch.cs dict-clone -->
```csharp
// Clone copies a scratch dictionary into an arena of yours, to keep
// after the callback.
Arena results = Arena.Create(4096);
Dict<int, int> kept = Arena.Scratch(ref results,
    static (scoped ScratchScope scratch, scoped ref Arena target) =>
    {
        ScratchDict<int, int> squares = scratch.Dict<int, int>(4);
        for (int i = 0; i < 100; i++)
            squares.Set(i, i * i);
        squares.Remove(50);
        return squares.Clone(target);
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs dict-clone -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Clone copies a scratch dictionary into an arena of yours, to keep after
// the callback.
let squaresTable =
    ScratchFuncIn<Arena, Dict<int, int>>(fun scratch target ->
        let table = scratch.Dict<int, int>(4)
        for i in 0 .. 99 do
            table.Set(i, i * i) |> ignore
        table.Remove(50) |> ignore
        table.Clone(target))

let results = Arena.Create(4096un)
let kept = Arena.Scratch(results, squaresTable)
```

A list comes out the same way:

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

Pools have a scratch form too, `scratch.Pool<T>()`; see
[Remove items one by one](remove-items-one-by-one.html#keep-a-result-from-scratch-memory).

## Nested calls

One rule is beyond the compiler. A state passed by `ref` to a nested `Arena.Scratch` can carry the
outer scope, or a list or text it made, and anything they allocated in there would be freed with the
inner call's memory. So they allocate only while their own callback is the innermost one running:
inside the nested call they can still be read and written, but allocating from the outer scope,
adding to the outer list or appending to the outer text stops the program with a message saying so.

## Where scratch memory comes from

Each thread, and each fiber, keeps the first block of its scratch arena until it ends: 16 KB, or 2 KB on
a microcontroller or a C64. A callback that needs more gets it from malloc and gives it back when it
returns, every time. `Arena.ScratchSize` changes the first block's size, larger so that big callbacks
stop calling malloc, or smaller where many fibers each need a little. `Arena.ScratchMaxCapacity` limits
how far a scratch arena may grow: a callback that needs more throws an `OutOfMemoryException`,
which ends the program with a message unless a `Catch.Run` is waiting. Set to
the same as `ScratchSize`, it makes each scratch arena one block that never calls malloc again. Both
apply to the scratch arenas made afterwards, and a thread or fiber makes its own on its first `Scratch`
call, so set them first thing in `Main`.

For one call, the scratch memory can come from a buffer of yours instead: pass a `Span<byte>` first. An
arena in the buffer stands in for the thread's scratch arena until the callback returns, the `Scratch`
calls nested in it included. Nothing comes from malloc, and a callback that needs more than the buffer
holds throws, as one over `ScratchMaxCapacity` does. The call is `unsafe`, because the arena keeps its bookkeeping in the buffer:
nothing may read or write the buffer until the callback returns, the callback included, so don't pass it
the buffer as its state or input. The compiler still keeps everything the scope gives out inside the
callback.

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

A scope from outside such a call can still allocate inside it: its memory is in another arena, which the
call doesn't free.

`Arena.ScratchOnStack` does the same without `unsafe`: it takes a size and puts the buffer on its own
stack frame, where nothing but the scope can reach it. The memory comes out of the thread's or fiber's
stack, so keep the size well under that: a fiber's stack is 256 KB by default, but 32 KB on DOS, 4 KB
on a microcontroller and 2 KB on a C64.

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

## Types of your own

Make a type a plain struct unless it has to hold a span or a scratch list or text: only then does it
need to be a `ref struct`, which can't go in arrays, lists, class fields or lambdas.

What the scope can give out is what the compiler can follow: spans, refs and `ref struct`s. A type of
your own works with it in one of two shapes. A struct with only unmanaged fields (numbers, enums, other
such structs) comes from `scratch.Alloc<T>()` and is used through the `ref` it returns:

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

</div>

Unlike `stackalloc`, that memory isn't on the stack: its size can be decided at run time and be as
large as the machine allows, and a helper called from the callback can allocate and return it, since
it stays valid until the callback returns:

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Scratch.cs spawn -->
```csharp
// Scratch memory isn't on the stack: a helper can allocate it and hand it
// back, and it lives until the callback that called the helper returns.
static Span<Particle> Spawn(ScratchScope scratch, int count)
    => scratch.AllocSpan<Particle>(count);
```

</div>

A `ref struct` made of scratch pieces (spans, `ScratchList`, `ScratchText`) is an ordinary local filled
from the scope. Build a collection of your own the same way, on a `ScratchList` or a span from the
scope, and it gets the same guarantees with no `unsafe`, including the nested-call check, which the
list it holds makes:

<div class="lang-text" data-lang="csharp">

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

</div>

<div class="lang-text" data-lang="fsharp">

In F#, a struct with only unmanaged fields comes from the scope the same way, through a byref (`let particle = &scratch.Alloc<Particle>()`), and the scope's own lists serve as a stack:

</div>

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

<div class="fs-alt"></div>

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

A class can't come from scratch memory, and neither can a struct holding a `string`, an array or any
other reference. A reference can be copied anywhere (a static, a field of another object, the return
value), so nothing can make sure it is gone when the callback returns. A `ref struct` that keeps an
`Arena` and makes an `ArenaList<T>` in it is no better: nothing ties that arena to the callback. For those,
and for code you didn't write that creates objects with `new`, use an object scope and its `unsafe`
promise: see [Run ordinary .NET code in an arena](run-dotnet-code-in-an-arena.html).

See also: [Memory without a GC](../../concepts/memory.html) for when to use scratch memory and when an
arena of your own, and [Keep a string](keep-a-string.html) for copying text out.
