---
title: Glossary
index: 4
---

# Glossary

These are the words this documentation uses that you may not know from .NET, or that mean
something special here. Each one is explained in plain language, with a link to the page that has
the full story.

| Looking for | Words |
|---|---|
| [The basics](#the-basics) | zero mode, the SDK, the repository, zerocore and lib, bflat, target, ZERO warnings, zero03 |
| [General words about memory](#general-words-about-memory) | allocate, heap, stack, leak, lifetime, buffer, pointer and reference, boxing, closure |
| [Memory in zero mode](#memory-in-zero-mode) | temporary scope, arena, Reset and Destroy, mark, scope, object scope, scratch memory, handle, span, unsafe, debug checks, NoAlloc |
| [Errors and concurrency](#errors-and-concurrency) | Catch.Run, fiber, DotNetProve, Out and In |
| [Targets and builds](#targets-and-builds) | IL, ZeroTarget=dotnet, NativeAOT-LLVM, shadow stack, WASI, page module, JSPI, semihosting |
| [In the samples](#in-the-samples) | Opaque() and Check() |

## The basics

### zero mode

C# or F# compiled into a program that runs without .NET. The user doesn't need .NET installed,
and the program doesn't bring it along. So there is no garbage collector, the part of .NET that
finds objects nobody uses and frees their memory. "A zero program" and "a zero project" mean one
that is built this way. [Zero mode](../get-started/zero-mode.html) shows what this changes in your code.

### the SDK

The NuGet package `ZeroCSharp.Sdk`. A project names it in the first line of its project file, and
then `dotnet build` and `dotnet run` make and run a zero program.
[Your first program](../get-started/install-with-dotnet.html) starts there.

### the repository

The place where the source code of all this is kept:
[zero-csharp on GitHub](https://github.com/OnurGumus/zero-csharp). Some pages end with a section
about its scripts (`./build.sh`, `./run.sh`, `./test.sh`) and folders (`lib/`, `zerocore/`,
`samples/`). Those sections are for people who work on the library itself. You don't need them to
use the SDK.

### zerocore and lib

The two libraries that every zero program uses. **zerocore** has the types that every C# program
needs, such as `object`, `string`, `int`, `Span<T>` and `List<T>`. **lib** has what comes on top:
files, network connections, and tools for memory and errors that .NET doesn't have. Both come
with [the SDK](#the-sdk).

### bflat

The compiler that turns C# into a program for the processor of your machine. It makes the
programs for Linux, macOS, Windows, Android, the iOS simulator and UEFI (a PC without an
operating system). The SDK downloads it and runs it, so you never start it yourself.

### target

The kind of machine a program is built for: Linux, Windows, a web browser, a Commodore 64, a small
board and so on. A project chooses it with the `ZeroTarget` property. [Targets](../platforms/targets.html)
lists them all.

### ZERO warnings

Messages from the SDK while it builds. They start with `ZERO` and a number, such as `ZERO025`.
Some are warnings, and some are errors that stop the build. Each says what it found and what to
do. [Let the build check your code](../errors/check-at-build-time.html) explains the ones
about memory and threads.

### zero03

The name that stands where an ordinary project has `net10.0`: the target framework. The SDK sets
it, and you see it in paths such as `bin/Debug/zero03/`. It tells NuGet that this isn't an
ordinary .NET project, so NuGet doesn't add packages that need .NET in order to run.

## General words about memory

### allocate

To take a piece of memory for something. `new` allocates memory for an object. So do `a + b` on
strings and a list that grows. "This method doesn't allocate" means that it uses only memory it
already has.

### heap

The part of memory where `new` puts objects. In .NET, unused objects there are freed for you. In
a zero program they stay until the program ends, unless you use one of the tools under
[Memory in zero mode](#memory-in-zero-mode).

### stack

The part of memory that holds the local variables of the methods that are running now. When a
method returns, its part is free again at once. The stack is small, so it is only for small
things. `stackalloc` takes a piece of it.

### leak

Memory that the program doesn't need any more but never gives back. In a program that runs for a
long time, a leak in a loop uses more and more memory.
[Find memory leaks](../memory/checks/find-memory-leaks.html) shows how to find one.

### lifetime

The time from the creation of some data to its last use. Data with the same lifetime can be freed
together, and that is the idea behind most memory tools in the library.

### buffer

A piece of memory of a fixed size that you fill and use again, for example to read one line after
another. New data replaces the old, so copy what you want to keep.

### pointer and reference

Both say where something is in memory. A **reference** is what a variable of a class type holds.
A **pointer**, such as `int*`, is a plain address, as in C, and the compiler checks little about
it. If what they point at has been freed, they are called **stale** or **dangling**, and you must
not use them.

### boxing

Putting a number or a struct into a variable of type `object` or of an interface type. The value
is copied into a new object on the [heap](#heap), so boxing allocates.

### closure

The object that the compiler makes for a lambda that uses local variables from the code around
it. It holds those variables. A lambda marked `static` can't use them, so it needs no such
object.

## Memory in zero mode

### temporary scope

A block of code whose new objects are all freed when the block ends. You open it with
`using var scope = Temporary.Open();` in C# or `use scope = Temporary.Open()` in F#. While it
builds, the SDK checks that nothing from the block is used later.
[Memory without a GC](../memory/index.html#a-temporary-scope) has a short example, and
[Reclaim temporary objects in a loop](../memory/temporary/temporary-scopes.html) explains it fully.

### arena

A piece of memory that you create, fill with data, and then empty with one call. You don't free
each thing separately. It suits data that ends together, such as everything for one request or
one level of a game. [Memory without a GC](../memory/index.html#an-arena) introduces it, and
[Work with an arena](../memory/arenas/work-with-an-arena.html) has the details.

### Reset and Destroy

The two ways to free everything in an [arena](#arena). `Reset` empties it and keeps its memory,
so you can fill it again. `Destroy` gives the memory back to the system, and the arena is
finished.

### mark, Save and Restore

A way to free only the newest part of an [arena](#arena). `Save()` returns a **mark**, which
remembers how full the arena is now. `Restore(mark)` frees everything that was added after that.

### scope

In general, a block of code that frees something at its end. On its own, the word usually means
`arena.OpenScope()`: when the `using` block ends, everything added to the [arena](#arena) inside
it is freed. A [temporary scope](#temporary-scope) and an [object scope](#object-scope) do the
same for ordinary objects.

### object scope

A block of code whose new objects (strings, lists, your own classes) go into an [arena](#arena)
of yours. `OpenObjectScope()` frees them when the block ends. `AllocateObjectsHere()` leaves them
in the arena until you empty it yourself. Unlike with a [temporary scope](#temporary-scope), you
have to make sure yourself that nothing is used too late.
[Run ordinary .NET code in an arena](../memory/arenas/run-dotnet-code-in-an-arena.html) shows how.

### scratch memory

Working space for one calculation, such as a copy of an array to sort. You give `Arena.Scratch` a
function, the function asks for the space it needs, and all of it is freed when the function
returns. In .NET you might use `ArrayPool` or a short-lived array.
[Use scratch memory](../memory/arenas/use-scratch-memory.html) shows how.

### handle

A small struct that holds only the address of something bigger. `Arena`, `ArenaList<T>` and
`StrBuilder` are handles. If you copy a handle, you get a second name for the same thing, not a
second thing.

### span

`Span<T>` or `ReadOnlySpan<T>`, the same types as in .NET. A span is a view of some items that are
already in memory, for example five characters in the middle of a string. Making one copies nothing
and [allocates](#allocate) nothing.
[Read text without making strings](../guides/text/read-text-with-spans.html) shows what you can do with one.

### unsafe and SAFETY comments

`unsafe` marks a line where the compiler can't check that memory is used correctly, for example a
call that frees data something may still point at. A comment that starts with `// SAFETY:` says
why the line is right all the same. F# uses the attribute `[<Safety "...">]` for this.
[The memory safety rules](../memory/safety-rules.html) explains both.

### debug checks and page protection

Two checks that stop a program when it uses memory after it was freed. **Debug checks** are done
by the library's own collections. With **page protection**, the operating system blocks every
access to freed memory. Debug builds turn both on for programs on a desktop computer.
[Catch arena mistakes](../memory/checks/catch-arena-mistakes.html) explains them.

### NoAlloc and NoLock

Two attributes you can put on a method. `[NoAlloc]` says that it must not
[allocate](#allocate), and `[NoLock]` that it must not wait for a lock. The build looks at
everything the method calls and gives warning ZERO027 if the promise isn't kept. Memory from an
[arena](#arena) counts as allocating too.
[Check that a method never allocates or waits](../memory/checks/check-a-method-never-allocates.html)
shows both.

## Errors and concurrency

### Catch.Run

A function that runs your code and returns the exception it threw, or `null` if there was none. Use it when you want
an error as a value, and in the few builds where `catch` blocks don't run, such as a native library.
[Return an exception as a value](../errors/recover-from-errors.html#return-an-exception-as-a-value) shows how, and
[When catch blocks don't run](../errors/without-catch-blocks.html) lists those builds.

### fiber

Something like a very light thread. Many fibers take turns on one real thread. One runs until it
has to wait, for example for data from the network, and then the next one runs. `Task.Run`,
`async` and `await` use fibers here, so you may be using them without seeing them.
[Use fibers](../guides/concurrency/use-fibers.html) explains them.

### DotNetProve

A separate tool that checks a method for every possible input, without running it. You write down
what must be true before and after the method, with `Contract.Requires` and `Contract.Ensures`, and
the tool looks for an input that breaks it.
[State and prove contracts](../errors/prove/prove-with-contracts.html) shows how.

### Out and In

The library's own classes for writing to and reading from the console. `Out.Line` does the work of
`Console.WriteLine` and `In.ReadLine` that of `Console.ReadLine`, but without making a new string
for each line. [Read input from the user](../guides/text/read-input.html) and
[Format text](../guides/text/format-text.html) use them.

## Targets and builds

### IL

The form of a program inside an ordinary .NET `.dll` file. It isn't code for a processor yet.
.NET translates it while the program runs. In zero mode the translation happens while you build.

### ZeroTarget=dotnet

A setting that builds your project as an ordinary .NET program, with .NET's garbage collector
and .NET's own exception handling. The library's own types, such as `Arena`, work there too. Use it to debug
and test with .NET's tools, or to share code between a zero program and a .NET one.
[Build for .NET](../platforms/build-for-dotnet.html) explains it.

### ZeroDotnetTypes

A setting for a project that is built for .NET. It chooses which `Task`, streams and network
classes the code uses. `Zero`, the default, means the library's own, so the program behaves as it
does without .NET. `Net` means .NET's, so you can pass them to any other .NET library.

### NativeAOT-LLVM and the bitcode targets

[bflat](#bflat) can't make programs for WebAssembly, DOS, the Commodore 64 or small boards. For
those, the SDK uses a second compiler, NativeAOT-LLVM. It writes the program in **bitcode**, a
form that isn't tied to one processor, and a C compiler for the machine makes the final program
from that. The pages say "the bitcode targets" when something is true for all of these machines.
[Targets](how-a-project-builds.html#the-shared-first-step) shows both ways.

### shadow stack

A second [stack](#stack) that programs for the bitcode targets have. Compiled C# keeps some of its
local variables there. You notice it only on small machines, where it needs some of the little
memory there is.

### WASI

A standard set of functions that a WebAssembly program can call when it runs outside a browser:
files, the clock, printing. The program that runs it, such as wasmtime, supplies them.
[Build for WebAssembly](../platforms/web/build-for-webassembly.html) uses it.

### page module

A WebAssembly file that is made for a web page (`ZeroWasmModule=page`). It stays loaded while the
page is open, and the page calls its functions.
[Make web components](../platforms/web/make-web-components.html) builds one.

### JSPI

JavaScript Promise Integration, a feature of browsers. With it, WebAssembly code can wait for
something slow, such as a download, while the page goes on working. A
[page module](#page-module) that makes HTTP requests needs a browser that has it.

### semihosting

A way for a program on a small board to use the computer that the board is connected to. The
program can print a line on that computer's screen or read one of its files. It also works when
the board is only simulated.
[Build for microcontrollers](../platforms/microcontrollers/build-for-microcontrollers.html) uses it.

## In the samples

### Opaque() and Check()

Two small functions in the sample programs that these pages quote. They aren't part of the
library.

`Check` takes a name and a condition, and reports whether the condition is true. `Opaque(5)`
simply returns 5, but the compiler can't see that. Otherwise it would work out the result while
it builds, and the code we want to show would disappear from the program.
