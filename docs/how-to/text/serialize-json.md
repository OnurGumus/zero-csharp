---
title: Turn objects into JSON and back
index: 6
---

# Turn objects into JSON and back

[Utf8JsonReader and Utf8JsonWriter](read-and-write-json.html) handle JSON one token at a time, which
means a line of code for every property, both ways. With twenty classes that is a lot of code to keep
in step with them. .NET's `JsonSerializer` does it from the class itself, but it finds the properties
by reflection while the program runs, and zero mode has no reflection.

.NET has a second way, which is the one here: a source generator writes that code while the program
is compiled. You list the types in a `JsonSerializerContext`, and the generator writes a
`JsonTypeInfo<T>` for each with the code that writes and reads it:

```text
you write                          the generator writes (at build time)
---------                          -------------------------------------
[JsonSerializable(typeof(Person))] AppJson.Default        the context
partial class AppJson              AppJson.Default.Person  JsonTypeInfo<Person>
  : JsonSerializerContext { }        Write: WriteStartObject, "Name", ...
                                     Read:  match each name, read its value
```

The source is .NET's: the same program builds with .NET's generator on .NET. Only the types a
context names, and the types their members reach, get code, so a type nothing serializes costs
nothing. `samples/JsonSerialization.cs` runs every example below, and
`samples/JsonSerializationErrors.cs` the errors.

## A class and its context

Any class or struct with public properties will do:

<!-- sample: samples/JsonSerialization.cs person -->
```csharp
public class Person
{
    public string Name { get; set; }
    public int Age { get; set; }
    public string Email { get; set; }
    public bool Active { get; set; } = true;
}
```

The context is an empty `partial` class with a `[JsonSerializable]` for each type to serialize. The
generator fills it in with a property per type, named after it (`Person`, `ListPerson` for a
`List<Person>`, `PointArray`, `DictionaryStringInt32`, `NullableInt32`). `JsonSerializer` takes
that property:

<!-- sample: samples/JsonSerialization.cs roundtrip -->
```csharp
var ada = new Person { Name = "Ada", Age = 36 };
string json = JsonSerializer.Serialize(ada, AppJson.Default.Person);
Show("person", json);
Person back = JsonSerializer.Deserialize(json, AppJson.Default.Person);
Show("back", Describe(back));
```

```text
person: {"Name":"Ada","Age":36,"Email":null,"Active":true}
back: Person Ada, 36, (null), True
```

Every public property with a public getter is written, the most derived class's first, then fields
marked `[JsonInclude]`. Reading matches names exactly, skips the ones the class doesn't have, and leaves
a member the JSON doesn't mention as the constructor set it. The objects, strings and lists it makes
come from wherever objects come from, which can be an arena.

Records and classes without a parameterless constructor are made with their constructor, each
parameter taken from the property of the same name. `init` and `required` properties work, and a
`required` one missing from the JSON is a `JsonException`. Members can be numbers of every size,
`bool`, `char`, `string`, enums (as their numbers), nullable values, other classes and structs,
arrays, `List<T>` and `Dictionary<string, T>`.

## Names, order, leaving out

The attributes from `System.Text.Json.Serialization` rename a member, move it, and leave it out
always or when it holds nothing:

<!-- sample: samples/JsonSerialization.cs book -->
```csharp
public class Book
{
    [JsonPropertyName("book_title")]
    public string Title { get; set; }

    [JsonPropertyOrder(-1)]
    public int Id { get; set; }

    [JsonIgnore]
    public string Secret { get; set; } = "hidden";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Subtitle { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Pages { get; set; }

    [JsonInclude]
    public double Price;

    public int Ignored;

    public string Isbn { get; private set; } = "none";

    public int Length => Title?.Length ?? 0;
}
```

```text
book: {"Id":7,"book_title":"Dune","Isbn":"none","Length":4,"Price":9.5}
```

`Secret` is never written, `Subtitle` was null and `Pages` 0, and `Ignored` is a field without
`[JsonInclude]`. `Isbn` and `Length` are written but not read: one has a private setter, the other
none.

Options for the whole context go in `[JsonSourceGenerationOptions]`: camelCase or snake_case names,
indentation, nulls left out:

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

`JsonSerializer` also writes into a `Utf8JsonWriter` that is in the middle of a larger document, and
reads the next value from a `Utf8JsonReader`, leaving it on that value's last token.

## JSON that doesn't fit

A value of the wrong kind, a number too large for its member, or text that isn't JSON throws
`JsonException`, with .NET's message: what was wrong, and where, as a path into the document and as a
line and byte position:

<!-- sample: samples/JsonSerializationErrors.cs catch -->
```csharp
Exception error = Catch.Run(() => JsonSerializer.Deserialize(
    "{\"Corners\":[{\"X\":1,\"Y\":2},\n {\"X\":\"3\"}]}",
    ErrorsJson.Default.Shape));
Console.WriteLine(error.Message);
```

```text
The JSON value could not be converted to System.Int32. Path: $.Corners[1].X | LineNumber: 1 | BytePositionInLine: 9.
```

A throw ends the program unless a [`Catch.Run`](../errors/recover-from-errors.html) is waiting for it.

## Building it

The serializers' code comes from the SDK's source generators (`sdk/ZeroCSharp.Json` for
`JsonSerializer`, `sdk/ZeroCSharp.Xml` for `XmlSerializer`). The SDK runs them as part of
`dotnet build`, so a project needs nothing more. `build.sh` can't have bflat run them, so it runs them
itself first, through `sdk/ZeroCSharp.Generate` on the .NET SDK, for every sample with a
`[JsonSerializable]` or a `new XmlSerializer(`, into `bin/gen/<Sample>.g.cs`. With `ZeroTarget=dotnet` the generator writes the code for `lib/`'s
serializers; with `ZeroDotnetTypes=Net` .NET's own generator writes `JsonSerializer`'s, and .NET's
`XmlSerializer` needs none.

A `JsonSerializerContext` has to be C#: the generator reads C# `partial` classes, and F# has none,
even though F# projects run source generators from the next SDK release on
([In an F# project](../libraries/generate-code-at-build-time.html#in-an-f-project)). In F#, use
[Thoth.Json](../fsharp/write-fsharp.html#read-and-write-json-with-thoth.json), which comes with the SDK:
encoders and decoders written as functions, with no reflection.

## What differs from .NET

- Only the source-generated way: there are no overloads that take a `Type` or options instead of a
  `JsonTypeInfo<T>`.
- No custom converters (`[JsonConverter]`), polymorphism (`[JsonDerivedType]`), reference handling,
  or numbers in strings (`JsonNumberHandling`). `DateTime`, `Guid` and `Uri` members aren't supported
  yet, and neither are interfaces, abstract classes or collections other than arrays, `List<T>` and
  `Dictionary<string, T>`. The generator says which member it can't do (error ZERO019).
- Options can still be changed after a context has used them; .NET throws
  `InvalidOperationException` instead.
- A class whose `init` properties the JSON leaves out is made twice: the second object supplies the
  values its initializers give those properties, which .NET sets without making one. A constructor
  with side effects shows them twice.
