---
title: Free memory in F#
index: 3
---

# Free memory in F#

F# makes many small objects. In .NET you rarely think about them, because the garbage collector frees
the ones you stop using. A [zero program](../../concepts/glossary.html#zero-mode) has no garbage
collector, so every object stays in memory until the program ends.

For a program that does its work and exits, that is fine, and you can stop reading here. A game, a server
or any other program that repeats something for a long time is different, because each round leaves its
objects behind. This page shows how to see the growth, and how to stop it with one builder,
`arena { ... }`.

<a id="watch-the-memory"></a>

## See the memory grow

This program runs the same calculation a thousand times. Each round makes a list, doubles the numbers,
drops some of them and adds up the rest. `GC.GetTotalAllocatedBytes()` counts the bytes allocated so far,
so the difference is what the loop left in memory:

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let sumOfRound (n: int) =
    let evens =
        [ 1 .. 100 ]
        |> List.map (fun x -> x * 2)
        |> List.filter (fun x -> x % 3 <> 0)
    List.sum evens + n

let before = GC.GetTotalAllocatedBytes()
let mutable total = 0
for n in 1 .. 1000 do
    total <- total + sumOfRound n
let kept = GC.GetTotalAllocatedBytes() - before
printfn "total %d, still in memory: %d bytes" total kept
```

On a Mac with Apple Silicon it prints:

```text
total 7234500, still in memory: 8616056 bytes
```

That is about 8.6 KB for each round. Nobody needs the lists after `List.sum`, but nothing frees them. A
game that did this 60 times a second would grow by about 30 MB every minute.

It helps to know which F# code makes objects:

```text
 F# code                  what it makes                 how long it stays
 [ 1; 2; 3 ]              three list cells              until the program ends
 fun x -> x + n           a closure object              until the program ends
 Some 5, (a, b)           an option, a tuple            until the program ends
 seq { ... }, Map.add     an enumerator, map nodes      until the program ends
 sprintf "%d" n, a + b    a string                      until the program ends
 [<Struct>] record/union  no object                     as long as its owner
```

The last line is the exception. A `[<Struct>]` record, union or tuple is a value, like an `int`. It is
stored directly in the variable, array or object that holds it, so there is nothing to free.

<a id="free-f-values-with-an-arena-scope"></a>

## Free a round's memory with `arena`

An [arena](../../concepts/glossary.html#arena) is a block of memory that you can empty in one step. The
idea is to put everything one round makes into an arena, and to empty it when the round ends. Then the
next round uses the same memory again.

F# has a builder for this. You make the arena once, and write the round between `arena frame {` and `}`:

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let frame = Arena.Create(4096un, "frame")

[<Safety "a round returns an int, and keeps nothing it made">]
let sumOfRound (n: int) =
    arena frame {
        let evens =
            [ 1 .. 100 ]
            |> List.map (fun x -> x * 2)
            |> List.filter (fun x -> x % 3 <> 0)
        return List.sum evens + n
    }

let before = GC.GetTotalAllocatedBytes()
let mutable total = 0
for n in 1 .. 1000 do
    total <- total + sumOfRound n
let kept = GC.GetTotalAllocatedBytes() - before
printfn "total %d, still in memory: %d bytes" total kept
```

```text
total 7234500, still in memory: 56 bytes
```

The total is the same, and the 8.6 MB are gone. The 56 bytes that remain are made once, in the first
round. With 5,000 rounds the number is still 56.

The changed lines do this:

- **`Arena.Create(4096un, "frame")`** makes the arena. It starts with a block of 4,096 bytes and gets more
  when it needs them. The name appears in error messages.
- **`arena frame { ... }`** changes where new objects go. Until the closing brace, every list cell, closure
  and string that this code makes is placed in `frame`, also those that `List.map` makes inside itself.
  You don't change the code that makes them.
- **`return`** copies the result out, and then the builder frees everything the block put in the arena.
- **`[<Safety "...">]`** says why the block is correct. The next two sections explain what could be wrong
  with it.

```text
 sumOfRound 5
   arena frame {         new objects go to frame from here
     [ 1 .. 100 ]        list cells and closures are placed in frame
     return sum + n      the int is copied out
   }                     what the block put in frame is freed
```

## What you can return

The block's memory is gone after the closing brace, so the result must not point into it. `return`
therefore accepts only two kinds of value:

- a number, a `bool`, a `char`, an enum, or a struct made of those, which is copied;
- a string, which the builder copies out of the arena before it frees it.

This function builds a text from many small strings and keeps only the finished one:

<!-- sample: sdk/test/fixtures/fsmemory/Program.fs arena-builder -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// The same round with arena { }: it opens the scope and frees it at the end,
// and the compiler lets out only what can't point into the arena.
[<Safety "a round returns an int, and keeps nothing it made">]
let roundIn (n: int) =
    arena frame {
        let evens =
            [ 1 .. 100 ]
            |> List.map (fun x -> x * 2)
            |> List.filter (fun x -> x % 3 <> 0)
        return List.sum evens + n
    }

// A string made inside is copied out as the scope ends.
[<Safety "only the joined string leaves, copied out">]
let describe (n: int) =
    arena frame {
        let parts = [ for i in 1 .. n -> string i ]
        return String.concat "-" parts
    }
```

`describe 3` gives `1-2-3`. The list `parts` and its strings are freed.

If you return a list, a record or a closure, the program doesn't compile. Returning `[ 1 .. n ]` gives
error FS0041, `No overloads match for method 'Return'`.

## What the compiler can't check

There is a second way for an object to leave the block, and the F# compiler doesn't see it: you can store
the object in something that lives longer. This function returns a harmless `int`, but it also keeps the
list in a variable outside:

```fsharp no-sample no-check reason="wrong on purpose; run with the SDK by hand"
let mutable last: int list = []

let sumOfRound (n: int) =
    arena frame {
        let xs = [ 1 .. n ]
        last <- xs // wrong: xs is freed at the closing brace
        return List.sum xs
    }
```

Afterwards `last` points at memory that the next round fills with something else. The same can happen
with a ref cell, a mutable field or a collection from outside the block.

This is why the function that uses `arena` needs `[<Safety "...">]`. Without it the build shows warning
ZERO007. The reason you write there should answer one question: does anything made in the block stay
reachable from outside? [Mark unsafe calls in F#](fsharp-safety.html) has the details.

Two checks help you find such a mistake. For this example the build shows warning ZERO025, because the
function fills a static, here the module-level `last`. And when you run a Debug build, the end of each
block looks for module-level values that point into the memory it is about to free. When it finds one, it
stops the program:

```text
Arena "frame":
Arena.Restore: a static field points at an object it is about to free: ...
```

This second check is on by itself in Debug builds for a desktop. To have it in another build while you test, put
`Arena.DebugChecks <- true` at the start of the program.
[Catch arena mistakes](../memory/catch-arena-mistakes.html) describes this and the other checks.

Write `arena frame { ... }` in one piece. If you store `arena frame` in a value and use that value twice,
the program stops, because the block opens at the moment `arena frame` is evaluated.

## Choose another way when it fits better

`arena` is the right first choice for F# lists, closures and strings. The library has other ways to give
memory a lifetime, which C# uses too:

| When | Use |
|---|---|
| The data is one list, table or text that you fill yourself, and it lives for a level, a request or a file | An arena with the library's `ArenaList`, `Dict` and `StrBuilder` in it ([Memory without a GC](../../concepts/memory.html#arenas-free-by-lifetime)) |
| You need a few numbers or characters for one calculation, such as a copy to sort | [Scratch memory](fsharp-scratch-memory.html) |
| The work waits, in `async` or an agent | `Async.InArena` or `StartScoped` ([Keep an agent's memory from growing](fsharp-long-running-agents.html)) |
| The work waits, in a `task` loop | A temporary async handler ([in a task loop](fsharp-async-and-agents.html#reuse-a-request-handler-in-a-task-loop)) |
| You want the block without the builder | `use _ = frame.OpenObjectScope()` does the same until the end of the function, but it copies nothing out ([Mark unsafe calls](fsharp-safety.html) shows one) |

### Temporary scopes

You may have seen `temporary { ... }` or `use scope = Temporary.Open()` on
[another page](../memory/temporary-scopes.html). They free memory in the same way, and need neither an
arena nor `[<Safety>]`, because the build itself proves that nothing leaves the block.

The price is that the block may contain only code the build can prove. An `if` and a `while` loop are fine, but
an F# list, `List.map` or `sprintf` inside such a block stops the build. (SDK 0.27.0 refuses an `if` and a loop too.) The list `[ 1 .. 100 ]` in our example
gives:

```text
error ZERO036: Program.sumOfRound IL_0014: cannot verify temporary scope
through OperatorIntrinsics.RangeInt32. Move it outside the scope or use an
explicit arena.
```

Use a temporary scope for code that fills a `ResizeArray` or an array and returns a number, and
`arena` for everything else. The builder `temporary { ... }` copies a returned string for you, and
`Temporary.Open()` doesn't. With optimization off, use the
[`use` form](../memory/temporary-scopes.html#f-with-optimization-off): the compiler can put the body of the
builder in a closure made before the block opens, and the build refuses that with ZERO036 too.

<a id="what-printf-leaves-behind"></a>

## Print in a loop that never ends

Formatting text needs memory for the values, the pieces and the finished line. The library's printf takes
that memory from an arena of its own and frees it before it returns. What stays is the small object the F#
compiler makes at the place where you call printf:

```text
 printfn "%d + %d" a b
   your call         a format object and closures     about 100 bytes, stay
   inside printfn    values, digits, the line         freed on return
```

How much stays depends on the number of values in the format:

| Values in the format | Stays in memory after each call |
|---|---|
| none | 40 bytes |
| up to three | about 100 bytes |
| four | about 200 bytes |
| eight | about 600 bytes |

A thousand lines cost about 100 KB, so for most programs you can ignore this. In a loop that prints for
hours, print with `Console.Write` or `Out.Write`, piece by piece, which leave nothing behind.

`sprintf` returns a string, and that string stays in memory like any other.

A value printed with `%O`, `%s` or a `{x}` hole has a `ToString` of its own. That is your code, so what it
makes is not freed by printf.

### A string you keep for a while

To keep a formatted string for some time and free it later, make it in an arena of yours with
`Arena.Sprintf`. It takes the same formats as `sprintf`:

<!-- sample: sdk/test/fixtures/fsprintf-scope/Program.fs arena-sprintf -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// A string to keep: made in an arena of yours, which frees it with the
// rest of what it holds, rather than on the heap for good.
let keep = Arena.Create(4096un)
let s = keep.Sprintf "%d + %d = %d" 2 3 5
printfn "%s (%d characters, in the arena)" s s.Length
```

```text
2 + 3 = 5 (9 characters, in the arena)
```

The string is freed together with everything else in `keep`, when you reset or destroy that arena. In C#
the same thing is written `Str.Format(arena, $"...")`, which F# can't call.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples come from the SDK test projects `fsmemory` and `fsprintf-scope` in `sdk/test/fixtures/`. The
first also measures a thousand rounds with `arena { }` and with `OpenObjectScope`, and expects 0 bytes left.
