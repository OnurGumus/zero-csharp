---
title: Use the clock, random numbers and fibers on the X16
index: 17
---

# Use the clock, random numbers and fibers on the X16

The Commander X16 has a clock that knows the date, and a source of random bits. This page shows how to
read them, and what to know about timers and fibers there.

<a id="date-time-and-random-numbers"></a>

## The date and the time

`Clock.UtcNow` and `Clock.UnixMilliseconds` read the X16's clock. Two things can surprise you:

- **The clock may not be set.** On a real X16 somebody has to set it, with `SETTIME` in BASIC or with
  `CX16.SetDateTime` in a program. In the emulator, start x16emu with `-rtc`, and the X16 gets your
  PC's time.
- **It isn't really UTC.** The X16 knows no time zone. `Clock.UtcNow` gives whatever time was set, and
  that is usually the local one.

```csharp no-sample
CX16.SetDateTime(2026, 12, 24, 18, 30, 0);  // year to second
```

The year can be 1900 to 2155. A date that doesn't exist, such as 30 February, is ignored.

The library asks the clock chip only once, the first time the program wants the time. From then on it
adds the time that has passed, counted in sixtieths of a second. So the time has fractions of a second,
and reading it often is cheap.

## Measure how long something takes

`Clock.Monotonic` never goes back, also when somebody sets the date. It gives nanoseconds, as on every
target, but here the value changes only sixty times a second. So it goes up in steps of about 17
milliseconds and can't measure anything shorter. `CX16.Ticks` is the plain number of sixtieths of a second
since the machine was switched on.

`Clock.Monotonic` doesn't start at 0. Its start is a random moment within the first second. The
difference between two readings isn't affected.

## Random numbers

`SeededRandom` makes random numbers from a **seed**, a number to start from. The same seed gives the
same numbers, so each run of the program needs a new one. `CX16.Entropy` gives 24 random bits from the
machine:

```csharp no-sample
var random = new SeededRandom((ulong)CX16.Entropy);
```

`SeededRandom.FromClock()` works too. It gives other numbers in every run, even on a machine whose
clock was never set, because of the random start of `Clock.Monotonic`.

## Fibers and timers

A [fiber](../../concepts/glossary.html#fiber) is a function that takes turns with others on one thread.
Fibers, channels and timers work as they do on the C64
([Fibers on a Commodore 64](../concurrency/fiber-memory.html#fibers-on-a-commodore-64)), and fibers may
run code that is in [banks](fit-code-on-the-x16.html).

The thing to plan is memory. Each fiber takes 2 KB of the heap for its stack, unless you give `Spawn`
another size. The smallest is 512 bytes, and that is enough for very little code. So a program with
fibers usually has to [ask for more heap](fit-code-on-the-x16.html#more-heap).

When the emulator runs without a window, its clock stands still. There the time that a program sleeps
is added to the clock, so that programs with timers can still be tested.

See also: [Build for the Commander X16](build-for-cx16.html), [Work with dates and
times](../system/work-with-dates-and-times.html) and [Use random
numbers](../system/use-random-numbers.html).
