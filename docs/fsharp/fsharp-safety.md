---
title: Mark unsafe calls in F#
index: 6
---

# Mark unsafe calls in F#

You called a library function from F#, and the build now shows warning ZERO007. This page explains what the
warning asks for, and the two ways to answer it.

## What the warning means

Some functions in the library are correct only when you follow a rule that no compiler can check. For
example, `Reset` empties an [arena](../reference/glossary.html#arena), a block of memory that holds many
objects. After that call, nothing may use the objects that were in it. If something does, the program reads
memory that now holds other data.

C# calls such functions `unsafe` and makes you write an `unsafe` block around the call. F# has no such block,
so the SDK looks for these calls itself. Take this function:

```fsharp no-sample no-check reason="a zero program, built with the SDK by hand"
let frame = Arena.Create(4096un, "frame")

let endRound () =
    frame.Reset()
    printfn "round over"
```

The build succeeds, with this warning:

```text
Program.fs(3,5): warning ZERO007: Program.endRound calls Arena.Reset, which is
unsafe: the compiler can't check that it's used correctly, and C# asks for an
unsafe block around it. Read the member's safety rules, then mark the function
[<Safety "why this use is correct">], or [<RequiresUnsafe>] to make it unsafe to
call in turn.
```

You see it for an arena's `Reset`, `Restore`, `Destroy`, `OpenScope` and `OpenObjectScope`, for
`arena frame { ... }`, for `Async.InArena` and `StartScoped`, and for any `unsafe` method of a C# zero library.

<a id="say-why-an-unsafe-call-is-safe"></a>

## Say why the call is correct

First read the rule. The reference page of each type has it, for example [Arena](../reference/library/arena.html).
Then check your function against it, and write the reason above the function:

```fsharp no-sample no-check reason="a zero program, built with the SDK by hand"
[<Safety "nothing from the frame is in use between rounds">]
let endRound () =
    frame.Reset()
    printfn "round over"
```

The warning is gone. The reason is for the next person who changes this function: it says what has to stay
true. In C# code here the same sentence is a
[SAFETY comment](../memory/safety-rules.html#safety-comments).

Here is a second example. `OpenObjectScope` places every new object in the arena until the end of the
function, and then frees them. The rule is that nothing made in between may be used later. The function returns
only an `int`, so the rule holds:

<!-- sample: sdk/test/fixtures/fsunsafe/Program.fs safety -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// OpenObjectScope is unsafe: nothing made inside it may be used after it.
// [<Safety>] says why this use is correct, as a SAFETY comment does in C#.
[<Safety "the round's values are summed into an int; nothing else is kept">]
let round (n: int) =
    use _ = frame.OpenObjectScope()
    [ 1 .. n ] |> List.map (fun x -> x * 2) |> List.sum
```

The mark is a promise that you make. The build checks that it is there, and can't check that it is true.
[Catch arena mistakes](../memory/checks/catch-arena-mistakes.html) shows the checks that find a wrong promise when
the program runs.

## Pass the duty on to the caller

Sometimes a function can't know whether the call is correct. `endFrame` below empties the arena, but only its
caller knows whether something in it is still needed. Mark such a function with `[<RequiresUnsafe>]`. It then
counts as unsafe itself, and the build warns about its callers instead. The caller, `playFrame`, does know, so
it has the reason:

<!-- sample: sdk/test/fixtures/fsunsafe/Program.fs requires-unsafe -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// [<RequiresUnsafe>] passes the duty on instead: the function is unsafe to
// call, as an `unsafe` method is in C#, and its callers are the ones to mark.
[<RequiresUnsafe>]
let endFrame () = frame.Reset()

[<Safety "nothing from the frame is in use between frames">]
let playFrame (n: int) =
    let total = round n
    endFrame ()
    total
```

## Rules for the marks

- **A mark covers the whole function**, with the lambdas and inner functions in it. You can put it on a
  function, a member or a property. It doesn't work on a type or a module. On a top-level `do`, it covers the
  file's top-level code.
- **The reason can't be empty.** `[<Safety "">]` doesn't count as a mark.
- **A marked function can't be `inline`.** The compiler reports error FS3151. An inline function is copied into
  its callers, and the unsafe call would then be in a function without a mark. For the same reason the compiler
  never copies a function marked with `Safety` by itself, however small it is.
- **A small function marked `[<RequiresUnsafe>]` may be copied into its caller.** The warning for the caller then
  names the member inside, such as `Arena.Reset`, and not your function.

## Make it an error, or turn it off

The warning comes back in every build until you mark the function. If you want such a call to stop the build,
add this to the project file:

```xml
<PropertyGroup>
  <WarningsAsErrors>ZERO007</WarningsAsErrors>
</PropertyGroup>
```

To turn the warning off for the whole project, use `<NoWarn>$(NoWarn);ZERO007</NoWarn>`.

## Functions that must not allocate or wait

Two more marks make a promise that the build does check. `[<NoAlloc>]` says that a function allocates no
memory, and `[<NoLock>]` that it never waits for a lock. The build follows everything the function calls and
shows warning ZERO027 when it finds an allocation or a wait. They are meant for handlers of interrupts and
signals, which may run in the middle of other code.
[Code that runs in an interrupt or a signal](../errors/check-at-build-time.html#check-interrupt-handlers-code-that-runs-in-an-interrupt-or-a-signal-zero027)
shows them in F#.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples come from `sdk/test/fixtures/fsunsafe`. The tests check that exactly the lines marked `warns` in it
get a warning, with and without the F# compiler's optimization.
