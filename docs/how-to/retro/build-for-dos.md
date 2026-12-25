---
title: Build for DOS
index: 18
---

# Build for DOS

You can write a C# program that runs under DOS on a PC from around 1990, with a 386 processor. This
page sets up the tools, builds a program and runs it in an emulator.

DOS is different from the other targets: **`dotnet build` can't make DOS programs.** You need a clone
of the zero-csharp repository and its build script. Do these steps first:
[Build from the repository](../platforms/build-from-the-repository.html). Run all the commands on this
page in the repository's folder.

## 1. Get the tools

```bash
./setup.sh --dos
```

This downloads about 75 MB into the folder `tools/`:

- **NativeAOT-LLVM**, the compiler that DOS shares with WebAssembly.
- **FreeDOS 1.4**, a free DOS for the emulator to start, with its mouse driver CuteMouse.
- **HX 2.23**, a DOS extender. DOS itself runs programs in the 16-bit mode of the processor, where they
  can reach only 1 MB of memory. An extender lets a 32-bit program run under DOS and use all of it.

The script also checks for four things that you install yourself, and says what is missing:

| What | Why | How to get it |
|---|---|---|
| clang that can compile for x86 | it makes the 386 code | Xcode has one on macOS; on Linux it's the system's clang. Set `DOS_CLANG` to choose another. The one in the WASI SDK can't do it |
| the .NET SDK, 10 or newer | builds a tool of the repository that prepares the code for the 386 | [Your first program](../../get-started/install-with-dotnet.html) |
| Python 3 | makes the disk image that the emulator starts from | |
| Bochs or QEMU | the emulator | `brew install bochs` on macOS, `sudo apt install bochs` on Ubuntu (or `qemu-system-x86`) |

Choose Bochs if you can. [Below](#bochs-or-qemu) is why.

## 2. Build a program

The repository's own example programs, the samples, are in the folder `samples/`. Build one of them:

```bash
./build.sh --dos Hello     # makes bin/dos/Hello.exe
```

Without a name, `./build.sh --dos` builds all the samples for DOS.

To build a program of your own, put its file in `samples/`, for example `samples/MyGame.cs`, and add
the name `MyGame` to the list `DOS_SAMPLES` in `build.sh`. Two samples aren't in that list, Simd and
Kernels. They measure SIMD instructions, which work on several numbers at once, and a 386 has none.

After linking, `build.sh` looks through the program for instructions that a 386 or its math
coprocessor doesn't have, and it fails if it finds one. It needs `llvm-objdump` for that. Without it,
the script says that it skipped the check.

## 3. Run it in the emulator

```bash
./run.sh --dos Hello
```

```text
Hello from zero-mode!
```

The script starts FreeDOS in the emulator, runs the program there, and prints its output in your
terminal. No window appears. To see the DOS screen, for a game or to type something, add `--window`:

```bash
./run.sh --dos --window Vga          # shows the DOS screen
./run.sh --dos Quiz < answers.txt    # the program reads its input from a file
```

The window stays at the DOS prompt when the program ends. Type `PROGRAM` to run it again, and close the
window when you are done.

If a run without a window hasn't finished after 120 seconds, the script stops it and exits with 125. Set
`DOS_TIMEOUT` to another number of seconds.

[Draw on the VGA screen](draw-on-vga.html) goes on from here with graphics, the keyboard and sound.

<a id="run-on-a-real-machine-or-another-emulator"></a>

## Run on a real machine, or in another emulator

The machine needs 2 MB of memory or more, and **a 386 with a 387 math coprocessor, or a 486DX or
later.** The 387 is a second chip that calculates with fractions, and the 486DX has one built in. All
`float` and `double` arithmetic uses it, so a 386 or a 486SX without one doesn't work.

Copy the program together with three files of the DOS extender: `HDPMI32.EXE`, `DPMILD32.EXE` and
`DKRNL32.DLL`, from `tools/dos/hx-2.23`. Then start it through the extender's loader:

```text
DPMILD32 HELLO.EXE
```

If you run `HXLDR32.EXE` once, `HELLO.EXE` also starts by its own name after that. A program that uses
the mouse needs a mouse driver loaded in DOS, such as CuteMouse.

## Memory

The emulator has 4 MB of memory, and most samples run with 2 MB. That is little, and there is no
garbage collector, so a program really can run out. Each program sets aside 512 KB for its two
stacks, where the running methods keep their local variables: 256 KB for the usual stack and 256 KB for
the [shadow stack](../../concepts/glossary.html#shadow-stack), which holds references to objects.

Two settings of an [arena](../../concepts/glossary.html#arena), a block of memory that is freed all at
once, help here:

- `throwOnOutOfMemory: true` makes it throw an exception when there is no more memory, and you can
  catch it ([Catch arena mistakes](../memory/catch-arena-mistakes.html)).
- `maxCapacity` sets the most it may take. Use it for an arena that grows with its input, so that it
  leaves memory for the others
  ([Running out of memory](../memory/limit-an-arena.html#what-happens-when-the-memory-runs-out)).

**A stack that grows too far corrupts memory** without any message on DOS. A method that calls itself
thousands of times can do that. [The last section](#in-the-zero-csharp-repository) has a check for it.

<a id="whats-different"></a>

## What's different from other targets

- **Error messages go to standard output,** because DOS's command line can redirect nothing else. A
  failed cast or an index out of range ends the program with exit code 134, unless a
  [`Catch.Run`](../../concepts/glossary.html#catch.run) catches it. A `catch` block
  [doesn't run](../errors/without-catch-blocks.html) in a DOS program.
- **One thread.** [Fibers](../concurrency/use-fibers.html), functions that take turns on that thread,
  do work. Each has a stack of 4 KB unless you ask for more.
- **Pointers have 32 bits,** as on WebAssembly.
- **The last digits of a `double` can differ.** The 387 calculates in its own way, at the precision of
  a `double` (53 bits). The build rounds each result of `float` arithmetic to a `float`, so sums of
  `float` come out as elsewhere. A different last digit is possible when a `long` above 2^53 becomes a
  `double`, when a result is rounded twice near the middle between two values, and in functions such as
  `Exp`, `Log`, `Pow` and `Sin`.
- **C functions:** C# can call only the ones that `dos/runtime.c` defines. A `[DllImport("libc")]` of
  another one fails to link.

## Bochs or QEMU

Test with Bochs. Its `i386` processor refuses every instruction that a 386 doesn't have, so a program
that runs there really is a 386 program. QEMU's `486` accepts the instructions that came with the 486
(`bswap`, `cmpxchg` and `xadd`), so it can't tell the two apart. It does refuse those of the Pentium Pro
and SSE. `run.sh` and `test.sh` use Bochs when it is installed.

These variables change the emulated machine:

| Variable | Default | What |
|---|---|---|
| `DOS_EMULATOR` | `bochs` if installed, else `qemu` | the emulator |
| `DOS_CPU` | `i386` (Bochs), `486` (QEMU) | the processor model |
| `DOS_MEMORY` | `4` | the machine's memory, in MB |
| `DOS_IPS` | `50000000` | Bochs only: instructions per second |
| `DOS_BOCHS_DISPLAY` | `sdl2` | Bochs's display library for `--window` |

Bochs doesn't imitate the speed of a 386. With the default it runs several times faster than a real one.
To see your program at about the speed of a 386DX-33, use `DOS_IPS=6000000 ./run.sh --dos Hello`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself.

```bash
./test.sh --dos      # every DOS sample, on an emulated 386 with 4 MB
```

- **What is tested where:** runs were tested on macOS, with Xcode's clang (Apple clang 21) and Bochs
  3.1. CI builds every DOS program on Linux and checks it for instructions newer than a 386, but
  doesn't run them, because a run under an emulated 386 takes too long.
- **How a run works:** `run.sh --dos` boots FreeDOS from one disk and gives the machine a second disk,
  `D:`, with the program (as `PROGRAM.EXE`), the HX runtime and a batch file that runs it. The output
  goes to a file on `D:`, which is printed afterwards, and `run.sh` exits with the program's exit code.
  Standard input from a file or a pipe goes onto `D:` as `IN.TXT`, and the program reads it with `<`.
  With `--window`, the program reads the keyboard.
- **The stack check:** `ZERO_STACK_CHECK=1 ./test.sh --dos` stops any program whose run left less than
  an eighth of a stack. `ZERO_STACK_CHECK=2` also says how much each used.
- **The compiler versions are a set,** as for WebAssembly: the DOS build compiles the same bitcode. The
  tool that turns it into sources for the 386 is `zero-bitcode` (`sdk/ZeroCSharp.Bitcode`).
- **Memory of the samples:** Strings needs more than 2 MB for its arenas and runs with 4 MB.

See also: [Draw on the VGA screen](draw-on-vga.html), [How the build gets from C# to a
386](../../concepts/targets.html#dos-on-a-386) and [Build for
WebAssembly](../web/build-for-webassembly.html).
