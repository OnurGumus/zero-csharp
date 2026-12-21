---
title: Keep a value that changes for the whole run
index: 101
---

# Keep a value that changes for the whole run

Some programs have one value that lives as long as the program and changes all the time: the state of a game, a
document in an editor, or the model of a user interface. Often such a value is **immutable**. You never change
it. Each change makes a new version and forgets the old one, as F# records with `with` and C# records do.

On .NET, the garbage collector frees the old versions. In a native Zero program they all stay in memory, so
after an hour of play there are thousands of them. This page shows how to get rid of the old versions with two
arenas that take turns. An **arena** is a block of memory that you free in one step.

If you can change the value in place, for example with an ordinary `List<T>` or a class with fields that you
set, do that instead. Then there are no old versions.

## The idea

Put the value and all its new versions into an arena. Old versions pile up there, and you can't simply empty
the arena, because the newest version is in it too. So first copy the newest version into a second arena. Then
nothing in the first one is needed any more, and you can empty it:

```text
 1. changes fill the first arena
    first   | v1 | v2 | v3 | ... | v9 |        second  | empty              |

 2. copy only the newest version
    first   | v1 | v2 | v3 | ... | v9 |        second  | v9 |               |

 3. empty the first arena, and go on in the second
    first   | empty                   |        second  | v9 | v10 | ...     |
```

When the second arena is full of old versions, do the same in the other direction.

`arena.CopyOut(value)` does the copying. It copies the value and every object that the value refers to in that
arena. You don't need to write any code for your types.

## In code

The value is a `Board` with a list of cards. Playing a card makes a new board.

<div class="lang-text" data-lang="csharp">

The first method opens a block in which all new objects go into the arena you name. `s_first` and `s_second`
are the two arenas, both made with `Arena.Create(4096)`:

<!-- sample: samples/ArenaCopies.cs copy-out-into -->
```csharp
static Arena.ObjectScope Into(Arena arena)
{
    // SAFETY: each caller keeps only what it copies out before a Reset.
    unsafe { return arena.AllocateObjectsHere(); }
}
```

The second method moves a value. It copies the value into the other arena, and then empties the one it was in:

<!-- sample: samples/ArenaCopies.cs copy-out-move -->
```csharp
// The value copied out of `from` into `to`, then `from` emptied,
// old versions and all.
[return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
static T? Move<T>(ref Arena from, ref Arena to, T? value) where T : class
{
    Arena.ObjectScope objects;
    // SAFETY: what is made here is the copy, which is kept; `to`
    // isn't emptied while the caller keeps it.
    unsafe { objects = to.AllocateObjectsHere(); }
    T? copy;
    using (objects)
        copy = from.CopyOut(value);
    // SAFETY: nothing from `from` is used after the copy.
    unsafe { from.Reset(); }
    return copy;
}
```

The program calls the last piece for each change. `board.Add` returns a new board. When more than `Limit` bytes
are in use, 64 KB in this sample, the board moves and the two arenas change places:

<!-- sample: samples/ArenaCopies.cs copy-out-loop -->
```csharp
// Every change makes a new board in the live arena, s_first.
// Past the limit, the board moves to s_second, and the two
// swap: the copy's arena is the live one now.
using (Into(s_first))
    board = board.Add(i % 7);
if (s_first.Used > Limit)
{
    board = Move(ref s_first, ref s_second, board);
    (s_first, s_second) = (s_second, s_first);
    moves++;
}
```

The sample makes 20,000 changes to a board with 50 cards, which also remembers the ten boards before it for
undo. It prints:

```text
Model: 50 cards, sum 148, 10 boards of undo, undo sum 147
Memory stayed bounded: True
```

The last line means that both arenas together never used more than 128 KB. Without the move, all 20,000 boards
would still be in memory.

</div>

<div class="lang-text" data-lang="fsharp">

`play` makes a new board in the live arena. When more than 16,384 bytes are in use there, `compact` copies the
board into the spare arena, empties the live one, and lets the two change places:

<!-- sample: samples/Memory.fs copy-out -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// An immutable value makes a new version on every change and leaves the
// old one behind, which nothing frees. Two arenas take turns: changes go
// into the live one; when it has grown enough, the value is copied into
// the other one, and the live one is emptied, old versions and all.
type Board = { Cards: int list; Moves: int }

let mutable live = Arena.Create(4096un, "live")
let mutable spare = Arena.Create(4096un, "spare")
let mutable board = { Cards = []; Moves = 0 }

[<Safety "only the copy is kept past the Reset">]
let compact () =
    board <-
        use _ = spare.AllocateObjectsHere()
        live.CopyOut board
    live.Reset()
    let emptied = live
    live <- spare
    spare <- emptied

[<Safety "compact copies the board out before each Reset">]
let play (card: int) =
    board <-
        use _ = live.AllocateObjectsHere()
        { Cards = card :: List.truncate 49 board.Cards
          Moves = board.Moves + 1 }
    if live.Used > 16384un then compact ()

for i in 1 .. 20000 do
    play (i % 7)
```

The loop plays 20,000 cards. Without `compact`, all 20,000 boards would still be in memory at the end.

</div>

The calls to `AllocateObjectsHere` and `Reset` are marked
[unsafe](../../concepts/glossary.html#unsafe-and-safety-comments), because the compiler can't check that you
don't use an old version after its arena was emptied. That is what you have to make sure of: keep no other
reference to a board. After a move, the only good one is the one that `CopyOut` returned.

## Choose the limit

Each move copies the whole value once. So make the limit much larger than the value itself. Then there are many
changes between two moves, and the copying costs little for each of them. A larger limit also means that more
old versions wait in memory.

## What is copied, and what is shared

- **Shared parts stay shared.** If two boards refer to the same list of cards, `CopyOut` copies the list once,
  and both copied boards refer to that copy.
- **Objects outside the arena aren't copied.** Texts written in the program, objects on the heap and objects in
  other arenas stay where they are, and the copy refers to them.
- **Make every part of the value in the arena.** If an object on the heap refers to an object in the arena, it
  still refers to the old place after the move.

[What `CopyOut` copies](run-dotnet-code-in-an-arena.html#what-copyout-copies) has the complete list and the
messages for mistakes.

On .NET (`ZeroTarget=dotnet`), the same code runs too. `CopyOut` returns the value itself, and the garbage
collector frees the old versions.

## See also

- [Run ordinary .NET code in an arena](run-dotnet-code-in-an-arena.html): the simpler case, in which each round is
  independent.
- [Make web components](../web/make-web-components.html): a user interface that keeps its model in this way.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples come from `samples/ArenaCopies.cs` and `samples/Memory.fs`. `CopyOut` is in `lib/ArenaCopy.cs`.
