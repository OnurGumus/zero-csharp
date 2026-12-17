---
title: Catch null references and faults
index: 2
---

# Catch null references and faults

Using a null reference is a mistake, but some programs have to survive it: a plugin host that
runs code someone has just typed, a server that shouldn't go down for one bad request. In .NET
a `catch` receives a `NullReferenceException` and the program carries on.

Here the same works through [`Catch.Run`](recover-from-errors.html), which takes the place of
`try` and `catch`. If you haven't used it yet, read [Recover from errors](recover-from-errors.html)
first: this page only adds what happens to null references and divisions by zero.

## Wrap the code in `Catch.Run`

`NoText()` returns null, so reading `.Length` from it is a null dereference. Inside `Catch.Run`
it comes back as an exception value and the program goes on:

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

What comes back is the exception .NET would throw:

| The mistake | What `Catch.Run` returns |
|---|---|
| a field, method or element of a null reference | `NullReferenceException` |
| an integer divided by zero | `DivideByZeroException` |
| `int.MinValue / -1` | `OverflowException` |

## Call `Catch.Run` once, early

Protection starts with the program's first `Catch.Run`. Before it, a null dereference ends the
program with no message at all:

```text
  text.Length, text is null   no Catch.Run yet        after the first Catch.Run
  -------------------------   ----------------        -------------------------
  the read fails ---------->  the program ends        NullReferenceException,
                              with a signal (exit     back at the innermost
                              code 139 on Linux)      Catch.Run. With none
                              and no message          around it: "Unhandled
                                                      exception:
                                                      NullReferenceException"
                                                      and a trace
```

So even a program that doesn't want to recover gains from one `Catch.Run` call at the start
of `Main`, around anything, such as reading its arguments. The call sets the protection up
and it stays. A null reference in the work that follows, outside any `Catch.Run`, then ends
the program with a message and a trace that says where, instead of a bare signal. A program
that never calls `Catch.Run` gets neither.

Don't put the whole program inside the callback for this. `Catch.Run` returns the exception
as a value and prints nothing, so a result you don't look at hides the mistake.

This applies to Linux, macOS, Android and Windows. The next section says why the other
targets differ.

## What differs by target

| Target | A null dereference | An integer division by zero |
|---|---|---|
| Linux, macOS, Android, Windows on x64 | caught after the first `Catch.Run` | caught after the first `Catch.Run` |
| The same on arm64 | caught after the first `Catch.Run` | always throws |
| WebAssembly, DOS, the C64, microcontrollers | always throws | always throws |
| UEFI | **not caught**: reads whatever is at address 0 | arm64: always throws; x64: **not caught** |

- **"Always throws"** means the compiled code tests for the mistake itself and throws an
  ordinary exception. Nothing has to be set up, and `Catch.Run` returns it like any other.
- **On UEFI** there are no fault handlers, and nothing stops the read. A null reference's
  field reads as whatever bytes are at that address. Check for null, and for a zero divisor
  on x64, yourself in code meant for UEFI.
- **On WebAssembly** `Catch.Run` recovers from the null checks the compiler puts in, in an
  SDK built from the repository after 0.25.0. In SDK 0.25.0 no throw can be caught there, so
  the exception ends the program
  ([Not released yet](../../get-started/webassembly.html#not-released-yet)). A trap raised by
  the WebAssembly engine itself ends the call in both.

## What it doesn't catch

Only a real null reference is turned into an exception. These still end the program, or go to
whatever handled them before:

- a wild pointer, one that points at a wrong address instead of at nothing
- a stack overflow
- a `SIGSEGV` sent from outside, with `kill`
- a fault in code that isn't the program's own, such as the host of a native library
- on Windows, a fault inside a system function that handles its own faults (`__try`)

## In a native library

A [native library](../libraries/build-a-native-library.html) removes its handler when it is
unloaded, so a host can load and unload one again and again.

On Linux and macOS each handler passes what it doesn't take to the handler set before it. With
two zero libraries in one process, unload them in the reverse of the order in which they
first ran `Catch.Run`. Windows keeps a list, and any order works.

## How it works

.NET's compiled code never tests a reference for null before using it, and neither does the
code here. The processor faults on the read, and .NET's runtime turns the fault into the
exception. A zero program has no runtime to do that, so the first `Catch.Run` installs a fault
handler that does the same job. It takes a fault as a null reference in two cases:

- The fault is in the program's own compiled C#, at an address below 64 KB. That is where
  the fields and elements of a null reference are. For anything further in, the compiler
  adds a test of the reference itself.
- The fault is near address 0 in a C function that the C# code called directly, before that
  function called anything else. Examples are `memmove`, which the compiler calls to copy a
  large struct, and a P/Invoke that was handed a null pointer. Whatever the C function had
  half done is skipped, as a `throw` skips the rest of a method.

Everything else is passed to the handler that was there before. That may be the .NET host's,
or the one that [page protection](../memory/catch-arena-mistakes.html) installs for arenas.

Integer division is the same story on x64, where the processor faults on a division by zero.
On arm64 the processor doesn't, so the compiled code tests the divisor.

Catching faults needs SDK 0.22.0 or later. In 0.21.0 a null dereference ends the program even
inside `Catch.Run`.
