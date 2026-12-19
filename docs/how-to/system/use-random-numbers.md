---
title: Use random numbers
index: 7
---

# Use random numbers

A six-sided die never rolls a six. Before blaming the generator, check
the upper bound. `Next(1, 6)` stops just before 6, so the only possible
answers are 1 through 5. To include 6, ask for the range ending at 7.

```csharp no-sample
int roll = Random.Shared.Next(1, 7);   // 1 to 6
```

`Next(min, max)` excludes `max`, as in .NET, and every number in the range is equally likely.
`NextDouble`, `NextSingle`, `NextInt64`, `NextBytes` and `Shuffle` work as .NET's do.

## Which one to use

| You want | Use |
|---|---|
| random numbers, anywhere in the program | `Random.Shared` |
| a generator of your own | `new Random()` |
| the same numbers on every run, the ones .NET gives for that seed | `new Random(seed)`, with an `int` seed |
| the same numbers on every run, without allocating | `new SeededRandom(seed)`, with a `ulong` seed |
| keys, tokens or passwords | [`RandomNumberGenerator`](../network/use-cryptography.html#random-bytes) |

`Random.Shared` is safe to call from several threads.

`Random` is a class, so two things follow:

- **Assigning it shares it.** A second variable is the same generator, not a copy.
- **Each `new Random()` allocates.** Make one and keep it. Like any object, one made inside
  an [object scope](../../concepts/glossary.html#object-scope) is freed when the scope ends.

`new Random()` picks its own starting point from the clock and a counter, so two generators
made in the same instant still differ. On a board with no running clock, two boots can
produce the same sequence.

## Roll dice

A player reports that the game breaks after a particular run of rolls.
To replay it, save the starting number (the *seed*) and make the same calls
in the same order. An extra roll in the middle changes which result comes next.
`SeededRandom` gives them: for a given seed its numbers are the same on every target, from a
Commodore 64 to a Mac. It is a struct, so making one allocates nothing. The generator behind
it is xoshiro256**.

<!-- sample: samples/Dice.cs dice -->
```csharp
var random = new SeededRandom(42);
Console.Write("Ten rolls:");
for (int i = 0; i < 10; i++)
    Console.Write($" {random.Next(1, 7)}");
Console.WriteLine();

// How often each face comes up in 60,000 rolls: about 10,000 each.
Span<int> counts = stackalloc int[7];
var dice = new SeededRandom(7);
for (int i = 0; i < 60_000; i++)
    counts[dice.Next(1, 7)]++;
for (int face = 1; face <= 6; face++)
    Console.WriteLine($"{face}: {counts[face]}");

Span<int> cards = stackalloc int[10];
for (int i = 0; i < cards.Length; i++)
    cards[i] = i + 1;
var shuffler = new SeededRandom(3);
shuffler.Shuffle(cards);
Console.Write("Shuffled:");
foreach (int card in cards)
    Console.Write($" {card}");
Console.WriteLine();
```

```text
Ten rolls: 1 3 5 6 6 5 5 6 5 4
1: 10094
2: 10190
3: 9784
4: 9876
5: 9953
6: 10103
Shuffled: 10 5 9 1 8 3 4 2 6 7
```

## Pass a `SeededRandom` to a method

Because `SeededRandom` is a struct, copying it copies its position in the sequence. The copy
and the original then give the same numbers. That is useful for replaying what comes next,
and a surprise when a method was meant to advance the caller's generator. For that, pass it
by `ref`:

```csharp no-sample
static int Roll(ref SeededRandom random) => random.Next(1, 7);
```

`default(SeededRandom)` is a generator with seed zero.

<a id="port-an-existing-seed"></a>

## Coming from an earlier SDK

Earlier versions of the SDK had their own `Random`, whose `new Random(42)` gave the sequence
that `SeededRandom` gives now. If a program relied on those numbers, change it to
`new SeededRandom(42)`. `new Random(42)` now follows .NET's sequence for that seed, and
`default(Random)` is `null`, as for any class.

See the [Random](../../reference/random.html) and
[SeededRandom](../../reference/seeded-random.html) references.
