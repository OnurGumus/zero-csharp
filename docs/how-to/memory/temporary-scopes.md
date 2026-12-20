---
title: Reclaim temporary objects in a loop
index: 0
---

# Reclaim temporary objects in a loop

A café prints the number of dishes on each order. After printing 1,000
orders, the till needs the total. Can it reuse the space for the first
list as soon as it has counted the dishes?

**Start with an ordinary `Main`.** Load the menu once. If the program
handles one order and exits, that may be all you need. In a long-running
native program, dropping a reference leaves its heap storage allocated.
When the list is finished after each order, put just that work in a
**temporary scope**. If the kitchen still needs the list, wait until
the order has been served.

Use Zero SDK 0.27.0 or later for `Temporary.Open()` and the native lifetime
checker. The examples use the SDK test projects in this checkout.
See the [Temporary API](../../reference/temporary.html) for the overloads.

## Count one order

Call this function once per order and add the returned count to the total.
The function uses an ordinary .NET list. Zero supplies the arena and
reclaims the list when the scope closes.

<!-- sample: sdk/test/fixtures/cstemporary/Program.cs temporary -->
```csharp
static int CountDishes()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order.Count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporary/Program.fs temporary -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary"
let countDishes () =
    temporary {
        let order = ResizeArray<string>()
        order.Add("Soup")
        order.Add("Bread")
        return order.Count
    }
```

```text
Main       menu --------------------------------------> still live
Order 1           [Soup, Bread] -> 2    close
Order 2                                  [Soup] -> 1    close
Total                              2               3
```

In C#, `using var` lasts until the end of its enclosing block. Put it
**inside** the loop body or in a function called by the loop. Putting it
before the loop keeps every order until the loop ends. In F#, `temporary`
closes when the expression finishes. Both examples return `2` and need
neither a C# `unsafe` block nor an F# `[<Safety>]` annotation.

## F# with optimization off

The native SDK defaults to optimization on. If the compiler keeps the
builder body as a separate function object, that object can be created
before the scope opens. In a loop you would keep paying for one closure
per iteration. The SDK rejects this form with `ZERO036`.

Use an F# `use` binding for the same lifetime in either compiler mode.
This version can count the cells and release the array on every call.

<!-- sample: sdk/test/fixtures/fstemporary/Program.fs temporary-lexical -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary"
let round n =
    use scope = Temporary.Open()
    let cells: int[] = Array.zeroCreate n
    cells.Length
```

This form cannot automatically copy a returned string. Return a number
or do the string work in the caller.

## Decide what can leave

| What the caller needs | What to do |
|---|---|
| A number such as `order.Count` | Read it inside the scope. The caller keeps the number. |
| A string built inside | F# `temporary { return text }` copies the result out. In C#, use the string overload of `Temporary.Run` with a supported callback. |
| The original list for a later step | Make it in storage that lasts through that step, or move the step inside the scope. |
| Control over capacity, several lifetimes or a copy of a larger result | [Supply an arena and choose what to copy out](run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout). |

F# can also use `use scope = Temporary.Open()`. Like C# `using`, it
performs **no automatic copy** on return. The checked F# builder accepts
unit, supported primitive values and strings. C# `Temporary.Run` also has
an overload that copies out a flat array of supported primitive elements. Each copy
lives in the caller's storage. Keeping a new string on the heap every
round can still grow memory.

Finish work synchronously on the thread or fiber that opened the scope.
Do not leave references in a cache, an outer object, a queued callback
or another thread. Only the explicitly scoped work is reclaimed. `Main`
does not reset between iterations.

## What if a task or fiber needs the data?

Start the worker **outside** the scope. Pass it a value such as an order
number or data that will stay live for the whole job. Inside the worker,
use a synchronous helper like `CountDishes` and let it close its scope
before the next wait. Each worker can do this independently.

The native checker refuses `Task.Run` and `Fiber.Spawn` inside the scope
with `ZERO036`, even for a delegate created earlier. Closing the scope
does not wait for child work. A [fiber](../concurrency/use-fibers.html)
has its own allocator, but passing a list to it does not copy the list
or extend its lifetime.

## Keep an order across a wait

A request can suspend while it still needs the list. Prepare one
`Temporary.AsyncHandler` for each request that can run at the same time.
The handler opens an arena before calling your function. Each step
resumes with that arena. Other requests run with their own allocators.

<!-- sample: sdk/test/fixtures/cstemporaryasync/Program.cs async-order -->
```csharp
static async Task<int> CountAsync(int dish)
{
    var order = new List<int> { dish };
    await Task.Yield();
    order.Add(dish);
    return order.Count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporaryasync/Program.fs async-order -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary_async"
let countAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    do! Task.Yield()
    order.Add(dish)
    return order.Count
}
```

In C#, prepare `var count = new Temporary.AsyncHandler(CountAsync);`
**before the loop**. In the loop, use `int n = await count.RunAsync(dish);`.
In F#, use `let count = Temporary.AsyncHandler(fun dish -> countAsync dish)`
and `let! n = count.RunAsync(dish)` inside a `task` expression.

Consume the returned `ValueTask<int>` once on the owning thread before
reusing the handler. The signal belongs to the handler. The list and the
task the function returns belong to the round. After the last step
returns, Zero preserves the integer or copies a supported exception to
the handler's storage, releases the arena and signals the caller.

This experiment supports integer inputs and results, local lists of
integers, `Task.Yield()`, `Temporary.Delay` and gates made with a static,
read-only `TaskCompletionSource<int>`. Prepare the handler with a direct
static method or a noncapturing F# task function. The native SDK checks
the compiled steps and rejects unrecognized calls, detached tasks,
threads and fibers. Use a native target with fibers.

### Wait for a timer

Inside the handler above, replace the yield with
`await Temporary.Delay(10);` in C# or `do! Temporary.Delay(10)` in F#.
The list stays live until the handler finishes. The same wait works in
a registered child.

`Temporary.Delay` describes a duration in milliseconds. Each await starts
a fresh timer. Discarding the value schedules nothing. Zero milliseconds
completes immediately. Negative durations, including `-1`, are rejected.
Canceling the request waits for the timer and the rest of the handler to
finish before releasing storage. Choose a short delay when cancellation
needs to be responsive.

`Task.Delay` starts immediately, so ignoring its task could leave a timer
pointing into a closed arena. The native checker still refuses `Task.Delay`
and manual callback registration inside handlers.

### Read a buffered HTTP response

If you only need a status code or a body length, reuse an `HttpClient`
from `ZeroCSharp.Http` and let each round reclaim its response. Create
the client before the first round and dispose it after the last one.
The client's connection pool and cookie storage survive between rounds.

- Inside `Temporary.Open()`, call `client.Get(url)` and read
  `response.StatusCode` or `response.IsSuccessStatusCode` before leaving
  the scope. You can also take the length of `GetString(url)` or
  `GetByteArray(url)`. Returning the response or keeping it in a field
  fails the lifetime check.
- In a `Temporary.AsyncHandler`, keep the client in a static read-only
  field or an immutable F# module binding. Await the call directly with
  `var response = await Client.GetAsync(Url);` in C# or
  `let! (response: HttpResponseMessage) = client.GetAsync(url)` in F#.
  The checker also recognizes directly awaited `GetStringAsync` and
  `GetByteArrayAsync`. Return an integer from the handler.

The SDK checks that the handler waits for the request before the round
ends. Saving the task to await later, polling its awaiter or dropping
the task fails with `ZERO036`. For streaming, use a separate scope that
stays open until you have finished reading and disposed the stream.

### Wait for every child

Prepare `new Temporary.AsyncHandler(Parent, Child)`. The parent receives
a `Temporary.Group` and the integer input. Each `group.Run(id)` starts
the child function with its own arena, an integer and a cancellation
token. The parent can await its `Task<int>` inside the group. The
operations interleave on one scheduler thread.

```text
Parent    open --- Run(1) --- Run(2) --- return --- join ----- close
Child 1            open --- wait -------------------- close
Child 2                       open --- close
Caller    start --------------------------------------------- result
```

Returning or throwing seals the group. Even an ignored child task must
finish before the parent closes. A fault requests cancellation of the
other children. A fault takes precedence over cancellation. Cancellation
before entry skips the round. Once work has started, cancellation waits
for the handler and its children. A child that never finishes can hold
the group open indefinitely.

### Await requests in an F# loop

Prepare the handler outside the loop. In a native F# executable the SDK
can give each iteration its own temporary storage. This covers the
continuation closures F# creates in the caller before the handler result
arrives. The task builder waits directly on the reusable signal.

<!-- sample: sdk/test/fixtures/fstemporaryasync/Program.fs request-loop -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary_async"
let sumOrders (handler: Temporary.AsyncHandler) count = task {
    let mutable total = 0
    for i in 1 .. count do
        let! n = handler.RunAsync(i)
        total <- total + n
    return total
}
```

This optimization applies to verified integer `for` and `while` loops in
the native entry assembly with reflection disabled. Keep the handler
and scalar counters in local variables. Integer arithmetic such as
`total <- total + n % 2` can stay inside the loop.

If an iteration saves a list in an outer collection, its storage must
survive the iteration. The SDK leaves that loop alone. It reports
`ZERO037` when it recognizes a request loop that will use ordinary caller
storage, including in a native library. The caller's continuations can
then accumulate even when every request finishes. Use
`dotnet build -warnaserror:ZERO037` to fail the build on this warning.
Indirect calls can hide a request from the checker.

### Measure reuse after warm-up

With normal pooling, the process can retain four first blocks for async
work. One F# iteration, its request and two children can each use one.
Synchronous scopes use only the first slot. More concurrent work can
create additional arenas, which are destroyed when the pool is full.
Larger requests can allocate additional blocks. Guard pages and debug
checks disable reuse.

On native builds, compare `Temporary.AsyncHandler.ArenasCreated` across batches to see
whether async rounds still create arenas. Check `RetainedCapacity`
when the pool is idle. Both counters cover the process. After draining
the requests, each handler should report zero `Outstanding` and zero
`LiveCapacity`. Compare `PeakUsed` and `PeakCapacity` for fixed inputs.
Measure
`GC.GetTotalAllocatedBytes()` separately for allocations outside arenas.

The pooled tests measure C# `await` and F# `let!` across two batches of
10,000 requests each, including the caller. Both reuse a prepared handler.
Creating handlers or tasks outside the loop's temporary storage, retaining
exceptions and holding disposable resources can still grow memory.
Measure the actual request loop before relying on bounded memory.

## When the SDK refuses a scope

The native Zero SDK checks compiled code during the build. It follows
simple operations and direct local helpers. It requires no proof attributes.

| Error | Example | Change |
|---|---|---|
| `ZERO035` | A helper saves the list in a static field, or the caller reads the list after disposal. | Keep the list local and save the count instead. |
| `ZERO036` | The checker cannot establish what a call does. Even `Console.WriteLine(order.Count)` inside the scope can fail because the call could allocate and retain an object. | Return the count and print it outside. For more complex work, review the lifetime in an [explicit object scope](run-dotnet-code-in-an-arena.html#what-must-not-outlive-the-scope). |

The second error means the lifetime is unresolved. The SDK handles
straight-line code. A branch inside a scope can cause ZERO036 even when
a separate `NoEscape` proof succeeds. A manual arena makes
you responsible for checking every use, including on the first call when
a helper may populate a cache. [Measure the loop](test-memory-usage.html)
and [check for stale references](catch-arena-mistakes.html).

## Which build runs which check?

- **Native Zero SDK** checks these temporary scopes automatically.
  [Ownership and borrowing](check-ownership.html) are separate checks.
  Moving a reference never extends its lifetime.
- **.NET target** uses the GC. `Temporary.Open()` does not redirect
  allocations, and disposing the scope does nothing. Run a native build
  to check the lifetime.
- **Direct native bflat builds** bypass the SDK pass. Opening a scope
  there still requires the [manual safety rules](../../concepts/safety-rules.html).
  Use the SDK for the checked examples above.
