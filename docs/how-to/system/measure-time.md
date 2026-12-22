---
title: Measure how long something takes
index: 10
---

# Measure how long something takes

To find out how long a part of your program takes, use `Stopwatch`, as in .NET. This page shows
how, how precise the result is on each machine, and how to test code that depends on the time.

## Time a piece of code

This example measures a pause of a quarter of a second:

```csharp no-sample
using System;
using System.Diagnostics;

Stopwatch watch = Stopwatch.StartNew();
Fiber.Sleep(250);                       // the work to measure
watch.Stop();
Console.WriteLine($"{watch.ElapsedMilliseconds} ms");
```

On one Mac it printed:

```text
254 ms
```

`StartNew` starts the clock and `Stop` stops it. `Fiber.Sleep` is this library's pause and stands
for your own work here. `ElapsedMilliseconds` gives whole milliseconds, and `Elapsed` gives a
`TimeSpan`, which also has the parts of a millisecond.

Don't measure by subtracting two values of `DateTime.Now`. Someone, or the system itself, can change
the time of day while your code runs. `Stopwatch` uses a clock that only goes forward.

## Get a result you can trust

Very short work gives a poor result, because the clock moves in steps. How large a step is depends
on the machine:

| Target | One step of the clock |
|---|---|
| Linux, macOS, Windows, UEFI | well under a microsecond |
| DOS | about a millisecond |
| Commodore 64 | a sixtieth of a second |

Measure something that takes many steps. If your code is faster than that, run it in a loop and
divide:

<!-- sample: samples/Dates.cs stopwatch -->
```csharp
Stopwatch watch = Stopwatch.StartNew();
long sum = 0;
for (int i = 0; i < 100_000; i++)
    sum += i;
watch.Stop();
TimeSpan took = watch.Elapsed;
```

Use the result of the loop afterwards, for example by printing `sum`. If nothing uses it, the
compiler may leave the loop out, and you measure nothing.

Build in Release mode (`dotnet run -c Release`) when you want to know how fast the finished program
is.

<a id="without-an-object"></a>

## Measure without creating an object

`Stopwatch` is a class. If you measure inside a loop, or on a very small machine, read the clock
yourself. `Clock.Monotonic` is a number of nanoseconds, so you subtract the first reading from the
second. *Monotonic* means that the clock never goes back:

<!-- sample: samples/Dice.cs time -->
```csharp
long start = Clock.Monotonic;
long sum = 0;
for (int i = 0; i < 1_000_000; i++)
    sum += Opaque(i);
long elapsed = Clock.Monotonic - start; // nanoseconds
```

`Opaque` is a small method in the sample. It hides the number from the compiler, so that the loop is
really executed.

`Stopwatch.GetTimestamp()` and `Stopwatch.GetElapsedTime(start)` do the same with .NET's names:

```csharp no-sample
long start = Stopwatch.GetTimestamp();
DoWork();
TimeSpan took = Stopwatch.GetElapsedTime(start);
```

If milliseconds are enough, subtract two readings of `Environment.TickCount64`.

<a id="stopwatch-ticks"></a>

## `Stopwatch` ticks are nanoseconds

`ElapsedTicks` and `GetTimestamp` count in ticks of the stopwatch. Here a tick is one nanosecond on
every target, and `Stopwatch.Frequency` is 1,000,000,000. In .NET it depends on the system: a tick
is one nanosecond on Linux and 100 nanoseconds on Windows.

A `TimeSpan` also has ticks, and those are always 100 nanoseconds. So don't make a `TimeSpan` from
`ElapsedTicks`. Use `Elapsed` or `GetElapsedTime`, which convert correctly. If you calculate with
ticks yourself, divide by `Stopwatch.Frequency`.

## Test code that depends on time

A test for "the session ends after 30 minutes" shouldn't take 30 minutes. Let your code ask a
`TimeProvider` for the time. In the program, pass `TimeProvider.System`, which has `GetUtcNow`,
`GetTimestamp` and `CreateTimer`. In a test, pass a class of your own that returns any time you
like. [Use another clock](../concurrency/use-timers.html#use-another-clock) has an example.

See also: [Work with dates and times](work-with-dates-and-times.html).
