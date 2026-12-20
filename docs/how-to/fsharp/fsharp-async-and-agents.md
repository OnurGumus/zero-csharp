---
title: F# async, tasks and agents
index: 2
---

# F# async, tasks and agents

You need five replies. They take 10, 20, 30, 40 and 50 milliseconds.
Should you have to wait 150 milliseconds? Only if each request depends on
the previous answer. For independent requests, you can start all five
and wait for the slowest one.

This example uses `Async.Sleep` to stand in for a reply. The square of
each request number lets you tell which answer came from which request.
Calling `square` prepares the work. The next block starts it.

<!-- sample: sdk/test/fixtures/fsasync/Program.fs async -->
```fsharp
let square (i: int) =
    async {
        do! Async.Sleep(i * 10)
        return i * i
    }
```

Five of them run side by side:

<!-- sample: sdk/test/fixtures/fsasync/Program.fs async-run -->
```fsharp
let squares =
    Async.Parallel [ for i in 1..5 -> square i ]
    |> Async.RunSynchronously
printfn "parallel: %s" (String.concat "," (Array.map string squares))
```

```text
parallel: 1,4,9,16,25
```

The waits overlap. Allow about 50 ms for the slowest timer plus the time
to run the code. The result array keeps the input order. Squaring the
numbers still runs on one thread. The saving comes from overlapping waits.

What differs is what runs them. In .NET, `task { }`, `async { }` and agents run on the thread
pool: a computation that waits gives its thread back, and goes on later on whichever pool thread
is free. Zero mode has no thread pool. Here they run on the library's [fibers](../../concepts/glossary.html#fiber) and tasks, the
same ones C#'s `async` and `await` use ([Use async and await](../concurrency/use-async-and-await.html)):
every computation takes turns on one thread, where it waits. A fiber is a function with a small
stack of its own; many share one system thread.

```text
time    square 1          square 5          RunSynchronously
 0 ms   starts, waits     starts, waits     runs the fibers until all are done
10 ms   returns 1
50 ms                     returns 25 -----> gives [| 1; 4; 9; 16; 25 |]
```

The rest of this page goes through tasks, async computations, agents and errors, then
[what differs from .NET](#what-differs-from.net), and ends with how an agent that runs for days
frees what each message made.

## Write a task

A `task` starts at once and gives a `Task`:

<!-- sample: sdk/test/fixtures/fsasync/Program.fs task -->
```fsharp
open System.Threading.Tasks

let addLater (a: int) (b: int) =
    task {
        do! Task.Delay 10
        return a + b
    }
```

`printfn "addLater: %d" (addLater 2 3).Result` prints `addLater: 5`.

- `let!` and `do!` wait for a `Task`, a `Task<'T>`, an `Async`, a `ValueTask` (a channel's
  `Writer.WriteAsync`), `Task.Yield()` or what `ConfigureAwait` returns.
- `let mutable` values work across a wait, as in .NET: the compiler keeps a value that a later step
  uses in a ref cell.
- .NET events work too: `timer.Elapsed.Add(fun _ -> ...)` subscribes, as in .NET.

### Reuse a request handler in a task loop

In a long-running native `task` loop, `let!` can create a continuation
in the caller before the request completes. Prepare a
[`Temporary.AsyncHandler`](../memory/temporary-scopes.html#keep-an-order-across-a-wait)
once and use `let! n = handler.RunAsync(i)`. The native SDK can reclaim
those continuations in [checked request loops](../memory/temporary-scopes.html#await-requests-in-an-f-loop).
Keep the handler and scalar counters local. A `ZERO037` warning means
the caller's storage can grow even if every request finishes.

## Run async computations

An `async` computation runs when it's started, as `square` above does under `Async.Parallel`, and
passes its cancellation token on to what it waits for. These work as in .NET:

- `Async.RunSynchronously`, `Start`, `StartImmediate`, `StartAsTask` and `StartChild`
- `Async.Parallel` and `Sequential`
- `Async.Sleep`, `AwaitTask` and `FromContinuations`
- cancellation

## Pass messages to an agent

A `MailboxProcessor` takes the messages posted to it one at a time. `Receive`, `TryReceive`,
`Scan`, `PostAndReply` and `PostAndAsyncReply` work, with timeouts:

<!-- sample: sdk/test/fixtures/fsasync/Program.fs mailbox -->
```fsharp
type Msg =
    | Add of int
    | Get of AsyncReplyChannel<int>

let counter =
    MailboxProcessor.Start(fun inbox ->
        let rec loop total : Async<unit> =
            async {
                let! msg = inbox.Receive()
                match msg with
                | Add n -> return! loop (total + n)
                | Get reply ->
                    reply.Reply total
                    return! loop total
            }
        loop 0)

for i in 1..100 do
    counter.Post(Add i)
printfn "counter: %d" (counter.PostAndReply Get)
```

```text
counter: 5050
```

An agent waiting for a message takes about 1 KB (the agent, its closures and what waits), not a
thread or a fiber, so a program can have thousands.

## Catch errors

`try ... with` catches what's thrown inside, before or after a wait:

<!-- sample: sdk/test/fixtures/fsasync/Program.fs async-errors -->
```fsharp
let fetch (name: string) =
    async {
        do! Async.Sleep 5
        if name = "" then failwith "no name"
        return name.Length
    }

let safeFetch name =
    async {
        try
            return! fetch name
        with e ->
            printfn "failed: %s" e.Message
            return -1
    }
```

Running `safeFetch "zero"` and then `safeFetch ""` with `Async.RunSynchronously`, and printing each
result, gives:

```text
safeFetch: 4
failed: no name
safeFetch: -1
```

This matters because outside `async` and `task`, the `with` part of `try ... with` never runs in
zero mode ([Exceptions outside async and task](write-fsharp.html#exceptions-outside-async-and-task)).
Inside them it does: the builders run each piece under `Catch.Run`, which runs a function and gives
back what it threw ([Recover from errors](../errors/recover-from-errors.html)).

- `try ... finally` and `use` run when the body throws or is canceled, too.
- `Async.Catch` gives a `Choice`.
- `RunSynchronously` throws what the computation didn't catch, and so does awaiting a child from
  `StartChild`.
- When one of `Parallel`'s computations throws, the others are canceled and `Parallel` throws it.

## What differs from .NET

| | .NET | Here |
|---|---|---|
| Where it runs | The thread pool | One thread. Computations take turns where they wait |
| When started work runs | At once, on a pool thread | When the program waits: `RunSynchronously`, `PostAndReply`, `Task.Wait` or `Fiber.Run()` |
| When `Main` returns | Thread pool work still waiting ends | The same: what's still waiting ends |
| An exception nothing catches, in a `task` or a `StartAsTask` computation | Faults the `Task`; `Async.AwaitTask` wraps it in an `AggregateException` | Faults the `Task`, and awaiting it throws the exception itself: zero mode has no `AggregateException` |
| An exception nothing catches, in `Async.Start`, `StartImmediate` or an agent | An agent's goes to its `Error` event; one in `Async.Start` is rethrown on a pool thread | Ends the program. There's no `MailboxProcessor.Error`: catch inside the agent's loop |
| An agent's loop built with `Optimize` false | Works | Give the loop its type (`let rec loop n : Async<unit> = ...`). Without optimizing, the compiler makes a loop that only ever calls itself a generic closure, which zero mode can't run. The default build is optimized and doesn't need it |
| WebAssembly | Works | Not there: WebAssembly has no fibers |

## Give each message a scope

Without a garbage collector, every list, closure and string a computation makes stays allocated. A
program that runs and ends can ignore that. An agent that runs for days can't: each message leaves
its garbage behind for good.

An [object scope](../../concepts/glossary.html#object-scope) of an
[arena](../../concepts/glossary.html#arena) frees what was made inside it at once
([Free F# values with an arena scope](write-fsharp.html#free-f-values-with-an-arena-scope)). Two
calls carry that across waits:

| Call | What it does | Left behind per message |
|---|---|---|
| `Async.InArena(frame, computation)` | Runs one computation in a scope of `frame`, across its waits | The agent's own loop: about 1.1 KB instead of 3.1 KB |
| `MailboxProcessor.StartScoped(frame, handler)` | An agent whose loop is the library's, with a scope of `frame` per message | Nothing on the agent's side |

```text
 message arrives
   scope of frame opens
     handler runs: lists, closures, strings   -> into frame
     do! Async.Sleep 1                        the scope stays open
     more work                                -> into frame
   scope closes: everything above is freed
 next message
```

### Async.InArena

`Async.InArena(frame, computation)` runs an `async` computation inside an object scope of `frame`:
each piece of it, from a wait to the next, allocates in `frame`, whatever else runs in between, and
the scope is freed when it ends. A C# async method also keeps the allocator across waits, but its
caller manages the scope. In an F# agent `Async.InArena` gives each message a scope of its own:

<!-- sample: sdk/test/fixtures/fsmemory/Program.fs agent-arena -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
type Job =
    | Work of int
    | Describe of int * AsyncReplyChannel<string>
    | Total of AsyncReplyChannel<int>

let perMessage = Arena.Create(4096un, "message")

// What one message needs: a list, a wait, a sum.
let handle (n: int) =
    async {
        let squares = [ for i in 1 .. n -> i * i ]
        do! Async.Sleep 1
        return List.sum squares % 1000
    }

// Each message's work runs in its own scope of perMessage, across its waits,
// and is freed when the message is done.
[<Safety "a message's values stay in its scope; the agent keeps an int">]
let startWorker () =
    MailboxProcessor.Start(fun inbox ->
        let rec loop (total: int) : Async<unit> =
            async {
                let! job = inbox.Receive()
                match job with
                | Work n ->
                    let! part = Async.InArena(perMessage, handle n)
                    return! loop (total + part)
                | Describe(n, reply) ->
                    let numbers = async {
                        do! Async.Sleep 1
                        let parts = [ for i in 1 .. n -> string i ]
                        return String.concat "," parts }
                    let! text = Async.InArena(perMessage, numbers)
                    reply.Reply text
                    return! loop total
                | Total reply ->
                    reply.Reply total
                    return! loop total
            }
        loop 0)
```

The result follows `arena { }`'s rule: a number, a struct of numbers or a string (copied out).

Here an agent left 1.1 KB behind per message instead of 3.1 KB: the list and its closures went into
the arena, and what's left is the agent's own work for each message, `Receive` and the loop. There's
no garbage collector, so an agent written this way still grows by that much per message, as any
`async` code does at each `let!`. For one that runs for long, use `StartScoped` (below).

Details:

- Some things are made outside the arena on purpose, because they can outlive the message: the
  objects behind each wait, the timer behind `Sleep`, an agent's queue nodes, and the message and
  reply channel `PostAndReply` makes.
- A string reply is copied to where the waiting computation started.
- After a throw nothing is freed, so the exception stays readable until the arena is reset.
- Cancellation runs the `finally` parts, then frees the scope.

### MailboxProcessor.StartScoped

`MailboxProcessor.StartScoped(frame, handler)` makes an agent that leaves nothing behind per
message. The loop is the library's, made once. For each message it opens a scope of `frame` and
calls `handler` with the message there, so the computation it returns, and every closure for its
steps, is in the arena. It frees the scope when the handler is done, across its waits. Queue
nodes are reused, and so is what the loop waits on. State lives outside the handler:

<!-- sample: sdk/test/fixtures/fsmemory/Program.fs scoped-agent -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// The library runs this agent's loop: each message's handler gets a scope of
// perMessage, across its waits, and the loop makes nothing per message.
// State lives outside the handler.
let seen = ref 0

[<Safety "a message's values stay in its scope; only an int is kept">]
let startSummer () =
    MailboxProcessor<int>.StartScoped(perMessage, fun n ->
        async {
            let squares = [ for i in 1 .. n -> i * i ]
            do! Async.SwitchToThreadPool() // a wait inside the scope
            seen.Value <- seen.Value + List.sum squares % 1000
        })
```

A thousand messages, each making a list and waiting once, leave 0 bytes behind. That's the agent's
side. Two other costs remain:

- **The message itself** is made by whoever posts it, usually outside any arena. A number or a
  `[<Struct>]` union is copied into the queue and costs nothing. An ordinary union case such as
  `Add 5`, a record or a string is an object, 24 bytes or more per message, never freed. Make
  message types `[<Struct>]` for an agent that runs for long.
- **What the handler makes outside the arena**: `Async.Sleep`'s timer, or the message and channel
  of a `PostAndReply`, which allocates per call.

A throw the handler doesn't catch ends the program, and canceling the agent's token stops it.

### Rules for both

`InArena` and `StartScoped` are unsafe to call, as `OpenObjectScope` is: the function that calls
them says why its use is correct with `[<Safety>]`
([Say why an unsafe call is safe](write-fsharp.html#say-why-an-unsafe-call-is-safe)). Besides the
usual rule of an object scope ([Ordinary objects in an arena](../../concepts/memory.html#ordinary-objects-in-an-arena)),
mind what you `Post` from inside the scope:

- A message made inside it, such as `Add 5`, is in the arena, so the agent must take it before the
  scope ends: wait for its reply inside the scope, or make the message outside.
- A `[<Struct>]` message is copied, and `PostAndReply` makes its message outside.
- With `Arena.DebugChecks` on, ending an `arena { }` or `InArena` scope stops the program if a
  message made inside it is still in an agent's queue.

## Where to go next

- [Use async and await](../concurrency/use-async-and-await.html) covers the tasks, timers,
  channels and cancellation underneath, with F# tabs.
- [Write a program in F#](write-fsharp.html) covers the rest of F# in zero mode.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The examples on this page are the SDK test projects `sdk/test/fixtures/fsasync` (task, async,
  agents, errors; its `expected.txt` has what it prints) and `sdk/test/fixtures/fsmemory` (the
  scoped agents).
- `task`, `async`, `MailboxProcessor`, `Async.InArena` and `StartScoped` are in `fsharp/control/`.
