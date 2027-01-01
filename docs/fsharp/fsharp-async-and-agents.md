---
title: F# async, tasks and agents
index: 4
---

# F# async, tasks and agents

`async { }`, `task { }` and `MailboxProcessor` work in a native F# program, and you write them as you do in
.NET. This page shows each of them with its output, and how to catch errors. At the end is
[a table of what differs from .NET](#what-differs-from.net). If you know the F# side already, start there.

The main difference is where the code runs. A native program has no thread pool. All your `async` code, tasks
and agents take turns on one thread.

## Wait for several things at once

Suppose you need five replies from a server, and they take 10, 20, 30, 40 and 50 milliseconds. If you ask for one
after the other, you wait 150 milliseconds. If the requests don't depend on each other, you can ask for all
five at once, and then you wait only for the slowest.

In this example `Async.Sleep` stands in for the server. Each computation waits, and then returns the square of
its number:

<!-- sample: sdk/test/fixtures/fsasync/Program.fs async -->
```fsharp
let square (i: int) =
    async {
        do! Async.Sleep(i * 10)
        return i * i
    }
```

Calling `square 3` doesn't run anything yet. It only gives you a description of the work, as in .NET.
`Async.Parallel` combines five of them, and `Async.RunSynchronously` runs them and waits for all the results:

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

The results are in the order of the inputs. On a Mac this took about 52 milliseconds, and 160 with
`Async.Sequential` instead, which runs one after the other.

How can five things happen at once on one thread? They don't need the thread while they wait. Each `square` runs until
its `do!`, and then the next one gets the thread:

```text
time    square 1          square 5          RunSynchronously
 0 ms   starts, waits     starts, waits     lets them take turns
10 ms   returns 1
50 ms                     returns 25 -----> gives [| 1; 4; 9; 16; 25 |]
```

So this helps when the program is waiting. It doesn't make a calculation faster, because the calculations
still run one at a time. To use several processor cores, see
[Run a loop on every processor](../guides/concurrency/use-threads.html#run-a-loop-on-every-processor).

To transform the result of an asynchronous operation, use `Async.map`. When the next
step returns another computation, use `Async.bind`. `Async.result` wraps a value.
`Async.catch` returns `Ok` or `Error`, and `Async.catchWith` lets a handler supply a
fallback. Canceling the computation bypasses both handlers.

`Async.parallelLimit 4 jobs` runs up to four jobs at once and keeps their results
in input order. For jobs returning `unit`, use `Async.parallelDoLimit` or
`Async.sequentialDo`. `Async.StartTaskImmediate` passes the computation's token to
a function that starts a `Task` or `ValueTask` when the computation runs.

`Async.RunSynchronously(work, timeout = 500)` requests cancellation after 500 ms
and waits for cleanup before raising `TimeoutException`. An explicit cancelable token
takes precedence over this timeout. With `Async.StartChild(work, millisecondsTimeout = 500)`,
the clock starts when you wait for the child. A zero child timeout checks whether
the result is ready and leaves the child running.

Use `Async.Choice` to take the first `Some` and cancel the remaining computations.
If they all return `None`, the result is `None`. Inside `Async.InArena` or a
`StartScoped` handler, the remaining computations must finish before the arena
can close. A child waiting on a task that ignores cancellation can delay the
result until that task finishes.

`Async.StartChildAsTask` starts a child with the parent's cancellation token.
`Async.StartWithContinuations` invokes one callback for success, failure or
cancellation. If the success callback throws, the failure callback doesn't run.

`Async.OnCancel` registers a callback. Bind the registration with `use!` to remove
it when you leave the block. `Async.TryCancelled` runs its compensation if the
wrapped computation is canceled.

`Async.StartAsTask` and `Async.StartChildAsTask` take `taskCreationOptions`.
Use `None`, `RunContinuationsAsynchronously`, `AttachedToParent` or a combination
of the last two. The fiber dispatcher already queues continuations. It has no
executing parent task to attach to, so the flag is recorded in `CreationOptions`
without changing the parent's lifetime.

## Wait for an event

Create an `Event<int>()`, send a number with `Trigger` and give listeners its
`Publish` property. `Async.AwaitEvent` waits for one notification and removes
its subscription on completion or cancellation. A worker thread can trigger the
event. The waiting computation resumes on its own scheduler.

For repeated notifications use `Observable.subscribe` and dispose its result
when you finish. A callback can add or remove listeners. The change takes
effect on the next trigger.

`Event.map` and `Event.filter` stay attached to the source. When the listener
has a shorter lifetime, use `Observable.map` and `Observable.filter` so that
disposing the subscription also detaches it from the source.

## Write a task

`Task.map` transforms a result and `Task.bind` starts the next task with it.
`Task.catch` turns success and failure into `Ok` and `Error`. A canceled task
stays canceled. `ValueTask` has the same three functions. To limit the number
of tasks running at once, pass `Task.parallelLimit` a positive limit, a
cancellation token and a sequence of functions that start the tasks.
`Task.parallelLimit` skips the work if the token is already canceled. With a
limit of one or a single job, the factory receives the original token.
`Task.sequential` and `Task.sequentialDo` pass the token to each factory and
let the factory decide whether to stop.

`task { }` makes a .NET `Task`. Use it when you call a library method that returns a task, or when C# code
should call yours. Unlike `async`, a task starts as soon as you call the function:

<!-- sample: sdk/test/fixtures/fsasync/Program.fs task -->
```fsharp
open System.Threading.Tasks

let addLater (a: int) (b: int) =
    task {
        do! Task.Delay 10
        return a + b
    }
```

`printfn "addLater: %d" (addLater 2 3).Result` prints `addLater: 5`. `.Result` waits until the task is done.

Inside a task, `do!` waits, and `let!` waits and gives the result a name. Both accept a `Task`, a `Task<'T>`, a
`ValueTask`, an `Async`, `Task.Yield()` and the result of `ConfigureAwait`. A `let mutable` variable keeps its value
across a wait, as in .NET.

Handlers for .NET events work too, for example `timer.Elapsed.Add(fun _ -> ...)`.

## Pass messages to an agent

An agent is a piece of code with its own queue. Other code posts messages to it, and the agent takes them out one at a
time. Because only the agent touches its data, you need no lock.

This agent keeps a running total. `Add` changes the total. `Get` asks for it, and carries a channel for the answer:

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

The state of the agent is the parameter `total`. For each message, `loop` calls itself with the new total and waits
for the next message. `PostAndReply` posts a message and waits until the agent answers.

`Receive`, `TryReceive`, `Scan`, `PostAndReply` and `PostAndAsyncReply` are there, with timeouts. An agent that waits takes
about 1 KB of memory and no thread, so a program can have thousands.

### Let the agent run before the program ends

`Post` only puts the message in the queue. The agent gets the thread when the rest of your program waits for something.
If your program posts a message and then ends, the message is never handled. Here `PostAndReply` was the wait. Without a
reply to wait for, wait for something else before the end, such as `Async.RunSynchronously(Async.Sleep 1)`.

## Catch errors

Inside `async` and `task`, `try ... with` catches exceptions, whether they are raised before or after a wait:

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

If you run `safeFetch "zero"` and then `safeFetch ""` with `Async.RunSynchronously`, and print each result, you get:

```text
safeFetch: 4
failed: no name
safeFetch: -1
```

It works the same way in ordinary code, [outside these two builders](write-fsharp.html#exceptions-outside-async-and-task).

The rest is as in .NET:

- `try ... finally` and `use` also run when the body raises an exception or is canceled.
- `Async.Catch` gives a `Choice`: the result or the exception.
- `RunSynchronously` raises the exception that the computation didn't catch. So does waiting for a child from
  `StartChild`.
- When one computation in `Async.Parallel` fails, the others are canceled, and `Parallel` raises the exception.

An uncaught exception stops the agent and raises `MailboxProcessor.Error`.
To observe a failure even at startup, construct the agent, subscribe to `Error`
and then call `Start` or `StartImmediate`. The latter runs up to the first wait
before returning. Cancellation does not raise `Error`. To keep processing after a
bad message, catch the exception inside the loop.

Disposing an agent clears queued messages. Later calls to `Post` are ignored by
default. Set `isThrowExceptionAfterDisposed = true` on the constructor, `Start`
or `StartImmediate` to make those calls raise `ObjectDisposedException`.
Use a cancellation token to stop a body that is already running.

## Reuse a request handler in a task loop

This section is about memory, and matters for a server or another program that runs a `task` loop for a long time.

A native program has no garbage collector. Each `let!` makes a small object that holds the rest of the computation, and in
a loop those objects add up. For a `task` loop the library has a
[temporary async handler](../memory/temporary/temporary-async.html). It runs one request and then frees what the request made.

Make the handler once, before the loop, with `Temporary.AsyncHandler`, and wait for each request with
`let! n = handler.RunAsync(i)`. If the loop keeps only the handler and simple counters, the build can also free the objects
of the loop itself ([requests in an F# loop](../memory/temporary/temporary-async.html#await-requests-in-an-f-loop)). Otherwise it shows
warning `ZERO037`, which means that the loop's memory can grow although every request finishes.

For `async` and agents, see [further down](#keep-an-agents-memory-from-growing).

## What differs from .NET

| | .NET | A native program |
|---|---|---|
| Where the code runs | On the threads of the thread pool | On one thread. Computations take turns where they wait |
| When started work runs | At once, on a pool thread | A `task` and `Async.StartImmediate` run at once, up to the first wait. `Async.Start`, `StartAsTask` and agents started with `Start` run when the program waits: in `RunSynchronously`, `PostAndReply`, `Task.Wait` or `Fiber.Run()` |
| When `main` returns | Work on the pool that is still waiting ends | The same |
| An exception that nothing catches, in a `task` or `StartAsTask` | The `Task` fails. `Async.AwaitTask` wraps the exception in an `AggregateException` | The `Task` fails. Waiting for it raises the exception itself, because there is no `AggregateException` |
| An exception that nothing catches, in `Async.Start` or `Async.StartImmediate` | From `Async.Start` it is raised on a pool thread | It ends the program |
| An agent's loop in a project with `Optimize` set to false | Works | Write the type of the loop, as above: `let rec loop total : Async<unit> = ...`. Otherwise the compiler makes a generic closure, which a native program can't run. The default build is optimized and doesn't need this |
| WebAssembly | Works | Not there, because WebAssembly has no fibers |

A [fiber](../reference/glossary.html#fiber) is how the library lets code take turns: a function with a small stack of its
own, which can stop in the middle and go on later. Many fibers share one thread. C#'s `async` and `await` use the same
ones, so F# and C# code can wait for each other.
[Use async and await](../guides/concurrency/use-async-and-await.html) covers timers, channels and cancellation, with F# tabs.

<a id="give-each-message-a-scope"></a>
<a id="async.inarena"></a>
<a id="mailboxprocessor.startscoped"></a>
<a id="rules-for-both"></a>

## An agent that runs for days

Each message leaves some memory behind. The library can give every message its own memory and free it afterwards.
[Keep an agent's memory from growing](#keep-an-agents-memory-from-growing) shows how.

## Keep an agent's memory from growing

You have an F# agent, a `MailboxProcessor`, that handles messages for hours or days. For each message it makes a few
lists, strings and closures. In .NET the garbage collector frees them. A
[zero program](../reference/glossary.html#zero-mode) has none, so every message leaves some memory behind, and after a
million messages that is a lot.

The solution is to give each message its own memory, and free all of it when the message is done. The memory comes from an
[arena](../reference/glossary.html#arena), a block that can be emptied in one step.
[Free memory in F#](fsharp-memory.html) shows the idea for ordinary code. Here the difficulty is that a message may
wait in the middle, for a timer or a reply, while other code runs. The library has two functions that handle this:

| | What it does | What stays in memory per message |
|---|---|---|
| Your agent as it is | | About 3.1 KB in the example below |
| `Async.InArena(frame, computation)` | Runs one computation in the arena. You keep your own loop | About 1.1 KB, made by the loop |
| `MailboxProcessor.StartScoped(frame, handler)` | Makes the agent for you, and the library runs the loop | Nothing |

For a new agent that must run for long, use `StartScoped`. Use `Async.InArena` when you want to keep the loop you
have, or outside an agent.

<a id="fsharp-long-running-agents-mailboxprocessor.startscoped"></a>

### Let the library run the loop

You give `StartScoped` an arena and a function that handles one message. There is no loop and no `Receive` in your code:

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

`perMessage` is an arena made once: `let perMessage = Arena.Create(4096un, "message")`. For each message the library does
this:

```text
 a message arrives
   the message's memory opens in perMessage
     your function runs: lists, closures, strings   -> perMessage
     it waits: other code runs, the memory stays
     it goes on                                     -> perMessage
   your function is done: that memory is freed
 the next message uses the same memory
```

The agent's state can't be a parameter of a loop now, because there is no loop of yours. It lives outside the function, here
in the ref cell `seen`. Keep only numbers and other values there. A list made while handling a message is freed with the
message.

The program that measures this sends a thousand messages. Each makes a list and waits once, and 0 bytes are left behind.

Two things can still make memory grow, because they are made outside the arena:

- **The messages.** The code that posts a message makes it. A number is copied into the queue and costs nothing. A union case
  such as `Add 5`, a record or a string is an object of 24 bytes or more, which stays. Mark the message type
  `[<Struct>]`, and it is copied like a number.
- **What waiting needs.** `Async.Sleep` makes a timer, and `PostAndReply` makes a message and a reply channel for each call.

To stop the agent, pass a cancellation token as the third argument and cancel it. If your function raises an exception
and doesn't catch it, the program ends.

<a id="fsharp-long-running-agents-async.inarena"></a>

### Keep your own loop

`Async.InArena` runs one computation in an arena, across its waits, and frees the memory when the computation ends. In an agent,
use it for the work of each message. This agent answers three kinds of message:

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

For `Work`, the computation is `handle n`. Its list and closures are in `perMessage`, and only the number `part` comes out.
For `Describe`, the result is a string, which is copied out.

The rule for the result is the one of `arena { }`: a number, a struct of numbers or a string. Anything else doesn't
compile.

Why does about 1.1 KB per message still remain? It comes from the loop, not from the work. `Receive` and each `let!` of the
loop make small objects outside the arena.

<a id="fsharp-long-running-agents-rules-for-both"></a>

### Rules you have to follow

The compiler can't see whether something made for a message is still used after the message. So both functions count as unsafe
calls, and the function that uses them needs a reason in `[<Safety "...">]`, as in the examples
([Mark unsafe calls in F#](fsharp-safety.html)). Before you write the reason, check two things.

**Nothing made for the message is stored outside.** That means in a ref cell, a collection or a mutable field that lives longer.

**A message you post from inside is taken before the memory is freed.** If you write `other.Post(Add 5)` while handling a
message, the object `Add 5` is in the arena. The other agent may read it later, when it is gone. You can do one of these:

- make the message type `[<Struct>]`, so that it is copied;
- wait for the reply before you finish;
- use `PostAndReply`, which makes its message outside the arena.

While you test, set `Arena.DebugChecks <- true` at the start of the program, before you make the agents. The program then stops if a message made in
an `arena { }` or `InArena` block is still in an agent's queue when the block ends.

### When something fails or is canceled

- If the computation in `InArena` raises an exception, its memory isn't freed, so that you can still read the exception. It is
  freed when you reset the arena.
- If it is canceled, the `finally` parts run first, and then the memory is freed.
- A string that you pass to `reply.Reply` is copied to where the asking code started, so it stays valid after the message.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples are the SDK test project `sdk/test/fixtures/fsasync`, and its `expected.txt` has what it prints. `task`, `async`
and `MailboxProcessor` are in `fsharp/control/`.

The examples and the measurements are the SDK test project `sdk/test/fixtures/fsmemory`. `Async.InArena` and `StartScoped`
are in `fsharp/control/`.
