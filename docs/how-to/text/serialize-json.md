---
title: Turn objects into JSON and back
index: 11
---

# Turn objects into JSON and back

You have an object, for example a `Person`, and want to save it as JSON and load it again later. This
is the page for that, and the one most programs need. `JsonSerializer` does it as in .NET, with one
extra step: you list your types in a small class.

There are two other ways to work with JSON:

- [Use JSON documents](use-json-documents.html) to look up or change a few values in JSON that has no
  matching class.
- [Read and write JSON piece by piece](read-and-write-json.html) for the least memory, or for a layout
  you control completely.

This page is for C#. In F#, use [Thoth.Json](#in-f), which comes with the SDK.

## Save an object and load it again

This is a complete program:

```csharp no-sample
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

var ada = new Person { Name = "Ada", Age = 36 };
string json = JsonSerializer.Serialize(ada, AppJson.Default.Person);
Console.WriteLine(json);

Person back = JsonSerializer.Deserialize(json, AppJson.Default.Person);
Console.WriteLine($"{back.Name} is {back.Age}");

public class Person
{
    public string Name { get; set; }
    public int Age { get; set; }
}

[JsonSerializable(typeof(Person))]
internal partial class AppJson : JsonSerializerContext
{
}
```

```text
{"Name":"Ada","Age":36}
Ada is 36
```

`Person` is an ordinary class with public properties. `Serialize` turns the object into JSON text, and
`Deserialize` makes a new object from the text.

What is different from the shortest .NET code is `AppJson` at the end, called a **context**. You write
the class with no code in it. The attribute `[JsonSerializable(typeof(Person))]` says which type you want to
save. While `dotnet build` runs, a source generator, which is a part of the compiler that writes code,
adds the rest: the code that writes and reads a `Person`. You use it as `AppJson.Default.Person`.

Add one `[JsonSerializable(...)]` line for each type that you pass to `Serialize` or `Deserialize`.
Types that are used inside it, such as the class of a property, are found automatically. You need no
package and no setting for this.

### Free the objects

The program above reads one person and ends, so it needs nothing more. Most programs read many, one for each
request or file. In [zero mode](../../concepts/glossary.html#zero-mode) there is no garbage collector, so each
person that `Deserialize` makes, with the strings in it, stays in memory until the program ends.

For a stream of messages, open a [temporary scope](../memory/temporary-scopes.html) for
each one. With the `Person` and `AppJson` above, this function reads one person, prints the
JSON and returns the age. It returns `-1` for the JSON value `null`.

**This needs a newer build than SDK 0.27.0.** On 0.27.0, use
[an explicit arena](#use-an-explicit-arena).

<!-- sample: sdk/test/fixtures/temporaryserializer/Program.cs round-trip -->
```csharp
static int PrintPerson(string json)
{
    using var scope = Temporary.Open();
    Person person = JsonSerializer.Deserialize(json, AppJson.Default.Person);
    if (person == null) return -1;
    string text = JsonSerializer.Serialize(person, AppJson.Default.Person);
    Console.WriteLine(text);
    return person.Age;
}
```

Given `{"Name":"Ada","Age":36}`, the function prints the same JSON and returns `36`.
When the function returns, the scope frees the person, the name and the output string.
The age is an integer, so you can keep it. Returning the person, the name or the JSON
text stops the build with `ZERO035`.

Pass the context property directly, as in `AppJson.Default.Person`. The SDK checks the
generated code and the constructor and properties it calls. Passing a `JsonTypeInfo<Person>`
parameter instead leaves the implementation unknown and stops the build with `ZERO036`.
These examples use the string overloads and classes with simple properties in the same
project. For input that may be invalid, see [how to handle errors](#catch-the-error-and-free-the-objects).

### Use an explicit arena

Use an object scope if you need to copy a string out or the SDK cannot check the
generated code for your type. You supply the [arena](../../concepts/glossary.html#arena)
and can reuse it on the next call.

<!-- sample: samples/JsonSerialization.cs free -->
```csharp
static void Greet(Arena work, string json)
{
    Arena.ObjectScope scope;
    // SAFETY: nothing made in the block is used after it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        Person person = JsonSerializer.Deserialize(
            json, AppJson.Default.Person)!;
        Console.WriteLine($"Hello {person.Name}, {person.Age}");
    }   // the person and the name are freed here
}
```

Make the arena once, and pass it to every call:

<!-- sample: samples/JsonSerialization.cs free-use -->
```csharp
Arena work = Arena.Create(16 * 1024);
Greet(work, "{\"Name\":\"Ada\",\"Age\":36}");
Greet(work, "{\"Name\":\"Alan\",\"Age\":41}");
```

```text
Hello Ada, 36
Hello Alan, 41
```

Without the scope, each call leaves about 360 bytes. With it, 100 calls leave nothing. The same works for
`Serialize`, whose text is a new string.

- To return one string, copy it out of the scope: `return scope.CopyOut(person.Name);`. For a whole object, see
  [Keep a result with `CopyOut`](../memory/run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout). Numbers
  need no copy.
- If the text may be wrong, call `Catch.Run` inside the scope, as
  [`TryGreet`](#catch-the-error-and-free-the-objects) does. If an exception leaves the scope, the scope's objects stay in
  the arena.
- Calls that use the same arena must run one after another. Give each thread, and each task or fiber that
  can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

### Why the context is needed

In .NET, `JsonSerializer.Serialize(value)` without a context looks at the class while the program runs,
which is called reflection. A [zero mode](../../concepts/glossary.html#zero-mode) program is compiled
completely in advance and doesn't contain the information that reflection needs. The code has to exist
when the program is built, so the generator writes it. [Turning reflection on](../libraries/use-reflection.html)
doesn't change this.

.NET has the same feature, so the same source also builds for .NET. It also means that a program
contains JSON code only for the types you listed.

## What is written and what is read

**Writing.** Every public property with a public getter is written, in the order of the class. If the
class has a base class, the properties of the derived class come first. A field is written only if it
has the attribute `[JsonInclude]`, and it comes after the properties.

**Reading.** Property names must match exactly, including upper and lower case, unless you
[set an option](#options). Names in the JSON that your class doesn't have are skipped. If the JSON
doesn't mention a property, it keeps the value that the constructor or the initializer gave it. The
JSON text `null` gives you null instead of an object.

The next class shows the last points. `Email` can be null, and `Active` has a starting value:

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

If you set only `Name` and `Age` and save the object, all four properties are in the JSON:

```text
{"Name":"Ada","Age":36,"Email":null,"Active":true}
```

These types can be used for properties and inside each other:

| Kind | Which |
|---|---|
| numbers | every size, and `decimal` |
| simple values | `bool`, `char`, `string`, and nullable values such as `int?` |
| enums | written as their number |
| your own types | classes, structs and records |
| collections | arrays, `List<T>` and `Dictionary<string, T>` |

A record, or a class whose constructor takes values, is created through its constructor. Each parameter
gets the value of the property with the same name. `init` and `required` properties work too. If a
`required` property is missing in the JSON, you get a `JsonException`.

A type that has no name of its own gets one from the generator: `ListPerson` for `List<Person>`,
`PointArray` for `Point[]`, `DictionaryStringInt32` and `NullableInt32`. So a list of people is
`AppJson.Default.ListPerson`.

## Rename, move or leave out a property

Put an attribute on the property. This class uses all of them:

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
{"Id":7,"book_title":"Dune","Isbn":"none","Length":4,"Price":9.5}
```

| Member | What happened, and why |
|---|---|
| `Id` | comes first, because `[JsonPropertyOrder(-1)]` is lower than the usual 0 |
| `Title` | is called `book_title`, because of `[JsonPropertyName]` |
| `Secret` | is never written or read, because of `[JsonIgnore]` |
| `Subtitle` | is left out here because it is null |
| `Pages` | is left out here because it is 0, the default of an `int` |
| `Price` | is a field, and is written because of `[JsonInclude]` |
| `Ignored` | is a field without that attribute |
| `Isbn`, `Length` | are written but not read, because no public setter exists |

<a id="options"></a>

## Choose names, indentation and other options

To change something for all types at once, put `[JsonSourceGenerationOptions]` on the context. Here the
names start with a small letter, the JSON is indented, and null values are left out:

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

`CamelJson.Default.Person` writes the same Ada as:

```text
{
  "name": "Ada",
  "age": 36,
  "active": true
}
```

If you know the options only while the program runs, create a context with them. `Point` is another
type of the sample, with an `X` and a `Y`. `Show` prints a label and a text, and `Describe` prints a
person's properties:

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

For repeated calls, create `options` and `custom` once. Pass `custom` and the text above to
this function. It prints `Up` and the indented point. The [temporary scope](#free-the-objects)
frees the person, the point and the JSON text. The context and its options stay available.
Use the newer SDK build here too, and include `[JsonSerializable(typeof(Point))]` on
`AppJson` if your context does not already include `Point`.

<!-- sample: sdk/test/fixtures/temporaryserializer/Program.cs custom -->
```csharp
static void PrintWithOptions(AppJson custom, string json)
{
    using var scope = Temporary.Open();
    Person person = JsonSerializer.Deserialize(json, custom.Person);
    if (person != null) Console.WriteLine(person.Name);
    var point = new Point(1, 2);
    Console.WriteLine(JsonSerializer.Serialize(point, custom.Point));
}
```

The first text has the name in capitals, a comment, and a comma after the last value. Strict JSON
refuses the last two, and the options allow them.

`new JsonSerializerOptions(JsonSerializerOptions.Web)` gives .NET's options for the web: names start
with a small letter, and reading ignores case.

## When the JSON doesn't fit

`Deserialize` throws a `JsonException` when the text isn't JSON, when a value has the wrong type, or
when a number is too large. In zero mode, an exception ends the program unless you run the code with
[`Catch.Run`](../errors/recover-from-errors.html). It takes the place of `try`/`catch`: it gives you the exception as a
value, or null if nothing went wrong. Use it for every JSON text that comes from outside your
program. Here the second corner has a string where a number should be:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The lambda, the objects, and the exception with its message are new each time. The [next section](#catch-the-error-and-free-the-objects) frees them.

</div>

The path tells you which value is wrong: `$` is the whole document, and `$.Corners[1].X` is the `X` of
the second corner. Lines and bytes are counted from 0.

### Catch the error and free the objects

This function reads a person from a text that may be wrong. The [object scope](#use-an-explicit-arena) also frees the
exception:

```csharp no-sample
static void TryGreet(Arena work, string json)
{
    Arena.ObjectScope scope;
    // SAFETY: nothing made in the block is used after it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        string text = json;     // for the lambda: see below
        Person person = null;
        Exception error = Catch.Run(() =>
        {
            person = JsonSerializer.Deserialize(
                text, AppJson.Default.Person);
        });
        if (error != null)
            Console.WriteLine(error.Message);
        else if (person == null)
            Console.WriteLine("There is no person in the text.");
        else
            Console.WriteLine($"Hello {person.Name}");
    }   // the person, the lambda and the exception are freed here
}
```

It uses the first program's `Person` and `AppJson`. Call it with one arena for all texts:

```csharp no-sample
Arena work = Arena.Create(16 * 1024);
TryGreet(work, "{\"Name\":\"Ada\",\"Age\":36}");
TryGreet(work, "{\"Name\":\"Ada\",\"Age\":\"x\"}");
TryGreet(work, "null");
```

```text
Hello Ada
The JSON value could not be converted to System.Int32. Path: $.Age | LineNumber: 0 | BytePositionInLine: 23.
There is no person in the text.
```

100 calls leave nothing, whether the text is right or wrong. Four details matter:

- **The text `null` is valid JSON**, so it gives no error, but `person` is `null`. Without the test, reading
  `person.Name` would stop the program.
- **`Catch.Run` is inside the scope.** If it is around the scope, the exception jumps over the end of the scope, and
  the scope's objects stay in the arena.
- **The lambda uses `text`, which is declared inside the scope.** C# makes the object for a lambda where its variables
  are declared. For the parameter `json`, that is before the scope opens, and each call would leave 24 bytes.
- **The lambda uses a local variable at all.** C# makes a lambda that uses none only once and keeps it. If that happens
  inside the scope, the kept lambda is freed too, and the program crashes
  ([more about this](../memory/fix-objects-that-outlive-a-scope.html)).

## When the build fails: ZERO019

If a type has a member that the generator can't handle, the build stops with error
[ZERO019](../../concepts/glossary.html#zero-warnings), which names the member. These aren't supported:

- `DateTime`, `Guid` and `Uri`. Store a string or a number instead. Or write this part by hand, since
  [`Utf8JsonWriter`](read-and-write-json.html#dates) knows dates and Guids.
- Interfaces and abstract classes.
- Collections other than arrays, `List<T>` and `Dictionary<string, T>`.

If you don't need the member in the JSON, put `[JsonIgnore]` on it.

## Use bytes, or a part of a larger document

`SerializeToUtf8Bytes` gives you the JSON as UTF-8 bytes, which is what files and networks use, and
`Deserialize` reads them. No string is created on the way.

`JsonSerializer` can also write into a `Utf8JsonWriter` that is in the middle of a larger document,
and read the next value from a `Utf8JsonReader`. [Read and write JSON piece by piece](read-and-write-json.html)
explains these two.

<a id="in-f"></a>

## In F#

The generator reads C# `partial` classes, and F# has none, so an F# type can't have such a context. F#
programs use [Thoth.Json](../fsharp/fsharp-json.html), which comes
with the SDK. You write one function that turns your type into JSON and one that reads it back.

## Differences from .NET

- `Serialize` and `Deserialize` always need the context's property, such as `AppJson.Default.Person`.
  The forms that take a `Type`, or only options, don't exist.
- Custom converters (`[JsonConverter]`), derived types (`[JsonDerivedType]`), reference handling and
  numbers inside strings (`JsonNumberHandling`) aren't supported.
- .NET refuses to change options after they were used, with an `InvalidOperationException`. Here you can
  still change them.
- If a class has `init` properties that the JSON leaves out, the object is created twice, because the
  second one supplies the starting values. You notice this only if the constructor does something
  visible.

<a id="building-it"></a>

## How the code is generated

```text
you write                          the generator writes (at build time)
---------                          -------------------------------------
[JsonSerializable(typeof(Person))] AppJson.Default        the context
partial class AppJson              AppJson.Default.Person  JsonTypeInfo<Person>
  : JsonSerializerContext { }        Write: WriteStartObject, "Name", ...
                                     Read:  match each name, read its value
```

The SDK runs its generators as a part of `dotnet build`, one for `JsonSerializer` and one for
[`XmlSerializer`](serialize-xml.html). Who writes the code depends on what you build for:

| Build | Who writes `JsonSerializer`'s code |
|---|---|
| any zero mode target | the SDK's generator |
| [`ZeroTarget=dotnet`](../../concepts/glossary.html#zerotargetdotnet), which makes a .NET program | the SDK's generator, for the library's serializer |
| `ZeroTarget=dotnet` with [`ZeroDotnetTypes=Net`](../../concepts/glossary.html#zerodotnettypes), which uses .NET's own types | .NET's own generator. .NET's `XmlSerializer` needs none |

The objects, strings and lists that `Deserialize` creates come from the same place as any new object. By
default that is the heap, where they stay until the program ends. Inside an
[object scope](../../concepts/glossary.html#object-scope), which is a block of code whose new objects are
freed together, they come from its arena.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/JsonSerialization.cs` runs the other serialization examples apart from the
  opening program. `samples/JsonSerializationErrors.cs` checks errors. Their expected
  output is .NET 11's, with .NET's own generator.
- `sdk/test/fixtures/temporaryserializer/` checks the temporary scopes with both contexts.
- The serializer is `lib/JsonSerializer.cs`. The generators are `sdk/ZeroCSharp.Json` (for
  `JsonSerializer`) and `sdk/ZeroCSharp.Xml` (for `XmlSerializer`).
- `build.sh` can't have bflat run them, so it runs them itself first, through
  `sdk/ZeroCSharp.Generate` on the .NET SDK, for every sample with a `[JsonSerializable]` or a
  `new XmlSerializer(`, into `bin/gen/<Sample>.g.cs`.
