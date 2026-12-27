---
title: Catch errors in async code, fibers and threads
index: 3
---

# Catch errors in async code, fibers and threads

A [`try`](recover-from-errors.html) catches what is thrown while its block runs, on the same thread. So it
needs some care when work goes on elsewhere: in an async method that waits, in a fiber, on another
thread, or in an interrupt handler. This page takes them one by one.

In a native library, and in the other builds [where handlers don't run](without-catch-blocks.html), use
`Catch.Run` where this page uses `try`, and `Catch.RunAsync` around an `await`.

<a id="async-code"></a>

## Async methods

This method waits a moment and then fails:

<!-- sample: samples/Tasks.cs fail-late -->
```csharp
static async Task FailLate(string message)
{
    await Task.Yield();
    throw new IOException(message);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs fail-late -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let failLate (message: string) : Task =
    task {
        do! Task.Delay(5)
        raise (IOException(message))
    }
```

Await it inside a `try`, as in .NET. The handler also catches what is thrown after the wait:

```csharp no-sample
try
{
    await FailLate("late");
}
catch (IOException e)
{
    Console.WriteLine($"failed: {e.Message}");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
task {
    try
        do! failLate "late"
    with :? IOException as e ->
        printfn "failed: %s" e.Message
}
```

<div class="lang-text" data-lang="csharp">

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html).

</div>

<div class="lang-text" data-lang="fsharp">

A handler directly inside `task { }` or `async { }`, as here, works in SDK 0.27.0 too. Any other handler needs a newer
SDK. In 0.27.0, [`with` and `finally` never run](without-catch-blocks.html) there.

</div>

`finally` and `using` work across an `await` too, also when the method is canceled.

The tasks and exception stay in memory, about 640 bytes per call in C#.
For repeated calls, [use a temporary async handler](#free-what-a-failed-task-leaves)
so the work can finish before its memory is freed.

You don't need a `try` around every call. As in .NET, a throw in an async method doesn't
end the program at once: the method's task is marked as failed and holds the exception. (.NET calls
such a task *faulted*.) The exception is thrown again where the task is awaited, or where `Wait()`
or `.Result` is called. So it goes from each async method to the one that awaits it, until it
reaches a handler. If there is none, it ends the program in `Main`.

To get the exception as a value, as [`Catch.Run`](recover-from-errors.html#return-an-exception-as-a-value)
does, await `Catch.RunAsync`:

<!-- sample: samples/Tasks.cs run-async -->
```csharp
Exception? error = await Catch.RunAsync(() => FailLate("late"));
// error is the IOException the method threw after its await
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs run-async -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let! (error: exn) = Catch.RunAsync(fun () -> failLate "late")
// error is the IOException the task threw after its wait
```

`error` is `null` if the method finished without a throw.

### What a failed task tells you

- `Task.Exception` is the exception itself. In .NET it is an `AggregateException` that contains
  it.
- `Task.WhenAll` fails with the exception of the first task that failed.
- An `OperationCanceledException` marks the task as canceled, not as failed. You catch it like any
  other exception.
- An `async void` method that throws ends the program, as in .NET. Nothing can await it.

<a id="a-faulted-task-nothing-looked-at"></a>

### A failed task that nobody looked at

If you start a task and never await it, you would not notice that it failed. So the program checks
for such tasks when it ends, and prints the message of the exception:

```text
Unobserved task exception: a task faulted and nothing awaited it: Connection refused
```

If there were several, the line says how many, and gives the message of the first. .NET prints
nothing in this case. The line goes to standard error, and the exit code stays the
same.

To avoid it, await every task you start, or look at its `IsFaulted`, `Exception` or `Status`. If a
failure really doesn't matter, await the task with `ConfigureAwaitOptions.SuppressThrowing`, which
waits but doesn't throw.

A server that never ends never prints this line. There it is up to you to look at the tasks.

### Free what a failed task leaves

A [temporary async handler](../memory/temporary/temporary-async.html) frees the objects a
request creates. On failure it copies the exception to the memory where you
**created the handler**, so the caller can still read it. A handler made on the
heap can therefore leave an exception there on every failed attempt.

If you need only a yes or no, make the handler inside `Temporary.Open()` and
read `.Result` immediately. Catch the error **inside** the scope. That way the
handler, the callback and the copied exception all go away when the function returns.
The build checks the handler and the wait.

This needs a native target with fibers and a newer build than SDK 0.27.0.
Import `System`, `System.IO` and `System.Threading.Tasks`.

<!-- sample: sdk/test/fixtures/temporaryrequests/Program.cs fetch -->
```csharp
static async Task<int> Fetch(int id)
{
    if (id < 0) throw new IOException("bad id");
    await Temporary.Delay(1);
    if (id == 0) throw new IOException("no reply");
    return id;
}

static bool Attempt(int id)
{
    var error = Catch.Run(() =>
    {
        var handler = new Temporary.AsyncHandler(
            new Func<int, Task<int>>(Fetch));
        _ = handler.RunAsync(id).Result;
    });
    return error == null;
}

static bool TryFetch(int id)
{
    using var scope = Temporary.Open();
    return Attempt(id);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrequests/Program.fs fetch -->
```fsharp no-check reason="the temporary_requests SDK test builds and runs it"
let fetch (id: int) = task {
    if id < 0 then raise (IOException "bad id")
    do! Temporary.Delay(1)
    if id = 0 then raise (IOException "no reply")
    return id
}

let tryFetch (id: int) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        let handler = Temporary.AsyncHandler(fun n -> fetch n)
        handler.RunAsync(id).Result |> ignore))
    match error with null -> true | _ -> false
```

Pass 1 and you get `true`. Pass 0 and the request fails after waiting. Pass
a negative number and it fails before waiting. Both failures give `false`.
After warm-up, 100 rounds of all three calls left the heap the same size.

- The caller is synchronous. The async function can wait, but the caller must
  finish reading the result before the scope closes. Dropping the result or
  saving it for later gives `ZERO036`.
- In C#, `Attempt` takes `id` so the compiler creates the object that captures
  it after the scope opens. The explicit `new Func` keeps the delegate local
  instead of caching it in a static field.
- The example treats any failure as a failed attempt. If the caller needs to
  distinguish failures, check the exception type inside the scope and return
  a status code. Keep the exception itself inside.

### When you need the exception message

The checker refuses `Exception.Message` because a subclass can override it.
To print the message and free the failed task and its exception, use an
[object scope](../reference/glossary.html#object-scope) does that, but it must close before the next
`await`. So start the task in a method that isn't async, and wait for it there with `GetAwaiter().GetResult()`. When
that returns or throws, the task has ended, and the scope can close:

```csharp no-sample
static bool TryOnce(Arena own, string message)
{
    Arena.ObjectScope scope;
    // SAFETY: the task has ended, and only a bool leaves the block.
    unsafe { scope = own.OpenObjectScope(); }
    using (scope)
    {
        try
        {
            FailLate(message).GetAwaiter().GetResult();
            return true;
        }
        catch (IOException e)
        {
            Console.WriteLine($"failed: {e.Message}");
            return false;
        }
    }   // the tasks and the exception are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let attempt (message: string) =
    try
        (failLate message).GetAwaiter().GetResult()
        true
    with :? IOException as e ->
        printfn "failed: %s" e.Message
        false

[<Safety "the task has ended, and only a bool leaves the scope">]
let tryOnce (own: Arena) (message: string) =
    arena own { return attempt message }
```

In F# the `try` is in a function of its own, because an `arena` block can't contain `try ... with`.

Without the scope, a call that fails leaves about 470 bytes in C# (Debug build on a Mac). With it, nothing
stays behind.

`own` is an [arena](../reference/glossary.html#arena) that the caller makes once, before its loop.
While `TryOnce` waits, other tasks and fibers run. **None of them may use the same arena**, or one frees
what another still needs, and the program crashes. Give each task or fiber that calls `TryOnce`
[an arena of its own](../guides/concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

<a id="files-and-cleanup-across-awaits"></a>

### Files and cleanup in an async method

Open files and connections with `using`, and release other things in a `finally`. Both work across an
`await`, as in other code.

An async method also does what [`Catch.Run` does](clean-up-after-an-error.html#what-catch.run-closes): when
it fails or is canceled, it closes the files and sockets it opened itself and left open without a `using`.

- If the method returns normally, the files stay open for the caller.
- A file the caller opened stays the caller's to close.
- To keep a file open after a failure, call
  [`Catch.Keep`](clean-up-after-an-error.html#keep-a-file-open-after-a-failure).
- A file closed this way loses what was still in its buffer. `using` writes it out.

[`Catch.Defer`](clean-up-after-an-error.html#register-cleanup-with-catch.defer) registers a
function that runs after a throw. Registered in an async method, it stays registered while the
method waits. It runs if the method fails or is canceled, and is forgotten if the method succeeds.

One case is different. The function you pass to `Catch.RunAsync` may itself not be async, and just
return the task of another method. What it registered then stays until that task finishes.

<a id="each-fiber-and-each-thread-has-its-own"></a>

## Fibers and threads

A [fiber](../guides/concurrency/use-fibers.html) is a lightweight thread. Several fibers take turns on one
real thread, and `Fiber.Run()` runs them until all are finished. A throw only reaches a handler
in the same fiber. A `try` around `Fiber.Run()` doesn't catch what a fiber throws. So put
one inside each fiber that should be able to fail:

```csharp no-sample
using System;
using System.IO;

Fiber.Spawn("first", static name =>
{
    try
    {
        Work(name);
    }
    catch (IOException e)
    {
        Console.WriteLine($"{name}: {e.Message}");
    }
});
Fiber.Spawn("second", static name => Console.WriteLine($"{name}: done"));
Fiber.Run();

static void Work(string name) => throw new IOException("no answer");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.IO

let work (name: string) : unit = raise (IOException "no answer")

Fiber.Spawn("first", fun name ->
    try work name
    with :? IOException as e -> printfn "%s: %s" name e.Message)
|> ignore
Fiber.Spawn("second", fun name -> printfn "%s: done" name) |> ignore
Fiber.Run()
```

```text
first: no answer
second: done
```

The first fiber fails, and the second one still runs. A fiber may also wait inside its
`try`, for example for data from a socket. A throw after the wait is still caught.

The same rule holds for everything that runs separately from the code that started it:

| Where the code runs | Where to put the `try` |
|---|---|
| a timer's callback | inside the callback, because it runs in a fiber |
| the body of `Parallel.For` | inside the body, because it runs on several threads. A throw that leaves the body ends the program, even with a `try` around the loop: the other threads would be left working for a loop that is gone. |

Be careful with a file or socket that two threads use. If it was opened inside a `Catch.Run` or an async method, a
throw there closes it, although the other thread still needs it. Open it on the thread that
uses it, or call [`Catch.Keep`](clean-up-after-an-error.html#keep-a-file-open-after-a-failure)
before you hand it over.

## Interrupt handlers

On a microcontroller, an interrupt handler is a method the hardware starts in the middle of
whatever the program is doing. Catch a failure inside the handler itself: a `try` around the
interrupted code can't.

This Pico 2 program adds up three numbers, one at each tick of a timer, and counts the ticks that found
no number:

```csharp no-sample
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;

static class Program
{
    static readonly int[] s_samples = [10, 20, 30];
    static int s_next, s_total, s_errors;

    [UnmanagedCallersOnly]
    static void OnTick()
    {
        try
        {
            s_total += s_samples[s_next++];
        }
        catch (IndexOutOfRangeException)
        {
            s_errors++; // the index was past the end
        }
    }

    static void Main()
    {
        s_next = 0; // makes the static fields before the first tick
        unsafe { Board.StartTicks(100, &OnTick); }
        while (Volatile.Read(ref s_errors) < 2)
            Board.WaitForInterrupt();
        Board.StopTicks();
        Console.WriteLine($"total {s_total}, {s_errors} errors");
    }
}
```

```text
total 60, 2 errors
```

From the fourth tick on, the index is past the end of the array. The `catch` counts it, and the program
goes on.

More rules for handlers:

- **Failed checks use an exception made beforehand.** For an index out of range, a null reference
  or a bad register number, the runtime keeps one ready-made exception per kind of mistake, and
  the handlers of both processor cores share it. Its message is only the name of the exception
  type. A bad register number gives `ArgumentOutOfRangeException` without a parameter name, for
  example. Outside a handler the messages are the usual ones.
- **`throw new ...` allocates**, so don't write it in a handler. The interrupt can come while the program
  is in the middle of making an object, so a handler must not make objects itself. A lambda that uses
  a variable from outside is an object too.
- **`Catch.Run` works as well**, with a callback made before the interrupts start and kept in a static
  field. The build warns about it with ZERO027, because it allocates or waits for a lock if its callback
  opens a file or takes a lock.
  [Check interrupt and signal handlers](check-at-build-time.html#check-interrupt-and-signal-handlers) explains the warning.
- **Keep `AllocateObjectsHere` blocks, heap guards and scratch memory out of handlers.** A throw
  in a handler doesn't restore these settings, because the other core may be using them.
- **A `Lazy<T>` can fail too.** If its factory can fail one of these checks, read its `Value`
  inside the handler's `try`.

The sample [InterruptCatches](https://github.com/OnurGumus/zero-csharp/blob/master/samples/InterruptCatches.cs)
shows the `Catch.Run` form for a timer and for an interrupt line.

## How it works

Each step of an async method, from one `await` to the next, runs in a `Catch.Run` of its own. That
is how a throw marks the task as failed instead of ending the program, and how the method's files
get closed.

On the [.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`) with .NET's own
tasks ([`ZeroDotnetTypes`](../reference/glossary.html#zerodotnettypes) set to `Net`), call
`Catch.Defer` somewhere inside a `Catch.RunAsync`. Its registrations then hold for the whole
operation, including the async methods it calls.
