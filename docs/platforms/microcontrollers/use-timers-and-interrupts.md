---
title: Run code on a timer
index: 4
---

# Run code on a timer

Many programs on a small board have to do something at a steady rate: blink a light twice a
second, or read a sensor a hundred times a second. A loop that counts and waits drifts as soon
as it has other work to do. The chip has a better way. A timer in the hardware can call a
method of yours at a fixed rate, whatever the rest of the program is doing.

This page shows how to do that, what such a method must not do, and how it can pass data safely
to the rest of the program. The timer examples work on a Pico 2, on an Uno R4 and in the
emulator.

You need a project made with `dotnet new zeropico`, as in [Build for
microcontrollers](build-for-microcontrollers.html#run-a-program-in-the-emulator).

<a id="run-code-on-a-timer-interrupts"></a>

## Call a method ten times a second

This is the program that `dotnet new zeropico` makes. It blinks the board's light for five
seconds:

<!-- sample: sdk/ZeroCSharp.Templates/content/zeropico/Program.cs program -->
```csharp
using System;
using System.Runtime.InteropServices;

public static class Program
{
    // Changed by the interrupt handler, read by Main.
    static int s_ticks;

    // 10 times a second: the LED turns over every tick, five blinks a
    // second. A handler is static, takes nothing, and is short: no
    // allocating, no printing.
    [UnmanagedCallersOnly]
    static void OnTick()
    {
        s_ticks++;
        Board.Led(!Board.LedIsOn);
    }

    public static int Main()
    {
        Console.WriteLine("Hello from C# on a microcontroller!");
        unsafe { Board.StartTicks(10, &OnTick); }
        while (s_ticks < 50)
            Board.WaitForInterrupt();       // sleeps until the next tick
        Board.StopTicks();
        Board.Led(false);
        Console.WriteLine($"Blinked for {s_ticks / 10} seconds.");
        return 0;
    }
}
```

```text
Hello from C# on a microcontroller!
Blinked for 5 seconds.
```

`Board.StartTicks(10, &OnTick)` sets the timer to 10 calls a second. Each time, the chip stops
`Main` between two instructions, runs `OnTick` and then lets `Main` go on where it was. This is
called an **interrupt**, and the method it runs is an interrupt handler:

```text
 time ─────────────────────────────────────────────────▶
 Main     ████████      ████████      ████████      ████
 OnTick           ██            ██            ██
                  ▲             ▲             ▲
                  the timer interrupts, every 1/10 second
```

Four details in the code are there for the hardware:

- **The handler is `static` and has no parameters**, because the chip calls it and has no
  object or argument to give it.
- **`[UnmanagedCallersOnly]`** says that the method is called from outside C#. Your own code
  can't call it.
- **`&OnTick`** is the address of the method. The timer needs a plain address, not a delegate.
- **`unsafe`** is required, because the compiler can't check that the address stays valid. A
  static method always exists, so here it does.

`StartTicks` returns `false` if the timer can't count at the rate you ask for.
`Board.StopTicks()` ends the calls. `Board.WaitForInterrupt()` lets the processor sleep until
the next call has happened, which saves power.

## Keep the handler short

While a handler runs, the rest of the program stands still, and it can be stopped at any point,
even halfway through adding an item to a list. That is why a handler should do very little:
count, set a flag, change a pin. Leave the real work to `Main`, which can check the flag.

Three things don't belong in a handler:

- **Creating objects or strings.** `Main` may have been stopped in the middle of an allocation.
  A second one in the handler can then corrupt the program's memory.
- **Waiting for a lock.** If `Main` holds the lock, it can't release it while the handler runs,
  so the handler waits forever.
- **Printing.** If `Main` was in the middle of printing, the handler's text lands inside that
  output.

### The build checks this

The build follows every call that a handler makes. If one of them allocates or may wait for a
lock, you get warning ZERO027. For example, this handler turns a number into a string, which
creates an object:

```csharp no-sample
[UnmanagedCallersOnly]
public static void Prints() => Console.WriteLine(s_ticks.ToString());
```

```text
warning ZERO027: Handlers.Prints runs in an interrupt and allocates:
  Int32.ToString: System.Number::FormatInt64: ...
```

The part after "allocates" is the chain of calls that leads to the allocation. Read it from
left to right: your method called `Int32.ToString`, which called something in the library that
allocates. The fix is to count in the handler and to print in `Main`:

```csharp no-sample
[UnmanagedCallersOnly]
static void OnTick() => s_ticks++;

// Main calls this after StartTicks. It prints every tick once.
static void PrintTicks()
{
    int seen = 0;
    while (seen < 30)
    {
        Board.WaitForInterrupt();
        while (seen < s_ticks)    // more than one may have come
        {
            seen++;
            Console.WriteLine($"tick {seen}");
        }
    }
}
```

`Main` may create objects, but it runs in a loop, and nothing frees them. On a board with a few hundred KB,
that soon fills the memory. `Console.WriteLine($"...")` writes the number directly and creates no string. In the emulator,
the loop left 0 bytes behind.

The check looks at every method that you pass to `Board.StartTicks`, `Interrupts.Attach` or
`Pin.OnChange`, and at the methods those call. It has some limits:

- It doesn't warn about printing a fixed text or an interpolated string such as
  `$"tick {s_ticks}"`, because those allocate nothing. Their output can still land in the
  middle of `Main`'s.
- It can't look inside a call through a delegate or an interface, or into another library. It
  warns that it can't see that code.
- It comes with SDK 0.22.0 and later. `ZeroHandlersCheck=false` turns it off. Builds for .NET
  don't have it.

You can ask for the same check on any other method, in C# or F#, by marking it `[NoAlloc]` or
`[NoLock]`. [Check that a method never allocates or
waits](../../memory/checks/check-a-method-never-allocates.html) shows how, and describes what the check
allows.

## Read a value that a handler changes

`Main` in the example above reads `s_ticks` while `OnTick` changes it. That works there because
`Main` calls `Board.WaitForInterrupt()` each time around its loop. In a loop with nothing else
in it, the compiler may read the variable once and keep the old value, and then the loop never
ends.

`Volatile.Read` always reads the variable again. When both sides change a counter, use
`Interlocked`, which adds in one step that no interrupt can split:

```csharp no-sample
while (Volatile.Read(ref s_ready) == 0) { }     // Main: wait for a flag

Interlocked.Increment(ref s_total);             // Main and the handler both add
```

Both are the ordinary .NET classes from `System.Threading`.

<a id="share-data-with-an-interrupt-handler"></a>

## Pass many values to the main program

A single number is easy to share. A stream of values, such as sensor readings, is not. `Main`
may be busy when the next reading comes, and the handler can't wait for it.

`RingBuffer<T>` solves this. It is a queue with a fixed number of places. The handler puts
values in, `Main` takes them out, and neither of them ever waits for the other. This example
calls the handler 100 times a second, and the handler sends its count each time:

<!-- sample: samples/PicoHardware.cs ring -->
```csharp
static readonly RingBuffer<int> s_samples = new(64);
static int s_count;

// 100 times a second, in an interrupt: write, never wait.
[UnmanagedCallersOnly]
static void OnTick()
{
    s_count++;
    s_samples.TryWrite(s_count);             // false (dropped) if full
}

static void Ring()
{
    // SAFETY: a static [UnmanagedCallersOnly] method.
    unsafe { Board.StartTicks(100, &OnTick); }
    int got = 0;
    while (got < 300)
    {
        while (s_samples.TryRead(out int sample))
        {
            got++;
            if (sample % 100 == 0)
                Console.WriteLine(sample);
        }
        Board.WaitForInterrupt();
    }
    Board.StopTicks();
}
```

Put these members in your `Program` class, add `using Hardware;` at the top of the file, and
call `Ring()` from `Main`. The program prints every hundredth value, so the lines come one
second apart:

```text
100
200
300
```

- **The number of places has to be a power of two**, such as 16, 32 or 64. Any other number
  throws `ArgumentOutOfRangeException` with `The capacity must be a power of two.`
- **When the queue is full, `TryWrite` returns `false`** and the new value is lost. Here `Main`
  empties the queue after every interrupt, so 64 places are plenty.
- **There must be one writer and one reader.** With two of either, values get lost.
- **Make it in a static field**, as here. Its memory is then allocated once at the start and
  not in the handler.

## Change several fields together

Sometimes two fields belong together. If `Main` has changed the first one when an interrupt
comes, the handler sees a new first value beside an old second one. `CriticalSection` prevents
that. While `Main` is inside it, interrupts have to wait.

Make one in a static field:

<!-- sample: samples/Shared.cs lock -->
```csharp
static readonly CriticalSection s_lock = new();
```

The main program changes both fields inside it:

<!-- sample: samples/Shared.cs pair-program -->
```csharp
using (s_lock.EnterScope())
{
    s_left = i;
    s_right = i;
}
```

The handler reads them inside it too. In this test, `s_torn` counts how often the two values
differ, and it stays 0:

<!-- sample: samples/Shared.cs pair-handler -->
```csharp
// A reader of the pair, inside the lock: never sees one changed without
// the other.
[UnmanagedCallersOnly]
static void ReadPair()
{
    s_ticks++;
    using (s_lock.EnterScope())
    {
        if (s_left != s_right)
            s_torn++;
    }
}
```

On a Pico 2, which has two processor cores, the critical section also keeps the [second
core](use-pico2-hardware.html#use-the-pico-2s-second-core) out. It is in the `Hardware` namespace, like `RingBuffer`.

Keep the code inside to a few lines, because every interrupt has to wait until it ends. Don't
enter the same section again while you are inside it. The program would wait for itself, so it
stops with `This core is already inside the critical section: it would wait for itself.`

## Mistakes to avoid

**Waiting in a static constructor.** Once a program has a handler, static constructors run with
interrupts held off, so that no handler can find one half finished. If a static constructor
waits for something that a handler does, it waits forever. Keep static setup short, and do the
waiting in `Main`.

**Creating a `Lazy<T>` value in a handler.** Read the value once in `Main` before you start the
timer. The handler can use a value that is ready, but it can't wait for one that is still being
made.

**Throwing in a handler.** An exception can be caught only by a `try` with a `catch` inside the
handler itself. Without one, it ends the program.

## Interrupts from other hardware

The timer is one source of interrupts. A pin can be another: [Read a
button](use-pico2-hardware.html#read-a-button) runs a method when the button goes down. For any
other part of the chip, `Interrupts.Attach` in the `Hardware` namespace connects a handler to
one of the chip's interrupt lines. That handler has to clear the cause in the hardware, or it
is called again as soon as it returns.

All of these handlers follow the rules on this page. They all have the same priority, so one
handler never interrupts another.

## How it works

C# code keeps the references in a method's local variables on a stack of their own, the [shadow
stack](../../reference/glossary.html#shadow-stack). A handler can start at any moment, so it
gets a separate one. That way it can't disturb the method that it interrupted.

For the build check, the program is compared with a list of what each library method does on
its target. This matters because the answer differs. On a microcontroller, `lock` holds
interrupts off, while on Linux it waits. A program is checked against its own target, and a
library is checked against all five builds of the library at once
([Limits](../../memory/checks/check-a-method-never-allocates.html#limits)).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

`samples/Blink.cs` tests the timer. It runs a handler 20 times a second and then a busier one
1000 times a second while `Main` works, and checks that `Main`'s references are intact:

```text
Blinking for 2.5 seconds...
50 ticks, 10 toggles
200 ticks during C# work, references intact
PASS
```

`samples/Shared.cs` tests `RingBuffer` and `CriticalSection`. `test.sh` runs it with QEMU
taking one instruction at a time, so that the handler comes in between any two instructions of
the main program. The code is in `lib/RingBuffer.cs`, `lib/CriticalSection.cs` and
`lib/Interrupts.cs`.
