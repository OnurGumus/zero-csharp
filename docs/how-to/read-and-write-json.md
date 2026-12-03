---
title: Read and write JSON
index: 34
---

# Read and write JSON

Configuration files, web APIs and messages between programs are mostly JSON. Building it by gluing
strings together goes wrong at the first quote or newline inside a value, and taking it apart with
`IndexOf` breaks on the first document laid out differently. `lib/Json.cs` has .NET's
`System.Text.Json` reader and writer, `Utf8JsonReader` and `Utf8JsonWriter`, which get both right.
Code written against them compiles here and on .NET alike, with `using System.Text.Json;`.
`samples/Json.cs`, `samples/JsonDocuments.cs` and `samples/JsonNodes.cs` run every example below, and
`samples/JsonErrors.cs` the errors. For XML, see [Read and write XML](read-and-write-xml.html).

Both work on UTF-8 bytes, one token at a time. Neither builds the document in memory first:

```text
{"name":"Ada","born":1815,"tags":["math","poetry"]}
││      │     │      │    │      ││      │       ││
││      │     │      │    │      ││      │       │└ EndObject, depth 0
││      │     │      │    │      ││      │       └ EndArray, depth 1
││      │     │      │    │      ││      └ String "poetry", depth 2
││      │     │      │    │      │└ String "math", depth 2
││      │     │      │    │      └ StartArray, depth 1
││      │     │      │    └ PropertyName "tags", depth 1
││      │     │      └ Number 1815, depth 1
││      │     └ PropertyName "born", depth 1
││      └ String "Ada", depth 1
│└ PropertyName "name", depth 1
└ StartObject, depth 0
```

The writer is called once per token, and the reader returns one per `Read`. When the code wants to
look at the document in its own order instead, `JsonDocument` reads it once and keeps it
([Look at a whole document](#look-at-a-whole-document)), and `JsonNode` lets the code change it
([Change a document](#change-a-document-jsonnode)). To turn whole objects into JSON and back,
see [Turn objects into JSON and back](serialize-json.html) (`JsonSerializer`).

## Write

A `Utf8JsonWriter` writes to an `IBufferWriter<byte>`, such as an `ArrayBufferWriter<byte>`, or to a
`Stream`:

<!-- sample: samples/Json.cs write -->
```csharp
var output = new ArrayBufferWriter<byte>();
using (var json = new Utf8JsonWriter(output))
{
    json.WriteStartObject();
    json.WriteString("name", "Ada");
    json.WriteNumber("born", 1815);
    json.WriteStartArray("tags");
    json.WriteStringValue("math");
    json.WriteStringValue("poetry");
    json.WriteEndArray();
    json.WriteEndObject();
} // Dispose hands the text to output
Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
```

```text
{"name":"Ada","born":1815,"tags":["math","poetry"]}
```

The text collects in the writer until `Flush`, or `Dispose` at the end of the `using`, hands it to the
output; before that, `output` is empty. Each call checks that the result stays JSON: a value in an
object with no property name before it, an end with no start, or a second value at the top level
throws `InvalidOperationException`, with .NET's message. The writer's buffer and the
`ArrayBufferWriter`'s array come from wherever objects come from, which can be an arena.

Options set the layout and how strings are escaped:

<!-- sample: samples/Json.cs options -->
```csharp
var pretty = new JsonWriterOptions { Indented = true, NewLine = "\n" };
var relaxed = new JsonWriterOptions
{
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};
foreach (JsonWriterOptions options in new[] { pretty, relaxed })
{
    var text = new ArrayBufferWriter<byte>();
    using (var json = new Utf8JsonWriter(text, options))
    {
        json.WriteStartObject();
        json.WriteString("note", "say \"hi\" <b>");
        json.WriteNumber("ratio", 0.5);
        json.WriteEndObject();
    }
    Console.WriteLine(Encoding.UTF8.GetString(text.WrittenSpan));
}
```

```text
{
  "note": "say \u0022hi\u0022 \u003Cb\u003E",
  "ratio": 0.5
}
{"note":"say \"hi\" <b>","ratio":0.5}
```

The default encoder escapes everything outside printable ASCII, and the characters HTML gives a
meaning to, so the text can go into a web page as it is. `UnsafeRelaxedJsonEscaping` escapes only what
JSON requires (and characters that would be invisible), which is easier to read but not safe to put
into HTML. Numbers are written as .NET writes them: as few digits as read back to the same value
(`0.1`, `1E+20`), and a `decimal` with its scale (`1.50`).

## Read

A `Utf8JsonReader` reads a whole document from a span. It is a `ref struct`, so it lives on the stack
and allocates nothing while it reads; `ValueSpan` points into the text. To pick out properties, read
until a `PropertyName`, compare it with `ValueTextEquals`, and `Read` once more for its value:

<!-- sample: samples/Json.cs read -->
```csharp
byte[] document = Encoding.UTF8.GetBytes(
    "{\"name\":\"Ada\",\"born\":1815,\"tags\":[\"math\",\"poetry\"]}");
var reader = new Utf8JsonReader(document);
while (reader.Read())
{
    if (reader.TokenType != JsonTokenType.PropertyName)
        continue;
    if (reader.ValueTextEquals("name"))
    {
        reader.Read();
        Console.WriteLine($"name: {reader.GetString()}");
    }
    else if (reader.ValueTextEquals("born"))
    {
        reader.Read();
        Console.WriteLine($"born: {reader.GetInt32()}");
    }
    else
    {
        reader.Skip(); // to the end of the value: here, the array
    }
}
```

```text
name: Ada
born: 1815
```

`Skip` on a property name moves to its value, past everything inside it if it is an object or an
array, so the loop never looks at what it doesn't want. `GetString` unescapes the text and makes a
string; `ValueTextEquals` and `CopyString` compare and copy without one.

The number getters follow .NET's rules. `GetInt32`, `GetInt64` and the other integer getters take
only whole numbers that fit: `1.5`, `1e2` and `99999999999` (as an `int`) are a `FormatException`, and
`TryGetInt32` returns false for them instead. `GetDouble` takes any number (too large is infinity),
and `GetDecimal` keeps the scale (`1.50` stays `1.50`).

`JsonReaderOptions` lets the reader take more than strict JSON: comments, skipped or returned as
`Comment` tokens, a comma after the last item, several values one after another, and a depth limit
other than 64.

## Look at a whole document

The reader goes through a document once, front to back. Code that wants `"name"` before it has seen
the rest, or that looks up the same things again and again, needs the document kept. `JsonDocument`
reads it once with a `Utf8JsonReader` and keeps the bytes, plus a row for every token: where it is,
what it is, and for an object or array how many items it has and where it ends. A `JsonElement` is a
document and a row number:

```text
{"name":"Ada","tags":["math","poetry"]}
row 0  StartObject   2 properties, ends at row 8  <- RootElement
row 1  PropertyName  "name"
row 2  String        "Ada"                        <- GetProperty("name")
row 3  PropertyName  "tags"
row 4  StartArray    2 elements, ends at row 7    <- GetProperty("tags")
row 5  String        "math"                       <- GetProperty("tags")[0]
row 6  String        "poetry"
row 7  EndArray
row 8  EndObject
```

Finding a property walks the rows; a string or number is read from the bytes only when asked for.

<!-- sample: samples/JsonDocuments.cs parse -->
```csharp
string text = """
    {
      "name": "Ada",
      "born": 1815,
      "ratio": 0.5,
      "poet": false,
      "tags": ["math", "poetry"],
      "parents": { "father": "Byron", "mother": null }
    }
    """;
using JsonDocument document = JsonDocument.Parse(text);
JsonElement root = document.RootElement;
Console.WriteLine(root.GetProperty("name").GetString());
Console.WriteLine(root.GetProperty("born").GetInt32() + 1);
Console.WriteLine(root.GetProperty("tags")[1].GetString());
JsonElement parents = root.GetProperty("parents");
Console.WriteLine(parents.GetProperty("father").GetString());
```

```text
Ada
1816
poetry
Byron
```

`EnumerateObject` and `EnumerateArray` go through an object's properties or an array's elements in
order, and `ValueKind` says what each value is:

<!-- sample: samples/JsonDocuments.cs kind -->
```csharp
static string Kind(JsonElement value) => value.ValueKind switch
{
    JsonValueKind.Object => "object",
    JsonValueKind.Array => $"array of {value.GetArrayLength()}",
    JsonValueKind.String => $"string \"{value.GetString()}\"",
    JsonValueKind.Number => $"number {value.GetRawText()}",
    JsonValueKind.True or JsonValueKind.False => "bool",
    _ => "null",
};
```

<!-- sample: samples/JsonDocuments.cs walk -->
```csharp
foreach (JsonProperty property in root.EnumerateObject())
    Console.WriteLine($"{property.Name}: {Kind(property.Value)}");
```

```text
name: string "Ada"
born: number 1815
ratio: number 0.5
poet: bool
tags: array of 2
parents: object
```

`GetProperty` throws `KeyNotFoundException` for a name the object doesn't have, and the number getters
throw `FormatException` for a number that doesn't fit; the `Try` forms return false instead:

<!-- sample: samples/JsonDocuments.cs try -->
```csharp
if (root.TryGetProperty("died", out JsonElement died))
    Console.WriteLine($"died {died.GetInt32()}");
else
    Console.WriteLine("no date of death");
bool small = root.GetProperty("born").TryGetByte(out byte _);
Console.WriteLine($"born fits a byte: {small}");
```

```text
no date of death
born fits a byte: False
```

A value can be written again with a `Utf8JsonWriter`, which lays it out its own way:

<!-- sample: samples/JsonDocuments.cs write -->
```csharp
var output = new ArrayBufferWriter<byte>();
using (var writer = new Utf8JsonWriter(output))
    parents.WriteTo(writer);
Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
```

```text
{"father":"Byron","mother":null}
```

`GetRawText` gives the value's text exactly as the document has it, and an element is only good
while its document is: after `Dispose`, using it throws `ObjectDisposedException`. `Clone` makes a
copy that has a document of its own:

<!-- sample: samples/JsonDocuments.cs clone -->
```csharp
JsonElement kept;
using (JsonDocument temporary = JsonDocument.Parse("[1, {\"a\": [2, 3]}]"))
    kept = temporary.RootElement[1].Clone();
Console.WriteLine(kept.GetProperty("a")[1].GetInt32());
```

```text
3
```

`JsonElement.DeepEquals` compares two values by what they mean, not how they are written: numbers by
value (`10` is `1e1`), strings after their escapes, objects whatever the order of their properties:

<!-- sample: samples/JsonDocuments.cs deep -->
```csharp
using JsonDocument one = JsonDocument.Parse("{\"x\": 1, \"y\": [10, 0.5]}");
using JsonDocument two = JsonDocument.Parse("{\"y\": [1e1, 5E-1], \"x\": 1.0}");
Console.WriteLine(JsonElement.DeepEquals(one.RootElement, two.RootElement));
```

```text
True
```

`JsonDocumentOptions` skips comments and allows a comma after the last item, and
`JsonDocument.ParseValue` takes the next value from a reader that is in the middle of a larger
document. The document's bytes and rows come from wherever objects come from, which can be an arena,
so `Dispose` gives nothing back: it is there so the same code runs on .NET, where it returns pooled
memory.

## Change a document: JsonNode

A `JsonDocument` can't be changed: it is the text, read. To change a document, or to build one in
code without a writer's start and end calls, `JsonNode` parses it into objects that can be edited:
a `JsonObject` for each object, a `JsonArray` for each array and a `JsonValue` for the rest. Each
knows its parent, so a change is just an assignment, and `ToJsonString` writes the tree again:

<!-- sample: samples/JsonNodes.cs parse -->
```csharp
JsonNode root = JsonNode.Parse("""
    {"name": "Ada", "born": 1815, "tags": ["math"],
     "home": {"city": "London"}}
    """);
root["born"] = 1816;
root["tags"].AsArray().Add("poetry");
root["home"]["street"] = "St James's Square";
root.AsObject().Remove("name");
root["name"] = "Ada Lovelace";
Console.WriteLine(root.ToJsonString());
```

```text
{"born":1816,"tags":["math","poetry"],"home":{"city":"London","street":"St James\u0027s Square"},"name":"Ada Lovelace"}
```

A property that isn't there reads as null rather than throwing, values convert with a cast (or
`GetValue<T>`), and `GetPath` says where a node is:

<!-- sample: samples/JsonNodes.cs read -->
```csharp
string city = (string)root["home"]["city"];
int born = (int)root["born"];
int tags = root["tags"].AsArray().Count;
Console.WriteLine($"{city} {born} {tags}");
Console.WriteLine(root["missing"] is null);
Console.WriteLine(root["tags"][1].GetPath());
Console.WriteLine(root["home"]["street"].GetPath());
```

```text
London 1816 2
True
$.tags[1]
$.home.street
```

Building a document in code is a collection initializer. Numbers, strings and `bool` become
`JsonValue`s by themselves:

<!-- sample: samples/JsonNodes.cs build -->
```csharp
var book = new JsonObject
{
    ["title"] = "Dune",
    ["year"] = 1965,
    ["price"] = 9.5,
    ["tags"] = new JsonArray("sf", "classic"),
    ["sequel"] = null,
};
book["tags"].AsArray().Insert(0, "novel");
var indented = new JsonSerializerOptions { WriteIndented = true };
Console.WriteLine(book.ToJsonString(indented));
```

```text
{
  "title": "Dune",
  "year": 1965,
  "price": 9.5,
  "tags": [
    "novel",
    "sf",
    "classic"
  ],
  "sequel": null
}
```

A node has one parent: to move it, take it out first (`Remove`, `RemoveAt`), or copy it with
`DeepClone`. `JsonNode.DeepEquals` compares two trees by what they mean, as `JsonElement.DeepEquals`
does. Parsed nodes keep the document's text until they are changed: a parsed `5` converts to any
number type that holds it, while `JsonValue.Create(5)` holds an `int` and converts only to `int`,
as on .NET.
## Guids

A `Guid` goes in as a string in the "D" format, and comes back out of one with `GetGuid`, as in .NET:

<!-- sample: samples/Json.cs guids -->
```csharp
using (var json = new Utf8JsonWriter(output))
{
    json.WriteStartObject();
    json.WriteString("id", id);
    json.WriteEndObject();
}
// {"id":"ca761232-ed42-11ce-bacd-00aa0057b223"}
var reader = new Utf8JsonReader(output.WrittenSpan);
reader.Read();
reader.Read();
reader.Read();
Guid back = reader.GetGuid();
```

`GetGuid` takes only that format (either case, escapes undone), as .NET's does: braces, parentheses
or the 32 digits without dashes throw `FormatException`, and `TryGetGuid` says `false` instead.

## Dates

`DateTime` and `DateTimeOffset` go in as ISO 8601 strings and come back out with `GetDateTime` and
`GetDateTimeOffset`, as in .NET:

<!-- sample: samples/Json.cs dates -->
```csharp
using (var json = new Utf8JsonWriter(output))
{
    json.WriteStartObject();
    json.WriteString("utc",
        new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc));
    json.WriteString("istanbul", new DateTimeOffset(
        2026, 12, 1, 12, 30, 0, 500, TimeSpan.FromHours(3)));
    json.WriteEndObject();
}
// {"utc":"2026-12-01T09:30:00Z",
//  "istanbul":"2026-12-01T12:30:00.5+03:00"}
var reader = new Utf8JsonReader(output.WrittenSpan);
reader.Read();
reader.Read();
reader.Read();
DateTime utc = reader.GetDateTime();             // Kind: Utc
reader.Read();
reader.Read();
DateTimeOffset there = reader.GetDateTimeOffset(); // +03:00
```

The writer uses the round-trip "O" format without the fraction's trailing zeros: `Z` for a UTC
`DateTime`, the offset for a local one or a `DateTimeOffset`, nothing for one of no kind. The reader
takes what .NET's does:

```text
  2026-12-01                          a date alone, at midnight
  2026-12-01T09:30                    seconds may be left out
  2026-12-01T09:30:15.123456789       up to 16 fraction digits, 7 kept
  2026-12-01T24:00                    the end of the day: the next one's 00:00
  2026-12-01T09:30Z                   UTC
  2026-12-01T09:30+03:00              an offset: hh:mm, or hh alone
  2026-12-01T09:30-02                 (not +0300: the colon is needed)
```

With `Z`, `GetDateTime` gives a UTC `DateTime`; with an offset, that moment in local time; with
neither, one of no kind. `GetDateTimeOffset` reads a date with neither as local time. Anything
else (a space for the `T`, February 30th, an offset past 14 hours) throws `FormatException`, and
`TryGetDateTime` says `false` instead.

## Text that isn't JSON

Text that isn't JSON throws `JsonException`, whose message says what was wrong and where, as .NET's
does. Lines and positions count from 0, positions in bytes:

<!-- sample: samples/JsonErrors.cs catch -->
```csharp
byte[] broken = Encoding.UTF8.GetBytes("[1,\n 2,\n x]");
Exception error = Catch.Run(() =>
{
    var reader = new Utf8JsonReader(broken);
    while (reader.Read()) { }
});
if (error is JsonException json)
    Console.WriteLine(json.Message);
```

```text
'x' is an invalid start of a value. LineNumber: 2 | BytePositionInLine: 1.
```

A throw ends the program unless a `Catch.Run` is waiting for it (see
[Recover from errors](recover-from-errors.html)). WebAssembly can't jump back to a `Catch.Run`, so
there text that isn't JSON always ends the program.

## What differs from .NET

- The reader takes the whole document as one span, not a `ReadOnlySequence`, and not in pieces.
- The writer has no `FlushAsync`, `DisposeAsync` or `JsonEncodedText`.
- `JavaScriptEncoder` has .NET's two ready-made encoders but no way to make another.
- `JsonNode`'s `JsonValue.Create<T>`, `Add<T>` and `ReplaceWith<T>` take numbers, strings, `bool`,
  `char`, `JsonElement` and nodes; .NET serializes any other type, which needs reflection here. No
  `DateTime`, `DateTimeOffset` or `Guid` conversions, and no `ParseAsync`.
- `JsonDocument`'s `Dispose` frees nothing (see above). `JsonElement.ValueEquals` with a span on a
  `null` value is false; .NET answers true for a `default` span, which zerocore can't tell from an
  empty one.
- On .NET, the reader's exception is a `JsonReaderException`, an internal type derived from
  `JsonException`, with the same message.

`scripts/json-check` compares the reader, the writer and `JsonDocument` with .NET 11's over millions
of random documents and writer calls, right and wrong: the bytes written, every token's type, position
and text, the values read, every element's answers, and the message of every exception.
