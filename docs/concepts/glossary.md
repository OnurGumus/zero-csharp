---
title: Glossary
index: 8
---

# Glossary

The words these pages use that .NET doesn't, each in a sentence or two, with a link to the page
that explains it in full. They are in the order a newcomer meets them, not in alphabetical
order.

## The basics

### zero mode

A C# or F# program built without the .NET runtime, garbage collector or JIT compiler.
The compiler turns the program and the library code it uses into one native file.
[Reflection](../how-to/libraries/use-reflection.html) is opt-in and limited to selected types.
"A zero program" and "a zero project" mean one built this way.
[Zero mode](zero-mode.html) has the whole picture.

### the SDK

`ZeroCSharp.Sdk`, the NuGet package a project file names in its first line. With it,
`dotnet build` and `dotnet run` make and run a zero program.
[Your first program](../get-started/install-with-dotnet.html) starts there.

### the repository

The source of all this, [zero-csharp on GitHub](https://github.com/OnurGumus/zero-csharp).
Some pages mention its scripts (`./build.sh`, `./run.sh`, `./test.sh`) and folders (`lib/`,
`zerocore/`, `samples/`, `scripts/`). Those are for people who have cloned it to work on the
library itself. A project that uses the SDK needs none of them.

### zerocore and lib

The two libraries every zero program is built with. **zerocore** is the core: `object`,
`string`, `int`, `Span<T>`, `List<T>` and the other `System` types. **lib** is what is added
on top: arenas, the arena collections, files, sockets, fibers, `Catch.Run`. In the repository
they are the folders `zerocore/` and `lib/`; in a project both come with the SDK.

### bflat

The compiler that turns C# into a native program for Linux, macOS, Windows, Android, iOS and
UEFI. The SDK downloads it and runs it. You don't call it yourself.

### target

Where a program runs: Linux, macOS, Windows, WebAssembly, DOS, a Commodore 64, a
microcontroller and so on. A project picks one with the `ZeroTarget` property.
[Targets](targets.html) lists them all.

### ZERO warnings

Messages from the SDK's part of the build start with `ZERO` and a number, such as `ZERO025`.
Each says what it found and what to do.
[Let the build check your code](../how-to/errors/check-at-build-time.html) explains the ones
about memory and threads.

### zero03

The target framework of a zero project, where a .NET project has `net10.0`. The SDK sets it;
you see it in paths such as `bin/Debug/zero03/`. It keeps NuGet from adding an ordinary .NET
package, which needs the .NET runtime, to a zero program.

## Memory

### temporary scope

A block in which Zero reclaims new objects together at the end. Use
`using var scope = Temporary.Open();` in C# or `use scope = Temporary.Open()`
in F#. The native SDK checks that a temporary reference can't outlive
the block. [Count a list or keep a string](../how-to/memory/temporary-scopes.html)
to see which results can leave.

### arena

A block of memory that hands out pieces from front to back and frees all of them at once.
It takes the place of the garbage collector for data with a known lifetime: one arena per
request, per frame, per level. [Memory without a GC](memory.html) explains them.

### Reset and Destroy

The two ways to free an arena. `Reset` empties it and keeps the arena for reuse. `Destroy`
gives its memory back to the system.

### mark, Save and Restore

`Save()` remembers how full an arena is and returns that as a mark. `Restore(mark)` frees
everything allocated since. It is how a part of an arena is freed.

### scope

`Save` and `Restore` as a `using` block: `arena.OpenScope()` saves, and the end of the block
restores. Everything allocated in the arena inside the block is freed when the block ends.

### object scope

A block in which ordinary objects, including strings and lists, come from an arena.
`OpenObjectScope()` frees them when the block ends. `AllocateObjectsHere()` restores
the previous allocator at the end of the block and leaves the objects in the arena.
[Run ordinary .NET code in an arena](../how-to/memory/run-dotnet-code-in-an-arena.html) shows
how.

### scratch memory

Memory for the length of one call. `Arena.Scratch` gives a lambda a temporary arena and frees
it when the lambda returns. It is what .NET code would use `ArrayPool` or a short-lived
`List<T>` for. [Use scratch memory](../how-to/memory/use-scratch-memory.html) shows how.

### handle

A small struct that holds one pointer to something in an arena, such as `Arena`,
`ArenaList<T>` or `StrBuilder`. Copying a handle doesn't copy the thing: both copies point at
the same one.

### span

`Span<T>` and `ReadOnlySpan<T>`, as in .NET: a view of elements that something else owns.
These pages use spans far more than .NET code usually does, because reading through one
allocates nothing.

### unsafe and SAFETY comments

C# 15's memory safety rules make `unsafe` mean "the compiler can't check this; the caller
promises it is right". The library marks the calls that can leave a pointer to freed memory,
such as `arena.Reset()`, so they need an `unsafe` block, and by convention a `// SAFETY:`
comment says why the call is right. [The memory safety rules](safety-rules.html) explains
them.

### debug checks and page protection

Two checks, on in Debug builds on a desktop, that stop a program when it uses memory an arena
has freed. [Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html) explains both.

### NoAlloc and NoLock

Two attributes for a method that must not allocate memory (`[NoAlloc]`) or wait for a lock
(`[NoLock]`). The build follows everything the method calls and warns (ZERO027) when it
finds an allocation or a wait. Memory from an [arena](#arena) counts as an allocation.
[Check that a method never allocates or waits](../how-to/memory/check-a-method-never-allocates.html)
shows both.

## Errors and concurrency

### Catch.Run

What takes the place of `try` and `catch`. In a zero program a `catch` block never runs: a
`throw` ends the program with a message. `Catch.Run` runs a function and returns what it
threw, as a value. [Recover from errors](../how-to/errors/recover-from-errors.html) shows
how.

### fiber

A thread the program switches itself, without the operating system. Many fibers share one
real thread; one runs until it waits for something (a socket, a timer, another fiber), and
then the next one runs. `Task.Run`, `async` and `await` run on fibers here.
[Use fibers](../how-to/concurrency/use-fibers.html) explains them.

### DotNetProve

A tool that checks a method against its contract (`Contract.Requires`, `Contract.Ensures`)
for every possible input, without running the program.
[State and prove contracts](../how-to/errors/prove-with-contracts.html) shows how.

### Out and In

The library's own classes for standard output and input. `Out.Line` and `In.ReadLine` do
what `Console.WriteLine` and `Console.ReadLine` do, without making a string for the line.
[Read input from the user](../how-to/text/read-input.html) and
[Format text](../how-to/text/format-text.html) use them.

## Targets and builds

### ZeroTarget=dotnet

The same project built as an ordinary .NET program, with .NET's runtime and garbage
collector, and the library's API on top. It is for debugging and testing with .NET's tools,
and for sharing code between a zero program and a .NET one.
[Build for .NET](../how-to/platforms/build-for-dotnet.html) explains it.

### ZeroDotnetTypes

A choice a project makes when it is built for .NET. `Zero`, the default, keeps the library's
own `Task`, streams and sockets, so the program behaves as its native build does. `Net` uses
.NET's own, so the code can work with any other .NET library.

### NativeAOT-LLVM and the bitcode targets

bflat can't make programs for WebAssembly, DOS, a Commodore 64 or a microcontroller. For
those, a second compiler, NativeAOT-LLVM, turns the C# into LLVM bitcode, and the C compiler
of each machine finishes the job. Pages call these "the bitcode targets" where they share a
limit. [Targets](targets.html#the-shared-first-step) shows the two roads.

### shadow stack

On the bitcode targets, a second stack in ordinary memory where compiled C# keeps some of
its local variables. It matters on small machines, where its size is one more thing to fit.

### WASI

The WebAssembly System Interface: the standard functions (files, the clock, standard output)
that a WebAssembly program outside a browser can call. Runtimes such as wasmtime provide
them. [Build for WebAssembly](../how-to/web/build-for-webassembly.html) uses it.

### page module

A WebAssembly module built for a web page (`ZeroWasmModule=page`) instead of for WASI. It
stays loaded, and the page calls its functions for as long as it is open.
[Make web components](../how-to/web/make-web-components.html) builds one.

### JSPI

JavaScript Promise Integration, a browser feature. It lets WebAssembly code call something
slow, such as `fetch`, as if the call blocked, while the page keeps running. A page module
that makes HTTP requests needs a browser that has it.

### semihosting

A way for a program on a microcontroller, or in an emulator of one, to ask the computer it
is attached to for input and output: print a line, read a file.
[Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html) uses it.

## In the samples

### Opaque() and Check()

Small helpers in the sample programs these pages quote. `Opaque(5)` returns 5 in a way the
compiler can't see through, so it can't work the answer out at build time and remove the
code being shown. `Check` prints whether a result is what it should be. Each sample defines
its own; neither is part of the library.
