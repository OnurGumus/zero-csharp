---
title: Use math on the X16
index: 16
---

# Use math on the X16

`Math.Sin`, `Math.Pow` and the others work on the Commander X16, but its processor knows only whole
numbers of 8 bits. Everything else is done in software, and one `Math.Sin` takes a twentieth of a
second. This page helps you choose between three ways to calculate:

| | `Math` (`double`) | `MathF` (`float`) | `CX16.Sin`, `CX16.Cos` |
|---|---|---|---|
| Use it for | exact results, a few times | most calculations | turning things in a game |
| Accuracy | a unit in the last place or two (`tan` three) | a few units in the last place of a float | 1.5e-5 |
| Cycles for one call | 380,000 to 870,000 | 9,000 to 53,000 | about a hundred |
| Code | about 28 KB, plus 18 KB for `double` arithmetic | no `double` code needed | a table of 65 numbers |

The processor has 133,000 cycles in each frame of the screen, a sixtieth of a second. "A unit in the
last place" is the smallest step between two neighbouring values, so an error of one or two changes
only the last digit.

## In a game: CX16.Sin and CX16.Cos

These take a whole number as the angle, where 256 is a full turn. So 64 is a right angle. The result
is a whole number too, from -32767 to 32767, where 32767 stands for 1:

```csharp no-sample
// A point on a circle of radius 100 around the middle of the screen.
int x = 320 + (CX16.Cos(angle) * 100 >> 15);
int y = 240 + (CX16.Sin(angle) * 100 >> 15);
CX16.MoveSprite(0, x, y);
```

Shifting right by 15 divides by 32,768, which takes the scale out again. The angle may be any whole
number. After 255 it starts again at 0.

## Fast enough for most things: MathF

`MathF.Sin`, `Cos`, `Exp`, `Log`, `Pow` and `Tanh` calculate in `float` from start to end. They are 10
to 16 times faster than `Math`:

| Function | Cycles |
|---|---|
| `Sin` | 24,000 |
| `Exp` | 24,000 |
| `Log` | 27,000 |
| `Tanh` | 31,000 |
| `Pow` | 53,000, or 9,000 for a whole exponent |

A program that uses only `float` also saves the 18 KB of code for `double`. So take care with
constants: `0.5` is a `double` in C#, and `0.5f` is a `float`.

The results are good to a few units in the last place of a `float`: about 1e-7 of the value, 1e-7 in
all for `Sin` and `Cos`, and 3e-7 for `Tanh`. Two cases are worse:

- `Pow` with an exponent that isn't a whole number up to 64 loses about `|y * log(x)|` units.
- `Sin` and `Cos` of more than 8192 radians lose one digit each time the number is ten times larger.

## Exact but slow: Math

One call takes 50 to 110 milliseconds:

| Operation | Cycles |
|---|---|
| a multiplication of two `double`s | 37,000 |
| `Math.Sqrt` | 80,000 |
| `Math.Exp` | 380,000 |
| `Math.Sin` | 400,000 |
| `Math.Log` | 450,000 |
| `Math.Atan2` | 620,000 |
| `Math.Pow` | 870,000 |

The results are good to a unit in the last place or two, and three for `Tan`. They were checked against
a PC's math library and in the emulator. Two cases are worse:

- `Pow` with a whole exponent is exact where the result is. With any other exponent it is good to about
  `|y * log(x)|` units, which is a relative error of 1e-14 for results up to e^100. A better version
  would take 12 KB.
- `Sin`, `Cos` and `Tan` of more than 1.6 million radians lose one digit each time the number is ten
  times larger.

A program that uses one of these functions gets all of them, about 28 KB of code. The build moves the
large ones into [banks](fit-code-on-the-x16.html), so the program still fits. A program that uses none
of them has none of this code.

## Many multiplications

`a * b` with two `int`s takes 2,200 cycles. For 16-bit numbers, `CX16.Multiply` takes 400, because the
video chip does the work, and `CX16.Dot` adds up many products at once. See [Multiply with the video
chip](draw-faster-on-the-x16.html#the-multiplier).

## Where the functions come from

The 6502 compiler's C library has no `sin`, `cos`, `tan`, `exp`, `log`, `log2`, `log10`, `pow` or
`atan2`. The library takes them from FreeBSD's math library (msun, which is based on fdlibm). `MathF`
uses a polynomial for the sine and the cosine, and FreeBSD's `expf` and `logf` for the others. A table
would not be better there: to reach 1e-7 it would need 2,048 entries, 8 KB, and it would hardly be
faster.

See also: [Build for the Commander X16](build-for-cx16.html).
