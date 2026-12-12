---
title: Use random numbers
index: 7
---

# Use random numbers

Use `Random.Shared.Next(1, 7)` for a die roll. The shared generator is safe to call from
several threads. Use `new Random()` for a separate stream. Both are in `System`.

| When you need | Use |
|---|---|
| A stream shared by workers | `Random.Shared` |
| A fresh stream | `new Random()` |
| A repeatable .NET sequence | `new Random(intSeed)` |
| The original zero-mode xoshiro256** sequence without an allocation | `new SeededRandom(ulongSeed)` |

`Random` is a class. Assigning it to a second variable shares the stream. Keep one instance
for repeated use. As with other objects, an instance allocated in an arena belongs to that arena.

The default constructor uses a clock-based starting seed and a counter, so even calls on the
same clock tick get distinct seeds. On a board without a running clock, two boots can still
produce the same sequence. `Random.FromClock()` remains available in zero mode.

## Roll dice

The original rolls in `samples/Dice.cs` use `SeededRandom`. For a given seed they are the same
on every target.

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

`Next(min, max)` excludes `max`, as in .NET, and every number in the range is equally likely.
`NextDouble`, `NextSingle`, `NextInt64`, `NextBytes` and `Shuffle` work as .NET's do.

For keys, tokens and passwords use
[`RandomNumberGenerator`](../network/use-cryptography.html#random-bytes).

## Port an existing seed

If you relied on the old `new Random(42)` sequence, change it to `new SeededRandom(42)`.
An integer literal now selects the signed `Random(int)` constructor, which follows .NET's
sequence. `samples/RandomApi.cs` checks it against .NET. Zero mode also keeps the
`Random(ulong)` overload for callers that want the xoshiro sequence in a class.

`SeededRandom` is a mutable struct. Copy it to replay the next numbers or pass it by
reference to advance the original stream.

```csharp no-sample
static int Roll(ref SeededRandom random) => random.Next(1, 7);
```

`default(SeededRandom)` starts at seed zero. `default(Random)` is now null.

See the [Random](../../reference/random.html) and
[SeededRandom](../../reference/seeded-random.html) references.
