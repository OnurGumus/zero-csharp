---
title: F# async, tasks and agents
index: 7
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
[Run a loop on every processor](../concurrency/run-in-parallel.html).

These functions work as in .NET: `Async.RunSynchronously`, `Start`, `StartImmediate`, `StartAsTask`, `StartChild`,
`Parallel`, `Sequential`, `Sleep`, `AwaitTask` and `FromContinuations`. A computation also passes its cancellation token
on to what it waits for.

## Write a task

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

This is worth remembering, because in ordinary code, outside these two builders, the `with` part never runs in a native
program. There you use [`Catch.result`](write-fsharp.html#exceptions-outside-async-and-task) instead.

The rest is as in .NET:

- `try ... finally` and `use` also run when the body raises an exception or is canceled.
- `Async.Catch` gives a `Choice`: the result or the exception.
- `RunSynchronously` raises the exception that the computation didn't catch. So does waiting for a child from
  `StartChild`.
- When one computation in `Async.Parallel` fails, the others are canceled, and `Parallel` raises the exception.

An agent is different: there is nobody to raise the exception to. If a message makes your agent fail and you don't
catch it there, the whole program ends with `Unhandled exception:` and the message. Put a `try ... with` inside the loop.

## Reuse a request handler in a task loop

This section is about memory, and matters for a server or another program that runs a `task` loop for a long time.

A native program has no garbage collector. Each `let!` makes a small object that holds the rest of the computation, and in
a loop those objects add up. For a `task` loop the library has a
[temporary async handler](../memory/temporary-async.html). It runs one request and then frees what the request made.

Make the handler once, before the loop, with `Temporary.AsyncHandler`, and wait for each request with
`let! n = handler.RunAsync(i)`. If the loop keeps only the handler and simple counters, the build can also free the objects
of the loop itself ([requests in an F# loop](../memory/temporary-async.html#await-requests-in-an-f-loop)). Otherwise it shows
warning `ZERO037`, which means that the loop's memory can grow although every request finishes.

For `async` and agents, see [Keep an agent's memory from growing](fsharp-long-running-agents.html).

## What differs from .NET

| | .NET | A native program |
|---|---|---|
| Where the code runs | On the threads of the thread pool | On one thread. Computations take turns where they wait |
| When started work runs | At once, on a pool thread | A `task` and `Async.StartImmediate` run at once, up to the first wait. `Async.Start`, `StartAsTask` and agents run when the program waits: in `RunSynchronously`, `PostAndReply`, `Task.Wait` or `Fiber.Run()` |
| When `main` returns | Work on the pool that is still waiting ends | The same |
| An exception that nothing catches, in a `task` or `StartAsTask` | The `Task` fails. `Async.AwaitTask` wraps the exception in an `AggregateException` | The `Task` fails. Waiting for it raises the exception itself, because there is no `AggregateException` |
| An exception that nothing catches, in `Async.Start`, `StartImmediate` or an agent | An agent has an `Error` event for it. From `Async.Start` it is raised on a pool thread | It ends the program. There is no `MailboxProcessor.Error` |
| An agent's loop in a project with `Optimize` set to false | Works | Write the type of the loop, as above: `let rec loop total : Async<unit> = ...`. Otherwise the compiler makes a generic closure, which a native program can't run. The default build is optimized and doesn't need this |
| WebAssembly | Works | Not there, because WebAssembly has no fibers |

A [fiber](../../concepts/glossary.html#fiber) is how the library lets code take turns: a function with a small stack of its
own, which can stop in the middle and go on later. Many fibers share one thread. C#'s `async` and `await` use the same
ones, so F# and C# code can wait for each other.
[Use async and await](../concurrency/use-async-and-await.html) covers timers, channels and cancellation, with F# tabs.

<a id="give-each-message-a-scope"></a>
<a id="async.inarena"></a>
<a id="mailboxprocessor.startscoped"></a>
<a id="rules-for-both"></a>

## An agent that runs for days

Each message leaves some memory behind. The library can give every message its own memory and free it afterwards.
[Keep an agent's memory from growing](fsharp-long-running-agents.html) shows how.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples are the SDK test project `sdk/test/fixtures/fsasync`, and its `expected.txt` has what it prints. `task`, `async`
and `MailboxProcessor` are in `fsharp/control/`.
