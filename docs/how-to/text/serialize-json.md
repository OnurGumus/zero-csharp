---
title: Turn objects into JSON and back
index: 6
---

# Turn objects into JSON and back

Save Ada's profile, close the program and load it again. You want a
`Person` with the same name, age and settings. Writing the object's data
as JSON is called **serialization**. Reading it back into a new object is
**deserialization**.

Why generate code for this? Adding an `Email` property by hand means
remembering to change the writer and the reader. In C#, you can list
`Person` once and have the build produce both. The generated **context**
gives the serializer the instructions for each type. Zero mode requires
that context even if you enable [reflection](../libraries/use-reflection.html).

For F#, [follow the same round trip with Thoth.Json](#in-f).

| .NET's way | Here |
|---|---|
| `JsonSerializer.Serialize(value)`, which uses reflection | no |
| `JsonSerializer` with a `[JsonSerializable]` context (source generation) | yes, on this page |
| `Utf8JsonWriter`, `Utf8JsonReader`: a token at a time | yes: [Read and write JSON](read-and-write-json.html) |
| `JsonDocument`, `JsonElement`, `JsonNode`: the document kept in memory | yes: [Use JSON documents](use-json-documents.html) |
| F#: `JsonSerializer`, FSharp.SystemTextJson | Thoth.Json instead (see [In F#](#in-f)) |

The same C# source can use .NET's generator when you build for .NET.

## An object to JSON and back

Any class or struct with public properties will do:

<!-- sample: samples/JsonSerialization.cs person -->
```csharp
public class Person
{
    public string? Name { get; set; }
    public int Age { get; set; }
    public string? Email { get; set; }
    public bool Active { get; set; } = true;
}
```

Next, a context: an empty `partial` class derived from `JsonSerializerContext`, with a
`[JsonSerializable]` for each type to serialize. This one lists every type the sample uses;
yours needs only `Person`:

<!-- sample: samples/JsonSerialization.cs context -->
```csharp
[JsonSerializable(typeof(Person))]
[JsonSerializable(typeof(Employee))]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Shape))]
[JsonSerializable(typeof(Book))]
[JsonSerializable(typeof(Numbers))]
[JsonSerializable(typeof(Inventory))]
[JsonSerializable(typeof(List<Person>))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(string))]
internal partial class AppJson : JsonSerializerContext
{
}
```

The generator fills the class in with a property per type, named after it (`Person`,
`ListPerson` for a `List<Person>`, `PointArray`, `DictionaryStringInt32`, `NullableInt32`).
`JsonSerializer` takes that property:

<!-- sample: samples/JsonSerialization.cs roundtrip -->
```csharp
var ada = new Person { Name = "Ada", Age = 36 };
string json = JsonSerializer.Serialize(ada, AppJson.Default.Person);
Show("person", json);
Person? back = JsonSerializer.Deserialize(json, AppJson.Default.Person);
Show("back", Describe(back));
```

`Show` prints a label and a text, and `Describe` prints a `Person`'s members. The program prints:

```text
person: {"Name":"Ada","Age":36,"Email":null,"Active":true}
back: Person Ada, 36, (null), True
```

Notice that the code set only `Name` and `Age`, but four fields made the
round trip. `Email` started as null and the initializer set `Active` to true.
Check those defaults as well as the values you supplied.

Deserializing the text `null` gives null. `SerializeToUtf8Bytes` gives UTF-8 bytes in place of a
string, and `Deserialize` reads them back.

What the generator writes, while the program is built:

```text
you write                          the generator writes (at build time)
---------                          -------------------------------------
[JsonSerializable(typeof(Person))] AppJson.Default        the context
partial class AppJson              AppJson.Default.Person  JsonTypeInfo<Person>
  : JsonSerializerContext { }        Write: WriteStartObject, "Name", ...
                                     Read:  match each name, read its value
```

Only the types a context names, and the types their members reach, get code, so a type nothing
serializes costs nothing. With the SDK, `dotnet build` runs the generator; a project needs
nothing more (see [Building it](#building-it)).

## What is written and read

Writing:

- Every public property with a public getter is written, the most derived class's first, then
  fields marked `[JsonInclude]`.

Reading:

- Names match exactly. Names the class doesn't have are skipped.
- A member the JSON doesn't mention keeps what the constructor set.
- Records and classes without a parameterless constructor are made with their constructor,
  each parameter taken from the property of the same name.
- `init` and `required` properties work. A `required` one missing from the JSON is a
  `JsonException`.
- The objects, strings and lists it makes come from wherever objects come from, which can be an
  [arena](../../concepts/glossary.html#arena).

Members can be:

| Kind | Examples |
|---|---|
| numbers | every size |
| others | `bool`, `char`, `string`, nullable values |
| enums | written as their numbers |
| other classes and structs | records too |
| collections | arrays, `List<T>`, `Dictionary<string, T>` |

## Names, order, leaving out

The attributes from `System.Text.Json.Serialization` rename a member, move it, and leave it out
always or when it holds nothing:

<!-- sample: samples/JsonSerialization.cs book -->
```csharp
public class Book
{
    [JsonPropertyName("book_title")]
    public string? Title { get; set; }

    [JsonPropertyOrder(-1)]
    public int Id { get; set; }

    [JsonIgnore]
    public string Secret { get; set; } = "hidden";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subtitle { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Pages { get; set; }

    [JsonInclude]
    public double Price;

    public int Ignored;

    public string Isbn { get; private set; } = "none";

    public int Length => Title?.Length ?? 0;
}
```

A `Book` with `Id` 7, `Title` "Dune" and `Price` 9.5 is written as:

```text
book: {"Id":7,"book_title":"Dune","Isbn":"none","Length":4,"Price":9.5}
```

| Member | What happened |
|---|---|
| `Id` | moved first by `[JsonPropertyOrder(-1)]` |
| `Title` | renamed to `book_title` |
| `Secret` | never written |
| `Subtitle`, `Pages` | left out: `Subtitle` was null and `Pages` 0 |
| `Ignored` | a field without `[JsonInclude]` |
| `Isbn`, `Length` | written but not read: one has a private setter, the other none |

## Options

Options for the whole context go in `[JsonSourceGenerationOptions]`: camelCase or snake_case
names, indentation, nulls left out:

<!-- sample: samples/JsonSerialization.cs camel -->
```csharp
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Person))]
[JsonSerializable(typeof(Shape))]
internal partial class CamelJson : JsonSerializerContext
{
}
```

`ada` from above, written with `CamelJson.Default.Person`:

```text
camel: {
  "name": "Ada",
  "age": 36,
  "active": true
}
```

Options decided while the program runs make a context of their own, with the generated code and
those options:

<!-- sample: samples/JsonSerialization.cs runtime-options -->
```csharp
var options = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    WriteIndented = true,
    IndentSize = 4,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
};
var custom = new AppJson(options);
Show("insensitive", Describe(JsonSerializer.Deserialize(
    "{\"NAME\":\"Up\",/*c*/\"age\":5,}", custom.Person)));
Show("indented", JsonSerializer.Serialize(new Point(1, 2), custom.Point));
```

```text
insensitive: Person Up, 5, (null), True
indented: {
    "X": 1,
    "Y": 2
}
```

`new JsonSerializerOptions(JsonSerializerOptions.Web)` gives .NET's web defaults: camelCase
names, read without regard to case.

## Inside a larger document

`JsonSerializer` also writes into a `Utf8JsonWriter` that is in the middle of a larger document,
and reads the next value from a `Utf8JsonReader`, leaving it on that value's last token. See
[Read and write JSON](read-and-write-json.html) for the writer and reader.

## JSON that doesn't fit

A value of the wrong kind, a number too large for its member, or text that isn't JSON throws
`JsonException`, with .NET's message. It says what was wrong, and where: as a path into the
document, and as a line and byte position. Here the second corner's `X` is a string:

<!-- sample: samples/JsonSerializationErrors.cs catch -->
```csharp
Exception? error = Catch.Run(() => JsonSerializer.Deserialize(
    "{\"Corners\":[{\"X\":1,\"Y\":2},\n {\"X\":\"3\"}]}",
    ErrorsJson.Default.Shape));
Console.WriteLine(error?.Message);
```

```text
The JSON value could not be converted to System.Int32. Path: $.Corners[1].X | LineNumber: 1 | BytePositionInLine: 9.
```

A throw ends the program unless a [`Catch.Run`](../errors/recover-from-errors.html), this
library's replacement for `try`/`catch`, is waiting for it. `Catch.Run` returns the exception,
or null when nothing was thrown.

## In F#

A `JsonSerializerContext` has to be C#: the generator reads C# `partial` classes, and F# has
none, even though F# projects run source generators from SDK 0.22.0 on
([In an F# project](../libraries/generate-code-at-build-time.html#in-an-f-project)). In F#, use
[Thoth.Json](../fsharp/write-fsharp.html#read-and-write-json-with-thoth.json), which comes with
the SDK: encoders and decoders written as functions, with no reflection.

## Building it

The serializers' code comes from the SDK's source generators: one for `JsonSerializer`, and one
for `XmlSerializer` (see [Turn objects into XML and back](serialize-xml.html)). The SDK runs
them as part of `dotnet build`, so a project needs nothing more.

| Build | Who writes `JsonSerializer`'s code |
|---|---|
| a zero-mode target | the SDK's generator |
| [`ZeroTarget=dotnet`](../../concepts/glossary.html#zerotargetdotnet) | the SDK's generator, for the library's serializers |
| `ZeroTarget=dotnet` with [`ZeroDotnetTypes=Net`](../../concepts/glossary.html#zerodotnettypes) | .NET's own generator; .NET's `XmlSerializer` needs none |

A member the generator can't serialize is a build error that names it,
[ZERO019](../../concepts/glossary.html#zero-warnings).

## What differs from .NET

- Only the source-generated way: there are no overloads that take a `Type` or options instead of
  a `JsonTypeInfo<T>`.
- No custom converters (`[JsonConverter]`), polymorphism (`[JsonDerivedType]`), reference
  handling, or numbers in strings (`JsonNumberHandling`).
- `DateTime`, `Guid` and `Uri` members aren't supported yet, and neither are interfaces,
  abstract classes or collections other than arrays, `List<T>` and `Dictionary<string, T>`. The
  generator says which member it can't do (error ZERO019).
- Options can still be changed after a context has used them; .NET throws
  `InvalidOperationException` instead.
- A class whose `init` properties the JSON leaves out is made twice: the second object supplies
  the values its initializers give those properties, which .NET sets without making one. A
  constructor with side effects shows them twice.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/JsonSerialization.cs` runs every example above, and
  `samples/JsonSerializationErrors.cs` the errors. Their expected output is .NET 11's, with .NET's
  own generator.
- The serializer is `lib/JsonSerializer.cs`. The generators are `sdk/ZeroCSharp.Json` (for
  `JsonSerializer`) and `sdk/ZeroCSharp.Xml` (for `XmlSerializer`).
- `build.sh` can't have bflat run them, so it runs them itself first, through
  `sdk/ZeroCSharp.Generate` on the .NET SDK, for every sample with a `[JsonSerializable]` or a
  `new XmlSerializer(`, into `bin/gen/<Sample>.g.cs`.
