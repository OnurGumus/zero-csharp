---
title: Build for the Commodore 64
index: 1
---

# Build for the Commodore 64

This page takes you from an empty folder to a C# or F# program that runs on a Commodore 64. You will
run it in VICE, an emulator: a program on your PC that behaves like the C64. The file you build is
also the one a real C64 loads.

The C64 is a home computer from 1982. Its processor, the 6502, handles 8 bits at a time and runs at
1 MHz. It has 64 KB of memory, and a program gets about 50 KB of that for its code, its data and
everything it allocates. Classes, interfaces, generics, lambdas, records and strings all work there.
What you have to watch is the size.

## Before you start

- You need the .NET SDK and the project templates. [Your first
  program](../../get-started/install-with-dotnet.html) installs both.
- Install VICE: `brew install vice` on macOS, or `sudo apt install vice` on Debian or Ubuntu.
- You can build on Linux x64, on Windows x64, or on a Mac with Apple Silicon. **On a Mac, Docker has
  to be running**, because one of the compilers exists only for Linux. Linux arm64 can't build for
  the C64, because the compiler for the 6502 has no version for it.

On Linux there is one more step. A C64 has its operating system and its built-in BASIC language in
ROM, memory that can't be changed. Those files are copyrighted, so the Linux distributions ship VICE
without them. Homebrew's VICE on a Mac has them already.
[The last section](#in-this-repository) says where the project's own scripts get them.

## Build and run

Make a project, build it for the C64, and open the result in VICE:

```bash
dotnet new zero -o Hello
cd Hello
dotnet build -c Release -p:ZeroTarget=c64
x64sc bin/Release/zero03/c64/Hello.prg
```

For F#, the first line is `dotnet new zero -lang F# -o Hello`.

- `-p:ZeroTarget=c64` chooses the machine to build for. The first such build downloads two compilers,
  150 to 250 MB together, so it takes longer than the next ones
  ([Targets that download tools](../platforms/build-for-another-target.html#targets-that-download-tools)).
- `Hello.prg` is the program. `.prg` is the C64's own file type, much like `.exe` on Windows. This
  one is about 8 KB.
- `x64sc` is the name of VICE's C64. It loads the file and starts it. `dotnet run` doesn't start an
  emulator, so you always open the `.prg` yourself.

The program asks for your name. Type it and press RETURN, and it greets you:

```text
What's your name? Ada
Hello, Ada!
```

After that you see `READY.`, which is the C64's own prompt: the program has ended and BASIC is
waiting for a command. Type `RUN` to start the program again.

To build for the C64 every time, put the target in the project file. Then a plain `dotnet build` is
enough:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>c64</ZeroTarget>
  </PropertyGroup>
</Project>
```

## Use the C64's screen

The program above works on every target. This one uses the C64 itself, through the library's `C64`
class. It writes a line in yellow, and counts below it until you press a key. Replace the contents of
`Program.cs` or `Program.fs` with it:

```csharp no-sample
C64.Clear(C64.Black);
C64.Border(C64.DarkGray);
C64.Print(4, 2, "Hello from C#", C64.Yellow);

int frames = 0;
while (C64.ReadKey() == 0)
{
    C64.WaitFrame();
    frames++;
    C64.Print(4, 4, frames, C64.LightGray);
}

// Give BASIC its own colors back.
C64.Border(C64.LightBlue);
C64.Clear(C64.Blue);
```

<div class="fs-alt"></div>

```fsharp no-check reason="calls the C64 hardware, no-sample holds it"
C64.Clear C64.Black
C64.Border C64.DarkGray
C64.Print(4, 2, "Hello from F#", C64.Yellow) |> ignore

let mutable frames = 0
while C64.ReadKey() = 0 do
    C64.WaitFrame()
    frames <- frames + 1
    C64.Print(4, 4, frames, C64.LightGray) |> ignore

// Give BASIC its own colors back.
C64.Border C64.LightBlue
C64.Clear C64.Blue
```

- `Clear` empties the screen and sets its background color. `Border` colors the frame around it.
- `Print` takes a column, a row, a text or a number, and a color. The screen has 40 columns and 25
  rows, both counted from 0.
- `ReadKey` returns the next key pressed, or 0 when there is none. It doesn't wait, so the loop goes
  on until a key arrives.
- `WaitFrame` waits until the screen has been drawn once more, 50 times a second (60 on an American
  machine). Without it, the loop would count as fast as the processor can.

The `C64` class works only in a program built for the C64. If you forget the target, the link fails
with a message such as `undefined symbol: c64_clear`.

[Draw and read keys on the C64](draw-on-the-c64.html) goes on from here with moving pictures and the
joystick.

## Run on a real machine

An SD card reader for the C64 takes the `.prg` file as it is. For a disk drive, or another emulator,
put the program on a disk image with `c1541`, a tool that comes with VICE:

```bash
c1541 -format "zero,01" d64 zero.d64 -write bin/Release/zero03/c64/Hello.prg hello
```

On the C64, type `LOAD"*",8,1` to load it and then `RUN` to start it.

BASIC itself has room for a program of 38,911 bytes. A bigger one still runs, but when it ends,
BASIC's memory is empty, as after the command `NEW`. To run it again, load it again.

**Nothing has run on a real C64 yet.** The project's tests use VICE: 3.10 on macOS, and 3.7.1 on
Ubuntu 24.04 x64 for every change. The disk image was checked in VICE with its drive emulation.

<a id="whats-different"></a>

## What works, and what's different

These work as on every target, within the space there is:

| Feature | Notes for the C64 |
|---|---|
| Classes, interfaces, generics, lambdas, records, unions | One exception: pointers to generic methods over classes ([Limits](#limits)) |
| Arenas, `ArenaList<T>`, `Dict`, strings | Each adds code to the program ([what each feature costs](fit-in-50-kb.html#what-each-feature-costs)). An [arena](../../concepts/glossary.html#arena) is a block of memory that is freed all at once |
| `Console.WriteLine`, `In.ReadLine` | Text goes to the C64's screen, which scrolls. A typed line can be edited with the cursor keys |
| `+ - * /`, `%`, `Sqrt`, `Floor`, `Ceiling`, `Truncate` and conversions on `float` and `double` | The 6502 can't calculate with fractions, so this is done in software. The results are the same as on other targets |
| `Math.Sin`, `Pow`, `Log` and the like | Each adds 6.5 to 16.5 KB |
| [Fibers](../../concepts/glossary.html#fiber), functions that take turns on one thread | On small stacks ([Fibers on a Commodore 64](../concurrency/fiber-memory.html#fibers-on-a-commodore-64)) |
| `Clock`, `Stopwatch`, `Environment.TickCount64`, `Fiber.Sleep`, timers | They count sixtieths of a second from the moment the machine was switched on |

These don't:

| Not there | What happens |
|---|---|
| Files | The library's `File` doesn't link |
| Threads | `Parallel.For` doesn't link |
| Program arguments and environment variables | There are none |
| The date | The clock knows only how long the machine has been on |
| C functions of your choice | You can call only the ones the C64's runtime defines, and [C code of your own](speed-up-a-c64-program.html#c-and-assembly-of-your-own) |

Reading and printing text differ from a PC in a few ways:

- **Ending the input.** A keyboard has no end of input, so a program that reads "until the end" would
  wait forever. A line that holds only the `←` key, at the top left of the C64's keyboard, ends the
  input. It does what Ctrl-Z does on DOS.
- **Reading a line.** The program gets the line when you press RETURN. A line is at most 80
  characters.
- **Characters.** The C64 has its own character codes, called PETSCII. The library translates ASCII
  text, capitals and small letters, to them. Characters outside ASCII come out as something else.

## When a program stops with an error

A failed cast, an index out of range or an exception that no
[`Catch.Run`](../../concepts/glossary.html#catch.run) catches ends the program with a message on the
screen. The exit code is 134, but only an emulator can see it.

After the message comes the place where it happened, as a list of addresses in memory:

```text
at $0A80 $19AF $089B ...
```

The `$` marks a hexadecimal number, as is usual on these machines. The first two or three addresses
belong to the library code that stopped the program; after them comes your method, then the one that
called it.

To turn an address into a name, use the file `Hello.prg.elf` that the build puts beside `Hello.prg`.
`llvm-nm -n Hello.prg.elf` lists the address where each method starts. An address belongs to the last
method that starts before it. `llvm-nm` came with the build's tools: it is in the `bin` folder of
`llvm-mos-...` in the [tools cache](../platforms/build-for-another-target.html#targets-that-download-tools).

## Limits

- **A program that fits can still run out of memory,** because the 50 KB also has to hold what it
  allocates. [Fit in 50 KB](fit-in-50-kb.html) shows how to see what is left.
- **A very long method can fail to build.** The 6502 has only three registers, places inside the
  processor that hold a number, and the compiler can fail with "ran out of registers". The build then
  compiles that method's module separately and tries again. If it still fails, split the method.
- **No pointers to generic methods over classes.** `&Method<SomeClass>` needs a mark in the top bit of
  a 32-bit pointer, and pointers here have 16 bits. The build stops with a message that says so. Call
  a virtual method of a generic class instead.
- **Tuples that hold a class can't be sorted or used as keys.** `(string, int)` as a key of a
  `Dictionary` or `HashSet` reaches such a pointer inside the library, so you get the same message.
  Use a struct of your own that implements `IEquatable<T>`.
- **Some build options don't apply.** A C64 build is always optimized for size, so `ZeroOptimizeFor`
  has no effect, and neither do `ZeroInstructionSet` and `ZeroDllImports`.

## How it works

The normal compiler can't make 6502 code. Two others do it together. NativeAOT-LLVM, which
WebAssembly and DOS builds use too, turns your C# or F# into LLVM bitcode, a form of the program that
isn't tied to one processor
([the bitcode targets](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets)). The
build adapts that to the 6502, and [llvm-mos](https://llvm-mos.org/), a C compiler for that
processor, makes the `.prg` from it:

```text
 C# / F#  --compiler-->  LLVM bitcode  --rewritten for the 6502-->  llvm-mos
                                                                       |
                         C64 runtime (C), your own C and assembly ---->+
                                                                       v
                                                                   Hello.prg
```

These tools have to match each other, so the SDK names the exact version of each one.

The project uses the C64 to test how small a program can get. What fits here also fits on the other
small machines.

<a id="in-this-repository"></a>

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

### Get the tools

```bash
./setup.sh --c64
```

This downloads NativeAOT-LLVM (shared with `--wasm` and `--dos`) and
[llvm-mos](https://llvm-mos.org/) into `tools/`: a 190 MB download, 750 MB unpacked. llvm-mos has
builds for macOS and for x64 Linux. `setup.sh` also checks for what it can't download:

- **The .NET SDK** (10 or newer), to build `zero-bitcode` (`sdk/ZeroCSharp.Bitcode`), which rewrites
  the compiler's output for the 6502.
- **Python 3**, for `c64/run.sh`, which types input into the emulator and reads its output.
- **VICE** (`x64sc`), installed as [above](#before-you-start).

On Linux, `setup.sh` takes the C64's ROMs from VICE's own source release into
`tools/c64/vice-roms`, and `run.sh` points VICE at them.

### Build

```bash
./build.sh --c64              # the samples that fit, into bin/c64/*.prg
./build.sh --c64 QuizStep2    # just one
./build.sh --c64 Strings      # any sample can be tried
./build.sh --c64 Paddles      # the game
```

A sample that is too big stops the build with how much too big it is:

```text
zero-bitcode: Strings doesn't fit in a C64's memory:
  too big by 99789 bytes
```

To build a program of your own, add its name to `C64_SAMPLES` in `build.sh`.

### Run in the emulator

```bash
./run.sh --c64 Refs                    # prints the output, exits with the program's code
./run.sh --c64 --window C64Demo        # shows the C64's screen, at its real speed
./run.sh --c64 --window Paddles        # play the game
./run.sh --c64 QuizStep2 < answers.txt # types the file into the C64's keyboard
./test.sh --c64                        # every C64 sample, compared with tests/expected
C64_VICE_OPTIONS="-reu -reusize 512" ./run.sh --c64 C64Reu   # with a memory expansion
```

- **Without `--window`** the machine runs as fast as your PC allows, so a run takes a second or two.
  VICE has no mode without a window, so one opens, minimized, for the run. On a Linux machine without
  a screen, such as a server or CI, give it a virtual one: `xvfb-run -a ./test.sh --c64`
  (`sudo apt install xvfb xauth`).
- **With `--window`** you get the machine itself, with its screen, sound and keyboard, at 1 MHz.
  Close the window to end.
- **Input from a file** is typed into the keyboard, and `run.sh` adds the `←` line that ends it.
- **Time limit:** a run that hasn't finished after `C64_TIMEOUT` seconds of C64 time (default 600) is
  stopped and exits with 124.
- **VICE options** go in `C64_VICE_OPTIONS`.

`./test.sh --c64` runs `Paddles` with `T` typed at its title screen. CI runs `./test.sh --c64` on
every change.

A C64 has no standard output and no exit code, so `run.sh --c64` watches from outside. Every
character a program prints goes through one function in `c64/runtime.c`, and VICE's monitor logs the
processor's registers each time that function starts: the character is in register A. The runtime
writes the exit code to an address that VICE's "debug cartridge" watches, and VICE quits with it.

A program that stops shows where in `run.sh --c64` as method names:

```text
NullReferenceException
  at Crash_Program__Read
  at Crash_Program__Outer
  at Crash_Program__Main
```

On the C64's own screen (`--window`, or a real machine) they stay addresses;
`llvm-nm -n bin/c64/<Sample>.prg.elf` lists where each method starts. The C functions C# can call
are the ones `c64/runtime.c` defines.

See also: [Draw and read keys on the C64](draw-on-the-c64.html), [Fit in 50 KB](fit-in-50-kb.html)
and [Targets](../../concepts/targets.html#the-commodore-64).
