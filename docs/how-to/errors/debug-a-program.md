---
title: Debug a program
index: 3
---

# Debug a program

A zero-mode program is native code with debug information, so you debug it with a native debugger.
On macOS and Linux that's LLDB, from VS Code through the CodeLLDB extension or on the command line.
On Windows, where the linker writes a PDB next to the program, it's Microsoft's debugger, through
VS Code's C/C++ extension. The C# debugger that comes with VS Code's C# extension can't attach,
because there is no .NET runtime in the program for it to talk to.

This guide covers projects made with the .NET SDK
([Install with dotnet](../../get-started/install-with-dotnet.html)). The same project can also be built
as an ordinary .NET program, `dotnet build -p:ZeroTarget=dotnet`, and debugged with .NET's own
debugger, with C# names and every .NET tool; [Build for .NET](../platforms/build-for-dotnet.html) says how and
what differs there. A program on a real Pico 2 is debugged over a Debug Probe, so far from a
checkout of the repository: [Debug on a Pico 2](../platforms/build-for-microcontrollers.html#debug-on-a-pico-2).

## Debug builds aren't optimized

`dotnet build` and `dotnet run` build the Debug configuration, and the SDK compiles Debug without
optimizations (bflat's `-O0`). The debugger then stops on the line you put a breakpoint on, steps one
line at a time, and shows every local variable. `-c Release` builds an optimized program:

```bash
dotnet build                 # bin/Debug/zero03/: unoptimized, for debugging
dotnet build -c Release      # bin/Release/zero03/: optimized, for speed and size
```

`ZeroOptimizeFor` chooses for yourself, whatever the configuration: `None`, `Speed` or `Size`. In an
optimized program the debugger still works, but breakpoints can land on a nearby line, stepping jumps
around, and some variables show values that are out of date.

A Release build also leaves out the debug information and the symbol table, so a debugger sees no
names in it; `ZeroStripSymbols` set to `false` keeps them.

An unoptimized program is bigger and slower. `Minimal` is about 57 KB on Linux in Debug and about
15 KB in Release; the storyteller from `dotnet new zerollama` takes about twice as long. Time and
measure Release builds.

## Debug builds check more

A Debug build also turns on checks that stop the program at a mistake, instead of letting it read
freed memory and go on:

- **`Arena.DebugChecks`** on Linux, macOS, Windows, the iOS simulator, Android and .NET: freed
  memory reads as `0xDD` bytes, and a collection used after its memory was freed, or by two threads
  at once, stops the program with a message.
- **`Arena.GuardPages`** on Linux, macOS, Windows and the iOS simulator (programs, not native
  libraries): freed pages are taken away, so any later use of them stops the program.
- **The leak report** on arm64 Linux, macOS, the iOS simulator and Android: when `Main` returns,
  stderr lists the arenas never destroyed, object scopes never disposed and `NativeMemory` blocks
  never freed, with where each was made. It comes with the next SDK release.

None of them is in a Release build, nor on the C64, the X16 or the microcontrollers.
[Catch arena mistakes](../memory/catch-arena-mistakes.html#debug-builds-have-the-first-two-on)
shows each, with the properties (`ZeroDebugChecks`, `ZeroGuardPages`, `ZeroLeakReport`) that turn
them on or off in any configuration. Two more checks are for particular problems:
`Fiber.WatchdogMilliseconds` stops a fiber that keeps the others waiting
([Run green threads](../concurrency/use-fibers.html#find-a-fiber-that-keeps-the-others-waiting)),
and in the repository `ZERO_STACK_CHECK=1` finds a program that nearly ran out of stack on the
small machines ([Other checks](../memory/catch-arena-mistakes.html#other-checks)).
Some mistakes the build finds before the program runs at all:
[Let the build check your code](check-at-build-time.html).

## In VS Code

Projects made by `dotnet new zero` (C#, or F# with `-lang F#`), `zerollama`, `zerosdl` and
`zerogpu` come with a `.vscode` folder that sets everything up:

| File | What it does |
|---|---|
| `launch.json` | builds the project, then starts `bin/Debug/zero03/<project>` in the integrated terminal, so the program can read what you type: under CodeLLDB, or under Microsoft's debugger in the configuration named `(Windows)` |
| `tasks.json` | the `build` task (`dotnet build`), also the default build task (⇧⌘B or Ctrl+Shift+B) |
| `settings.json` | `debug.allowBreakpointsEverywhere`, which lets you set breakpoints in `.cs` files without the C# debugger |
| `extensions.json` | recommends CodeLLDB, so VS Code offers to install it |
| `zero_lldb.py` | shows `string`, `Span<char>` and `ReadOnlySpan<char>` as text in LLDB (see below) |
| `zero.natvis` | the same for Microsoft's debugger, on Windows |

To debug on macOS or Linux:

1. Open the project's folder in VS Code (the folder with the `.csproj`, so VS Code finds `.vscode`).
2. Install CodeLLDB (`vadimcn.vscode-lldb`) when VS Code offers it. The first time it starts, it
   downloads its own LLDB.
3. Click in the margin next to a line of `Program.cs` to set a breakpoint, and press F5.

If VS Code says `Configured debug type 'lldb' is not supported`, CodeLLDB isn't installed yet. If it
says to restart before reinstalling CodeLLDB, quit VS Code completely and open it again.

On Windows, install the C/C++ extension (`ms-vscode.cpptools`) instead, choose `Debug <project>
(Windows)` in the Run and Debug view, and press F5. CodeLLDB on Windows stops on the right line but
shows no variables: the PDB's functions lack a type record that LLDB needs to read their locals, and
Microsoft's debugger doesn't.

For a project made before these files existed, copy the `.vscode` folder from a new
`dotnet new zero` project and change the program's name in `launch.json`. To pass arguments to the
program, add them to `"args"` in `launch.json`.

## On the command line

The same works with LLDB directly. A breakpoint by file and line, standard input from a file, and the
locals when it stops:

```bash
lldb bin/Debug/zero03/Hello
(lldb) command script import .vscode/zero_lldb.py
(lldb) b Program.cs:17
(lldb) process launch -i input.txt
(lldb) frame variable
```

On Windows, `cdb` from the Windows SDK's Debugging Tools reads the PDB. `.nvload` loads the natvis
file, `bp` with a file and line in backquotes sets the breakpoint, and `dv` lists the locals:

```text
cdb -lines bin\Debug\zero03\Hello.exe
0:000> .nvload .vscode\zero.natvis
0:000> bp `Hello!Program.cs:17`
0:000> g
0:000> dv
```

## Strings and spans

LLDB doesn't know C#'s types, so a span of characters would show as a pointer and a length.
`zero_lldb.py` teaches it to show the text instead:

```text
(S_P_CoreLib_System_ReadOnlySpan_1<Char>) name = "Ann" length=3
(S_P_CoreLib_System_Span_1<Char>) buffer = "Ann" + 61 \0 length=64
(String &) greeting = 0x000000010000c788 "Hello, world"
```

Characters past the end of the text in a buffer show as a count of `\0`s, quotes and control
characters are escaped, and text over 1024 characters is cut off with `...`. Expanding a variable
still shows its fields. Spans of other element types show as LLDB shows any struct: a pointer to
the first element and a length.

On Windows, `zero.natvis` does the same for Microsoft's debugger, showing a span as its text and
length (`"Ann" length=3`) and a string as its text.

## When a program stops

A program that stops on a mistake prints why on stderr: an exception nothing caught, an index out of
range, a guard in the library. Without a debugger attached, that message is often all there is, so
on Linux, macOS, Windows, iOS and Android a Debug build also prints where it was, one line under the
message:

```text
Unhandled exception: the queue is empty
at +0x1487c +0x14b60 +0x2a0c +0x2002c
```

Each number is a call the program was in, innermost first: a return address, as an offset from the
start of the program, so it is the same however the system placed the program in memory. The first
ones are inside the code that stopped the program (`FailFast` and the helpers that call it). The
program has no names to print: with them it would be twice the size.

The names are in the linker's map, which the build writes next to the program whenever the trace is
on (`bin/Debug/zero03/<project>.map`). `dotnet run` reads it: it runs the program as it is, and when
the program stops with a trace, it prints the methods under it:

```text
Unhandled exception: the queue is empty
at +0x1487c +0x14b60 +0x2a0c +0x2002c
   at Queues_Program__Take +0x24
   at Queues_Program__Main +0x58
```

The frames of `FailFast` and the helpers that call it are left out. For a trace you saved, from a run
without `dotnet run` or from someone else's machine, give the file to the `ZeroNameTrace` target:

```sh
dotnet build -t:ZeroNameTrace -p:ZeroTrace=crash.txt
```

It needs the map of the very build that printed the trace: same code, same configuration, same
target (`-p:ZeroTarget=...` for another one). Keep the map with a program you hand out. On iOS and
Android, `dotnet run` prints only the line, so name it with `ZeroNameTrace`. In this repository,
`run.sh` does the same for the samples, with the maps `build.sh` keeps.

`dotnet run` names only the trace of the program it started: a program that one starts, or a native
library it loads, prints its own line, left as offsets, since the map isn't theirs. On Linux, Android
and Windows, an output folder whose path below the project has a space gets no map (the linker can't
be given such a path): the trace keeps its offsets.

Methods the compiler inlined don't have a line of their own: they show as the method they were inlined
into. On Windows, generic methods whose code came out the same for two types are one function, under
one of the two names.

The trace costs about 1.4 KB of a Linux program and 600 bytes of a macOS one, so Release builds leave
it out unless you ask for it: `StackTraceSupport` set to `true`, as in .NET (`false` leaves it out of
Debug builds too). With it on, a Release build writes its map as well. `ZeroTraceNames` set to `false`
has `dotnet run` start the program directly, without naming its trace. It isn't printed on
WebAssembly, DOS, UEFI or the microcontrollers. The Commodore 64 prints its own (`at $0DE4 $1DD9`),
which the repository's `c64/run.sh` names.

### Log where a caught exception came from

A program that [recovers from an error](recover-from-errors.html) and goes on has no crash trace to
look at. With tracing on, `Exception.StackTrace` records where a caught exception was last thrown,
on Linux, macOS, Windows, iOS and Android, as the same line of offsets. Log it along with the
message:

```text
at +0x1487c +0x14b60 +0x2a0c +0x2002c
```

`ZeroNameTrace` names it from the saved log, as above. The trace holds at most 32 return addresses,
innermost first, including the throw helpers. Each throw records its own, as .NET's `throw error;`
does: throwing an exception again, from somewhere else, replaces its trace. (C#'s `throw;`, which
keeps it on .NET, needs a running catch block, and zero mode has none.) The one exception every
out-of-memory throw shares keeps its first trace, as other threads can throw it at the same time.
Before a throw, with tracing off, or on a target without a walker, `StackTrace` is null.

The trace's buffer is allocated with the exception, in its arena or on the heap, not in the throw's
scratch memory. Capturing makes no managed or arena allocation and leaves `errno` (Windows: the last
error) as it was. Each read of `StackTrace` makes a string in the current object allocator. Where
tracing is on, every exception is 264 bytes bigger (on 64-bit targets), every `new` of an object at
least an exception's size checks whether it is one, and each throw walks the stack, some
microseconds on Linux.

## Find where the time goes

A zero-mode program is a native program, so the system's own profilers read it as they read a C
program: `perf` on Linux (`perf record ./MyApp`, then `perf report`), Instruments' Time Profiler on
macOS (`xcrun xctrace record --template 'Time Profiler' --launch -- ./MyApp`), and Windows'
Performance Recorder or Visual Studio's CPU profiler. Profile a Release build, since a Debug one
isn't optimized, and keep its names with `ZeroStripSymbols` set to `false`; the functions then show
with the compiler names described below.

.NET's own tools, `dotnet-trace`, `dotnet-counters` and Visual Studio's .NET profilers, need .NET's
runtime: use them on the same project built with `-p:ZeroTarget=dotnet`
([Build for .NET](../platforms/build-for-dotnet.html)), where the garbage collector, not arenas,
manages the objects. For where the memory goes, rather than the time, `ZeroAllocationReport` lists
the places that allocate the most and never free it
([Find where scopes belong](../memory/catch-arena-mistakes.html#objects-that-pile-up-on-the-heap)).

## What to expect

- **Names are compiler names.** In the call stack, `Main` is `Hello_Program___Main__` on Linux and
  `_zero_native_osx_arm64_Program___Main__` on macOS, and types carry their namespace:
  `S_P_CoreLib_System_Span_1<Char>` is `Span<char>`. To break in a function, use its file and line
  rather than its C# name.
- **On macOS, the debug information stays in `obj/`.** The program refers to the object file the
  build left in `obj/Debug/zero03/`, and LLDB reads the information from there. Keep `obj/` while you
  debug, or run `dsymutil bin/Debug/zero03/<project>` to collect it into a `.dSYM` next to the
  program. (Apple's `dwarfdump` reports that object file as malformed; LLDB reads it correctly.)
- **A `[DllImport]` of a library that isn't linked fails differently.** Both builds fail, but in
  Debug bflat stops with `Expected type 'Internal.Runtime.CompilerHelpers.InteropHelpers' not found`
  instead of naming the function. Either way, add the library to `ZeroDllImports`.
- **A Debug build can allocate where a Release build doesn't.** Comparing two record structs with
  `==` boxes them in unoptimized code: an allocation per comparison, which in zero mode is never
  freed unless it's in an arena. Check allocation counts (`GC.GetTotalAllocatedBytes`) in Release.
