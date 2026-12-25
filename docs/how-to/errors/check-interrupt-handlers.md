---
title: Check interrupt and signal handlers
index: 11
---

# Check interrupt and signal handlers

On a microcontroller, the hardware can stop your program between any two instructions, run a method
of yours, and then go on where it stopped. Such a method is called an *interrupt handler*. A timer
that calls you ten times a second works this way. On Linux and macOS, a *signal handler* is similar:
the system runs it in the middle of the program.

Code that is fine everywhere else can break a program there. The build finds two such mistakes and
warns about them with the number ZERO027. This page shows the warning, explains the two mistakes,
and shows how to fix them and how to have your own methods checked.

<a id="code-that-runs-in-an-interrupt-or-a-signal-zero027"></a>

## A handler that breaks the rules

This Pico 2 program counts the ticks of a timer and prints the count from the handler:

```csharp no-sample
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;

static class Program
{
    static int s_ticks;

    [UnmanagedCallersOnly]
    static void OnTick()
    {
        s_ticks++;
        Console.WriteLine(s_ticks.ToString()); // makes a string
    }

    static void Main()
    {
        // Call OnTick 100 times a second.
        unsafe { Board.StartTicks(100, &OnTick); }
        while (Volatile.Read(ref s_ticks) < 3)
            Board.WaitForInterrupt();
        Board.StopTicks();
    }
}
```

It prints 1, 2 and 3, and looks right. The build says that it isn't (the line is broken here to fit
the page):

```text
Program.cs(14,9): warning ZERO027: Program.OnTick runs in an interrupt and
  allocates: Int32.ToString: System.Number::FormatInt64 ->
  System.Number::FormatUInt64 -> System.Number::FromChars ->
  System.String::Allocate: RuntimeExports::NewArray. An interrupt or a signal
  can come in the middle of malloc, which the allocation would corrupt. Keep
  it to fixed memory (static fields, stackalloc, a RingBuffer made
  beforehand).
```

To *allocate* means to take memory for a new object. The names after "allocates" show the way from
your code to the place that does it: `ToString` calls `FormatInt64`, and so on, until a string is
made. You didn't write `new`, so this is easy to miss.

## The two mistakes

**Making an object.** The memory for objects is managed by a function called `malloc`. It keeps a
list of the free memory. If the interrupt comes while the program is in the middle of `malloc`, that
list is only half updated. A second `malloc` in the handler then damages it. This happens only when
the interrupt comes at exactly the wrong moment, so tests rarely show it.

**Waiting for a lock.** If the code that was interrupted holds a lock, it can't release it before the
handler returns. If the handler waits for the same lock, both wait forever.

```text
 the program    lock taken ... interrupted                    can't go on
 the handler                   |---> lock: waits for the program, forever
```

## Fix it

Do as little as possible in the handler: count, set a flag, or switch a pin. Do the rest in the main
program, which looks at the counter:

```csharp no-sample
[UnmanagedCallersOnly]
static void OnTick() => Interlocked.Increment(ref s_ticks);

static void Main()
{
    unsafe { Board.StartTicks(100, &OnTick); }
    int printed = 0;
    while (printed < 3)
    {
        Board.WaitForInterrupt();
        int ticks = Volatile.Read(ref s_ticks);
        if (ticks != printed)
        {
            printed = ticks;
            Console.WriteLine($"tick {ticks}");
        }
    }
    Board.StopTicks();
}
```

```text
tick 1
tick 2
tick 3
```

`Interlocked` and `Volatile` take the place of `lock` for a single number. They change or read it in
one step and never wait.

A handler may also change the hardware directly. This one, from a sample for the Pico 2, makes an LED
blink, and it gives no warning:

<!-- sample: samples/Blink.cs handler -->
```csharp
// 20 times a second; every fifth tick turns the LED over: two blinks
// a second.
[UnmanagedCallersOnly]
static void OnTick()
{
    s_ticks++;
    if (s_ticks % 5 == 0)
    {
        Board.Led(!Board.LedIsOn);
        s_toggles++;
    }
}
```

[Run code on a timer](../platforms/use-timers-and-interrupts.html)
shows handlers in a whole program.

## Which methods are checked

The build checks each method you pass to `Interrupts.Attach`, `Board.StartTicks` or `Pin.OnChange`.
It also checks everything such a method calls, in your code and in the library.

It can't find a signal handler, because you install one with a C function such as `sigaction`. Mark
that method yourself, as the next section shows.

<a id="mark-your-own-methods"></a>

## Have your own methods checked

Two marks turn the check on for any method:

- `[NoAlloc]` says that the method must not make objects.
- `[NoLock]` says that it must not wait: for a lock, for a sleep, or for another
  [fiber](../../concepts/glossary.html#fiber).

Both cover the method and everything it calls. Use both on a signal handler. `[NoAlloc]` alone is also
useful for code that has to be fast.

```csharp no-sample
[NoAlloc, NoLock]
public static void OnSignal() => Interlocked.Increment(ref s_ticks);

[NoLock]
public static void Count() { lock (s_gate) s_ticks++; } // warns
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fshandlers/Program.fs marks -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
[<NoAlloc; NoLock>]
let counts () = Interlocked.Increment &ticks |> ignore

[<NoAlloc>]
let makesList () = [ ticks; ticks ] |> List.length // warns

[<NoAlloc>]
let prints () = Console.WriteLine(string ticks) // warns

[<NoLock>]
let locks () = lock gate (fun () -> ticks <- ticks + 1) // warns
```

```text
warning ZERO027: Handlers.Count is marked [NoLock] and may wait for a lock:
  Monitor.Enter: MonitorTable::Enter. If the code it interrupted holds the
  lock, it waits forever. Use Volatile and Interlocked instead.
```

A second warning for the same line is about the end of the `lock` block.

[Check that a method never allocates or waits](../memory/check-a-method-never-allocates.html) has more
examples, and shows what in ordinary C# and F# makes an object without saying so.

## When the warning seems wrong

- **"calls code the check can't see".** The method calls through a delegate, an interface, a virtual
  method or a function pointer. The build can't know which code will run, so it can't promise
  anything. Call a static method instead. If you know which code runs, and that it is fine, you can
  [accept that call with `HandlerSafe`](../memory/check-a-method-never-allocates.html#accept-a-call-you-have-checked).
- **The warning is on the line that starts the interrupt.** The build couldn't find out which method
  you pass there. Pass the method directly, as `&OnTick`.
- **The handler is a method of another library.** The build checks only your own code and the SDK's
  library. Mark the method `[NoAlloc, NoLock]` in its own library, where that library's build checks
  it.
- **The warning mentions native exception handler setup.** The first `try` or
  `finally` that a program enters can allocate storage for an out-of-memory exception,
  even when nothing throws. Keep `try`, `using` and `lock` outside `[NoAlloc]` code.
  Pico 2 and Uno R4 reserve this storage in the program image.
- **The warning is on `Catch.Run`.** It names two things `Catch.Run` does only if its callback opens
  files or takes locks. Use a `try` instead, as [Interrupt
  handlers](catch-errors-in-async-code.html#interrupt-handlers) shows.

`#pragma warning disable ZERO027` has no effect, because the check reads the program after it has been
compiled. [Hide a warning, or make it an error](check-at-build-time.html#hide-a-warning-or-make-it-an-error)
shows what does.

<a id="what-it-cant-see"></a>

## What it doesn't find

- **Text that gets mixed.** Printing a fixed text from a handler makes no object, so there is no
  warning. But if the program was printing at that moment, the handler's text appears in the middle of
  the program's line.
- **Failed checks in a signal handler.** If an index is out of range or a reference is null there, the
  exception for it is made at that moment, which takes memory. So test an index before you use it. In
  an interrupt handler this is safe, because the exception was made beforehand.
- **Exceptions that a library makes only when it fails.** The build warns about `throw new ...` in your
  own code, even in a method that the handler calls. For the library's code it leaves out what is made
  only on the way to a throw.

<a id="which-target-it-checks-against"></a>

## What differs by target

The library makes objects and waits in different places on each target. For example, `lock` waits on
Linux, but on a Pico 2 it holds back interrupts for a moment. So there are five versions of the check:

| Targets | How the warning for a library names them |
|---|---|
| Linux, macOS, iOS, Android | `on Linux, macOS, iOS, Android: ...` |
| Windows, UEFI | `on Windows, UEFI: ...` |
| the C64, the Commander X16 | `on the C64, the X16: ...` |
| the microcontrollers | `on the microcontrollers: ...` |
| WebAssembly | `on WebAssembly: ...` |

A program is checked only for its own target. A library can end up in a program for any of them, so it
is checked for all five, and its warning says which one is meant. A
[native library](../libraries/build-a-native-library.html) is built for one target and checked like a
program. The [.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`) has no such check.

The check came with SDK 0.22.0.
