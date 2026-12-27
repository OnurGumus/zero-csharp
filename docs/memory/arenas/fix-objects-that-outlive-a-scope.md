---
title: Fix objects that outlive their scope
index: 2
---

# Fix objects that outlive their scope

An [object scope](run-dotnet-code-in-an-arena.html) puts the objects that your code makes into an arena, a block
of memory, and frees them all when the scope closes. So nothing may refer to one of those objects afterwards.

If your own code keeps such a reference, you can usually see it. This page is about the cases that are hard to
see: a table that is filled on first use, a lambda that the compiler keeps for you, and a task that is still
running. In each case something outside the scope still points to an object inside it, and the program would
read freed memory later.

Find your message here:

| What you see | Go to |
|---|---|
| `a static field points at an object it is about to free` | [A static field filled inside the scope](#caches-filled-on-first-use) or [a lambda that the compiler keeps](#a-lambda-that-captures-nothing-first-run-in-the-scope) |
| `... hasn't finished, and memory it uses is about to be freed` | [Work that is still running](#async-work-still-waiting) |
| `AsyncLocal.Value points at an object it is about to free` | [An async local](#an-async-local) |
| `memory was used after Arena.Restore, or the end of a scope, freed it` | [A lambda that uses a variable from outside](#a-lambda-that-captures-a-variable-from-outside), or an object that [your own code kept](run-dotnet-code-in-an-arena.html#what-must-not-outlive-the-scope) |
| warning `ZERO025` during the build | [The build warns about static fields](#the-build-warns-about-them) |

The first three come from the **debug checks**. When memory is about to be freed, they look at every static field
and at all waiting tasks, and stop the program if one of them points into that memory. A Debug build has these
checks on for Linux, macOS, Windows, iOS, Android and .NET. In other builds, set `Arena.DebugChecks = true`
before you create the arena.

The messages begin with the name of the call that frees the memory. For a scope from `OpenObjectScope()`, that is
`Arena.Restore`, because closing the scope uses it.

<a id="caches-filled-on-first-use"></a>

## A static field filled inside the scope

Many programs fill a table when they first need it and keep it in a static field:

```csharp no-sample
static string[] s_units;

static string Unit(int power)
{
    if (s_units == null)
        s_units = new string[] { "B", "KB", "MB", "GB" };
    return s_units[power];
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="shows the mistake that the next example fixes"
let mutable units: string[] = null

let unitOf (power: int) =
    if isNull units then
        units <- [| "B"; "KB"; "MB"; "GB" |]
    units[power]
```

What if the first call happens inside an object scope? Then the array goes into the arena of the scope, like
every other new object. The scope closes and frees it, but the static field still points there:

```text
 scope opens     Unit(1) finds s_units empty and makes the array, in the arena
 scope closes    the array is freed, but s_units still points to it
 later           Unit(2) reads freed memory
```

With debug checks on, the program stops when the scope closes:

```text
Arena "frame":
Arena.Restore: a static field points at an object it is about to free, such as a cache filled in
an object scope (make it in ObjectAllocator.Lasting()).
```

(The message is one long line. It is broken here to fit the page.)

**To fix it**, make the array inside `using (ObjectAllocator.Lasting())`. Until that block ends, new objects on
this thread go to the heap, where they stay for the whole run, even if a scope is open:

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
```fsharp no-check reason="a zero program: the SDK tests build and run it"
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

When no scope is open, `Lasting()` changes nothing.

If you can make the table when the program starts, that is even simpler. Objects made in a static constructor, or
in the first value of a static field, always go to the heap.

### The build warns about them

You don't have to wait for the program to stop. The SDK warns with ZERO025 about every method that stores a new
object in a static field without `Lasting()`. In F#, that is a function that fills a module's `let mutable`. For
the method `Unit` above it says:

```text
warning ZERO025: Program.Unit fills the static Program.s_units outside a static constructor. If
that first happens inside an object scope (Arena.AllocateObjectsHere, OpenObjectScope), what it
stores is in the scope's arena, and the static keeps pointing at it after the scope frees it. ...
```

`Lasting()` makes the warning go away. Storing `null`, a string literal or the value of another static field
gives no warning.

Sometimes the store is right as it is, because the object can't come from a scope. For example, the program
creates a log at the start and passes it in. Then say so on the field, with the reason and the name of the
method that may store to it:

```csharp no-sample
[ScopeSafe("the program's own writer, passed in", nameof(SetLog))]
static TextWriter s_log;

public static void SetLog(TextWriter log) => s_log = log;
```

A store in any other method still gives the warning. If the store is in a lambda or a `task { }`, name the method
that the lambda or task is written in. When a method in the list no longer stores to the field, you get a warning
too, so the list stays correct.

`-p:ZeroStaticsCheck=false` turns the check off.
[A static filled on first use (ZERO025)](../../errors/check-at-build-time.html#a-static-filled-on-first-use-zero025)
has the complete warning and says which SDK versions have it.

<a id="a-lambda-that-captures-nothing-first-run-in-the-scope"></a>

## A lambda that the compiler keeps

<div class="lang-text" data-lang="csharp">

A lambda is an object too. If it uses no variables from outside, one object is enough for the whole program. So the
C# compiler creates it when the code runs for the first time, and keeps it in a hidden static field. The first time
may be inside a scope:

<!-- sample: samples/Arena.cs kept-lambda -->
```csharp
// This lambda captures nothing. The compiler makes it the first time,
// here in a scope, and keeps it for later calls.
static int Twice(Arena frame, int value)
{
    Arena.ObjectScope objects;
    // SAFETY: only a number leaves the scope.
    unsafe { objects = frame.OpenObjectScope(); }
    using (objects)
        return Apply(static x => x * 2, value);
}
```

**In SDK versions after 0.27.0 this works.** The build sends such a lambda to the heap, even inside a scope. There it
lasts for the whole program, like a lambda that was created before the scope. The same goes for a static method that
you pass as a delegate, and for a list of constants such as `ReadOnlySpan<string> names = ["one", "two"]`.

**In SDK 0.27.0 and earlier**, the hidden field still points into the arena after the scope has closed. A Debug build
stops with the message about a static field. A Release build crashes when the code runs again, without a message.
Run the code once before you open the first scope. The lambda then goes to the heap.

</div>

<div class="lang-text" data-lang="fsharp">

The F# compiler also keeps a lambda that uses no variables from outside in a static field. It fills that field when
the program starts, before any scope is open, so the lambda is never in an arena.

</div>

<a id="a-lambda-that-captures-a-variable-from-outside"></a>

## A lambda that uses a variable from outside

<div class="lang-text" data-lang="csharp">

This loop opens a scope in each round and counts the numbers above a limit. `Count` is a method that calls the
lambda for each number:

```csharp no-sample
int limit = numbers.Length + 1;   // declared outside the scope
for (int round = 0; round < 3; round++)
{
    Arena.ObjectScope scope;
    unsafe { scope = frame.OpenObjectScope(); }
    using (scope)
        Console.WriteLine(Count(numbers, x => x > limit));
}
```

The first round works. In the second round, a Debug build on a desktop stops:

```text
Arena "frame":
Arena.PageProtection: memory was used after Arena.Restore, or the end of a scope, freed it
```

The reason is again something that the compiler keeps. It puts `limit` into a hidden object, which it creates where
the variable is declared, so outside the scope. In the first round it creates the lambda inside the scope, and
stores it in that hidden object to use it again. In the second round it uses the stored lambda, whose memory is
freed.

The debug checks don't see this, because the reference isn't in a static field. Page protection does. Without
it, the program may print the right answers and fail later.

**To fix it**, call a method from the scope, and give it the variable as a parameter. The hidden object is then
created inside the scope, on every call:

<!-- sample: samples/Queries.cs capture-method -->
```csharp
// The trap: the lambda captures `limit`, so every call of CountAbove
// allocates a closure to hold `limit`, and a delegate, never freed.
static int CountAbove(int[] numbers, int limit)
    => numbers.AsQuery().Where(x => x > limit).Count();
```

<!-- sample: samples/Queries.cs capture-in-scope -->
```csharp
// In an arena's object scope the closure and delegate go into the
// arena, and each Reset frees them. With DebugChecks on, each Reset
// also checks that no static field points into the arena: the
// lambdas the compiler caches in static fields all ran before, so
// none does.
Arena.DebugChecks = true;
Arena frame = Arena.Create(4096, "frame");
Arena.DebugChecks = false;
before = GC.GetTotalAllocatedBytes();
for (int i = 0; i < 1000; i++)
{
    Arena.ObjectScope objects;
    // SAFETY: nothing created inside is kept past the Reset.
    unsafe { objects = frame.AllocateObjectsHere(); }
    using (objects)
        checksum += CountAbove(numbers, threshold);
    unsafe { frame.Reset(); } // SAFETY: see above.
}
long scoped = GC.GetTotalAllocatedBytes() - before;
```

The comment on `CountAbove` calls it a trap, because without a scope each call leaves two small objects on the
heap. Inside a scope they are freed with everything else, and `scoped` is 0 after a thousand calls. You can also
declare the variable inside the block of the scope.

</div>

<div class="lang-text" data-lang="fsharp">

This can't happen in F# either. F# creates such a lambda each time the code runs, and doesn't keep it. Inside a
scope, it goes into the arena and is freed with the rest.

</div>

<a id="async-work-still-waiting"></a>

## Work that is still running

A task can go on after the scope has closed, even if you don't keep the task yourself. While it waits, Zero keeps it
in a list of waiting work. If the task was made inside the scope, that list then points to freed memory:

```text
 scope opens     Work(1000) starts a Task.Delay, made in the arena
 scope closes    the arena's memory is freed, but the timer list still points to it
 1 second later  the timer would continue a task that no longer exists
```

This code starts work inside the scope and doesn't wait for it:

```csharp no-sample
static async Task Work(int ms)
{
    await Task.Delay(ms);
    Console.WriteLine("done");
}

using (scope)
{
    Task work = Work(1000);
}   // the program stops here
```

```text
Arena "frame":
Arena.Restore: a Task.Delay hasn't finished, and memory it uses is about to be freed. Await it first.
```

**To fix it**, finish the work before the scope closes. In an `async` method, `await` it. In other code, call
`Wait()`:

```csharp no-sample
using (scope)
{
    Task work = Work(100);
    work.Wait();   // prints "done"
}
```

The rule holds for everything that runs or waits by itself: `async` methods, `Task.Delay`, `Task.Run`,
`Task.RunOnThread`, and reading or writing a file with an `Async` method. Three cases are easy to miss:

- **A method on an object from the arena.** If you start `Task.RunOnThread` outside the scope, but the method belongs
  to an object inside, the thread still uses the arena's memory.
- **Waiting inside for something outside.** Suppose a `TaskCompletionSource` was made outside the scope, and an
  `async` method inside awaits its task. When the source completes later, it continues the method, whose memory is
  gone. `WhenAll`, `WhenAny` and `WaitAsync` can wait in the same way. Finish the wait before the scope closes.
- **`WhenAny` with tasks from outside.** Once one task has finished, `WhenAny` stops watching the others. They may
  finish later, as long as they use no memory from the scope. The same is true when a token cancels `WaitAsync`.

If your handler needs its objects across an `await`, look at the
[temporary async handler](../temporary/temporary-async.html), which keeps them until the work is done.

### An async local

An [`AsyncLocal`](../../guides/concurrency/keep-a-value-per-request.html#keep-a-value-across-awaits) holds a value that follows a
piece of async work and the tasks it starts. If the value is an object from the scope, a task that is still waiting
may hold on to it, even after you set the `AsyncLocal` back in your own method:

```text
Arena "local":
Arena.Reset: AsyncLocal.Value points at an object it is about to free. Restore the previous value and finish child work before the scope ends.
```

As the message says, set the previous value again, and wait for the tasks that you started.

## See also

- [Run ordinary .NET code in an arena](run-dotnet-code-in-an-arena.html): opening a scope and copying a result out.
- [Catch arena mistakes](../checks/catch-arena-mistakes.html): the debug checks and page protection, and where they are on.
- [Check a method's lifetimes with `[NoEscape]`](../../errors/prove/prove-more.html#check-row-lifetimes-with-noescape):
  look for such references without running the program.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples come from `samples/Arena.cs`, `samples/Memory.fs`, `samples/Queries.cs` and `samples/Guards.cs`. The
failing cases run with `./run.sh Guards cache-in-scope` and `async-local-in-scope`. Their messages
are in `tests/expected/Guards.fail`.

The library fills its own caches, such as the invariant culture, time zones and number formats, with `Lasting()`
too. CI checks that with `scripts/static-stores/check.sh`.
