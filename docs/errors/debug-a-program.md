---
title: Debug a program
index: 6
---

# Debug a program

You can stop a zero program at a line, look at its variables and go on step by step, as you do with a
.NET program. Only the debugger is a different one. The C# debugger of VS Code talks to the .NET
runtime, and a zero program has none: it is a native program, like one written in C. So you use a
debugger for native programs:

| Your system | Debugger | In VS Code |
|---|---|---|
| macOS, Linux | LLDB | the CodeLLDB extension |
| Windows | Microsoft's debugger | the C/C++ extension |

This page shows how to do that in VS Code and on the command line.

<a id="when-a-program-stops"></a>
<a id="log-where-a-caught-exception-came-from"></a>

If your program has already stopped with a line such as `at +0x1487c +0x14b60`, you don't need a
debugger to find the place:
[Find where a program stopped](#find-where-a-program-stopped).

## In VS Code

A project made with `dotnet new zero` already has all the settings, in its `.vscode` folder. For
macOS and Linux:

1. Open the project's folder in VS Code, the one with the `.csproj` or `.fsproj` file. VS Code only
   finds the settings if you open this folder and not the one above it.
2. VS Code offers to install the extension CodeLLDB (`vadimcn.vscode-lldb`). Accept. The first time it
   starts, it downloads its own copy of LLDB.
3. Click in the margin to the left of a line in your program. A red dot appears: a *breakpoint*, a
   place where the program will stop.
4. Press F5. VS Code builds the program and starts it in the terminal at the bottom, where you can
   also type its input. At the breakpoint the program stops, and the variables appear on the left.

On Windows:

1. Open the project's folder in the same way.
2. Install the C/C++ extension (`ms-vscode.cpptools`).
3. In the Run and Debug view, choose `Debug <project> (Windows)`.
4. Set a breakpoint and press F5.

CodeLLDB also runs on Windows, and stops on the right line, but it shows no variables there. The
compiler's debug information for Windows lacks a detail that LLDB needs. Microsoft's debugger doesn't
need it.

### Pass arguments to the program

Add them to `"args"` in `.vscode/launch.json`:

```json
"args": ["orders.txt", "--verbose"],
```

### Add the settings to an existing project

Make a new project with `dotnet new zero`, copy its `.vscode` folder into yours, and change the name
of the program in `launch.json`. The folder also comes with the templates `zerollama`, `zerosdl` and
`zerogpu`. It contains:

| File | What it does |
|---|---|
| `launch.json` | says how to start the program: one entry for CodeLLDB, and one for Windows |
| `tasks.json` | runs `dotnet build` before each start, and when you press Ctrl+Shift+B (⇧⌘B on a Mac) |
| `settings.json` | allows breakpoints in `.cs` files without the C# debugger |
| `extensions.json` | makes VS Code offer to install CodeLLDB |
| `zero_lldb.py`, `zero.natvis` | show strings and spans as text, in LLDB and in Microsoft's debugger |

### When it doesn't start

- `Configured debug type 'lldb' is not supported` means that CodeLLDB isn't installed yet.
- If VS Code asks you to restart before you install CodeLLDB again, quit it completely and open it
  again.

## On the command line

LLDB also works in a terminal. This example uses the program that `dotnet new zero` makes. It asks for
a name and prints a greeting. Put the input in a file, build the program, and start LLDB with it:

```bash
echo Ann > input.txt
dotnet build
lldb bin/Debug/zero03/Hello
```

Then type these commands. `(lldb)` is the prompt:

```text
(lldb) command script import .vscode/zero_lldb.py
(lldb) b Program.cs:17
(lldb) process launch -i input.txt
(lldb) frame variable
(lldb) bt
```

The first one makes strings readable. `b` sets a breakpoint at line 17. `process launch` starts the
program with its input from the file. When it stops, `frame variable` shows the variables, among them:

```text
(S_P_CoreLib_System_Span_1<Char>) buffer = "Ann" + 61 \0 length=64
(int) length = 3
(S_P_CoreLib_System_ReadOnlySpan_1<Char>) name = "Ann" length=3
```

`bt` shows which methods are running. `n` goes to the next line, `c` goes on to the next breakpoint,
and `q` quits.

On Windows, use `cdb` from the Debugging Tools of the Windows SDK. `bp` sets the breakpoint, `g` starts
the program, and `dv` shows the variables:

```text
cdb -lines bin\Debug\zero03\Hello.exe
0:000> .nvload .vscode\zero.natvis
0:000> bp `Hello!Program.cs:17`
0:000> g
0:000> dv
```

<a id="strings-and-spans"></a>

## Read what the debugger shows

**Types and methods have longer names.** The debugger shows the names the compiler uses. They contain
the library and the namespace: `S_P_CoreLib_System_Span_1<Char>` is `Span<char>`. `Main` is
`Hello_Program___Main__` on Linux and `_zero_native_osx_arm64_Program___Main__` on macOS. So to stop
in a method, set the breakpoint by file and line.

**Text in a string or a span is shown as text.** This is the work of `zero_lldb.py` and `zero.natvis`.
A span that isn't filled shows the unused places as a count: `"Ann" + 61 \0` means three letters and 61
zero characters. Text longer than 1024 characters is cut off with `...`. You can still open a variable
to see its fields.

**Other spans are shown as two fields:** the address of the first element, and the length.

## Debug and Release builds

`dotnet build` and `dotnet run` make a *Debug* build. `-c Release` makes a *Release* build:

```bash
dotnet build                 # bin/Debug/zero03/
dotnet build -c Release      # bin/Release/zero03/
```

| | Debug | Release |
|---|---|---|
| Speed and size | slower and larger | optimized |
| In a debugger | stops on the exact line, shows every variable | no names at all |
| [Checks for memory mistakes](#debug-builds-check-more) | on, on most systems | off |

Use Debug builds to find mistakes, and Release builds to measure time and size. The difference is
large: the program from `dotnet new zerollama` takes about twice as long in Debug, and the
repository's smallest sample is about 57 KB on Linux in Debug and about 15 KB in Release.

Memory can differ too. In a Debug build, comparing two record structs with `==` makes an object each
time, and in a Release build it doesn't. So if you count allocations, for example with
`GC.GetTotalAllocatedBytes`, do it in Release.

Two settings in the project file change this:

- `ZeroStripSymbols` set to `false` keeps the names in a Release build, so that you can debug it. In an
  optimized program, a breakpoint may stop at a nearby line, steps jump back and forth, and some
  variables show old values.
- `ZeroOptimizeFor` set to `None`, `Speed` or `Size` chooses the optimization yourself, for both kinds
  of build.

<a id="debug-builds-check-more"></a>

### Debug builds check more

A Debug build also stops the program when it makes certain memory mistakes. Without these checks, the
program would read memory that was already freed and go on with wrong values.

| Check | What it finds | Where it is on |
|---|---|---|
| `Arena.DebugChecks` | a collection used after its memory was freed, or by two threads at once. Freed memory is filled with the byte `0xDD`. | Linux, macOS, Windows, the iOS simulator, Android, .NET |
| `PageProtection.UseAfterFree` | any use of freed arena memory | Linux, macOS, Windows, the iOS simulator; not in native libraries |
| the leak report | arenas, object scopes and `NativeMemory` that were never freed. It is printed when `Main` returns. Needs SDK 0.22.0. | Linux, macOS, the iOS simulator and Android, on arm64 |

None of them is on in a Release build, or on WebAssembly, DOS, UEFI, the C64, the X16 and the
microcontrollers.
[Catch arena mistakes](../memory/checks/catch-arena-mistakes.html#sdk-defaults) explains the first two and
their settings, and [Find memory leaks](../memory/checks/find-memory-leaks.html) the last one. The build
itself finds some mistakes even earlier: [Let the build check your code](check-at-build-time.html).

If a program with [fibers](../reference/glossary.html#fiber) seems to hang, one fiber may be keeping
the others waiting. `Fiber.WatchdogMilliseconds` finds it
([how](../guides/concurrency/use-fibers.html#find-a-fiber-that-keeps-the-others-waiting)).

## Use .NET's debugger instead

You can build the same project as an ordinary .NET program and debug it with the tools you know, with
the C# names of everything:

```bash
dotnet build -p:ZeroTarget=dotnet
```

This is useful for mistakes in the logic of the program. It doesn't help with memory mistakes, because
.NET's garbage collector manages the objects there.
[Build for .NET](../platforms/build-for-dotnet.html) says how to do it and what else differs.

<a id="find-where-the-time-goes"></a>

## Find where the time goes

A *profiler* shows which methods a program spends its time in. A zero program works with the ones of
the system. Build it in Release, because a Debug build isn't optimized, and keep the names:

```bash
dotnet build -c Release -p:ZeroStripSymbols=false
```

| System | Profiler |
|---|---|
| Linux | `perf record ./MyApp`, then `perf report` |
| macOS | `xcrun xctrace record --template 'Time Profiler' --launch -- ./MyApp`, which opens in Instruments |
| Windows | Windows Performance Recorder, or the CPU profiler of Visual Studio |

`dotnet-trace`, `dotnet-counters` and the .NET profilers of Visual Studio need the .NET runtime. Use
them on a build made with `-p:ZeroTarget=dotnet`.

To see where the *memory* goes, set `ZeroAllocationReport`. It lists the places that make the most
objects that are never freed
([Find where scopes belong](../memory/checks/find-memory-leaks.html#find-what-fills-the-heap)).

## Details for macOS and for hardware

- **Keep the `obj/` folder on macOS.** The program there only refers to its debug information, which
  stays in `obj/Debug/zero03/`. If you delete that folder, the debugger shows no lines. To collect the
  information in one place next to the program, run `dsymutil bin/Debug/zero03/<project>`. (Apple's
  `dwarfdump` calls that file malformed, but LLDB reads it correctly.)
- **A program on a real Pico 2** is debugged through a Debug Probe, a small device between the computer
  and the board. So far this needs a copy of the zero-csharp repository
  ([Debug on a Pico 2](../platforms/microcontrollers/run-on-a-real-pico-2.html#debug-on-a-pico-2)).
- **A C function whose library isn't linked** gives a confusing error in a Debug build:
  `Expected type 'Internal.Runtime.CompilerHelpers.InteropHelpers' not found`. A Release build names
  the function instead. In both cases, add the library to `ZeroDllImports`
  ([SDK properties](../reference/sdk-properties.html)).

## Find where a program stopped

A program that stops on a mistake prints why: an exception nothing caught, an index out of range, or
memory used after it was freed. Usually you also want to know where. A Debug build prints that as a
line of numbers, and this part shows how to turn the numbers into the names of your methods. You don't
need a debugger for it.

<a id="find-where-a-program-stopped-when-a-program-stops"></a>

### With dotnet run, the names come by themselves

This program takes two items from a queue that has only one:

```csharp no-sample
using System;

static class Program
{
    static int[] waiting = { 7 };
    static int count = 1;

    static void Main()
    {
        int first = Take();
        Console.WriteLine($"took {first}");
        int second = Take();
        Console.WriteLine($"took {second}");
    }

    static int Take()
    {
        if (count == 0)
            throw new InvalidOperationException("the queue is empty");
        count--;
        return waiting[count];
    }
}
```

`dotnet run` prints this (here on a Mac):

```text
took 7
Unhandled exception: the queue is empty
at +0x54f8 +0x2e34 +0x37a4 +0x5ef0 +0x7aa4 +0x79c4 +0x80e8
   at zero_native_osx_arm64_Program__Take +0x84
   at zero_native_osx_arm64_Program__Main +0x74
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

Read the list from the top. The program stopped in `Take`, which was called by `Main`. The last line is
code that starts every program.

The names are the ones the compiler uses. They begin with the name of the library, and `Program__Take`
is the method `Take` of the class `Program`. The number after a name is a position inside the compiled
method. It isn't a line number.

The line that begins with `at +0x` comes from the program itself. It contains one number for each method
that was running, the innermost first. Each number is a position in the program file. `dotnet run` looks
the numbers up and prints the names. It leaves out the first few, which belong to the code that prints
the message.

Why doesn't the program print the names itself? It would have to contain them all, and that would make
it about twice as large.

<a id="give-names-to-a-trace-you-saved"></a>

### Give names to a trace you saved

If you start the program without `dotnet run`, or someone else runs it on another computer, you get only
the numbers:

```text
Unhandled exception: the queue is empty
at +0x54f8 +0x2e34 +0x37a4 +0x5ef0 +0x7aa4 +0x79c4 +0x80e8
```

Save these lines in a file, for example `crash.txt`, in your project's folder. Then run:

```sh
dotnet build -t:ZeroNameTrace -p:ZeroTrace=crash.txt
```

It prints the text again with the names in place of the numbers:

```text
Unhandled exception: the queue is empty
   at zero_native_osx_arm64_Program__Take +0x84
   at zero_native_osx_arm64_Program__Main +0x74
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

The names come from the *map*, a file that the build writes next to the program:
`bin/Debug/zero03/<project>.map`. It must be the map of exactly the build that printed the numbers: the
same code, the same configuration and the same target. After any change to the code the positions are
different, and the names would be wrong. So when you give a program to someone, keep its map. If the
program was built for another target, add the target, for example `-p:ZeroTarget=linux-x64`.

### Get a trace from a Release build

A Release build prints only the message. To get the numbers and the map as well, set .NET's property
`StackTraceSupport` in the project file:

```xml
<StackTraceSupport>true</StackTraceSupport>
```

This adds about 1.4 KB to a Linux program and 600 bytes to a macOS one. With `false`, a Debug build
prints no numbers either.

<a id="find-where-a-program-stopped-log-where-a-caught-exception-came-from"></a>

### Log where a caught exception came from

When a program [catches an exception](recover-from-errors.html) and goes on, nothing is printed. You can
log the place yourself. `Exception.StackTrace` holds the same line of numbers:

```csharp no-sample
try
{
    Load("orders.txt");
}
catch (IOException e)
{
    Console.WriteLine(e.Message);
    Console.WriteLine(e.StackTrace);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the lines of the C# example"
try
    load "orders.txt"
with :? IOException as e ->
    printfn "%s" e.Message
    printfn "%s" e.StackTrace
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html).

```text
orders.txt is empty
at +0x8c98 +0x57b4 +0x5080 +0x9554 +0xbc90 +0xbd5c +0x17c0 +0xc90 ...
```

(The line is cut here.) Give the saved log to `ZeroNameTrace`, as above. The first names in the result
belong to the throw itself, and then come your own methods.

Some differences from .NET:

- **`StackTrace` is null** before the exception is thrown, when `StackTraceSupport` is off, and on
  targets that don't print a trace.
- **Throwing the same exception again replaces the trace** with the new place, as `throw error;` does
  in .NET. C#'s `throw;` keeps the old one.
- **It holds at most 32 numbers.**
- **All `OutOfMemoryException`s are one object**, which keeps the trace of its first throw.

### When there are no names

- **Another program or library printed the line.** `dotnet run` knows only the map of the program it
  started. The numbers of a program that this one starts, or of a native library it loads, stay
  numbers.
- **On iOS and Android**, `dotnet run` prints only the numbers. Save them and use `ZeroNameTrace`.
- **The path of the output folder contains a space**, on Linux, Android and Windows. The build can't
  write a map then. Only the part of the path below the project's folder counts.
- **A method is missing from the list.** The compiler sometimes copies a small method into its caller.
  The list then shows only the caller.
- **The name is that of a similar method**, on Windows. If a generic method gives the same code for two
  types, the program contains it once, under one of the two names.

To start the program directly, without this naming, set `ZeroTraceNames` to `false`.

### What differs by target

| Target | What a Debug build prints when it stops |
|---|---|
| Linux, macOS, Windows, iOS, Android | the message and the line of numbers |
| WebAssembly, DOS, UEFI, the microcontrollers | only the message |
| the Commodore 64 | the message and its own form of the line, such as `at $0DE4 $1DD9` |

A null reference is a special case. Until the program has entered a `try` or called `Catch.Run` once, it ends the program
with no message at all. [Call `Catch.Run` once, early](catch-null-references.html#call-catch.run-once-early)
shows the fix.

### What tracing costs

This matters only for a program that throws very often or counts every byte. Where tracing is on:

- Every exception is 264 bytes larger on a 64-bit system, because it has room for the numbers. They are
  stored with the exception, in the same arena or on the heap.
- Making an object that is at least as large as an exception takes a little longer, because the program
  tests whether it is one.
- Each throw goes through the methods that are running. On Linux this takes some microseconds.
- Each time you read `StackTrace`, a new string is made.

Recording the numbers takes no other memory, and it leaves the last error code of the system (`errno`)
as it was.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`ZERO_STACK_CHECK=1` finds a program that nearly ran out of stack on the small machines
([Other checks](../memory/checks/catch-arena-mistakes.html#other-checks)).

`run.sh` names the traces of the samples with the maps that `build.sh` keeps, and `c64/run.sh` names
those of the Commodore 64.
