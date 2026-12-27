---
title: Sound, the clock and random numbers on the X16
index: 4
---

# Sound, the clock and random numbers on the X16

Two smaller parts of the machine: the [sound chips](#play-sound-on-the-x16), and
[the clock, random numbers and fibers](#use-the-clock-random-numbers-and-fibers-on-the-x16).

## Play sound on the X16

The Commander X16 can make sound in three ways, and each has its own calls:

| You want | Use | What it is |
|---|---|---|
| a beep, an effect, a simple tune | `CX16.Tone` | 16 voices in the video chip (the PSG, its sound generator) that play simple waves |
| notes that sound like an instrument | `CX16.Fm` | the FM chip, a YM2151, with 8 channels |
| recorded sound: speech, a drum, music from a file | `CX16.Pcm` | samples, played in the background |

This plays the same note, 440 Hz, first on the video chip and then on the FM chip. `Wait` is the
sample's own method. It calls `CX16.WaitFrame()` as many times as you say, a sixtieth of a second each:

<!-- sample: samples/SoundDemo.cs psg-and-fm -->
```csharp
// 1. The video chip's sound generator: a triangle wave of 440 Hz, voice 0.
CX16.Print(2, 4, "1. PSG triangle, 440 Hz", CX16.White);
CX16.Tone(0, 440, 40, CX16.Triangle);
Wait(60);
CX16.Silence(0);
Wait(30);

// 2. The FM chip: the same pitch as a pure tone, from MIDI note 69.
CX16.Print(2, 5, "2. FM sine, A 440 Hz", CX16.White);
CX16.Fm.SetPatch(0, CX16.Fm.Sine);
CX16.Fm.NoteOn(0, 69);
Wait(60);
CX16.Fm.NoteOff(0);
Wait(30);
```

### Beeps and effects: Tone

`CX16.Tone(voice, hertz, volume, waveform)` starts a note, and it goes on until you change it or call
`CX16.Silence(voice)`.

- The voice is 0 to 15, so up to 16 notes can play at once.
- The volume is 0 to 63, and 0 is silent.
- The waveform is `CX16.Pulse`, `Sawtooth`, `Triangle` or `Noise`. A triangle is soft, a pulse is the
  typical sound of an old game, and noise makes explosions.
- The pitch is rounded to the chip's steps of 0.37 Hz.

<a id="the-fm-chip"></a>

### Instruments: the FM chip

FM means frequency modulation. A channel of this chip has four wave generators, called **operators**,
that change each other's pitch very quickly, and that makes the sound of an instrument. The numbers for
one instrument are called a **patch**.

```csharp no-sample
CX16.Fm.Reset();  // silences everything, sets every channel to a sine
CX16.Fm.SetPatch(0, CX16.Fm.Organ);         // an instrument on channel 0
// a note: MIDI 69 is the A of 440 Hz (13 to 108 are in the chip's range)
CX16.Fm.NoteOn(0, 69);
CX16.Fm.SetVolume(0, 100);      // 0 to 127, 127 the instrument's own level
CX16.Fm.SetPan(0, left: true, right: false);
CX16.Fm.NoteOff(0);  // it dies away as the instrument's release says
```

Call `Reset` first. Then give each channel, 0 to 7, an instrument, and start and stop notes on it. A
note has its MIDI number: 60 is middle C, and one more is a semitone higher.

- **Instruments:** the library has two. `CX16.Fm.Sine` is one pure tone, and `CX16.Fm.Organ` is four
  operators an octave apart.
- **Between the notes:** `CX16.Fm.NoteOn(channel, note, fine)` plays 0 to 63 sixty-fourths of a semitone
  above the note.

#### Make an instrument of your own

A patch is 26 bytes, in the order of the chip's registers. The documentation of `SetPatch` has the
exact layout:

| Part | What it sets |
|---|---|
| the first byte | the algorithm (which operator changes which), the feedback and the speakers |
| the second byte | the vibrato |
| six groups of four bytes; each group has one byte for each operator | the ratio of its pitch (MUL, DT1), its level (TL, from 0, the loudest, to 127, silent) and its envelope, which is how the sound rises and fades (KS, AR, D1R, D2R, D1L, RR) |

What given numbers sound like is described in the YM2151's manual.

#### Write to the chip yourself

`CX16.Fm.Write(register, value)` reaches the parts that have no call, such as the slow oscillator
(LFO), the noise and the timers. It waits until the chip is ready, because a write that comes while the
chip is busy, for 150 cycles, is lost.

Keep away from the registers $20-$27 and $60-$7F. The chip's registers can't be read back, so
`CX16.Fm` remembers what it wrote there: each channel's algorithm, levels and volume.

The X16's ROM has 162 instruments of its own and routines to play them (`ym_loadpatch`). The library
can't use them yet. Don't use the ROM's routines and `CX16.Fm` together, because each keeps its own
copy of the chip's registers.

The chip is tuned for the X16's clock of 3.58 MHz.

<a id="sampled-sound"></a>

### Recorded sound: Pcm

Recorded sound is a long row of numbers, called **samples**, that say how loud the sound is at each
moment. `CX16.Pcm` plays them:

```csharp no-sample
// a byte[] of signed 8-bit samples; returns at once
CX16.Pcm.Play(samples, 8000);
CX16.Pcm.Play(music, 22050, sixteenBit: true, stereo: true, loop: true);
// from the banked RAM, as Banks counts
CX16.Pcm.PlayBanked(address, count, 16000);
CX16.Pcm.Volume = 10;                  // 0 to 15
if (!CX16.Pcm.IsPlaying) CX16.Pcm.Stop();
```

The second argument is the rate, the number of samples in a second. A higher one sounds better and
needs more memory: at 8000, one second of 8-bit sound is 8,000 bytes. `Play` returns at once, and the
sound goes on by itself while your program does something else.

- **The samples must be signed.** A WAV file with 8 bits has unsigned ones, so flip the top bit of each
  byte (`b ^ 0x80`). In 16-bit sound the low byte comes first, and in stereo the left sample comes
  before the right.
- **The rate** can be 191 to 48,828, in steps of 381. For example, 8000 really plays at 8011.
- **Long sounds** don't fit in the program's 38 KB. Load them from a file into the [banked
  RAM](use-banked-ram-on-the-x16.html#keep-data-in-the-x16s-banked-ram), a piece at a time, and use `PlayBanked`. Don't change those
  bytes while they play. Playing straight from a file isn't possible.

#### Why a sound can have gaps

The chip has a buffer of 4 KB. When only 1 KB is left in it, the chip interrupts the program, and a
routine of the library fills it up again. If that routine comes too late, you hear a gap. Interrupts
are off while a file is loaded and during some drawing with [VERA
FX](draw-faster-on-the-x16.html#vera-fx).

How late is too late depends on the rate. The last 1 KB lasts an eighth of a second at 8000 Hz with 8
bits and one channel, but only 5 ms at 48,828 Hz with 16 bits in stereo. Filling the buffer also takes
processor time, and this was measured:

| Rate | Format | Processor time |
|---|---|---|
| 8000 Hz | 8 bits, mono | 2% |
| 16000 Hz | 8 bits, mono | 4% |
| 22050 Hz | 16 bits, mono | 10% |
| 48828 Hz | 16 bits, stereo | 46% |

The library connects its routine to the interrupt of the X16's system (the vector at $0314) at the
first `Play`, and removes it when the program ends.

<a id="hearing-and-recording-it"></a>

### Hear it, and record it

The emulator makes sound only when it has a window. To record what it plays, start it with `-wav` and
the name of a file. `CX16.StartRecording()` lets your program start that recording at the right moment.
It uses one of the emulator's debug registers, $9FB6, and does nothing on a real X16.

Silence your voices and notes before the program ends, or they go on playing in BASIC: [Before the
program ends](build-for-cx16.html#before-the-program-ends).

The complete examples are
[`samples/SoundDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/SoundDemo.cs) and
[`samples/PcmDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/PcmDemo.cs).

## Use the clock, random numbers and fibers on the X16

The Commander X16 has a clock that knows the date, and a source of random bits. This part shows how to
read them, and what to know about timers and fibers there.

<a id="date-time-and-random-numbers"></a>

### The date and the time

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

### Measure how long something takes

`Clock.Monotonic` never goes back, also when somebody sets the date. It gives nanoseconds, as on every
target, but here the value changes only sixty times a second. So it goes up in steps of about 17
milliseconds and can't measure anything shorter. `CX16.Ticks` is the plain number of sixtieths of a second
since the machine was switched on.

`Clock.Monotonic` doesn't start at 0. Its start is a random moment within the first second. The
difference between two readings isn't affected.

### Random numbers

`SeededRandom` makes random numbers from a **seed**, a number to start from. The same seed gives the
same numbers, so each run of the program needs a new one. `CX16.Entropy` gives 24 random bits from the
machine:

```csharp no-sample
var random = new SeededRandom((ulong)CX16.Entropy);
```

`SeededRandom.FromClock()` works too. It gives other numbers in every run, even on a machine whose
clock was never set, because of the random start of `Clock.Monotonic`.

### Fibers and timers

A [fiber](../../reference/glossary.html#fiber) is a function that takes turns with others on one thread.
Fibers, channels and timers work as they do on the C64
([Fibers on a Commodore 64](../../guides/concurrency/use-fibers.html#fibers-on-a-commodore-64)), and fibers may
run code that is in [banks](use-banked-ram-on-the-x16.html#fit-a-large-program-on-the-x16).

The thing to plan is memory. Each fiber takes 2 KB of the heap for its stack, unless you give `Spawn`
another size. The smallest is 512 bytes, and that is enough for very little code. So a program with
fibers usually has to [ask for more heap](use-banked-ram-on-the-x16.html#more-heap).

When the emulator runs without a window, its clock stands still. There the time that a program sleeps
is added to the clock, so that programs with timers can still be tested.

See also: [Build for the Commander X16](build-for-cx16.html), [Work with dates and
times](../../guides/system/work-with-dates-and-times.html) and [Use random
numbers](../../guides/system/use-random-numbers.html).
