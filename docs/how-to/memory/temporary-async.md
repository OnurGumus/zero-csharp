---
title: Keep temporary objects across an await
index: 2
---

# Keep temporary objects across an await

A café takes an order, waits for a second item and adds it to the same
list. A [synchronous temporary scope](temporary-scopes.html) must close
before a wait. How can we keep the list alive until the order is complete?

Use `Temporary.AsyncHandler` for this small, experimental set of async
operations. You'll need a [Zero SDK project](../../get-started/install-with-dotnet.html)
using 0.27.0 or later and a native target with [fibers](../concurrency/use-fibers.html).
If all the work on the list can happen after the wait, open an ordinary
temporary scope in a helper after the wait instead.

## Count one order in two steps

Dishes have numeric IDs. Each customer orders two portions
of the same dish. Add one portion, pause with `Task.Yield()`, then
add the other. The pause lets us test that the list survives a wait.

**You write `CountAsync`** (`countAsync` in F#). It's the function that
does the work for one order. Zero supplies `Temporary.AsyncHandler`.
You give it your function once, then call its `RunAsync` method for each
order. Replace `Program.cs` or `Program.fs` with the program below and run
`dotnet run`.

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

<div class="lang-text" data-lang="csharp">

Read from `Main`. In `new Temporary.AsyncHandler(CountAsync)`, the name
without parentheses passes the method itself. The constructor expects
a `Func<int, Task<int>>` — a function taking an integer and returning a
task whose result is an integer. That explains the signature
`static async Task<int> CountAsync(int dish)`. Calling `CountAsync(7)`
directly would skip the handler's temporary storage.

</div>

<div class="lang-text" data-lang="fsharp">

Read from `(run ()).Wait()`. Inside `run`, the function
`fun dish -> countAsync dish` tells the handler which work to run.
It takes a dish number and returns a task whose result is an integer.
Calling `countAsync 7` directly would skip the handler's temporary storage.

</div>

```text
Caller            Handler calls your function         Back in the caller
RunAsync(7)       [7] -> yield -> [7, 7] -> 2         total = 2
RunAsync(8)       [8] -> yield -> [8, 8] -> 2         total = 4
```

The program prints **4**. The function returns a `Task<int>`. The
handler keeps the list and that task alive through the wait, saves
the integer result, releases the order's storage and completes the
`ValueTask<int>` that the caller awaits. It copies a supported exception
out if the function fails.

Await each result **once**, on the owning thread, before reusing the
handler. For two simultaneous orders, prepare two handlers. The checked
subset includes integer inputs and results, local lists of integers,
`Task.Yield()` and static read-only `TaskCompletionSource<int>` gates.
Use a direct static method or a noncapturing F# task function. The SDK
rejects unknown calls, including `Task.Delay`, detached tasks, threads and fibers.

## Save an order and print the ticket

Suppose the till keeps getting orders like `apple, 3`. The kitchen needs
a file containing `APPLE x 3`. The cashier wants a confirmation **after**
the write finishes. The same label has to survive the wait.

Use a native SDK build that includes checked async file calls. SDK 0.27.0
rejects these calls with `ZERO036`. Run this example in an empty directory
because it replaces `order.txt` and `ticket.txt`.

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

Open `ticket.txt` and compare it with the confirmation.

```text
ticket.txt    APPLE x 3
Console       Sent order 7: APPLE x 3
```

Replace `"  apple, 3 "` with `"apple"` and run again. With no comma,
`Split` gives one field. The handler returns `0`, the caller prints
`Expected an item and a quantity.` and the previous ticket stays on disk.

The handler owns the text it reads, the split array and the label until
it finishes. Only the integer reaches the caller. Reuse the handler for
the next order. The [same string and console operations](temporary-scopes.html#process-text-inside-a-scope)
work here as in a synchronous scope.

Await each file operation directly. The I/O thread may still need the
buffer until the operation finishes. Dropping the task, polling it or
saving it to await later gives `ZERO036`. In F#, use `let!` for reads and
`do!` for writes.

| What you need | Calls the handler can await |
|---|---|
| Read a whole file | `File.ReadAllTextAsync`, `File.ReadAllBytesAsync` |
| Replace a file | `File.WriteAllTextAsync`, `File.WriteAllBytesAsync` with a byte array |
| Add text to the end | `File.AppendAllTextAsync` |

Canceling the handler waits for its work to finish. A write can still
reach disk even if the caller receives a cancellation error.
For streaming, see [Read and write files](../system/read-files-with-async.html#read-a-large-file-in-pieces).

## Wait for a timer

This example requires a build of Zero that includes `Temporary.Delay`.
SDK 0.27.0 users can run the counting example with `Task.Yield()`.

In the counting function above, replace the yield with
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

## Read a buffered HTTP response

This requires a build of the SDK and `ZeroCSharp.Http` that includes
checked HTTP calls. SDK 0.27.0 rejects them with `ZERO036`.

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

### Handle a request that fails

`Get` throws if there is no answer. To handle that yourself, use `TrySend` in
an ordinary temporary scope. It returns `false` instead, with the reason in
`error`. The request, the reply and its text are freed at the end of the
function. **This needs a build newer than SDK 0.27.0**, which stops with the
error `ZERO036` here. With 0.27.0,
[use an arena](../network/use-httpclient.html#use-an-arena):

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

The check follows both sides of the `if`, or every case of the `match`. It
knows these parts of the package: a new `HttpRequestMessage`, its headers, a
`StringContent` or `ByteArrayContent` as the body, and from the reply the
status and the text or bytes. Make the request inside the scope. The
check refuses one from outside, because it could keep something that is freed
here.

## Wait for every child

Suppose two cooks each prepare one portion. The order must stay open
until both cooks finish. You write two functions this time. The parent
starts both jobs, and the child returns the number of portions it made.
Zero passes a `Temporary.Group` to the parent and a cancellation token
to each child.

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

The program prints **2**. Each `group.Run(dish)` starts the child
function with its own temporary storage and returns a `Task<int>`.
Both jobs start before the parent waits for either result. They take
turns on one scheduler thread. The F# example reads `.Result` once at
the top level. Inside a task, use `let!` as in the first program.

```text
Parent    open --- start A --- start B --- await A --- await B --- return
Cook A               open --- yield --- return 1
Cook B                           open --- yield --- return 1
Caller    RunAsync(7) -------------------------------------------- 2
```

Returning or throwing seals the group. Even an ignored child task must
finish before the parent closes. A fault requests cancellation of the
other children. A fault takes precedence over cancellation. Cancellation
before entry skips the round. Once work has started, cancellation waits
for the handler and its children. A child that never finishes can hold
the group open indefinitely.

<a id="await-requests-in-an-f-loop"></a>

## What happens in the caller's loop?

In the [first program](#count-one-order-in-two-steps), the handler owns
the temporary storage for each order. The caller owns the handler and
the running total. Creating a new handler on every turn would itself
allocate outside the order. Keep it outside the loop in both languages.

<details class="lesson">
<summary>Why an F# loop can trigger ZERO037</summary>

F# can allocate a function for the work remaining after each `let!`.
That happens in the caller,
outside the handler. In the first program the native SDK can give each
iteration its own temporary storage for those functions.

The F# optimization applies to verified integer `for` and `while` loops in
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

</details>

## Measure reuse after warm-up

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
Measure `GC.GetTotalAllocatedBytes()` separately for allocations outside arenas.

The pooled tests measure C# `await` and F# `let!` across two batches of
10,000 requests each, including the caller. Both reuse a prepared handler.
Creating handlers or tasks outside the loop's temporary storage, retaining
exceptions and holding disposable resources can still grow memory.
Measure the actual request loop before relying on bounded memory.
