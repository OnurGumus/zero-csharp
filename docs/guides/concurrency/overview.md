---
title: Choose between async, fibers and threads
index: 1
---

# Choose between async, fibers and threads

Your program asks two servers for data, or has a large calculation to finish, and you want it to
be done sooner. This page helps you pick the right tool. The pages listed [at the
end](#guides-in-this-section) show how to use each one.

## Is the program waiting or calculating?

That one question decides which tool can help.

**Waiting** means that the program has nothing to do until something arrives: a reply from a
server, a timer, a line from another part of the program. While one piece of work waits, the same
thread can do another. So two waits of 30 milliseconds can overlap, and you have both results
after about 30 milliseconds, not 60. One thread is enough.

**Calculating** means that the processor is busy the whole time. Taking turns doesn't help then,
because each calculation still needs its full time on the processor. To finish sooner, you have to
use several processor cores at once, which means several threads.

```text
 waiting: one thread is enough        calculating: use more cores

 thread   ask A | ask B |             core 1   AAAAAAAAAAAA
 A          ~~~~~~~~~~~~ reply        core 2   BBBBBBBBBBBB
 B                ~~~~~~~~~~~ reply
          the two waits overlap       A and B run at the same moment
```

## Pick the tool

| What the program does | Use |
|---|---|
| Waits for replies, timers or files, and you like writing `await` | [`async` and `await`](use-async-and-await.html) |
| Waits inside a loop, such as a loop that serves one connection, or runs on a very small machine | [A fiber](use-fibers.html) for each loop |
| Calculates over many items, and each item is independent of the others | [`Parallel.For`](use-threads.html#run-a-loop-on-every-processor) |
| Runs a query over a large span or collection | [`AsParallel()`](use-threads.html#run-a-query-on-every-processor) |
| Makes one slow call that can't be awaited, such as a C function or one long calculation | [`Task.RunOnThread`](use-threads.html#run-a-blocking-call-on-another-thread) |
| Gets a result on a thread that a C library started | [`ThreadCompletionSource`](use-threads.html#complete-a-task-from-another-thread) |

If you know `async` and `await` from .NET and your program mostly waits, start with them.

## What a fiber is, and when to choose one

You may not have met the word **fiber** before. A fiber is a function that can stop in the middle,
let another function run, and later go on from the same place with the same local variables. That
is also what a thread does. The difference is who does the switching. The operating system
switches threads at any moment. The program itself switches fibers, and only at places where the
code waits. Many fibers share one thread, and one of them runs at a time.

An `async` method gives you the same thing with `await`. In fact, `async` methods run on fibers in
[zero mode](../../reference/glossary.html#zero-mode). So when would you write fibers yourself?

| | `async` method | Fiber |
|---|---|---|
| How a wait looks | `await Task.Delay(10)` | `Fiber.Sleep(10)`, an ordinary call |
| Functions that wait | must be `async`, and so must their callers | are ordinary functions |
| The same code compiles in an ordinary .NET project | yes | no, only with the Zero SDK |
| Memory while it waits | about a hundred bytes | a stack of its own, 256 KB on a desktop unless you ask for less |
| Code added to the program | the task code | less, which matters on a very small machine |

Choose `async` when you want code that also builds as ordinary .NET, when you use a library that
returns tasks, or when thousands of operations wait at once. Choose fibers when the work reads
best as a plain loop, or when the program must fit a machine such as a Commodore 64. You can use
both in one program.

<a id="what-net-code-becomes"></a>

## What is different from .NET

One difference causes most surprises, so learn it first. **Your code stays on one thread until you
ask for another.** There is no thread pool behind `await` or `Task.Run`:

- After an `await`, the method continues on the same thread.
- `Task.Run(work)` runs `work` on a new fiber, on the same thread. A long calculation inside it
  stops everything else on that thread.
- Only `Parallel.For`, `AsParallel()` and `Task.RunOnThread` start other threads.

This is good news for shared data. Methods on one thread switch only where they wait, so most code
needs no lock.

If you are porting .NET code, look up what each part becomes:

| .NET | In zero mode |
|---|---|
| `async`, `await`, `Task.WhenAll` | [The same](use-async-and-await.html), on one thread. |
| `Task.Run(work)` | Runs `work` on a new fiber, on the same thread. For another thread, use `Task.RunOnThread(work)`. |
| `new Thread(...)`, `ThreadPool.QueueUserWorkItem` | Not there. Use [`Task.RunOnThread`](use-threads.html#run-a-blocking-call-on-another-thread) for a call and [`Parallel.For`](use-threads.html#run-a-loop-on-every-processor) for a loop. |
| `Parallel.For(0, n, i => results[i] = F(i))` | The same. Another overload takes the data the loop needs, so that a `static` lambda can be used. |
| `Parallel.ForEach`, `Parallel.Invoke`, `ParallelOptions` | Supported for simple actions, with cancellation and a limit on the number of threads. |
| `AsParallel` over an `IEnumerable` | [`AsParallel()`](../../memory/collections/query-data.html) over a span. |
| `Interlocked`, `Volatile` | The same. All of .NET 11's `Interlocked` is there from SDK 0.22.0 on. |
| `lock`, `Monitor.Enter`, `Monitor.TryEnter`, `System.Threading.Lock` | [The same](protect-shared-data.html#lock-shared-data), between threads and between fibers. There is no `Monitor.Wait` or `Pulse`. |
| `SemaphoreSlim` | [The same API](protect-shared-data.html#guard-state-across-an-await), but only for tasks and fibers on one thread. |
| `System.Threading.Channels` | [Bounded and unbounded channels](use-channels.html), on one thread. |
| `CancellationToken` | [The same](cancel-work-and-set-timeouts.html). |
| Timers, `PeriodicTimer`, `TimeProvider` | [The same classes](use-timers.html). They fire on this thread, while it waits. |
| `[ThreadStatic]`, `AsyncLocal<T>` | [Both are there](keep-a-value-per-request.html). |
| An exception in an iteration of a parallel loop becomes an `AggregateException` | It ends the program, whichever thread it is on. A `try` with a `catch` inside the iteration handles it. |

## Check that a call really waits without blocking

A method name that ends in `Async` doesn't prove that other work can run during the call. For
example, [database calls](../packages/databases.html#use-the-async-methods) differ. PostgreSQL
lets other work run while it waits for the server. A SQLite call can block the thread, although
its name ends in `Async`. If the rest of your program stops during a call, move that call to
another thread with [`Task.RunOnThread`](use-threads.html#run-a-blocking-call-on-another-thread).

## Guides in this section

**Work that waits**

- [Use async and await](use-async-and-await.html): start two operations, wait for both, and handle
  an error in one of them.
- [Cancel work and set timeouts](cancel-work-and-set-timeouts.html): stop waiting for something
  that takes too long.
- [Run code on a timer](use-timers.html): do something every second or once after a delay, and
  test it without waiting.
- [Pass values between tasks or fibers](use-channels.html): let one part of the program produce
  values and another part use them.

**Work that needs more cores**

- [Run a loop on every processor](use-threads.html#run-a-loop-on-every-processor): finish a large calculation sooner.
- [Run a blocking call on another thread](use-threads.html#run-a-blocking-call-on-another-thread): keep the rest of the program
  running during one slow call.

**Shared data**

- [Protect shared data](protect-shared-data.html): stop two threads or two tasks from spoiling
  each other's updates.
- [Keep a value per request or per thread](keep-a-value-per-request.html): give each piece of work
  its own copy of a value.

**Fibers and memory**

- [Use fibers](use-fibers.html): write several plain loops that take turns on one thread.
- [Choose how much memory a fiber gets](use-fibers.html#choose-how-much-memory-a-fiber-gets): set the stack size, and fit fibers on
  a microcontroller or a Commodore 64.
- [Keep an async loop from using more memory](async-memory.html): see what each kind of wait
  allocates, for programs that run for a long time.
