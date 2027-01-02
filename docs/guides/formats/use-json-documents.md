---
title: Use JSON documents
index: 2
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
any value in the document, and calls such as `GetString` and `GetInt32` turn it into a .NET value.

Import `System` and `System.Text.Json`. Use the document and any strings
read from it inside the function.

<!-- sample: sdk/test/fixtures/temporarydocs/Documents.cs profile -->
```csharp
static void PrintProfile(string text)
{
    using var scope = Temporary.Open();
    using var document = JsonDocument.Parse(text);
    JsonElement root = document.RootElement;
    Console.WriteLine(root.GetProperty("name").GetString());
    Console.WriteLine(root.GetProperty("born").GetInt32() + 1);
    JsonElement tags = root.GetProperty("tags");
    Console.WriteLine(tags[1].GetString());
    JsonElement parents = root.GetProperty("parents");
    Console.WriteLine(parents.GetProperty("father").GetString());
}

const string profile = """
    {
      "name": "Ada",
      "born": 1815,
      "ratio": 0.5,
      "poet": false,
      "tags": ["math", "poetry"],
      "parents": { "father": "Byron", "mother": null }
    }
    """;
PrintProfile(profile);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Documents.fs profile -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let printProfile (text: string) =
    use scope = Temporary.Open()
    use document = JsonDocument.Parse(text)
    let root = document.RootElement
    Console.WriteLine(root.GetProperty("name").GetString())
    Console.WriteLine(root.GetProperty("born").GetInt32() + 1)
    let tags = root.GetProperty("tags")
    Console.WriteLine(tags.[1].GetString())
    let parents = root.GetProperty("parents")
    Console.WriteLine(parents.GetProperty("father").GetString())

let profile = """
    {
      "name": "Ada",
      "born": 1815,
      "ratio": 0.5,
      "poet": false,
      "tags": ["math", "poetry"],
      "parents": { "father": "Byron", "mother": null }
    }
    """
printProfile profile
```

```text
Ada
1816
poetry
Byron
```

### Free the document

You can look up properties in any order while the document is open.
`Dispose` ends access to its elements. In zero mode the enclosing scope
then releases the document and strings. To keep a number, read it before
returning.

Open a [temporary scope](../../memory/temporary/temporary-scopes.html) before parsing each order. This function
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
name or index, use a literal or a variable. You can also [walk a document](#go-through-all-properties-or-elements),
[write one value](#write-a-value-out-again) and [compare two values](#compare-two-values)
inside a temporary scope. For `Clone`, use an object scope.

### Keep a string with an object scope

If the caller needs the city string, copy just that string out of an
[object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html). Give the function an arena to use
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

Create the arena once with `Arena.Create(16 * 1024)`. Pass it to `City`
with each order and destroy it in `finally` after the last call. For
`{"id":7,"address":{"city":"Oslo"}}` the caller gets a copy of `Oslo`.

The document can't leave the function, because its memory is gone then. A number can. A string must be copied
out first: `CopyOut` does that in C#, and `return` in F#. Only these copies stay in memory.

**Calls that use the same arena must run one after another.** If two calls overlap, the first one to end frees
memory that the other still needs, and the program crashes. So give each thread
[an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena), and don't wait for
anything, such as the network, while the scope is open.

**Handle an exception inside the scope.** `Parse` and `GetProperty` throw on bad input. If your program should go on after
bad JSON, put the [`try`](../../errors/recover-from-errors.html) inside the scope and not around it. The exception is then
freed too. In F#, `arena { }` has no `try ... with` of its own. Call a function that has one.

### When a value may be missing

Use `TryGetProperty` for an optional property and `TryGetByte` for a
number that might be too large. A missing property or an out-of-range\nnumber gives `false`.
The example assumes `born` is present and numeric.

SDK 0.30.0 rejects these calls in `Temporary.Open()` with `ZERO036`.
Use an object scope and pass the arena from the
[caller below](#keep-one-value-and-drop-the-document).

<!-- sample: sdk/test/fixtures/temporarydocs/JsonLookup.cs optional -->
```csharp
static void PrintDates(Arena work, string json)
{
    Arena.ObjectScope scope;
    // SAFETY: all elements are used before the scope closes.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.TryGetProperty("died", out JsonElement died))
            Console.WriteLine($"died {died.GetInt32()}");
        else
            Console.WriteLine("no date of death");
        bool small = root.GetProperty("born").TryGetByte(out _);
        Console.WriteLine($"born fits a byte: {small}");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/JsonLookup.fs optional -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "All elements are used before the scope closes">]
let printDates (work: Arena) (json: string) =
    use scope = work.OpenObjectScope()
    use doc = JsonDocument.Parse(json)
    let root = doc.RootElement
    let mutable died = JsonElement()
    if root.TryGetProperty("died", &died) then
        Console.WriteLine($"died {died.GetInt32()}")
    else
        Console.WriteLine("no date of death")
    let mutable value = 0uy
    let small = root.GetProperty("born").TryGetByte(&value)
    Console.WriteLine($"born fits a byte: {small}")
```

For `{"born":1815}` the function prints `no date of death` and
`born fits a byte: False`. A byte holds numbers up to 255.

### Go through all properties or elements

Pass the JSON text from the first example to `PrintSummary`. The loop visits each
property in order. `ValueKind` tells you what the value is. For strings and numbers,
`GetRawText` preserves the original spelling, including the quotes around a string.

<!-- sample: sdk/test/fixtures/temporaryjsonviews/Program.cs walk -->
```csharp
static void PrintSummary(string json)
{
    using var scope = Temporary.Open();
    using var doc = JsonDocument.Parse(json);
    foreach (JsonProperty property in doc.RootElement.EnumerateObject())
    {
        Console.Write(property.Name);
        Console.Write(": ");
        JsonElement value = property.Value;
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                Console.WriteLine("object");
                break;
            case JsonValueKind.Array:
                Console.Write("array of ");
                Console.WriteLine(value.GetArrayLength());
                break;
            case JsonValueKind.String:
                Console.Write("string ");
                Console.WriteLine(value.GetRawText());
                break;
            case JsonValueKind.Number:
                Console.Write("number ");
                Console.WriteLine(value.GetRawText());
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                Console.WriteLine("bool");
                break;
            default:
                Console.WriteLine("null");
                break;
        }
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonviews/Program.fs walk -->
```fsharp no-check reason="the temporary_json_views SDK test builds and runs it"
let printSummary (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    for property in doc.RootElement.EnumerateObject() do
        Console.Write(property.Name)
        Console.Write(": ")
        let value = property.Value
        match value.ValueKind with
        | JsonValueKind.Object -> Console.WriteLine("object")
        | JsonValueKind.Array ->
            Console.Write("array of ")
            Console.WriteLine(value.GetArrayLength())
        | JsonValueKind.String ->
            Console.Write("string ")
            Console.WriteLine(value.GetRawText())
        | JsonValueKind.Number ->
            Console.Write("number ")
            Console.WriteLine(value.GetRawText())
        | JsonValueKind.True | JsonValueKind.False -> Console.WriteLine("bool")
        | _ -> Console.WriteLine("null")
```

```text
name: string "Ada"
born: number 1815
ratio: number 0.5
poet: bool
tags: array of 2
parents: object
```

To visit the items in the `tags` array, call `EnumerateArray`. Here `GetString`
gives the decoded text without the quotes.

<!-- sample: sdk/test/fixtures/temporaryjsonviews/Program.cs array -->
```csharp
static void PrintTags(string json)
{
    using var scope = Temporary.Open();
    using var doc = JsonDocument.Parse(json);
    var tags = doc.RootElement.GetProperty("tags");
    foreach (JsonElement tag in tags.EnumerateArray())
        Console.WriteLine(tag.GetString());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonviews/Program.fs array -->
```fsharp no-check reason="the temporary_json_views SDK test builds and runs it"
let printTags (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let tags = doc.RootElement.GetProperty("tags")
    for tag in tags.EnumerateArray() do
        Console.WriteLine(tag.GetString())
```

```text
math
poetry
```

Keep both loops inside the scope that owns the document. An enumerator, a
`JsonProperty` and its `Value` all refer back to that document. You can return a
count or a Boolean from the function.

### Keep one value and drop the document

`Clone` copies the selected element into a second document. SDK 0.30.0
can't check this call in `Temporary.Open()` (`ZERO036`), so use an
object scope. The copy stays readable after the original document is
disposed. Only the number survives the scope.

<!-- sample: sdk/test/fixtures/temporarydocs/JsonLookup.cs clone -->
```csharp
static int ReadCopy(Arena work, string json)
{
    Arena.ObjectScope scope;
    // SAFETY: both documents stay here. Only the number leaves.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        JsonElement kept;
        using (var doc = JsonDocument.Parse(json))
            kept = doc.RootElement[1].Clone();
        return kept.GetProperty("a")[1].GetInt32();
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/JsonLookup.fs clone -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "Both documents stay here. Only the number leaves">]
let readCopy (work: Arena) (json: string) =
    use scope = work.OpenObjectScope()
    let kept =
        use doc = JsonDocument.Parse(json)
        doc.RootElement.[1].Clone()
    kept.GetProperty("a").[1].GetInt32()
```

Here is the caller for both functions. It tries an absent and a present
`died` property, then prints `3` from the copied element.

<!-- sample: sdk/test/fixtures/temporarydocs/JsonLookup.cs run -->
```csharp
static void Run()
{
    Arena work = Arena.Create(16 * 1024);
    try
    {
        PrintDates(work, """{"born":1815}""");
        PrintDates(work, """{"born":7,"died":70}""");
        Console.WriteLine(ReadCopy(work, """[1, {"a": [2, 3]}]"""));
    }
    finally
    {
        // SAFETY: both functions have closed their scopes.
        unsafe { work.Destroy(); }
    }
}

Run();
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/JsonLookup.fs run -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "Both functions close their scopes before the arena is destroyed">]
let run () =
    let work = Arena.Create(16un * 1024un)
    try
        printDates work """{"born":1815}"""
        printDates work """{"born":7,"died":70}"""
        Console.WriteLine(readCopy work """[1, {"a": [2, 3]}]""")
    finally
        work.Destroy()

run ()
```

If you only need the number, read it directly inside `Temporary.Open()`.
For the same input, `[1, {"a": [2, 3]}]`, this returns `3` without a copy.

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

To print just the `parents` object from the first example, use `WriteTo` with
a [`Utf8JsonWriter`](read-and-write-json.html). The default writer leaves out the
spaces between tokens. For the exact original text, use `GetRawText`.

Create the buffer and writer inside the same scope as the document. These
examples use `ArrayBufferWriter` from `System.Buffers` and `Encoding` from
`System.Text`.

<!-- sample: sdk/test/fixtures/temporaryjsonviews/Program.cs write -->
```csharp
static void PrintParents(string json)
{
    using var scope = Temporary.Open();
    using var doc = JsonDocument.Parse(json);
    var parents = doc.RootElement.GetProperty("parents");
    var output = new ArrayBufferWriter<byte>();
    using var writer = new Utf8JsonWriter(output);
    parents.WriteTo(writer);
    writer.Flush();
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonviews/Program.fs write -->
```fsharp no-check reason="the temporary_json_views SDK test builds and runs it"
let printParents (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let parents = doc.RootElement.GetProperty("parents")
    let output = ArrayBufferWriter<byte>()
    use writer = new Utf8JsonWriter(output)
    parents.WriteTo(writer)
    writer.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
```

```text
{"father":"Byron","mother":null}
```

`Flush` makes the bytes available before you read the buffer. The scope frees
the document, buffer, writer and decoded text together. To keep the string,
[copy it out of an explicit arena](#keep-a-string-with-an-object-scope).

### Compare two values

`JsonElement.DeepEquals` compares numbers by value and ignores the order of
object properties. It respects the order of array elements. Open one scope
for both documents and return the Boolean result.

<!-- sample: sdk/test/fixtures/temporaryjsonviews/Program.cs compare -->
```csharp
static bool SameJson(string left, string right)
{
    using var scope = Temporary.Open();
    using var one = JsonDocument.Parse(left);
    using var two = JsonDocument.Parse(right);
    return JsonElement.DeepEquals(one.RootElement, two.RootElement);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonviews/Program.fs compare -->
```fsharp no-check reason="the temporary_json_views SDK test builds and runs it"
let sameJson (left: string) (right: string) =
    use scope = Temporary.Open()
    use one = JsonDocument.Parse(left)
    use two = JsonDocument.Parse(right)
    JsonElement.DeepEquals(one.RootElement, two.RootElement)
```

These inputs give `True`. The properties are in a different order, and
`10` and `1e1` represent the same number.

```text
{"x": 1, "y": [10, 0.5]}
{"y": [1e1, 5E-1], "x": 1.0}
```

Swapping the two items in the second array gives `False`.

### Comments, and other small options

`JsonDocumentOptions` can skip comments and allow a comma after the last item, which strict JSON
doesn't have. `JsonDocument.ParseValue` takes the next value from a
[`Utf8JsonReader`](read-and-write-json.html#read) that is in the middle of a larger document.

<a id="change-a-document-jsonnode"></a>

## Change a document: JsonNode

Use `JsonNode.Parse` when you need to change a document. It gives you a
`JsonObject` for each object, a `JsonArray` for each array and a `JsonValue` for
a string, number or Boolean. JSON `null` becomes a null reference. The node types
are in `System.Text.Json.Nodes`.

When you process many documents, open a [temporary scope](../../memory/temporary/temporary-scopes.html)
for each one. Print the result before the function returns. The scope frees the
tree and the new text together. To keep the text, use
[an explicit arena and `CopyOut`](#keep-a-string-with-an-object-scope).

**These examples need a newer build than SDK 0.27.0.** With 0.27.0, use the
[object scope above](#keep-a-string-with-an-object-scope).

Pass this text to `PrintChanges` to update the year, add a tag and a street,
then replace the name.

```json
{"name":"Ada","born":1815,"tags":["math"],"home":{"city":"London"}}
```

<!-- sample: sdk/test/fixtures/temporaryjsonnode/Program.cs edit -->
```csharp
static void PrintChanges(string json)
{
    using var scope = Temporary.Open();
    JsonNode root = JsonNode.Parse(json)!;
    root["born"] = 1816;
    root["tags"]!.AsArray().Add("poetry");
    root["home"]!["street"] = "St James's Square";
    root.AsObject().Remove("name");
    root["name"] = "Ada Lovelace";
    Console.WriteLine(root.ToJsonString());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonnode/Program.fs edit -->
```fsharp no-check reason="the temporary_json_node SDK test builds and runs it"
let printChanges (json: string) =
    use scope = Temporary.Open()
    let root = JsonNode.Parse(json)
    root.["born"] <- JsonValue.Create(1816)
    root.["tags"].AsArray().Add("poetry")
    root.["home"].["street"] <- JsonValue.Create("St James's Square")
    root.AsObject().Remove("name") |> ignore
    root.["name"] <- JsonValue.Create("Ada Lovelace")
    Console.WriteLine(root.ToJsonString())
```

```text
{"born":1816,"tags":["math","poetry"],"home":{"city":"London","street":"St James\u0027s Square"},"name":"Ada Lovelace"}
```

The name now comes last because the function removed it and added it again.
The writer escapes the apostrophe as `\u0027`.

### Read from nodes

Pass the edited JSON text to `PrintDetails`. Use a cast in C# or `GetValue<T>()`
in F# to read the city and year. Looking up a missing property gives null.
`GetPath` shows where the node is in the tree, with `$` for the root.

<!-- sample: sdk/test/fixtures/temporaryjsonnode/Program.cs read -->
```csharp
static int PrintDetails(string json)
{
    using var scope = Temporary.Open();
    JsonNode root = JsonNode.Parse(json)!;
    Console.WriteLine((string)root["home"]!["city"]!);
    Console.WriteLine((int)root["born"]!);
    Console.WriteLine(root["missing"] is null);
    Console.WriteLine(root["tags"]![1]!.GetPath());
    Console.WriteLine(root["home"]!["street"]!.GetPath());
    return root["tags"]!.AsArray().Count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonnode/Program.fs read -->
```fsharp no-check reason="the temporary_json_node SDK test builds and runs it"
let printDetails (json: string) =
    use scope = Temporary.Open()
    let root = JsonNode.Parse(json)
    Console.WriteLine(root.["home"].["city"].GetValue<string>())
    Console.WriteLine(root.["born"].GetValue<int>())
    Console.WriteLine(isNull root.["missing"])
    Console.WriteLine(root.["tags"].[1].GetPath())
    Console.WriteLine(root.["home"].["street"].GetPath())
    root.["tags"].AsArray().Count
```

```text
London
1816
True
$.tags[1]
$.home.street
```

The function returns the tag count, `2`. The paths and city stay inside the
scope. The SDK rejects returning any of those strings or a node.

### Build a document in code

Create the object, the array and the `JsonSerializerOptions` from
`System.Text.Json` inside the scope. Start with an empty array and add its
items there so the SDK can check where each child came from.

<!-- sample: sdk/test/fixtures/temporaryjsonnode/Program.cs build -->
```csharp
static void PrintBook(string title)
{
    using var scope = Temporary.Open();
    var tags = new JsonArray();
    tags.Add("sf");
    tags.Add("classic");
    var book = new JsonObject
    {
        ["title"] = title,
        ["year"] = 1965,
        ["price"] = 9.5,
        ["tags"] = tags,
        ["sequel"] = null
    };
    tags.Insert(0, "novel");
    var options = new JsonSerializerOptions { WriteIndented = true };
    Console.WriteLine(book.ToJsonString(options));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonnode/Program.fs build -->
```fsharp no-check reason="the temporary_json_node SDK test builds and runs it"
let printBook (title: string) =
    use scope = Temporary.Open()
    let tags = JsonArray()
    tags.Add("sf")
    tags.Add("classic")
    let book = JsonObject()
    book.["title"] <- JsonValue.Create(title)
    book.["year"] <- JsonValue.Create(1965)
    book.["price"] <- JsonValue.Create(9.5)
    book.["tags"] <- tags
    book.["sequel"] <- null
    tags.Insert(0, JsonValue.Create("novel"))
    let options = JsonSerializerOptions(WriteIndented = true)
    Console.WriteLine(book.ToJsonString(options))
```

With `Dune` as the title, the output is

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

### Move a node to another place

A child points back to its parent. Attaching a child from outside the scope
could leave it pointing to a freed parent, so the SDK rejects that call.
Within the scope, remove a node before you attach it again. Otherwise you get
`InvalidOperationException` with the message `The node already has a parent.`

This function moves the value from `title` to `name`. For `{"title":"Dune"}`
it prints `{"name":"Dune"}`.

<!-- sample: sdk/test/fixtures/temporaryjsonnode/Program.cs move -->
```csharp
static void PrintMoved(string json)
{
    using var scope = Temporary.Open();
    var book = JsonNode.Parse(json)!.AsObject();
    var title = book["title"];
    book.Remove("title");
    book["name"] = title;
    Console.WriteLine(book.ToJsonString());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonnode/Program.fs move -->
```fsharp no-check reason="the temporary_json_node SDK test builds and runs it"
let printMoved (json: string) =
    use scope = Temporary.Open()
    let book = JsonNode.Parse(json).AsObject()
    let title = book.["title"]
    book.Remove("title") |> ignore
    book.["name"] <- title
    Console.WriteLine(book.ToJsonString())
```

For operations the SDK cannot check yet, such as `DeepClone` or
`JsonNode.DeepEquals`, use [an explicit arena](#keep-a-string-with-an-object-scope).
`DeepClone` copies a node so it can appear in two places.
`DeepEquals` compares two nodes by meaning, like `JsonElement.DeepEquals`.

### Numbers convert in two different ways

A number that came from JSON text converts to any number type that can hold it, so a parsed `5` can
become an `int`, a `long` or a `double`. A number that you created, as in `JsonValue.Create(5)`,
converts only to the type you gave it, here `int`. .NET does the same.

## When the text isn't JSON

Both `Parse` methods throw a `JsonException`, whose message says what is wrong and where. The JSON
reader does the same: see [an example that catches it](read-and-write-json.html#text-that-isnt-json).

## Differences from .NET

- `Dispose` frees no memory. A .NET document returns its memory to a pool. Here the memory is
  on the heap, or in the arena of the [object scope](../../reference/glossary.html#object-scope) that was open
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

See also: for F#, [Thoth.Json](../../fsharp/fsharp-json.html) turns
JSON into your own types.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_docs` runs the opening example in both languages.
- `samples/JsonDocuments.cs` and `samples/JsonNodes.cs` run the C# examples outside temporary scopes.
- `sdk/test/fixtures/temporaryjson/`, `sdk/test/fixtures/temporaryjsonviews/` and
  `sdk/test/fixtures/temporaryjsonnode/` run the temporary scope examples in C# and F#.
- `scripts/json-check` compares `JsonDocument` with .NET 11's over millions of random documents: every
  element's answers, and the message of every exception.
