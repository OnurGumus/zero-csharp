---
title: Use scratch memory in F#
index: 4
---

# Use scratch memory in F#

Many calculations need some memory only while they run: a copy of an array to sort, or a list to collect
matches in. In .NET you make an array and forget about it. In a
[zero program](../../concepts/glossary.html#zero-mode) nothing frees that array, so a function that is
called often makes the program grow.

`Arena.Scratch` gives your function memory for the length of one call. When the function returns, the memory is
free and the next call uses it again. The F# compiler checks that nothing from it gets out.

This page shows the F# forms. [Use scratch memory](../memory/use-scratch-memory.html) goes further, with
examples in both languages.

<a id="temporary-memory-f-checks"></a>

## Find a median without changing the array

To find the median of some scores you sort them and take the middle one. Sorting changes the array, and
you want to keep the order of the scores, so you sort a copy. The copy goes into scratch memory:

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let medianOf =
    ScratchFuncIn<ReadOnlySpan<int>, int>(fun scratch input ->
        let copy = scratch.AllocSpan<int>(input.Length)
        input.CopyTo(copy)
        copy.Sort()
        copy[copy.Length / 2])

let scores = [| 5; 3; 8; 1; 9 |]
let median = Arena.Scratch(ReadOnlySpan<int>(scores), medianOf)
printfn "median %d, first score still %d" median scores[0]
```

```text
median 5, first score still 5
```

A **span** is a view of items that something else owns. `ReadOnlySpan<int>(scores)` is a view of the array, so
passing it copies nothing. Reading the program from the top:

- **`medianOf`** is the function that does the work. `ScratchFuncIn<ReadOnlySpan<int>, int>` is its type: it
  takes a `ReadOnlySpan<int>` and returns an `int`.
- **`scratch`** is where the function gets memory. `scratch.AllocSpan<int>(5)` gives room for five numbers, as a
  `Span<int>`, which you use like an array.
- **`input`** is the view of the scores.
- **`Arena.Scratch(input, medianOf)`** calls the function, returns its result and frees the memory of `copy`.

```text
 during the call                       after the call
 scratch:  [ 1 3 5 8 9 | free ... ]    scratch:  [ free ...            ]
 scores:   5 3 8 1 9                   scores:   5 3 8 1 9
                                       median:   5
```

A thousand calls to a function like this leave 0 bytes in memory.

## Make the function once

Notice that `medianOf` is a value at the top level of the program. It is made once, when the program starts. You
can also write the lambda directly in the call, and F# then finds its type by itself:

```fsharp no-sample no-check reason="a fragment of the next example"
let length = Arena.Scratch(fun scratch -> scratch.AllocSpan<int>(8).Length)
```

That is shorter, but it makes a new function object of 48 bytes for every call, and more if the lambda uses a
variable from outside. Nothing frees those objects. For a call or two it doesn't matter. In a loop, make the
function once, and give it the data as its input.

## What the compiler refuses

The memory is reused after the call, so a view of it must not survive. Spans have rules in F# that prevent this: a
closure can't capture one, and a record, a ref cell or a module-level value can't hold one. For example, here the
function tries to put its span in a variable outside:

```fsharp no-sample no-check reason="must not compile"
let leak () =
    let mutable outer = Span<int>.Empty
    Arena.Scratch(ScratchAction(fun scratch ->
        outer <- scratch.AllocSpan<int>(4)))
    outer.Length
```

It gives error FS0406, because a function can't capture the span variable `outer`. Returning the span as
the result gives error FS0412. In both cases, return a number, or write the result into memory you own, as
the next section does.

## Get more than one number back

### Fill an array of yours

Pass a `Span<int>` of your own array as the input. The function gets a copy of the span, and the copy looks at the
same items, so what it writes is in your array afterwards. Use `ScratchActionIn` for a function that returns
nothing:

<!-- sample: sdk/test/fixtures/fsmemory/Program.fs scratch-fill -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// A span of yours that the callback fills: it gets a copy of the span,
// which points at the same items.
let squaresInto =
    ScratchActionIn<Span<int>>(fun scratch output ->
        let work = scratch.List<int>()
        for i in 1 .. output.Length do
            work.Add(i * i)
        work.AsSpan().CopyTo(output))

let squares: int[] = Array.zeroCreate 4
Arena.Scratch(Span<int>(squares), squaresInto)
printfn "squares %d %d %d %d" squares[0] squares[1] squares[2] squares[3]
```

```text
squares 1 4 9 16
```

`scratch.List<int>()` is a list that grows, in scratch memory. There is a text and a dictionary too
([Scratch collections](../memory/use-scratch-memory.html#lists-text-and-dictionaries)).

### Fill a struct of yours

For several results of different kinds, pass a struct by reference, with `&`. The function changes its
fields. Here the type `ScratchAction<Stats>` has to be written out:

<!-- sample: sdk/test/fixtures/fsmemory/Program.fs scratch-state -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// Several results come back through a state passed by reference. It can't
// be a ref struct (ZERO006), so what goes in with it is an array.
[<Struct>]
type Stats =
    { Values: int[]
      mutable Sum: int
      mutable Largest: int }

let statsOf =
    ScratchAction<Stats>(fun scratch st ->
        let sorted = scratch.AllocSpan<int>(st.Values.Length)
        Span<int>(st.Values).CopyTo(sorted)
        sorted.Sort()
        for v in sorted do
            st.Sum <- st.Sum + v
        st.Largest <- sorted[sorted.Length - 1])

let mutable stats = { Values = values; Sum = 0; Largest = 0 }
Arena.Scratch(&stats, statsOf)
printfn "sum %d, largest %d" stats.Sum stats.Largest
```

For the scores 5, 3, 8, 1 and 9 it prints:

```text
sum 26, largest 9
```

The struct can hold numbers, strings and arrays, but no span. If it is a span, or a type marked
`[<IsByRefLike>]`, the function could store scratch memory in it, and F# doesn't check that. (C# does, with its
keyword `scoped`.) So the build refuses it:

```text
error ZERO006: An Arena.Scratch callback (...) has a ref struct, Span, as its
state. F# doesn't check what the callback stores in it, so a span from the scope
could outlive the callback. Pass it by value instead, Arena.Scratch(input,
ScratchFuncIn<...>(fun scratch input -> ...)): the callback then gets a copy. Or
use a state that isn't a ref struct.
```

"Ref struct" is the C# name for such a type. The fix is in the message: pass the span as the input, without `&`,
as in the examples above.

## Which type to use

| Your function | Type |
|---|---|
| takes an input, returns a result | `ScratchFuncIn<'Input, 'Result>` |
| takes an input, returns nothing | `ScratchActionIn<'Input>` |
| changes a struct passed with `&` | `ScratchAction<'State>` |
| changes a struct passed with `&`, returns a result | `ScratchFunc<'State, 'Result>` |
| takes no data, returns a result | `ScratchFunc<'Result>` |
| takes no data, returns nothing | `ScratchAction` |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples come from `sdk/test/fixtures/fsmemory`, which also measures the thousand calls.
`sdk/test/fixtures/fs-must-not-compile/` has one program for each way out of a scratch function, and the tests
check that the build refuses each.
