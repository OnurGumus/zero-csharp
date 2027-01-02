---
title: Which F# features work
index: 2
---

# Which F# features work

Before you write or port an F# program, you probably want to know what will compile. The short answer is
that most of the language works, and gives the same results as in .NET. This page shows the parts people
ask about, with their output. After that comes [a table of what is missing](#what-isnt-supported), the
message the build gives for each, and what to use instead.

| Works as in .NET | Where to read more |
|---|---|
| Records, unions, tuples, options, pattern matching, active patterns, closures | |
| `printf` and its family, interpolated strings | [below](#print-with-printf) |
| `List`, `Array`, `Seq`, `Map`, `Set`, `String`, `ResizeArray` | [below](#use-lists-sequences-maps-and-sets) |
| Computation expressions, also your own | [below](#write-computation-expressions) |
| `lazy`, `decimal`, `lock` | [below](#delay-a-value-with-lazy) |
| `task`, `async`, `MailboxProcessor` | [F# async, tasks and agents](fsharp-async-and-agents.html) |
| Typed quotations and splicing at build time | [below](#compile-quotations-at-build-time) |
| Reflection, for types you name | [Use reflection](../guides/generated-code/use-reflection.html) |

One difference applies to all of them. There is no garbage collector, so the objects these features make
stay in memory until the program ends, unless you free them yourself.
[Free memory in F#](fsharp-memory.html) explains when that matters and what to do.

## Compile quotations at build time

If a function always runs the same number of steps, you can build those
steps into the function. The compiler on the build machine creates the
quotation. The target gets ordinary F# code, even on the C64.

In the project, opt in on the file that contains the quotations.

```xml
<Compile Include="Kernel.fs" ZeroQuotations="true" />
```

**Only enable this for code you trust.** The SDK runs the argument of each
`ZeroQuotation.compile` binding on the build machine with the permissions of
the build. Keep the generator deterministic. An incremental build tracks the
source files and compilation symbols, so a change to an external file or an
environment variable alone won't cause it to run again.

In `Kernel.fs`, use a module-level `let` for each quotation. The expression
between `<@` and `@>` describes code to run on the target. The `%` operator
inserts an earlier quotation into a later one.

<!-- sample: sdk/test/fixtures/fsquotations/Kernel.fs splice -->
```fsharp no-check reason="ZeroQuotation.compile is expanded by the SDK test fsharp_quotations"
module Kernel

open System.Runtime.CompilerServices

let step = ZeroQuotation.compile <@ fun x -> 3 * x + 1 @>

[<MethodImpl(MethodImplOptions.NoInlining)>]
let run =
    ZeroQuotation.compile <@ fun x -> (%step) ((%step) ((%step) x)) @>
```

The target can call `run 1` and get `40`. It can also call `step 1` and get
`4`. The attribute keeps `run` visible in the test program's symbol table.
You can omit it in your own code.

A generator can build a larger quotation. Here `repeat` runs during the
build. The resulting function applies the step five times, so `five 1`
returns `364`.

<!-- sample: sdk/test/fixtures/fsquotations/Kernel.fs repeat -->
```fsharp no-check reason="ZeroQuotation.compile is expanded by the SDK test fsharp_quotations"
let five =
    ZeroQuotation.compile (
        let rec repeat n =
            if n = 0 then <@ fun (x: int) -> x @>
            else <@ fun x -> (%step) ((%(repeat (n - 1))) x) @>
        repeat 5)
```

Within a generator you have F# Interactive, with
`Microsoft.FSharp.Quotations` open, and earlier marked bindings in the same
module and file. Put helper functions inside the argument to
`ZeroQuotation.compile`. Other declarations and `open` directives in the
file belong to the target. Pass runtime values as lambda arguments.

The generated code supports `int` and `bool` values, functions of those
types, local `let` bindings, direct application of spliced lambdas,
`if`, comparisons, Boolean logic and unchecked `+`, `-` and `*`.
[ZERO044](../reference/zero-messages.html) reports errors in the generator
or unsupported expressions. You can inspect the generated file under
`obj/Release/zero03/zero-quotations/` after a Release build.

This syntax works with the Zero SDK, including `ZeroTarget=dotnet`.
Design-time builds skip evaluation, so an editor may flag the marker.
Zero mode has no runtime `Expr` objects or quotation evaluator.

## Print with printf

`printf`, `printfn`, `eprintfn`, `sprintf`, `failwithf` and interpolated strings work, with widths, flags
and precision:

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

```text
Hello, zero! 42
   42|42   |00042|+42|ff|FF|10|101
-7 ffffffff 3000000000
3.141590 2.50 1.234568e+004 0.0001 1e+20
z true 3 2.5
a--7
interpolated 42 and 84 and zero
```

The format you will miss is `%A`, which prints any value. It works by reflection, and the compiler refuses
it with error FS0741, even in a project that turns reflection on. For a record, a union or an option, use
`%O`, which calls `ToString`. `printfn "%O" { A = 1; B = "x" }` prints `{ A = 1; B = x }`. To print a value
in a form of your own, [walk its fields with a generated shape](../guides/generated-code/walk-a-type-without-reflection.html).

### Write your own function that takes a format

Sometimes you want a function of your own that takes a format and its values, such as a `log`. Mark it
`inline`. The compiler then builds the code for the arguments at each call, where it knows their types:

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

## Use lists, sequences, maps and sets

The `List`, `Array`, `Seq`, `Map`, `Set` and `String` modules have FSharp.Core's functions. This example
filters a list, adds up a field, and looks up a name in a map:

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

Use `dict` or `readOnlyDict` to look up values by key. The last value for a repeated key
wins. A `Map` also implements `IDictionary` and `IReadOnlyDictionary`. Writing through
the dictionary interface raises `NotSupportedException`. Choose `HashIdentity.Structural`
to compare keys such as arrays by their contents or `HashIdentity.Reference` to compare
objects by identity. `ComparisonIdentity.FromFunction` makes an ordering from a function.

List slices include both endpoints. For `xs = [1; 2; 3; 4]`, `xs[1..2]` gives `[2; 3]`.
With the preview language version, `xs[^0]` gives `4`. To change one position in a copy,
use `updateAt`, `insertAt` or `removeAt`. The `Seq` versions read the source as you go.
When `Seq.map2` or `Seq.map3` opens multiple sources in an SDK build and a later
source fails to open, zero disposes the enumerators it already opened.

Use `randomChoices` for draws with replacement and `randomSample` to draw different
positions. Pass a seeded `System.Random` to the `With` versions for repeatable results,
or supply numbers in `[0, 1)` to the `By` versions. `Array.randomShuffleInPlace` changes
the input. `Array.Parallel` uses the library's [parallel loop](../guides/concurrency/use-threads.html#run-a-loop-on-every-processor)
on targets with worker threads. Keep shared writes out of the callbacks.

`Option.ofNullable` and `Option.toNullable` convert between a .NET nullable value
and an option. `ValueOption` has the same pair. Use `defaultIfNull` for a fallback,
or `nonNull` if a null is an error. The math functions include `asin`, `acos`, `atan`,
`sinh`, `cosh` and `tanh`.

Sequence expressions are lazy, as in .NET: each item is made when somebody asks for it. They can contain
`yield!`, loops, `use` and `try ... finally`. The example has all of them:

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

Reading `numbers` to the end gives 1 to 8, then prints `finally` and `dispose r`. `countdown 3` gives
3, 2, 1. List and array comprehensions work the same way, and so do ranges of any number type and of
`char`.

`ResizeArray` is .NET's `List<T>`, as in FSharp.Core. `Dictionary` and `HashSet` come from
`System.Collections.Generic`. Reading an item of a list with `list.[i]` needs SDK 0.22.0 or later.

## Write computation expressions

A computation expression is a block such as `option { ... }`, whose `let!` and `return` call methods of a
builder object. You can write your own builders. `let!`, `and!`, `return`, `yield`, `for`, `while`, `use`,
`try ... finally` and custom operations all work. This builder stops at the first `None`:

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

`addDigits '3' '4'` is `Some 7`, and `addDigits '3' 'x'` is `None`.

Each `let!` makes a closure, an object that holds the rest of the block, and passes it to `Bind`. In a loop
that runs for long, free those closures with [an arena](fsharp-memory.html).

## Delay a value with lazy

`lazy` works a value out the first time it is read and then keeps it. `Force()` and `.Value` both read it:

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

The rules are .NET's. Several threads can read the value: the first one runs the expression, and the others
wait for it. If the expression raises an exception, later reads raise the same one again. Reading the value
inside its own expression raises `InvalidOperationException`.

## Count money with decimal

A `float` can't hold 0.1 exactly, so amounts of money are usually `decimal`. It has up to 28 digits after the
point, rounds halves to the even digit, and gives the same results as .NET. `%M` prints a decimal as it is,
and `%.2f` rounds it to two digits:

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

<a id="whats-missing"></a>
<a id="what-isnt-supported"></a>

## What is missing, and what to use instead

### Language and core library

| What | What happens | Use instead |
|---|---|---|
| `%A` in a format | Error FS0741 | `%O`, or print the fields yourself |
| Rectangular arrays and `Array2D`, `Array3D`, `Array4D` | Indexing and the modules are unavailable | Use an array of arrays |
| F# quotations and `FSharpType` | The compiler needs types that zero lacks | [Generate metadata for named types](../guides/generated-code/use-reflection.html) |
| `AggregateException` | Waiting raises the exception itself | [Handle the exception](fsharp-async-and-agents.html#what-differs-from.net) |
| `task`, `async` and `MailboxProcessor` on WebAssembly | Not there, because WebAssembly has no [fibers](../reference/glossary.html#fiber) | |
| Casting an array of arrays, such as `string[][]` to `obj[][]` | Ends the program. `string[]` to `obj[]` works | |
| Thoth.Json's `Uri`, `bigint` and enum codecs | Not there | |

### Packages and native code

| What | What happens | Use instead |
|---|---|---|
| A NuGet package built for .NET | Restore refuses it with NU1202 | A zero library ([Use libraries in F#](fsharp-libraries.html#use-libraries-in-f)) |
| A type provider whose package has no zero03 library | It doesn't work in a zero project | [What a provider needs](fsharp-libraries.html#use-a-type-provider) |
| Exporting a private or generic function, or one with a `bool` or a `char` | Error ZERO005, with its name | A public function in a module, with numbers, pointers and structs of those ([Use F# with C code](fsharp-libraries.html#use-f-with-c-code)) |
| A feature switch whose getter F# can inline | Warning ZERO031 | `[<NoCompilerInlining>]` on `get` ([Leave out a C file](fsharp-libraries.html#call-a-native-source)) |

### Spans, arenas and unsafe calls

You meet these only when you use the library's memory functions.

| What | What happens | Use instead |
|---|---|---|
| Returning a list, a record, a closure or a struct with a string in it from `arena frame { }` | Error FS0041 | Return a number, a struct of numbers or a string ([Free memory in F#](fsharp-memory.html)) |
| An F# list in a `Temporary` scope, and in SDK 0.28.0 and earlier also `printfn` and `sprintf` | Error ZERO036: the build can't check it | `arena frame { }` ([When to use a temporary scope](fsharp-memory.html#temporary-scopes)) |
| A call to an `unsafe` member without a mark | Warning ZERO007 in every build | `[<Safety "...">]` or `[<RequiresUnsafe>]` ([Mark unsafe calls in F#](fsharp-safety.html)) |
| `[<Safety>]` on an `inline` function | Error FS3151 | Drop `inline` |
| Passing a span to `Arena.Scratch` by reference | Error ZERO006, with the callback's name | Pass it by value ([Use scratch memory in F#](fsharp-memory.html#use-scratch-memory-in-f)) |
| Calling `Span.stackalloc` inside a `with` or `finally` handler | Error ZERO015, because the compiled code isn't valid | Bind the span with a `let` of its own before the `try`, or use it in a separate function that isn't inlined |
| Boxing a span, as `span.GetType()` does | Error ZERO015: `A method of the program has code the native compiler can't compile (invalid IL), ...` | |
| C#'s interpolated string handlers, `Str.Format(arena, $"...")` and `text.Append($"...")` | F# can't use them | `Arena.Sprintf` ([Free memory in F#](fsharp-memory.html#a-string-you-keep-for-a-while)), or append the pieces one by one |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples are the SDK test projects `fsprintf`, `fscollections`, `fscoreapis`, `fsbuilders` and `fsdecimal` in
`sdk/test/fixtures/`. Each has an `expected.txt` with what it prints, compared with .NET's F#.
