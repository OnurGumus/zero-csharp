---
title: Catch null references and faults
index: 2
---

# Catch null references and faults

A null dereference is a mistake, but it's one a program can be built to survive: a plugin that
runs code someone just typed, a server that shouldn't go down for one bad request. On .NET a
`catch` gets it as a `NullReferenceException`. The compiled code never checks a reference for
null, there or here: the processor faults on the access, and .NET's runtime turns the fault into
the exception. Zero mode has no runtime to do that, so the fault would end the program at once,
even inside `Catch.Run`, with a signal and no message.

This page is how zero mode turns such faults into exceptions, and where it can't.
[Recover from errors](recover-from-errors.html) is how to get any exception back with `Catch.Run`;
start there. Catching faults comes with SDK 0.22.0: in 0.21.0 a null dereference ends
the program even inside `Catch.Run`.

## What the first `Catch.Run` sets up

The first `Catch.Run` sets a fault handler that does what .NET's runtime does:

```text
  text.Length, text null   no Catch.Run yet        after the first Catch.Run
  ----------------------   ----------------        -------------------------
  load [text + 8] -------> a fault: the program    NullReferenceException,
                           ends with a signal      back at the innermost
                           (exit code 139 on       Catch.Run; with none,
                           Linux), no message      "Unhandled exception:
                                                   NullReferenceException"
                                                   and a trace
```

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

That handler is for Linux, macOS, Android and Windows, where the processor faults. The targets
that compile through LLVM bitcode (WebAssembly, DOS, the C64, the microcontrollers) check a
reference for null in the code before using it, and the check throws: nothing to set up there.

An integer division by zero is a fault too on x64, and comes back as `DivideByZeroException`;
`int.MinValue / -1` comes back as `OverflowException`, as on .NET. arm64 and the bitcode targets
check in the code instead, and those checks have always thrown.

## Which faults it takes

The handler takes only what it's sure is a null reference:

- a fault in the program's own compiled C# code, at an address below 64 KB, where the fields and
  elements of a null reference are (the compiler checks a reference itself before reading further
  into it);
- and a fault near address 0 in a C function the C# code called directly, before that function
  called anything else: `memmove`, which the compiler calls to copy a big struct, or a P/Invoke
  handed a null pointer. Whatever the C function had half done is skipped, as a `throw` skips the
  rest of a method. On Windows a function with an exception handler of its own (`__try`) keeps
  its faults: some system functions check their arguments that way.

Only a fault the processor made counts, not a `SIGSEGV` sent with `kill`. Anything else, such as a
wild pointer, a fault in a host program's code or a stack overflow, goes on to the handler there
was there before (for example, the .NET host or the arena page handler), and usually ends the program as it always did. A
program that never calls `Catch.Run` has no handler.

## In a native library

A native library (`NativeLib=Shared`) takes its handler away when it unloads, so a host can load
and unload one again and again. On Linux and macOS each handler passes on what it doesn't take to
the one set before it, so with two zero libraries in one process, unload them in the reverse of
the order they first ran `Catch.Run` in. Windows keeps a list, and any order works.

## Where it can't

UEFI has no fault handlers, and memory at address 0 reads there: a null reference's field reads as
whatever is at that address. Check for null yourself in code meant for UEFI.

On WebAssembly nothing can jump back up the stack, so a null reference, like any `throw`, ends the
program even inside `Catch.Run`.
