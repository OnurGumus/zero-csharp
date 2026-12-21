---
title: Let the build check your code
index: 4
---

# Let the build check your code

A server displays file sizes as `4 KB` or `500 B`. It builds the list
of unit names once and saves it for every request. That sounds efficient.
Why could the **second** request be the one that fails?

```text
Request 1   make ["B", "KB"] in request memory    save it in a static field
End         free request memory                  field still points there
Request 2   look up "KB"                         read freed memory
```

If the server happens to format a size during startup, the list already
exists before request 1 and the bug stays hidden. A test can pass every
time just because it starts the server differently.

The SDK checks the compiled C# or F# code for mistakes like this during
`dotnet build`. A warning beginning with `ZERO` points to the line that
creates the risk. We'll read one warning, repair the cache and then look
at the rules for interrupts and shared memory.

Here is the code that creates the array on the first call. A static field
keeps the reference between calls.

```csharp no-sample
static string[] s_units;

public static string Unit(int i)
{
    if (s_units == null)
        s_units = new[] { "B", "KB" };
    return s_units[i];
}
```

`dotnet build` warns at the store:

```text
Program.cs(25,13): warning ZERO025: Caches.Unit fills the static
  Caches.s_units outside a static constructor. If that first happens
  inside an object scope (Arena.AllocateObjectsHere, OpenObjectScope),
  what it stores is in the scope's arena, and the static keeps pointing
  at it after the scope frees it. Fill it in a static constructor, or
  under `using (ObjectAllocator.Lasting())`; or, if what it stores can't
  come from a scope, mark the field [ScopeSafe("why", nameof(Unit))].
```

In .NET the garbage collector keeps the array alive. Here, `new` puts the array wherever objects
are going at that moment. If the first call to `Unit` comes inside an
[object scope](../../concepts/glossary.html#object-scope), a block whose objects are all freed
when it ends, the array goes with them. `s_units` then points at freed memory, and the next call
reads whatever was put there since.

The fix is one of those the warning names. `ObjectAllocator.Lasting()` makes what is created
inside it last for the whole program:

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

## The warnings

| Warning | What it reports | Read more | Turn the check off with |
|---|---|---|---|
| ZERO025 | a static field filled outside a static constructor | [A static filled on first use](#a-static-filled-on-first-use-zero025) | `ZeroStaticsCheck=false` |
| ZERO027 | an interrupt handler, or a `[NoAlloc]`/`[NoLock]` method, that allocates or may wait | [Code that runs in an interrupt or a signal](#code-that-runs-in-an-interrupt-or-a-signal-zero027) | `ZeroHandlersCheck=false` |
| ZERO028 | an arena, `ArenaList` or `Dict` used by two threads at once | [An arena or list shared between threads](#an-arena-or-list-shared-between-threads-zero028) | `ZeroThreadCaptureCheck=false` |
| ZERO007 | F# code that calls an `unsafe` member without saying why it is safe | [The memory safety rules](#the-memory-safety-rules) | |

Other `ZERO` messages, about the project file, native code and generators, are in
[Other ZERO messages](#other-zero-messages) at the end.

### Hide a warning, or make it an error

Each is a warning, not an error. In the project file:

| To | Write |
|---|---|
| hide one | `<NoWarn>$(NoWarn);ZERO025</NoWarn>` |
| make it stop the build | `<WarningsAsErrors>ZERO025</WarningsAsErrors>` |
| skip the check itself, and the time it takes | the property in the last column of the table above, such as `<ZeroStaticsCheck>false</ZeroStaticsCheck>` |

### Where they run

- ZERO025, ZERO027 and ZERO028 run for C# and F#, in programs and libraries, on every target
  except .NET (`ZeroTarget=dotnet`), whose runtime isn't zerocore and whose objects the garbage
  collector keeps.
- They come with SDK 0.22.0: 0.21.0 has none of them.

## A static filled on first use (ZERO025)

The example at the top of the page shows the mistake. There are three ways out, as the warning
says:

- **A static constructor** (or a field initializer, which is one). What it makes is never in a
  scope. Prefer it when the value can be made at startup.
- **`ObjectAllocator.Lasting()`** around the store, when the value has to wait for its first use.
  Objects made inside it go to the heap for the whole program, whatever scope is open. The
  example at the top uses it.
- **`[ScopeSafe]`** on the field, when what the method stores can't come from a scope, such as an
  object the caller passes in. Give the reason and name each method whose stores it covers:

  ```csharp no-sample
  [ScopeSafe("the program's own writer, passed in", nameof(SetLog))]
  static TextWriter s_log;

  public static void SetLog(TextWriter log) => s_log = log;
  ```

  A store from any other method still warns, and so does a method named that no longer stores to
  the field: the reason stays next to the code it is about.

What counts and what doesn't:

- **No warning** for stores of `null`, a literal or another static's value, nor for the lambdas
  the C# compiler caches in statics, which you can't move. (`Arena.DebugChecks` finds those when
  the program runs.)
- **A store in a lambda, a local function, an `async` method, an F# closure or a `task { }`**
  counts as the function it's written in.
- **In F#**, a module's `let mutable` and a type's `static let mutable` filled outside the
  module's or type's own initialization warn the same way.

[Caches filled on first use](../memory/run-dotnet-code-in-an-arena.html#caches-filled-on-first-use)
explains the memory side.

In SDK 0.22.0 the error for a `ZeroNativeSource` whose `Feature` names no feature switch
also used ZERO025. That error now has its own code, ZERO029. See
[Write C and assembly](../libraries/write-c-and-assembly.html).

## Code that runs in an interrupt or a signal (ZERO027)

An interrupt handler on a microcontroller runs between any two instructions of the rest of the
program, and so does a signal handler on Linux or macOS. Two things go wrong there that can't go
wrong in ordinary code:

- **Allocating.** If the interrupted code was inside `malloc`, the handler's `malloc` finds the
  heap half changed, and corrupts it.
- **Waiting for a lock.** If the interrupted code holds the lock, it can't let go until the
  handler returns, and the handler waits for it forever.

Neither is visible in the code: `x.ToString()` allocates, and so does a `$"..."` that is turned
into a string; `lock` waits. So the build follows every call a handler makes, into the library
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
to counters, flags and pins, with `Volatile` and `Interlocked` instead of `lock`. This one from the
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

[Build for microcontrollers](../platforms/build-for-microcontrollers.html#the-led-registers-and-interrupts)
shows handlers in a whole program.

### Mark your own methods

`[NoAlloc]` says a method must not allocate. `[NoLock]` says it must not wait for a lock, a sleep
or a fiber switch. Both cover its own code and anything it calls. On a desktop, mark a signal
handler of your own (one you installed with `sigaction` through a P/Invoke): the build doesn't
find it as it finds an interrupt handler. They work in F# too:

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

### Which target it checks against

The library allocates and locks in different places on each target. `lock` waits on a pthread
mutex on Linux, and holds interrupts off on a Pico 2. So the check uses one of five groups.

| Targets | A library's warning starts its chain with |
|---|---|
| Linux, macOS, iOS, Android | `on Linux, macOS, iOS, Android: ...` |
| Windows, UEFI | `on Windows, UEFI: ...` |
| the C64, the Commander X16 | `on the C64, the X16: ...` |
| the microcontrollers | `on the microcontrollers: ...` |
| WebAssembly | `on WebAssembly: ...` |

- **A program** is checked against its own target's group, and checks only its own code.
- **A library** is checked against all five at once, since its code can end up in a program for
  any of them. Its warning names the group the chain is for. A native library (`NativeLib`
  `Shared`), built for one target, is checked as a program is.

### What it can't see

- **A call through a delegate, an interface or a virtual method, or a function pointer** could
  run anything: the check reports it as "calls code the check can't see". Call a static method
  instead. If you know which implementation runs, you can
  [accept that call with `HandlerSafe`](../memory/check-a-method-never-allocates.html#accept-a-call-you-have-checked).
  `#pragma warning disable ZERO027` has no effect because the check runs after compilation.
- **An unresolved handler address** gets a warning where it is attached.
- **A method of another library passed as a handler** is reported too. Mark it
  `[NoAlloc, NoLock]` in its library, which is checked where it's built.
- **Shared state.** Printing a literal from a handler allocates nothing, but if the main program
  was in the middle of printing, the handler's text lands inside its line.
- **Implicit checks.** A failed bounds or null check in an interrupt handler gives the
  handler's own `Catch.Run` a shared exception. Without one, the program stops without
  allocating. In your own signal handler the check can allocate. The build warns about
  constructing an exception explicitly in the program, even when a handler calls a helper
  that throws. Library summaries omit allocations confined to failure paths.

## An arena or list shared between threads (ZERO028)

`List<T>` isn't thread-safe in .NET either, but in .NET a race corrupts only that list. An
[arena](../../concepts/glossary.html#arena), an `ArenaList` or a `Dict` shares memory with
everything else in the arena, so two threads growing one at once can hand out the same bytes
twice. `Arena.DebugChecks` stops a Debug program that does it, when the timing shows it
([Two threads using one arena](../memory/catch-arena-mistakes.html#two-threads-using-one-arena-or-collection)).
The build finds it in the code. Two shapes are reported.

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
parallel query's `Where` or `Select`, adds to, grows, removes from or allocates in the same arena
or collection on every thread, outside a `lock`:

```csharp no-sample
StrDict<int> names = StrDict<int>.Create(s_arena);
Parallel.For(0, 100, names, static (d, i) => d.Set("n", i)); // warns
```

```text
Program.cs(79,9): warning ZERO028: Program.AddsThroughStrDict the body
  given to Parallel.For changes state (StrDict`1::Set -> StrDict`1::Grow
  -> Arena::AllocArray), on every thread at once. ...
```

It follows the body into what it calls, the library included: above, `StrDict` growing into its
arena. The fix is an arena per part of the loop, as
[Give each thread its own arena](../concurrency/run-in-parallel.html#give-each-thread-its-own-arena)
shows, or a `lock` around the change.

What isn't reported:

- **Reading from every thread**, and each thread writing its own item in place
  (`list.Set(i, x)`, a span's `[i]`). That is the usual parallel loop.
- **Fibers, `Task.Run` and `async` code**: they all run on the thread that started them.

What the check doesn't follow:

- a delegate or an interface call;
- a static field, except in the body's own code (a `[ThreadStatic]` one is each thread's own);
- a use in a method called after `Task.RunOnThread`.

It takes any `lock` in both places to be the same lock, and doesn't count `Monitor.TryEnter` or
`SemaphoreSlim` as one.

## The memory safety rules

The C# compiler itself checks more than you may be used to. New projects compile under C# 15's
updated memory safety rules: dereferencing a pointer needs an `unsafe` block, and so does calling
a member marked `unsafe`, such as `Arena.Reset` or `ArenaList.AsSpan`. Those are errors, not
warnings. [The memory safety rules](../../concepts/safety-rules.html) explains them and the errors
you'll see.

F# has no `unsafe` block, so the SDK warns instead (ZERO007) where a function calls an `unsafe`
member without a `[<Safety "why">]` mark
([Say why an unsafe call is safe](../fsharp/write-fsharp.html#say-why-an-unsafe-call-is-safe)).

## Checked temporary scopes

A native SDK build checks [temporary scopes](../memory/temporary-scopes.html)
even without `[NoEscape]`. Two errors stop the build.

- **ZERO035** identifies a possible escape or a read after disposal.
  If a report needs a count, read it before the scope closes and save the number.
- **ZERO036** means the checker cannot verify the scope. A call can retain
  its own allocations even if you only pass it a number. Move logging outside
  the scope. If you need to supply an arena yourself, review the
  [manual lifetime rules](../memory/run-dotnet-code-in-an-arena.html).

**ZERO037** is a warning. A recognized F# request loop will use ordinary
caller storage. The handler still reclaims its request, but the caller's
`let!` continuations can accumulate. Keep only scalar counters and the
handler in the [request loop](../memory/temporary-async.html#await-requests-in-an-f-loop).
To reject a fallback in CI, run `dotnet build -warnaserror:ZERO037`.
Measure the loop too, since indirect calls can go undetected.

The .NET target uses the GC and skips this pass. Direct bflat builds
also bypass it. The pass does not check arbitrary `OpenObjectScope()` calls.

## Checks that prove

The warnings above look for patterns. [DotNetProve](../../concepts/glossary.html#dotnetprove), a
separate tool, proves properties of a method for every input:

- [NoEscape](prove-with-contracts.html#check-row-lifetimes-with-noescape) finds references that
  might outlive an object scope.
- [NoThrow](prove-with-contracts.html#check-for-exceptions-with-nothrow) checks that a method
  throws no exception on valid inputs.

Run both separately with DotNetProve; [State and prove contracts](prove-with-contracts.html) shows
how.

## Other ZERO messages

Other `ZERO` codes are about the project file, native code and code generators. Some stop the
build and some warn; each message names what to change. The page that explains each:

| Code | What it is about | See |
|---|---|---|
| ZERO001 | `TargetFramework` or `TargetFrameworks` in a zero project | [Build errors](../../from-dotnet/port-a-dotnet-program.html#build-errors) |
| ZERO002 | a library built with a newer SDK than the project's | [Share it as a package](../libraries/create-a-library.html#share-it-as-a-package) |
| ZERO003 | an F# program with no entry point | [Write F#](../fsharp/write-fsharp.html) |
| ZERO005 | an F# function a native library can't export | [Build a native library](../fsharp/write-fsharp.html#build-a-native-library) |
| ZERO006 | F#: a `ref struct` state passed by `ref` to `Arena.Scratch` | [Use scratch memory](../memory/use-scratch-memory.html#the-smallest-example) |
| ZERO007 | F#: an `unsafe` call with no `[<Safety>]` mark | [The memory safety rules](#the-memory-safety-rules) |
| ZERO008 | a native library export that uses a struct from another assembly | [Call it from .NET](../libraries/build-a-native-library.html#call-it-from.net) |
| ZERO010 | a C library to link that isn't found | [Where a library is found](../platforms/make-a-game-window.html#where-a-library-is-found) |
| ZERO011 | a `ZeroLinkLibrary` file outside the project, which isn't packed | [Linking: ZeroLinkLibrary](../platforms/make-a-game-window.html#linking-zerolinklibrary) |
| ZERO012, ZERO013 | a `[LibraryImport]` method that can't be made, or needs marshalling | [DllImport and LibraryImport](../platforms/call-c-libraries.html#dllimport-and-libraryimport) |
| ZERO014 | a .NET SDK older than 10.0.400 | [Build errors](../../from-dotnet/port-a-dotnet-program.html#build-errors) |
| ZERO015 | IL that isn't valid, such as F# boxing a span | [What's missing](../fsharp/write-fsharp.html#whats-missing) |
| ZERO016 | a build for .NET that can't go ahead | [Build errors](../../from-dotnet/port-a-dotnet-program.html#build-errors) |
| ZERO017 | a `[Comptime]` type whose static constructor still runs at startup | [Build tables at compile time](../libraries/build-tables-at-compile-time.html#let-the-compiler-compute-it) |
| ZERO018 | `dotnet run` or `dotnet publish` with several targets and none picked | [One target at a time](../platforms/build-for-several-targets.html#one-target-at-a-time) |
| ZERO019 | a member the JSON generator can't serialize | [Serialize JSON](../text/serialize-json.html#options) |
| ZERO020 | a member or type the XML generator can't serialize | [Serialize XML](../text/serialize-xml.html#building-it) |
| ZERO021 | a `ZeroNativeSource` with a target name that isn't one, or a missing file | [Write C and assembly](../libraries/write-c-and-assembly.html#how-it-works-a-switch-decided-at-build-time) |
| ZERO022 | a struct layout the target's compiler can't lay out | [The imports](../platforms/make-a-game-window.html#the-imports) |
| ZERO023 | a `ZeroRun` that isn't `board` or `qemu`, or `board` for a target other than the Pico 2; a `[Comptime]` check that could read only part of the program | [Install and watch it run](../platforms/build-for-microcontrollers.html#install-and-watch-it-run), [Build tables at compile time](../libraries/build-tables-at-compile-time.html) |
| ZERO024 | an F# table that didn't fold at build time; a `[ThreadStatic]` field on .NET that stays each fiber's own | [In F#](../libraries/build-tables-at-compile-time.html#in-f), [What's different on .NET](../platforms/build-for-dotnet.html#whats-different-on.net) |
| ZERO026 | an F# project's own package with C# generators, not marked as an analyzer | [In an F# project](../libraries/generate-code-at-build-time.html#in-an-f-project) |
| ZERO027 | also, for type shapes: a type the build can't write a shape for, or a shape used in the file that declares its type | [In F#](../libraries/walk-a-type-without-reflection.html#in-f) |
| ZERO029 | a `ZeroNativeSource` `Feature` that names no feature switch | [Write C and assembly](../libraries/write-c-and-assembly.html#how-it-works-a-switch-decided-at-build-time) |
| ZERO030 | `-r` or `RuntimeIdentifier` given: pick the target with `ZeroTarget` | [Build for another target](../platforms/build-for-another-target.html) |
| ZERO031 | an F# feature switch getter that can be inlined | [Call a native source](../fsharp/write-fsharp.html#call-a-native-source) |
| ZERO032 | `nint`/`nuint` passed by value to a C64 or X16 import | [The function's name](../libraries/write-c-and-assembly.html#the-functions-name) |
| ZERO033 | a `Marshal.SizeOf` or `OffsetOf` query zero mode can't answer | [The imports](../platforms/make-a-game-window.html#the-imports) |
| ZERO034 | invalid `ZeroReflection` settings, an unsupported query or no candidate types for a run-time lookup | [When a query fails](../libraries/use-reflection.html#when-a-query-fails) |
| ZERO035 | possible temporary escape or use after disposal | [Checked temporary scopes](#checked-temporary-scopes) |
| ZERO036 | unable to verify a temporary scope | [Checked temporary scopes](#checked-temporary-scopes) |
| ZERO037 | an F# request loop can retain continuations | [Checked temporary scopes](#checked-temporary-scopes) |
| ZERO038 | a private or file-local enum or delegate the build can't name: the enum prints its number, and combining two handlers throws | make the type `internal` |

A few numbers name more than one message: ZERO019 is also a `volatile` field on a target where
it doesn't work yet, and ZERO022 also comes from naming a crash trace without the files it needs.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`lib/`, zerocore and the F# libraries get the same checks and more in CI, from `scripts/`. Each
reads the IL, has a `--self-test` of cases it must and must not report, and an `allowed.txt` that
says why each remaining report is fine.

| Script | What it checks |
|---|---|
| `no-alloc` | handlers and `[NoAlloc]`/`[NoLock]` methods, and writes the summaries ZERO027 reads. Inside the library, `[AllocatesOnce]` marks a method that allocates only the first time, which it reports as "allocates on its first use". |
| `static-stores` | statics, as ZERO025 does, and instance fields filled after construction |
| `thread-capture` | ZERO028's rules |
| `exclusivity` | code that keeps a span into a collection while it calls code that may grow it |

`tests/must-not-compile/` holds programs the compiler must refuse. The samples and `lib/` compile
under the same memory safety rules as new projects.
