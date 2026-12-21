---
title: Debug a program
index: 3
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
[Find where a program stopped](find-where-a-program-stopped.html).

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
[Catch arena mistakes](../memory/catch-arena-mistakes.html#sdk-defaults) explains the first two and
their settings, and [Find memory leaks](../memory/find-memory-leaks.html) the last one. The build
itself finds some mistakes even earlier: [Let the build check your code](check-at-build-time.html).

If a program with [fibers](../../concepts/glossary.html#fiber) seems to hang, one fiber may be keeping
the others waiting. `Fiber.WatchdogMilliseconds` finds it
([how](../concurrency/use-fibers.html#find-a-fiber-that-keeps-the-others-waiting)).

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
([Find where scopes belong](../memory/find-memory-leaks.html#objects-that-pile-up-on-the-heap)).

## Details for macOS and for hardware

- **Keep the `obj/` folder on macOS.** The program there only refers to its debug information, which
  stays in `obj/Debug/zero03/`. If you delete that folder, the debugger shows no lines. To collect the
  information in one place next to the program, run `dsymutil bin/Debug/zero03/<project>`. (Apple's
  `dwarfdump` calls that file malformed, but LLDB reads it correctly.)
- **A program on a real Pico 2** is debugged through a Debug Probe, a small device between the computer
  and the board. So far this needs a copy of the zero-csharp repository
  ([Debug on a Pico 2](../platforms/build-for-microcontrollers.html#debug-on-a-pico-2)).
- **A C function whose library isn't linked** gives a confusing error in a Debug build:
  `Expected type 'Internal.Runtime.CompilerHelpers.InteropHelpers' not found`. A Release build names
  the function instead. In both cases, add the library to `ZeroDllImports`
  ([SDK properties](../../concepts/sdk-properties.html)).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`ZERO_STACK_CHECK=1` finds a program that nearly ran out of stack on the small machines
([Other checks](../memory/catch-arena-mistakes.html#other-checks)).
