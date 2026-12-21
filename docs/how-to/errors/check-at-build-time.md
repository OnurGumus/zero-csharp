---
title: Let the build check your code
index: 9
---

# Let the build check your code

Some memory mistakes compile without an error and even give the right answer in a test, and then
fail later in real use. When you run `dotnet build`, the SDK looks for several of these mistakes in
your compiled C# or F# code. For each one it finds, it prints a warning that begins with `ZERO` and
points to the line.

You don't have to turn anything on. This page goes through one warning from start to finish, and
then lists the others and shows how to hide a warning or make it an error. If you have a message in
front of you and only want to know what it means, [look up its number](zero-messages.html).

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
[arena](../../concepts/glossary.html#arena), a block of memory that can be emptied in one step.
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
  ([Catch arena mistakes](../memory/catch-arena-mistakes.html)).

[Caches filled on first use](../memory/fix-objects-that-outlive-a-scope.html#caches-filled-on-first-use)
has more about such fields.

<a id="the-warnings"></a>
<a id="code-that-runs-in-an-interrupt-or-a-signal-zero027"></a>
<a id="an-arena-or-list-shared-between-threads-zero028"></a>

## The checks

| Message | What it finds | Read more | Turn the check off with |
|---|---|---|---|
| ZERO025 | a static field filled outside a static constructor | [above](#a-static-filled-on-first-use-zero025) | `ZeroStaticsCheck=false` |
| ZERO027 | an interrupt handler, or a method marked `[NoAlloc]` or `[NoLock]`, that makes objects or may wait | [Check interrupt and signal handlers](check-interrupt-handlers.html) | `ZeroHandlersCheck=false` |
| ZERO028 | an arena or one of its collections used by two threads at once | [Check memory shared by threads](check-memory-shared-by-threads.html) | `ZeroThreadCaptureCheck=false` |
| ZERO007 | F# code that calls an `unsafe` member without saying why that is safe | [below](#the-memory-safety-rules) | |
| ZERO035, ZERO036 (errors), ZERO037 | an object used after its temporary scope has ended | [below](#checked-temporary-scopes) | |

ZERO025, ZERO027 and ZERO028 came with SDK 0.22.0. They run for programs and libraries, in C# and
F#, on every target except [.NET](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`), where a
garbage collector manages the objects.

Many other `ZERO` messages are about the project file, C code and code generators.
[Look up a ZERO message](zero-messages.html) lists all of them.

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
[The memory safety rules](../../concepts/safety-rules.html) explains them and the errors you will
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

A [temporary scope](../../concepts/glossary.html#temporary-scope) is another way to free objects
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
- **ZERO036** means that the check can't follow the code, so it can't promise that it is safe. A loop
  inside the scope is one example. Open the scope inside the loop, or in a method that is called for
  each round. Move calls such as logging out of the scope. If that isn't possible, use an arena
  yourself ([Run ordinary .NET code in an arena](../memory/run-dotnet-code-in-an-arena.html)).
- **ZERO037** is only a warning. It is about an F# loop that awaits requests. Each request still
  frees its own memory, but the loop itself makes small objects for the work that remains after
  each `let!`, and these can add up. Keep only simple values such as counters in the loop, next to
  the call of the handler
  ([Await requests in an F# loop](../memory/temporary-async.html#await-requests-in-an-f-loop)). To
  make it stop the build, run `dotnet build -warnaserror:ZERO037`. The check can't see through every
  indirect call, so measure the loop's memory as well.

[Reclaim temporary objects in a loop](../memory/temporary-scopes.html) teaches temporary scopes. The
.NET target doesn't run this check, and it doesn't cover arenas you manage with `OpenObjectScope()`.

<a id="checks-that-prove"></a>

## Go further: prove a property

The checks above look for known patterns. A separate tool,
[DotNetProve](../../concepts/glossary.html#dotnetprove), can prove some properties of a method for
every possible input:

- [NoEscape](prove-with-contracts.html#check-row-lifetimes-with-noescape) looks for references that
  may outlive the memory they point to.
- [NoThrow](prove-with-contracts.html#check-for-exceptions-with-nothrow) checks that a method throws
  no exception when its inputs are valid.

The build doesn't run it. [State and prove contracts](prove-with-contracts.html) shows how to use
it.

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
