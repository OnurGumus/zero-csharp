---
title: Write F# for the Commodore 64
index: 8
---

# Write F# for the Commodore 64

The Commodore 64 is a home computer from 1982, with an 8-bit processor and 64 KB of memory. F# programs build for it, with
unions, pattern matching and closures. You run them in an emulator on your PC, or on a real machine.

Add one property to the build of an F# project:

```bash
dotnet build -c Release -p:ZeroTarget=c64
```

[Build for the Commodore 64](../platforms/c64/build-for-c64.html) shows what to install first, how to start the emulator, and how to
use the screen and the keyboard, with F# next to the C#. This page is about the one thing that is special for F#:
keeping the program small.

## Why size matters

A C64 program has about 50 KB for its code, its data and everything it allocates. As a comparison, the
[paddle-and-ball game](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Paddles.fs) in the samples is 38 KB in
F#, 2 KB more than the same game in C#. So a real game fits, but there is no room to waste.

Two kinds of cost count. **Code**: when you call a library function, that function and everything it uses becomes part of the
program. **Memory while it runs**: nothing frees objects for you, so even small objects fill the memory
quickly when the program makes some in every frame.

## Use struct unions for things that happen often

An ordinary union case with fields is an object. If each frame of a game returns one, each frame uses memory. Mark the union
`[<Struct>]`, and it is a value, like an `int`, and allocates nothing. The game describes what happened in a frame this way:

<!-- sample: samples/Paddles.fs unions -->
```fsharp no-check reason="part of a C64 program: the SDK tests build it"
// Who moves a paddle, and how fast.
[<Struct>]
type Controller =
    | Human of humanSpeed: int
    | Computer of computerSpeed: int

// What a frame of play led to. A struct union keeps its case and fields in
// the value itself, so the 50 outcomes a second are never allocated (zero
// mode never frees memory). C# had to write this one out by hand.
[<Struct>]
type Outcome =
    | InPlay
    | HitWall
    | HitPaddle of paddle: Side
    | Scored of by: Side
```

An active pattern that may or may not match normally returns an `option`, which is an object too. Mark it
`[<return: Struct>]` and return `ValueSome` or `ValueNone`, and matching allocates nothing. With both, the game allocates
nothing while it plays.

## What costs more than it looks

These are the things that surprised us, with what to write instead:

| F# | What it costs on the C64 | Write instead |
|---|---|---|
| A lambda for a library function, such as `String.iteri (fun i c -> ...)` | A closure class. On the game's title screen alone that was 2 KB | A `for` loop, which costs nothing extra |
| `string`, `+` with numbers, and `printf` | The code that formats numbers | `Out.Write`, piece by piece |
| Sorting | About 6 KB of code for numbers, and 11 KB when `compare` has to order tuples or records. It needs a second array, and `sort` and `sortWith` copy their input too. All of these stay in memory | `Array.sortInPlaceWith`, which saves the copy |
| An array comprehension, which builds an array with `for` inside its brackets | About 2 KB of code. The array grows as it is filled, and every smaller one stays in memory, together up to four times the result | `Array.zeroCreate` and a `for` loop |
| A list comprehension | About 5 KB of code, and a list cell for each item | The same |
| A function inside another one that uses its values | A closure object each time the outer function runs | A function at the top level, with the values as parameters |
| `let mutable` at the top level of a module | Code that sets it up at the start, and a check at every read that this has happened. For two such values in the C64 language model sample that was 2.8 KB and 7% of the speed | A `[<DefaultValue>] static val mutable` field in a type. It starts at zero and needs no setup |

These rules are for code that runs on a C64. On a PC, write the version that is easiest to read.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The game is `samples/Paddles.fs`. The language model that measured `let mutable` is `samples/C64Llm`.
