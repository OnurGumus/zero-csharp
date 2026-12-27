---
title: Let the build check your code
index: 7
---

# Let the build check your code

Some memory mistakes compile without an error and even give the right answer in a test, and then
fail later in real use. When you run `dotnet build`, the SDK looks for several of these mistakes in
your compiled C# or F# code. For each one it finds, it prints a warning that begins with `ZERO` and
points to the line.

You don't have to turn anything on. This page goes through one warning from start to finish, and
then lists the others and shows how to hide a warning or make it an error. If you have a message in
front of you and only want to know what it means, [look up its number](../reference/zero-messages.html).

<a id="a-static-filled-on-first-use-zero025"></a>

## One warning from start to finish: ZERO025

This program answers two requests. For each one it prints a size, with a unit name from a small
array. The array is made once, at the first use, and kept in a static field:

```csharp no-sample
using System;

Arena request = Arena.Create();
for (int i = 1; i <= 2; i++)
{
    unsafe
    {
        // SAFETY: nothing made while serving is used after the Reset
        using (request.AllocateObjectsHere())
            Console.WriteLine($"request {i}: 4 {Sizes.Unit(1)}");
        request.Reset();
    }
}

static class Sizes
{
    static string[] s_units;

    public static string Unit(int i)
    {
        if (s_units == null)
            s_units = new[] { "B", "KB" };
        return s_units[i];
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let mutable units: string[] = null

let unitOf (i: int) =
    if isNull units then
        units <- [| "B"; "KB" |]
    units[i]

[<Safety "nothing made while serving is used after the Reset">]
let serve (request: Arena) (number: int) =
    let print () =
        use _ = request.AllocateObjectsHere()
        printfn "request %d: 4 %s" number (unitOf 1)
    print ()
    request.Reset()

let request = Arena.Create()
serve request 1
serve request 2
```

A zero program has no garbage collector. To free memory, this one uses an
[arena](../reference/glossary.html#arena), a block of memory that can be emptied in one step.
Inside the `AllocateObjectsHere` block, every new object goes into the arena, and `Reset` empties it
after the request.

The array is made during the first request. So it goes into the arena too, and `Reset` frees it.
But the static field still refers to it:

```text
request 1    the arena holds ["B", "KB"]      the static field points at it
Reset        the arena is empty               the static field still points there
request 2    reads the unit name              from memory that was freed
```

The build shows this warning (the line is broken here to fit the page):

```text
Program.cs(22,13): warning ZERO025: Sizes.Unit fills the static
  Sizes.s_units outside a static constructor. If that first happens
  inside an object scope (Arena.AllocateObjectsHere, OpenObjectScope),
  what it stores is in the scope's arena, and the static keeps pointing
  at it after the scope frees it. Fill it in a static constructor, or
  under `using (ObjectAllocator.Lasting())`; or, if what it stores can't
  come from a scope, mark the field [ScopeSafe("why", nameof(Unit))].
```

An *object scope* in this message is a block such as the one of `AllocateObjectsHere`.

Why not wait for a test to find this? In a Release build the program prints both lines correctly,
because nothing has used the freed memory again yet. In a Debug build it stops at the first `Reset`.
But if the server happens to call `Unit` once while it starts, before any request, the array is
made outside the block and even the Debug build finds nothing. The warning doesn't depend on
which of these happens.

### Fix it

There are three ways, and the message names all of them.

**Make the value at startup.** Give the field its value where it is declared. The value is then
made outside any request. Use this when you can:

```csharp no-sample
static readonly string[] s_units = { "B", "KB" };
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="one line of the example above"
let units = [| "B"; "KB" |]
```

**Say that the value lasts.** When you want to wait until the first use, because making the value is
slow or because you need something first, put `ObjectAllocator.Lasting()` around the store. What is
made in its block stays in memory until the program ends, whatever other block is open:

<!-- sample: samples/Arena.cs lasting -->
```csharp
// A cache a static fills the first time it's needed. That first time
// may be inside an object scope, whose arena frees what it made;
// Lasting() makes the cache with calloc instead, for the whole program.
static string[]? s_units;

static string Unit(int power)
{
    if (s_units == null)
        using (System.Runtime.ObjectAllocator.Lasting())
            s_units = new string[] { "B", "KB", "MB", "GB" };
    return s_units[power];
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs lasting -->
```fsharp no-check reason="the SDK tests build and run the Memory sample"
// A cache a module fills the first time it's needed. That first time may
// be inside an object scope, whose arena frees what it made; Lasting()
// makes the cache with calloc instead, for the whole program.
let mutable units: string[] = null

let unitOf (power: int) =
    if isNull units then
        use _ = System.Runtime.ObjectAllocator.Lasting()
        units <- [| "B"; "KB"; "MB"; "GB" |]
    units[power]
```

**Tell the build that the store is fine.** Sometimes you know that the value can't come from such a
block, for example because it is an object the program made at startup and passes in. Then put
`[ScopeSafe]` on the field. Give the reason, and the name of each method that may store to it:

```csharp no-sample
[ScopeSafe("the program's own writer, passed in", nameof(SetLog))]
static TextWriter s_log;

public static void SetLog(TextWriter log) => s_log = log;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the fsstatics SDK test has the same mark"
[<ScopeSafe("the program's own writer, passed in", "setLog")>]
let mutable log: TextWriter = null

let setLog (writer: TextWriter) = log <- writer
```

A store from any other method still gives the warning. You also get one if you name a method that no
longer stores to the field, so the mark can't become outdated without you noticing.

### What gives this warning, and what doesn't

- Storing `null`, a literal such as `"text"`, or the value of another static field gives no
  warning.
- A store inside a lambda, a local function, an `async` method or an F# `task { }` counts as a store
  of the method it is written in. Use that method's name in `[ScopeSafe]`.
- In F#, `let mutable` in a module and `static let mutable` in a type are checked. Their first value
  isn't: it is made at startup.
- The C# compiler itself keeps some lambdas in static fields. You can't change that code, so there
  is no warning for it. In a Debug build, a check finds this mistake while the program runs
  ([Catch arena mistakes](../memory/checks/catch-arena-mistakes.html)).

[Caches filled on first use](../memory/arenas/fix-objects-that-outlive-a-scope.html#caches-filled-on-first-use)
has more about such fields.

<a id="the-warnings"></a>
<a id="code-that-runs-in-an-interrupt-or-a-signal-zero027"></a>
<a id="an-arena-or-list-shared-between-threads-zero028"></a>

## The checks

| Message | What it finds | Read more | Turn the check off with |
|---|---|---|---|
| ZERO025 | a static field filled outside a static constructor | [above](#a-static-filled-on-first-use-zero025) | `ZeroStaticsCheck=false` |
| ZERO027 | an interrupt handler, or a method marked `[NoAlloc]` or `[NoLock]`, that makes objects or may wait | [Check interrupt and signal handlers](#check-interrupt-and-signal-handlers) | `ZeroHandlersCheck=false` |
| ZERO028 | an arena or one of its collections used by two threads at once | [Check memory shared by threads](#check-memory-shared-by-threads) | `ZeroThreadCaptureCheck=false` |
| ZERO007 | F# code that calls an `unsafe` member without saying why that is safe | [below](#the-memory-safety-rules) | |
| ZERO035, ZERO036 (errors), ZERO037 | an object used after its temporary scope has ended | [below](#checked-temporary-scopes) | |

ZERO025, ZERO027 and ZERO028 came with SDK 0.22.0. They run for programs and libraries, in C# and
F#, on every target except [.NET](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`), where a
garbage collector manages the objects.

Many other `ZERO` messages are about the project file, C code and code generators.
[Look up a ZERO message](../reference/zero-messages.html) lists all of them.

<a id="hide-a-warning-or-make-it-an-error"></a>

## Hide a warning, or make it an error

Add one of these to a `<PropertyGroup>` in the project file:

| You want to | Write |
|---|---|
| hide one warning | `<NoWarn>$(NoWarn);ZERO025</NoWarn>` |
| make it stop the build | `<WarningsAsErrors>$(WarningsAsErrors);ZERO025</WarningsAsErrors>` |
| not run the check at all, and save its time | the property from the last column above, such as `<ZeroStaticsCheck>false</ZeroStaticsCheck>` |

Keep the `$(NoWarn);` and `$(WarningsAsErrors);` at the front. They keep what is already in these
lists.

`#pragma warning disable` in the source file has no effect, because these checks read the program
after it has been compiled.

## The memory safety rules

The C# compiler also checks more than you may be used to. A new zero project uses the memory safety
rules of C# 15. Under these rules, code that reads through a pointer must be in an `unsafe` block.
So must a call of a member that is marked `unsafe`, such as `Arena.Reset`: the compiler can't check
that nothing in the arena is used afterwards. Without the block you get an error, not a warning.
[The memory safety rules](../memory/safety-rules.html) explains them and the errors you will
see.

F# has no `unsafe` block. There, the SDK gives the warning ZERO007 when a function calls an `unsafe`
member. Say why the call is right in a mark on the function, as `serve` does at the top of this
page:

```fsharp no-sample no-check reason="one line of the example above"
[<Safety "nothing made while serving is used after the Reset">]
```

[Say why an unsafe call is safe](../fsharp/fsharp-safety.html#say-why-an-unsafe-call-is-safe) has the
details.

## Checked temporary scopes

A [temporary scope](../reference/glossary.html#temporary-scope) is another way to free objects
together: `Temporary.Open()` starts one, and all objects made until the end of the block are freed
there. The SDK checks that none of them is used later, and stops the build if one may be:

```csharp no-sample
static List<string> Order()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order; // the list is freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="it must not compile: the build gives ZERO035"
let order () =
    use scope = Temporary.Open()
    let dishes = ResizeArray<string>()
    dishes.Add "Soup"
    dishes // the list is freed here
```

```text
error ZERO035: Program.Order IL_002e: 'order' may be used after disposal.
  Use it before closing the scope.
```

- **ZERO035** means that an object may be used after its scope has ended. If the caller only needs a
  number, for example the count, read it inside the scope and return the number.
- **ZERO036** means that the check can't follow the code, so it can't promise that it is safe. A call
  that reads a whole file is one example. Move such calls, and others such as logging, out of the
  scope. If that isn't possible, use an arena
  yourself ([Run ordinary .NET code in an arena](../memory/arenas/run-dotnet-code-in-an-arena.html)).
- **ZERO037** is only a warning. It is about an F# loop that awaits requests. Each request still
  frees its own memory, but the loop itself makes small objects for the work that remains after
  each `let!`, and these can add up. Keep only simple values such as counters in the loop, next to
  the call of the handler
  ([Await requests in an F# loop](../memory/temporary/temporary-async.html#await-requests-in-an-f-loop)). To
  make it stop the build, run `dotnet build -warnaserror:ZERO037`. The check can't see through every
  indirect call, so measure the loop's memory as well.

[Reclaim temporary objects in a loop](../memory/temporary/temporary-scopes.html) teaches temporary scopes. The
.NET target doesn't run this check, and it doesn't cover arenas you manage with `OpenObjectScope()`.

<a id="checks-that-prove"></a>

## Go further: prove a property

The checks above look for known patterns. A separate tool,
[DotNetProve](../reference/glossary.html#dotnetprove), can prove some properties of a method for
every possible input:

- [NoEscape](prove/prove-more.html#prove-that-nothing-outlives-its-scope) looks for references that
  may outlive the memory they point to.
- [NoThrow](prove/prove-more.html#check-for-exceptions-with-nothrow) checks that a method throws
  no exception when its inputs are valid.

The build doesn't run it. [State and prove contracts](prove/prove-with-contracts.html) shows how to use
it.

## Check memory shared by threads

Two threads that change the same list at the same time can damage it. That is true in .NET as well,
but there only that one list is damaged. In a zero program it can be worse. An
[arena](../reference/glossary.html#arena) is a block of memory that many objects share. If two
threads take memory from it at the same moment, both can get the same bytes, and then two unrelated
objects overwrite each other.

The build finds two common forms of this mistake and warns with the number ZERO028. The warning is
about arenas and the collections that live in them, such as `ArenaList` and `Dict`. This part shows
both forms and how to fix them.

<a id="check-memory-shared-by-threads-an-arena-or-list-shared-between-threads-zero028"></a>

### Form 1: using a list before the thread has finished

`Task.RunOnThread` runs code on another thread. Here the method goes on using the list that it has
just given to the thread:

```csharp no-sample
ArenaList<int> list = ArenaList<int>.Create(arena);
Task t = Task.RunOnThread(() => { list.Add(1); });
list.Add(2); // warns: the thread may be adding at the same moment
t.Wait();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let list = ArenaList<int>.Create arena
let t = Task.RunOnThread(fun () -> list.Add 1 |> ignore)
list.Add 2 |> ignore // warns: the thread may be adding at the same moment
t.Wait()
```

```text
Program.cs(7,1): warning ZERO028: Program.<Main>$ uses list after giving it
  to a thread (Task.RunOnThread), before waiting for that thread. An arena,
  ArenaList or Dict must not be used by two threads at once: give each
  thread its own, wait for the thread first, or take a lock around it.
```

Wait for the thread first, with `Wait()` or `await`. Then only one thread uses the list at a time, and
the warning goes away:

```csharp no-sample
Task t = Task.RunOnThread(() => { list.Add(1); });
t.Wait();
list.Add(2);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the fssharedthreads SDK test has the same lines"
let t = Task.RunOnThread(fun () -> list.Add 1 |> ignore)
t.Wait()
list.Add 2 |> ignore
```

### Form 2: changing a collection in a parallel loop

`Parallel.For` runs its body on several threads. Here all of them change the same dictionary:

```csharp no-sample
StrDict<int> names = StrDict<int>.Create(arena);
Parallel.For(0, 100, names, static (d, i) => d.Set("n", i)); // warns
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let names = StrDict<int>.Create arena
Parallel.For(0, 100, names, fun d i -> d.Set("n", i) |> ignore) // warns
```

```text
Program.cs(10,1): warning ZERO028: Program.<Main>$ the body given to
  Parallel.For changes state (StrDict`1::Set -> StrDict`1::Grow ->
  Arena::AllocArray), on every thread at once. An arena, ArenaList or Dict
  must not be used by two threads at once: give each thread its own, wait
  for the thread first, or take a lock around it.
```

The names in parentheses show how the change happens: `Set` makes the dictionary grow, and growing
takes memory from the arena. The same warning appears for the `Where` and `Select` of a parallel query.

There are two ways to fix it:

- Give each part of the loop an arena of its own, and put the results together after the loop.
  [Give each thread its own arena](../guides/concurrency/protect-shared-data.html#give-each-thread-its-own-arena)
  shows how. This is the faster way.
- Put a `lock` around the change. The threads then wait for each other at that place.

### What is allowed

These give no warning, because they are safe:

- **All threads only read** the collection.
- **Each thread writes its own item** in place, as in `array[i] = x`. Most parallel loops look like
  this.
- **[Fibers](../reference/glossary.html#fiber), `Task.Run` and `async` methods.** They all run on the
  thread that started them, one at a time.

Writing each item of an `ArenaList` needs a little care. The build doesn't warn about `list.Set(i, x)`,
but a Debug build stops the program there with `an ArenaList was used by two threads at once`. That
check looks only at the list, not at which item each thread writes. Write through the list's span
instead:

```csharp no-sample
Parallel.For(0, 1000, list, static (l, i) =>
{
    // SAFETY: nothing adds to the list during the loop.
    unsafe { l.AsSpan()[i] = (long)i * i; }
});
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing adds to the list during the loop">]
let fill (list: ArenaList<int64>) =
    Parallel.For(0, 1000, list, fun l i ->
        l.AsSpan().[i] <- int64 i * int64 i) |> ignore
```

<a id="what-the-check-doesnt-follow"></a>

### What it doesn't find

The build reads the code. It doesn't run it, so it misses some cases:

- a change made through a delegate or an interface
- a collection in a static field, unless the body of the loop itself changes it
- a use in another method that is called after `Task.RunOnThread`
- two pieces of code that use different locks for the same collection: any `lock` counts as the right
  one

In the other direction, it doesn't recognize `Monitor.TryEnter` or a `SemaphoreSlim` as a lock, so it
may warn about code that is protected by one.

There is a second check that works while the program runs. A Debug build stops a program when two
threads use one arena at the same time, if that really happens during the run
([Two threads using one arena or collection](../memory/checks/catch-arena-mistakes.html#two-threads-using-one-arena-or-collection)).

[Hide a warning, or make it an error](#hide-a-warning-or-make-it-an-error)
shows the project settings for ZERO028. The check came with SDK 0.22.0, and it doesn't run for the
[.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`).

## Check interrupt and signal handlers

On a microcontroller, the hardware can stop your program between any two instructions, run a method
of yours, and then go on where it stopped. Such a method is called an *interrupt handler*. A timer
that calls you ten times a second works this way. On Linux and macOS, a *signal handler* is similar:
the system runs it in the middle of the program.

Code that is fine everywhere else can break a program there. The build finds two such mistakes and
warns about them with the number ZERO027. This part shows the warning, explains the two mistakes,
and shows how to fix them and how to have your own methods checked.

<a id="check-interrupt-handlers-code-that-runs-in-an-interrupt-or-a-signal-zero027"></a>

### A handler that breaks the rules

This Pico 2 program counts the ticks of a timer and prints the count from the handler:

```csharp no-sample
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;

static class Program
{
    static int s_ticks;

    [UnmanagedCallersOnly]
    static void OnTick()
    {
        s_ticks++;
        Console.WriteLine(s_ticks.ToString()); // makes a string
    }

    static void Main()
    {
        // Call OnTick 100 times a second.
        unsafe { Board.StartTicks(100, &OnTick); }
        while (Volatile.Read(ref s_ticks) < 3)
            Board.WaitForInterrupt();
        Board.StopTicks();
    }
}
```

It prints 1, 2 and 3, and looks right. The build says that it isn't (the line is broken here to fit
the page):

```text
Program.cs(14,9): warning ZERO027: Program.OnTick runs in an interrupt and
  allocates: Int32.ToString: System.Number::FormatInt64 ->
  System.Number::FormatUInt64 -> System.Number::FromChars ->
  System.String::Allocate: RuntimeExports::NewArray. An interrupt or a signal
  can come in the middle of malloc, which the allocation would corrupt. Keep
  it to fixed memory (static fields, stackalloc, a RingBuffer made
  beforehand).
```

To *allocate* means to take memory for a new object. The names after "allocates" show the way from
your code to the place that does it: `ToString` calls `FormatInt64`, and so on, until a string is
made. You didn't write `new`, so this is easy to miss.

### The two mistakes

**Making an object.** The memory for objects is managed by a function called `malloc`. It keeps a
list of the free memory. If the interrupt comes while the program is in the middle of `malloc`, that
list is only half updated. A second `malloc` in the handler then damages it. This happens only when
the interrupt comes at exactly the wrong moment, so tests rarely show it.

**Waiting for a lock.** If the code that was interrupted holds a lock, it can't release it before the
handler returns. If the handler waits for the same lock, both wait forever.

```text
 the program    lock taken ... interrupted                    can't go on
 the handler                   |---> lock: waits for the program, forever
```

<a id="check-interrupt-handlers-fix-it"></a>

### Fix it

Do as little as possible in the handler: count, set a flag, or switch a pin. Do the rest in the main
program, which looks at the counter:

```csharp no-sample
[UnmanagedCallersOnly]
static void OnTick() => Interlocked.Increment(ref s_ticks);

static void Main()
{
    unsafe { Board.StartTicks(100, &OnTick); }
    int printed = 0;
    while (printed < 3)
    {
        Board.WaitForInterrupt();
        int ticks = Volatile.Read(ref s_ticks);
        if (ticks != printed)
        {
            printed = ticks;
            Console.WriteLine($"tick {ticks}");
        }
    }
    Board.StopTicks();
}
```

```text
tick 1
tick 2
tick 3
```

`Interlocked` and `Volatile` take the place of `lock` for a single number. They change or read it in
one step and never wait.

A handler may also change the hardware directly. This one, from a sample for the Pico 2, makes an LED
blink, and it gives no warning:

<!-- sample: samples/Blink.cs handler -->
```csharp
// 20 times a second; every fifth tick turns the LED over: two blinks
// a second.
[UnmanagedCallersOnly]
static void OnTick()
{
    s_ticks++;
    if (s_ticks % 5 == 0)
    {
        Board.Led(!Board.LedIsOn);
        s_toggles++;
    }
}
```

[Run code on a timer](../platforms/microcontrollers/use-timers-and-interrupts.html)
shows handlers in a whole program.

### Which methods are checked

The build checks each method you pass to `Interrupts.Attach`, `Board.StartTicks` or `Pin.OnChange`.
It also checks everything such a method calls, in your code and in the library.

It can't find a signal handler, because you install one with a C function such as `sigaction`. Mark
that method yourself, as the next section shows.

<a id="mark-your-own-methods"></a>

### Have your own methods checked

Two marks turn the check on for any method:

- `[NoAlloc]` says that the method must not make objects.
- `[NoLock]` says that it must not wait: for a lock, for a sleep, or for another
  [fiber](../reference/glossary.html#fiber).

Both cover the method and everything it calls. Use both on a signal handler. `[NoAlloc]` alone is also
useful for code that has to be fast.

```csharp no-sample
[NoAlloc, NoLock]
public static void OnSignal() => Interlocked.Increment(ref s_ticks);

[NoLock]
public static void Count() { lock (s_gate) s_ticks++; } // warns
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fshandlers/Program.fs marks -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
[<NoAlloc; NoLock>]
let counts () = Interlocked.Increment &ticks |> ignore

[<NoAlloc>]
let makesList () = [ ticks; ticks ] |> List.length // warns

[<NoAlloc>]
let prints () = Console.WriteLine(string ticks) // warns

[<NoLock>]
let locks () = lock gate (fun () -> ticks <- ticks + 1) // warns
```

```text
warning ZERO027: Handlers.Count is marked [NoLock] and may wait for a lock:
  Monitor.Enter: MonitorTable::Enter. If the code it interrupted holds the
  lock, it waits forever. Use Volatile and Interlocked instead.
```

A second warning for the same line is about the end of the `lock` block.

[Check that a method never allocates or waits](../memory/checks/check-a-method-never-allocates.html) has more
examples, and shows what in ordinary C# and F# makes an object without saying so.

### When the warning seems wrong

- **"calls code the check can't see".** The method calls through a delegate, an interface, a virtual
  method or a function pointer. The build can't know which code will run, so it can't promise
  anything. Call a static method instead. If you know which code runs, and that it is fine, you can
  [accept that call with `HandlerSafe`](../memory/checks/check-a-method-never-allocates.html#accept-a-call-you-have-checked).
- **The warning is on the line that starts the interrupt.** The build couldn't find out which method
  you pass there. Pass the method directly, as `&OnTick`.
- **The handler is a method of another library.** The build checks only your own code and the SDK's
  library. Mark the method `[NoAlloc, NoLock]` in its own library, where that library's build checks
  it.
- **The warning mentions native exception handler setup.** The first `try` or
  `finally` that a program enters can allocate storage for an out-of-memory exception,
  even when nothing throws. Keep `try`, `using` and `lock` outside `[NoAlloc]` code.
  Pico 2 and Uno R4 reserve this storage in the program image.
- **The warning is on `Catch.Run`.** It names two things `Catch.Run` does only if its callback opens
  files or takes locks. Use a `try` instead, as [Interrupt
  handlers](catch-errors-in-async-code.html#interrupt-handlers) shows.

`#pragma warning disable ZERO027` has no effect, because the check reads the program after it has been
compiled. [Hide a warning, or make it an error](#hide-a-warning-or-make-it-an-error)
shows what does.

<a id="what-it-cant-see"></a>

<a id="check-interrupt-handlers-what-it-doesnt-find"></a>

### What it doesn't find

- **Text that gets mixed.** Printing a fixed text from a handler makes no object, so there is no
  warning. But if the program was printing at that moment, the handler's text appears in the middle of
  the program's line.
- **Failed checks in a signal handler.** If an index is out of range or a reference is null there, the
  exception for it is made at that moment, which takes memory. So test an index before you use it. In
  an interrupt handler this is safe, because the exception was made beforehand.
- **Exceptions that a library makes only when it fails.** The build warns about `throw new ...` in your
  own code, even in a method that the handler calls. For the library's code it leaves out what is made
  only on the way to a throw.

<a id="which-target-it-checks-against"></a>

### What differs by target

The library makes objects and waits in different places on each target. For example, `lock` waits on
Linux, but on a Pico 2 it holds back interrupts for a moment. So there are five versions of the check:

| Targets | How the warning for a library names them |
|---|---|
| Linux, macOS, iOS, Android | `on Linux, macOS, iOS, Android: ...` |
| Windows, UEFI | `on Windows, UEFI: ...` |
| the C64, the Commander X16 | `on the C64, the X16: ...` |
| the microcontrollers | `on the microcontrollers: ...` |
| WebAssembly | `on WebAssembly: ...` |

A program is checked only for its own target. A library can end up in a program for any of them, so it
is checked for all five, and its warning says which one is meant. A
[native library](../guides/libraries/build-a-native-library.html) is built for one target and checked like a
program. The [.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`) has no such check.

The check came with SDK 0.22.0.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`lib/`, zerocore and the F# libraries get the same checks and more in CI, from `scripts/`. Each
reads the compiled code, has a `--self-test` of cases it must and must not report, and an
`allowed.txt` that says why each remaining report is fine.

| Script | What it checks |
|---|---|
| `no-alloc` | handlers and `[NoAlloc]`/`[NoLock]` methods, and writes the summaries ZERO027 reads. Inside the library, `[AllocatesOnce]` marks a method that allocates only the first time, which it reports as "allocates on its first use". |
| `static-stores` | statics, as ZERO025 does, and instance fields filled after construction |
| `thread-capture` | ZERO028's rules |
| `exclusivity` | code that keeps a span into a collection while it calls code that may grow it |

`tests/must-not-compile/` holds programs the compiler must refuse. The samples and `lib/` compile
under the same memory safety rules as new projects. A program built directly with bflat, without the
SDK, doesn't get the check of temporary scopes.
