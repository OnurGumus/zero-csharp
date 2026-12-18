---
title: Build for the Commodore 64
index: 3
---

# Build for the Commodore 64

You want a C# program to run on a Commodore 64: in VICE, the Commodore emulator, or on a real
machine. A C64 is an 8-bit 6502 processor at 1 MHz with 64 KB of memory, of which a program gets 50.
The same C# builds for it, with classes, interfaces, generics, lambdas, records,
[arenas](../../concepts/glossary.html#arena) and strings. Hello world is an 8 KB `.prg` file that
BASIC loads and runs.

What changes is how much fits: [Fit in 50 KB](fit-in-50-kb.html) says what each feature costs and
how to make a program smaller. The C64 is this project's test bed for tight limits more than a
platform: what works here works on every small machine.

## Build and run

Make a project with `dotnet new zero` ([Install with dotnet](../../get-started/install-with-dotnet.html)
has the first steps), and build it with `ZeroTarget=c64`:

```bash
dotnet new zero -o Hello
cd Hello
dotnet build -c Release -p:ZeroTarget=c64    # bin/Release/zero03/c64/Hello.prg
x64sc bin/Release/zero03/c64/Hello.prg        # runs it in VICE
```

The `.prg` file is the program, the file a C64 loads. `x64sc` is VICE's C64. It loads the file and
runs it. The program `dotnet new zero` makes asks for your name: type it on the C64's keyboard
and press RETURN, and it greets you. The program then ends at BASIC's `READY.` prompt, and `RUN`
runs it again.

To build for the C64 every time, put the target in the project file instead:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.26.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>c64</ZeroTarget>
  </PropertyGroup>
</Project>
```

Before the first build:

- **The first build downloads tools:** NativeAOT-LLVM and [llvm-mos](https://llvm-mos.org/), 150 to
  250 MB together ([Targets that download tools](../../get-started/install-with-dotnet.html#targets-that-download-tools)).
- **On a Mac it needs Docker.**
- **Linux arm64 can't build for the C64:** llvm-mos, the compiler for the 6502, has no build for
  it. Linux x64, Windows x64 and an Apple Silicon Mac can.
- **Install VICE yourself:** `brew install vice` on macOS, `sudo apt install vice` on Debian or
  Ubuntu. `dotnet run` doesn't start an emulator: open the `.prg` in VICE.
- **Linux distributions ship VICE without the C64's ROMs** (its BASIC, its KERNAL and its character
  set), which are copyrighted. Homebrew's VICE has them already.
  [In the zero-csharp repository](#in-this-repository) says where its scripts get them.

An F# project builds for the C64 the same way. [Write a program in F#](../fsharp/write-fsharp.html#build-for-the-commodore-64)
has `Paddles`, the game [below](#a-game), in F#.

## Run on a real machine

A `.prg` file is what a C64 loads. An SD card reader for the C64 takes it as it is. For a disk drive
or another emulator, VICE's `c1541` tool puts it on a disk image:

```bash
c1541 -format "zero,01" d64 zero.d64 -write bin/Release/zero03/c64/Hello.prg hello
```

On the C64, type `LOAD"*",8,1` and then `RUN`. The program ends at BASIC's `READY.`, and `RUN` runs
it again.

A program bigger than BASIC's 38,911 bytes ends with BASIC empty, as after `NEW`, and all of BASIC's
memory free: load it again to run it again.

- **On a C64 Ultimate**, switch the REU on in its menu ([Memory beyond 64 KB](#memory-beyond-64-kb-an-reu)),
  and load a file into it from the file browser.
- **Tested in VICE only.** Nothing has run on a real C64 yet. The disk image route was checked in
  VICE with its drive emulation.

<a id="whats-different"></a>

## What works, and what's different

| Works as everywhere | Notes |
|---|---|
| Classes, interfaces, generics, lambdas, records, unions | Except pointers to generic methods over classes ([Limits](#limits)) |
| Arenas, `ArenaList<T>`, `Dict`, strings | Each costs space ([Fit in 50 KB](fit-in-50-kb.html#what-each-feature-costs)) |
| `Console.WriteLine`, `In.ReadLine` | Through the C64's own screen editor |
| `+ - * /`, `%`, `Sqrt`, `Floor`, `Ceiling`, `Truncate` and the conversions on `float` and `double` | In software, with the same results as on other targets |
| `Math.Sin`, `Pow`, `Log` and the like | From musl, at a [cost in size](fit-in-50-kb.html#what-each-feature-costs) |
| [Fibers](../../concepts/glossary.html#fiber) | On small stacks ([Fibers on a Commodore 64](../concurrency/use-fibers.html#fibers-on-a-commodore-64)) |
| `Clock`, `Stopwatch`, `Environment.TickCount64`, `Fiber.Sleep`, timers | In sixtieths of a second ([The clock](#the-kernals-interrupt-and-the-clock)) |

| Not there | Why, or what instead |
|---|---|
| Program arguments, files, environment variables | `Environment` has no variables; the library's `File` doesn't link |
| Threads | `Parallel.For` doesn't link |
| A date | The clock starts when the machine is switched on |
| Calling C functions | Only the ones the C64's runtime defines, as `cs_<name>`, and a project's own ([C and assembly](#c-and-assembly-of-your-own)) |

Input and output differ from a PC:

| | On the C64 |
|---|---|
| End of input | A keyboard has none, and programs wait for one. A line holding only the `←` key (top left of the keyboard) ends the input, as Ctrl-Z does on DOS. |
| Reading a line | A line at a time, edited with the C64's own cursor keys and handed over at RETURN. A line is at most 80 characters. |
| The screen | 40 columns. Text prints in the C64's character set, with both cases. Characters outside ASCII come out as something else. |
| A failure | A failed cast or an index out of range that no [`Catch.Run`](../../concepts/glossary.html#catch.run) catches ends the program with exit code 134, which only an emulator sees. The message goes to the screen. |

A program that stops (a `NullReferenceException`, an index out of range, `Environment.FailFast`) also
says where: the calls it was in, innermost first, read from the processor's stack. On the C64's own
screen they are addresses, `at $0A80 $19AF $089B ...`, the first two or three being the helpers that
stopped the program. The build puts `Hello.prg.elf` beside `Hello.prg`, and `llvm-nm -n` on it lists
where each method starts: an address belongs to the last method that starts before it.

## Text on the screen

`C64.Print` puts text at a column and row, in a color. It returns the column after what it printed,
so the next call can go on from there. `C64.Clear` fills the screen with a color, `C64.Border` colors
the border:

<!-- sample: samples/C64Demo.cs text -->
```csharp
static void Draw()
{
    C64.Clear(C64.Black);
    C64.Border(C64.Black);

    string title = "C# on the Commodore 64";
    for (int i = 0; i < title.Length; i++)
        C64.Print(9 + i, 2, title[i], C64.Red + i % 6);
    C64.Print(4, 4, "zero-mode .NET, no runtime, 6502", C64.LightGray);

    // Interface calls on objects from the heap.
    IShape[] shapes = { new Rect { W = 6, H = 7 }, new Circle { Radius = 10 } };
    for (int i = 0; i < shapes.Length; i++)
    {
        int column = C64.Print(4, 7 + i, shapes[i].Name, C64.Yellow);
        column = C64.Print(column, 7 + i, " area = ", C64.Yellow);
        C64.Print(column, 7 + i, shapes[i].Area());
    }

    // A generic list in an arena, filled with Fibonacci numbers.
    Arena arena = Arena.Create(1024);
    ArenaList<int> fib = ArenaList<int>.Create(arena, 16);
    int a = 0, b = 1;
    for (int i = 0; i < 16; i++)
    {
        fib.Add(a);
        int next = a + b;
        a = b;
        b = next;
    }
    int x = C64.Print(4, 11, "Fib: ", C64.LightGreen);
    for (int i = 0; i < fib.Count && x < 36; i++)
        x = C64.Print(x, 11, fib.Get(i)) + 1;

    // A lambda that captures a local.
    int offset = 1900;
    Func<int, int> year = n => n + offset;
    x = C64.Print(4, 13, "Lambda: 82 + 1900 = ", C64.LightBlue);
    C64.Print(x, 13, Apply(year, 82));

    x = C64.Print(4, 15, "32-bit int: 123456 * 789 = ", C64.LightRed);
    C64.Print(4, 16, 123456 * Opaque(789));

    C64.Print(4, 22, "Press a key to stop", C64.Gray);
}
```

`Console.WriteLine` and `In.ReadLine` work as on every target, through the C64's own screen editor.
`C64.Print` takes about 170 processor cycles a character, of the 20,000 in a frame, so a full line is
a third of a frame.

## Sprites and the picture

A sprite's shape is 63 bytes, 21 rows of 24 pixels:

<!-- sample: samples/C64Demo.cs sprite -->
```csharp
// A ball, 24 pixels wide and 21 high: three bytes a row.
static ReadOnlySpan<byte> Ball => new byte[]
{
    0x00, 0x7E, 0x00,  0x03, 0xFF, 0xC0,  0x07, 0xFF, 0xE0,
    0x1F, 0xFF, 0xF8,  0x1F, 0xFF, 0xF8,  0x3F, 0xFF, 0xFC,
    0x7F, 0xFF, 0xFE,  0x7F, 0xFF, 0xFE,  0xFF, 0xFF, 0xFF,
    0xFF, 0xFF, 0xFF,  0xFF, 0xFF, 0xFF,  0xFF, 0xFF, 0xFF,
    0xFF, 0xFF, 0xFF,  0x7F, 0xFF, 0xFE,  0x7F, 0xFF, 0xFE,
    0x3F, 0xFF, 0xFC,  0x1F, 0xFF, 0xF8,  0x1F, 0xFF, 0xF8,
    0x07, 0xFF, 0xE0,  0x03, 0xFF, 0xC0,  0x00, 0x7E, 0x00,
};
```

`C64.Sprite(0, 0, Ball, C64.White)` shows it, and `C64.MoveSprite` moves it.

Two calls wait for the video chip:

- `C64.WaitLine` waits until it draws a given line of the picture. Changing the border color then
  changes it from that line down, which is how the bars in the border are made.
- `C64.WaitFrame` waits for the picture's lower border, the moment to move things without flicker.

<!-- sample: samples/C64Demo.cs loop -->
```csharp
// One frame: color bars down the border, then move the ball while the
// video chip is below the screen. Returns the ball's new position.
static void Frame(int frame, ref int x, ref int y, ref int dx, ref int dy)
{
    for (int line = 56; line < 248; line += 8)
    {
        C64.WaitLine(line);
        C64.Border(((line >> 3) + frame) & 15);
    }
    C64.WaitFrame();
    C64.Border(C64.Black);

    x += dx;
    y += dy;
    if (x <= 24 || x >= 320)
        dx = -dx;
    if (y <= 50 || y >= 229)
        dy = -dy;
    C64.MoveSprite(0, x, y);
}
```

<a id="the-screen-sprites-and-the-keyboard"></a>

## Keys and the joystick

| Call | Gives |
|---|---|
| `C64.ReadKey()` | The next key pressed, without waiting, or 0 if none waits |
| `C64.KeyHeld('w')` | Whether a key is held down now; several at once work (move and fire) |
| `C64.Joystick` | The joystick in port 2: `C64.Up`, `Down`, `Left`, `Right` and `Fire` added up |

`Paddles` moves a paddle with W and S, or with the joystick:

<!-- sample: samples/Paddles.cs joystick -->
```csharp
// W and S, or the joystick in port 2: -1 for up, 1 for down, 0 for neither.
static class Joystick
{
    public static int Direction()
    {
        int stick = C64.Joystick;
        if (C64.KeyHeld('w') || (stick & C64.Up) != 0)
            return -1;
        if (C64.KeyHeld('s') || (stick & C64.Down) != 0)
            return 1;
        return 0;
    }
}
```

## Any address: Peek and Poke

`C64.Peek` and `C64.Poke` reach every address there is, and cost what a load or a store costs:
`C64.Poke(0xD020, 0)` compiles to one `STA $D020`. Sound is done this way: `Paddles` plays its
effects and its tune by writing the SID's registers from `$D400`
([`samples/Paddles.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Paddles.cs)).

Code of your own that switches memory with the processor port at `$01` should put back what it found
there.

## The KERNAL's interrupt and the clock

The KERNAL is the C64's operating system, in ROM. Its interrupt scans the keyboard, counts
`C64.Ticks` and blinks the cursor 60 times a second, at about a tenth of the processor's time.

A game that reads keys with `KeyHeld` can switch it off while it plays:

```csharp no-sample
C64.KernalInterrupt = false;
```

- `ReadKey` then gets nothing, and `Ticks` stands still.
- The program's end switches the interrupt back on.

`Clock`, `Stopwatch`, `Environment.TickCount64`, `Fiber.Sleep` and the timers count the same
sixtieths. They go on while the interrupt is off, a tenth of a second at a time: they then read
CIA 2's time-of-day clock, which counts the mains' cycles and needs no interrupt.

- Switching the interrupt off the first time starts that clock at 0.
- CIA 2's timers are left alone, for RS-232 and for NMI routines.
- The code that reads the time-of-day clock is only in programs that switch the interrupt off.

The clock starts when the machine is switched on and counts sixtieths of a second. There is no date.

## Memory beyond 64 KB: an REU

A RAM Expansion Unit adds memory the 6502 can't address: the 1700 (128 KB), 1764 (256 KB), 1750 (512
KB) or the C64 Ultimate's, up to 16 MB. `C64.Reu.Read` and `C64.Reu.Write` copy between it and the
C64's own memory, by DMA, a byte a cycle (a KB in about a millisecond). So a program can keep far
more data than fits in 50 KB, and bring in what it needs a piece at a time:

<!-- sample: samples/C64Reu.cs reu -->
```csharp
Span<byte> bytes = stackalloc byte[300];
for (int i = 0; i < bytes.Length; i++)
    bytes[i] = (byte)(i * 7);
// Across the boundary between the first and the second 64 KB.
C64.Reu.Write(0xFF80, bytes);

Span<byte> back = stackalloc byte[300];
C64.Reu.Read(0xFF80, back);
```

- `C64.Reu.Size` is the size in bytes, 0 without an REU. Measuring it writes a byte at nine
  addresses and puts back what was there.
- An address past the end of a smaller REU wraps around to 0.
- In VICE, `-reu -reusize 512` adds one, and `-reuimage file` fills it from a file first:
  `x64sc -reu -reusize 512 bin/Release/zero03/c64/Hello.prg`.
- On a C64 Ultimate, switch the REU on in its menu, and load a file into it from the file browser.

The C64 also has 8 KB of RAM under the KERNAL ROM: [Fit in 50 KB](fit-in-50-kb.html#kb-more-the-ram-under-the-kernal)
shows how to use it.

## A game

`Paddles` is a paddle-and-ball game: you against the computer, first to 7 points, with W and S or
a joystick in port 2. It plays a tune on the SID's second and third voices (M turns it off) and its
sound effects on the first.

<video controls preload="none" poster="../../img/c64-paddles.jpg" style="width:100%;max-width:720px;border-radius:8px" aria-label="Paddles running in VICE, with its music">
  <source src="../../img/c64-paddles.mp4" type="video/mp4" />
</video>

The title screen, the computer playing itself, and a point scored, recorded in VICE with the C64's own
sound.

Its state is records, and unions say who moves a paddle and what each frame of play led to:

<!-- sample: samples/Paddles.cs unions -->
```csharp
// Who moves a paddle, and how fast.
readonly record struct Human(int Speed);
readonly record struct Computer(int Speed);
union Controller(Human, Computer);

// What a frame of play led to.
readonly record struct InPlay();
readonly record struct HitWall();
readonly record struct HitPaddle(Side Side);
readonly record struct Scored(Side By);
```

A frame of play returns an `Outcome`, and the game takes it apart with a `switch`:

<!-- sample: samples/Paddles.cs play -->
```csharp
// Plays the match until someone wins (returns true) or a key stops it:
// Q always, any key in a demo (returns false).
static bool Play(ref Match match, Controller left, Controller right, bool demo,
    int maxFrames = int.MaxValue)
{
    Screen.DrawCourt(match.Score);
    int pause = 50;    // a second before each serve
    for (; match.Frames < maxFrames; match.Frames++)
    {
        Screen.NextFrame();
        Screen.Place(match);
        int key = C64.ReadKey();
        if (key == 'm')
            Music.Toggle();
        else if (key == 'q' || (demo && key != 0))
            return false;
        if (pause > 0)
        {
            pause--;
            continue;
        }

        Outcome outcome = match.Step(left, right);
        if (!match.OnField)
            match.Strays++;
        switch (outcome)
        {
            case HitWall:
                Sound.Play(Effect.Wall);
                break;
            case HitPaddle:
                Sound.Play(Effect.Paddle);
                break;
            case Scored(var side):
                match.Score = match.Score.For(side);
                Screen.ShowScore(match.Score);
                Sound.Play(Effect.Point);
                if (match.Score.Winner is not null)
                    return true;
                match.Serve(towards: side.Opposite);
                pause = 50;
                break;
        }
    }
    return true;
}
```

`union Outcome(InPlay, HitWall, HitPaddle, Scored)` would allocate 24 bytes every frame, which
[zero mode](../../concepts/glossary.html#zero-mode) never frees: 70 KB a minute, more than the machine
has. So `Outcome` is written out by hand, a struct that keeps its case in its own fields. The
`switch` and the `return new HitWall();` above work on it unchanged:

<!-- sample: samples/Paddles.cs struct-union -->
```csharp
// Outcome is a union too, written out by hand. `union Outcome(InPlay, ...)`
// would keep its case in a field of type object, so each of the 50 outcomes
// a second would be boxed, and zero mode never frees a box. This one keeps
// the case in its own fields. The compiler takes it for a union all the
// same: `return new HitWall();` goes through a constructor, and a switch
// through TryGetValue, so nothing is allocated.
[Union]
readonly struct Outcome : IUnion
{
    enum Case : byte { None, InPlay, HitWall, HitPaddle, Scored }

    readonly Case _case;
    readonly Side _side;    // HitPaddle's Side, Scored's By

    public Outcome(InPlay value) => _case = Case.InPlay;
    public Outcome(HitWall value) => _case = Case.HitWall;
    public Outcome(HitPaddle value) =>
        (_case, _side) = (Case.HitPaddle, value.Side);
    public Outcome(Scored value) => (_case, _side) = (Case.Scored, value.By);

    public bool HasValue => _case != Case.None;

    public bool TryGetValue(out InPlay value)
    {
        value = new();
        return _case == Case.InPlay;
    }

    public bool TryGetValue(out HitWall value)
    {
        value = new();
        return _case == Case.HitWall;
    }

    public bool TryGetValue(out HitPaddle value)
    {
        value = new(_side);
        return _case == Case.HitPaddle;
    }

    public bool TryGetValue(out Scored value)
    {
        value = new(_side);
        return _case == Case.Scored;
    }


    // What IUnion asks for. It boxes; nothing in the game calls it.
    public object? Value => _case switch
    {
        Case.InPlay => new InPlay(),
        Case.HitWall => new HitWall(),
        Case.HitPaddle => new HitPaddle(_side),
        Case.Scored => new Scored(_side),
        _ => null,
    };
}
```

`Controller` stays an ordinary union: there are two of them, made once.

Typing `T` at its title screen plays one match computer against computer and reports on it. The
match is the same every time, and the program checks that it ended with a winner, that nothing left
the field, and that playing allocated nothing. The project's tests run it that way.

## A language model

[`samples/C64Llm`](https://github.com/OnurGumus/zero-csharp/tree/master/samples/C64Llm) runs Karpathy's
stories260K, a language model of 260,000 parameters, on a C64 with a RAM Expansion Unit. It is all
F#, in integers only, on `C64.Reu`, `C64.KernalRom` and `Kernels.DotI8`. You type the start of a
story and it goes on with it, about a minute a token, drawing each token by its probability, so that
each story is a new one:

<video controls preload="none" poster="../../img/c64-llm.jpg" style="width:100%;max-width:720px;border-radius:8px" aria-label="An F# language model telling a story on a Commodore 64, in VICE, sped up">
  <source src="../../img/c64-llm.mp4" type="video/mp4" />
</video>

A 23-token story, 28 minutes of C64 time, recorded in VICE and sped up, with the program's F# along the
way. The same program answers questions with another model of the same shape, trained for it, and
says "I don't know." to what it can't know, about 15 minutes a question. Its README says how to build
and run both.

## C and assembly of your own

Some loops are too slow, or too big, compiled from C# or F#: their arithmetic is 32-bit, which the
6502 does a byte at a time. A project can add C (`.c`) or 6502 assembly (`.s`) of its own, which
llvm-mos compiles and optimizes with the rest of the program. A feature switch keeps the C# for the
targets without it ([Write C and assembly](../libraries/write-c-and-assembly.html)):

```xml
<ItemGroup>
  <ZeroNativeSource Include="kernels.c" ZeroTarget="c64"
                    Feature="MyGame.NativeKernels" />
</ItemGroup>
```

A function `cs_<name>` there is what `[DllImport("libc")]` `<name>` calls. Use C's `long` for C#'s
`int` (C's `int` is 16 bits here), and pointers for pointers:

```c
long cs_sum_bytes(const unsigned char *p, long n)
{
    long sum = 0;
    for (unsigned char i = 0; i < (unsigned char)n; i++)
        sum += p[i];
    return sum;
}
```

<a id="watch-out-for"></a>

## Speed and limits

What things cost in time, at 1 MHz:

| Operation | Cost |
|---|---|
| `C64.Peek`, `C64.Poke` | One load or store |
| `C64.Print` | About 170 cycles a character; a full line is a third of a frame (20,000 cycles) |
| The KERNAL's interrupt | About a tenth of the processor's time |
| `C64.Reu.Read`, `Write` | A byte a cycle, a KB in about a millisecond |
| Multiplying two `int`s | About 1,100 cycles for two 16-bit numbers ([Faster multiplication](fit-in-50-kb.html#faster-multiplication)) |

### Limits

- **Programs that fit can still run out of memory.** `SmallFormats` runs with 4.1 KB to spare.
- **A long method can be too much for llvm-mos.** The 6502 has three registers, and the error is
  "ran out of registers". The build then compiles that method's module separately and tries again.
  If it still fails, split the method.
- **No pointers to generic methods over classes.** `&Method<SomeClass>` is a "fat" pointer, marked
  by the top bit of 32, which a 16-bit pointer can't keep. The build stops with a message saying so.
  Call through a generic class's virtual method instead. The same message comes for code that
  reaches such calls through shared generic code: a tuple holding a class, such as `(string, int)`,
  as a `Dictionary` or `HashSet` key, or sorted. Use a struct of your own with `IEquatable<T>`
  instead.
- **A C64 build is always optimized for size.** `ZeroOptimizeFor` doesn't apply, nor do
  `ZeroInstructionSet` and `ZeroDllImports`.
- **The compiler versions are a set,** as for WebAssembly and DOS, and llvm-mos is one more.
- **Tested in VICE only:** 3.10 on macOS, and 3.7.1 on Ubuntu 24.04 x64, where the project's tests
  run on every change. Nothing has run on a real C64 yet.

## How it works

C# goes through the compiler to LLVM bitcode with NativeAOT-LLVM, as for WebAssembly and DOS
([the bitcode targets](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets)). The
build rewrites that for the 6502, and llvm-mos, an LLVM with a 6502 code generator and a C library
for the C64, compiles and links it with the C64's runtime into the `.prg`.

```text
 C# / F#  --compiler-->  LLVM bitcode  --rewritten for the 6502-->  llvm-mos
                                                                       |
                         C64 runtime (C), your own C and assembly ---->+
                                                                       v
                                                                   Hello.prg
```

The compiled code keeps object references on a [shadow stack](../../concepts/glossary.html#shadow-stack)
of 2 KB. llvm-mos's code keeps what it can't place at fixed addresses on a soft stack of its own,
and the processor's own stack, page 1, holds every call's return address.
[The stacks](fit-in-50-kb.html#the-stacks) has their sizes and how to change them.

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
- **VICE**, the Commodore emulator (`x64sc`). `brew install vice` on macOS, `sudo apt install vice` on
  Debian or Ubuntu.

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
C64_VICE_OPTIONS="-reu -reusize 512" ./run.sh --c64 C64Reu   # with an REU
```

`./test.sh --c64` runs `Paddles` with `T` typed at its title screen. CI runs `./test.sh --c64` on
every change. `run.sh` types the `←` line after a file, to end the input. `c64/run.sh` passes VICE
options on from `C64_VICE_OPTIONS`.

A C64 has no standard output and no exit code, so `run.sh --c64` watches from outside. Every character
a program prints goes through one function in `c64/runtime.c`, and VICE's monitor logs the processor's
registers each time that function starts: the character is in register A. The runtime writes the exit
code to an address that VICE's "debug cartridge" watches, and VICE quits with it. The machine runs as
fast as the host allows, so a run takes a second or two. VICE has no mode without a window; one opens,
minimized, for the run. On a Linux machine without a screen, such as a server or CI, give it a virtual
one: `xvfb-run -a ./test.sh --c64` (`sudo apt install xvfb xauth`). A run that hasn't finished after
`C64_TIMEOUT` seconds of C64 time (default 600) is stopped and exits with 124.

With `--window` you get the machine itself: its screen, sound and keyboard, at 1 MHz. Close the window
to end.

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

See also: [Fit in 50 KB](fit-in-50-kb.html), [Targets](../../concepts/targets.html#the-commodore-64) and [Build for DOS](build-for-dos.html).
