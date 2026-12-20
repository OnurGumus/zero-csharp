---
title: Write a program in F#
index: 1
---

# Write a program in F#

You know F#, and you want a small native program out of it: one file that starts at once, runs
with no .NET runtime installed, and builds for Windows, Linux, macOS, WebAssembly or a Commodore 64
from the same source. ZeroCSharp.Sdk does that for an `.fsproj`, as it does for a C# project. The
result is a [zero-mode](../../concepts/glossary.html#zero-mode) program with no .NET runtime, JIT
or garbage collector. The SDK offers [opt-in reflection](../libraries/use-reflection.html)
for selected types, including F# records and reference unions.

Most F# works as you know it: records, unions, pattern matching, closures, lists, `seq { }`, `Map`,
`Set`, `decimal`, `printf`, computation expressions, `task`, `async` and `MailboxProcessor`. What
differs comes from the missing garbage collector, and [Memory without a
GC](../../concepts/memory.html) explains that for C# and F# alike. This page shows a first program,
then what works as in ordinary F#, then what is different here and why, and ends with
[a table of what isn't supported](#what-isnt-supported) and what the build says for each.

This guide uses the .NET SDK packages ([Your first program](../../get-started/install-with-dotnet.html)).
Its code comes from the SDK's tests, which build each program and check what it prints against
.NET's F#. `task`, `async` and `MailboxProcessor` have a page of their own:
[F# async, tasks and agents](fsharp-async-and-agents.html).

**First F# program?** Make the project, run the greeting below, then
[build the quiz in F#](../../tutorial/print-questions.html?lang=fsharp).
If you're porting a program, start with [what isn't supported](#what-isnt-supported)
and [where F# values go](#watch-the-memory).

<a id="make-a-project"></a>
<a id="write-the-program"></a>

## A first program

Make a project with the template and `-lang F#`. `zerolib` makes a library instead:

```bash
dotnet new zero -lang F# -o Hello
dotnet new zerolib -lang F# -o Shapes
```

The project file names the SDK in its first line, and otherwise looks like any F# project:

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

Top-level code is the program, as in a script. Put this in `Program.fs`:

<!-- sample: sdk/test/fixtures/fstoplevel/Program.fs file -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let greet name = "Hello, " + name + "!"

Out.Line(greet "top-level F#")
```

`dotnet run` builds a native program and runs it:

```text
Hello, top-level F#!
```

`Out.Line` is the library's way to write a line, like `printfn "%s"` or `Console.WriteLine`
without making a string for the line ([Out and In](../../concepts/glossary.html#out-and-in)).
`printfn` works too ([below](#print-with-printf)).

Or mark a function `[<EntryPoint>]`, which gets the arguments and returns the exit code. Types and
functions from earlier files in the project work as usual. List each file in the project file, in
order, as in any F# project: `<Compile Include="Shapes.fs" />` before `Program.fs`.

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

`dotnet run -- a b` prints this, and the program exits with 7:

```text
args: 2
sum: 100
records equal
area: 7
F# zero
```

`Out`, `In`, `File` and the rest of the library are there, as in C#. Records and unions compare and
hash by their contents, as in .NET.

### Build and run it elsewhere

Build and run it as a C# zero project: `dotnet build`, `dotnet run`, `dotnet publish`. One
property picks the [target](../../concepts/targets.html):

| To build for | Add |
|---|---|
| Another system | `-p:ZeroTarget=win-x64` (or `linux-arm64`, `osx-arm64`, `c64`, any other target) |
| Several targets at once | `ZeroTargets` ([Build for several targets](../platforms/build-for-several-targets.html)) |
| .NET's own runtime, as a program or a library | `ZeroTarget=dotnet` ([Build for .NET](../platforms/build-for-dotnet.html)) |
| [WebAssembly](../web/build-for-webassembly.html) | `dotnet run -p:ZeroTarget=wasm`: Wasmtime runs the module and passes on the program's exit code. Either program above works |
| A [web component](../web/make-web-components.html#custom-elements-in-c-or-f) | `ZeroTarget` set to `wasm` and `ZeroWasmModule` to `page`, and `dotnet build`. To let the page call your F# functions after `main` returns, use SDK 0.25.0 or later |

The F# compiler is the one in your .NET SDK. The project compiles against the package's own small
FSharp.Core, not the NuGet one.

## What works as in ordinary F#

### Print with printf

`printf`, `printfn`, `eprintfn`, `sprintf`, `failwithf` and interpolated strings work, with widths,
flags and precision:

<!-- sample: sdk/test/fixtures/fsprintf/Program.fs basics -->
```fsharp
let name = "zero"
let n = 42
printfn "Hello, %s! %d" name n
printfn "%5d|%-5d|%05d|%+d|%x|%X|%o|%B" 42 42 42 42 255 255 8 5
printfn "%d %x %u" -7 -1 3000000000u
printfn "%f %.2f %e %g %g" 3.14159 2.5 12345.678 0.0001 1e20
printfn "%c %b %O %s" 'z' true (box 3) (string 2.5)
let s = sprintf "%s-%i" "a" -7
printfn "%s" s
printfn $"interpolated {n} and %d{n * 2} and {name}"
```

It prints what .NET's F# prints:

```text
Hello, zero! 42
   42|42   |00042|+42|ff|FF|10|101
-7 ffffffff 3000000000
3.141590 2.50 1.234568e+004 0.0001 1e+20
z true 3 2.5
a--7
interpolated 42 and 84 and zero
```

`%O` calls `ToString`. The compiler refuses `%A` (FS0741) even with `ZeroReflection`
enabled. For structured output, [walk the value with a generated shape](../libraries/walk-a-type-without-reflection.html).

A function that takes a format and passes it on must be `inline`, as printf's own functions are.
The compiler then works out the arguments at each call:

<!-- sample: sdk/test/fixtures/fsprintf/Program.fs wrapper -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// A wrapper taking the format: inline, as printf's own functions are.
let inline count format =
    Printf.ksprintf (fun (text: string) -> text.Length) format
printfn "length %d" (count "%s%s" "ab" "cd")
let inline log format =
    Printf.ksprintf (fun (text: string) -> Out.Line("log: " + text)) format
log "%d items, %s" 3 "ok"
```

```text
length 4
log: 3 items, ok
```

What a printf call leaves in memory is under [What printf leaves behind](#what-printf-leaves-behind).

### Use lists, sequences, maps and sets

The `List`, `Array`, `Seq`, `Map`, `Set` and `String` modules have FSharp.Core's functions, with the
same results. Arrays and strings are sequences too:

<!-- sample: sdk/test/fixtures/fscollections/Program.fs inventory -->
```fsharp
type Item = { Name: string; Price: float; Qty: int }

let items =
    [ { Name = "apple"; Price = 0.5; Qty = 10 }
      { Name = "pear"; Price = 0.75; Qty = 4 }
      { Name = "plum"; Price = 0.25; Qty = 0 } ]

let inStock = items |> List.filter (fun i -> i.Qty > 0)
let worth = inStock |> List.sumBy (fun i -> i.Price * float i.Qty)
printfn "%d in stock, worth %.2f" inStock.Length worth

let byName = items |> List.map (fun i -> i.Name, i) |> Map.ofList
printfn "%s" (String.concat ", " (Map.keys byName))
match Map.tryFind "pear" byName with
| Some pear -> printfn "pears: %d" pear.Qty
| None -> printfn "no pears"
```

```text
2 in stock, worth 8.00
apple, pear, plum
pears: 4
```

Sequence expressions work, lazily, with `yield!`, loops, `use` and `try ... finally`. So do list and
array comprehensions, and ranges of any number type and of `char`:

<!-- sample: sdk/test/fixtures/fscollections/Program.fs seq -->
```fsharp
type Resource(name: string) =
    interface System.IDisposable with
        member _.Dispose() = printfn "dispose %s" name

let rec countdown n = seq {
    if n > 0 then
        yield n
        yield! countdown (n - 1) }

let numbers = seq {
    yield 1
    yield! [ 2; 3 ]
    for i in 4 .. 5 do
        yield i
    let mutable i = 6
    while i <= 7 do
        yield i
        i <- i + 1
    use r = new Resource("r")
    try
        yield 8
    finally
        printfn "finally" }
```

Reading `numbers` to the end gives 1 to 8, and prints `finally` and then `dispose r` as the
sequence ends. `countdown 3` gives 3, 2, 1.

`ResizeArray` is .NET's `List<T>`, as in FSharp.Core, and `Dictionary` and `HashSet` come from
`System.Collections.Generic`. From SDK 0.22.0 on, `list.[i]` reads a list's item too, with
FSharp.Core's errors for an index out of range.

### Read and write JSON with Thoth.Json

C#'s `JsonSerializer` gets its code from a source generator that reads C# `[JsonSerializable]`
contexts. An F# project can run source generators (from SDK 0.22.0 on; see
[Generate code at build time](../libraries/generate-code-at-build-time.html#in-an-f-project)), but
that one never sees F# types, so it has nothing to work on. F# programs use
[Thoth.Json](https://thoth-org.github.io/Thoth.Json/) instead: decoders and encoders written as
ordinary functions, with no reflection. `Thoth.Json.dll` comes with the SDK, made from Thoth's own
source. A program refers to it as to the packages Thoth.Json.Core and Thoth.Json.System.Text.Json,
so the same code builds on .NET with those:

<!-- sample: sdk/test/fixtures/fsthoth/Program.fs types -->
```fsharp
open Thoth.Json.Core
open Thoth.Json.System.Text.Json

type Pos = { X: int; Y: int }

let point: Decoder<Pos> =
    Decode.object (fun get ->
        { X = get.Required.Field "x" Decode.int
          Y = get.Required.Field "y" Decode.int })

let encodePoint (p: Pos) =
    Encode.object [ "x", Encode.int p.X; "y", Encode.int p.Y ]
```

`Decode.fromString point text` gives `Ok` with the value, or `Error` with Thoth's message, which
says where in the document and what was wrong:

<!-- sample: sdk/test/fixtures/fsthoth/Program.fs errors -->
```fsharp
match Decode.fromString point """{"x":"one"}""" with
| Ok p -> printfn "%d" p.X
| Error message -> printfn "%s" message
```

```text
The following errors were found:

Error at: `$.x`
Expecting an int but instead got: "one"

Error at: `$`
Expecting an object with a field named `y` but instead got:
{
    "x": "one"
}
```

`Encode.toString 0 (encodePoint p)` writes `{"x":1,"y":2}`; `Encode.toString 2` indents. Decoding
runs on the library's `JsonDocument`, and encoding writes with its `Utf8JsonWriter`.

Use `Codec.guid`, `Codec.datetimeOffset` and `Codec.timespan` to read and write those values.
`Decode.datetimeUtc` converts a timestamp to UTC. `Decode.datetimeLocal` follows
[`DateTime.TryParse`](../system/work-with-dates-and-times.html#read-a-date-from-text).

Where it differs from Thoth on .NET:

- There are no `Uri`, `bigint` or enum codecs.
- `Decoder<'T>` is an interface over the library's `JsonElement` alone, where Thoth's is generic
  over each backend's JSON type: a call to a generic method through an interface needs run-time
  support zero mode doesn't have. A program that only uses Thoth's functions doesn't notice.

### Write computation expressions

Builders you write work as in .NET: `let!`, `and!`, `return`, `yield`, `for`, `while`, `use`,
`try ... finally` and custom operations become calls to your builder's methods, with no reflection:

<!-- sample: sdk/test/fixtures/fsbuilders/Program.fs option-builder -->
```fsharp
type OptionBuilder() =
    member _.Bind(x, f) = match x with Some v -> f v | None -> None
    member _.Return v = Some v
    member _.ReturnFrom(o: 'T option) = o
    member _.Zero() = Some()

let option = OptionBuilder()

let digit (c: char) =
    if c >= '0' && c <= '9' then Some(int c - int '0') else None

let addDigits a b = option {
    let! x = digit a
    let! y = digit b
    return x + y }
```

`addDigits '3' '4'` is `Some 7` and `addDigits '3' 'x'` is `None`. Each `let!` passes the rest of the
expression to `Bind` as a closure, an object like any other: in a loop that runs for long, open an
object scope around it ([Free F# values with an arena scope](#free-f-values-with-an-arena-scope)).

### Wait without blocking: task, async and agents

`task { }`, `async { }` and `MailboxProcessor` work as in .NET, on the library's fibers and tasks
rather than a thread pool: `Async.Parallel`, `RunSynchronously`, `PostAndReply`, cancellation and
`try ... with` inside them included. [F# async, tasks and agents](fsharp-async-and-agents.html) shows
them, what differs from .NET, and how an agent that runs for days gives each message a scope of its
own. `lock` works too, on the library's `Monitor`.

### Delay a value with lazy

`lazy` makes a value the first time it's read, then keeps it. `Force()` and `.Value` read it, and
`IsValueCreated` says whether it's made yet:

<!-- sample: sdk/test/fixtures/fsbuilders/Program.fs lazy -->
```fsharp
let mutable made = 0

let expensive = lazy (
    made <- made + 1
    printfn "computing"
    6 * 7)

let useExpensive () =
    printfn "created: %b" expensive.IsValueCreated
    printfn "value: %d" (expensive.Force())
    printfn "again: %d, made %d time(s)" expensive.Value made
    printfn "created: %b" expensive.IsValueCreated
```

`useExpensive ()` prints:

```text
created: false
computing
value: 42
again: 42, made 1 time(s)
created: true
```

As in .NET:

- It's safe to read from several threads (`Parallel.For`): the first runs the expression, and the
  others wait for its value.
- Reading a lazy value from inside its own expression throws `InvalidOperationException`.
- If the expression throws, later reads rethrow the same exception.

C# programs have the same `Lazy<T>`.

### Count money with decimal

`decimal` works as in .NET, with the same results: 28 digits after the point, rounding half to even,
and the scale it keeps (`19.99M * 3M` is `59.97`, and `1.0M = 1.00M`). `%M` prints one, `%.2f`
rounds it:

<!-- sample: sdk/test/fixtures/fsdecimal/Program.fs decimal -->
```fsharp
let price = 19.99M
let total = price * 3M
printfn "%M %.2f %s" total total (string (total / 7M))
printfn "%M %M %M" (1M / 3M) (2M / 3M) (10M / 4M)
printfn "%M %M" (round 2.5M) (round 3.5M)
let amounts = [ 0.1M; 0.2M; 0.3M ]
printfn "%M %b" (List.sum amounts) (List.sum amounts = 0.6M)
printfn "%M" (List.average [ 1M; 2M; 4M ])
```

```text
59.97 59.97 8.567142857142857142857142857
0.3333333333333333333333333333 0.6666666666666666666666666667 2.5
2 4
0.6 true
2.3333333333333333333333333333
```

C# zero programs get the same `decimal`.

### Use libraries

An F# program can reference zero libraries written in C# or F#, with a `<ProjectReference>` or a
package, as in [Create a library](../libraries/create-a-library.html):

<!-- sample: sdk/test/fixtures/fs-with-libs/App/Program.fs file -->
```fsharp no-check reason="uses zero libraries: the SDK tests build and run it"
// An F# program using a C# zero library and an F# one.
module Program

[<EntryPoint>]
let main _ =
    let stack = CsLib.IntStack(4)
    stack.Push 20
    stack.Push 22
    Out.Line("C# library: ", int64 (stack.Pop() + stack.Pop()))
    let tree = FsLib.Tree.ofList [ 5; 3; 8; 1 ]
    Out.Line("F# library: ", int64 (FsLib.Tree.sum tree))
    Out.Line(if FsLib.Tree.contains 8 tree then "found 8" else "no 8")
    0
```

Ordinary NuGet packages are a different matter: they're built against .NET's runtime, which a zero
program doesn't have, and restore refuses them (NU1202), as for C#.

### Use a type provider

A type provider runs inside the F# compiler, on .NET, while the program compiles, so it can read
files and write types for them as it does for any F# project. What it writes is ordinary code that
calls the provider's runtime library, and that library ends up in the zero program. So a provider
works in a zero project when its package has two things:

- **A runtime library built for zero03**, in the package's `lib/zero03/` next to `lib/net10.0/`.
  ([zero03](../../concepts/glossary.html#zero03) is the target framework of a zero project.)
  The library is built with ZeroCSharp.Sdk, like any zero library
  ([Create a library](../libraries/create-a-library.html)), from the same source files: so it can
  use only what zero mode has. The design-time assembly stays where providers keep it,
  `typeproviders/fsharp41/netstandard2.0/`, and the compiler finds it from either folder.
- **A provider that can read zero03's references.** Most providers are written with
  [FSharp.TypeProviders.SDK](https://github.com/fsprojects/FSharp.TypeProviders.SDK), whose
  `ProvidedTypes.fs` each provider keeps a copy of. Two places in that file need a change:
  - The SDK gives the compiler its core library in a file named `System.Runtime.dll`, while the
    assembly in it is `System.Private.CoreLib`. `ProvidedTypes.fs` finds assemblies by file name,
    so it must also find them by assembly name.
  - Its code generator looks up a fixed list of FSharp.Core operators, some of which zero03's
    FSharp.Core doesn't have (`GetArray2D` and the other multidimensional array ones): it must
    skip those.

With both, the project names the package in a `<PackageReference>` like any other. This was
checked with HtmlTypeProvider, whose provided types built and ran on macOS and Linux; the SDK's
own tests don't build a type provider yet, so another provider may find something it needs that
zero mode lacks.

### Call a native source

When a [C or assembly file](../libraries/write-c-and-assembly.html) has
`Feature="Fixture.Answer"`, guard the import with a property of the same switch name.

<!-- sample: sdk/test/fixtures/fsnativefeature/Program.fs switch -->
```fsharp
open System.Diagnostics.CodeAnalysis

type Native =
    [<FeatureSwitchDefinition("Fixture.Answer")>]
    static member HasAnswer
        with [<NoCompilerInlining>] get () = false
```

Put `[<NoCompilerInlining>]` on `get`. Without it, in `if Native.HasAnswer then answer() else 42`
the F# compiler can replace the whole expression with `42` before the native compiler turns the
switch on. With it, the native compiler is free to drop the import on targets without the file.
When an enabled F# switch getter can be inlined, the build warns:

```text
warning ZERO031: F# can inline the getter for 'Fixture.Answer' before the
native compiler enables it, leaving the fallback in the program. Put
[<NoCompilerInlining>] on the getter.
```

### Build a native library

An F# library with `<NativeLib>Shared</NativeLib>` builds a native library, as a C# one does
([Build a native library](../libraries/build-a-native-library.html)). Mark each function to export with
`[<UnmanagedCallersOnly>]` and an `EntryPoint`. It must be public and in a module:

<!-- sample: sdk/test/fixtures/fsnativelib/Exports.fs exports -->
```fsharp no-check reason="part of a module: the SDK tests build the library and call it"
[<UnmanagedCallersOnly(EntryPoint = "nl_add")>]
let add (a: int) (b: int) = a + b

[<UnmanagedCallersOnly(EntryPoint = "nl_mul_long")>]
let mulLong (a: int64) (b: int64) = a * b

[<UnmanagedCallersOnly(EntryPoint = "nl_scale")>]
let scale (x: float) (f: float) = x * f

[<UnmanagedCallersOnly(EntryPoint = "nl_sum")>]
let sum (values: nativeptr<int>) (count: int) : int64 =
    let mutable total = 0L
    for i in 0 .. count - 1 do
        total <- total + int64 (NativePtr.get values i)
    total
```

The same types cross the boundary as in C#: numbers, pointers (`nativeptr<'T>`), and structs of
those, which in F# are `[<Struct>]` types with `val mutable` fields:

<!-- sample: sdk/test/fixtures/fsnativelib/Exports.fs point -->
```fsharp
[<Struct>]
type Point =
    val mutable X: int
    val mutable Y: int
```

`bool` and `char` don't cross. A function the build can't export (a private one, a generic one,
one with a `bool`) is an error, ZERO005, that names it. For a private one it reads:

```text
error ZERO005: The export <entry point> (<function>) isn't public: exported
functions and the modules around them must be public.
```

<a id="watch-the-memory"></a>

## What is different: no garbage collector

There's no garbage collector: memory a program allocates is never given back. F# allocates more
than you might think:

```text
 F# code                  what it makes                 where it goes
 [ 1; 2; 3 ]              three list cells              the heap, for good
 fun x -> x + n           a closure object              the heap, for good
 Some 5, (a, b)           an option, a tuple            the heap, for good
 seq { ... }, Map.add     an enumerator, map nodes      the heap, for good
 sprintf "%d" n, a + b    a string                      the heap, for good
 [<Struct>] record/union  nothing: it's a value         the stack or its owner
```

Write the program as you would for .NET first: it works, it just never frees. A program that runs
and ends, as a command-line tool does, can usually leave it at that. One that loops for a long
time, a game or a server, needs to give its memory a lifetime. `[<Struct>]` records, unions and
tuples aren't objects, so they need none of it.

F# gets the same three ways as C#, and [Memory without a GC](../../concepts/memory.html) shows each
with an F# tab beside the C#:

| Way | What it does | Read |
|---|---|---|
| [Temporary scope](../memory/temporary-scopes.html) | `temporary { ... }` reclaims ordinary objects after synchronous work. The native SDK checks supported uses. | [Count one order](../memory/temporary-scopes.html#count-one-order) |
| [Arena](../../concepts/glossary.html#arena) | A block of memory that frees everything made for one lifetime at once. The library's `ArenaList`, `Dict` and `StrBuilder` live in the arena you give them | [Arenas free by lifetime](../../concepts/memory.html#arenas-free-by-lifetime) |
| [Object scope](../../concepts/glossary.html#object-scope) | `OpenObjectScope` sends ordinary `new`, and so every list, closure and option, into an arena until the scope closes, and frees it then | [Ordinary objects in an arena](../../concepts/memory.html#ordinary-objects-in-an-arena) |
| [Scratch memory](../../concepts/glossary.html#scratch-memory) | Memory for one call, which the compiler keeps from leaving it | [Use scratch memory](../memory/use-scratch-memory.html), and [below](#temporary-memory-f-checks) for what F# checks differently |

What follows is F#'s own: a builder that checks an object scope's rule, the mark F# writes where
C# writes `unsafe`, how F#'s rules for scratch memory differ, what printf leaves behind, and what
costs most on the C64.

### Free F# values with an arena scope

Start with [`temporary { ... }`](../memory/temporary-scopes.html)
for a short calculation. Return a count or a string. The builder copies a
string result out. A lexical `use scope = Temporary.Open()` leaves copying
to you. In native SDK builds neither form needs `[<Safety>]`. If the compiler leaves a separate body closure, the SDK refuses it with
`ZERO036` because it can allocate before the scope opens. Use the
[lexical form](../memory/temporary-scopes.html#f-with-optimization-off)
when optimization is off.

Keep waits outside these synchronous scopes. For `let!` in a `task` loop,
see [Reuse a request handler](fsharp-async-and-agents.html#reuse-a-request-handler-in-a-task-loop).

If you already own an arena or need a custom lifetime, use the explicit
builder below. Its result rule still leaves you responsible for stores.

`arena frame { ... }` opens an object scope of the arena `frame` (made with
`Arena.Create(4096un, "frame")`), frees it when the body ends, and lets out only a value that can't
point into the arena. `return` takes a number, a `bool`, a `char`, an enum or a struct of those,
which is copied out, or a string, which the builder copies out of the arena before freeing it:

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

```text
 roundIn 5
   arena frame {         the scope opens
     [ 1 .. 100 ]        list cells and closures go into frame
     return sum + n      the int is copied out
   }                     the scope closes: frame's part is freed
```

Returning a list, a record, a closure or a struct with a string in it is a compile error (FS0041).

What the compiler can't see is storing something made inside into something from outside: a ref
cell, a collection, a mutable field, or a `let mutable` value from outside (which the compiler keeps
in a ref cell once a closure assigns it). So `arena`, like `OpenObjectScope`, is unsafe to call, and
the function using it says why it's correct with `[<Safety>]` ([next section](#say-why-an-unsafe-call-is-safe)).

- Write `arena frame { ... }` in one piece: the scope opens when `arena frame` is evaluated, and
  keeping that in a value and using it twice stops the program.
- Set `Arena.DebugChecks <- true` while testing: closing a scope then stops the program if a
  static field points into the arena ([debug checks](../../concepts/glossary.html#debug-checks-and-page-protection)).

An agent can give each message a scope the same way, across its waits:
[Give each message a scope](fsharp-async-and-agents.html#give-each-message-a-scope).

### Say why an unsafe call is safe

When an F# function calls a member C# marks `unsafe`, such as an arena's `Reset`, `Restore`,
`Destroy`, `OpenScope` and `OpenObjectScope`, or an `unsafe` method of a C# zero library of yours,
the build warns:

```text
Program.fs(63,19): warning ZERO007: Program.unmarked calls Arena.Reset, which is
unsafe: ...
```

`unsafe` here means "the compiler can't check this; the caller promises it is right"
([unsafe and SAFETY comments](../../concepts/glossary.html#unsafe-and-safety-comments)). Read the
member's safety rules (the [Arena reference](../../reference/arena.html) has them), then mark the
function with `[<Safety "...">]` and the reason this use is correct. It is the
[SAFETY comment](../../concepts/safety-rules.html#safety-comments) C# code here writes on an `unsafe`
block, made part of the code:

<!-- sample: sdk/test/fixtures/fsunsafe/Program.fs safety -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// OpenObjectScope is unsafe: nothing made inside it may be used after it.
// [<Safety>] says why this use is correct, as a SAFETY comment does in C#.
[<Safety "the round's values are summed into an int; nothing else is kept">]
let round (n: int) =
    use _ = frame.OpenObjectScope()
    [ 1 .. n ] |> List.map (fun x -> x * 2) |> List.sum
```

A function that can't promise that by itself passes the duty on with `[<RequiresUnsafe>]`. It is
then unsafe to call, as an `unsafe` method is in C#, and the build warns about its callers instead:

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

How the marks work:

- **A mark covers the whole function**, with the lambdas and inner functions in it. It goes on a
  function, a member or a property, not on a type or a module. On a top-level `do`, it covers the
  file's top-level code.
- **The reason is required.** `[<Safety "">]` isn't a mark.
- **A marked function is never copied into its callers.** The F# compiler does that with small
  functions, which would put the unsafe call in a function nobody marked. `Safety` is F#'s
  `NoCompilerInlining` attribute with a reason, so it can't go on an `inline` function (FS3151). A
  small function with `[<RequiresUnsafe>]` may be copied, and the warning for its caller then names
  the member it calls.
- **It's a warning, and it stays.** The program builds and runs. The warning is shown in every build
  until the function is marked; `<WarningsAsErrors>ZERO007</WarningsAsErrors>` in the project makes
  it an error, and `<NoWarn>$(NoWarn);ZERO007</NoWarn>` turns it off.

As in C#, the mark is a claim: the build checks that it's there, not that it's true.
[Catch arena mistakes](../memory/catch-arena-mistakes.html) shows what catches a wrong one when the program
runs.

F# functions take the build's other marks too. `[<NoAlloc>]` says a function must not allocate and
`[<NoLock>]` that it must not wait for a lock, in its own code or anything it calls; the build warns
(ZERO027) when one does. They are for interrupt and signal handlers and the helpers they call:
[Code that runs in an interrupt or a signal](../errors/check-at-build-time.html#code-that-runs-in-an-interrupt-or-a-signal-zero027)
shows them in F#.

### Temporary memory F# checks

`Arena.Scratch` runs a callback with a scope to allocate from, and frees what it allocated when the
callback returns. In F#, what the callback works on goes in as an input, passed by value:

<!-- sample: sdk/test/fixtures/fsmemory/Program.fs scratch -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// Temporary memory F# checks: nothing from the scope can leave the callback.
// The callback is made once, as a C# static lambda is, so a call allocates
// nothing. What it works on goes in as the input, by value: here a span.
let medianOf =
    ScratchFuncIn<ReadOnlySpan<int>, int>(fun scratch input ->
        // A copy to sort, so the caller's items keep their order.
        let copy = scratch.AllocSpan<int>(input.Length)
        input.CopyTo(copy)
        copy.Sort()
        copy[copy.Length / 2])

let median (values: ReadOnlySpan<int>) = Arena.Scratch(values, medianOf)

let values = [| 5; 3; 8; 1; 9 |]
// One call first: it sets up what the later calls reuse.
let firstMedian = median (ReadOnlySpan<int>(values))
let scratchBefore = GC.GetTotalAllocatedBytes()
let mutable medians = 0
for _ in 1 .. 1000 do
    medians <- medians + median (ReadOnlySpan<int>(values))
let scratchNeverFreed = GC.GetTotalAllocatedBytes() - scratchBefore
printfn "median %d, first still %d, never freed: %d bytes"
    (medians / 1000 + firstMedian - 5) values[0] scratchNeverFreed
```

After its thousand calls it prints:

```text
median 5, first still 5, never freed: 0 bytes
```

The scope's spans, lists and text are `ref struct`s, and F#'s rules for them keep everything inside
the callback: a closure can't capture them, a field, a ref cell or a module-level value can't hold
them, and the result can't be one. The SDK's tests check that the build refuses each way out.

**Make the callback once.** `medianOf` is a module-level value, so its delegate is created when the
program starts, as a C# `static` lambda's is on its first call. A lambda written at the call also
works, and F# picks the delegate type itself, but each call then makes a new delegate that is never
freed:

<!-- sample: sdk/test/fixtures/fsmemory/Program.fs scratch-inline -->
```fsharp no-check reason="uses the zero library: the SDK tests build and run it"
// A lambda written at the call is a new delegate each time: 48 bytes that
// are never freed, and more if it captures something. Fine for a call or
// two; in a loop, make the callback once, or free them with an object scope.
let inlineBefore = GC.GetTotalAllocatedBytes()
let mutable lengths = 0
for _ in 1 .. 100 do
    let length = Arena.Scratch(fun scratch -> scratch.AllocSpan<int>(8).Length)
    lengths <- lengths + length
let inlineNeverFreed = GC.GetTotalAllocatedBytes() - inlineBefore
printfn "inline: %d, something never freed: %b" lengths (inlineNeverFreed > 0L)
```

```text
inline: 800, something never freed: true
```

Several results come back through a state passed by reference, with `&`. That form needs the
delegate type written out:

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

```text
sum 26, largest 9
```

Here is the one difference from C#. C# lets that state be a `ref struct` holding spans of yours, and
its `scoped` keyword stops the callback from storing scratch memory in it. F# ignores `scoped`, so the
build checks instead: a callback whose by-reference state is a `ref struct` (a `Span`, or a type
with `[<IsByRefLike>]`) is an error, ZERO006, that names the callback:

```text
error ZERO006: An Arena.Scratch callback (...) has a ref struct, ..., as its
state. F# doesn't check what the callback stores in it, so a span from the scope
could outlive the callback. ...
```

Pass a `ref struct` by value, as above, where a copy can't carry anything out; a state passed by
reference is a struct or a record of ordinary values.

The scope also gives lists and text that grow, as in C#
([Scratch collections](../memory/use-scratch-memory.html#lists-text-and-dictionaries), with F# tabs). C#'s
`text.Append($"...")`, which formats straight into the text, has no F# counterpart: append the
pieces. `sprintf` works, but makes a string of its own first.

### What printf leaves behind

Formatting a line takes memory: the values boxed, the pieces of text, the line itself. In .NET the
garbage collector frees it after the call. Zero mode has none, so printf does that work in the
thread's scratch arena and frees it all as the call returns:

```text
printfn "%d + %d" a b
  call site (heap)       format object + closures     about 100 bytes, kept
  printf (scratch)       boxes, digits, the line      freed on return
  Out's buffer           the line's bytes             written out
```

The heap keeps only what the F# compiler makes where printf is called:

| Values in the format | Kept on the heap per call |
|---|---|
| none | 40 bytes |
| up to three | about 100 bytes |
| four | about 200 bytes |
| eight | about 600 bytes (a closure per value from the fourth on) |

Building the line as a string, as .NET does, would leave about 2 KB. `sprintf`'s string is copied
out of the scratch arena, so it lives on the heap for good, as you'd expect. `Console.Write` leaves
nothing at all, for a loop that prints for hours.

A string you mean to keep for a while can go in an arena of yours, which frees it with everything
else it holds. `Arena.Sprintf` formats as `sprintf` does, into the arena. It's F#'s
`Str.Format(arena, $"...")`, whose C# interpolated string handler F# can't use:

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

A value's own `ToString`, for `%O`, `%s` or a `{x}` hole, is your code, so printf runs it outside
the scratch arena: what it makes goes where it would have without printf, and a `ToString` that
keeps a cached string keeps a good one.

### Exceptions outside async and task

`raise` and `failwith` throw as in .NET, but outside `async { }` and `task { }` the `with` part of
`try ... with` never runs: a raised exception ends the program with its message, as `throw` does in
C# zero mode ([Limits](../../concepts/limits.html)). `Catch.result` runs a function and gives back
what it raised as a `Result`, in place of `try ... with`
([Catch.Run](../../concepts/glossary.html#catch.run)):

<!-- sample: sdk/test/fixtures/fscatch/Program.fs result -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
match Catch.result (fun () -> download url path) with
| Ok size -> printfn "%d bytes" size
| Error (:? IOException as e) -> printfn "couldn't: %s" e.Message
| Error e -> raise e
```

- `try ... finally` and `use` work when nothing is raised. After a raise, the program ends, unless
  a `Catch.result` is waiting for it, which closes the files and sockets opened with `use` inside
  it.
- Inside `async` and `task`, `try ... with` and `finally` work as in .NET
  ([Catch errors](fsharp-async-and-agents.html#catch-errors)).

[Recover from errors](../errors/recover-from-errors.html#in-f) has the rest.

### Build for the Commodore 64

An F# project builds for the C64 as a C# one does, with `-p:ZeroTarget=c64`
([Build for the Commodore 64](../retro/build-for-c64.html)). That guide's paddle-and-ball game, in
F#, is 38 KB, 2 KB more than the C# one, and it allocates nothing while it plays. `[<Struct>]`
unions hold each frame's outcome without allocating, and partial active patterns marked
`[<return: Struct>]` return a `voption` instead of an `option`, so a match on them allocates
nothing either.

The C64 has about 50 KB for a program and its memory, and some F# costs more there than it looks:

| F# | What it costs on the C64 | Instead |
|---|---|---|
| A lambda passed to a library function (`String.iteri (fun i c -> ...)`) | A closure class: 2 KB on the game's title screen alone | A `for` loop costs nothing extra |
| `string`, `+` on numbers and `printf` | They bring in number formatting | Write with `Out.Write`, piece by piece |
| Sorting | About 6 KB for numbers, 11 KB when `compare` orders tuples or records. It's a merge sort with a second array, and `sort` and `sortWith` copy their input first; with no garbage collector all of them stay allocated | `Array.sortInPlaceWith` saves the copy |
| An array comprehension (`[| for ... |]`) | About 2 KB, and every array it outgrew stays allocated, up to four times the result | A `for` loop filling `Array.zeroCreate` costs neither |
| A list comprehension | About 5 KB, and one cell per item | The same `for` loop |
| A function inside another that uses its values | A closure, made each time the outer one runs | |
| A module-level `let mutable` | A static constructor, and every read checks that it has run: 2.8 KB and 7% of the speed for two such values in the C64 language model sample | A `[<DefaultValue>] static val mutable` field in a type holds the same value with nothing to run |

<a id="whats-missing"></a>

## What isn't supported

| What | What happens | Use instead |
|---|---|---|
| `%A` | The compiler refuses it (FS0741) | `%O` (calls `ToString`), or print the fields with explicit formats |
| `try ... with` outside `async` and `task` | Compiles, but a raised exception ends the program with its message | `Catch.result` ([above](#exceptions-outside-async-and-task)) |
| `MailboxProcessor.Error`, `AggregateException`, and the other differences in [F# async, tasks and agents](fsharp-async-and-agents.html#what-differs-from.net) | Not there | Catch inside the agent's loop |
| `asin`, `acos`, `atan`, `sinh`, `cosh` and `tanh` | Not there. The other math functions are | `Math.Asin` and the rest |
| `dict` | Not there | .NET's `Dictionary` through `System.Collections.Generic`, `List` (`ResizeArray`), `HashSet`, `Map`, `Set`, and the library's `Dict` and `ArenaList` ([Choose a collection](../memory/choose-a-collection.html)) |
| `Map` as an `IDictionary` | Not there | `Map`'s own functions |
| Calling `Span.stackalloc` inside a `with` or `finally` handler | Inlining puts `localloc` in a handler, which is invalid IL (ZERO015) | Bind the span with its own `let` before the `try` or allocate and use it in a separate non-inlined function |
| Boxing a span, as `span.GetType()` does | The IL isn't valid, and the build stops with ZERO015 rather than build a program that would fail when the method runs: `A method of the program has code the native compiler can't compile (invalid IL), ...` | |
| Casting an array of arrays to another array type, such as `string[][]` to `obj[][]` | Ends the program. (`string[]` to `obj[]` works, as in .NET.) | |
| An ordinary NuGet package built for .NET | Restore refuses it (NU1202) | A zero library ([Use libraries](#use-libraries)) |
| Returning a list, a record, a closure or a struct with a string in it from `arena frame { }` | Compile error (FS0041) | Return a number, a struct of numbers or a string |
| An `Arena.Scratch` state passed by reference that is a `ref struct` | Error ZERO006, naming the callback | Pass the `ref struct` by value |
| `[<Safety>]` on an `inline` function | Compile error (FS3151) | Drop `inline` |
| A call to an `unsafe` member with no mark | Warning ZERO007, in every build | `[<Safety "...">]` or `[<RequiresUnsafe>]` |
| Exporting a private or generic function, or one with a `bool` or a `char` | Error ZERO005, naming it | Public functions in a module, with numbers, pointers and structs of those |
| A feature switch getter F# can inline | Warning ZERO031 | `[<NoCompilerInlining>]` on `get` |
| C#'s interpolated string handlers (`Str.Format(arena, $"...")`, `text.Append($"...")`) | F# can't use them | `Arena.Sprintf`; append the pieces |
| Thoth.Json's `Uri`, `bigint` and enum codecs | Not there | |
| `task`, `async` and `MailboxProcessor` on WebAssembly | Not there: WebAssembly has no fibers | |
| A type provider whose package has no zero03 runtime library | Doesn't work in a zero project | [Use a type provider](#use-a-type-provider) says what it needs |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The examples on this page are SDK test projects in `sdk/test/fixtures/` (`fstoplevel`, `fsapp`,
  `fsprintf`, `fsprintf-scope`, `fscollections`, `fsthoth`, `fsbuilders`, `fsdecimal`, `fsmemory`,
  `fsunsafe`, `fscatch`, `fs-with-libs`, `fsnativefeature`, `fsnativelib`); most have an
  `expected.txt` with what they print.
- `sdk/test/fixtures/fs-must-not-compile/` holds one program per way out of a scratch callback, and
  the SDK's tests check that the build refuses each.
- `Thoth.Json.dll` is made from Thoth's source in `fsharp/thoth/`.
- The C64 game is `samples/Paddles.fs`, and the language model that measured `let mutable` is
  `samples/C64Llm`.
- `fsharp/README.md` says what the F# libraries are made of and how an F# program is built.
