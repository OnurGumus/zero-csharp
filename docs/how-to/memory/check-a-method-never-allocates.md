---
title: Check that a method never allocates or waits
index: 13
---

# Check that a method never allocates or waits

Some methods must not allocate memory:

- **A method that runs for every frame, sample or request.** A zero program has no garbage
  collector. An object made with `new` outside a
  [scope](../../concepts/glossary.html#object-scope) stays until the program ends, so one
  small allocation in such a method is a leak that grows with every call.
- **A method that an interrupt or a signal can run.** It can start in the middle of another
  allocation, and a second allocation there corrupts the heap.

Reading the method doesn't settle it. The allocation is usually inside something the method
calls: a `ToString`, a list that grows, a helper three calls down.

Mark the method `[NoAlloc]` and the build checks it. It follows every call the method makes,
into your own code and into the library, and warns if any of them can allocate. `[NoLock]`
does the same for waiting: a lock, a sleep, or a switch to another
[fiber](../../concepts/glossary.html#fiber).

```text
  [NoAlloc] Largest()      the method you marked
       |
       v
  Snapshot()               your own helper: the build reads it
       |
       v
  Span.ToArray()           the library: the build knows what it does
       |
       v
  new int[]                an allocation: warning ZERO027 for Largest,
                           naming these calls
```

Both attributes come with the SDK. They need no package and no `using`, and they change
nothing in the program that is built.

## A first example

`Largest` looks as if it only reads an array:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs through-a-helper -->
```csharp
static int[] Snapshot() => s_samples.AsSpan().ToArray();

[NoAlloc]
static int Largest()
{
    int[] copy = Snapshot(); // warns
    int best = 0;
    foreach (int x in copy) if (x > best) best = x;
    return best;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsnoalloc/Program.fs through-a-helper -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
let snapshot () = Array.copy samples

[<NoAlloc>]
let largest () =
    let copy = snapshot () // warns
    let mutable best = 0
    for x in copy do
        if x > best then best <- x
    best
```

`dotnet build` prints a warning for it. This is the C# one:

```text
Program.cs(40,9): warning ZERO027: Program.Largest is marked [NoAlloc] and
allocates: Program.Snapshot: Span.ToArray: System.ReadOnlySpan`1::ToArray:
new ?[]. An interrupt or a signal can come in the middle of malloc, which
the allocation would corrupt. Keep it to fixed memory (static fields,
stackalloc, a RingBuffer made beforehand).
```

Read it in three parts:

| Part | What it says |
|---|---|
| `Program.cs(40,9)` | the first statement of the marked method. The position names the method, not the call: here the call happens to be that statement |
| `Program.Snapshot: Span.ToArray: ...: new ?[]` | the calls that lead to the allocation, ending with what is allocated (`new ?[]` is a new array). The first name is the call to look for in the method |
| the last two sentences | why it matters in an interrupt or a signal handler. For an ordinary method, the first sentence is the finding |

The fix is to stop making the copy:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs in-place -->
```csharp
[NoAlloc]
static int LargestInPlace()
{
    int best = 0;
    foreach (int x in s_samples) if (x > best) best = x;
    return best;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsnoalloc/Program.fs in-place -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
[<NoAlloc>]
let largestInPlace () =
    let mutable best = 0
    for x in samples do
        if x > best then best <- x
    best
```

The build is now silent about it. No warning means the check found no allocation on any
path it can read. [What the check allows](#what-the-check-allows) and [Limits](#limits) say
what that leaves out.

## What counts as allocating

Each of these lines gets the warning:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs first -->
```csharp
[NoAlloc]
static string Label(int frame) => "frame " + frame; // warns
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsnoalloc/Program.fs first -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
[<NoAlloc>]
let label (frame: int) = "frame " + string frame // warns
```

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs allocates -->
```csharp
[NoAlloc]
static void Keep(int x) => s_history.Add(x); // warns

[NoAlloc]
static void KeepInArena(ref ArenaList<int> list, int x)
    => list.Add(x); // warns

[NoAlloc]
static object Boxed(int x) => x; // warns

[NoAlloc]
static string Text(int x) => $"x = {x}"; // warns

[NoAlloc]
static int Three() => Count(1, 2, 3); // warns

static int Count(params int[] values) => values.Length;
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsnoalloc/Program.fs allocates -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
[<NoAlloc>]
let keep (x: int) = history.Add x // warns

[<NoAlloc>]
let boxed (x: int) = box x // warns

[<NoAlloc>]
let text (x: int) = $"x = {x}" // warns

[<NoAlloc>]
let pair (x: int) = [ x; x ] // warns
```

| The code | What the warning names |
|---|---|
| Text made from a number, `"frame " + frame` | `Int32.ToString` |
| `Add` on a `List<T>` | `List.Add: ... new ?[]`: the list may have to grow |
| `Add` on an `ArenaList<T>` | a path that ends in `calloc` or `malloc`: the [arena](../../concepts/glossary.html#arena) may need more memory from the system |
| A value stored as an `object` | `box Int32` |
| An interpolated string kept as a `string` | `new Object[]` in C#, `box Int32` in F# |
| A call with a `params` array | `new Int32[]` |
| A lambda that uses a local variable | `new Program.<>c__DisplayClass...`, the object that holds the variable. This one is reported without a line number |
| An F# list | `FSharpList` |

Two things follow from the table:

- **The check reports what can happen, not what happens in one run.** `Add` is reported even
  when the list has room, because the check doesn't know how full the list is.
- **Memory from an arena counts.** An arena hands out memory from blocks it gets from the
  system, and it may need a new block.

For a collection that a marked method fills, make the storage beforehand, in a static field:
an array written by index, or a `RingBuffer<T>` (in the `Hardware` namespace), whose
`TryWrite` passes both checks.

## What the check allows

This method has no warning:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs allowed -->
```csharp
[NoAlloc]
static int Allowed(int n)
{
    if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
    Span<int> scratch = stackalloc int[16];
    scratch[0] = n;
    s_samples[n & 63] = scratch[0];
    Console.WriteLine($"sample {n}");
    return s_history.Count > 0 ? s_history[0] : 0;
}
```

- **`stackalloc` and spans.** They use the stack or memory that already exists.
- **Arrays and lists made beforehand.** Reading or writing an element allocates nothing.
- **`Console.WriteLine` with an interpolated string, a literal or a number.** The pieces are
  written one after another, and no string is made. Keeping the same text as a `string` does
  allocate, as `Text` above shows.
- **A `throw`.** The code that makes an exception and throws it isn't counted as allocating,
  and neither is a bounds or null check that fails: the program is failing by then. On that
  path only a wait is reported. For a method marked to keep a loop from allocating, that is
  what you want. For code that an interrupt or a signal runs it isn't enough, because the
  exception may still be made, on the heap
  ([Interrupt and signal handlers](#interrupt-and-signal-handlers)).

## Waiting: `[NoLock]`

A method that an interrupt or a signal runs must not wait for a lock. If the code it
interrupted holds that lock, the wait never ends. `[NoLock]` checks for that the same way:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs lock -->
```csharp
[NoLock]
static void AddLocked(int x) { lock (s_gate) s_total += x; } // warns

[NoAlloc, NoLock]
static void AddAtomic(int x) => Interlocked.Add(ref s_total, x);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsnoalloc/Program.fs lock -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
[<NoLock>]
let addLocked x = lock gate (fun () -> total <- total + x) // warns

[<NoAlloc; NoLock>]
let addAtomic (x: int) = Interlocked.Add(&total, x) |> ignore
```

```text
Program.cs(92,36): warning ZERO027: Program.AddLocked is marked [NoLock] and
may wait for a lock: Monitor.Enter: MonitorTable::Enter. If the code it
interrupted holds the lock, it waits forever. Use Volatile and Interlocked
instead.
```

`AddAtomic` carries both attributes and passes both checks. `Interlocked` and `Volatile`
change a value without waiting.

A sleep and a switch to another fiber count as waits too:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs waits -->
```csharp
[NoLock]
static void Pause() => Fiber.Sleep(1); // warns

[NoLock]
static void Turn() => Fiber.Yield(); // warns

[NoLock]
static void Take(SemaphoreSlim permits) => permits.Wait(); // warns
```

## Calls the check can't follow

The check reads code. When a call decides at run time which code runs, there is nothing to
read, and the check says so instead of guessing:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs unseen -->
```csharp
[NoAlloc]
static int Scaled(int x) => s_scale(x); // warns

[NoAlloc]
static int ReadFrom(ISensor sensor) => sensor.Read(); // warns

[NoAlloc]
static void AddHistory()
{
    foreach (int x in s_history) s_total += x; // warns
}
```

```text
Program.cs(111,33): warning ZERO027: Program.Scaled is marked [NoAlloc] and
calls code the check can't see: Func.Invoke, whose code depends on the
object. That code may allocate or wait for a lock; call a static method
instead, or, if it can't do either, suppress ZERO027 there.
```

| The call | The warning ends with |
|---|---|
| Through a delegate | `Func.Invoke, whose code depends on the object` |
| An interface method, or a virtual one | `ISensor.Read, overridable` |
| A method of a type parameter | `... on a type parameter` |
| `foreach` over a `List<T>` | `IDisposable.Dispose on a type parameter`: the hidden call that ends the loop |
| A method of another library | `..., whose code the check doesn't read` |

A call through a function pointer is reported too.

Give the check code it can read. A static method is followed, and a `for` loop with an index
has no hidden call:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs seen -->
```csharp
[NoAlloc]
static int Doubled(int x) => Twice(x);

static int Twice(int x) => x * 2;

[NoAlloc]
static void AddHistoryByIndex()
{
    for (int i = 0; i < s_history.Count; i++) s_total += s_history[i];
}
```

`foreach` over an array is fine, as `LargestInPlace` shows.

The warning's advice to "suppress ZERO027 there" can't be followed for one method:
`#pragma warning disable ZERO027` has no effect, because the check runs after the compiler,
on the compiled program. If one call is fine and can't be changed, move it out of the marked
method, or turn the warning off for the project (the next section).

## Turn it off, or make it an error

| In the project file | What it does |
|---|---|
| `<NoWarn>$(NoWarn);ZERO027</NoWarn>` | hides the warnings |
| `<ZeroHandlersCheck>false</ZeroHandlersCheck>` | doesn't run the check |
| `<WarningsAsErrors>$(WarningsAsErrors);ZERO027</WarningsAsErrors>` | fails the build when a marked method allocates or waits |

The last row makes the mark a rule: a change that adds an allocation to a marked method no
longer builds.

Keep the `$(NoWarn);` and `$(WarningsAsErrors);` in front: they keep what the SDK and the
project already have in those lists. For one build, `-p:ZeroHandlersCheck=false` on the
command line turns the check off. `-p:NoWarn=ZERO027` there would replace the whole list,
and an F# project would then show compiler warnings the SDK hides.

## Interrupt and signal handlers

A method passed to `Interrupts.Attach`, `Board.StartTicks` or `Pin.OnChange` is an interrupt
handler. The build checks each of them as if it carried both attributes, and with it
everything it calls in the program, so nothing needs marking.
[Build for microcontrollers](../platforms/build-for-microcontrollers.html#the-led-registers-and-interrupts)
shows handlers in a whole program.

The build finds a handler by the `&OnTick` written in that call. A handler whose address
goes through a variable, a field or a method of your own first may not be found: mark it
`[NoAlloc, NoLock]` yourself.

A signal handler of your own on a desktop (one installed with `sigaction` through a
P/Invoke) isn't found either. Mark the handler itself `[NoAlloc, NoLock]`: what it calls is
then checked with it. An unmarked handler isn't checked at all, and marking only the
methods it calls leaves its own code unchecked.

**Don't throw in a handler.** The check doesn't count a `throw` or a failed check, but the
heap can still be used on that path:

| In | A failed bounds or null check | `throw new ...` |
|---|---|---|
| an interrupt handler | ends the program without making its exception | makes its exception, on the heap |
| a signal handler of your own | makes its exception, on the heap | makes its exception, on the heap |

If the handler interrupted the program in the middle of an allocation, making that exception
can corrupt the heap or hang, instead of ending the program with its message. So write no
`throw` in code a handler runs, and in a signal handler test an index before using it.

## Limits

- **A program is checked against one of four builds of the library.** The library allocates
  and waits in different places on each: `lock` waits on a mutex on Linux and holds
  interrupts off on a Pico 2.

  | The program's target | Checked against the library as built for |
  |---|---|
  | Linux, macOS, iOS, Android | the desktops |
  | Windows, UEFI | Windows |
  | The Commodore 64, the Commander X16 | the C64 |
  | Pico 2, Uno R4 | the microcontrollers |
  | WebAssembly, DOS, RISC-V | the desktops, though they build with another one |

  So on WebAssembly, DOS and RISC-V a warning can name a path the target doesn't have, and
  the check can miss one that only that target has.
- **A library is checked against all four at once**, when the library is built. Its
  warnings name the targets a path is for. A
  [native library](../libraries/build-a-native-library.html) (`NativeLib` `Shared`), which
  is built for one target, is checked as a program is.
- **A program's check reads the program and the SDK's library.** A call into another library
  is reported as code the check doesn't read. Mark that method in its own library, where
  that library's build checks it.
- **Builds for .NET aren't checked.** With `ZeroTarget=dotnet` the program runs on .NET's own
  library, which this check doesn't know.
- **Static constructors aren't followed.**
- **A native function is trusted unless the check knows its name.** A P/Invoke of your own
  is reported only when it imports a function the check knows to allocate or to wait, such
  as `malloc`. Another C function that allocates passes unseen.
- **If the check can't read the compiled program, it is skipped**, and the build goes on
  without the warning.
- **It doesn't see shared state.** Printing from a handler allocates nothing, but the text
  can land in the middle of a line the main program was printing.

## Check at run time as well

`[NoAlloc]` covers every path at build time, and refuses what it can't read. Two run-time
checks cover the other side: they measure what one run really allocated, through delegates
and interfaces too.

| You want | Use |
|---|---|
| Every path of a method checked when it is built | `[NoAlloc]`, this page |
| A stretch of code that stops the program if it allocates on the heap | `GuardHeapAllocations` in [Test memory usage](test-memory-usage.html#catch-an-accidental-heap-allocation) |
| A loop checked for growth over many rounds | `AssertNoGrowth` in [Test memory usage](test-memory-usage.html#check-a-repeated-operation) |
| A proof that a method follows its contract | [Prove with contracts](../errors/prove-with-contracts.html) |

[Check at build time](../errors/check-at-build-time.html) lists the other warnings the build
gives.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The attributes are in `lib/NoAlloc.cs`. zerocore has internal copies for its own code.
- `scripts/no-alloc/check.sh` checks `lib/` and zerocore's own marked methods and handlers,
  and writes the summaries of what each public method allocates. The SDK's check reads those
  summaries, so a change to what a public method allocates changes what users are warned
  about.
- The examples on this page are `sdk/test/fixtures/csnoalloc` and
  `sdk/test/fixtures/fsnoalloc`. The SDK test `handlers_that_allocate` builds them and
  checks that exactly the lines marked `// warns` get the warning.
