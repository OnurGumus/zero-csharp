---
title: Use JSON documents
index: 5
---

# Use JSON documents

[Utf8JsonReader](read-and-write-json.html) goes through JSON once, front to back, a token at a time.
That is the fastest way, but code that wants `"name"` before it has seen the rest, looks things up
again and again, or changes the document and writes it back needs the document kept. .NET has two
ways to keep it, and both are here with .NET's API, `using System.Text.Json;` and
`using System.Text.Json.Nodes;`:

```text
JsonDocument, JsonElement    the text, read once; look at it in any order, can't change it
JsonNode, JsonObject, ...    a tree of objects; change it, build one in code, write it again
```

`samples/JsonDocuments.cs` and `samples/JsonNodes.cs` run every example below. Text that isn't JSON
throws `JsonException`, as with the reader (see
[Text that isn't JSON](read-and-write-json.html#text-that-isnt-json)).

## Look at a whole document: JsonDocument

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
    """)!;
root["born"] = 1816;
root["tags"]!.AsArray().Add("poetry");
root["home"]!["street"] = "St James's Square";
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
string? city = (string?)root["home"]!["city"];
int born = (int)root["born"]!;
int tags = root["tags"]!.AsArray().Count;
Console.WriteLine($"{city} {born} {tags}");
Console.WriteLine(root["missing"] is null);
Console.WriteLine(root["tags"]![1]!.GetPath());
Console.WriteLine(root["home"]!["street"]!.GetPath());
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
book["tags"]!.AsArray().Insert(0, "novel");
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

## What differs from .NET

- `JsonDocument`'s `Dispose` frees nothing (see above). `JsonElement.ValueEquals` with a span on a
  `null` value is false; .NET answers true for a `default` span, which zerocore can't tell from an
  empty one.
- `JsonNode`'s `JsonValue.Create<T>`, `Add<T>` and `ReplaceWith<T>` take numbers, strings, `bool`,
  `char`, `JsonElement` and nodes; .NET serializes any other type, which needs reflection here. No
  `DateTime`, `DateTimeOffset` or `Guid` conversions, and no `ParseAsync`.

`scripts/json-check` compares `JsonDocument` with .NET 11's over millions of random documents: every
element's answers, and the message of every exception.

See also: [Read and write JSON](read-and-write-json.html), and for F#,
[Thoth.Json](../fsharp/write-fsharp.html#read-and-write-json-with-thoth.json).
