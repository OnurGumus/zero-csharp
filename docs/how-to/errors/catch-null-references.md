---
title: Catch null references and faults
index: 6
---

# Catch null references and faults

Using a null reference is a mistake in the program, and usually the right answer is to fix it. But
some programs have to survive a mistake: an editor that runs code someone has just typed, or a
server that shouldn't stop for everyone because of one bad request.

In .NET such a program catches a `NullReferenceException`. Here you catch it with
[`Catch.Run`](recover-from-errors.html), which takes the place of `try` and `catch`. This page lists
the mistakes that come back as exceptions, and explains the one thing you have to do first for null
references.

## Wrap the code in `Catch.Run`

`Catch.Run` runs a function. It returns the exception that was thrown inside, or `null` if there was
none. `NoText()` returns null here, so reading the length of its result fails:

<!-- sample: samples/Faults.cs catch-null -->
```csharp
Exception? e = Catch.Run(static () => { s_sink = NoText()!.Length; });
// e is a NullReferenceException: the fault came back as one
```

<div class="fs-alt"></div>

<!-- sample: samples/Faults.fs catch-null -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let length: Result<int, exn> = Catch.result (fun () -> noText().Length)
// Error (NullReferenceException)
```

The program goes on after this line, and can look at what came back.

<a id="bad-indexes-casts-and-overflow"></a>

## Which mistakes come back

You get the same type of exception as in .NET:

| The mistake | What `Catch.Run` returns |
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
mistakes should free it: [Free memory after an error](free-memory-after-an-error.html) shows how.

## Call `Catch.Run` once, early

On Linux, macOS, Android and Windows, a null reference is only turned into an exception after the
program has called `Catch.Run` for the first time. This program shows the difference. `Name()`
returns null:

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

[Find where a program stopped](find-where-a-program-stopped.html) shows how to turn the numbers into
method names.

The mistake happens outside the callback, and still there is a message. The first call sets up the
protection for the whole program, and it stays. So one early call helps even a program that doesn't
want to catch anything.

Don't put the whole program inside the callback instead. `Catch.Run` prints nothing, so a mistake
would end the program silently unless you look at what it returns.

<a id="what-an-argument-exception-says"></a>

## Read what an argument exception says

An `ArgumentException` says which argument was wrong. As in .NET, `ParamName` holds the name, and
an `ArgumentOutOfRangeException` also has the value, in `ActualValue`:

<!-- sample: samples/Catches.cs param-name -->
```csharp
e = Catch.Run(() =>
    ArgumentOutOfRangeException.ThrowIfNegative(Opaque(-3)));
if (e is ArgumentOutOfRangeException range)
    badArgument = $"{range.ParamName} was {range.ActualValue}";
// badArgument is "Opaque(-3) was -3", as on .NET
```

`ThrowIfNegative` and the similar methods, such as `ThrowIfNull`, use the argument exactly as it is
written in the call as the name. That is why the name here is `Opaque(-3)`. (`Opaque` is a helper of
the sample. It returns its argument.)

The library's own methods name their parameter as .NET's do. `"abc".IndexOf('a', 5)` throws an
exception whose `ParamName` is `startIndex`.

## What differs by target

| Target | A null reference | An integer division by zero |
|---|---|---|
| Linux, macOS, Android, Windows on x64 | caught after the first `Catch.Run` | caught after the first `Catch.Run` |
| the same on arm64 | caught after the first `Catch.Run` | always throws |
| WebAssembly, DOS, the C64, microcontrollers | always throws | always throws |
| UEFI | **not caught**: reads whatever is at address 0 | arm64: always throws; x64: **not caught** |

- **"Always throws"** means you don't have to call `Catch.Run` early. The compiled code tests for the
  mistake itself and throws an ordinary exception.
- **On UEFI**, the environment a computer runs before its operating system, nothing stops a program
  that reads through a null reference. It gets whatever bytes are there and goes on with them. So
  test for null yourself in code meant for UEFI, and on x64 also for a division by zero.
- **On WebAssembly**, [`Catch.Run`](../web/build-for-webassembly.html#exceptions) needs SDK 0.26.0 or
  later. An error raised by the WebAssembly engine itself, called a trap, still ends the call.

Catching null references and divisions this way needs SDK 0.22.0 or later. In 0.21.0 a null
reference ends the program even inside `Catch.Run`.

## What it doesn't catch

Only a real null reference becomes an exception. These still end the program:

- a pointer that holds a wrong address, as opposed to null
- running out of stack space
- a `SIGSEGV` signal sent from outside, with `kill`
- a fault in code that isn't the program's own, such as the program that loaded your native library
- on Windows, a fault inside a system function that handles its own faults (`__try`)

If another part of the process handled such faults before, for example the .NET program that loaded
your library, it still gets them.

## In a native library

A [native library](../libraries/build-a-native-library.html) is a file that another program loads.
It removes its protection again when it is unloaded, so a program can load and unload it as often as
it likes.

If one program loads two libraries made with zero mode, the order matters on Linux and macOS: unload
them in the reverse of the order in which they first called `Catch.Run`. On Windows any order works.

## How it works

Neither .NET's compiled code nor the code here tests a reference for null before each use. It just
reads, and at address 0 the processor refuses. This is called a fault. In .NET, the runtime
receives the fault and turns it into the exception. A zero program has no runtime, so the first
`Catch.Run` installs a function that does this job, called a fault handler.

It treats a fault as a null reference in two cases:

- **The fault is in the program's own compiled C#, at an address below 64 KB.** The fields and
  elements of a null reference are there, because their address is 0 plus their position in the
  object. For a position beyond 64 KB, the compiler adds a test of the reference.
- **The fault is near address 0 in a C function that the C# code called directly**, before that
  function called anything else. One example is `memmove`, which copies a large struct. Another is a
  C function of your own that you gave a null pointer. A throw skips the rest of the C function.

Every other fault goes to the handler that was installed before. That may be the one of .NET, or the
one that [page protection](../memory/catch-arena-mistakes.html) uses to find mistakes with arenas.

Integer division works the same way on x64, where the processor faults on a division by zero. On
arm64 it doesn't, so there the compiled code tests the divisor.
