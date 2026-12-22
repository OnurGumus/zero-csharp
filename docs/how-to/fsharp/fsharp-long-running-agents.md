---
title: Keep an agent's memory from growing
index: 5
---

# Keep an agent's memory from growing

You have an F# agent, a `MailboxProcessor`, that handles messages for hours or days. For each message it makes a few
lists, strings and closures. In .NET the garbage collector frees them. A
[zero program](../../concepts/glossary.html#zero-mode) has none, so every message leaves some memory behind, and after a
million messages that is a lot.

The solution is to give each message its own memory, and free all of it when the message is done. The memory comes from an
[arena](../../concepts/glossary.html#arena), a block that can be emptied in one step.
[Free memory in F#](fsharp-memory.html) shows the idea for ordinary code. Here the difficulty is that a message may
wait in the middle, for a timer or a reply, while other code runs. The library has two functions that handle this:

| | What it does | What stays in memory per message |
|---|---|---|
| Your agent as it is | | About 3.1 KB in the example below |
| `Async.InArena(frame, computation)` | Runs one computation in the arena. You keep your own loop | About 1.1 KB, made by the loop |
| `MailboxProcessor.StartScoped(frame, handler)` | Makes the agent for you, and the library runs the loop | Nothing |

For a new agent that must run for long, use `StartScoped`. Use `Async.InArena` when you want to keep the loop you
have, or outside an agent.

<a id="mailboxprocessor.startscoped"></a>

## Let the library run the loop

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

<a id="async.inarena"></a>

## Keep your own loop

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

<a id="rules-for-both"></a>

## Rules you have to follow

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

## When something fails or is canceled

- If the computation in `InArena` raises an exception, its memory isn't freed, so that you can still read the exception. It is
  freed when you reset the arena.
- If it is canceled, the `finally` parts run first, and then the memory is freed.
- A string that you pass to `reply.Reply` is copied to where the asking code started, so it stays valid after the message.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples and the measurements are the SDK test project `sdk/test/fixtures/fsmemory`. `Async.InArena` and `StartScoped`
are in `fsharp/control/`.
