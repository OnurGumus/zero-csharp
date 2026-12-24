---
title: Use JSON documents
index: 13
---

# Use JSON documents

You received some JSON and need two or three values from it, or want to change one value and save the
rest as it was. You have no class that matches it and don't want to write one. Load the whole document
into memory, and ask it for values by name.

.NET has two types for this, and both work here:

- `JsonDocument` is for reading. It keeps the text and creates no object for each value.
- `JsonNode` is for changing a document, or for building one in code.

Other tasks have other pages. [Turn objects into JSON and back](serialize-json.html) saves and loads
objects of your own classes. [Read and write JSON piece by piece](read-and-write-json.html) goes
through the text without building a document. The text itself still has to be in memory.

## Look up values: JsonDocument

`JsonDocument.Parse` reads the text, and `RootElement` is the outermost value. `GetProperty` finds a
property of an object, and `[1]` is the second element of an array. The type `JsonElement` stands for
any value in the document, and calls such as `GetString` and `GetInt32` turn it into a .NET value:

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

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System.Text.Json

let text = """
    {
      "name": "Ada",
      "born": 1815,
      "ratio": 0.5,
      "poet": false,
      "tags": ["math", "poetry"],
      "parents": { "father": "Byron", "mother": null }
    }
    """
let document = JsonDocument.Parse(text)
let root = document.RootElement
printfn "%s" (root.GetProperty("name").GetString())
printfn "%d" (root.GetProperty("born").GetInt32() + 1)
printfn "%s" (root.GetProperty("tags").[1].GetString())
let parents = root.GetProperty("parents")
printfn "%s" (parents.GetProperty("father").GetString())
```

```text
Ada
1816
poetry
Byron
```

The types are in `System.Text.Json`. You can ask for the same value again at any time and in any
order, because the document stays in memory.

In C#, `using` calls `Dispose` at the end of the block. After that you can't use the document or its
elements any more: they throw `ObjectDisposedException`. It doesn't free their memory. The next section
does.

### Free the document

The program above reads one document and ends, so it needs nothing more. Most programs read many: one for
each request, message or file. Zero has no garbage collector, so each document and each string from it
would stay in memory until the program ends. Even a document with one name in it leaves about 340 bytes.

Open a [temporary scope](../memory/temporary-scopes.html) before parsing each order. This function
prints the city while the document is alive and returns the order number. For
`{"id":7,"address":{"city":"Oslo"}}` it prints `Oslo` and returns `7`.

**The JSON examples with `Temporary.Open()` need a newer build than SDK 0.27.0.**
With 0.27.0, use the [object scope below](#keep-a-string-with-an-object-scope).

<!-- sample: sdk/test/fixtures/temporaryjson/Program.cs read -->
```csharp
static int PrintCity(string json)
{
    using var scope = Temporary.Open();
    using var order = JsonDocument.Parse(json);
    JsonElement root = order.RootElement;
    JsonElement address = root.GetProperty("address");
    Console.WriteLine(address.GetProperty("city").GetString());
    return root.GetProperty("id").GetInt32();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjson/Program.fs read -->
```fsharp no-check reason="the temporary_json SDK test builds and runs it"
let printCity (json: string) =
    use scope = Temporary.Open()
    use order = JsonDocument.Parse(json)
    let root = order.RootElement
    let address = root.GetProperty("address")
    Console.WriteLine(address.GetProperty("city").GetString())
    root.GetProperty("id").GetInt32()
```

The document closes first. Then the scope frees the document, its rows and the city string.
A `JsonElement` holds a reference to the document, even when you copy it into another variable.
Returning `address` here would leave that reference pointing at freed memory. The SDK stops the
build with `ZERO035`. A number or a Boolean can leave the scope safely.

The SDK checks `Parse` on a string, `RootElement`, `GetProperty` with a string name, array indexing,
`GetArrayLength`, `GetPropertyCount`, `GetString`, `GetRawText`, `GetInt32` and `GetBoolean`. For a
name or index, use a literal or a variable. For other operations such as `EnumerateObject`,
`Clone` or `WriteTo`, use an object scope.

### Keep a string with an object scope

If the caller needs the city string, copy just that string out of an
[object scope](../memory/run-dotnet-code-in-an-arena.html). Give the function an arena to use
again on each call.

<!-- sample: samples/JsonDocuments.cs free -->
```csharp
static string City(Arena work, string json)
{
    Arena.ObjectScope scope;
    // SAFETY: only the copied string leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using JsonDocument order = JsonDocument.Parse(json);
        JsonElement address = order.RootElement.GetProperty("address");
        return scope.CopyOut(address.GetProperty("city").GetString()!);
    }   // the document and its strings are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Text.Json

[<Safety "only the copied string leaves the scope">]
let city (work: Arena) (json: string) =
    arena work {
        use order = JsonDocument.Parse(json)
        let address = order.RootElement.GetProperty("address")
        return address.GetProperty("city").GetString()
    }   // the document and its strings are freed here
```

Make the arena once, before the loop:

<!-- sample: samples/JsonDocuments.cs free-use -->
```csharp
Arena work = Arena.Create(16 * 1024);
string[] orders =
{
    "{\"id\":7,\"address\":{\"city\":\"Oslo\"}}",
    "{\"id\":8,\"address\":{\"city\":\"Rome\"}}",
};
foreach (string order in orders)
    Console.WriteLine(City(work, order));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(16un * 1024un)
let orders =
    [| """{"id":7,"address":{"city":"Oslo"}}"""
       """{"id":8,"address":{"city":"Rome"}}""" |]
for order in orders do
    Console.WriteLine(city work order)
```

```text
Oslo
Rome
```

The document can't leave the function, because its memory is gone then. A number can. A string must be copied
out first: `CopyOut` does that in C#, and `return` in F#. Only these copies stay in memory.

**Calls that use the same arena must run one after another.** If two calls overlap, the first one to end frees
memory that the other still needs, and the program crashes. So give each thread
[an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena), and don't wait for
anything, such as the network, while the scope is open.

**An exception must not leave the scope.** `Parse` and `GetProperty` throw on bad input, and what the scope created
then stays in the arena. If your program should go on after bad JSON, put the
[`Catch.Run`](../errors/recover-from-errors.html) inside the scope and not around it.

The other examples on this page are only parts of such a function. A ⚠️ below an example says so.

### When a value may be missing

`GetProperty` throws `KeyNotFoundException` if the object doesn't have the property, and `GetInt32`
throws `FormatException` if the number doesn't fit. In [zero mode](../../concepts/glossary.html#zero-mode)
an exception ends the program, unless you run the code in a
[`Catch.Run`](../errors/recover-from-errors.html). For JSON from outside, use the calls that begin with
`Try`. They return false instead:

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

A `byte` holds numbers up to 255, so 1815 doesn't fit.

### Go through all properties or elements

`EnumerateObject` gives every property of an object, and `EnumerateArray` every element of an array.
`ValueKind` tells you what a value is:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `GetString`, `GetRawText` and the `$"..."` in `Kind` make a new string each time. Put the loop into a function with an [object scope](#keep-a-string-with-an-object-scope).

</div>

### Keep one value and drop the document

An element belongs to its document. If you need it after `Dispose`, make a copy with `Clone`:

<!-- sample: samples/JsonDocuments.cs clone -->
```csharp
JsonElement kept;
using (JsonDocument temporary = JsonDocument.Parse("[1, {\"a\": [2, 3]}]"))
    kept = temporary.RootElement[1].Clone();
Console.WriteLine(kept.GetProperty("a")[1].GetInt32());
```

It prints `3`.

`Clone` makes a second document. Both documents stay in memory after `Dispose`. If all you need
is the number, read it before the scope closes. For the same input, `[1, {"a": [2, 3]}]`,
this function returns `3` and frees the document on every call.

<!-- sample: sdk/test/fixtures/temporaryjson/Program.cs keep -->
```csharp
static int SecondNumber(string json)
{
    using var scope = Temporary.Open();
    using var doc = JsonDocument.Parse(json);
    return doc.RootElement[1].GetProperty("a")[1].GetInt32();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjson/Program.fs keep -->
```fsharp no-check reason="the temporary_json SDK test builds and runs it"
let secondNumber (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    doc.RootElement.[1].GetProperty("a").[1].GetInt32()
```

### Write a value out again

`GetRawText` gives the text of a value exactly as it is in the document, with its spaces. `WriteTo`
writes the value with a [`Utf8JsonWriter`](read-and-write-json.html), which removes the spaces. Here
`parents` is the element from the first example:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again**, because of the buffer, the writer and the text. Put it into a function with an [object scope](#keep-a-string-with-an-object-scope), and return the text with `CopyOut`.

</div>

### Compare two values

`JsonElement.DeepEquals` compares what the values mean, not how they are written. `10` equals `1e1`,
and the order of the properties in an object doesn't matter:

<!-- sample: samples/JsonDocuments.cs deep -->
```csharp
using JsonDocument one = JsonDocument.Parse("{\"x\": 1, \"y\": [10, 0.5]}");
using JsonDocument two = JsonDocument.Parse("{\"y\": [1e1, 5E-1], \"x\": 1.0}");
Console.WriteLine(JsonElement.DeepEquals(one.RootElement, two.RootElement));
```

It prints `True`.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Compare in a function with an [object scope](#keep-a-string-with-an-object-scope), and return the `bool`.

</div>

### Comments, and other small options

`JsonDocumentOptions` can skip comments and allow a comma after the last item, which strict JSON
doesn't have. `JsonDocument.ParseValue` takes the next value from a
[`Utf8JsonReader`](read-and-write-json.html#read) that is in the middle of a larger document.

<a id="change-a-document-jsonnode"></a>

## Change a document: JsonNode

A `JsonDocument` can't be changed. `JsonNode.Parse` gives you objects that can: a `JsonObject` for each
JSON object, a `JsonArray` for each array and a `JsonValue` for everything else. They are in
`System.Text.Json.Nodes`. Assign a value to change or add a property, and call `ToJsonString` to get
the text:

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

`name` is last now, because the program removed it and added it again. The apostrophe is written as
`\u0027`, which means the same character. The writer does this so that the text is also safe inside a
web page.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** A `JsonNode` makes an object for every value, so it leaves more behind than a `JsonDocument`. Change the document in a function with an [object scope](#keep-a-string-with-an-object-scope), and return the text with `CopyOut`.

</div>

### Read from nodes

Convert a node to a .NET value with a cast, or with `GetValue<T>()`. A property that doesn't exist
gives null, not an exception. `GetPath` tells you where a node is in the document. `root` is the
document from above, after the changes:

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

In a path, `$` is the whole document.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The conversion to `string` and `GetPath` make new strings. Read the values in the function that parses the document, inside its [object scope](#keep-a-string-with-an-object-scope).

</div>

### Build a document in code

List the properties of a new `JsonObject`. Numbers, strings and `bool` values become `JsonValue`s
automatically:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Build the document in a function with an [object scope](#keep-a-string-with-an-object-scope), and return the text with `CopyOut`. Make `indented` once, outside the function.

</div>

### Move a node to another place

A node can be in only one place. If you add it to a second object or array, you get
`InvalidOperationException` with the message `The node already has a parent.` Take it out of the first
place with `Remove` or `RemoveAt` before you add it, or add a copy made with `DeepClone`.

`JsonNode.DeepEquals` compares two nodes by meaning, in the same way as `JsonElement.DeepEquals`.

### Numbers convert in two different ways

A number that came from JSON text converts to any number type that can hold it, so a parsed `5` can
become an `int`, a `long` or a `double`. A number that you created, as in `JsonValue.Create(5)`,
converts only to the type you gave it, here `int`. .NET does the same.

## When the text isn't JSON

Both `Parse` methods throw a `JsonException`, whose message says what is wrong and where. The JSON
reader does the same: see [an example with `Catch.Run`](read-and-write-json.html#text-that-isnt-json).

## Differences from .NET

- `Dispose` frees no memory. A .NET document returns its memory to a pool. Here the memory is
  on the heap, or in the arena of the [object scope](../../concepts/glossary.html#object-scope) that was open
  when you called `Parse`. An object scope is a block of code whose new objects are freed together. Still call `Dispose`, so that the same code is right on .NET too.
- `JsonValue.Create<T>`, `Add<T>` and `ReplaceWith<T>` take numbers, strings, `bool`, `char`,
  `JsonElement` and nodes. In .NET they take any type, which needs reflection.
- `JsonNode` doesn't convert to or from `DateTime`, `DateTimeOffset` and `Guid`, and there is no
  `ParseAsync`.
- `JsonElement.ValueEquals` with a span on a `null` value is always false. .NET returns true for a
  `default` span, which the library can't tell from an empty one.

## How JsonDocument stores the text

`JsonDocument` doesn't create an object for each value. It keeps the text, and next to it a table with
one row for each piece of it:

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

A `JsonElement` only says which row of which document it means. `GetProperty` goes through the rows until it finds the
name. `GetString` creates its string when you call it, and creates a new one each time. So for a value
you need often, call it once and keep the result.

See also: for F#, [Thoth.Json](../fsharp/fsharp-json.html) turns
JSON into your own types.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/JsonDocuments.cs` and `samples/JsonNodes.cs` run the C# examples outside temporary scopes.
- `sdk/test/fixtures/temporaryjson/` runs the temporary scope examples in C# and F#.
- `scripts/json-check` compares `JsonDocument` with .NET 11's over millions of random documents: every
  element's answers, and the message of every exception.
