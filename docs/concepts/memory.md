---
title: Memory without a GC
index: 2
---

# Memory without a GC

Suppose a café takes 500 orders every lunch. The cook needs each list of
dishes until the order is served. By closing time the café needs just one
number for its records, the total dishes sold.

In an ordinary .NET program, the garbage collector eventually reclaims lists
the program can no longer reach. In [zero mode](glossary.html#zero-mode),
dropping the last reference to a list on the heap leaves its memory allocated.
Repeat that for a week and 3,500 lists are taking up space.

**When do you last need the data?** That question tells you where to put it.

| Data | Last use | Where it can live |
|---|---|---|
| Menu loaded once | When the till shuts down | Ordinary objects on the heap |
| Orders for this lunch | When the last dish is served | A scope that stays open until the last dish is served |
| A copy to sort for the report | When the calculation returns | Scratch memory |
| The total | When you close the books | An integer independent of the lists |

For a single run, ordinary `Main` is enough. In a Zero SDK loop, start with
[a checked temporary scope](../how-to/memory/temporary-scopes.html).
Call this helper once for each order you can finish immediately.

<!-- sample: sdk/test/fixtures/temporarydocs/Orders.cs count -->
```csharp
static int CountDishes()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order.Count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Orders.fs count -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
let countDishes () =
    use scope = Temporary.Open()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    order.Count
```

Zero supplies the storage. A **temporary scope** redirects ordinary
allocations into an arena, a block of memory that can be reused all at
once. The native SDK checks the code at build time. When this function
returns, the caller has an integer and Zero can reuse the space taken by
the list. The string literals were already there before the call.

If the cook still needs the list after the till returns, the scope ends
too early. The lifetime has to cover *every* use, including in other
parts of the program. For control over the storage, see
[ordinary objects in an arena](#ordinary-objects-in-an-arena).
The [choice of storage](#which-to-use) and [advanced examples](#advanced)
cover the cases where different pieces of data need different lifetimes.

If counting one order involves a wait, a
[temporary async handler](../how-to/memory/temporary-async.html)
keeps the order's arena alive across the wait. Each registered child uses
a separate arena. The order finishes only after all its children finish.

## Plain code works, and leaks

Write the code as you would for .NET. Classes, virtual methods, interfaces, `List<T>`,
`Dictionary`, `string` with `+` and `$"..."`, lambdas: all of it compiles and runs with .NET's
results. Each allocation stays for the rest of the run:

<!-- sample: samples/VirtualTest.cs new-leaks -->
```csharp
Console.WriteLine("--- 3. Virtual methods on classes (each `new` leaks) ---");
Animal dog = new Dog();
Animal cat = new Cat();
Console.WriteLine(dog.Sound());
Console.WriteLine(cat.Sound());
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs new-leaks -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
[<AbstractClass>]
type Animal() =
    abstract Sound: unit -> string

type Dog() =
    inherit Animal()
    override _.Sound() = "Woof"

type Cat() =
    inherit Animal()
    override _.Sound() = "Meow"

// Each object is on the heap for good: fine for the few that live as long
// as the program.
let dog: Animal = Dog()
let cat: Animal = Cat()
printfn "%s %s" (dog.Sound()) (cat.Sound())
```

It prints `Woof` and `Meow`, as on .NET.

Two objects allocated once are not a problem: they live as long as the program anyway. The same two
allocated per request, per frame or per line of input are a problem: the program grows until memory
runs out. The same goes for a `List<T>` made in a loop, for boxing, and for `a + b` on strings.

So a program that runs and ends (a tool, a test, most of a tutorial) needs nothing more. A program
that runs for long needs memory with a lifetime, at the places where it keeps allocating. You don't
have to guess those places: the [leak report and allocation
report](../how-to/memory/find-memory-leaks.html#read-the-exit-report) list them.

## Ordinary objects in an arena

If you need to supply your own arena, put the loop's body in an
**object scope** with `OpenObjectScope()`. Here you check the lifetime yourself. While the scope is open, ordinary objects on
this thread come from an [arena](glossary.html#arena). Closing the scope frees the memory
taken from that arena since the scope opened.

```text
 before a round:     | kept |                  free                    |
                            ^ the scope opens here

 inside the scope:   | kept | cells | text |          free             |
                            new int[16] and the new string go here

 after the scope:    | kept |                  free                    |
                            the round's objects are gone; kept stays
```

Here a loop runs 1,000 rounds. Each round makes an array and a string, as .NET code would.
`Arena.Create(4096)` makes the arena, with a first block of 4096 bytes. `OpenObjectScope()` opens
the scope, and the `using` block's closing brace ends it:

<!-- sample: samples/Arena.cs object-scope-free -->
```csharp
// OpenObjectScope also frees what the block created when it closes,
// so objects live exactly as long as the using block. The arena can
// hold longer-lived data too: only what came after the scope opened
// is freed.
Arena scoped = Arena.Create(4096);
int* kept = scoped.Alloc<int>();       // lives past every scope
unsafe { *kept = 42; } // SAFETY: kept points at an int in scoped.
nuint usedOutside = scoped.Used;
long heapBeforeFrames = System.GC.GetTotalAllocatedBytes();
int frameTotal = 0;
for (int round = 0; round < 1000; round++)
{
    Arena.ObjectScope objects;
    // SAFETY: nothing created inside is used after the block.
    unsafe { objects = scoped.OpenObjectScope(); }
    using (objects)
    {
        int[] cells = new int[16];
        string text = Echo("ab") + Echo("cd");
        frameTotal += cells.Length + text.Length;
    }   // cells and text are freed here
}
long frameHeapGrowth = System.GC.GetTotalAllocatedBytes() - heapBeforeFrames;
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs object-scope-free -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// arena frame { } frees what its body created when it ends, so objects
// live exactly as long as the body; only a number, a struct of numbers or
// a string (copied out) comes back. The arena can hold longer-lived data
// too: only what came after the scope opened is freed.
let scoped = Arena.Create(4096un)
let longLived = scoped.Alloc<int>()
NativePtr.write longLived 42

[<Safety "the body returns an int and stores nothing outside">]
let frameRound () =
    arena scoped {
        let cells: int[] = Array.zeroCreate 16
        let text = echo "ab" + echo "cd"
        return cells.Length + text.Length
    }

let usedOutside = scoped.Used
let mutable frameTotal = 0
for _ in 1 .. 1000 do
    frameTotal <- frameTotal + frameRound ()
```

In F#, `arena scoped { ... }` opens the scope, runs its body and closes it.

The sample then prints:

```text
Objects freed with their scope, 1000 rounds: heap growth 0 bytes, arena blocks 1
Only the scopes' objects freed: True
```

A thousand rounds left nothing on the heap, the arena never needed a second block, and the `int`
made before the scopes still holds 42. In zero mode, `GC.GetTotalAllocatedBytes()` counts every
byte allocated on the heap so far, outside arenas. So a loop that leaves it unchanged allocated
nothing there. A count that rises is not always a leak: it also counts the few buffers the
library frees, such as the array a `List<T>` leaves behind when it grows.

Use `OpenObjectScope()` to free temporary objects at the end of each round. If you need the
objects to live longer, [`AllocateObjectsHere()`](../how-to/memory/run-dotnet-code-in-an-arena.html#or-reset-the-arena-yourself)
also redirects allocations, but closing that scope only restores the previous allocator.
You decide when to reset the arena.

What to know about object scopes:

- **What they catch.** Arrays, strings, `List<T>`, `Dictionary` and the other .NET collections,
  `StringBuilder`, boxed values, lambdas, objects of your own classes, and what the library makes
  for you (`string.Split`'s array, `ToString()`).
- **Why `unsafe`.** `OpenObjectScope()` frees the objects at the end of the block. The compiler can't see a
  reference that outlives it. The `unsafe` block and its `SAFETY` comment are your promise that none
  does ([unsafe and SAFETY comments](glossary.html#unsafe-and-safety-comments)).
- **Keeping a result.** Copy it out before the scope ends with `Arena.CopyOut`.
- **Ownership.** Sending a list to the kitchen leaves the list in the same
  arena. [Why did the cook get an empty ticket?](../how-to/memory/check-ownership.html)
  shows how to catch the till clearing the list too soon, and how to keep the
  count after the scope closes.

- **One thread.** A scope applies only to the thread that opens it.
- **Mistakes are caught in Debug builds.** A static field or queued async work left pointing into
  the scope stops the program. Use of an object after its scope is caught where page protection
  is on ([Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)).

[Run ordinary .NET code in an arena](../how-to/memory/run-dotnet-code-in-an-arena.html) has a
longer example with `Dictionary`, `List<string>` and `CopyOut`, and lists what must not outlive the
scope.

<a id="three-ways-to-free"></a>

## Arenas free by lifetime

An object scope uses an arena for you. You can also allocate from an arena directly, and use the
library's arena collections (`ArenaList`, `Dict`, `StrBuilder`), which keep their contents in the
arena you give them. That suits data that lives a while: a level, a parsed file, a request's
results.

An arena hands out memory by moving a pointer forward, and frees everything it handed out at once.
Freeing all at once is what makes it work without a GC: you don't track each object, you track how
long a group of objects lives.

So the rule is **one arena per lifetime**. A program typically has one arena that lives as long as
the program, one that is reset after every frame or request, and one for temporary work. You create
each one and pass it to whatever allocates. Arenas are independent of each other:

<!-- sample: samples/Arena.cs second-arena -->
```csharp
// Arenas are independent: one per lifetime. Here a second arena holds a
// list for a while and is dropped without touching the first.
Arena frame = Arena.Create(256);
ArenaList<int> numbers = ArenaList<int>.Create(frame);
for (int i = 0; i < 100; i++)
    numbers.Add(i);
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs second-arena -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Arenas are independent: one per lifetime. Here a second arena holds a
// list for a while and is dropped without touching the first.
let frame = Arena.Create(256un)
let numbers = ArenaList<int>.Create(frame)
for i in 0 .. 99 do
    numbers.Add(i) |> ignore
```

The sample then destroys `frame` and checks that its first arena didn't change:

```text
Second arena: list of 100 ints, 928 bytes used
First arena untouched: True
```

### Reset and Destroy

An arena is freed in one of two ways:

| Call | What it frees | Memory afterwards |
|---|---|---|
| `Reset()` | every allocation | kept for reuse, merged into one block, so a loop that resets each round stops calling `malloc` after the first |
| `Destroy()` | every allocation | given back to the system |

Both are marked `unsafe`, because calling them is what turns other pointers into the arena into
dangling ones. [The memory safety rules](safety-rules.html) explains what that marking means.

The [quiz tutorial](../tutorial/another-round.html) shows three lifetimes side by side. A single
answer, the list of mistakes and the scores need to last for different amounts of time:

```text
                     first player                  second player
input buffer       [ 0 ] [ 5 ]                   [ 46 ] [ 5 ]
mistakes           [ 1 used slot ] -> print      [ 0 used slots ]
scores             [             1             ,      2       ]
```

Each read overwrites the previous answer. The quiz reuses the same array of
mistakes and starts each round with zero used slots. Both scores survive the
reports. A final temporary scope holds the table used to count perfect scores.
[Try the two rounds yourself](../tutorial/another-round.html).

### What an arena is like

- **An `Arena` is a [handle](glossary.html#handle)**, one pointer. Passing or storing it costs
  nothing, and copies refer to the same arena. `default(Arena)` is "not created": every allocation
  from it returns null, and so does everything built on it.
- **Allocation returns null on failure**, and leaves the arena as it was. `ArenaList.Add` and the
  like return false. [Running out of memory](#running-out-of-memory) has the other choice.
- **It grows as needed**, block by block ([Details](#details)).
- **It isn't thread-safe.** Use one arena per thread. With `Arena.DebugChecks` on, an arena that
  two threads use at the same moment stops the program with a message
  ([Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)).
- **Copies are explicit.** `var b = a` on an `ArenaList`, `Dict` or `StrBuilder` shares the
  contents. `list.Clone(arena)` and `dict.Clone(arena)` copy them.

## Scratch memory

Some memory is needed only inside one call: a copy to sort, a buffer, a list built and thrown
away. .NET code would rent it from `ArrayPool` or make a short-lived `List<T>`. Here,
`Arena.Scratch` runs a lambda with a temporary arena, `scratch`, and frees it when the lambda
returns:

<!-- sample: samples/Scratch.cs scratch -->
```csharp
int[] scores = { 5, 3, 8, 1 };
var job = new Job { Input = scores };
int median = Arena.Scratch(ref job,
    static (scoped ScratchScope scratch, scoped ref Job state) =>
    {
        // A copy to sort, so the caller's array keeps its order.
        Span<int> copy = scratch.AllocSpan<int>(state.Input.Length);
        state.Input.CopyTo(copy);
        copy.Sort();
        return copy[copy.Length / 2];
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs scratch -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The data going in, by value: a span of the caller's array. The callback
// is made once, a module-level value, as C#'s static lambda is.
let medianOf =
    ScratchFuncIn<ReadOnlySpan<int>, int>(fun scratch input ->
        // A copy to sort, so the caller's array keeps its order.
        let copy = scratch.AllocSpan<int>(input.Length)
        input.CopyTo(copy)
        copy.Sort()
        copy[copy.Length / 2])

let scores = [| 5; 3; 8; 1 |]
let median = Arena.Scratch(ReadOnlySpan<int>(scores), medianOf)
```

Scratch memory is separate from your own arenas, and needs no `unsafe`: the compiler refuses
code that would keep a span from it after the lambda returns.
[Use scratch memory](../how-to/memory/use-scratch-memory.html) shows how to pass data in and out,
and the lists, dictionaries and strings it can build.

## Which to use

Pick per piece of code, not per program: one program often uses several of these.

| | Use it for | Who makes sure nothing is used after it's freed |
|---|---|---|
| Plain `new`, `List<T>`, `string` + | Whatever lives as long as the program, and programs that run and end | Nothing is freed, so there is nothing to check |
| [Checked temporary scope](../how-to/memory/temporary-scopes.html) | One synchronous calculation, order or frame | The native SDK checks supported operations and refuses unknown effects. |
| An [explicit object scope](../how-to/memory/run-dotnet-code-in-an-arena.html), with `Arena.CopyOut` for what to keep | .NET code you don't want to rewrite, per request, frame or round: `List<T>`, `Dictionary`, strings, your classes | You: nothing made inside may outlive the scope. Debug builds catch statics and queued async work that do, and page protection catches the rest when it runs |
| [`Arena.Scratch`](../how-to/memory/use-scratch-memory.html) | Temporary work inside one call: buffers, lists, dictionaries, building a string | The compiler, plus a check when the program runs for one nesting case |
| An arena of yours with [arena collections](../how-to/memory/choose-a-collection.html) (`ArenaList`, `Dict`, `StrBuilder`, `Pool`) | Data that lives for a while, with memory you size and bound; small machines | You, when you call `Reset` or `Restore`, which are `unsafe`; `Arena.DebugChecks` catches mistakes while testing |
| [`NativeMemory`](../how-to/memory/free-memory-yourself.html) | One block with a lifetime of its own, or code shared with .NET that already uses it | You, entirely: nothing checks |

Interfaces alone don't need classes. A generic method constrained to the interface
(`where T : IShape`) calls a struct's methods directly, without boxing it. Classes are for when the
values really differ in type, like a list holding circles and squares, and for code you didn't
write.

## Coming from .NET

Start by identifying the last use of the objects your loop creates.
The same C# and F# collection types work in a Zero project. What changes
is when Zero can reclaim their storage.

| In a .NET program | In a native Zero SDK build |
|---|---|
| Let the GC collect each order's list | [Open a temporary scope](../how-to/memory/temporary-scopes.html) inside the loop and finish using the list there. |
| Return a string to the caller | [Copy the result out](../how-to/memory/temporary-scopes.html#keep-a-receipt) with `Temporary.Run` in C# or `temporary { ... }` in F#. |
| Keep an object across an `await` | First see if all uses can come after the wait. For the supported subset, use a [temporary async handler](../how-to/memory/temporary-async.html). |
| Inspect `GC.GetTotalAllocatedBytes()` | It counts ordinary heap allocations. [Measure the loop](../from-dotnet/first-port.html#step-2-free-each-round) on the native target. |

## Advanced

The rest of the page is for code that frees part of an arena, has to handle running out of memory,
or brings its own memory.

### Free part of an arena: Save, Restore and OpenScope

`Save()` returns a mark, and `Restore(mark)` frees only what was allocated since the mark. They are
for temporary work in an arena that also holds data to keep:

<!-- sample: samples/Strings.cs restore -->
```csharp
// Temporary strings: free them with Restore and keep the rest.
nuint usedBefore = s_arena.Used;
Arena.Mark mark = s_arena.Save();
bool temporaryOk;
{   // temporary can't be named after this block, so not after the Restore
    var temporary = Str.Format(s_arena, $"{name} has {name.Length} letters");
    temporaryOk = temporary?.EndsWith("3 letters") == true;
}
unsafe { s_arena.Restore(mark); } // SAFETY: nothing from the block was kept.
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs restore -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Temporary strings: free them with Restore and keep the rest.
[<Safety "nothing made after the mark is kept: only a bool leaves">]
let endsRight (arena: Arena) =
    let mark = arena.Save()
    let temporary = arena.Sprintf "%s has %d letters" name name.Length
    let ok = temporary.EndsWith("3 letters")
    arena.Restore(mark)
    ok
```

Marks must be restored newest first. **`OpenScope()`** is the preferred form because it keeps that
order for you. It is `Save()` and `Restore()` as a `using` block: leaving the block, by any path
including an early return, frees what was allocated inside it.

```csharp no-sample
Arena.Scope temp;
// SAFETY: nothing allocated inside the block is used after it.
unsafe { temp = arena.OpenScope(); }
using (temp)
{
    // temporary allocations
}
```

`Restore` and `OpenScope` are `unsafe`, as `Reset` and `Destroy` are.

The arena stops the program with a message when a `Restore` is wrong:

- a mark from another arena,
- a mark from before a `Reset()`,
- a mark that restoring an older one already ended. This one can slip through once enough has
  been allocated since to cover the mark's position, which is the reason to prefer `OpenScope`.

### The Restore hazard

One mistake none of the above prevents. An `ArenaList`, `Dict` or `StrBuilder` created before the
mark may grow after it. Its new memory is then allocated after the mark, so `Restore` frees it while
the collection still points at it. Later allocations overwrite it, and nothing reports that:

```csharp no-sample
ArenaList<int> numbers = ArenaList<int>.Create(arena, 4); // before the mark
Arena.Mark mark = arena.Save();
for (int i = 0; i < 100; i++)
    numbers.Add(i);  // grows: the new buffer comes after the mark
unsafe { arena.Restore(mark); } // frees that buffer; numbers still uses it
```

```text
 after Save()         | numbers: 4 slots |  free ...
                                         ^ mark

 after 100 Adds       | numbers ...  its buffer now reaches past the mark |
                                         ^ mark

 after Restore(mark)  |                  |  free: the next allocation
                                         ^  lands here, over numbers
```

The same goes for a .NET `List<T>` or `Dictionary` made in that arena before the mark. One made on
the heap, or in another arena, is safe: .NET's collections always grow where they were made. An
object scope on the same arena has the same hazard, since it is a mark too.

The rule: between `Save()` and `Restore()`, only add to collections created after the mark. When
temporary work has to add to long-lived collections, do it in
[`Arena.Scratch`](../how-to/memory/use-scratch-memory.html), whose memory is separate from your
arenas, or in a separate arena of your own. Then copy the result out before that memory is freed:

| What | How to copy it into `target` |
|---|---|
| a `StrBuilder` | `sb.ToArenaString(target)` |
| a string | `Str.ToArenaString(target, s)` |
| an `ArenaList` or `Dict` | `list.Clone(target)`, `dict.Clone(target)` |

[Keep a string](../how-to/memory/keep-a-string.html) shows the pattern. With debug checks on,
using such a collection after the `Restore` stops the program
([Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)).

### Running out of memory

By default, out of memory is a value you check: null from an allocation, false from `Add`. Where
the code couldn't carry on anyway, create the arena with `throwOnOutOfMemory: true`. It then throws
an `OutOfMemoryException` instead, so nothing built on that arena has to check.
[`Catch.Run`](glossary.html#catch.run) can get the exception back
([Out of memory](../how-to/errors/recover-from-errors.html#out-of-memory)), and with none waiting
the program ends with a message. That matters most on DOS and WebAssembly, where memory really
does run out.

On Linux and macOS it rarely does: malloc promises memory the system doesn't have, and a runaway
loop eats RAM until the system kills the program. Give an arena a budget with `maxCapacity`, and it
fails at that size instead, the same way it fails when memory runs out:

<!-- sample: samples/Arena.cs max-capacity -->
```csharp
// A budget: past 64 KB of blocks, allocations fail as if memory had
// run out, even on systems where malloc never says no.
Arena request = Arena.Create(4096, "request", maxCapacity: 64 * 1024);
int* small = request.AllocArray<int>(1000);      // fine
int* huge = request.AllocArray<int>(100_000);    // null: over budget
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs max-capacity -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A budget: past 64 KB of blocks, allocations fail as if memory had run
// out, even on systems where malloc never says no.
let request = Arena.Create(4096un, "request", maxCapacity = 65536un)
let small = request.AllocArray<int>(1000)       // fine
let huge = request.AllocArray<int>(100_000)     // null: over budget
```

```text
maxCapacity 65536: 4000 bytes allocated, 400000 bytes refused, capacity 4096
```

Use a budget for an arena that holds what input you don't control turns into (a parsed request, a
decoded file), and to give each part of a small machine its share. How the cap counts:

- It counts the bytes of all blocks together.
- When the next block would cross it, the block shrinks to what is left, so an allocation fails
  only when it can't fit at all.

### An arena in a buffer of your own

`Arena.FromBuffer` puts the arena in memory you hand it. For a short-lived arena, the buffer can be
on the stack:

<!-- sample: samples/Arena.cs from-buffer -->
```csharp
// An arena in memory you provide: here 1 KB of stack. It never calls
// malloc and never grows; when the buffer is full, allocations fail.
Span<byte> memory = stackalloc byte[1024];
Arena local;
// SAFETY: local isn't used after this method returns.
unsafe { local = Arena.FromBuffer(memory, "local"); }
Point* p = local.Alloc<Point>();
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs from-buffer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// An arena in memory you provide: here an array made once. It never calls
// malloc and never grows; when the buffer is full, allocations fail.
let memory: byte[] = Array.zeroCreate 1024

[<Safety "the arena is used only inside this function">]
let fitsInBuffer () =
    let local = Arena.FromBuffer(Span<byte>(memory), "local")
    let point = local.Alloc<Particle>()
    let tooBig = local.AllocArray<byte>(2048)
    not (NativePtr.isNullPtr point) && NativePtr.isNullPtr tooBig
```

Such an arena:

- never calls malloc or free;
- keeps its bookkeeping at the start of the buffer, about 150 bytes on 64-bit targets and less on
  32-bit ones;
- can't grow, so a full buffer fails like running out of memory;
- is only ended by `Destroy()`, which leaves the memory alone, because it is yours.

`FromBuffer` is unsafe because the arena can't check that the memory outlives it: an arena on the
stack must not be used after the method that made it returns.

For an arena that lives as long as the program, or one too big for the stack, use a static buffer:
a struct with a `fixed` array, kept in a static field. It is part of the program's data, like a
global array in C, so it costs neither heap nor stack, in every build.

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/SmallArena.cs static-buffer -->
```csharp
// 512 bytes in the program's data, like a global array in C: not on
// the heap, not on the stack.
struct Pool
{
    public fixed byte Bytes[512];
}

static Pool s_pool;
```

</div>

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/SmallArena.cs from-static-buffer -->
```csharp
Arena arena;
unsafe
{
    // SAFETY: s_pool is static, so it outlives the arena, and
    // nothing else uses it.
    fixed (byte* memory = s_pool.Bytes)
        arena = Arena.FromBuffer(memory, 512, "pool");
}
```

</div>

<div class="lang-text" data-lang="csharp">

Details of static buffers:

- The struct's array can start filled in: a static constructor that writes it in a loop is
  worked out while compiling, like a table.
- A `static readonly byte[]` made with `new byte[512]` usually ends up in the program's data too,
  but only in an optimized build. In Debug it comes from the heap when the program starts (see
  [Build tables at compile time](../how-to/libraries/build-tables-at-compile-time.html)).

</div>

<div class="lang-text" data-lang="fsharp">

F# structs have no fixed-size buffers, so there is no F# version of this: an array made once, as above, or memory from `NativeMemory.Alloc` does the same job from the heap. (F# static values always come from the heap, even in Release: see [Build tables at compile time](../how-to/libraries/build-tables-at-compile-time.html).)

</div>

## Checking and measuring

After `Reset()`, an old pointer into the arena still reads memory that looks valid, and an object
kept past its object scope still looks like an object. Debug builds made with the SDK turn on the
standard arena checks on Linux, macOS, Windows and the iOS simulator, which catch most such
mistakes where they happen. [Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)
covers those checks. See also [Find memory leaks](../how-to/memory/find-memory-leaks.html) and
[Test memory usage](../how-to/memory/test-memory-usage.html).

A frame can finish with zero heap growth even if it allocated hundreds of objects in a
scope. To check that the frame also gives back its arena space, wrap the warmed-up frame
in [`arena.AssertNoGrowth()`](../how-to/memory/test-memory-usage.html#check-a-repeated-operation).
Open the scope inside that check so it closes first.

For a loop that should work entirely on existing memory, pass it a span and mark the
method `[NoAlloc]` in C# or `[<NoAlloc>]` in F#. The SDK warns about possible allocations,
including those from an arena. [Arenas, scopes and collections](../how-to/memory/check-a-method-never-allocates.html#arenas-scopes-and-collections)
shows both checks on the same frame.

## Details

- **Block sizes.** Normal blocks grow in a Fibonacci sequence from the first block's size (for
  `Create(128)`: 128, 128, 256, 384, 640 and so on). An allocation too big for the next block gets
  a block of its own.
- **Alignment.** Every allocation picks its alignment.

## Where to go next

- [Reclaim temporary objects in a loop](../how-to/memory/temporary-scopes.html)
  with an SDK-checked scope.
- [Run ordinary .NET code in an arena](../how-to/memory/run-dotnet-code-in-an-arena.html): object
  scopes, `Arena.CopyOut`, and caches filled on first use.
- [Use scratch memory](../how-to/memory/use-scratch-memory.html): `Arena.Scratch`, the temporary
  memory the compiler checks.
- [Choose a collection](../how-to/memory/choose-a-collection.html): .NET's collections or the arena
  ones.
- [Keep a string](../how-to/memory/keep-a-string.html): copying text into an arena that lives long
  enough.
- [Strings without a GC](strings.html) and [the memory safety rules](safety-rules.html).
- The [glossary](glossary.html) explains the words these pages use.
- The [Arena reference](../reference/arena.html) lists every member.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`Arena` is in `lib/Arena.cs`. The examples on this page come from `samples/Arena.cs`,
`samples/Memory.fs`, `samples/VirtualTest.cs`, `samples/Scratch.cs`, `samples/Strings.cs` and
`samples/SmallArena.cs`; the output shown is in `tests/expected/`.
