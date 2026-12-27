---
title: Keep an async loop from using more memory
index: 3
---

# Keep an async loop from using more memory

In .NET the garbage collector frees finished tasks. [Zero
mode](../../reference/glossary.html#zero-mode) has no garbage collector, so by default nothing
frees them until the program ends. For a program that does its work and ends, this doesn't matter.
For a loop that runs for days, or on a machine with little memory, it does. This page shows which
waits use new memory each time, and what to write instead.

<a id="what-waiting-costs"></a>

## What each wait uses

This is how many bytes one round of a loop adds. The first four rows are safe in a loop that never
ends:

| One round of the loop | Bytes |
|---|---|
| `await Task.Yield()` | 0 |
| `await timer.WaitForNextTickAsync()` on a `PeriodicTimer` | 0 |
| `await channel.Reader.ReadAsync()`, `Writer.WriteAsync(value)`, `await foreach` over a channel | 0 |
| `Fiber.Sleep`, or `Receive` on a `FiberChannel`, in a fiber | 0 |
| `await Task.Delay(1)` | about 100 |
| `await` your own `async Task` method, if that method has to wait | about 150 |

The last two were measured with SDK 0.27.0 on a Mac with an ARM processor (104 and 144 bytes). A
method with many local variables uses more, because the variables have to be kept somewhere while
the method waits.

A loop that waits one second with `Task.Delay` and calls nothing else adds about 9 MB in a day. On
a desktop that is little. On a microcontroller, which has a few hundred KB in all, it soon fills
the memory.

So in a loop that never ends, replace `Task.Delay` with a `PeriodicTimer`:

```csharp no-sample
using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
while (await timer.WaitForNextTickAsync())
    Measure();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
use timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0))
let mutable running = true
while running do
    let! tick = timer.WaitForNextTickAsync()
    if tick then measure () else running <- false
```

`Measure` stands for your own code. It must not leave objects behind either. For that, see
[Reclaim temporary objects in a loop](../../memory/temporary/temporary-scopes.html).

## Which async methods allocate

- **A method that doesn't have to wait** creates only its `Task<T>`. A method that returns a plain
  `Task` creates nothing then, because one finished task is shared by all. An `async ValueTask`
  method creates nothing at all.
- **A method that has to wait** also stores its local variables on the heap. It does this once per
  call, and not at each `await`.

Many calls may wait at the same time. A million of them take about 250 MB. They don't need a fiber
each: one fiber serves all `Task.Delay` calls on a thread.

### Await a ValueTask only once

Timers and channels allocate nothing because they use the same object for every wait. So you may
await the `ValueTask` that they return only once, as in .NET. If you await it again after the
object was used for another wait, the program stops:

```text
ValueTask: awaited after its operation was reused (a ValueTask from a timer or channel can be awaited only once, as in .NET: use AsTask() to keep it)
```

If you need to keep it, call `AsTask()` or `Preserve()` on it right away.

## Free the memory with an arena

An [arena](../../reference/glossary.html#arena) is a block of memory that you free in one step
([Memory without a garbage collector](../../memory/index.html)). While an arena receives your
objects, the tasks go there too. Three rules matter then:

- An async method remembers which arena was in use when it first had to wait. After the wait it
  goes on using the same one.
- So the arena must stay alive until the task, and everything that awaits it, has finished. If you
  free it earlier, a method continues with memory that is no longer there.
- `Task.Run` starts a new fiber, and a fiber doesn't use its creator's arena.

<a id="reuse-storage-between-requests"></a>

### Let the SDK check it for you

`Temporary.AsyncHandler` does this for a function that handles one request at a time: it opens
temporary memory, runs your async function, and frees the memory when the function has finished.
The build checks that nothing is used too late. It is still experimental, accepts only a small set
of async operations, and works in native programs on targets with [fibers](use-fibers.html). [Keep
temporary objects across an await](../../memory/temporary/temporary-async.html) explains it step by step.

- For repeated reads, create the handler once outside the loop. Await each result
  before using the handler again. If you expect frequent failures, you can
  [free the copied exception on each attempt](../../errors/catch-errors-in-async-code.html#free-what-a-failed-task-leaves).
- To run several pieces of work at once inside a request, start them with
  [`group.Run(id)`](../../memory/temporary/temporary-async.html#wait-for-every-child). Each has its own arena
  on the same thread. The request ends only after all of them have ended, even if one fails or is
  canceled.
- To wait for a time inside a handler, use
  [`Temporary.Delay`](../../memory/temporary/temporary-async.html#wait-for-a-timer). The check doesn't accept
  `Task.Delay`.
- Close `Temporary.Open()` before an `await`. With a newer build than SDK 0.27.0 a fiber can
  [call `Fiber.Sleep` inside the scope](use-fibers.html#free-what-a-fiber-makes).

<a id="wait-inside-an-object-scope"></a>

### Free the rest with an object scope

SDK 0.27.0 refuses many waits in a handler, `Task.Delay` among them (`ZERO036`). For such work, use an
[object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html). While it is open, every new object goes
into the arena that you give it, and when it closes, all of them are freed.

The scope can't stay open across an `await`: C# stops with error `CS4007`. So open it in an ordinary
function, start the async work there, and wait for it with `Wait()`:

<!-- sample: samples/Tasks.cs wait-in-scope -->
```csharp
static async Task<string> LoadPage(string name)
{
    await Task.Delay(5);
    return $"{name} page";
}

static int CountLetters(Arena work, string name)
{
    Arena.ObjectScope scope;
    // SAFETY: the task ends in the block; only a number leaves it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        Task<string> page = LoadPage(name);
        page.Wait();
        return page.Result.Length;
    }   // the task, its delay and the page are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System
open System.Threading.Tasks

let loadPage (name: string) =
    task {
        do! Task.Delay(5)
        return name + " page"
    }

[<Safety "the task ends in the scope; only a number leaves it">]
let countLetters (work: Arena) (name: string) =
    arena work {
        let page = loadPage name
        page.Wait()
        return page.Result.Length
    }   // the task, its delay and the page are freed here
```

Make the arena once, before the loop that calls the function:

```csharp no-sample
Arena work = Arena.Create(4096);
foreach (string name in new[] { "news", "weather" })
    Console.WriteLine(CountLetters(work, name));     // 9, then 12
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let work = Arena.Create(4096un)
for name in [ "news"; "weather" ] do
    Console.WriteLine(countLetters work name)     // 9, then 12
```

After the first few calls, a hundred more leave nothing on the heap. Without the scope, each call of
this small function leaves about 300 bytes in C# and about 660 in F#.

Five rules keep this safe:

- **All the work must end inside the scope.** Work that is still running would go on with memory that
  is gone. If you start several tasks, wait for all of them with `Task.WhenAll(...).Wait()` before you
  read a result. A Debug build [stops the program](../../memory/arenas/fix-objects-that-outlive-a-scope.html#async-work-still-waiting)
  if something is still waiting.
- **Calls that use the same arena must run one after another.** While this function waits, other
  tasks and fibers run. If one of them opens a scope on the same arena, the first scope to close frees
  memory that the other still needs, and the program crashes. Give each task or fiber that can wait in
  the middle an arena of its own, just as
  [each thread needs one](protect-shared-data.html#give-each-thread-its-own-arena).
- **Only numbers and copies may leave.** To return a text, copy it out with `scope.CopyOut(text)`. In
  F#, `return` makes the copy.
- **Catch errors inside the scope.** If the work can fail, put `try` and `catch` around the wait, in
  the block, and use the exception there. In F#, `arena { }` can't contain a `try ... with`, so put
  that in a function of its own and call it from the scope. If an exception leaves the scope, some
  memory stays after every error: the exception in C#, and in F# everything the scope has made, in the
  arena.
- **In C#, don't create a lambda that uses no variables inside the scope**, such as `() => 6 * 7`. The
  compiler makes it at its first use and
  [keeps it for the whole program](../../memory/arenas/fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope).
  If that first use is inside a scope, the lambda is freed with it, and the program crashes later. Keep
  such a lambda in a `static readonly` field instead.

Here two calls overlap, so each has its own arena. `Task.Run` gives each call a fiber to wait on:

<!-- sample: samples/Tasks.cs two-arenas -->
```csharp
Arena first = Arena.Create(4096);
Arena second = Arena.Create(4096);
int[] letters = await Task.WhenAll(
    Task.Run(() => CountLetters(first, "news")),
    Task.Run(() => CountLetters(second, "weather")));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let first = Arena.Create(4096un)
let second = Arena.Create(4096un)
let! (letters: int[]) =
    Task.WhenAll(
        Task.Run(fun () -> countLetters first "news"),
        Task.Run(fun () -> countLetters second "weather"))
```

The two arenas free the work of `CountLetters`. The outer tasks from `Task.Run` and
`WhenAll` and the result array still take memory on every call. For a long-running
program, start a fixed set of workers once or put the two reads in a temporary group.

<a id="read-two-pages"></a>

### Read two pages in one temporary request

Suppose you only need the combined length of the pages. A
[temporary group](../../memory/temporary/temporary-async.html#wait-for-every-child) lets both
reads run at once and frees the tasks and the text after each request.
This example needs a newer build than SDK 0.27.0. Import `System`, `System.Threading`
and `System.Threading.Tasks`.

First, give each page a number. A delay stands in for the wait for a reply.
Page 1 is `news page` (9 characters). Page 2 is `weather page` (12 characters).

<!-- sample: sdk/test/fixtures/temporaryrequests/Program.cs page -->
```csharp
static async Task<int> PageLength(int page)
{
    string name = page == 1 ? "news" : "weather";
    await Temporary.Delay(page == 1 ? 3 : 1);
    string text = name + " page";
    return text.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrequests/Program.fs page -->
```fsharp no-check reason="the temporary_requests SDK test builds and runs it"
let pageLength (page: int) = task {
    let name = if page = 1 then "news" else "weather"
    do! Temporary.Delay(if page = 1 then 3 else 1)
    let text = name + " page"
    return text.Length
}
```

For just one page, make a handler once with `new Temporary.AsyncHandler(PageLength)`
in C# or `Temporary.AsyncHandler(fun n -> pageLength n)` in F#. If you call it `one`,
`await one.RunAsync(1)` or `let! size = one.RunAsync(1)` gives 9.

For both pages, start two children before waiting for either one. Each has its own
temporary memory. The child checks for cancellation before starting the read.

<!-- sample: sdk/test/fixtures/temporaryrequests/Program.cs both -->
```csharp
static async Task<int> ReadPage(int page, CancellationToken stop)
{
    stop.ThrowIfCancellationRequested();
    return await PageLength(page);
}

static async Task<int> Both(Temporary.Group group, int first)
{
    var news = group.Run(first);
    var weather = group.Run(first + 1);
    int a = await news;
    int b = await weather;
    return a + b;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrequests/Program.fs both -->
```fsharp no-check reason="the temporary_requests SDK test builds and runs it"
let readPage (page: int) (stop: CancellationToken) = task {
    stop.ThrowIfCancellationRequested()
    let! size = pageLength page
    return size
}

let both (group: Temporary.Group) (first: int) = task {
    let news = group.Run(first)
    let weather = group.Run(first + 1)
    let! a = news
    let! b = weather
    return a + b
}
```

Make `pair` once before the loop, with `new Temporary.AsyncHandler(Both, ReadPage)`
in C# or `Temporary.AsyncHandler((fun g n -> both g n), (fun n t -> readPage n t))`
in F#. Use `await pair.RunAsync(1)` or `let! total = pair.RunAsync(1)` in the loop.
The answer is 21. Wait for that result before using `pair` again.

The group waits for both children even if one fails. The caller receives the
failure in that case. If failures happen often, see
[where exceptions are stored](../../errors/catch-errors-in-async-code.html#free-what-a-failed-task-leaves).

<a id="await-a-helper-inside-a-request"></a>

### Call another async method inside a handler

When a handler grows, you may want to move a part that waits into a method of its own. You don't
need another handler for it: the method uses the memory of the same request.

**This needs a newer build than SDK 0.27.0.** Version 0.27.0 reports `ZERO036` for these calls.

Here `CountOrder` makes a list with one dish, and `LoadDish` brings the second dish after a wait:

<!-- sample: sdk/test/fixtures/cstemporaryasync/Program.cs await-helper -->
```csharp
static async Task<int> LoadDishAsync(int dish)
{
    await Task.Yield();
    return dish;
}

static async Task<int> CountOrderAsync(int dish)
{
    var order = new List<int> { dish };
    order.Add(await LoadDishAsync(dish));
    return order.Count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporaryasync/Program.fs await-helper -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary_async"
let loadDishAsync (dish: int) = task {
    do! Task.Yield()
    return dish
}

let countOrderAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    let! other = loadDishAsync dish
    order.Add(other)
    return order.Count
}
```

Give `CountOrderAsync` to the handler: `new Temporary.AsyncHandler(CountOrderAsync)` in C#, or
`Temporary.AsyncHandler(fun dish -> countOrderAsync dish)` in F#. Then `await handler.RunAsync(7)`
gives 2, the number of dishes. The list stays alive during the wait in the second method:

```text
RunAsync(7)    open -------------------------------------- close
CountOrder     [7] ---- waits for LoadDish ---- [7, 7] -> 2
LoadDish                waits -> returns 7
```

The build accepts such a call if:

- the method is a static method (in F#, a function in a module) in the same project;
- it returns `Task<int>`, and takes one `int` or nothing;
- you await its result directly, with `await` or `let!`.

It rejects a call whose task you save for later or don't await at all, because the work could
still be running when the request's memory is freed. It also rejects a method that calls itself,
and calls that it can't look into. For work that should overlap, use `group.Run(id)` as described
above.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/Tasks.cs` checks that the waits marked 0 in the table allocate nothing, and that
  `CountLetters` leaves nothing on the heap.
- `sdk/test/run.sh temporary_requests` runs the one-page and two-page examples in C# and F#
  and checks that each request leaves no child running.
