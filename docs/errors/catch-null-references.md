---
title: Survive null references and running out of memory
index: 4
---

# Survive null references and running out of memory

Some failures end most programs: using a reference that is `null`, and asking for memory when none is left. Here both
can become exceptions, which `try` and `catch` handle like any other. This page shows
[how to go on after a null reference](#catch-null-references-and-faults) and
[how to refuse one request that is too big](#survive-running-out-of-memory) and serve the next.

## Catch null references and faults

Using a null reference is a mistake in the program, and usually the right answer is to fix it. But
some programs have to survive a mistake: an editor that runs code someone has just typed, or a
server that shouldn't stop for everyone because of one bad request.

On most targets, a handler for `NullReferenceException` catches it, as in .NET.

<a id="wrap-the-code-in-catch.run"></a>

### Catch it with try

`NoText()` returns null here, so reading the length of its result fails:

<!-- sample: sdk/test/fixtures/cserrors/Program.cs null -->
```csharp
try
{
    Console.WriteLine(NoText()!.Length);
}
catch (NullReferenceException)
{
    Console.WriteLine("there was no text");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs null -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
try
    printfn "%d" (noText().Length)
with :? NullReferenceException ->
    printfn "there was no text"
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html).

The program goes on after the handler. To get the exception as a value, use
[`Catch.Run`](recover-from-errors.html#return-an-exception-as-a-value). It catches the same mistakes.

<a id="bad-indexes-casts-and-overflow"></a>

### Which mistakes come back

You get the same type of exception as in .NET:

| The mistake | The exception |
|---|---|
| using a field, method or element of a null reference | `NullReferenceException` |
| dividing an integer by zero | `DivideByZeroException` |
| `int.MinValue / -1` | `OverflowException` |
| an array or span index out of range | `IndexOutOfRangeException` |
| a cast to the wrong type | `InvalidCastException` |
| a number that gets too large in `checked` code | `OverflowException` |
| storing an object of the wrong type in an array | `ArrayTypeMismatchException` |
| a slice or range that doesn't fit its span or array | `ArgumentOutOfRangeException` |
| `CopyTo` from a span into a shorter one | `ArgumentException` |

The messages of these exceptions are shorter than in .NET, for example `NullReferenceException` or
`Span: range out of bounds`. The long sentences of .NET would take space in every program, and the
smallest machines have little of it. So test the type of the exception, not its message.

Each exception is a new object that stays in memory until the program ends. A server that goes on after
mistakes should free it: [Free memory after an error](clean-up-after-an-error.html#free-memory-after-an-error) shows how.

### Call `Catch.Run` once, early

On Linux, macOS, Android and Windows, the first `try` or `Catch.Run` that the program enters sets up the protection
for null references. Before that, a null reference ends the program without any message. Here `Name()` returns
null, and the program has no `try`:

```csharp no-sample
Console.WriteLine("start");
Console.WriteLine($"{Name().Length}");

static string Name() => null;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the lines of the C# example"
let name () : string = null

printfn "start"
printfn "%d" (name().Length)
```

It prints `start` and ends, without any message. The only sign is the exit code, 139 on Linux and
macOS. Now add a call of `Catch.Run` that does nothing as the first line of the program:

```csharp no-sample
Catch.Run(() => { });
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the line of the C# example"
Catch.Run(fun () -> ()) |> ignore
```

The same mistake now tells you what happened, and in a Debug build also where:

```text
start
Unhandled exception: NullReferenceException
at +0x9088 +0x3a84 +0x43f4 +0x9a80 +0x5c68 +0x38b4 +0x6358 +0xc464 +0xcb38
```

[Find where a program stopped](debug-a-program.html#find-where-a-program-stopped) shows how to turn the numbers into
method names.

The mistake happens outside the callback, and still there is a message. The first call sets up the
protection for the whole program, and it stays. So one early call helps even a program that doesn't
want to catch anything.

A program that enters a `try` early doesn't need this call.

<a id="what-an-argument-exception-says"></a>

### Read what an argument exception says

An `ArgumentException` says which argument was wrong. As in .NET, `ParamName` holds the name, and
an `ArgumentOutOfRangeException` also has the value, in `ActualValue`:

```csharp no-sample
try
{
    ArgumentOutOfRangeException.ThrowIfNegative(Opaque(-3));
}
catch (ArgumentOutOfRangeException e)
{
    string bad = $"{e.ParamName} was {e.ActualValue}";
    Console.WriteLine(bad); // Opaque(-3) was -3
}
```

`ThrowIfNegative` and the similar methods, such as `ThrowIfNull`, use the argument exactly as it is
written in the call as the name. That is why the name here is `Opaque(-3)`. (`Opaque` is a helper that
returns its argument.)

The library's own methods name their parameter as .NET's do. `"abc".IndexOf('a', 5)` throws an
exception whose `ParamName` is `startIndex`.

### What differs by target

| Target | A null reference | An integer division by zero |
|---|---|---|
| Linux, macOS, Android, Windows on x64 | caught once the protection is set up | caught once the protection is set up |
| the same on arm64 | caught once the protection is set up | always throws |
| WebAssembly, DOS, the C64, microcontrollers | always throws | always throws |
| UEFI | **not caught**: reads whatever is at address 0 | arm64: always throws; x64: **not caught** |

- **"The protection"** is the fault handler that the first `try` or `Catch.Run` sets up.
- **"Always throws"** means that nothing has to be set up. The compiled code tests for the
  mistake itself and throws an ordinary exception.
- **On UEFI**, the environment a computer runs before its operating system, nothing stops a program
  that reads through a null reference. It gets whatever bytes are there and goes on with them. So
  test for null yourself in code meant for UEFI, and on x64 also for a division by zero.
- **On WebAssembly**, an error raised by the WebAssembly engine itself, called a trap, still ends the call.
  [Exceptions](../platforms/web/build-for-webassembly.html#exceptions) says what a browser needs.

### What it doesn't catch

Only a real null reference becomes an exception. These still end the program:

- a pointer that holds a wrong address, as opposed to null
- running out of stack space
- a `SIGSEGV` signal sent from outside, with `kill`
- a fault in code that isn't the program's own, such as the program that loaded your native library
- on Windows, a fault inside a system function that handles its own faults (`__try`)

If another part of the process handled such faults before, for example the .NET program that loaded
your library, it still gets them.

### In a native library

Handlers don't run in a native library, so use [`Catch.Run`](without-catch-blocks.html#call-it-from-a-native-library)
there. It catches a null reference as well.

A [native library](../guides/libraries/build-a-native-library.html) is a file that another program loads.
It removes its protection again when it is unloaded, so a program can load and unload it as often as
it likes.

If one program loads two libraries made with zero mode, the order matters on Linux and macOS: unload
them in the reverse of the order in which they first called `Catch.Run`. On Windows any order works.

### How it works

Neither .NET's compiled code nor the code here tests a reference for null before each use. It just
reads, and at address 0 the processor refuses. This is called a fault. In .NET, the runtime
receives the fault and turns it into the exception. In a zero program, the first `try` or `Catch.Run`
installs a function that does this job, called a fault handler.

It treats a fault as a null reference in two cases:

- **The fault is in the program's own compiled C#, at an address below 64 KB.** The fields and
  elements of a null reference are there, because their address is 0 plus their position in the
  object. For a position beyond 64 KB, the compiler adds a test of the reference.
- **The fault is near address 0 in a C function that the C# code called directly**, before that
  function called anything else. One example is `memmove`, which copies a large struct. Another is a
  C function of your own that you gave a null pointer. A throw skips the rest of the C function.

Every other fault goes to the handler that was installed before. That may be the one of .NET, or the
one that [page protection](../memory/checks/catch-arena-mistakes.html) uses to find mistakes with arenas.

Integer division works the same way on x64, where the processor faults on a division by zero. On
arm64 it doesn't, so there the compiled code tests the divisor.

## Survive running out of memory

A server builds a list from the data a client sends. One client sends enough for ten million
items. Without a limit, the program uses more and more memory until the system stops it, and all
the other clients lose their connection too.

This part shows how to give each request a limit. A request that needs more fails with an
`OutOfMemoryException`, and the server goes on with the next one.

### Give each request a limit

An [arena](../reference/glossary.html#arena) is a block of memory that you can empty in one
step, and it can have a maximum size. This program puts all the objects of a request in one arena
of at most 1 MB. A "request" here is only a number: how long a list to build.

<!-- sample: sdk/test/fixtures/temporarydocs/Requests.cs file -->
```csharp
using System;
using System.Collections.Generic;

// All the objects one request makes go here, up to 1 MB.
Arena memory = Arena.Create(1024, "request", maxCapacity: 1024 * 1024);

foreach (int count in new[] { 1000, 10_000_000, 2000 })
    Serve(memory, count);

static void Serve(Arena memory, int count)
{
    try
    {
        long sum = SumUpTo(memory, count);
        Console.WriteLine($"{count} numbers: {sum}");
    }
    catch (OutOfMemoryException)
    {
        Console.WriteLine($"{count} numbers: too many");
    }
}

// Makes a list of count numbers and adds them up.
static long SumUpTo(Arena memory, int count)
{
    using var scope = Temporary.Open(memory);
    var numbers = new List<int>();
    for (int i = 1; i <= count; i++)
        numbers.Add(i);
    long sum = 0;
    for (int i = 0; i < numbers.Count; i++)
        sum += numbers[i];
    return sum;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Requests.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

// Makes a list of count numbers and adds them up.
let sumUpTo (memory: Arena) count =
    use scope = Temporary.Open(memory)
    let numbers = ResizeArray<int>()
    for i in 1 .. count do
        numbers.Add i
    let mutable sum = 0L
    for i in 0 .. numbers.Count - 1 do
        sum <- sum + int64 numbers[i]
    sum

let serve memory (count: int) =
    try
        let sum = sumUpTo memory count
        Console.Write count   // printfn would leave an object behind
        Console.Write " numbers: "
        Console.WriteLine sum
    with :? OutOfMemoryException ->
        Console.Write count
        Console.WriteLine " numbers: too many"

// All the objects one request makes go here, up to 1 MB.
let memory = Arena.Create(1024un, "request", maxCapacity = 1048576un)
for count in [ 1000; 10_000_000; 2000 ] do
    serve memory count
```

This needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html), and a
temporary scope can't use an arena of yours.

```text
1000 numbers: 500500
10000000 numbers: too many
2000 numbers: 2001000
```

The second request is refused, and the third one works again. This is what happens to the arena
during the second request:

```text
 the list grows      | numbers ... |      |    each larger array still fits
 the list grows      | numbers ... |######|    the next array doesn't fit:
                                               `new` throws
 the scope closes    |                    |    empty, ready for request 3
 catch               the OutOfMemoryException arrives
```

What each part does:

- **`maxCapacity`** is the limit, in bytes. The first number, 1024, is only the size the arena
  starts with.
- **`Temporary.Open(memory)`** opens a [temporary scope](../reference/glossary.html#temporary-scope) that uses the arena.
  Every object that `SumUpTo` makes from then on goes into it, so the list counts against the limit.
- **The scope closes when `SumUpTo` ends**, whether it returns or throws, and the arena is as empty as before. There is
  nothing to reset by hand. Only the sum leaves the function, and the build checks that.
- **The `try` is outside the scope**, so its handler can make objects again. It takes only `OutOfMemoryException`. Any
  other exception is copied out of the arena and goes on to the caller.

Neither a request that works nor one that is refused leaves an object outside the arena, so the server can handle
any number of them.

### If the build refuses the scope

The build checks every method that runs inside a temporary scope, and refuses what it can't check with
[`ZERO036`](../memory/temporary/fix-temporary-scope-errors.html). A `foreach` over a dictionary is an example. SDK 0.28.0 and
earlier also refuse a `foreach` over a list, which is why `SumUpTo` counts with an index. For such code, open the scope with `OpenObjectScope()`. It frees the objects in the same way, but nobody
checks that none of them is used later, so it needs `unsafe`:

```csharp no-sample
long sum;
// SAFETY: only a number leaves the block
unsafe
{
    using (memory.OpenObjectScope())
        sum = SumWithAnyCode(count);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "only a number leaves the scope">]
let sumChecked (memory: Arena) count =
    use _ = memory.OpenObjectScope()
    sumWithAnyCode count
```

**Don't use `AllocateObjectsHere()` with a `Reset()` here.** After the `try`, an exception of another type skips the
`Reset`, and the arena stays full. A `Reset` in a `finally` runs before the caller's `catch`. The exception was made in
the arena too, so it is already freed when the caller reads it.

### Two rules

**Put the `try` around the scope, not inside it.** Inside the scope, new objects still go to the full arena. If the
handler stands there and makes an object, that `new` throws again.

**Throw away what the request was building.** Memory can run out in the middle of any method, so a half-built object
may be in any state. If everything the request makes is in its scope, it is gone when the scope closes. `finally`
blocks still run, and a `lock` is released.

In a native library, and in the other builds [where handlers don't run](without-catch-blocks.html), use `Catch.Run`
in place of the `try`, with the scope inside its callback. A `Temporary.Open` scope is freed there too. An
`OpenObjectScope()` isn't, because the exception skips the end of its `using`. Call `memory.Reset()` after `Catch.Run`,
when you have finished with the exception it returned.

<a id="what-throws-outofmemoryexception"></a>

### What throws OutOfMemoryException

| What the program does | When it throws |
|---|---|
| makes an object with `new` | the arena of the open scope has reached its `maxCapacity`, or the end of the buffer it was made from; or the system has no more memory |
| takes memory directly from an arena created with `throwOnOutOfMemory: true` | the arena is full. Without that setting the call returns null instead ([Throw instead of checking for null](../memory/arenas/work-with-an-arena.html#throw-instead-of-checking-for-null)) |
| uses [scratch memory](../reference/glossary.html#scratch-memory) with `Arena.Scratch` | it needs more than `Arena.ScratchMaxCapacity`, or than its buffer holds |
| makes an array or string longer than any can be, such as `new byte[int.MaxValue]` or `"x".PadLeft(int.MaxValue)` | always, as .NET does on x64. (.NET 11 on arm64 throws `OverflowException` for the string.) A negative array length throws `OverflowException`, as in .NET. |
| calls `NativeMemory.Alloc` or `Realloc` | the size is too large to compute, or the system has no memory to give |

If no handler is waiting, each of these ends the program with a message.

The message of a caught `OutOfMemoryException` is always the one .NET has, "Insufficient memory to
continue the execution of the program." It doesn't name the arena. All of them are one and the same
object, made by the first `try` or `Catch.Run`, because there may be no memory left to make a new one. So a
program that runs out again and again doesn't grow because of it.

<a id="when-running-out-still-ends-the-program"></a>

### When it can't be caught

- **The limit counts for objects in the arena, not for the whole program.** On Linux and macOS the
  system usually promises memory even when it has none left, and stops the program later. So don't
  expect an `OutOfMemoryException` from a full computer. A limit on an arena is what makes running
  out something the program sees.
- **If the ordinary heap itself is full**, you get the exception, but no memory back: what `new`
  made outside an arena is never freed.
- **Some memory the program can't go on without.** If there is none for a new
  [fiber's](../reference/glossary.html#fiber) stack, for the record of a new thread, for the
  objects of a static constructor, for the table of locked objects, or for the list in which
  `Catch.Run` notes what it has to clean up, the program ends even inside a `try`.
- **On the [.NET target](../platforms/build-for-dotnet.html)** (`ZeroTarget=dotnet`), ordinary
  objects go to .NET's garbage collector and don't count against the limit. Only memory taken from
  the arena directly does.
