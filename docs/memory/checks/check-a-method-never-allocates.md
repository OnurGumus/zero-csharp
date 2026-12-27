---
title: Check that a method never allocates or waits
index: 5
---

# Check that a method never allocates or waits

Some methods should never allocate memory. One example is the work a game does for every frame. In a
zero program there is no garbage collector, so an array made in every frame stays in memory until the
program ends. Another example is code that runs in a hardware interrupt, where an allocation can
damage the heap.

It is hard to see this by reading the method, because the allocation is usually inside something it
calls. So you can ask the build to look. Mark the method with `[NoAlloc]`, and `dotnet build` warns you
if the method, or anything it calls, may allocate. A second mark, `[NoLock]`, does the same for
waiting. Both work in C# and F#. They come with the SDK and need no package and no `using`.

## A first example

This method looks for the largest number in an array. It calls a helper, `Snapshot`, which copies the
array first. (`s_samples` in C#, or `samples` in F#, is a static array of 64 numbers.)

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

`Largest` itself has no `new` in it. But `Snapshot` makes an array, so `dotnet build` prints a warning
for `Largest`. This is the one for C#:

```text
Program.cs(40,9): warning ZERO027: Program.Largest is marked [NoAlloc] and
allocates: Program.Snapshot: Span.ToArray: System.ReadOnlySpan`1::ToArray:
new ?[]. An interrupt or a signal can come in the middle of malloc, which
the allocation would corrupt. Keep it to fixed memory (static fields,
stackalloc, a RingBuffer made beforehand).
```

The build found it by following the calls, one after the other:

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
  new int[]                an allocation: warning ZERO027 for Largest
```

You can read the same steps in the warning:

| Part | What it says |
|---|---|
| `Program.cs(40,9)` | the place in the marked method where the first call is. For an allocation that the compiler added before the first statement, it is the first place in the method that the SDK knows |
| `Program.Snapshot: Span.ToArray: ...: new ?[]` | the calls, one by one. The first is the one to look for in your method. The last says what is allocated: `new ?[]` is a new array |
| the last two sentences | why this matters in an interrupt. For an ordinary method you can ignore them |

**Fix:** don't make the copy. Read the array directly:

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

This version gives no warning, so the check found no allocation in anything it can read. It is only a
check: the marks change nothing in the program that is built.

## What counts as allocating

Everything that takes new memory counts. Often you don't see it in the source, because there is no
`new`. Each of these lines gets the warning:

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

This is what happens in each of them, and what the warning says:

| The code | What the warning names | Why it allocates |
|---|---|---|
| `"frame " + frame` | `Int32.ToString`, or `box Int32` in F# | the number becomes a string first |
| `Add` on a `List<T>` | `List.Add: ... new ?[]` | a full list needs a bigger array |
| `Add` on an `ArenaList<T>` | `ArenaList.Add: ... calloc` | the list may have to grow, or set up a record for the thread |
| an `int` stored as an `object` | `box Int32` | the number is put into an object ("boxing") |
| `$"x = {x}"` kept as a `string` | `new Object[]` in C#, `box Int32` in F# | the pieces are collected before the text is made |
| a call with `params int[]` | `new Int32[]` | the compiler makes an array for the arguments |
| a lambda that uses a local variable | `new Program.<>c__DisplayClass...` | the compiler makes an object that holds the variable. This warning has no line number |
| an F# list, `[ x; x ]` | `FSharpList` | each element of an F# list is an object |

Two things may surprise you:

- **The check tells you what can happen, not what happens each time.** `Add` allocates only when the
  list is full. The build can't know how full it will be, so it always warns.
- **Freeing the memory later makes no difference.** An array still counts if a scope frees it before
  the method returns.

If a marked method has to store things, make the storage beforehand and keep it in a static field. An
array that you write to by index works. So does a `RingBuffer<T>`, a queue of fixed size in the
`Hardware` namespace: its `TryWrite` passes both checks.

<a id="what-the-check-allows"></a>

## What is allowed

This method gives no warning:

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

- **`stackalloc` and spans.** They use the method's own stack, or memory that exists already.
- **Reading and writing an array or a `List<T>` that was made beforehand,** as long as the list doesn't
  have to grow. (An `ArenaList<T>` is different:
  [Use library calls in such a method](#use-library-calls-in-a-method-that-never-allocates) says why.)
- **Printing an `int` with `Console.WriteLine($"sample {n}")`.** The console writes the pieces one after
  the other and never makes the whole string. Not every type is like this: printing a `double` does
  give the warning.

One more thing is allowed, although it could allocate: an array index, or checked arithmetic. If the
index is wrong, the program makes an exception, and that is an object. The build doesn't warn about
it, because it can't know which indexes are right. It prints a note that says so:

```text
ZERO027: Program.LargestInPlace assumes successful checks (array bounds). A
failed check can allocate an exception outside an interrupt.
```

A `throw new ...` that you write yourself does give the warning, also when it is in a helper.

<a id="calls-the-check-cant-follow"></a>

## Calls that the check can't follow

The check reads code. With some calls it is decided only while the program runs which code will be
called: a call through a delegate, for example, or through an interface. Then there is nothing to
read, and the check tells you:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs unseen -->
```csharp
[NoAlloc]
static int Scaled(int x) => s_scale(x); // warns

[NoAlloc]
static int ReadFrom(ISensor sensor) => sensor.Read(); // warns
```

```text
Program.cs(115,33): warning ZERO027: Program.Scaled is marked [NoAlloc] and
calls code the check can't see: Func.Invoke, whose code depends on the
object. That code may allocate or wait for a lock. Call a static method
if possible.
```

| The call | What the warning says |
|---|---|
| through a delegate | `Func.Invoke, whose code depends on the object` |
| to an interface method, or a virtual one | `ISensor.Read, overridable` |
| to a method of a type parameter | `... on a type parameter` |
| to a method of another library | `..., whose code the check doesn't read` |

A call through a function pointer is reported too.

The checker can follow a static call such as `Twice`. A `foreach` over
`List<T>` has another cost. The compiler generates a `finally` for the
enumerator. The first `try` or `finally` that a program enters can
allocate storage for an out-of-memory exception. The SDK warns
on targets with this setup cost. On desktop targets another thread may
still be installing the fault handler, so the SDK also checks for a wait.
Accepting the first allocation with `HandlerSafe` leaves the `[NoLock]`
warning in place. Indexing the list avoids the generated handler.

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs seen -->
```csharp
[NoAlloc]
static void AddHistory()
{
    foreach (int x in s_history) s_total += x; // warns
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

Sometimes you know which code will run, and that it doesn't allocate. Then say so with `HandlerSafe`, on
the method that makes the call. The first text is your reason. The second is the name of the call,
exactly as the warning gives it:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs accepted -->
```csharp
[NoAlloc, HandlerSafe("Only Seven is passed here", "ISensor.Read")]
static int ReadSeven(ISensor sensor) => sensor.Read();
```

In F# it is `[<HandlerSafe("Only Seven is passed here", "ISensor.Read")>]`.

The SDK doesn't check your reason, but an empty one has no effect. The mark covers every call with that
name in this one method. If only one of several such calls is safe, put it in a small helper of its own.

You can accept two kinds of finding: a call the check can't follow, and a cost of a library call that the
warning describes as `on first use`. You can't accept an allocation that can happen again and again, a
lock, or a `new` in the method itself. `#pragma warning disable` has no effect either, because the SDK
reads the program after it has been compiled.

<a id="waiting-nolock"></a>

## Check that a method never waits

`[NoLock]` is for a method that must not stop and wait. The warning is the same, ZERO027. These lock an
object, and wait in other ways:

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

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs waits -->
```csharp
[NoLock]
static void Pause() => Fiber.Sleep(1); // warns

[NoLock]
static void Turn() => Fiber.Yield(); // warns

[NoLock]
static void Take(SemaphoreSlim permits) => permits.Wait(); // warns
```

```text
Program.cs(96,36): warning ZERO027: Program.AddLocked is marked [NoLock] and
may wait for a lock: Monitor.Enter: MonitorTable::Enter. If the code it
interrupted holds the lock, it waits forever. Use Volatile and Interlocked
instead.
```

`Fiber.Sleep`, `Fiber.Yield` and `SemaphoreSlim.Wait` count because they let another
[fiber](../../reference/glossary.html#fiber) run, and return only later.

**Fix:** if you only change a number, use `Interlocked`, as `AddAtomic` does. It changes the value in one
step, so it doesn't need a lock. `AddAtomic` has both marks and passes both checks.

<a id="turn-it-off-or-make-it-an-error"></a>

## Make it an error, or turn it off

Put one of these in a `<PropertyGroup>` of the project file:

| You want | Write |
|---|---|
| the build to fail when a marked method allocates or waits | `<WarningsAsErrors>$(WarningsAsErrors);ZERO027</WarningsAsErrors>` |
| to hide the warnings | `<NoWarn>$(NoWarn);ZERO027</NoWarn>` |
| to skip the check | `<ZeroHandlersCheck>false</ZeroHandlersCheck>` |

Keep the `$(WarningsAsErrors);` and the `$(NoWarn);`. They keep what is in those lists already.

To skip the check for one build only, use `-p:ZeroHandlersCheck=false` on the command line. Don't use
`-p:NoWarn=ZERO027` there. It replaces the whole list, and an F# project then shows compiler warnings
that the SDK normally hides.

## Interrupt and signal handlers

An interrupt handler is a method that the hardware calls, at any moment, in the middle of whatever the
program is doing. If the program was just allocating memory, and the handler allocates too, the heap is
damaged. If the program holds a lock and the handler waits for the same lock, it waits forever.

So the build checks every interrupt handler as if it had both marks. These are the methods you pass to
`Interrupts.Attach`, `Board.StartTicks` or `Pin.OnChange`. You don't have to mark anything. If the
build can't find out which method you passed, it warns at that call. Mark the handler yourself then.

**A signal handler on a desktop isn't found.** That is a method you install by calling the C function
`sigaction`. Mark it `[NoAlloc, NoLock]` yourself. Mark the handler and not only the methods it calls,
because otherwise its own code isn't checked.

**Don't throw in a handler.** Making the exception takes memory:

| In | A wrong index or a null reference | `throw new ...` |
|---|---|---|
| an interrupt handler | uses an exception that exists already. A [`try` with a `catch`](../../errors/recover-from-errors.html) inside the handler gets it, and without one the program ends | makes an exception on the heap |
| a signal handler of your own | makes an exception on the heap | makes an exception on the heap |

If the handler interrupted an allocation, making that exception can damage the heap, or the program can
hang in place of ending with a message. So write no `throw` in code that a handler runs. In a signal
handler, also test an index before you use it.

## Limits

- **Static constructors aren't checked.**
- **C functions are trusted.** If you call one of your own through a P/Invoke, the check warns only if it
  knows the name as one that allocates or waits, such as `malloc`, `calloc`, `realloc`, `strdup` or
  `mmap`. Any other C function that allocates isn't noticed.
- **Other libraries aren't read.** A call into another library is reported as code that the check doesn't
  read. Mark the method in that library; its own build then checks it.
- **Builds for .NET aren't checked.** With `ZeroTarget=dotnet` the program uses .NET's own library. The
  build prints a note that it skipped the check.
- **Shared data isn't checked.** If a handler prints, the check may be satisfied, and the text can still
  land in the middle of a line that the main program is printing.
- **If the check can't read the program,** the build says why ZERO027 was skipped, and tries again at the
  next build.

The library allocates and waits in different places on different systems. A `lock`, for example, uses a
lock of the system on Linux, and switches interrupts off on a Pico 2. So your program is checked against
the library for its own target:

| The program's target | Checked against the library for |
|---|---|
| Linux, macOS, iOS, Android | the desktops |
| Windows, UEFI | Windows |
| the Commodore 64, the Commander X16 | the C64 |
| Pico 2, Uno R4 | the microcontrollers |
| WebAssembly | WebAssembly |

If you build a library, it is checked against all five, and each warning says which targets it is about.
A [native library](../../guides/libraries/build-a-native-library.html) (`NativeLib` set to `Shared`) is built for one
target, so it is checked like a program. DOS and RISC-V programs are built with the repository's scripts
and not with the SDK, so they aren't in this table.

## Check while the program runs, too

`[NoAlloc]` looks at the code. Other checks look at what a run of the program really does, so they also
see what happens behind a delegate or an interface:

| You want | Use |
|---|---|
| a build warning when a method may allocate | `[NoAlloc]`, this page |
| the program to stop when a piece of code allocates on the heap | [`GuardHeapAllocations`](test-memory-usage.html#catch-an-accidental-heap-allocation) |
| a test to fail when one pass of a loop leaves memory behind | [`AssertNoGrowth`](test-memory-usage.html#check-a-repeated-operation) |
| a proof that a method does what its contract says | [Prove with contracts](../../errors/prove/prove-with-contracts.html) |

[Let the build check your code](../../errors/check-at-build-time.html) describes the other warnings of the
build.

## Use library calls in a method that never allocates

You marked a method with `[NoAlloc]`, and the build warns about a library call that looks harmless, such
as reading an item of an `ArenaList`. This part explains why, shows how to write the method so that the
warning goes away, and lists common library calls with and without a warning.

<a id="arenas-scopes-and-collections"></a>

### Work on an arena's data

An [arena](../../reference/glossary.html#arena) is a block of memory that is freed all at once. Taking
memory from an arena counts as allocating, even if the arena is emptied after every frame. Even reading
from an arena's list can give the warning.

The solution is to split the work in two. One method gets the data out of the arena as a
[span](../../reference/glossary.html#span), a view of the items that needs no memory of its own. A second
method does the work on the span, and that is the one you mark.

Here the particles of a game are in an `ArenaList<Particle>`. `Frame` gets the span, and `Step` moves
every particle. Because a span is a view, `Step` changes the items in the list itself:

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

`Step` gives no warning. If somebody later adds a call to `ToString()` in its loop, the next build warns.

`Frame` isn't marked, because `AsSpan()` would give a warning there. It has a check of another kind:
`AssertNoGrowth` stops the program if the frame leaves the arena fuller than it was. It works while the
program runs, so use it in a test ([Test memory usage](test-memory-usage.html)). While `Step` works on the
span, nothing may add to the list or reset the arena, because then the span would refer to memory that
the list no longer uses.

If a frame opens a [scope](../../reference/glossary.html#scope) for its temporary data, put `AssertNoGrowth`
outside the scope. The scope then ends first and frees the data, and the check comes after it.

#### Why reading a list gives a warning

These three methods all get the warning in a program for a desktop. Each has a different reason:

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

- **`StepInList` reads an item of the list.** In a Debug build, `Get` can test whether another thread is
  using the list. For that it has to know which thread it is on, and the first time, it allocates a small
  record for the thread. `Set`, `AsSpan`, `Clear`, `OpenScope` and `OpenObjectScope` can do the same.
  Reading `arena.Used` doesn't.
- **`Temporary` takes memory from an arena.** If the arena is full, it asks the system for more. The check
  can't know how full the arena is, so it warns even if the arena has a fixed size.
- **`InScratch` uses [scratch memory](../arenas/use-scratch-memory.html).** The lambda becomes an object the first
  time the line runs. `Arena.Scratch` itself may also have to create its arena. Mark the method that works
  on the span from the scratch memory, and not the one that calls `Arena.Scratch`.

The fix for all three is the same as above: give the marked method a span.

<a id="other-library-calls"></a>

### Common library calls

This table is for a program for a desktop. "Warns" doesn't always mean that the call allocates each time.
It can also mean that the call uses code that the check can't follow, such as a comparer or a culture that
is chosen while the program runs.

| You want to | No warning | Warning |
|---|---|---|
| read an item | an array, a span or a `List<T>` by index | `ScratchList<T>` by index, `Dict<int, T>.TryGet`, `Dictionary.TryGetValue` |
| work on a span of `int` | `CopyTo`, `Fill`, `Clear`, `BinarySearch(3)`, `IndexOf(3)`, `SequenceEqual` | `Sort()` |
| look into a string | `==`, `Length`, an index, `IndexOf('x')`, `Contains("ab")`, `switch`, `StartsWith("ab", StringComparison.Ordinal)` | `IndexOf("ab")` and `StartsWith("ab")`, which use the current culture, and `Trim` |
| look into a span of `char` | `StartsWith("ab")`, `IndexOf('x')`, `SequenceEqual`, `Trim` | `int.TryParse`, `int.TryFormat` |
| print a number | `Console.WriteLine($"n = {n}")` with an `int` | a `double`, or a `ulong` given directly to `Console.WriteLine` |
| put text together | | `Str.Format`, `StrBuilder.Append(int)`: their memory in the arena may have to grow |
| calculate | `Math.Sqrt`, `Math.Sin`, and `TensorPrimitives.Multiply`, `Sum`, `Dot` and `SoftMax` on spans | |
| run a [query](../collections/query-data.html) | | `Where` and `Select` with a `static` lambda: the lambda becomes an object the first time |

Some of these happen only once, at the first call. The warning then has the words `on first use`. If you
make sure that the first call happens before the marked method runs, you can
[accept it with `HandlerSafe`](#accept-a-call-you-have-checked). For
`ArenaList.Get`, that first call is needed on every thread that will run the method.

If a call isn't in the table, try it: mark a small method that makes the call, and build.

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

The fixture `sdk/test/fixtures/csnoalloc` has a small method for the calls in the table, and
the SDK test `handlers_that_allocate` checks which of them get the warning.
