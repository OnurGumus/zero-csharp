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

## Loop over one temporary array

Count the distinct digits in an array. For `[1, 2, 1, 0]` the result
is `3`. An input outside the range 0 through 9 ends the scan with `-1`.
Open one scope around the loop because every iteration needs the same
array of flags. Only the count or error code leaves the scope.

<!-- sample: sdk/test/fixtures/cstemporary/Program.cs temporary-loop -->
```csharp
static int CountDigits(int[] digits)
{
    using var scope = Temporary.Open();
    var seen = new bool[10];
    int count = 0;
    for (int i = 0; i < digits.Length; i++)
    {
        int digit = digits[i];
        if (digit < 0 || digit > 9) return -1;
        if (seen[digit]) continue;
        seen[digit] = true;
        count++;
    }
    return count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporary/Program.fs temporary-loop -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary"
let countDigits (digits: int[]) =
    use scope = Temporary.Open()
    let seen: bool[] = Array.zeroCreate 10
    let mutable count = 0
    let mutable i = 0
    while i < digits.Length && count >= 0 do
        let digit = digits.[i]
        if digit < 0 || digit > 9 then count <- -1
        elif not seen.[digit] then
            seen.[digit] <- true
            count <- count + 1
        i <- i + 1
    count
```

The scope closes even on an early return. If you allocate a new array on every
iteration instead, opening the scope outside the loop keeps **all** of
those arrays until the loop ends. Put the scope inside the loop when
each iteration can release its own work.

## Build a query and keep its length

Suppose a request needs a count in its query string. Build the dictionary,
the query and the URI inside the scope. The path and query `/a?n=2` have
six characters. The caller can use that length after the scope closes.

<!-- sample: sdk/test/fixtures/cstemporary/Program.cs temporary-builders -->
```csharp
static int RequestLength()
{
    using var scope = Temporary.Open();
    var counts = new Dictionary<string, int>();
    counts.Add("n", 1);
    counts["n"]++;
    if (!counts.TryGetValue("n", out int n)) return -1;
    var text = new StringBuilder().Append("n=").Append(n);
    var url = new UriBuilder("https", "example.org");
    url.Path = "/a";
    url.Query = text.ToString();
    return url.Uri.PathAndQuery.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporary/Program.fs temporary-builders -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary"
let requestLength () =
    use scope = Temporary.Open()
    let counts = Dictionary<string, int>()
    counts.Add("n", 1)
    counts.["n"] <- counts.["n"] + 1
    let mutable n = 0
    if not (counts.TryGetValue("n", &n)) then -1
    else
        let text = StringBuilder().Append("n=").Append(n)
        let url = UriBuilder("https", "example.org")
        url.Path <- "/a"
        url.Query <- text.ToString()
        url.Uri.PathAndQuery.Length
```

The synchronous checker recognizes these operations on objects made in
the scope.

- Use a `Dictionary` with string or primitive numeric, character or Boolean
  keys and the default comparer. You can add, update, look up and remove
  entries. For `TryGetValue`, pass a local as the output. Treat a reference
  read from the dictionary as temporary, even if you think it came from
  outside the scope.
- Chain `StringBuilder` calls with strings, characters and primitive values.
  The object overload of `Append` can run user code through `ToString()`,
  so the checker rejects it.
- Set `UriBuilder` properties and read `Uri` inside the scope. Reading
  `Uri` can cache a new object on the builder. Use a builder created in
  the scope for this step.

The checker rejects a mutation if the receiver might belong to the
caller. For example, putting an older builder in a new dictionary and
reading it back does not make the builder safe to grow in this scope.

## Use a lambda before closing the scope

The C# helper `SumPair` calls its callback twice and returns `16`. The
callback captures `cells`, so keeping it after disposal would also keep
a reference to the freed array. In the F# example the predicate captures
a threshold. `countAbove 4` returns `3` because the readings above four
are 6, 8 and 10.

<!-- sample: sdk/test/fixtures/cstemporary/Program.cs temporary-callback -->
```csharp
static int SumPair(Func<int, int> read) => read(0) + read(1);

static int ReadPair()
{
    using (Temporary.Open())
    {
        var cells = new int[2];
        cells[0] = 7;
        cells[1] = 9;
        return SumPair(i => cells[i]);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporary/Program.fs temporary-callback -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary"
let countAbove (limit: int) =
    use scope = Temporary.Open()
    let readings = Array.init 6 (fun i -> i * 2)
    let high = readings |> Array.filter (fun x -> x > limit)
    high.Length
```

In C#, use an explicit `using` block for this pattern. With a `using var`
declaration, C# can create the object holding the captures before
`Temporary.Open()`. Capturing a method parameter alongside the array can
also put both values in an older object. Assigning the temporary array to
that object can trigger `ZERO035`.

The synchronous checker follows local `Func` and `Action` delegates
and single-argument F# functions. It checks the function body even
when F# keeps it as a separate object. Supported array calls include
`Array.init`, `map`, `filter`, `where`, `iter`, `exists` and `forall`.
A callback can return an array to be used inside the scope. Storing
it in an older array, or saving one of its temporary elements outside
the scope, fails the lifetime check.

If the target comes from an unknown caller or a branch can choose
different functions, the checker reports `ZERO036`. Saving a new delegate
in a static field can trigger `ZERO035`, including when the compiler
caches a noncapturing lambda. Keep callbacks local to the round.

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
integers, `Task.Yield()` and gates made with a static, read-only
`TaskCompletionSource<int>`. Prepare the handler with a direct static
method or a noncapturing F# task function. The native SDK checks the
compiled steps and rejects unrecognized calls, including timers,
detached tasks, threads and fibers. Use a native target with fibers.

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

In a synchronous scope you can construct a `System.Uri` and return its
`Port`. Use strings such as `uri.Host` or the result of `GetComponents`
inside the scope. Even an older URI can produce a new string when you
read a property.

The checker also follows simple class constructors in the same assembly.
A new object can keep the URI in a field for the rest of the round.
If the constructor saves `this` in a static field, the object could
outlive the round. The same risk applies if it writes the URI into an
older object, even when it reaches that object through its own field.

| Error | Example | Change |
|---|---|---|
| `ZERO035` | A helper saves the list in a static field, or the caller reads the list after disposal. | Keep the list local and save the count instead. |
| `ZERO036` | The checker cannot establish what a call does. Even `Console.WriteLine(order.Count)` inside the scope can fail because the call could allocate and retain an object. | Return the count and print it outside. For more complex work, review the lifetime in an [explicit object scope](run-dotnet-code-in-an-arena.html#what-must-not-outlive-the-scope). |

The synchronous checker follows both sides of a branch and checks
loop iterations until the possible lifetimes stop changing. For example,
if a variable starts with an older array and receives a temporary array
at the end of the loop, saving it to a static field on the next iteration
can trigger `ZERO035`. The checker considers both paths even if the inputs
you normally use take only one of them.

`ZERO036` means the lifetime is unresolved. Nested exception handlers and
calls with unknown effects can still cause it. A manual arena makes you
responsible for checking every use, including on the first call when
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
