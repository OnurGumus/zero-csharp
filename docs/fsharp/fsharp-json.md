---
title: Read and write JSON in F#
index: 5
---

# Read and write JSON in F#

You have JSON text and want an F# record, or the other way round. This page does both with
[Thoth.Json](https://thoth-org.github.io/Thoth.Json/), an F# library where you describe the JSON with
ordinary functions. It comes with the SDK, so there is nothing to add to your project.

Why not `System.Text.Json`'s `JsonSerializer`? Here, it works only with code that a
[source generator](../guides/generated-code/generate-code-at-build-time.html) writes during the build, and that
generator reads C# types. It never sees your F# records. Thoth needs neither reflection nor generated
code.

## Read a record

A **decoder** is a value that says how to turn JSON into an F# type. This one reads an object with two
numbers. The **encoder** below it goes the other way, from the record to JSON:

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

`get.Required.Field "x" Decode.int` means: the object must have a field `x`, and it must be a whole number.
Give the decoder and the text to `Decode.fromString`:

```fsharp no-sample no-check reason="run with the SDK by hand"
match Decode.fromString point """{"x":1,"y":2}""" with
| Ok p -> printfn "x is %d, y is %d" p.X p.Y
| Error message -> printfn "%s" message
```

```text
x is 1, y is 2
```

The result is a `Result`, because text from outside can always be wrong. You decide what happens then, and
the program goes on. No exception is raised.

## See what was wrong

The `Error` case has a message that says where in the document the problem is and what was expected. Here
`x` is a string and `y` is missing:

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

`$` stands for the whole document, so `$.x` is the field `x` in it.

## Write a record

`Encode.toString` turns the encoder's result into text. The number is the indentation. With 0 everything is on
one line:

```fsharp no-sample no-check reason="run with the SDK by hand"
printfn "%s" (Encode.toString 0 (encodePoint { X = 1; Y = 2 }))
printfn "%s" (Encode.toString 2 (encodePoint { X = 1; Y = 2 }))
```

```text
{"x":1,"y":2}
{
  "x": 1,
  "y": 2
}
```

## Process one point at a time

In zero mode, reading and writing a point makes objects that stay in memory. If you
process many points with known fields, you can free those objects after each call.
The SDK cannot check the callbacks in `Decode.fromString` inside a temporary scope.
For the `Pos` record above, read the fields with `JsonDocument` and write them with
`Utf8JsonWriter`. Use this version for valid input. Use the decoder above if you
need an error message for a missing field or a wrong type.

This needs a newer build than SDK 0.27.0. Open `System`, `System.Buffers`, `System.Text`
and `System.Text.Json`.

<!-- sample: sdk/test/fixtures/temporaryserializer/Program.fs point -->
```fsharp no-check reason="the temporary_json_serializer SDK test builds and runs it"
let printPoint (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let root = doc.RootElement
    let p =
        { X = root.GetProperty("x").GetInt32()
          Y = root.GetProperty("y").GetInt32() }
    let output = ArrayBufferWriter<byte>()
    use writer = new Utf8JsonWriter(output)
    writer.WriteStartObject()
    writer.WriteNumber("x", p.X)
    writer.WriteNumber("y", p.Y)
    writer.WriteEndObject()
    writer.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
    p.X
```

Given `{"y":2,"x":1}`, the function prints `{"x":1,"y":2}` and returns `1`.
The integer can leave the [temporary scope](../memory/temporary/temporary-scopes.html).
The document, record, writer, buffer and output string are freed together.

## Lists, optional fields and nested records

Decoders are values, so you build larger ones from smaller ones. This record has a list of points and a note
that may be missing. `Decode.list point` uses the decoder from above for each item, and `get.Optional` gives
`None` when the field isn't there:

```fsharp no-sample no-check reason="run with the SDK by hand"
type Route =
    { Name: string
      Note: string option
      Stops: Pos list }

let route: Decoder<Route> =
    Decode.object (fun get ->
        { Name = get.Required.Field "name" Decode.string
          Note = get.Optional.Field "note" Decode.string
          Stops = get.Required.Field "stops" (Decode.list point) })

let text = """{"name":"home","stops":[{"x":1,"y":2},{"x":3,"y":4}]}"""
match Decode.fromString route text with
| Ok r ->
    printfn "%s: %d stops, note: %b" r.Name r.Stops.Length r.Note.IsSome
| Error message -> printfn "%s" message
```

```text
home: 2 stops, note: false
```

## A union

JSON has no unions, so a field usually says which case it is. Read that field first, and choose the decoder
for the rest with `Decode.andThen`:

```fsharp no-sample no-check reason="run with the SDK by hand"
type Shape =
    | Circle of radius: float
    | Square of side: float

let shape: Decoder<Shape> =
    Decode.field "type" Decode.string
    |> Decode.andThen (function
        | "circle" ->
            Decode.field "radius" Decode.float |> Decode.map Circle
        | "square" ->
            Decode.field "side" Decode.float |> Decode.map Square
        | other -> Decode.fail ("Unknown shape: " + other))
```

`{"type":"circle","radius":1.5}` gives `Circle 1.5`. For `{"type":"star"}` you get the message you wrote in
`Decode.fail`, after a line that says where it happened.

## Dates and identifiers

`Codec.guid`, `Codec.datetimeOffset` and `Codec.timespan` read and write these values. A codec is a decoder
and an encoder in one. For a `DateTime`, `Decode.datetimeUtc` converts a timestamp to UTC, and
`Decode.datetimeLocal` follows the rules of
[`DateTime.TryParse`](../guides/system/work-with-dates-and-times.html#read-a-date-from-text).

## Use the same code on .NET

The names are those of the packages Thoth.Json.Core and Thoth.Json.System.Text.Json. A .NET project that
references these two packages compiles the same source. Two things differ in zero mode:

- There are no codecs for `Uri`, `bigint` and enums.
- `Decoder<'T>` works only with the library's own JSON type, `JsonElement`. In Thoth it is generic, so that other
  JSON libraries can be used. You notice this only if you write a JSON backend for Thoth yourself.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`Thoth.Json.dll` is made from Thoth's own source in `fsharp/thoth/`. Decoding runs on the library's
`JsonDocument`, and encoding on its `Utf8JsonWriter`. The SDK test project is `sdk/test/fixtures/fsthoth`; it
compares the output with .NET's. The `temporary_json_serializer` SDK test runs
`printPoint` in `sdk/test/fixtures/temporaryserializer/Program.fs`.
