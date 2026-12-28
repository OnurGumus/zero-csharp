---
title: Memory without a GC
index: 0
---

# Memory without a GC

In .NET you create objects and forget about them. The garbage collector (the GC) finds the ones
your program can no longer reach, and reuses their memory. In
[zero mode](../reference/glossary.html#zero-mode) there is no garbage collector. An object you create with
`new` keeps its memory until the program ends, unless you say when it may go.

This page shows the five places a program can put its data, with a small example of each. At the
end you will be able to [choose one](#which-to-use) for each piece of your own code.

## What happens if you change nothing

Ordinary .NET code compiles and runs, with .NET's results: classes, interfaces, `List<T>`,
`Dictionary`, `string` with `+`, lambdas. Here a café counts the dishes in an order. For the
example, every order is the same, and there are 1,000 of them:

```csharp no-sample
using System;
using System.Collections.Generic;

static int CountDishes()
{
    var order = new List<string> { "Soup", "Bread" };
    return order.Count;
}

int total = 0;
for (int i = 0; i < 1000; i++)
    total += CountDishes();

Console.WriteLine(total);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
open System

let countDishes () =
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    order.Count

let mutable total = 0
for i in 1 .. 1000 do
    total <- total + countDishes ()

Console.WriteLine(total)
```

It prints `2000`, which is right. But `CountDishes` made a new list each time, and nothing gave
the memory of the old lists back:

```text
 memory while the loop runs

 | list 1 | list 2 | list 3 | list 4 | ...   grows until the program ends
```

At the end, 112,000 bytes are still in use: 1,000 lists, and the 1,000 arrays the lists keep
their items in. (We measured this on a Mac with SDK 0.27.0, using the
[allocation report](checks/find-memory-leaks.html#find-what-fills-the-heap).)

Memory that a program no longer needs but never gives back is called a **leak**. Whether this
one matters depends on the program:

- **A program that does its work and ends**, such as a command-line tool, can ignore it. The
  system takes all the memory back when the program exits. The same is true for objects you
  create once and use all the time, such as a menu loaded at the start.
- **A program that keeps running**, such as a server or a game, can't ignore it. If every
  request or frame leaves some objects behind, the program grows until there is no memory left.

<a id="find-where-scopes-belong"></a>

So you don't have to change all your code. You only have to look at the places that create
objects again and again. The
[leak report and the allocation report](checks/find-memory-leaks.html#read-the-exit-report)
list those places for you.

## The five places

The question to ask about any piece of data is: **when is it used for the last time?** Each
place below gives memory back at a different moment.

| Place | In plain words | When the memory comes back |
|---|---|---|
| [The heap](#the-heap) | Where `new` puts objects if you do nothing | When the program ends |
| [A temporary scope](#a-temporary-scope) | A block of code; what you create inside it goes away together | At the end of the block |
| [Scratch memory](#scratch-memory) | Working space for one calculation, such as a copy to sort | When the calculation returns |
| [An arena](#an-arena) | A piece of memory that you create, fill and empty yourself | When you call `Reset` or `Destroy` |
| [An object scope](#an-object-scope) | A block of code whose objects go into an arena of yours | At the end of the block |

A program often uses several of them. The café below uses the heap for its menu, and a
temporary scope for each order.

## The heap

The **heap** is the part of memory where `new` puts objects. To **allocate** means to take a
piece of memory for something, so "`new` allocates on the heap" says both things at once.

`new` isn't the only thing that allocates. These do too, just as in .NET:

- adding strings with `a + b`, or storing `$"..."` in a string variable,
- a `List<T>` or `Dictionary` that grows,
- a lambda that uses a local variable from the method around it,
- storing an `int` or a struct in a variable of type `object` (called **boxing**).

Use the heap for things that live as long as the program, and for everything in a program that
runs for a short time.

## A temporary scope

Use this first when a loop creates objects it needs only for one round. It is one extra line.
Here is the café again, now complete and without the leak:

<!-- sample: sdk/test/fixtures/temporarydocs/Orders.cs file -->
```csharp
using System;
using System.Collections.Generic;

static int CountDishes()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order.Count;
}

int total = 0;
for (int i = 0; i < 1000; i++)
    total += CountDishes();

Console.WriteLine(total);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Orders.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let countDishes () =
    use scope = Temporary.Open()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    order.Count

let mutable total = 0
for i in 1 .. 1000 do
    total <- total + countDishes ()

Console.WriteLine(total)
```

It still prints `2000`. `Temporary.Open()` starts a **temporary scope**. From that line on, the
objects this function creates, including the array inside the list, go into memory set aside for
the scope. When the function returns, `using` (`use` in F#) closes the scope, and the next order
uses the same memory again:

```text
 order 1   | list 1 |        count it, then the scope closes
 order 2   | list 2 |        the same memory again
 order 3   | list 3 |        and again
```

The count can leave the function, because it is a plain number. The list can't, because its
memory is gone when the scope closes. If you try to return it, the build stops:

```text
error ZERO035: ... 'order' may be used after disposal. Use it before closing the scope.
```

This check is the reason to try a temporary scope first: the SDK finds the mistake while it
builds, and you don't have to look for it yourself. It works with SDK 0.27.0 or later.

The check has a limit. It must understand everything the scope does. If it can't, it refuses the code
with error `ZERO036`, even if the code is right. For example, it refuses LINQ, and a `foreach` over a
dictionary. SDK 0.28.0 also refuses a `foreach` over a list, and 0.27.0 every loop and `if` inside the scope. When your code
needs something that is refused, use [an object scope](#an-object-scope), further down.

<div class="lang-text" data-lang="fsharp">

In F# you will meet this limit sooner, because a list such as `[ 1; 2; 3 ]` and functions such as
`List.map` are refused too. For most F# code, `arena { ... }` in the section on object scopes is the
better start.

</div>

[Reclaim temporary objects in a loop](temporary/temporary-scopes.html) goes on from here:
how to return a finished string, what the check accepts, and both error messages. If the work
contains an `await`, a [temporary async handler](temporary/temporary-async.html) keeps
the objects alive until the work is done.

## Scratch memory

Sometimes a calculation needs working space and no objects at all. To find the middle one of
four scores, you sort them, but the original order must stay as it is. So you sort a copy, and
the copy is useless one line later.

In .NET you might make a new array for that copy, or borrow one from `ArrayPool`. Here you call
`Arena.Scratch` and give it a function. The function gets a parameter, `scratch`, that hands out
memory, and all of that memory is taken back when the function returns:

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

`median` is 5, and `scores` still has its old order. (With four scores there are two in the
middle, 3 and 5. This code takes the second.)

- `scratch.AllocSpan<int>(n)` gives you space for `n` numbers. You get it as a `Span<int>`. A
  [span](../reference/glossary.html#span) is a view of some items in memory. You use it like an array.
- The result, `copy[...]`, is one `int`. It is copied out, so you can keep it.

<div class="lang-text" data-lang="csharp">

- `Job` carries the input into the function. The lambda is marked `static`, which means it can't
  use the local variables around it. That is on purpose: a lambda that uses them needs a new
  object each time, and a `static` one doesn't.

</div>

<div class="lang-text" data-lang="fsharp">

- The input is the second argument of the function, `input`. The function is made once, outside
  any other function, so a call to it creates no object.

</div>

The compiler stops you from keeping the span after the function returns, so this place needs no
care from you. It can also hand out lists, dictionaries and text.
[Use scratch memory](arenas/use-scratch-memory.html) shows them.

Scratch memory holds only what you ask `scratch` for. An object you create with `new` inside the
function still goes to the heap.

<a id="arenas-free-by-lifetime"></a>
<a id="three-ways-to-free"></a>

## An arena

A temporary scope and scratch memory both end where a block of code ends. Some data doesn't fit
that. The scores of a game level are filled in over many calls, and they are all useless at the
same moment, when the level is over.

An **arena** is a piece of memory for such a group. You create it, put things in it for as long
as you like, and then empty it with one call. You don't free each thing separately. This program
plays three rounds, and each round fills a list with 100 scores:

```csharp no-sample
Arena level = Arena.Create(4096);
for (int round = 0; round < 3; round++)
{
    var scores = ArenaList<int>.Create(level);
    for (int i = 0; i < 100; i++)
        scores.Add(i);
    Console.WriteLine($"{scores.Count} scores, {level.Used} bytes");
    unsafe { level.Reset(); } // SAFETY: scores isn't used after this.
}
unsafe { level.Destroy(); } // SAFETY: nothing uses the arena now.
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
let level = Arena.Create(4096un)

[<Safety "the list is used only inside this function">]
let playRound () =
    let scores = ArenaList<int>.Create(level)
    for i in 0 .. 99 do
        scores.Add(i) |> ignore
    printfn "%d scores, %d bytes" scores.Count level.Used
    level.Reset()

for _ in 1 .. 3 do
    playRound ()
```

```text
100 scores, 544 bytes
100 scores, 544 bytes
100 scores, 544 bytes
```

- `Arena.Create(4096)` makes an arena that starts with 4,096 bytes. It gets more by itself if
  that isn't enough.
- `ArenaList<int>` is a list that keeps its items in the arena you give it. A normal `List<int>`
  has no such parameter. The library has a few such types, for example `Dict` (a dictionary)
  and `StrBuilder` (for building text).
- `Reset()` empties the arena but keeps its memory for the next round. That is why the number of
  bytes is the same every time.
- `Destroy()` gives the memory back to the system.

`Reset` and `Destroy` are marked `unsafe`, because the arena can't know whether some variable
still points at what it just freed. You have to know that, and the `SAFETY` comment
(`[<Safety>]` in F#) is where you write down why it is right.
[The memory safety rules](safety-rules.html) explains this in full.

Use **one arena for each group of data that ends together**. A game might have one that lives as
long as the program, one for the level and one for the current frame. Emptying one doesn't touch
the others.

<a id="the-restore-hazard"></a>
<a id="running-out-of-memory"></a>
<a id="an-arena-in-a-buffer-of-your-own"></a>

[Work with an arena](arenas/work-with-an-arena.html) covers the rest: how to free only part of an arena, and the
mistake to avoid when you do. [Limit how much memory an arena uses](arenas/work-with-an-arena.html#limit-how-much-memory-an-arena-uses)
shows how to handle running out of memory.

<a id="ordinary-objects-in-an-arena"></a>

## An object scope

An arena on its own is for the library's arena types. An **object scope** makes ordinary code
use an arena: while the scope is open, everything you create with `new` on this thread goes into
the arena, and closing the scope frees it.

It looks much like a temporary scope. The difference is who checks it. With a temporary scope,
the SDK does, and it refuses code it can't follow. With an object scope, you do, so it accepts
any code. Here each order is a dictionary with the number of portions. There is a `foreach` over it
inside the scope, which a temporary scope would refuse:

```csharp no-sample
Arena batch = Arena.Create(4096);
int total = 0;
for (int i = 0; i < 1000; i++)
{
    Arena.ObjectScope objects;
    // SAFETY: only the number in total is used after the block.
    unsafe { objects = batch.OpenObjectScope(); }
    using (objects)
    {
        var order = new Dictionary<string, int>();
        order["Soup"] = 1;
        order["Bread"] = 2;
        foreach (var dish in order)
            total += dish.Value;
    }   // order is freed here
}
Console.WriteLine(total);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
let batch = Arena.Create(4096un)

[<Safety "only a number leaves the arena block">]
let countOrder () =
    arena batch {
        let order = Dictionary<string, int>()
        order["Soup"] <- 1
        order["Bread"] <- 2
        let mutable count = 0
        for dish in order do
            count <- count + dish.Value
        return count
    }

let mutable total = 0
for _ in 1 .. 1000 do
    total <- total + countOrder ()
printfn "%d" total
```

It prints `3000`. The arena may also hold older data. Closing the scope frees only what was
created after it opened:

```text
 before a round:     | older data |               free                 |
                                  ^ the scope opens here

 inside the scope:   | older data | dictionary and its arrays |  free  |

 after the scope:    | older data |               free                 |
```

Before you use an object scope, know these four things:

- **Nothing created inside may be used after the scope closes.** In a Debug build on Linux,
  macOS, Windows or the iOS simulator, most such mistakes stop the program with a message
  ([Catch arena mistakes](checks/catch-arena-mistakes.html)).
- **To keep a result, copy it out** with `Arena.CopyOut` before the scope closes. In F#, a string
  returned from `arena batch { ... }` is copied for you.
- **Putting an object in a queue or another list doesn't copy it.** Only a reference is stored,
  and the object is still freed with the scope.
  [Check ownership and borrowing](../errors/prove/check-ownership.html) shows this mistake.
- **A scope works only for the thread that opened it.**

[Run ordinary .NET code in an arena](arenas/run-dotnet-code-in-an-arena.html) has a
longer example, and shows `CopyOut`.

## Which to use

Go through these questions in order, for one piece of code, and stop at the first "yes".

1. **Does the program end soon, or is the data needed until it ends?** Do nothing special. Use
   the heap.
2. **Do you only need space for numbers or text during one calculation?** Use scratch memory.
3. **Do you create lists, strings or other objects that are finished when a block of code
   ends?** Use a temporary scope. If the build refuses it with `ZERO036`, use an object scope.
4. **Does a group of data live longer than one block, and end all at once?** Use an arena of
   your own, with the library's arena types or, for ordinary objects,
   [with your own `Reset`](arenas/run-dotnet-code-in-an-arena.html#or-reset-the-arena-yourself).
5. **Is it one block of memory, for example for a C library, that ends at a time of its own?**
   Use [`NativeMemory`](collections/free-memory-yourself.html), which works as in .NET. You
   allocate the block and free it yourself.

Here are the questions answered for some common cases:

| Your data | Use |
|---|---|
| The menu, loaded once at the start | The heap |
| Everything in a command-line tool that runs for a second | The heap |
| An order that you count, print and forget | A temporary scope |
| A string you build, and need after the calculation | [`Temporary.Run` or `temporary { }`](temporary/temporary-scopes.html#keep-a-receipt), which copies it out |
| A copy to sort, or a buffer | Scratch memory |
| Orders waiting for the cook, until lunch is over | An arena, or an object scope around the whole lunch |
| One request of a server, with dictionaries and loops | An object scope for each request |
| A parsed file, or a game level | An arena |
| Anything on a machine with a few kilobytes, such as a Commodore 64 | An arena [of a fixed size](arenas/work-with-an-arena.html#an-arena-in-a-buffer-of-your-own) |

### Who checks that nothing is used too late

| Place | Who checks |
|---|---|
| The heap | Nobody has to. Nothing is freed. |
| Temporary scope | The SDK, during the build |
| Scratch memory | The compiler. One case, [a call inside a call](arenas/use-scratch-memory.html#nested-calls), is checked while the program runs. |
| Object scope | You. Debug builds catch most mistakes. |
| Arena | You, when you call `Reset`, `Restore` or `Destroy`. Debug builds catch most mistakes. |
| `NativeMemory` | You. Nothing else checks. |

## Do you need an object at all?

Sometimes the best place is none. A struct in a local variable takes no heap memory. If you use
interfaces only to write one method for several types, a generic method with a constraint
(`where T : IShape`) calls the struct's own methods and creates no object. You need classes when
the types really are mixed at run time, such as one list with both circles and squares in it.

Printing doesn't need an object either. `Console.WriteLine($"...")` in C# makes no string. In F#,
`Console.Write` with one value at a time does the same. (`printfn` leaves a small object behind on
each call, which matters only in a long loop.) [Strings without a GC](../guides/text/strings.html) shows when text needs memory.

<a id="check-your-program"></a>
<a id="where-to-go-next"></a>

## All memory guides

Start with the first one if you have a loop to fix. It covers the most common case, and the SDK checks your code while
it builds. The [glossary](../reference/glossary.html) explains the words these pages use.

### Free the objects that a loop makes

| What you want to do | Guide |
|---|---|
| Make lists and strings in a loop, and keep only a number or a string from each round | [Reclaim temporary objects in a loop](temporary/temporary-scopes.html) |
| Use a loop, a dictionary or a lambda in such work | [Use loops, dictionaries and lambdas in a temporary scope](temporary/temporary-scopes-newer.html) |
| Do the same when the work has an `await` in it, or waits for a file or a web server | [Keep temporary objects across an await](temporary/temporary-async.html) |
| The build stops with `ZERO035` or `ZERO036` | [Fix errors ZERO035 and ZERO036](temporary/fix-temporary-scope-errors.html) |
| Know which lines need `unsafe`, and what to write next to them | [The memory safety rules](safety-rules.html) |

### Use an arena or scratch memory

| What you want to do | Guide |
|---|---|
| Free the objects of code that a temporary scope refuses, or keep one object that changes all the time | [Run ordinary .NET code in an arena](arenas/run-dotnet-code-in-an-arena.html) |
| Find what still points at an object after its memory was freed | [Fix objects that outlive their scope](arenas/fix-objects-that-outlive-a-scope.html) |
| Fill an arena, free all of it or a part, and limit how much memory it uses | [Work with an arena](arenas/work-with-an-arena.html) |
| Sort a copy, count things or build a text, and keep only the result | [Use scratch memory](arenas/use-scratch-memory.html) |

### Store and query data

| What you want to do | Guide |
|---|---|
| Decide between a list, a dictionary, a queue and the rest | [Choose a collection](collections/choose-a-collection.html) |
| Sort, compare keys, or copy a collection that lives in an arena | [Use the arena collections](collections/use-arena-collections.html) |
| Remove single items and use their places again, or build a linked list or a tree | [Link items and remove them one by one](collections/link-and-remove-items.html) |
| Filter, sort and add up data without making lists on the way | [Query data without allocating](collections/query-data.html) |
| Let a method change your struct instead of a copy of it | [Pass structs by reference](collections/pass-structs-by-ref.html) |
| Give a C library a block of memory, and free it later | [Free memory yourself](collections/free-memory-yourself.html) |
| See a larger example: towns, roads and the shortest way | [Find a route on a changing map](collections/road-map.html) |
| Keep a line of text after the next one is read | [Keep a string](../guides/text/keep-a-string.html) |

### Find memory mistakes

| What you see, or want to be sure of | Guide |
|---|---|
| The answers are right, but memory keeps growing | [Find memory leaks](checks/find-memory-leaks.html) |
| A round of your loop must give back everything it takes | [Test memory usage](checks/test-memory-usage.html) |
| A value changes by itself, or the program reads memory that was already freed | [Catch arena mistakes](checks/catch-arena-mistakes.html) |
| The checks are off in your build or cost too much, or a write may go past the end | [Choose which arena checks run](checks/arena-check-settings.html) |
| A method must never allocate at all | [Check that a method never allocates or waits](checks/check-a-method-never-allocates.html) |
| One part of the program changes a list that another part still needs | [Check ownership and borrowing](../errors/prove/check-ownership.html) |

`GC.GetTotalAllocatedBytes()` also works. In zero mode it counts the bytes allocated on the heap. Memory from an arena
isn't counted.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The order-counting program is `sdk/test/fixtures/temporarydocs/Orders.cs` with its F# twin, and
the scratch example is in `samples/Scratch.cs` and `samples/Memory.fs`. `Arena` is in
`lib/Arena.cs`.
