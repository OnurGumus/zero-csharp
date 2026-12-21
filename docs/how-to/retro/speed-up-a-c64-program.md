---
title: Make a C64 program faster
index: 6
---

# Make a C64 program faster

The Commodore 64's processor does about a million simple steps, called **cycles**, in a second. A
program that draws 50 pictures a second has about 20,000 cycles for each one, and some ordinary C#
uses thousands of them. This page says what is slow, and shows three ways to get time back: a faster
multiplication, switching off the operating system's interrupt, and C or assembly for one hot loop.

## What things cost

| Operation | Cost |
|---|---|
| `C64.Peek`, `C64.Poke` | One load or store, a few cycles |
| `C64.Print` | About 170 cycles a character. A full line of 40 takes a third of a frame |
| Multiplying two `int`s that hold 16-bit numbers | About 1,100 cycles |
| `C64.Reu.Read`, `C64.Reu.Write` | One cycle a byte, about a millisecond for a KB |
| The KERNAL's interrupt | About a tenth of all the processor's time |

Two rules follow from this. Redraw only what has changed, not the whole screen. And avoid
multiplication and division in code that runs often: keep a running sum, or shift (`x << 3` is `x * 8`).

## Faster multiplication

The 6502 has no instruction that multiplies. Each multiplication of two `int`s becomes a loop of
shifts and additions, which takes the 1,100 cycles from the table. If your program multiplies a lot,
add this to the project file:

```xml
<PropertyGroup>
  <ZeroC64FastMultiply>true</ZeroC64FastMultiply>
</PropertyGroup>
```

A multiplication of two 16-bit numbers then takes about 700 cycles. The results are the same, and you
don't change your code: it applies to every 32-bit multiplication in the program, in C#, in F# and in
C of your own. The price is 1 KB of RAM for a table.

The table holds squares, each divided by four. With `f(m) = m * m / 4`, the product `a * b` is equal to
`f(a + b) - f(a - b)`. So two look-ups and a few additions take the place of the loop. The [language
model](use-more-c64-memory.html#a-language-model), which multiplies all the time, runs 11% faster
this way.

<a id="the-kernals-interrupt-and-the-clock"></a>

## Switch off the KERNAL's interrupt

The KERNAL is the C64's operating system. 60 times a second it interrupts your program to look at the
keyboard, count the time and make the cursor blink. That takes about a tenth of the processor's time.

A game that reads keys with [`C64.KeyHeld`](draw-on-the-c64.html#read-keys-and-the-joystick) doesn't
need it, because `KeyHeld` looks at the keyboard itself. It can switch the interrupt off while the
player plays:

```csharp no-sample
C64.KernalInterrupt = false;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="calls the C64 hardware"
C64.KernalInterrupt <- false
```

Set it back to `true` before you need the keyboard for typing. The end of the program does it for you.

While the interrupt is off:

- `C64.ReadKey` gets no keys, and a typed line doesn't arrive.
- `C64.Ticks`, the KERNAL's count of sixtieths of a second, stands still.
- `Clock`, `Stopwatch`, `Environment.TickCount64`, `Fiber.Sleep` and the timers go on, but they move
  in steps of a tenth of a second. They read a clock in one of the C64's other chips, CIA 2, which
  counts the cycles of the mains electricity.

Just after you switch it off, the clock can stand still for up to 200 ms, and then it jumps forward to
the right time. So start a measurement after the clock has moved.

If you program the hardware yourself: switching the interrupt off for the first time sets CIA 2's
time-of-day clock to 0. CIA 2's timers aren't touched, so you can use them for a serial port (RS-232)
or for interrupts of your own (NMI). The code that reads this clock is only in programs that switch
the interrupt off.

<a id="c-and-assembly-of-your-own"></a>

## Write one loop in C or assembly

C# and F# calculate in 32 bits, and the 6502 handles 8 at a time, so even an addition of two `int`s
takes several steps. In C or assembly you can use bytes where bytes are enough. The build compiles
such a file with llvm-mos, the C compiler for the 6502, together with the rest of the program.

This example adds up bytes. First, the C# declares the C function and decides when to call it:

<!-- sample: samples/SmallNativeSource.cs switch -->
```csharp
static class Bytes
{
    // True only in the builds that compile a ZeroNativeSource
    // with Feature="Samples.Bytes.NativeSum".
    [FeatureSwitchDefinition("Samples.Bytes.NativeSum")]
    static bool HasNativeSum => false;

    [DllImport("libc", EntryPoint = "zn_sum_bytes")]
    static unsafe extern int NativeSum(byte* bytes, int count);

    public static int Sum(ReadOnlySpan<byte> bytes)
    {
        if (HasNativeSum)
        {
            unsafe
            {
                // SAFETY: the routine reads count bytes of the span.
                fixed (byte* p = bytes)
                    return NativeSum(p, bytes.Length);
            }
        }
        int sum = 0;
        foreach (byte b in bytes)
            sum += b;
        return sum;
    }
}
```

`HasNativeSum` is a feature switch, a property that the build replaces with `true` or `false`. It is
`true` only in the builds that have the C file. On every other target the C# loop below it runs, so
the program still works everywhere.

Second, write the function in C, in a file `sum.c` next to the project file:

```c
long cs_zn_sum_bytes(const unsigned char *bytes, long count)
{
    long sum = 0;
    unsigned int left = (unsigned int)count;
    while (left-- > 0)
        sum += *bytes++;
    return sum;
}
```

- The name is the `EntryPoint` from the C# with `cs_` in front.
- C#'s `int` is C's `long` here, because C's `int` has only 16 bits on the 6502.
- A pointer stays a pointer. A count of 16 bits is enough, because the machine has 64 KB.

Third, tell the build about the file, the target and the switch it turns on:

```xml
<ItemGroup>
  <ZeroNativeSource Include="sum.c" ZeroTarget="c64"
                    Feature="Samples.Bytes.NativeSum" />
</ItemGroup>
```

For 6502 assembly, use a `.s` file in the same way.
[Add C or assembly to a project](../libraries/write-c-and-assembly.html) has the rules for other targets, for
F# and for passing arguments in assembly.

See also: [Draw and read keys on the C64](draw-on-the-c64.html) and [Fit in 50 KB](fit-in-50-kb.html).
