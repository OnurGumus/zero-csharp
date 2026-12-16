---
title: Let the build check your code
index: 4
---

# Let the build check your code

Some mistakes that .NET forgives end a zero-mode program, or corrupt it without a word. They are
also the hardest to catch with a test, because they show up only with bad timing:

- a cache filled the first time it's needed, which happens to be inside an
  [object scope](../../concepts/memory.html#ordinary-objects-in-an-arena), so the scope frees it;
- an interrupt or signal handler that allocates while the code it interrupted was inside `malloc`;
- two threads adding to the same arena or list at once.

.NET has nothing like these. Its garbage collector keeps the cache alive, its heap takes locks, and
its `List<T>` is just as unsafe across threads, but corrupts only itself. So `ZeroCSharp.Sdk` reads
the compiled IL of your program after the C# or F# compiler is done and warns where the code can
make one of these mistakes. The warnings appear in the build output and in the editor's error list,
with the file and line, like any compiler warning:

| Warning | What it reports | Turn it off with |
|---|---|---|
| ZERO025 | a static field filled outside a static constructor | `ZeroStaticsCheck=false` |
| ZERO027 | a handler or a `[NoAlloc]`/`[NoLock]` method that allocates or may wait | `ZeroHandlersCheck=false` |
| ZERO028 | an arena, `ArenaList` or `Dict` used by two threads at once | `ZeroThreadCaptureCheck=false` |

They run for C# and F#, in programs and libraries, on every target except .NET
(`ZeroTarget=dotnet`), whose runtime isn't zerocore and whose objects the garbage collector keeps. They come with SDK 0.22.0:
0.21.0 has none of them. Each is a warning, not an error: `<NoWarn>$(NoWarn);ZERO025</NoWarn>`
hides one, and `<WarningsAsErrors>ZERO025</WarningsAsErrors>` makes it stop the build. Setting
the property in the last column skips the check itself, and the time it takes.

For references that might outlive an object scope, see
[NoEscape](prove-with-contracts.html#check-row-lifetimes-with-noescape). To check for exceptions
on valid inputs, see [NoThrow](prove-with-contracts.html#check-for-exceptions-with-nothrow).
Run both checks separately with DotNetProve.

## A static filled on first use (ZERO025)

The usual .NET way to make something once is to make it the first time it's needed:

```csharp no-sample
static string[] s_units;

public static string Unit(int i)
{
    if (s_units == null)
        s_units = new[] { "B", "KB" };
    return s_units[i];
}
```

In zero mode, `new` puts the array wherever objects are going at that moment. If the first call to
`Unit` comes inside an object scope (`AllocateObjectsHere`, `OpenObjectScope`), the array lives in
that scope's arena. When the scope ends, the arena frees it, and `s_units` points at freed memory.
The next call reads whatever was put there since. The build warns at the store:

```text
Program.cs(25,13): warning ZERO025: Caches.Unit fills the static
  Caches.s_units outside a static constructor. If that first happens
  inside an object scope (Arena.AllocateObjectsHere, OpenObjectScope),
  what it stores is in the scope's arena, and the static keeps pointing
  at it after the scope frees it. Fill it in a static constructor, or
  under `using (ObjectAllocator.Lasting())`; or, if what it stores can't
  come from a scope, mark the field [ScopeSafe("why", nameof(Unit))].
```

There are three ways out, as the warning says:

- **A static constructor** (or a field initializer, which is one). What it makes is never in a
  scope. Prefer it when the value can be made at startup.
- **`ObjectAllocator.Lasting()`** around the store, when the value has to wait for its first use.
  Objects made inside it go to the heap for the whole program, whatever scope is open:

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

- **`[ScopeSafe]`** on the field, when what the method stores can't come from a scope, such as an
  object the caller passes in. Give the reason and name each method whose stores it covers:

  ```csharp no-sample
  [ScopeSafe("the program's own writer, passed in", nameof(SetLog))]
  static TextWriter s_log;

  public static void SetLog(TextWriter log) => s_log = log;
  ```

  A store from any other method still warns, and so does a method named that no longer stores to
  the field: the reason stays next to the code it is about.

What doesn't warn: stores of `null`, a literal or another static's value, and the lambdas the C#
compiler caches in statics, which you can't move (`Arena.DebugChecks` finds those when the program
runs). A store in a lambda, a local function, an `async` method, an F# closure or a `task { }`
counts as the function it's written in. In F#, a module's `let mutable` and a type's
`static let mutable` filled outside the module's or type's own initialization warn the same way.
[Caches filled on first use](../memory/run-dotnet-code-in-an-arena.html#caches-filled-on-first-use) explains the
memory side.

In SDK 0.22.0 the error for a `ZeroNativeSource` whose `Feature` names no feature switch
also used ZERO025. That error now has its own code, ZERO029. See
[Write C and assembly](../libraries/write-c-and-assembly.html).

## Code that runs in an interrupt or a signal (ZERO027)

An interrupt handler on a microcontroller runs between any two instructions of the rest of the
program, and so does a signal handler on Linux or macOS. Two things go wrong there that can't go
wrong in ordinary code:

- **Allocating.** If the interrupted code was inside `malloc`, the handler's `malloc` finds the
  heap half changed, and corrupts it.
- **Waiting for a lock.** If the interrupted code holds the lock, it can't let go until the handler
  returns, and the handler waits for it forever.

Neither is visible in the code: `x.ToString()` allocates, and so does a `$"..."` that is turned
into a string; `lock` waits. So the build follows every call a handler makes, into `lib/`, zerocore
and FSharp.Core, and warns with the chain of calls that leads to an allocation or a wait:

```csharp no-sample
[UnmanagedCallersOnly]
public static void Prints() => Console.WriteLine(s_ticks.ToString());
```

```text
warning ZERO027: Handlers.Prints runs in an interrupt and allocates:
  Int32.ToString: System.Number::FormatInt64: ... An interrupt or a signal
  can come in the middle of malloc, which the allocation would corrupt.
  Keep it to fixed memory (static fields, stackalloc, a RingBuffer made
  beforehand).
```

A handler is a method passed to `Interrupts.Attach`, `Board.StartTicks` or `Pin.OnChange`. Keep it
to counters, flags and pins; `Volatile` and `Interlocked` instead of `lock`. This one from the
Pico 2 sample passes:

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

Mark other methods yourself: `[NoAlloc]` says a method must not allocate, `[NoLock]` that it must
not wait for a lock, a sleep or a fiber switch, in its own code or anything it calls. Mark the
helpers a handler calls, and on a desktop the methods a signal handler of your own calls (one you
installed with `sigaction` through a P/Invoke). They work in F# too:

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
warning ZERO027: Program.locks is marked [NoLock] and may wait for a lock:
  ... If the code it interrupted holds the lock, it waits forever. Use
  Volatile and Interlocked instead.
```

**Where it runs.** zerocore allocates and locks in different places on each target (`lock` waits on
a pthread mutex on Linux and on interrupts held off on a Pico 2), so a program is checked against
its own target's zerocore: the desktops (Linux, macOS, iOS, Android), Windows and UEFI, the C64 and
the Commander X16, or the microcontrollers. A library is checked against all four at once, since
its code can end up in a program for any of them, and a program checks only its own code. A
warning for a library names the targets its chain is for (`on the microcontrollers: ...`).

**What it can't see.** A call through a delegate, an interface or a virtual method, or a function
pointer, could run anything: the check reports it as "calls code the check can't see". Call a
static method instead, or, if you know the call does neither, suppress ZERO027 there. A method of
another library passed as a handler is reported too: mark it `[NoAlloc, NoLock]` in its library,
which is checked where it's built. The check doesn't see shared state: printing a literal from a
handler allocates nothing, but if the main program was in the middle of printing, the handler's
text lands inside its line. On a throw's own path (the code that builds the exception and throws
it) only waits count: a throw in a handler ends the program, so an allocation there does no harm
later, but a wait could keep it from ending.

[Build for microcontrollers](../platforms/build-for-microcontrollers.html#the-led-registers-and-interrupts)
shows handlers in a whole program.

## An arena or list shared between threads (ZERO028)

`List<T>` isn't thread-safe in .NET either, but in .NET a race corrupts only that list. An arena,
an `ArenaList` or a `Dict` shares memory with everything else in the arena, so two threads growing
one at once can hand out the same bytes twice. `Arena.DebugChecks` stops a Debug program that does
it, when the timing shows it. The build finds it in the code. Two shapes are reported:

**A thread's lambda shares a collection with the method that started it.** The method uses the
list again before it waits for the thread:

```csharp no-sample
ArenaList<int> list = ArenaList<int>.Create(s_arena);
Task t = Task.RunOnThread(() => { list.Add(1); });
list.Add(2); // warns: the thread may be adding at the same moment
t.Wait();
```

```text
Program.cs(25,9): warning ZERO028: Program.UsedBeforeWait uses list after
  giving it to a thread (Task.RunOnThread), before waiting for that
  thread. An arena, ArenaList or Dict must not be used by two threads at
  once: give each thread its own, wait for the thread first, or take a
  lock around it.
```

Moving `t.Wait()` (or `await t`) before `list.Add(2)` fixes it, and the check sees that.

**A parallel loop's body changes one that every thread reaches.** A `Parallel.For` body, or a
parallel query's `Where` or `Select`, adds to, grows, removes from or allocates in the same arena or
collection on every thread, outside a `lock`:

```csharp no-sample
StrDict<int> names = StrDict<int>.Create(s_arena);
Parallel.For(0, 100, names, static (d, i) => d.Set("n", i)); // warns
```

```text
Program.cs(79,9): warning ZERO028: Program.AddsThroughStrDict the body
  given to Parallel.For changes state (StrDict`1::Set -> StrDict`1::Grow
  -> Arena::AllocArray), on every thread at once. ...
```

It follows the body into what it calls, `lib/` included: above, `StrDict` growing into its arena.
Reading from every thread is fine, and so is each thread writing its own item in place
(`list.Set(i, x)`, a span's `[i]`): that is the usual parallel loop, and isn't reported. The fix is
an arena per part of the loop, as
[Give each thread its own arena](../concurrency/run-in-parallel.html#give-each-thread-its-own-arena)
shows, or a `lock` around the change.

Fibers, `Task.Run` and `async` code all run on the thread that started them, so they don't count.
The check doesn't follow a delegate or an interface call, a static field only in the body's own
code (a `[ThreadStatic]` one is each thread's own), nor a use in a method called after
`Task.RunOnThread`. It takes any `lock` in both places to be the same lock, and doesn't count
`Monitor.TryEnter` or `SemaphoreSlim` as one.

## The memory safety rules

The C# compiler itself checks more than you may be used to. The samples, `lib/` and new projects
compile under C# 15's updated memory safety rules: dereferencing a pointer needs an `unsafe` block,
and so does calling a member marked `unsafe`, such as `Arena.Reset` or `ArenaList.AsSpan`. Those
are errors, not warnings. [The memory safety rules](../../concepts/safety-rules.html) explains them
and the errors you'll see. In F#, which has no `unsafe` block, the SDK warns (ZERO007) where a
function calls an `unsafe` member without a `[<Safety "why">]` mark
([Say why an unsafe call is safe](../fsharp/write-fsharp.html#say-why-an-unsafe-call-is-safe)).

## In this repository

`lib/`, zerocore and the F# libraries get the same checks and more in CI, from `scripts/`. Each
reads the IL, has a `--self-test` of cases it must and must not report, and an `allowed.txt` that
says why each remaining report is fine. `no-alloc` checks handlers and `[NoAlloc]`/`[NoLock]`
methods and writes the summaries ZERO027 reads (inside the library, `[AllocatesOnce]` marks a
method that allocates only the first time, which it reports as "allocates on its first use");
`static-stores` checks statics as ZERO025 does, and instance fields filled after construction;
`thread-capture` is ZERO028's rules; `exclusivity` reports code that keeps a span into a
collection while it calls code that may grow it. `tests/must-not-compile/` holds programs the
compiler must refuse. For proving properties of code, rather than finding patterns in it, see
[State and prove contracts](prove-with-contracts.html).
