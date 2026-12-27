---
title: Keep temporary objects across an await
index: 3
---

# Keep temporary objects across an await

Your async function makes a list, waits for something, and goes on with the same list. When it has finished,
you need only a number. In a native Zero program nothing removes the list afterwards, so a server or a loop
that calls the function again and again uses more and more memory.

A [temporary scope](temporary-scopes.html) solves this for code that doesn't wait, but it must be closed
before an `await`. For code that waits, use **`Temporary.AsyncHandler`**. You give it your async function.
For each call, it keeps the function's objects until the function has finished, also during the waits, and
then frees them all together. The build checks that nothing uses them later.

<div class="lang-text" data-lang="csharp">

If your function doesn't need the same objects before and after an `await`, a temporary scope is enough. Put it in an
ordinary function, and call that from your async function. The build refuses a scope written directly in an `async`
method, even if it closes before the `await`.

</div>

It needs SDK 0.27.0 or later, and a target that has [fibers](../../guides/concurrency/use-fibers.html), the light
threads on which async code runs here. WebAssembly doesn't have them. The handler is still **experimental**:
it accepts only a small set of operations, which this page lists. If all the work with the list can happen
*after* the wait, you don't need it. Then wait first, and call a function with an ordinary temporary scope.

## Count one order in two steps

In this program, a customer orders a dish, and a moment later a second portion of it. Dishes are numbers
here, because a handler works with numbers. `Task.Yield()` stands for the wait: it lets other work run and
then continues. Put the program in `Program.cs` or `Program.fs` of a [Zero SDK
project](../../get-started/install-with-dotnet.html) and run `dotnet run`:

<!-- sample: sdk/test/fixtures/temporarydocs/OrdersAsync.cs file -->
```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

static class Program
{
    static async Task<int> CountAsync(int dish)
    {
        var order = new List<int> { dish };
        await Task.Yield();
        order.Add(dish);
        return order.Count;
    }

    static async Task Main()
    {
        var count = new Temporary.AsyncHandler(CountAsync);
        int total = 0;
        for (int dish = 7; dish <= 8; dish++)
            total += await count.RunAsync(dish);

        Console.WriteLine(total);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/OrdersAsync.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System
open System.Threading.Tasks

let countAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    do! Task.Yield()
    order.Add(dish)
    return order.Count
}

let run () = task {
    let count = Temporary.AsyncHandler(fun dish -> countAsync dish)
    let mutable total = 0
    for dish in 7 .. 8 do
        let! n = count.RunAsync(dish)
        total <- total + n

    Console.WriteLine(total)
}

(run ()).Wait()
```

```text
4
```

<div class="lang-text" data-lang="csharp">

There are three parts:

- **`CountAsync`** is your function. It does the work for one order: it makes the list, waits, and returns
  the count.
- **`new Temporary.AsyncHandler(CountAsync)`** makes the **handler**. `CountAsync` has no parentheses,
  because you give the handler the function itself and don't call it. Make the handler once, before the
  loop.
- **`await count.RunAsync(dish)`** runs your function for one order. The number you pass arrives as `dish`,
  and you get back the number that your function returns.

Always call the function through the handler. `await CountAsync(7)` gives the same number, but its list
would be an ordinary object that stays in memory.

</div>

<div class="lang-text" data-lang="fsharp">

There are three parts:

- **`countAsync`** is your function. It does the work for one order: it makes the list, waits, and returns
  the count.
- **`Temporary.AsyncHandler(fun dish -> countAsync dish)`** makes the **handler**. You give it the function
  that it will run. Make the handler once, before the loop.
- **`let! n = count.RunAsync(dish)`** runs your function for one order. The number you pass arrives as
  `dish`, and you get back the number that your function returns.

Always call the function through the handler. `let! n = countAsync 7` gives the same number, but its list
would be an ordinary object that stays in memory.

</div>

This is what happens to the list. It is still there after the wait, and it is freed before you get the
result:

```text
 your loop         in the handler                              your loop
 RunAsync(7)       [7] ... waits ... [7, 7] -> 2   list gone   total = 2
 RunAsync(8)       [8] ... waits ... [8, 8] -> 2   list gone   total = 4
```

If your function throws an exception, the handler copies the exception out before it frees the objects, and
you get it where you await the result.

## Await each result once, before the next call

One handler does one piece of work at a time. So await the result of `RunAsync` before you call it again. If
you don't, the program stops:

```text
Unhandled exception: Await the previous request on the owning thread before
reuse.
```

The **owning thread** is the thread that made the handler. All calls and awaits must happen there.

To work on two orders at the same time, make two handlers:

```csharp no-sample
var first = new Temporary.AsyncHandler(CountAsync);
var second = new Temporary.AsyncHandler(CountAsync);
var a = first.RunAsync(7);
var b = second.RunAsync(8);
total += await a + await b;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
let first = Temporary.AsyncHandler(fun dish -> countAsync dish)
let second = Temporary.AsyncHandler(fun dish -> countAsync dish)
let a = first.RunAsync(7)
let b = second.RunAsync(8)
let! x = a
let! y = b
total <- total + x + y
```

Also await each result only once. The handler uses the same object for every result, so an old one means
nothing after the next call. Awaiting it again then stops the program with
`ValueTask: awaited after its operation was reused`.

<a id="what-a-handler-may-contain"></a>

## What the function may contain

The build has to understand the whole function, or it can't promise that nothing is used too late. When it
finds something it can't follow, it stops with `ZERO036`. With `Task.Delay` in the function, for example:

```text
error ZERO036: ... cannot verify temporary scope through Task.Delay. Move
it outside the scope or use an explicit arena.
```

The function takes one `int` and returns a `Task<int>`. Inside it, SDK 0.27.0 accepts:

<div class="lang-text" data-lang="csharp">

- a `List<int>`, with `Add`, `Count` and `list[0]`. A list of strings or an array is refused;
- `if`, and loops with `for` and `while`. These are allowed here, although a [temporary
  scope](temporary-scopes.html#when-the-sdk-refuses-a-scope) without `await` refuses them. A `foreach` over the
  list is refused: use `for`, with `list.Count` and `list[i]`;
- `+`, `-`, `*` and comparisons of numbers. `/` and `%` are refused;
- waiting with `await Task.Yield()`, or for the task of a `static readonly TaskCompletionSource<int>`. That
  is an object with which another part of the program can send one number to the waiting function;
- throwing an `InvalidOperationException`. Most other exception types are refused. The build
  also accepts a `try` with `catch`, but in 0.27.0 [the `catch` never runs](../../errors/without-catch-blocks.html). In
  newer SDKs you can catch the exception inside the function, or around `await count.RunAsync(...)`;
- [starting child functions](#wait-for-every-child) and waiting for them.

The function must be a static method, and you must pass it by its name, as above. A lambda is refused with
`an unresolved async handler. Use a static method`.

</div>

<div class="lang-text" data-lang="fsharp">

- a `ResizeArray<int>`, with `Add`, `Count` and `list[0]`. An F# list, or a `ResizeArray<string>`, is
  refused;
- `if` and `match`. SDK 0.27.0 refuses `for`, `while` and `let mutable`. A newer build also accepts
  [a `while` loop with a mutable integer counter](../../guides/concurrency/use-timers.html#repeat-short-delays)
  inside the handler. The counter must stay local to the request.
- `+`, `-`, `*` and comparisons of numbers. `/` and `%` are refused;
- waiting with `do! Task.Yield()`, or with `let!` for the task of a `TaskCompletionSource<int>` in a
  top-level value. That is an object with which another part of the program can send one number to the
  waiting function. The program then needs a main function marked `[<EntryPoint>]`;
- raising an `InvalidOperationException`. Most other exception types are refused;
- [starting child functions](#wait-for-every-child) and waiting for them.

The function must be a top-level function, and must not use local values of the code that makes the handler.
Otherwise the build says `an unresolved async handler. Use a static method`.

</div>

It refuses `Task.Run`, new threads and new fibers, because their work could go on after the objects are
freed.

<div class="lang-text" data-lang="csharp">

If you store a list in a static field, you get the other error, `ZERO035`, because the field would still point
at the freed list.

</div>

<div class="lang-text" data-lang="fsharp">

It also refuses to store a list in a `let mutable` at the top level, because that would still point at the freed
list. For a value named `saved`, the message is `ZERO036` with `set_saved`. This is a real mistake in the
program, and not only something that the build can't follow.

</div>

<a id="save-an-order-and-print-the-ticket"></a>
<a id="wait-for-a-timer"></a>
<a id="read-a-buffered-http-response"></a>

### With a newer build: text, files, timers and web requests

A build newer than SDK 0.27.0 also accepts strings and console output, calls that read or write a whole
file, waiting for a time, and simple web requests. [The last part of this page](#wait-for-files-timers-and-web-requests-in-a-handler) shows each of them. It also accepts [calls to your own async
functions](../../guides/concurrency/async-memory.html#await-a-helper-inside-a-request).

A newer build also accepts `new IOException(message)` in a handler. A failure
copies the exception to the handler's own storage. If you often retry a failed
request and only need to know whether it worked, [create the handler in a
temporary scope](../../errors/catch-errors-in-async-code.html#free-what-a-failed-task-leaves)
and wait for the result there.

If your function needs something else, you can manage the memory yourself: [Free the memory with an
arena](../../guides/concurrency/async-memory.html#free-the-memory-with-an-arena) has the rules for that.

<a id="wait-for-every-child"></a>

## Run two jobs for one order

Suppose two cooks each make one portion of the same order, at the same time. The order is ready only when
both have finished. For this you write two functions. The **parent** starts the jobs, and the **child** does
one job:

<!-- sample: sdk/test/fixtures/temporarydocs/Group.cs file -->
```csharp
using System;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    static async Task<int> CountPortion(int dish, CancellationToken token)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        return 1;
    }

    static async Task<int> CountOrder(Temporary.Group group, int dish)
    {
        var first = group.Run(dish);
        var second = group.Run(dish);
        return await first + await second;
    }

    static async Task Main()
    {
        var count = new Temporary.AsyncHandler(CountOrder, CountPortion);
        int portions = await count.RunAsync(7);
        Console.WriteLine(portions);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Group.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System
open System.Threading
open System.Threading.Tasks

let countPortion (dish: int) (token: CancellationToken) = task {
    do! Task.Yield()
    token.ThrowIfCancellationRequested()
    return 1
}

let countOrder (group: Temporary.Group) (dish: int) = task {
    let first = group.Run(dish)
    let second = group.Run(dish)
    let! a = first
    let! b = second
    return a + b
}

let count = Temporary.AsyncHandler(
    (fun group dish -> countOrder group dish),
    (fun dish token -> countPortion dish token))
let portions = count.RunAsync(7).Result
Console.WriteLine(portions)
```

```text
2
```

You give both functions to the handler, first the parent and then the child. The parent gets one more
parameter, a **group**. Each call of `group.Run(dish)` starts the child function once and returns a task
with its result. Both children are started before the parent waits for the first one. They take turns on the
same thread: when one waits, the other runs. Every child has temporary memory of its own, which is freed
when that child finishes.

```text
 parent    start --- run A --- run B --- wait for A --- wait for B --- 2
 child A             start --- waits --- return 1
 child B                       start --- waits --- return 1
```

<div class="lang-text" data-lang="fsharp">

The F# program reads the result with `.Result`, because it is at the top level of the program and not inside
a `task`. Inside a `task`, write `let! portions = count.RunAsync(7)`.

</div>

The handler always waits for all children, also when the parent doesn't. Only then does it free the parent's
memory and give you the result. For this reason, a child that never finishes keeps the whole order waiting
for ever.

### When a child fails or you cancel

- **If the parent or a child throws an exception**, the handler asks the other children to stop, waits for
  them, and gives you the exception. The request to stop arrives through the `CancellationToken` that each
  child gets. `token.ThrowIfCancellationRequested()` in the example is where a child notices it.
- **You can cancel from outside** by passing a token of your own: `RunAsync(7, token)`. If it is canceled
  before the call, your function doesn't run at all. If it is canceled later, the handler still waits until
  the function and its children have finished, and you then get an `OperationCanceledException`.
- **If both happen**, you get the exception and not the cancellation.

<a id="await-requests-in-an-f-loop"></a>
<a id="what-happens-in-the-callers-loop"></a>

## Check the loop that calls the handler

The handler frees what your function makes. The loop around it is ordinary code, so what the loop itself
makes isn't freed. Make the handler *before* the loop, because a new handler in every round would be one
more object that stays.

<div class="lang-text" data-lang="fsharp">

In F# there is something less visible. For the code after each `let!`, the compiler makes a small object,
and this happens in your loop and not in the handler. In the program above that is no problem, because the
build recognizes the loop and gives every round temporary memory of its own. It can do so if:

- the loop is a `for` over integers or a `while`, in the program itself and not in a library;
- the loop uses only the handler, integers, `bool` values and a cancellation token;
- reflection is off, which is the default.

Suppose you collect the results in a list instead:

```fsharp no-sample no-check reason="a fragment, built by hand with SDK 0.27.0"
let saved = ResizeArray<int>()
for dish in 7 .. 8 do
    let! n = count.RunAsync(dish)
    saved.Add n
```

This list must live longer than one round, so the build leaves the loop as it is and warns you. Printing in the
loop has the same effect:

```text
warning ZERO037: F# request loop run@15-1 uses ordinary caller storage.
Continuations may accumulate on each iteration. ...
```

A *continuation* is the small object for the code after `let!`. The program is still correct, but each round
leaves a little memory behind. That doesn't matter for a hundred rounds, but it does for a server. Keep only
integers in the loop if you can. To make the build fail on this warning, use
`dotnet build -warnaserror:ZERO037`.

The build doesn't see a request that is hidden behind other calls, so no warning is no proof. Measure the
loop as well.

</div>

<a id="measure-reuse-after-warm-up"></a>

## Measure that memory stops growing

Run the same number of orders several times and compare. The first batch may take some memory, because
things are made that are used again later. After that, the numbers must stay the same however many orders
there are:

```csharp no-sample
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

static class Program
{
    static async Task<int> CountAsync(int dish)
    {
        var order = new List<int> { dish };
        await Task.Yield();
        order.Add(dish);
        return order.Count;
    }

    static async Task Main()
    {
        var count = new Temporary.AsyncHandler(CountAsync);
        for (int batch = 1; batch <= 3; batch++)
        {
            long before = GC.GetTotalAllocatedBytes();
            for (int i = 0; i < 1000; i++)
                await count.RunAsync(i);
            long heap = GC.GetTotalAllocatedBytes() - before;
            long arenas = Temporary.AsyncHandler.ArenasCreated;
            Console.WriteLine($"batch {batch}: heap +{heap}, arenas {arenas}");
        }
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System
open System.Threading.Tasks

let countAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    do! Task.Yield()
    order.Add(dish)
    return order.Count
}

let runBatch (count: Temporary.AsyncHandler) = task {
    let mutable total = 0
    for i in 1 .. 1000 do
        let! n = count.RunAsync(i)
        total <- total + n
    return total
}

let count = Temporary.AsyncHandler(fun dish -> countAsync dish)
for batch in 1 .. 3 do
    let before = GC.GetTotalAllocatedBytes()
    (runBatch count).Wait()
    let heap = GC.GetTotalAllocatedBytes() - before
    let arenas = Temporary.AsyncHandler.ArenasCreated
    printfn "batch %d: heap +%d, arenas %d" batch heap arenas
```

Run it as a Release build, `dotnet run -c Release`. On a Mac with an Arm processor and SDK 0.27.0, it
prints:

<div class="lang-text" data-lang="csharp">

```text
batch 1: heap +680, arenas 1
batch 2: heap +0, arenas 1
batch 3: heap +0, arenas 1
```

</div>

<div class="lang-text" data-lang="fsharp">

```text
batch 1: heap +1984, arenas 2
batch 2: heap +1600, arenas 2
batch 3: heap +1600, arenas 2
```

The 1,600 bytes come from starting a batch and waiting for it to end. With 4,000 orders in a batch the
number is the same.

</div>

- `GC.GetTotalAllocatedBytes()` counts what was put on the ordinary heap, outside the handler.
- `ArenasCreated` counts the pieces of memory that were made for handlers. A handler takes such an **arena**
  for each order and gives it back, so the count stops when the same ones are used again.

In a Debug build, `ArenasCreated` goes up with every order. That is normal. The checks for memory mistakes,
which are on in Debug builds, need a fresh arena each time.

A handler has more counters. When no work is running, `Outstanding` (arenas in use) and `LiveCapacity`
(their size in bytes) must be 0. `PeakUsed` and `PeakCapacity` say how much memory the biggest order needed.
`Temporary.AsyncHandler.RetainedCapacity` is the memory kept for the next orders. That one and
`ArenasCreated` are for the whole program, and the others belong to one handler. The counters exist only in
native builds.

Handlers, tasks and exceptions that you keep in the loop, and objects that must be disposed, can still make
memory grow. So measure your real loop. [Test memory usage](../checks/test-memory-usage.html) shows how to make a test
of it.

## Wait for files, timers and web requests in a handler

The async function in a handler can wait in the middle. This part shows how it can wait for a file, for a time or for a web server.

**This part needs a build newer than SDK 0.27.0.** Version 0.27.0 has no `Temporary.Delay`, and reports
`ZERO036` for the file calls, the web requests and most calls that work with text.

The rule is the same in all three cases: **await the call directly**, where you make it. Then the build can
see that the work has ended before the handler frees the memory.

<a id="temporary-async-waits-save-an-order-and-print-the-ticket"></a>

### Read and write files

A shop gets orders as text, such as `apple, 3`. For each order, the kitchen needs a file with `APPLE x 3`,
and the cashier wants a message when that file is written. The text `APPLE x 3` is therefore needed before
and after the wait for the file.

This program writes `order.txt` and `ticket.txt` in the current folder, so run it in an empty one:

<!-- sample: sdk/test/fixtures/temporarydocs/SendOrder.cs file -->
```csharp
using System;
using System.Threading.Tasks;

static class Program
{
    static async Task<int> SendOrder(int id)
    {
        string line = await File.ReadAllTextAsync("order.txt");
        string[] fields = line.Trim().Split(',');
        if (fields.Length != 2)
            return 0;

        string label = fields[0].ToUpper() + " x " + fields[1].Trim();
        await File.WriteAllTextAsync("ticket.txt", label);
        Console.WriteLine($"Sent order {id}: {label}");
        return 1;
    }

    static async Task Main()
    {
        File.WriteAllText("order.txt", "  apple, 3 ");
        var kitchen = new Temporary.AsyncHandler(SendOrder);
        if (await kitchen.RunAsync(7) == 0)
            Console.WriteLine("Expected an item and a quantity.");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/SendOrder.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let sendOrder (id: int) = task {
    let! (line: string) = File.ReadAllTextAsync("order.txt")
    let fields = line.Trim().Split(',')
    if fields.Length <> 2 then
        return 0
    else
        let label = fields[0].ToUpper() + " x " + fields[1].Trim()
        do! File.WriteAllTextAsync("ticket.txt", label)
        Console.Write("Sent order ")
        Console.Write(id)
        Console.Write(": ")
        Console.WriteLine(label)
        return 1
}

let run () = task {
    File.WriteAllText("order.txt", "  apple, 3 ")
    let kitchen = Temporary.AsyncHandler(fun id -> sendOrder id)
    let! sent = kitchen.RunAsync(7)
    if sent = 0 then
        Console.WriteLine("Expected an item and a quantity.")
}

(run ()).Wait()
```

```text
Sent order 7: APPLE x 3
```

`ticket.txt` now contains `APPLE x 3`.

The function makes several objects: the text of the file, the array from `Split`, and the strings for the
label. All of them live in the handler's memory, through both waits, and are freed when the function has
returned. Only a number leaves the function: 1 if the ticket was written, and 0 if the order wasn't valid.
That is why the caller, and not the function, prints `Expected an item and a quantity.` To see that, replace
`"  apple, 3 "` with `"apple"` and run it again. The file `ticket.txt` then stays as it was.

The function may change and print text with the [same calls as a temporary
scope](temporary-scopes.html#process-text-inside-a-scope). These are the file calls it can await:

| What you want | Call |
|---|---|
| Read a whole file | `File.ReadAllTextAsync`, `File.ReadAllBytesAsync` |
| Write a whole file | `File.WriteAllTextAsync`, `File.WriteAllBytesAsync` with a byte array |
| Add text to the end of a file | `File.AppendAllTextAsync` |

In F#, use `let!` for the calls that read and `do!` for the calls that write.

Another thread does the reading and writing, and it uses your text or your array until it has finished. So
you can't start a write, do something else, and await it later:

```csharp no-sample
var writing = File.WriteAllTextAsync("ticket.txt", label);
await Task.Yield();
await writing;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the build refuses it: ZERO036"
let writing = File.WriteAllTextAsync("ticket.txt", label)
do! Task.Yield()
do! writing
```

```text
error ZERO036: ... cannot verify temporary scope through a file operation
without a direct await, let! or do!. Move it outside the scope or use an
explicit arena.
```

You get the same error when you never await the call.

If you cancel the handler, it still waits for the file operation to finish. The file may therefore be
written although the caller gets an `OperationCanceledException`.

You can also [create the byte array in the handler](../../guides/system/read-large-files.html#reuse-the-writer)
before calling `WriteAllBytesAsync`.
To read a big file piece by piece, see [Read a large file in
pieces](../../guides/system/read-large-files.html#read-files-with-async-read-a-large-file-in-pieces).

<a id="temporary-async-waits-wait-for-a-timer"></a>

### Wait for a time

Use `Temporary.Delay` with a number of milliseconds. This function waits for 10 milliseconds between the two
portions:

```csharp no-sample
static async Task<int> CountAsync(int dish)
{
    var order = new List<int> { dish };
    await Temporary.Delay(10);
    order.Add(dish);
    return order.Count;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="built by hand with a build newer than SDK 0.27.0"
let countAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    do! Temporary.Delay(10)
    order.Add(dish)
    return order.Count
}
```

You can use it in a [child function](#wait-for-every-child) too.

Why not `Task.Delay`? It starts its timer as soon as you call it. If you then forget to await it, the timer
could try to continue a function whose memory is already gone, so the build refuses `Task.Delay` in a
handler. `Temporary.Delay` starts the timer only when you await it. Without `await`, it does nothing.

- `Temporary.Delay(0)` continues at once. A negative number, also `-1`, throws an
  `ArgumentOutOfRangeException`.
- Canceling the handler doesn't end the wait early. If your program must react to a cancellation quickly,
  wait for a short time.

To give each call a time limit, [check the elapsed time after the delay](../../guides/concurrency/cancel-work-and-set-timeouts.html#free-what-a-timeout-leaves-behind).

If the caller must return before the delay ends, see how a
[ZeroScript rule handles a late price](../../guides/zeroscript/call-your-code-from-a-rule.html#keep-the-deadline).
It lets the handler finish and checks whether it is busy before starting another lookup.

#### Advance time in a test

Pass a clock to `Temporary.Delay(10, clock)`. Store it outside the handler in a
`static readonly ITimeProvider` field or an F# module binding typed as `ITimeProvider`.
Its `Schedule(int milliseconds)` returns a fresh task that completes successfully
when you advance the clock far enough. Each await schedules once. Zero, discarding
the value and asking for its awaiter schedule nothing.

Prepare the clock and its completion sources outside the request. Native builds run
`Schedule` outside the temporary allocator so the clock can keep its state. Reuse
storage where possible. A callback on another thread must use a
`ThreadCompletionSource` created on the handler's thread. Cancellation waits for
the scheduled task, including in a child. The SDK still refuses manual continuation
registration inside the handler.

<a id="temporary-async-waits-read-a-buffered-http-response"></a>

### Read a web page or its status

Your program asks a web server for something in every round, and needs only the status or the length of the
answer. You need the package `ZeroCSharp.Http`, also in a version newer than 0.27.0.

Make one `HttpClient` before the first round, use it in every round, and dispose it after the last one. It
keeps its connections between the rounds, while each answer is freed with its round. It ignores cookies unless you
[turn them on](../../guides/network/configure-httpclient.html). Then it keeps those between the rounds as well.

In a handler, the client must belong to the whole program: a `static readonly` field in C#, or a top-level value in
F#. The address can be a fixed value too, or a string that you make in the function, such as
`"http://localhost:8080/" + name`. It can't come from a static field that can change. The function then looks like
this:

```csharp no-sample
const string Url = "http://localhost:8080/menu.txt";
static readonly HttpClient Client = new HttpClient();

static async Task<int> MenuLength(int id)
{
    string menu = await Client.GetStringAsync(Url);
    return menu.Length;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="needs a newer build than SDK 0.27.0; the fstemporaryhttp fixture makes the same calls"
let url = "http://localhost:8080/menu.txt"
let client = new HttpClient()

let menuLength (id: int) = task {
    let! (menu: string) = client.GetStringAsync(url)
    return menu.Length
}
```

If the server answers with an error such as 404, `GetStringAsync` throws an `HttpRequestException`. If you want to know
only whether the page is there, ask for the response and read its status:

```csharp no-sample
static async Task<int> MenuExists(int id)
{
    var response = await Client.GetAsync(Url);
    if (!response.IsSuccessStatusCode)
        return 0;
    return 1;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="needs a newer build than SDK 0.27.0; the fstemporaryhttp fixture makes the same calls"
let menuExists (id: int) = task {
    let! (response: HttpResponseMessage) = client.GetAsync(url)
    return if response.IsSuccessStatusCode then 1 else 0
}
```

Each of these calls sends a request of its own, so use only one of them for each question.

<div class="lang-text" data-lang="fsharp">

Your program needs a main function marked `[<EntryPoint>]`. Without one, the F# compiler stores the
top-level values in another way, and the build refuses the client with `ZERO036` and the name `get_client`.

</div>

The build accepts `GetAsync`, `GetStringAsync` and `GetByteArrayAsync`, and from the response `StatusCode`
and `IsSuccessStatusCode`. As with files, await each call directly. Otherwise you get `ZERO036` with the
words `an HTTP request without a direct await or let!`.

These calls read the whole answer before they return. If you want to read a long answer piece by piece, you
can't do that in a handler. Use an [object scope](../arenas/run-dotnet-code-in-an-arena.html), and close it only after
you have disposed the stream.

#### Web requests without `await`

In code that may wait without `await`, use an ordinary [temporary scope](temporary-scopes.html) and `Get`,
`GetString` or `GetByteArray`:

```csharp no-sample
static int MenuLength(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    return client.GetString(url).Length;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="built and run by hand with a build newer than SDK 0.27.0"
let menuLength (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    client.GetString(url).Length
```

Here the client can be an ordinary parameter. If you return the response itself, or store it in a field, the
build stops with `ZERO035`, because the response is freed with the scope.

#### Handle a request that fails

`Get` and `GetString` throw if there is no answer. `TrySend` returns `false` instead, with the reason in `error`. The
request, the answer and its text are all freed at the end of the function:

<!-- sample: sdk/test/fixtures/cstemporaryhttp/Program.cs try-send -->
```csharp no-check reason="Built by the temporary_http SDK test with the NuGet packages"
static void ShowMessage(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    using var request = new HttpRequestMessage(HttpMethod.Get, url);
    if (client.TrySend(request, out var reply, out string error))
        Console.WriteLine(reply.Content.ReadAsString());
    else
        Console.WriteLine(error);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporaryhttp/Program.fs try-send -->
```fsharp no-check reason="Built by the temporary_http SDK test with the NuGet packages"
let showMessage (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ -> Console.WriteLine(reply.Content.ReadAsString())
    | false, _, error -> Console.WriteLine(error)
```

Make the request inside the scope. The build refuses one from outside, because it could keep something that is freed
here. In the scope you can add headers to the request, give it a `StringContent` or `ByteArrayContent` as its body, and
read the status and the text or bytes of the answer.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The handler is in `lib/TemporaryAsync.cs`, and the checks are in
`sdk/ZeroCSharp.Bitcode/TemporaryAsyncCheck.cs` and `TemporaryLoops.cs` (the F# loops). `lib/Temporary.cs`
keeps up to four idle arenas for async work, because one round of an F# loop, its request and two children
can each need one. `sdk/test/run.sh temporary_async temporary_docs` tests all this, also with two batches of
10,000 requests in C# and F#.

The accepted calls are listed in `sdk/ZeroCSharp.Bitcode/TemporaryAsyncCheck.cs` (files and timers) and
`TemporaryHttp.cs`. The tests are `sdk/test/run.sh temporary_files temporary_http temporary_async`.
