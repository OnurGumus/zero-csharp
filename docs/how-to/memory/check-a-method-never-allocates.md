---
title: Check that a method never allocates or waits
index: 13
---

# Check that a method never allocates or waits

A game checks its highest score every frame. The answer is a single number.
Then someone changes a helper to copy the scores before looking at them.
The answer stays correct, but the game starts creating 60 arrays a second.

In zero mode a new array on the ordinary heap stays allocated. You could
[test for growth](test-memory-usage.html) after a few frames. You can also
ask the build to warn you as soon as the copy appears. This is useful
even when you never run the game during a build.

For an interrupt handler the stakes are different. It could interrupt
another allocation halfway through and damage the heap by starting its own.

Reading the method doesn't settle it. The allocation is usually inside something the method
calls: a `ToString`, a list that grows, a helper three calls down.

Mark the method `[NoAlloc]`. In zero mode the SDK follows calls into your code and the
library. It warns when it finds a possible allocation or a call it can't follow. That includes
allocations that an [arena](#arenas-scopes-and-collections) will free at the end of a frame.
`[NoLock]`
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
| `Program.cs(40,9)` | the statement that calls `Snapshot` in the marked method. For a compiler-generated allocation before the first visible statement, the SDK uses the first source position available |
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

This loop gets no warning. No warning means the check found no allocation on any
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
| `Add` on an `ArenaList<T>` | the list can initialize a thread record (`calloc`) or grow its buffer |
| A value stored as an `object` | `box Int32` |
| An interpolated string kept as a `string` | `new Object[]` in C#, `box Int32` in F# |
| A call with a `params` array | `new Int32[]` |
| A lambda that uses a local variable | `new Program.<>c__DisplayClass...`, the object that holds the variable. This one is reported without a line number |
| An F# list | `FSharpList` |

Two things follow from the table:

- **The check reports what can happen, not what happens in one run.** `Add` is reported even
  when the list has room, because the check doesn't know how full the list is.
- **Freeing the memory later makes no difference.** A temporary array still counts even if
  an object scope frees it before the method returns.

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
    if (n < 0) return 0;
    Span<int> scratch = stackalloc int[16];
    scratch[0] = n;
    s_samples[n & 63] = scratch[0];
    Console.WriteLine($"sample {n}");
    return s_history.Count > 0 ? s_history[0] : 0;
}
```

- **`stackalloc` and spans.** They use the stack or memory that already exists.
- **Arrays and `List<T>`s made beforehand.** Reading or writing an element allocates nothing.
  An `ArenaList<T>` is different ([Arenas, scopes and collections](#arenas-scopes-and-collections)).
- **`Console.WriteLine($"sample {n}")` with an `int`.** The pieces are written one after
  another. Keeping the same text as a string allocates, as `Text` above shows. The overload
  matters too. Printing a `double` can warn even when the output goes straight to the console.
- **Implicit checks.** The build notes where a marked method assumes successful array
  bounds or checked arithmetic operations. It cannot prove that every index is valid.
  A failure can allocate an exception outside an interrupt. The checker does warn about
  `throw new` in your code, including an exception built in a helper.

## Arenas, scopes and collections

A frame can allocate temporary objects, free them all and finish with zero heap growth.
The loop that moves each particle can go further and use only the memory it receives.
Check those two requirements separately.

| What you want to check | What to do |
|---|---|
| The loop works on existing storage | Mark the loop `[NoAlloc]` and pass it a span. |
| A frame leaves the arena no fuller or larger and allocates no objects on the heap | Wrap a warmed-up frame in [`arena.AssertNoGrowth()`](test-memory-usage.html#check-a-repeated-operation). |
| A frame may grow the arena but must keep objects off the heap | Use [`Arena.GuardHeapAllocations()`](test-memory-usage.html#catch-an-accidental-heap-allocation) on the thread or fiber running it. |

Here the particles already live in an `ArenaList<Particle>`. `Frame` gets a view of them
and passes it to `Step`. Changes through the span update the list in place.

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs frame -->
```csharp
struct Particle { public int X, Dx; }

// The SDK checks this loop at build time.
[NoAlloc]
static void Step(Span<Particle> particles)
{
    foreach (ref Particle p in particles) p.X += p.Dx;
}

// In a test, check a frame after warming up the list.
static void Frame(Arena arena, ref ArenaList<Particle> particles)
{
    using var check = arena.AssertNoGrowth();
    Span<Particle> all;
    // SAFETY: the list and its arena stay intact until Step returns.
    unsafe { all = particles.AsSpan(); }
    Step(all);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsnoalloc/Program.fs frame -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
[<Struct>]
type Particle = { mutable X: int; Dx: int }

// The SDK checks this loop at build time.
[<NoAlloc>]
let step (particles: Span<Particle>) =
    for i in 0 .. particles.Length - 1 do
        particles[i].X <- particles[i].X + particles[i].Dx

// In a test, check a frame after warming up the list.
[<Safety "the list and its arena stay intact until step returns">]
let frame (arena: Arena) (particles: byref<ArenaList<Particle>>) =
    use _ = arena.AssertNoGrowth()
    step (particles.AsSpan())
```

If someone adds a call to `ToString()` on a coordinate inside `Step`, the next build warns.
`Frame` stays unmarked because even `AsSpan()` can reach code that initializes a thread
record. While the span is in use, keep the list intact and leave the arena open without
resetting it.

When a frame opens a [scope](run-dotnet-code-in-an-arena.html), put the growth check
**outside** the scope so it runs after the temporary objects have been freed. In zero mode
the check includes object heap allocations by other threads, so keep them idle during the
test. To measure just the object heap over many frames, compare
[`GC.GetTotalAllocatedBytes()` before and after the loop](run-dotnet-code-in-an-arena.html#or-reset-the-arena-yourself).
That counter misses growth inside the arena.

### Why a list read can warn

These three methods all get ZERO027 on a desktop. Each has a different
reason.

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs arena-marked -->
```csharp
// Reading a list that was made beforehand is reported too.
[NoAlloc]
static void StepInList(ref ArenaList<Particle> particles)
{
    for (int i = 0; i < particles.Count; i++)
    {
        Particle p = particles.Get(i); // warns
        p.X += p.Dx;
        particles.Set(i, p);
    }
}

[NoAlloc]
static int Temporary(Arena frame)
{
    Span<int> work;
    // SAFETY: work isn't used after the arena is reset.
    unsafe { work = frame.AllocSpan<int>(16); } // warns
    return work.Length;
}

[NoAlloc]
static int InScratch() // the lambda's delegate is made on first use
    => Arena.Scratch(static (scoped ScratchScope scratch) // warns
        => scratch.AllocSpan<int>(32).Length);
```

- **`StepInList`** reads an item with `Get`. The list's debug checks can ask for the
  current thread's identity. Setting up its record for the first time can call `calloc`.
  The same path is reachable from `Set`, `AsSpan`, `Clear`, `OpenScope` and
  `OpenObjectScope`. Reading `arena.Used` passes.
- **`Temporary`** requests space. `AllocSpan` can reach `Arena.AddBlock` and `malloc`.
  The check doesn't know which arena the caller supplied, so it warns even for an arena
  backed by a fixed buffer.
- **`InScratch`** creates a delegate on first use. Even with a cached delegate,
  [`Arena.Scratch`](use-scratch-memory.html) can allocate a scratch arena. The check
  also cannot see what a delegate passed in by the caller does. Put the mark on the
  loop that uses the scratch span.

### Other library calls

These are results for a desktop build. A warning can mean that a library call reaches
code the check can't follow, such as a comparer. It doesn't tell you how many bytes a
particular call allocated.

| Operation | Passes | Warns |
|---|---|---|
| Read an item | An array, a span or a `List<T>` | `ScratchList<T>` by index and `Dict<int, T>.TryGet` on first use, `Dictionary.TryGetValue` with a possible custom comparer |
| Work on a span of `int` | `CopyTo`, `Fill`, `Clear`, `BinarySearch(3)`, `IndexOf(3)`, `SequenceEqual` | `Sort()` can initialize the default comparer on first use |
| Read a string | `==`, `Length`, indexing, `IndexOf('x')`, `Contains("ab")`, `switch`, `StartsWith("ab", StringComparison.Ordinal)` | `IndexOf("ab")`, `StartsWith("ab")` with the current culture, `Trim` |
| Work with text spans | `StartsWith("ab")`, `IndexOf('x')`, `SequenceEqual` and `Trim` on a span of `char` | `int.TryParse` and `int.TryFormat` reach culture-specific code |
| Print a number | `Console.WriteLine($"n = {n}")` for an `int` | Printing a `double` directly or in a hole, or a `ulong` directly |

`Math.Sqrt`, `Math.Sin` and the span overloads of `TensorPrimitives.Multiply`, `Sum`, `Dot`
and `SoftMax` pass too. `Str.Format` and `StrBuilder.Append(int)` can grow an arena buffer.
A [query](query-data.html#check-that-a-loop-allocates-nothing) with a `static` lambda
can warn about the delegate created on first use.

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
```

```text
Program.cs(111,33): warning ZERO027: Program.Scaled is marked [NoAlloc] and
calls code the check can't see: Func.Invoke, whose code depends on the
object. That code may allocate or wait for a lock. Call a static method
if possible.
```

| The call | The warning ends with |
|---|---|
| Through a delegate | `Func.Invoke, whose code depends on the object` |
| An interface method, or a virtual one | `ISensor.Read, overridable` |
| A method of a type parameter | `... on a type parameter` |
| A method of another library | `..., whose code the check doesn't read` |

A call through a function pointer is reported too.

The checker follows a static method. It can also resolve the call to
`List<T>.Enumerator.Dispose` at the end of a `foreach` over a concrete list.

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs seen -->
```csharp
[NoAlloc]
static void AddHistory()
{
    foreach (int x in s_history) s_total += x;
}

[NoAlloc]
static int Doubled(int x) => Twice(x);

static int Twice(int x) => x * 2;

[NoAlloc]
static void AddHistoryByIndex()
{
    for (int i = 0; i < s_history.Count; i++) s_total += s_history[i];
}
```

### Accept a call you have checked

When you know which implementation runs, put `HandlerSafe` on the method that
makes the call. Give a reason and the exact `Type.Member` in the warning.

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs accepted -->
```csharp
[NoAlloc, HandlerSafe("Only Seven is passed here", "ISensor.Read")]
static int ReadSeven(ISensor sensor) => sensor.Read();
```

In F# the same mark is `[<HandlerSafe("Only Seven is passed here", "ISensor.Read")>]`.
The SDK trusts the reason. It applies to every call with that display name in this
method, including overloads. Use a small helper to isolate one call. Other methods
and other calls still get checked. A blank reason has no effect.

The mark accepts an indirect call or a library cost reported as `on first use`.
For example, accept `ArenaList.Get` only if the thread record is ready on every
thread that will run the method. A known allocation that can recur, a lock and a
`new` in the method still warn. A compiler pragma has no effect because the SDK
reads the compiled program.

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

The build follows a direct address, a local in the same basic block, a static
readonly field or a helper returning a known address. If it cannot resolve the
address, it warns at the attachment. Mark the handler itself in that case.

A signal handler of your own on a desktop (one installed with `sigaction` through a
P/Invoke) isn't found either. Mark the handler itself `[NoAlloc, NoLock]`: what it calls is
then checked with it. An unmarked handler isn't checked at all, and marking only the
methods it calls leaves its own code unchecked.

**Don't throw in a handler.** Constructing the exception happens before the throw.
Library argument failures and implicit checks can also matter.

| In | A failed bounds or null check | `throw new ...` |
|---|---|---|
| an interrupt handler | its own [`Catch.Run`](../errors/recover-from-errors.html#what-it-doesnt-catch) gets a shared exception, otherwise the program ends | makes its exception, on the heap |
| a signal handler of your own | makes its exception, on the heap | makes its exception, on the heap |

If the handler interrupted the program in the middle of an allocation, making that exception
can corrupt the heap or hang, instead of ending the program with its message. So write no
`throw` in code a handler runs, and in a signal handler test an index before using it.

## Limits

- **A program is checked against one of five builds of the library.** The library allocates
  and waits in different places on each: `lock` waits on a mutex on Linux and holds
  interrupts off on a Pico 2.

  | The program's target | Checked against the library as built for |
  |---|---|
  | Linux, macOS, iOS, Android | the desktops |
  | Windows, UEFI | Windows |
  | The Commodore 64, the Commander X16 | the C64 |
  | Pico 2, Uno R4 | the microcontrollers |
  | WebAssembly | WebAssembly |

  DOS and RISC-V are built with the repository scripts. They are outside the SDK's
  supported `ZeroTarget` list.
- **A library is checked against all five at once** when the library is built. Its
  warnings name the targets a path is for. A
  [native library](../libraries/build-a-native-library.html) (`NativeLib` `Shared`), which
  is built for one target, is checked as a program is.
- **A program's check reads the program and the SDK's library.** A call into another library
  is reported as code the check doesn't read. Mark that method in its own library, where
  that library's build checks it.
- **Builds for .NET aren't checked.** With `ZeroTarget=dotnet` the program runs on .NET's own
  library. The build prints a skip notice.
- **Static constructors aren't followed.**
- **A native function is trusted unless the check knows its name.** A P/Invoke of your own
  is reported only when it imports a function the check knows to allocate or to wait, such
  as `malloc`, `calloc`, `realloc`, `strdup` or `mmap`. Another C function that allocates passes unseen.
- **If the checker cannot read the program or its summary**, the build explains
  why ZERO027 was skipped. The next build tries again.
- **It doesn't see shared state.** Even if printing from a handler passes the check, the
  text can land in the middle of a line the main program was printing.

## Check at run time as well

`[NoAlloc]` checks the paths it can read at build time. Run-time checks measure what a
particular run allocated, including calls through delegates and interfaces.

| You want | Use |
|---|---|
| A build warning for a possible allocation | `[NoAlloc]`, this page |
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
