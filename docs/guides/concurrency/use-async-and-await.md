---
title: Use async and await
index: 2
---

# Use async and await

You want your program to go on with other work while it waits for a reply. You write this with
`async` and `await`, as in .NET. On this page you'll start two operations at the same time, wait
for both, and handle an error in one of them.

`async` and `await` help with **waiting**: for a server, a file or a timer. They don't make a
calculation faster, because everything here runs on one thread. For a calculation, see [Run a loop
on every processor](use-threads.html#run-a-loop-on-every-processor).

They work on every [target](../../reference/glossary.html#target) except WebAssembly, where a
method [can't stop and wait](#limits).

<a id="write-an-async-method"></a>

## Your first async method

This program asks for two pages. To keep the example small there is no real server: `Task.Delay`
waits for some milliseconds, as a slow reply would. The news takes 30 milliseconds and the weather
takes 10.

```csharp no-sample
using System;
using System.Threading.Tasks;

Task<string> news = Load("news", 30);
Task<string> weather = Load("weather", 10);
Console.WriteLine("both asked");

string newsPage = await news;
string weatherPage = await weather;
Console.WriteLine($"{newsPage}, {weatherPage}");

static async Task<string> Load(string name, int milliseconds)
{
    Console.WriteLine($"{name}: asked");
    await Task.Delay(milliseconds);
    Console.WriteLine($"{name}: answered");
    return $"{name} page";
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System
open System.Threading.Tasks

let load (name: string) (milliseconds: int) =
    task {
        printfn "%s: asked" name
        do! Task.Delay(milliseconds)
        printfn "%s: answered" name
        return name + " page"
    }

let main =
    task {
        let news = load "news" 30
        let weather = load "weather" 10
        printfn "both asked"

        let! newsPage = news
        let! weatherPage = weather
        printfn "%s, %s" newsPage weatherPage
    }

main.Wait()
```

It prints:

```text
news: asked
weather: asked
both asked
weather: answered
news: answered
news page, weather page
```

The weather was asked second but answered first. That shows that both waits ran at the same time.
Here is what happens, step by step:

1. Calling `Load` starts it at once. It runs like any other method until it reaches an `await` for
   something that isn't ready yet.
2. There `Load` stops, and the caller goes on. The caller gets a `Task<string>`. A **task** stands
   for a result that may arrive later.
3. So the second `Load` starts right away, and then `both asked` is printed. Two waits are running
   now.
4. `await news` stops the main program until that task has its result. In the meantime the thread
   is free, so each `Load` goes on when its own delay is over.

```text
 time    Load("news", 30)       Load("weather", 10)     main program
  0 ms   prints asked, waits ------------------------>  goes on
  0 ms                          prints asked, waits ->  prints both asked,
                                                        waits for the news
 10 ms                          prints answered
 30 ms   prints answered ---------------------------->  prints both pages
```

The whole program takes about 30 milliseconds. If you write `await Load("news", 30)` on the first
line instead, the second request starts only after the first one has finished, and the two waits
add up to 40. So start both first, and then wait.

<div class="lang-text" data-lang="fsharp">

In F#, `task { }` makes the async code, `do!` waits, and `let!` waits and gives the result a name.
`main.Wait()` keeps the program running until the main task is done.

</div>

## Wait for several tasks

`Task.WhenAll` waits until all the tasks you give it are done. It gives you their results in the
order in which you passed the tasks, not in the order in which they finished:

```csharp no-sample
string[] pages = await Task.WhenAll(
    Load("news", 30), Load("weather", 10));
Console.WriteLine($"{pages[0]}, {pages[1]}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let! (pages: string[]) =
    Task.WhenAll(load "news" 30, load "weather" 10)
printfn "%s, %s" pages[0] pages[1]
```

This prints `news page, weather page`, although the weather was ready first.

<div class="lang-text" data-lang="fsharp">

Keep the type `string[]` in the `let!` line. Without it the compiler can't choose between the
forms of `WhenAll`, and stops with error `FS0041`.

</div>

<a id="free-what-the-tasks-leave-behind"></a>

### Free what the tasks leave behind

The programs above load two pages and end, so they need nothing more. A program that does this again
and again grows, because Zero has no garbage collector. Each task, the variables of each method that
waits, and each page stay in memory until the program ends. Loading these two pages once leaves about
900 bytes in C#, and about 1,600 in F#.

If you only need a number, such as the total length of both replies, use
[a temporary group](async-memory.html#read-two-pages). The SDK checks both reads
and frees the pages after the request.

To return the combined text as a string, load both pages in a function that opens an
[object scope](../../reference/glossary.html#object-scope). While it is open, all new objects go into an
[arena](../../reference/glossary.html#arena), a block of memory that the caller made before. When it
closes, they are freed, and the next call uses the same memory:

```csharp no-sample
static string LoadBoth(Arena work)
{
    Arena.ObjectScope scope;
    // SAFETY: both tasks end in the block; only a copy leaves it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        Task<string> news = Load("news", 30);
        Task<string> weather = Load("weather", 10);
        Task.WhenAll(news, weather).Wait();
        return scope.CopyOut($"{news.Result}, {weather.Result}");
    }   // the tasks and the pages are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
[<Safety "both tasks end in the scope; only a copy leaves it">]
let loadBoth (work: Arena) =
    arena work {
        let news = load "news" 30
        let weather = load "weather" 10
        Task.WhenAll(news, weather).Wait()
        return news.Result + ", " + weather.Result
    }   // the tasks and the pages are freed here
```

Make the arena once, and call the function as often as you like:

```csharp no-sample
Arena work = Arena.Create(16 * 1024);
for (int i = 0; i < 3; i++)
    Console.WriteLine(LoadBoth(work));     // news page, weather page
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let work = Arena.Create(16un * 1024un)
for i in 1 .. 3 do
    Console.WriteLine(loadBoth work)     // news page, weather page
```

Now only the copied text stays, 68 bytes per call. If you print it inside the scope instead of
returning it, nothing stays.

- **It waits with `Wait()`, not with `await`**, because a scope can't stay open across an `await`. The
  other async methods still run in the meantime.
- **Both tasks must be done before the scope closes.** `WhenAll` makes sure of that, even if one of
  them fails.
- **If a task can fail, catch the error inside the scope**, with `try` and `catch` around
  `Task.WhenAll(news, weather).Wait()`. Then the exception is freed with the rest.
  [Wait inside an object scope](async-memory.html#wait-inside-an-object-scope) shows it in F# too.
- **Calls that use the same arena must run one after another.** If two calls overlap, the first to end
  frees memory that the other still needs, and the program crashes. Give each task, fiber or thread
  that calls the function [an arena of its own](async-memory.html#wait-inside-an-object-scope).

SDK 0.27.0 refuses `Task.Delay` inside a temporary handler. A newer build accepts
[`Temporary.Delay`](../../memory/temporary/temporary-async.html#wait-for-a-timer) there. The
handler takes and returns integers, so keep the manual scope when you need
to copy out a string.

### Other parts of the task API

`Task.WhenAny` returns as soon as one of the tasks is done. The others keep running. It is one way
to [set a timeout](cancel-work-and-set-timeouts.html#give-up-after-some-time).

Most of the rest of .NET's task API is here too:

- `Task.Yield()` lets the other async methods run first, and then continues.
- `TaskCompletionSource` gives you a task that your own code completes.
- `ValueTask`, `ValueTask<T>` and `async ValueTask` methods work.
- `IAsyncEnumerable<T>` works with `await foreach`.
- In F#, `let!` and `do!` accept a `Task`, a `ValueTask`, `Task.Yield()` and what `ConfigureAwait`
  returns. [F# async, tasks and agents](../../fsharp/fsharp-async-and-agents.html) has more.

<a id="errors-in-tasks"></a>

## Handle an error in a task

Put `try` and `catch` around the `await`, as in .NET. In F#, use `try ... with` inside `task { }`.
Here `Fetch` waits a moment and then fails, as a lost connection would:

```csharp no-sample
using System;
using System.IO;
using System.Threading.Tasks;

try
{
    await Fetch();
    Console.WriteLine("fetched");
}
catch (IOException error)
{
    Console.WriteLine($"failed: {error.Message}");
}

static async Task Fetch()
{
    await Task.Delay(5);
    throw new IOException("no reply");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System.IO
open System.Threading.Tasks

let fetch () : Task =
    task {
        do! Task.Delay(5)
        raise (IOException "no reply")
    }

let main =
    task {
        try
            do! fetch ()
            printfn "fetched"
        with :? IOException as error ->
            printfn "failed: %s" error.Message
    }

main.Wait()
```

<div class="lang-text" data-lang="csharp">

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

</div>

<div class="lang-text" data-lang="fsharp">

A handler directly inside `task { }` or `async { }`, as here, works in SDK 0.27.0 too. Any other handler needs a newer
SDK. In 0.27.0, [`with` and `finally` never run](../../errors/without-catch-blocks.html) there.

</div>

It prints `failed: no reply`, and the program goes on. The `catch` handles only an `IOException`.
Other exceptions pass it and move on to the caller. A `finally` block and `using` work around an
`await` too.

For repeated attempts, a task and the exception it holds stay in memory after
each failure. If you need only a success flag, [make a temporary handler inside
the scope](../../errors/catch-errors-in-async-code.html#free-what-a-failed-task-leaves)
and read its result there. The same page shows how to keep the full message
when you need to print it.

An exception travels as it does in .NET. When an async method throws, its task becomes
**faulted**, which means that it holds the exception instead of a result. Awaiting that task
throws the exception again, and so do `Wait()` and `.Result`. So the exception moves up from
caller to caller until a `catch` handles it. If there is none, the program ends:

```text
Unhandled exception: no reply
```

If you prefer the exception as a value, `await Catch.RunAsync(...)` runs an async function and
returns its exception, or `null`
([Return an exception as a value](../../errors/recover-from-errors.html#return-an-exception-as-a-value)).

If a task fails and your code never awaits it, the error would be easy to miss. .NET says nothing
in that case. Here the program reports it on standard error when `Main` returns or
`Environment.Exit` is called:

```text
Unobserved task exception: a task faulted and nothing awaited it: no reply
```

Reading the task's `IsFaulted`, `Exception` or `Status` also counts as looking at the error, so it
isn't reported then. [Catch errors in async code](../../errors/catch-errors-in-async-code.html) has
the rest: what `Task.Exception` holds, what happens to files an async method opened, and `async
void`.

## Mix with fibers

Async methods run on [fibers](use-fibers.html). A fiber is a function that can stop in the middle
and go on later, while other fibers use the thread. You don't have to know more than that to use
`await`, but it explains why the following calls behave differently from .NET.

**`Task.Run` stays on this thread.** It starts a new fiber and gives you a task for the result:

```csharp no-sample
int answer = await Task.Run(() => 6 * 7);
Console.WriteLine(answer);     // 42
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let! answer = Task.Run(fun () -> 6 * 7)
printfn "%d" answer     // 42
```

The work shares the thread with everything else. If it calculates for a second without waiting,
all other tasks stop for that second. For such work, use
[`Task.RunOnThread`](use-threads.html#run-a-blocking-call-on-another-thread), which really uses another thread.

**`Wait()` and `.Result` are safe to call.** In .NET they block the thread, and if the task needs
that thread, the program hangs. Here, inside a fiber, they pause only that fiber. Outside a fiber,
as in the main program, they run the fibers until the task is done:

```csharp no-sample
Console.WriteLine(Load("news", 10).Result);     // news page
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
printfn "%s" (load "news" 10).Result     // news page
```

Every call to `Task.Run` or `Load` makes a task. For repeated reads that return
a number, [make one temporary handler](async-memory.html#read-two-pages) and
wait for its result on each round. For a calculation like `6 * 7`, just do the
calculation directly if it doesn't need a separate fiber.

If you need a new fiber, you can
[start and join fibers directly](use-channels.html#free-the-pipeline).
If you use `Task.Run`, start it and wait for it in the caller's
[object scope](#free-what-the-tasks-leave-behind) to free the task.
In C#, keep `() => 6 * 7` in a `static readonly` field because the compiler
[caches the delegate](../../memory/arenas/fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope).
The new fiber has its own allocator. [Open a temporary scope in the worker](use-fibers.html#free-what-a-fiber-makes)
to free the objects it creates.

One case still waits for ever, as in .NET: a method that holds a semaphore and waits for a task
that needs the same semaphore.

**An async method may call a function that blocks its fiber**, such as `Fiber.Sleep`, or `Read` on
a channel. Do this only after the method's first `await` that waits, because until then it still
runs as part of its caller, and the caller would wait too. The method then keeps the fiber it runs
on until it ends or awaits again. The library starts another fiber for the other async methods, so
they don't have to wait for it.

<div class="lang-text" data-lang="csharp">

If a method blocks more often than it awaits, give it a fiber of its own with an attribute from
`System.Runtime.CompilerServices`. From its first wait to its end, it then runs on that fiber:

<!-- sample: samples/Tasks.cs own-fiber -->
```csharp
// A fiber of its own from the first await to the end, for a method
// that mostly blocks.
[AsyncMethodBuilder(typeof(OwnFiberMethodBuilder<>))]
static async Task<int> Sleeper(int times)
{
    await Task.Yield();
    for (int i = 0; i < times; i++)
        Fiber.Sleep(1);
    return times;
}
```

</div>

<div class="lang-text" data-lang="fsharp">

C# has an attribute that gives such a method a fiber of its own. F# has no equal for it: start the
work with `Fiber.Spawn` instead, and give its result through a `TaskCompletionSource`.

</div>

<a id="what-is-different-from-net"></a>

## What is different from .NET

| .NET | Here |
|---|---|
| After an `await`, a method continues on a thread pool thread | It continues on the same thread, when the async methods ahead of it have reached their next wait |
| `Task.Run(work)` runs `work` on the thread pool | It runs `work` on a new fiber on this thread |
| `.Result` and `Wait()` can hang the program | They let the other fibers run |
| A faulted task that nothing awaits is ignored | It is reported when the program ends |
| `ContinueWith`, `SynchronizationContext` | Not there. `ConfigureAwait(false)` compiles and changes nothing, because there is no context to return to |
| An `async` method can use `yield return` | Not there. `await foreach` over an `IAsyncEnumerable<T>` works |
| A timer fires on a pool thread while `Main` waits in `Console.ReadLine` | [Timers](use-timers.html) fire only while the thread awaits or is in `Fiber.Run` |
| `TaskCompletionSource` can be completed from any thread | Only from the thread that made it. [`ThreadCompletionSource`](use-threads.html#complete-a-task-from-another-thread) can be completed from any |
| The garbage collector frees finished tasks | [Nothing frees them](async-memory.html) unless you use an arena. This matters only in a program that runs for a long time |

## When the compiler or the program stops

**Error `CS4007`: an instance of type `Out.InterpolatedHandler` cannot be preserved across
`await`.** You wrote an `await` inside the text of `Console.WriteLine($"...")`. Zero mode writes
such a text piece by piece, and that can't be interrupted. Put the result in a variable first:

```csharp no-sample
// Console.WriteLine($"{await news}");      error CS4007
string page = await news;
Console.WriteLine($"{page}");
```

**`await: no fiber is left that could complete the awaited task`.** The program waits for a task
that nothing can finish any more. For example, two methods each wait for the other, or a method
reads from a channel that nobody writes to or completes. If fibers are involved, the message is
`await: every fiber is waiting on a channel or a task, so the awaited task can never complete`,
and the reason is the same.

**The program ends before a task has finished.** The main program returned without awaiting it.
Keep the task in a variable and `await` it before the end.

## Limits

Async methods need fibers, and WebAssembly has none. An async method still runs there as long as
each `await` finds its task already done. If a method has to wait, or if you call `Wait()` or
`.Result` on a task that isn't done, it throws a `PlatformNotSupportedException` with the message
`WebAssembly cannot suspend an async method.` On all [other
targets](use-fibers.html#where-fibers-run) async methods can wait.

## How it works

You don't need this part to use `async`. As in .NET, the compiler turns an async method into a
small object that remembers where the method stopped, and calls it a state machine. The method
starts on its caller's stack. When it awaits a task that isn't done, the state machine is copied
to the heap, the memory for objects, and the call returns.

Each thread has one fiber, called the dispatcher, that continues async methods. When a task is
done, the methods waiting for it go into the dispatcher's queue. The dispatcher takes them one by
one, and runs each to its next `await` or its end:

```text
 Load("news") awaits its delay -----> stored, waits for the delay
 Load("weather") awaits its delay --> stored, waits for the delay
                                      ...
 the weather's delay is over -------> goes into the queue
 dispatcher: runs it to its end and completes its task
```

Awaiting in the main program runs the fibers until the task is done. That is why an async program
doesn't have to call `Fiber.Run`.

When a method blocks the dispatcher's fiber, the dispatcher stays with that method until it ends
or awaits. A new dispatcher on a new fiber continues the other methods.

Each step of an async method, from its start or an `await` to the next `await` or its end, runs
inside a `Catch.Run` of its own. This is how an exception makes the task fault instead of ending
the program at once.

## Where to go next

- [Cancel work and set timeouts](cancel-work-and-set-timeouts.html) when a reply takes too long.
- [Protect shared data](protect-shared-data.html#guard-state-across-an-await) when two async
  methods change the same value.
- [Use network sockets](../network/use-the-network.html) for real requests with async socket methods.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The tasks, the `async` builders and the dispatcher are in `lib/Tasks.cs`, with
  `lib/ValueTasks.cs` and `lib/ThreadTasks.cs`.
- `samples/Tasks.cs` tests all of this in C#, and `samples/Fibers.fs` in F#; the F# program's
  output is in `tests/expected/Fibers.fs.txt`.
