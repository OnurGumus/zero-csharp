---
title: Build for the Commander X16
index: 1
---

# Build for the Commander X16

The [Commander X16](https://www.commanderx16.com/) is a new 8-bit computer in the style of the old
Commodore machines. Its processor is a 65C02, a relative of the one in the Commodore 64, but at 8 MHz
instead of 1. It has a modern video chip called the VERA, 512 KB of ROM and up to 2 MB of RAM.

This page takes you from an empty folder to a C# or F# program that runs in x16emu, the X16's
emulator. After that it explains the machine's memory, which is the one thing you have to understand
before you write something bigger. Each part of the machine then has a page of its own
([What to read next](#what-to-read-next)).

**This target is community-maintained,** by [AMersch](https://github.com/AMersch). The project's
automatic tests don't run it, because they would need the emulator and the X16's ROM. Only the SDK's
own tests build a program for it. The X16 shares much code with the C64, but changes made for the C64
have to be carried over by hand, so the X16 can fall behind.

<a id="your-first-program"></a>

## Before you start

- You need the .NET SDK and the project templates. [Your first
  program](../../get-started/install-with-dotnet.html) installs both.
- Get [x16emu](https://github.com/X16Community/x16-emulator) with its ROM. This page was written with
  release 49.
- You can build on Linux x64, on Windows x64, or on a Mac with Apple Silicon. **On a Mac, Docker has
  to be running**, because one of the compilers exists only for Linux. Linux arm64 can't build for
  the X16.

## Build and run

```bash
dotnet new zero -o Hello
cd Hello
dotnet build -p:ZeroTarget=cx16
x16emu -prg bin/Debug/zero03/cx16/Hello.prg -run -fsroot bin/Debug/zero03/cx16
```

For F#, the first line is `dotnet new zero -lang F# -o Hello`.

- `-p:ZeroTarget=cx16` chooses the machine to build for. The first such build downloads two compilers,
  NativeAOT-LLVM and llvm-mos, so it takes longer than the next ones
  ([Targets that download tools](../build-for-another-target.html#targets-that-download-tools)).
- `Hello.prg` is the program, in the file format the X16 loads.
- `-prg` tells the emulator which program to load, and `-run` starts it. `-fsroot` names a folder on
  your PC that the X16 sees as its disk. `dotnet run` doesn't start an emulator, so you always start
  x16emu yourself.

The program asks for your name. Type it and press RETURN:

```text
What's your name? Ada
Hello, Ada!
```

After that you see `READY.`, the X16's own prompt: the program has ended, and the built-in BASIC is
waiting for a command.

**Look for a second file.** When a program's code is too big for the memory it runs in, the build puts
part of it in a file next to the `.prg`, named after the program in capitals, such as `HELLO.BNK`. The
program loads that file from the disk when it starts. So keep the two files in one folder, and copy
both to a real X16's SD card. [Code in banks](use-banked-ram-on-the-x16.html#fit-a-large-program-on-the-x16) explains it.

## Use the X16's screen

The program above works on every target. This one uses the X16 itself, through the library's `CX16`
class. It writes a line in yellow, and counts below it until you press a key. Replace the contents of
`Program.cs` or `Program.fs` with it:

```csharp no-sample
CX16.Clear(CX16.Black);
CX16.Border(CX16.DarkGray);
CX16.Print(4, 2, "Hello from C#", CX16.Yellow);

int frames = 0;
while (CX16.ReadKey() == 0)
{
    CX16.WaitFrame();
    frames++;
    CX16.Print(4, 4, frames, CX16.LightGray);
}

// Give BASIC its own colors back.
CX16.Border(CX16.LightBlue);
CX16.Clear(CX16.Blue);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="calls the X16 hardware"
CX16.Clear CX16.Black
CX16.Border CX16.DarkGray
CX16.Print(4, 2, "Hello from F#", CX16.Yellow) |> ignore

let mutable frames = 0
while CX16.ReadKey() = 0 do
    CX16.WaitFrame()
    frames <- frames + 1
    CX16.Print(4, 4, frames, CX16.LightGray) |> ignore

// Give BASIC its own colors back.
CX16.Border CX16.LightBlue
CX16.Clear CX16.Blue
```

- `Clear` empties the screen and sets its background color. `Border` colors the frame around it.
- `Print` takes a column, a row, a text or a number, and a color. The screen starts with 80 columns
  and 60 rows, both counted from 0.
- `ReadKey` returns the next key pressed, or 0 when there is none. It doesn't wait, so the loop goes
  on until a key arrives.
- `WaitFrame` waits until the screen has been drawn once more, 60 times a second.

The X16's classes are `CX16`, `Banks`, `BankedArray<T>`, `BankedList<T>` and `Disk`. If you use them in
a program that is built for another target, the link fails.

<a id="the-memory"></a>

## The memory: 38 KB, and banks

A **pointer** is the address of something in memory. On the X16 an address has 16 bits, so a program
can reach only 64 KB directly, and part of that belongs to the ROM and the chips. Your program, its
data and everything it allocates get the RAM from `$0801` to `$9EFF`, which is 38 KB. (The `$` marks a
hexadecimal number.) The C64 has about 50 KB, so the X16 has less room here, although it has far more
memory in all.

The rest of the RAM is divided into **banks** of 8 KB. The processor sees one bank at a time, always
at the same addresses, `$A000` to `$BFFF`. Think of it as a window: to read another bank, the program
switches which bank is behind the window.

```text
 $0801            $9EFF $A000      $BFFF
 +-------------------+  +------------+
 | fixed RAM, 38 KB  |  | 8 KB window| <- one bank at a time:
 | program, data,    |  +------------+    bank 0 (the system's), 1, 2, ... 63
 | heap, stack       |                    (up to 255 with 2 MB)
 +-------------------+
```

The emulator starts with 512 KB of such RAM, and a machine can have up to 2 MB. This is how you use
it:

- **For code, the build does it.** If the program is too big for the 38 KB, the build moves its largest
  methods into banks ([Fit a large program](use-banked-ram-on-the-x16.html#fit-a-large-program-on-the-x16)).
- **For your data, you do it.** An ordinary object, array or list can't be in a bank, because a pointer
  can't say which bank it means. `BankedArray<T>` and `BankedList<T>` keep their elements in the banks
  and copy them in and out ([Keep data in banked RAM](use-banked-ram-on-the-x16.html#keep-data-in-the-x16s-banked-ram)).

There is no garbage collector, so what you allocate stays allocated until you free it or the program
ends ([zero mode](../../reference/glossary.html#zero-mode)). [Fit in 50 KB](../c64/fit-in-50-kb.html) says
what each C# feature costs. It was measured on the C64, but the compiler is the same.

<a id="what-c-works-there"></a>

## What works there

Classes, interfaces, lambdas, 32-bit and 64-bit numbers and strings work as usual. The rest:

| | On the X16 |
|---|---|
| `Console` output | goes to the screen |
| `Console` input | comes from the keyboard. You get a line when RETURN is pressed; `Console.ReadKey` reads single keys |
| Files | on the SD card ([Use files](use-files-on-the-x16.html)) |
| `double` and `float` | calculated in software, so they are slow ([Use math](draw-faster-on-the-x16.html#use-math-on-the-x16)) |
| Date and time | from the X16's clock ([Use the clock](play-sound-on-the-x16.html#use-the-clock-random-numbers-and-fibers-on-the-x16)) |
| [Fibers](../../reference/glossary.html#fiber) and timers | work ([Fibers and timers](play-sound-on-the-x16.html#fibers-and-timers)) |
| Threads, `Parallel.For` | not there |
| Sockets | not there: the X16 has no network |
| Exceptions | `try`, `catch` and `finally` [work](../../errors/recover-from-errors.html). An exception that nobody catches ends the program |

**Handlers take space,** and each caught exception stays in memory. So prefer the methods that report a failure in
their result, such as `File.TryReadAllText` or `int.TryParse`.

**A keyboard has no end of input,** so a program that reads "until the end" would wait forever. A line
that holds only the left-arrow character key, at the top left of the keyboard, ends the input. It does
what Ctrl-Z does on DOS.

## Before the program ends

When your program ends, BASIC comes back, and it finds the machine as you left it. If you switched the
screen mode, the screen stays in that mode, and a note that is still playing goes on playing. This also
happens when one of the library's checks stops the program. So put things back at the end:

| What you changed | Put it back with |
|---|---|
| the colors | `CX16.Border(CX16.LightBlue)` and `CX16.Clear(CX16.Blue)` |
| a sprite | `CX16.HideSprite` |
| the screen mode | `CX16.SetMode(CX16.Text80x60)` |
| the mouse pointer | `CX16.MouseOff()` |
| a note on a `Tone` voice | `CX16.Silence`, or `CX16.Tone` with volume 0 |
| a note on the FM chip | `CX16.Fm.NoteOff` |
| the tile layer | `CX16.Tiles.Hide()` |
| the text page, or the row a bitmap starts at | `CX16.ShowText(0)`, `CX16.Bitmap.Show(0)` |

Recorded sound (`CX16.Pcm`) is stopped for you. This is how the project's demo ends:

<!-- sample: samples/CX16Demo.cs cx16-leave -->
```csharp
// Leave the machine as BASIC expects it.
CX16.Silence(0);
CX16.HideSprite(0);
CX16.Border(CX16.LightBlue);
CX16.Clear(CX16.Blue);
```

## What to read next

| You want to | Read |
|---|---|
| show text and moving pictures, read keys and the mouse | [Show text, sprites and a mouse pointer](draw-on-the-x16.html#show-text-sprites-and-a-mouse-pointer-on-the-x16) |
| scroll a background | [Scroll a background of tiles](draw-on-the-x16.html#scroll-a-background-of-tiles-on-the-x16) |
| draw lines, shapes and pixels | [Draw a bitmap](draw-on-the-x16.html#draw-a-bitmap-on-the-x16) |
| rotate pictures or draw a 3D maze | [Draw faster](draw-faster-on-the-x16.html#draw-faster-on-the-x16) |
| play notes or recorded sound | [Play sound](play-sound-on-the-x16.html#play-sound-on-the-x16) |
| save and load | [Use files](use-files-on-the-x16.html) |
| store a lot of data | [Keep data in banked RAM](use-banked-ram-on-the-x16.html#keep-data-in-the-x16s-banked-ram) |
| fix a build that is too big, or a program that runs out of memory | [Fit a large program](use-banked-ram-on-the-x16.html#fit-a-large-program-on-the-x16) |
| calculate with sines or many products | [Use math](draw-faster-on-the-x16.html#use-math-on-the-x16) |
| read the date, or get random numbers | [Use the clock](play-sound-on-the-x16.html#use-the-clock-random-numbers-and-fibers-on-the-x16) |

<a id="how-output-reaches-you"></a>

## How the output of a test gets out

An X16 has no standard output and no exit code. In the emulator, the library also writes each
character and the exit code to the emulator's debug registers, special addresses that a program on
your PC can watch. The repository's scripts read a program's output that way. On a real X16 those
registers aren't there. The library doesn't touch them then, and a program ends at BASIC's `READY.`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

### Get the tools

```bash
./setup.sh --cx16
```

The tools are the C64's (NativeAOT-LLVM and llvm-mos 23.4.0 or newer, which has `mos-cx16-clang`),
and the emulator, [x16emu](https://github.com/X16Community/x16-emulator) (release 49 was used).
`setup.sh` doesn't download it, but says whether it and its ROM are found. Put it on the `PATH`, or
set `X16_EMULATOR` (`X16_HOME`, `/Applications/X16` and `~/X16` are tried too), and `X16_ROM` if
its `rom.bin` isn't next to it.

### Build and run the samples

```bash
./build.sh --cx16                 # the samples that fit, into bin/cx16/*.prg
./run.sh --cx16 Refs              # prints the output, exits with the program's code
./run.sh --cx16 --window Minimal  # shows the X16's screen, at its real speed
./run.sh --cx16 --window --capture Mouse  # the window keeps the mouse and keyboard
./run.sh --cx16 QuizStep2 < answers.txt
./test.sh --cx16                  # every X16 sample, compared with tests/expected
```

- `run.sh --cx16` reads the emulator's debug registers, which `cx16/runtime.c` writes each
  character and the exit code to, and feeds input through a cartridge image; `cx16/run.sh` and
  `cx16/watch.py` have the details.
- `run.sh` points `-fsroot` at `bin/cx16/`, and starts the emulator with `-rtc`, which gives it the
  computer's time. `./run.sh --cx16` and `./test.sh --cx16` keep a program and its `.BNK` together
  (the banks go to `bin/cx16/NAME.BNK`).
- `X16_SDCARD=sdcard.img.zip ./run.sh --cx16 Name` runs a program with a copy of a card image
  instead of a folder (the emulator's release has an empty one), and where there is one,
  `./test.sh --cx16` runs the samples that use the disk both ways.
- The headless runs (`./test.sh --cx16`) draw nothing and have no frame interrupt, so there
  `WaitFrame` gives up after about two frames' time, and the clock, the joysticks and the mouse
  stand still; the demo's checks read the video memory back, and leave those two to a run in a
  window.
- `--capture` keeps the mouse in the window, whose pointer covers 0-639 across and 0-479 down.
- `ZERO_CX16_HEAP=9000 ./build.sh --cx16 Name` asks for more heap, as `ZeroCx16Heap` does in a
  project. `samples/SmallArena.cs` needs it (`build.sh` sets it).
- `ZERO_CX16_BANK=Name ./build.sh --cx16 Sample` moves the functions whose names contain `Name`
  into banks, whether the program needs it or not, for trying what a banked call costs.
- `SmallBuilders`, `SmallDoubles`, `SmallFloats`, `SmallFormats` and `SmallDoubleFormats` have
  more code than the fixed RAM, so they keep code in banks.

### Where the code is

| What | Where |
|---|---|
| the `CX16` class; `Bitmap`, `Tiles`, `Affine`, `Fm`, `Pcm` | `lib/CX16.cs`, `lib/Bitmap.cs`, `lib/Tiles.cs`, `lib/Affine.cs`, `lib/Fm.cs`, `lib/Pcm.cs` |
| `Banks`, `BankedArray<T>`, `BankedList<T>` | `lib/Banks.cs`, `lib/BankedArray.cs`, `lib/BankedList.cs` |
| `File`, `Disk` | `lib/File.cs`, `lib/Disk.cs`, on `cx16/runtime.c` |
| `Math` functions | `cx16/math.c` |
| moving code into banks | `sdk/ZeroCSharp.Bitcode/X16.cs` |

### The samples

| Sample | What it shows or tests |
|---|---|
| `CX16Demo.cs` | most of `CX16`: `./run.sh --cx16 --window CX16Demo` |
| `Mouse.cs` | a pointer, an arrow as an 8-bit sprite that the mouse moves, with the wheel counted: `./run.sh --cx16 --window --capture Mouse` |
| `ScreenModes.cs` | every screen mode |
| `BitmapDemo.cs` | draws a picture and checks every function against the video memory |
| `BitmapShapes.cs` | fills, lines and triangles against the exact rule, with the FX helpers and without them |
| `VeraFxDemo.cs` | the same for the multiplier and `CX16.Affine` |
| `ColumnsDemo.cs` | the columns of all three kinds (`CX16.Bitmap.Columns`, `CX16.Affine.Columns`, `CX16.TextColumns`), the second picture (`CX16.Bitmap.Show`, `CX16.ShowText`) and the character sets |
| `TileDemo.cs` | draws four tiles in code into a map that scrolls, and checks the registers and the video memory for every function and for other sizes |
| `SoundDemo.cs`, `PcmDemo.cs` | the PSG, the FM chip, and each kind of sampled sound |
| `DiskList.cs`, `DiskFolders.cs` | `Disk` |
| `DiskFiles.cs`, `DiskInfo.cs`, `DiskChange.cs` | the files; `samples/Files.cs` is for the other targets (it wants 64 KB arenas and writes into the middle of files) |
| `ClockSeed.cs` | the clock and the random bits; it sets the clock and puts the time back (to the second) |
| `SmallMathFunctions.cs` | the math functions, in the emulator; `cx16/test-math.c` (`cc -O1 -o /tmp/test-math cx16/test-math.c -lm`) checks them against a computer's math library |
| `BanksDemo.cs`, `BankLoad.cs` | `Banks` and `Banks.Load` |
| `BankedDemo.cs` | a 240 KB array of structs and a sieve over flags in the banks |
| `BankedListDemo.cs` | grows a `BankedList<T>` to 5,000 structs; its 13 KB `Main` is the one in [Split a large method](use-banked-ram-on-the-x16.html#large-methods) |
| `SmallFibers.cs`, `SmallChannels.cs` | fibers and channels |

### Testing sound

The emulator makes no sound without a window, and cannot record without one either, so
`./test.sh --cx16` only runs `samples/SoundDemo.cs` and `PcmDemo.cs` through and checks what
`CX16.Fm` and `CX16.Pcm` refuse and what they tell the chips (its PCM buffer never empties there).
`./test.sh --cx16-audio` (`cx16/test-audio.sh`) opens the emulator for each of the two with `-wav`,
which records what it plays, lets the program start the recording itself (`CX16.StartRecording()`,
the emulator's debug register $9FB6) and measures the file (`cx16/audio-check.py`, with numpy): the
pitch of the PSG tone and of the FM notes within 1.5 Hz, the partials of the organ, a fifth as two
peaks, a note in the left speaker only, and the volume ratio of two volumes to a few percent of
what 0.75 dB a step gives. That is how the pitch formulas were checked, and a regression in them
shows there. For `PcmDemo` it measures the pitch and length of each sound, the speaker and the
volume.
