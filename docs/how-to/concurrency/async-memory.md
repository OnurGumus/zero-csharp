---
title: Keep an async loop from using more memory
index: 11
---

# Keep an async loop from using more memory

In .NET the garbage collector frees finished tasks. [Zero
mode](../../concepts/glossary.html#zero-mode) has no garbage collector, so by default nothing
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

```fsharp no-check reason="a zero program, built and run by hand with SDK 0.27.0" no-sample
use timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0))
let mutable running = true
while running do
    let! tick = timer.WaitForNextTickAsync()
    if tick then measure () else running <- false
```

`Measure` stands for your own code. It must not leave objects behind either. For that, see
[Reclaim temporary objects in a loop](../memory/temporary-scopes.html).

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

An [arena](../../concepts/glossary.html#arena) is a block of memory that you free in one step
([Memory without a garbage collector](../../concepts/memory.html)). While an arena receives your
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
temporary objects across an await](../memory/temporary-async.html) explains it step by step.

- Create the handler once, outside the loop. Await each result before you use the handler again.
- To run several pieces of work at once inside a request, start them with
  [`group.Run(id)`](../memory/temporary-async.html#wait-for-every-child). Each has its own arena
  on the same thread. The request ends only after all of them have ended, even if one fails or is
  canceled.
- To wait for a time inside a handler, use
  [`Temporary.Delay`](../memory/temporary-async.html#wait-for-a-timer). The check doesn't accept
  `Task.Delay`.
- `Temporary.Open()`, the form without `await`, must be closed before the next wait. Use it only
  in a function that finishes without waiting.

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

- `samples/Tasks.cs` checks that the waits marked 0 in the table allocate nothing.
