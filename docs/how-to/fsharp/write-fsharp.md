---
title: Write a program in F#
index: 1
---

# Write a program in F#

This page takes you from an empty folder to a native program written in F#. The result is one
executable file. It starts without .NET installed on the machine, and the same source can be built
for Windows, Linux, macOS, WebAssembly and smaller machines.

You write an ordinary `.fsproj` and ordinary F#: records, unions, pattern matching, lists, closures,
`printfn`, `async` and computation expressions all work. A few things behave differently, because the
program has no .NET runtime in it. This page shows the three that every F# programmer meets.

<a id="make-a-project"></a>
<a id="write-the-program"></a>

## A first program

You need the .NET SDK and the zero templates. If you don't have them yet,
[Your first program](../../get-started/install-with-dotnet.html) shows how to install both. Then make a
project:

```bash
dotnet new zero -lang F# -o Hello
cd Hello
```

The folder has two files. `Hello.fsproj` is the project. Its first line names `ZeroCSharp.Sdk` where
an ordinary project has `Microsoft.NET.Sdk`, and this is what makes the build produce a native
program:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
  </ItemGroup>
</Project>
```

`Program.fs` is the program. The template puts a small one there that asks for your name. Replace it
with this:

<!-- sample: sdk/test/fixtures/fstoplevel/Program.fs file -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let greet name = "Hello, " + name + "!"

Out.Line(greet "top-level F#")
```

Build it and run it:

```bash
dotnet run
```

```text
Hello, top-level F#!
```

Code at the top level of the last file is the program, as in a script. `Out.Line` writes one line of
text. It belongs to the library that every zero program comes with
([Out and In](../../concepts/glossary.html#out-and-in)). `printfn` and `Console.WriteLine` work too.
The difference is that `Out.Line` leaves nothing in memory, while each `printfn` leaves a small object
behind. That matters only in a loop that prints for a long time.

The finished program is `bin/Debug/zero03/Hello` (`Hello.exe` on Windows). You can copy that file to
another machine with the same system and run it there. `zero03` is the name of the
[target framework](../../concepts/glossary.html#zero03), where an ordinary project would have
`net10.0`.

## A program in two files

A larger program has types in one file and the start of the program in another. List the files in the
project in the order the compiler should read them, as in any F# project:

```xml
<ItemGroup>
  <Compile Include="Shapes.fs" />
  <Compile Include="Program.fs" />
</ItemGroup>
```

`Shapes.fs` holds two types and three functions:

<!-- sample: sdk/test/fixtures/fsapp/Shapes.fs file -->
```fsharp no-check reason="a file of a zero project: the SDK tests build and run it"
module Shapes

type Shape =
    | Circle of radius: float
    | Rect of width: float * height: float

type Point = { X: int; Y: int }

let area shape =
    match shape with
    | Circle r -> 3.0 * r * r
    | Rect (w, h) -> w * h

let rec sum xs =
    match xs with
    | [] -> 0
    | x :: rest -> x + sum rest

let rec map f xs =
    match xs with
    | [] -> []
    | x :: rest -> f x :: map f rest
```

`Program.fs` uses them. Here the program starts in a function marked `[<EntryPoint>]`. Choose this form
when you need the command-line arguments or want to return an exit code:

<!-- sample: sdk/test/fixtures/fsapp/Program.fs file -->
```fsharp no-check reason="a file of a zero project: the SDK tests build and run it"
module Program

open Shapes

[<EntryPoint>]
let main argv =
    Out.Line("args: ", int64 argv.Length)
    let tens = [ 1; 2; 3; 4 ] |> map (fun x -> x * 10)
    Out.Line("sum: ", int64 (sum tens))
    let same = { X = 1; Y = 2 } = { X = 1; Y = 2 }
    Out.Line(if same then "records equal" else "records differ")
    Out.Write "area: "
    Out.Write(area (Rect(2.0, 3.5)))
    Out.Line()
    Out.Line("F# " + "zero")
    7
```

Everything after `--` goes to the program:

```bash
dotnet run -- a b
```

```text
args: 2
sum: 100
records equal
area: 7
F# zero
```

`Out.Line("sum: ", ...)` writes a text and a number on one line without making a string. The number
it takes is an `int64`, which is why the program converts with `int64`. The two records are equal
because records and unions compare by their contents here too. The exit code is 7, the last value in
`main`.

## Three things that differ from ordinary F#

A [zero program](../../concepts/glossary.html#zero-mode) contains only your code and the library code it
uses. There is no garbage collector, no JIT compiler and no .NET runtime. Most differences you will
notice follow from that.

### Memory isn't freed for you

Every list cell, closure, option, tuple and string is an object in memory. In .NET, the garbage
collector finds the ones you no longer use and frees them. Here nothing does, so they stay until the
program ends.

A command-line tool that does its work and exits needs no change for this. A program that repeats
something, such as a game or a server, grows a little with every round, so you have to say where each
round's memory ends. F# has a builder for that. All the lists and closures made between the braces
go into one block of memory, called an [arena](../../concepts/glossary.html#arena), and are freed
together at the end:

```fsharp no-sample no-check reason="a fragment: Free memory in F# has the complete program"
let frame = Arena.Create(4096un, "frame")

let sumOfRound (n: int) =
    arena frame {
        let evens = [ 1 .. 100 ] |> List.map (fun x -> x * 2)
        return List.sum evens + n
    }
```

[Free memory in F#](fsharp-memory.html) starts from zero, and shows the complete program and what it
saves.

<a id="exceptions-outside-async-and-task"></a>

### `try ... with` doesn't catch

`failwith` and `raise` work, but in ordinary code the `with` part of `try ... with` never runs. The
exception ends the program instead, and the build doesn't warn you:

```fsharp no-sample no-check reason="shows what doesn't work in zero mode"
let safeLength (text: string) =
    try
        if text = "" then failwith "no text"
        text.Length
    with e ->
        printfn "caught %s" e.Message // never runs
        -1
```

`safeLength ""` stops the program with this message, followed by a line of addresses that show where
it happened:

```text
Unhandled exception: no text
```

Use `Catch.result` instead. It runs a function and gives you a `Result`: `Ok` with the value, or
`Error` with the exception. In this example `download` copies a file and returns its size:

<!-- sample: sdk/test/fixtures/fscatch/Program.fs result -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
match Catch.result (fun () -> download url path) with
| Ok size -> printfn "%d bytes" size
| Error (:? IOException as e) -> printfn "couldn't: %s" e.Message
| Error e -> raise e
```

`try ... finally` and `use` do their work when nothing is raised. After a raise they are skipped, with
one exception: `Catch.result` closes the files and sockets that were opened with `use` inside it.

Inside `async { }` and `task { }`, `try ... with` and `try ... finally` work as you know them
([Catch errors](fsharp-async-and-agents.html#catch-errors)).
[Recover from errors](../errors/recover-from-errors.html#in-f) has more examples.

### Some calls need a reason

A few library calls are only correct if you follow a rule that the compiler can't check. Freeing an
arena is one: nothing may use the memory afterwards. `arena frame { ... }` above is another, because
the compiler can't see everything the body stores. When a function makes such a call, the build shows
warning ZERO007. You answer it by writing down why your use is correct:

```fsharp no-sample no-check reason="a fragment: Mark unsafe calls in F# has the complete program"
[<Safety "a round returns an int, and keeps nothing it made">]
let sumOfRound (n: int) = // as above
```

[Mark unsafe calls in F#](fsharp-safety.html) explains the warning and the marks.

## Build and run it elsewhere

`dotnet build`, `dotnet run` and `dotnet publish` work as in any project. By default they make a
program for the machine you are on. One property, `ZeroTarget`, picks another
[target](../../concepts/targets.html):

```bash
dotnet build -p:ZeroTarget=win-x64
```

| To build for | Use |
|---|---|
| Another system | `-p:ZeroTarget=win-x64`, or `linux-arm64`, `osx-arm64`, `c64` and the others |
| Several targets with one command | `ZeroTargets` ([Build for several targets](../platforms/build-for-several-targets.html)) |
| [WebAssembly](../web/build-for-webassembly.html) | `dotnet run -p:ZeroTarget=wasm`. Wasmtime, a program that runs WebAssembly outside a browser, runs it and passes on the exit code. Both programs above work |
| A [web component](../web/make-web-components.html#custom-elements-in-c-or-f) | `dotnet build` with `ZeroTarget` set to `wasm` and `ZeroWasmModule` to `page`. To let the page call your F# functions after `main` returns, use SDK 0.25.0 or later |
| The Commodore 64 | `-p:ZeroTarget=c64` ([Write F# for the Commodore 64](fsharp-on-the-c64.html)) |
| .NET's own runtime, as a program or a library | `ZeroTarget=dotnet` ([Build for .NET](../platforms/build-for-dotnet.html)) |

To make a library instead of a program, use the other template:

```bash
dotnet new zerolib -lang F# -o Shapes
```

The F# compiler is the one in your .NET SDK. FSharp.Core is not the usual one from NuGet: the package
has a small FSharp.Core of its own, which is why a few functions are missing.

<a id="what-works-as-in-ordinary-f"></a>
<a id="print-with-printf"></a>
<a id="use-lists-sequences-maps-and-sets"></a>
<a id="read-and-write-json-with-thoth.json"></a>
<a id="write-computation-expressions"></a>
<a id="wait-without-blocking-task-async-and-agents"></a>
<a id="delay-a-value-with-lazy"></a>
<a id="count-money-with-decimal"></a>
<a id="use-libraries"></a>
<a id="use-a-type-provider"></a>
<a id="call-a-native-source"></a>
<a id="build-a-native-library"></a>
<a id="watch-the-memory"></a>
<a id="what-is-different-no-garbage-collector"></a>
<a id="free-f-values-with-an-arena-scope"></a>
<a id="say-why-an-unsafe-call-is-safe"></a>
<a id="temporary-memory-f-checks"></a>
<a id="what-printf-leaves-behind"></a>
<a id="build-for-the-commodore-64"></a>
<a id="whats-missing"></a>
<a id="what-isnt-supported"></a>

## Where to go next

| What you want to do | Page |
|---|---|
| See which F# features and functions work, and what is missing | [Which F# features work](fsharp-features.html) |
| Keep memory from growing in a loop | [Free memory in F#](fsharp-memory.html) |
| Sort or build something temporary without allocating | [Use scratch memory in F#](fsharp-scratch-memory.html) |
| Wait for timers and replies, or write an agent | [F# async, tasks and agents](fsharp-async-and-agents.html) |
| Answer warning ZERO007 | [Mark unsafe calls in F#](fsharp-safety.html) |
| Read and write JSON | [Read and write JSON in F#](fsharp-json.html) |
| Use a library, a package or a type provider | [Use libraries in F#](fsharp-libraries.html) |
| Call C, or let C call your F# | [Use F# with C code](fsharp-native-code.html) |
| Learn the basics by building something | [The quiz, in F#](../../tutorial/print-questions.html?lang=fsharp) |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The programs on the F# pages are SDK test projects in `sdk/test/fixtures/`. The tests build each one
  and check what it prints. This page uses `fstoplevel`, `fsapp` and `fscatch`.
- `fsharp/README.md` says what the F# libraries are made of and how an F# program is built.
