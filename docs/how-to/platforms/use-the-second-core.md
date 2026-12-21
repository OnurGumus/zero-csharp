---
title: Use the Pico 2's second core
index: 104
---

# Use the Pico 2's second core

The Pico 2's chip has two processor cores, so it can do two pieces of work at the same moment.
An ordinary program uses only the first one, core 0. This page starts a method on the second
one, core 1, and brings its results back to `Main`.

This is useful when one job must not wait for another: for example, one core calculates while
the other reads sensors and prints.

You need a real Pico 2, because the emulator's board has one core. There, `LaunchCore1` throws
`PlatformNotSupportedException` with
`This board has one core (QEMU's stands in for the RP2350's two).` [Run on a real Pico
2](run-on-a-real-pico-2.html) shows how to install a program.

## Start a method on core 1

Core 1 looks for prime numbers here, and `Main`'s core counts them:

<!-- sample: samples/PicoHardware.cs core1 -->
```csharp
static readonly RingBuffer<int> s_results = new(16);

// Core 1: work, no printing, no new objects; results through a ring.
[UnmanagedCallersOnly]
static void Core1Main()
{
    for (int n = 2; n < 1000; n++)
    {
        bool prime = true;
        for (int d = 2; d * d <= n && prime; d++)
            prime = n % d != 0;
        if (prime)
            while (!s_results.TryWrite(n)) { }
    }
    while (!s_results.TryWrite(0)) { }       // done
}

static void Core1()
{
    // SAFETY: a static [UnmanagedCallersOnly] method.
    unsafe { Multicore.LaunchCore1(&Core1Main); }
    int count = 0;
    while (true)
    {
        if (!s_results.TryRead(out int prime))
            continue;
        if (prime == 0)
            break;
        count++;
    }
    Console.WriteLine($"core 1 found {count} primes below 1000");
}
```

Put these members in the `Program` class of a project made with `dotnet new zeropico`, and call
`Core1()` from `Main`. Add these lines at the top of the file:

```csharp no-sample
using Hardware;
using Rp2350;
```

The program prints:

```text
core 1 found 168 primes below 1000
```

`Multicore.LaunchCore1(&Core1Main)` starts the method and returns as soon as core 1 has taken
it, so both cores then run at the same time. As with a timer handler, the method is `static`,
has no parameters and is marked `[UnmanagedCallersOnly]`, because the hardware starts it.
`&Core1Main` is the method's address, and passing one needs an `unsafe` block.

The two cores share the same memory, but they must not change the same data at the same moment.
So the results go through a `RingBuffer`, a queue with a fixed number of places in which one
side writes and the other reads:

```text
 core 1                      s_results (16 places)          core 0
 finds 2, 3, 5, ...  ──TryWrite──▶ [2][3][5][ ]... ──TryRead──▶ counts them
```

`TryWrite` returns `false` while the queue is full, and `while (!s_results.TryWrite(n)) { }`
tries again until core 0 has made room. A 0 at the end tells core 0 that there are no more
results.

## What core 1 must not do

The console and the memory allocator were written for one core. So code on core 1 may not
print, and it may not create objects or strings with `new`. If it does either, the program
stops with one of these messages:

```text
zero mode: core 1 printed (Console): leave that to core 0
zero mode: core 1 allocated (new, a string, a list): leave that to core 0
```

Do these on core 0 instead: create the objects before you start core 1, and send the results
back for printing. Fibers don't run on core 1 either.

To share something other than a queue, use `Volatile` and `Interlocked` for single numbers, or
a [`CriticalSection`](use-timers-and-interrupts.html#change-several-fields-together) when
several fields have to change together.

## Details

- You can start core 1 once in a program. A second call throws `InvalidOperationException` with
  `Core 1 has already been started.`
- Core 1 has two stacks of 8 KB each, half of what `Main` has ([the two
  stacks](fit-a-microcontroller-program.html#the-two-stacks)).
- When the method returns, core 1 sleeps. When the program ends, on either core, both stop.
- An exception on core 1 that nothing catches ends the program.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The example is part of `samples/PicoHardware.cs`:
`./run.sh --pico2 --board PicoHardware core1`. The test is `samples/Cores.cs`, which runs only
on a real board. The code is in `lib/Multicore.cs` and `arm/rp2350.c`.
