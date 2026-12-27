---
title: Use random numbers
index: 8
---

# Use random numbers

Use `Random.Shared` to roll a die, pick a card or shuffle a list. When you need the same "random"
numbers again, for example to replay a game that failed, use `SeededRandom`. This page shows both,
and says which one to use for passwords and keys (neither).

## Get a random number

This line rolls a six-sided die:

```csharp no-sample
int roll = Random.Shared.Next(1, 7);   // 1, 2, 3, 4, 5 or 6
```

The second number is 7, because `Next(min, max)` never returns `max`. This is the same rule as in
.NET. If you write `Next(1, 6)`, you never see a 6. Every number in the range is equally likely.

`Random.Shared` is one generator that the whole program shares. You don't create it, and several
threads can use it at the same time. Its other methods work as they do in .NET:

```csharp no-sample
string[] names = { "Ann", "Bo", "Cem" };

// From 0 up to, but not including, 1:
double part = Random.Shared.NextDouble();
// One of the names:
string winner = names[Random.Shared.Next(names.Length)];
// The same names in a new order:
Random.Shared.Shuffle(names);
```

`NextSingle`, `NextInt64` and `NextBytes` are there too.

<a id="roll-dice"></a>

## Get the same numbers on every run

Suppose a player reports that your game breaks after a certain series of rolls. To find the bug you
want the same rolls again. A **seed** makes that possible: it is a starting number, and a generator
that starts from the same seed gives the same numbers in the same order.

`SeededRandom` is a generator that you make from a seed. This program rolls a die ten times,
counts how often each side comes up in 60,000 rolls, and shuffles ten cards:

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

It prints exactly this, every time you run it:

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

The output is the same on every machine too, from a Commodore 64 to a Mac. (`stackalloc int[7]` in
the example makes a small array that disappears by itself when the method returns.)

To replay a game, save its seed and then make **the same calls in the same order**. One extra roll
in the middle takes a number out of the series, so everything after it changes.

## Let a method use your generator

`SeededRandom` is a struct, so a method that takes it as an ordinary parameter gets a copy. The copy
rolls the die, and your own generator doesn't move. You then get the same number again:

```csharp no-sample
var game = new SeededRandom(42);
RollCopy(game);                          // gives 1
Console.WriteLine(game.Next(1, 7));      // prints 1 again

static int RollCopy(SeededRandom random) => random.Next(1, 7);
```

To let the method move your generator forward, pass it by `ref`:

```csharp no-sample
var game = new SeededRandom(42);
Roll(ref game);                          // gives 1
Console.WriteLine(game.Next(1, 7));      // prints 3, the next number

static int Roll(ref SeededRandom random) => random.Next(1, 7);
```

A copy is useful when you want it: it lets you look at the numbers that are coming without using
them up.

## Choose a generator

| You want | Use |
|---|---|
| random numbers, anywhere in the program | `Random.Shared` |
| a generator of your own | `new Random()` |
| the same numbers on every run, on every machine, without creating an object | `new SeededRandom(seed)`, with a `ulong` seed |
| the numbers that .NET gives for a seed | `new Random(seed)`, with an `int` seed |
| keys, tokens or passwords | [`RandomNumberGenerator`](../network/use-cryptography.html#random-bytes) |

Don't use `Random` or `SeededRandom` for anything secret. Someone who sees a few of their numbers
can work out the rest.

`SeededRandom` and `Random` give different numbers for the same seed. Pick one and stay with it if
you save seeds.

`Random` is a class, and that has two effects:

- If you assign it to a second variable, both variables use the same generator.
- Each `new Random()` creates an object. A native Zero program has no garbage collector, so the
  object normally stays in memory until the program ends. Create one generator and keep it, instead
  of making a new one for each roll.

This is how a program keeps one generator for all its rolls:

```csharp no-sample
static class Dice
{
    // Made once, used by every roll.
    static readonly Random s_random = new Random(42);

    public static int Roll() => s_random.Next(1, 7);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
// Made once, used by every roll.
let random = Random(42)

let roll () = random.Next(1, 7)
```

100 calls of `Roll` left 0 bytes behind. With `new Random(42)` inside `Roll`, each call left 316 bytes, and every roll would
be the same number. A `new Random()` without a seed takes 72 bytes (SDK 0.27.0, on a Mac). `Random.Shared` and
`SeededRandom` create nothing.

`s_random` is for one thread. If several threads roll, use `Random.Shared`.

## Details

- `new Random()` chooses its own starting point from the clock and a counter, so two generators
  made at the same moment still give different numbers. A board that has no running clock can give
  the same numbers each time it starts.
- `default(SeededRandom)` works, and is a generator with seed 0.
- `SeededRandom` uses the xoshiro256** algorithm.

<a id="port-an-existing-seed"></a>

### Coming from an earlier SDK

Earlier versions of the SDK had a `Random` of their own. There, `new Random(42)` gave the numbers
that `new SeededRandom(42)` gives now. If your program depends on those numbers, change it to
`new SeededRandom(42)`. Today `new Random(42)` gives .NET's numbers for that seed, and
`default(Random)` is `null`, as for any class.

See also the [`Random`](../../reference/library/random.html) and
[`SeededRandom`](../../reference/library/seeded-random.html) references.
