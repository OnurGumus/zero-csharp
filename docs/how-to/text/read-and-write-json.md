---
title: Read and write JSON
index: 4
---

# Read and write JSON

A reader wants to know when Ada was born. You receive this record.

```json
{"name":"Ada","born":1815,"tags":["math","poetry"]}
```

Look for the property named `born`, then read the next number. You can
stop at `1815` without storing the tags. This still works if the sender
puts the tags first or spreads the record over several lines.

A **token** is one meaningful piece of JSON, such as a property name, a
number or the start of an array. `Utf8JsonReader` gives you one at a time.
`Utf8JsonWriter` does the reverse. You give it a string as a value and it
takes care of quoting it, even when the value itself contains quotes.

Use `System.Text.Json` in both zero mode and .NET. `samples/Json.cs`
runs the examples and `samples/JsonErrors.cs` exercises the errors.
For XML, see [Read and write XML](read-and-write-xml.html).

Which of .NET's JSON APIs to use, and where each is:

| In .NET | Here |
|---|---|
| `Utf8JsonWriter`, `Utf8JsonReader` | the same, on this page |
| `JsonDocument`, `JsonElement`, `JsonNode` | the same: [Use JSON documents](use-json-documents.html) |
| `JsonSerializer.Serialize(value)` | requires a generated `[JsonSerializable]` context. See [Turn objects into JSON and back](serialize-json.html) |
| F#: `JsonSerializer`, FSharp.SystemTextJson | Thoth.Json, which comes with the SDK: [Read and write JSON with Thoth.Json](../fsharp/write-fsharp.html#read-and-write-json-with-thoth.json) |

Trace the reader through the first five tokens. The opening brace counts
as one. The fourth token is the name `born` and the fifth is its value.
Depth tells you how far inside the document you are.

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
look at the document in its own order instead, `JsonDocument` reads it once and keeps it, and
`JsonNode` lets the code change it: see [Use JSON documents](use-json-documents.html).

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
Exception? error = Catch.Run(() =>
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

A throw ends the program unless a [`Catch.Run`](../errors/recover-from-errors.html) is waiting for it.

## What differs from .NET

- The reader takes the whole document as one span, not a `ReadOnlySequence`, and not in pieces.
- The writer has no `FlushAsync`, `DisposeAsync` or `JsonEncodedText`.
- `JavaScriptEncoder` has .NET's two ready-made encoders but no way to make another.
- On .NET, the reader's exception is a `JsonReaderException`, an internal type derived from
  `JsonException`, with the same message.

`scripts/json-check` compares the reader, the writer and `JsonDocument` with .NET 11's over millions
of random documents and writer calls, right and wrong: the bytes written, every token's type, position
and text, the values read, every element's answers, and the message of every exception.
