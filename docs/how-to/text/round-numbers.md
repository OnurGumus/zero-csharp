---
title: Round numbers
index: 5
---

# Round numbers

Three people share 10 euros. Each pays 3.3333..., so you have to round. If you only want to show
`3.33`, use a format such as `{x:F2}` ([Format text](format-text.html)). It changes the text and
leaves the number alone. This page is about changing the number itself, for example because you add
up the rounded prices afterwards.

`Math.Round(x, 2)` rounds to two decimals, for `double` and `decimal`, as in .NET:

<!-- sample: samples/Decimals.cs rounding -->
```csharp
// 2.675 as a double is really 2.67499999999999982236431605997...
Check("double", Math.Round(2.675, 2) == 2.67);
// As a decimal it is exactly 2.675: a tie, to the even digit.
Check("decimal tie", Math.Round(2.675m, 2) == 2.68m);
Check("decimal tie, even", Math.Round(2.665m, 2) == 2.66m);
Check("away from zero",
    Math.Round(2.665m, 2, MidpointRounding.AwayFromZero) == 2.67m);
Check("down", decimal.Round(-2.341m, 2,
    MidpointRounding.ToNegativeInfinity) == -2.35m);
Check("to an integer", Math.Round(2.5m) == 2m
    && Math.Round(2.5m, MidpointRounding.AwayFromZero) == 3m);
```

<div class="fs-alt"></div>

<!-- sample: samples/Decimals.fs rounding -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// 2.675 as a double is really 2.67499999999999982236431605997...
check "double" (Math.Round(2.675, 2) = 2.67)
// As a decimal it is exactly 2.675: a tie, to the even digit.
check "decimal tie" (Math.Round(2.675M, 2) = 2.68M)
check "decimal tie, even" (Math.Round(2.665M, 2) = 2.66M)
check "away from zero"
    (Math.Round(2.665M, 2, MidpointRounding.AwayFromZero) = 2.67M)
check "down"
    (Decimal.Round(-2.341M, 2, MidpointRounding.ToNegativeInfinity) = -2.35M)
check "to an integer"
    (Math.Round 2.5M = 2M
     && Math.Round(2.5M, MidpointRounding.AwayFromZero) = 3M)
```

`Check("name", condition)` belongs to the sample and reports a condition that is false. All of these
are true. `2.675` alone is a `double`, and `2.675m` (`2.675M` in F#) is a `decimal`.

## Why a double and a decimal give different results

The first two lines round the same number, 2.675, and get 2.67 and 2.68.

A `double` stores binary digits, and most decimal fractions don't fit in them exactly. What it holds
for 2.675 is slightly less, 2.67499999..., so it rounds down. A `decimal` stores decimal digits. It
holds exactly 2.675, which lies in the middle between 2.67 and 2.68.

For money, use `decimal`.

## What happens in the middle

For a value exactly in the middle, `Math.Round` picks the even digit: 2.675 becomes 2.68, and 2.665
becomes 2.66. This is called banker's rounding. Over many numbers it goes up about as often as down,
so sums don't slowly grow.

At school you probably learned to always go up from the middle. For that, pass
`MidpointRounding.AwayFromZero` as the third argument. These are the possible values:

| Value | What it does |
|---|---|
| `ToEven` | in the middle, goes to the even digit; the default |
| `AwayFromZero` | in the middle, goes away from zero: 2.5 to 3, and -2.5 to -3 |
| `ToZero` | always drops the extra digits |
| `ToNegativeInfinity` | always goes down, so -2.341 becomes -2.35 |
| `ToPositiveInfinity` | always goes up |

`decimal.Round` does the same as `Math.Round` for a `decimal`.

## Convert to another number type

A cast such as `(int)3.9m` drops the decimals and gives 3. `Convert.ToInt32` rounds a `decimal`
first, with the middle going to the even number:

<!-- sample: samples/Decimals.cs conversions -->
```csharp
// A double becomes its exact value, to 28 places at most. (Not
// (decimal)1.23: the compiler converts a constant itself.)
double rate = 1.23;
Check("from double",
    (decimal)rate == 1.2299999999999999822364316060m);
Check("to double", (double)0.1m == 0.1);
Check("Convert rounds", Convert.ToInt32(2.5m) == 2
    && Convert.ToInt32(3.5m) == 4);
Check("a cast truncates", (int)3.9m == 3);
```

<div class="fs-alt"></div>

<!-- sample: samples/Decimals.fs conversions -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A double becomes its exact value, to 28 places at most.
let rate = 1.23
check "from double" (decimal rate = 1.2299999999999999822364316060M)
check "to double" (float 0.1M = 0.1)
check "Convert rounds"
    (Convert.ToInt32 2.5M = 2 && Convert.ToInt32 3.5M = 4)
check "int truncates" (int 3.9M = 3)
```

The first line shows the exact value that a `double` holds for 1.23, which isn't 1.23. A `double`
becomes a `decimal` with all its digits, up to 28 after the point. A `decimal` becomes the closest
`double`.

The rest of `decimal`'s members, such as `Clamp`, `CopySign`, `GetBits`, `IsInteger` and
`ToOACurrency`, are there too.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/Decimals.cs` checks rounding, conversions and the rest of `decimal`'s members on every
  target. `scripts/decimal-fuzz/fuzz-decimal.sh` compares them with .NET's over millions of values.
