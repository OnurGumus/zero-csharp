---
title: Use random numbers
index: 7
---

# Use random numbers

A game rolls dice, a test shuffles its input, a simulation draws a thousand samples. In .NET that
is `new Random()` or `Random.Shared`. Here it is `lib/Random.cs`, with .NET's method names, on every
target. Two things work differently, and both are about where the numbers start:

| In .NET | Here |
|---|---|
| `new Random()` starts somewhere different each run | `new Random()` is `new Random(0)`: the same numbers every run. `Random.FromClock()` starts from the clock |
| `new Random(seed)` gives .NET's sequence for that seed | `new Random(seed)` gives the same numbers on every target, but not .NET's. The seed is a `ulong` |
| `Random.Shared`, one generator for the whole program | not here: make one, and pass it by `ref` |
| `Random` is a class: copies share one generator | `Random` is a struct: a copy goes on from the same point ([below](#pass-a-random-by-ref)) |

`samples/Dice.cs` runs the examples below.

## Roll dice

`new Random(seed)` gives the same numbers for the same seed, on every target:

<!-- sample: samples/Dice.cs dice -->
```csharp
var random = new Random(42);
Console.Write("Ten rolls:");
for (int i = 0; i < 10; i++)
    Console.Write($" {random.Next(1, 7)}");
Console.WriteLine();

// How often each face comes up in 60,000 rolls: about 10,000 each.
Span<int> counts = stackalloc int[7];
var dice = new Random(7);
for (int i = 0; i < 60_000; i++)
    counts[dice.Next(1, 7)]++;
for (int face = 1; face <= 6; face++)
    Console.WriteLine($"{face}: {counts[face]}");

Span<int> cards = stackalloc int[10];
for (int i = 0; i < cards.Length; i++)
    cards[i] = i + 1;
var shuffler = new Random(3);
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

`Next(min, max)` excludes `max`, as in .NET, and every number in the range is equally likely.
`NextDouble`, `NextSingle`, `NextInt64`, `NextBytes` and `Shuffle` work as .NET's do.

A fixed seed is what a test or a replay wants: the same run every time. For numbers that differ from
run to run, use `Random.FromClock()`, which seeds from the clock.

The generator is xoshiro256\*\*, which is fast and passes the usual statistical tests. It is not for
anything an attacker could gain from predicting: keys, tokens, passwords. For those, use
`RandomNumberGenerator` (see [Use cryptography](../network/use-cryptography.html#random-bytes)).

## Pass a Random by ref

`Random` is a struct that holds its state, unlike .NET's class. A copy carries on from the same point,
so it repeats the numbers the original gives next. Pass it with `ref`, and keep it in a field or local
that isn't `readonly`:

```csharp no-sample
static int Roll(ref Random random) => random.Next(1, 7);
```

`default(Random)` works, and gives the same numbers as `new Random(0)`.

See also: the [`Random`](../../reference/random.html) reference.
