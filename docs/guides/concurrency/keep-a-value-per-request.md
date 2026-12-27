---
title: Keep a value per request or per thread
index: 10
---

# Keep a value per request or per thread

Your program handles several requests at once, and every log line should show the number of the
request it belongs to. You don't want to pass that number to every function. An ordinary static
variable doesn't work, because the next request overwrites it. This page shows the two kinds of
variable that keep a separate value:

| Type | Has a separate value for each |
|---|---|
| `AsyncLocal<T>` | async operation, such as one request |
| A `[ThreadStatic]` field | system thread |

Both are known from .NET. For requests that use `await`, take `AsyncLocal<T>`. Many requests share
one thread, so a value per thread would be mixed up between them.

<a id="keep-a-value-across-awaits"></a>

## Keep a value across awaits

This program sets the request number to 1, and then starts two methods that set it to 2 and 3.
Each of them waits in the middle, so that the other one runs:

```csharp no-sample
using System;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    static readonly AsyncLocal<int> s_request = new();

    static async Task Handle(int id)
    {
        s_request.Value = id;
        await Task.Yield();     // the other request runs here
        Console.WriteLine($"request {s_request.Value}");
    }

    static async Task Main()
    {
        s_request.Value = 1;
        await Task.WhenAll(Handle(2), Handle(3));
        Console.WriteLine($"caller {s_request.Value}");
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System.Threading
open System.Threading.Tasks

let request = AsyncLocal<int>()

let handle id =
    task {
        request.Value <- id
        do! Task.Yield()     // the other request runs here
        printfn "request %d" request.Value
    }

request.Value <- 1
Task.WhenAll(handle 2, handle 3).Wait()
printfn "caller %d" request.Value
```

It prints:

```text
request 2
request 3
caller 1
```

Each method still sees its own number after the wait, and the caller still has 1. With an ordinary
static variable, all three lines would show 3.

An async method starts with the values of its caller. When it sets a new value, only the method
itself and the work it starts afterwards see that value. If nothing was ever set, `Value` is the
default of its type, such as 0 or `null`.

<a id="handle-requests-without-leaking"></a>

### Handle requests again and again

The program above handles two requests and ends. A server handles requests all day. Zero has no garbage
collector, so the tasks of each pair of requests would stay in memory, about 500 bytes in C# and 1,100
in F#.

So handle them in an ordinary function that opens an
[object scope](../../reference/glossary.html#object-scope). While it is open, all new objects go into
an [arena](../../reference/glossary.html#arena), a block of memory that the caller made
before. When it closes, they are freed:

```csharp no-sample
static void HandlePair(Arena work, int first, int second)
{
    Arena.ObjectScope scope;
    // SAFETY: both tasks end in the block, and nothing leaves it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        Task.WhenAll(Handle(first), Handle(second)).Wait();
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
[<Safety "both tasks end in the scope, and nothing leaves it">]
let handlePair (work: Arena) first second =
    arena work {
        Task.WhenAll(handle first, handle second).Wait()
    }
```

```csharp no-sample
Arena work = Arena.Create(16 * 1024);     // once, before the loop
for (int id = 2; id < 6; id += 2)
    HandlePair(work, id, id + 1);     // request 2, 3, 4, 5
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let work = Arena.Create(16un * 1024un)     // once, before the loop
for id in 2 .. 2 .. 4 do
    handlePair work id (id + 1)     // request 2, 3, 4, 5
```

A hundred calls leave nothing on the heap. `s_request` (`request` in F#) is made once and lives as long
as the program, so it stays outside.

- Wait for all the tasks inside the scope, with `Wait()`. A scope can't stay open across an `await`.
- Calls that use the same arena must run one after another, or the program crashes. Give each task,
  fiber or thread that calls the function
  [an arena of its own](async-memory.html#wait-inside-an-object-scope).
- Set only values such as numbers inside the scope. An object from the scope is freed with it.

SDK 0.27.0 doesn't accept an `AsyncLocal` in a [temporary scope](../../memory/temporary/temporary-async.html)
(`ZERO036`), so this example uses an arena.

### Which work gets the values

This is what starts with the caller's values:

| Work | Does it get the values? |
|---|---|
| C# `async` methods that return a task or a value task, F# `task { }` and `async { }` | Yes. They also get the current cultures, which decide how numbers and dates are written. |
| `Task.Run`, `Fiber.Spawn` | Yes, as the values were when the work was started. |
| `Task.RunOnThread`, which uses another thread | No. Pass what the call needs as an argument. |

### What to look out for

- **Objects are shared, not copied.** If the value is a list and one request adds an item, every
  request that has the same list sees it. Set a new value instead of changing the old object.
- **Keep the value's memory alive.** If you put an object from an
  [arena](../../reference/glossary.html#arena) into an `AsyncLocal`, don't free the arena until all
  work that got the value has finished. The same is true for the `AsyncLocal` object itself.
- Setting the caller's value back to its default doesn't change what a waiting method already has.
- Arenas, [scratch memory](../../reference/glossary.html#scratch-memory) and heap guards follow
  rules of their own. They aren't passed on like `AsyncLocal` values.
- `AsyncLocal` has only the constructor without parameters, and `Value`. The callback for value
  changes and the public `ExecutionContext` class are not there.

<a id="give-each-thread-its-own-variable"></a>

## Give each thread its own variable

A static field with the `[ThreadStatic]` attribute exists once per system thread. Threads don't
see each other's copy, so they need no lock for it. This matters only if your program [uses
several threads](protect-shared-data.html), for example in a `Parallel.For`. This is how it looks
in C#:

<!-- sample: samples/Threads.cs thread-static -->
```csharp
// Each thread has its own copy of a [ThreadStatic] field, starting at the
// default value.
public static class PerThread
{
    [ThreadStatic] public static int Index;
    [ThreadStatic] public static string? Name;
}
```

In this loop each step stores its number, works for a while, and then checks whether the number is
still there. The last line counts the cases in which it isn't:

<!-- sample: samples/Threads.cs thread-static-loop -->
```csharp
// Each iteration stores its index, works, and finds it unchanged: no
// other thread writes this thread's copy. A plain static would be
// overwritten by the other threads now and then.
var clobbered = TestData(static () => new Clobbered());
Parallel.For(0, 2000, clobbered, static (c, i) =>
{
    PerThread.Index = i;
    SlowSquare(i);
    if (PerThread.Index != i)
        Interlocked.Increment(ref c.Count);
});
```

`Clobbered` is a class with a counter, `SlowSquare` does some slow work, and `TestData` is a
helper of this sample that creates the object. `clobbered.Count` stays 0. With a plain static
field, another thread would overwrite the number now and then.

**Don't give such a field a start value in its declaration.** As in .NET, that value is set only
on the first thread that uses the class. On all other threads the field starts as 0 or `null`. Set
the value at the beginning of each thread's work instead.

A thread's copies are created when the thread first uses them, and they are freed when the thread
ends. They never come from an arena.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/AsyncLocals.cs` tests `AsyncLocal` with the library's own type and with .NET's.
  `samples/Threads.cs` tests `[ThreadStatic]`.
