---
title: Read and write JSON piece by piece
index: 3
---

# Read and write JSON piece by piece

You want to write JSON with exactly the layout you choose, or take one value out of a document without
loading all of it into objects. `Utf8JsonWriter` and `Utf8JsonReader` do this. They use the least
memory of .NET's JSON types, and they need the most code from you.

Most programs are better served by one of the two other pages:

| You want to | Use |
|---|---|
| save and load objects of your own classes | [Turn objects into JSON and back](serialize-json.html) |
| look up or change some values in a document | [Use JSON documents](use-json-documents.html) |
| write or read the pieces yourself | this page |

All of these are in `System.Text.Json` and work as in .NET. In F#, you can also use
[Thoth.Json](../../fsharp/fsharp-json.html), which comes with the SDK.

## Write

You tell the writer what comes next: an object starts, a property with this name and value, an array
starts, and so on. The writer adds the quotes, commas and brackets. The output goes to an
`ArrayBufferWriter<byte>`, which is an array of bytes that grows, or to a `Stream`:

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

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let output = ArrayBufferWriter<byte>()
let writeAda () =
    use json = new Utf8JsonWriter(output)
    json.WriteStartObject()
    json.WriteString("name", "Ada")
    json.WriteNumber("born", 1815)
    json.WriteStartArray("tags")
    json.WriteStringValue("math")
    json.WriteStringValue("poetry")
    json.WriteEndArray()
    json.WriteEndObject()
writeAda ()
printfn "%s" (Encoding.UTF8.GetString(output.WrittenSpan))
```

```text
{"name":"Ada","born":1815,"tags":["math","poetry"]}
```

The types come from `System.Buffers`, `System.Text` and `System.Text.Json`.

Look at where the `using` block ends. The writer collects its text first, and gives it to `output` only
when you call `Flush` or `Dispose`. The end of the `using` block calls `Dispose`. If you read `output`
earlier, it is empty.

If a value contains a quote or another special character, the writer escapes it, so the result is
always valid JSON. It also checks the order of your calls. A value in an object without a name, an end
without a start, or a second value after the document is complete throws `InvalidOperationException`.

### Free what the writer made

The buffer, the writer and the text are objects. In [zero mode](../../reference/glossary.html#zero-mode) there is
no garbage collector, and `Dispose` doesn't free memory, so they stay until the program ends. That is fine if you
write one document. A program that writes one for each request or message must free them.

Open a [temporary scope](../../memory/temporary/temporary-scopes.html) for each person. Make both the buffer
and the writer inside it. If a buffer from outside grew here, it could keep an array that the
scope is about to free.

**The writer examples with `Temporary.Open()` need a newer build than SDK 0.27.0.**
With 0.27.0, use [an explicit arena](#use-an-explicit-arena).

<!-- sample: sdk/test/fixtures/temporaryjsonwriter/Program.cs person -->
```csharp
static void PrintPerson(string name, int born)
{
    using var scope = Temporary.Open();
    var output = new ArrayBufferWriter<byte>();
    using (var json = new Utf8JsonWriter(output))
    {
        json.WriteStartObject();
        json.WriteString("name", name);
        json.WriteNumber("born", born);
        json.WriteEndObject();
    }
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonwriter/Program.fs person -->
```fsharp no-check reason="the temporary_json_writer SDK test builds and runs it"
let printPerson (name: string) (born: int) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output)
    json.WriteStartObject()
    json.WriteString("name", name)
    json.WriteNumber("born", born)
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
```

Call the function with `"Ada"` and `1815`. It prints `{"name":"Ada","born":1815}`. The C# block
calls `Dispose` before reading the bytes. In F#, `use` keeps the writer open until the end of
the function, so call `Flush()` first.

When the function returns, the scope frees the writer, the buffer and the string. You can
return `output.WrittenCount` from a function that returns an integer. Keep `WrittenSpan` and
the decoded string inside the scope.

### Use an explicit arena

If you need to keep the finished text, you can copy it out of an
[object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html). Give the function an arena to use
again on the next call.

<!-- sample: samples/Json.cs free -->
```csharp
static void PrintPerson(Arena work, string name, int born)
{
    Arena.ObjectScope scope;
    // SAFETY: nothing made in the block is used after it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        var output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteString("name", name);
            json.WriteNumber("born", born);
            json.WriteEndObject();
        }
        Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
    }   // the buffer, the writer and the text are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing made in the scope is used after it">]
let printPerson (work: Arena) (name: string) (born: int) =
    arena work {
        let output = ArrayBufferWriter<byte>()
        use json = new Utf8JsonWriter(output)
        json.WriteStartObject()
        json.WriteString("name", name)
        json.WriteNumber("born", born)
        json.WriteEndObject()
        json.Flush()
        printfn "%s" (Encoding.UTF8.GetString(output.WrittenSpan))
    }   // the buffer, the writer and the text are freed here
```

Make the arena once, and pass it to every call:

<!-- sample: samples/Json.cs free-use -->
```csharp
Arena work = Arena.Create(4096);
PrintPerson(work, "Ada", 1815);
PrintPerson(work, "Alan", 1912);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(4096un)
printPerson work "Ada" 1815
printPerson work "Alan" 1912
```

```text
{"name":"Ada","born":1815}
{"name":"Alan","born":1912}
```

Without the scope, each call of the C# function leaves about 850 bytes. With it, 100 calls leave nothing.

- To return the text and not print it, copy it out of the scope: `return scope.CopyOut(text);` in C#, or
  `return text` in F#, where `arena { }` makes the copy. Only the copy then stays in memory.
- Calls that use the same arena must run one after another. Give each thread, and each task or fiber that
  can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

### Indent, and choose how characters are escaped

Set the options in the same function as the writer. Use `System.Text.Encodings.Web` for
`JavaScriptEncoder`. Call this function first with `false` for indented text, then with `true`
for relaxed escaping.

<!-- sample: sdk/test/fixtures/temporaryjsonwriter/Program.cs note -->
```csharp
static void PrintNote(bool relaxed)
{
    using var scope = Temporary.Open();
    var options = new JsonWriterOptions();
    if (relaxed)
        options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
    else
    {
        options.Indented = true;
        options.NewLine = "\n";
    }
    var output = new ArrayBufferWriter<byte>();
    using var json = new Utf8JsonWriter(output, options);
    json.WriteStartObject();
    json.WriteString("note", "say \"hi\" <b>");
    json.WriteNumber("ratio", 0.5);
    json.WriteEndObject();
    json.Flush();
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonwriter/Program.fs note -->
```fsharp no-check reason="the temporary_json_writer SDK test builds and runs it"
let printNote relaxed =
    use scope = Temporary.Open()
    let mutable options = JsonWriterOptions()
    if relaxed then
        options.Encoder <- JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    else
        options.Indented <- true
        options.NewLine <- "\n"
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output, options)
    json.WriteStartObject()
    json.WriteString("note", "say \"hi\" <b>")
    json.WriteNumber("ratio", 0.5)
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
```

```text
{
  "note": "say \u0022hi\u0022 \u003Cb\u003E",
  "ratio": 0.5
}
{"note":"say \"hi\" <b>","ratio":0.5}
```

The SDK can check these settings because the function starts with the defaults and sets
each option directly. Passing an options object into the function or changing the writer's
destination with `Reset` stops the build with `ZERO036`.

In the first output, the quotes and the `<` are written as `\u0022` and `\u003C`. That is the default.
The writer escapes everything that isn't plain ASCII, and all characters that mean something in HTML,
so you can put the text into a web page. A JSON reader turns the codes back into the characters.

The second output is easier to read. `UnsafeRelaxedJsonEscaping` escapes only what JSON requires, and
characters that would be invisible. "Unsafe" means that you must not put this text into HTML.

Numbers are written as in .NET. A `double` gets as few digits as are needed to read the same value back
(`0.1`, `1E+20`), and a `decimal` keeps its zeros (`1.50`).

<a id="read"></a>

## Read

Each call to `Read()` moves to the next **token**, a bracket, a property name or a value.
When you find a property you want, call `Read()` once more to get to its value.

To read one message after another in [zero mode](../../reference/glossary.html#zero-mode),
open a [temporary scope](../../memory/temporary/temporary-scopes.html) for each message.
Call `Show` for a string or `ShowBytes` if you already have UTF-8 bytes. Both call
`ReadFields` while the scope is open.

**These examples need a newer build than SDK 0.27.0.** Import `System`, `System.Text`
and `System.Text.Json`.

<!-- sample: sdk/test/fixtures/temporaryjsonreader/Program.cs read -->
```csharp
static void ReadFields(byte[] document)
{
    var reader = new Utf8JsonReader(document);
    while (reader.Read())
    {
        if (reader.TokenType != JsonTokenType.PropertyName)
            continue;
        if (reader.ValueTextEquals("name"))
        {
            reader.Read();
            Console.Write("name: ");
            Console.WriteLine(reader.GetString());
        }
        else if (reader.ValueTextEquals("born"))
        {
            reader.Read();
            Console.Write("born: ");
            Console.WriteLine(reader.GetInt32());
        }
        else
            reader.Skip();
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonreader/Program.fs read -->
```fsharp no-check reason="the temporary_json_reader SDK test builds and runs it"
let readFields (document: byte[]) =
    let mutable reader = Utf8JsonReader(document)
    while reader.Read() do
        if reader.TokenType = JsonTokenType.PropertyName then
            if reader.ValueTextEquals("name") then
                reader.Read() |> ignore
                Console.Write("name: ")
                Console.WriteLine(reader.GetString())
            elif reader.ValueTextEquals("born") then
                reader.Read() |> ignore
                Console.Write("born: ")
                Console.WriteLine(reader.GetInt32())
            else
                reader.Skip()
```

<!-- sample: sdk/test/fixtures/temporaryjsonreader/Program.cs show -->
```csharp
static void Show(string json)
{
    using var scope = Temporary.Open();
    ReadFields(Encoding.UTF8.GetBytes(json));
}

static void ShowBytes(byte[] document)
{
    using var scope = Temporary.Open();
    ReadFields(document);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonreader/Program.fs show -->
```fsharp no-check reason="the temporary_json_reader SDK test builds and runs it"
let show (json: string) =
    use scope = Temporary.Open()
    readFields (Encoding.UTF8.GetBytes(json))

let showBytes (document: byte[]) =
    use scope = Temporary.Open()
    readFields document
```

`Show` frees both the array made by `GetBytes` and the name made by `GetString` when it
returns. `ShowBytes` reads your array directly and frees only the decoded name. In either
case, print the name before the scope closes. A number read with `GetInt32` can also be
returned to the caller.

<!-- sample: sdk/test/fixtures/temporaryjsonreader/Program.cs input -->
```csharp
Show("""{"name":"Ada","born":1815,"tags":["math","poetry"]}""");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonreader/Program.fs input -->
```fsharp no-check reason="the temporary_json_reader SDK test builds and runs it"
show """{"name":"Ada","born":1815,"tags":["math","poetry"]}"""
```

```text
name: Ada
born: 1815
```

The code looks up properties by name, so it still works when the sender changes their order.
For a property it doesn't know, `Skip` jumps over the whole value, even a large array or object.
The example expects valid JSON with a string for `name` and an integer for `born`.
See [how to handle malformed input](#when-the-text-isnt-json) below.

These are the tokens of the document, in the order in which `Read()` returns them. The depth says how
many objects and arrays you are inside of:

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

### The reader uses almost no memory

The reader is a `ref struct`, a type that can exist only in local variables, so creating one puts
nothing on the heap. It reads directly from your bytes. The whole document must be in memory, in one
piece, before you start.

`GetString` does create a string. That matters in
[zero mode](../../reference/glossary.html#zero-mode), where by default a string stays in memory until
the program ends. If you only want to compare a text, use `ValueTextEquals`. To put it into a buffer
of your own, use `CopyString`. Neither creates a string.

So a function that takes out one number creates nothing at all:

<!-- sample: samples/Json.cs born -->
```csharp
static int BornIn(ReadOnlySpan<byte> document)
{
    var reader = new Utf8JsonReader(document);
    while (reader.Read())
    {
        if (reader.TokenType != JsonTokenType.PropertyName)
            continue;
        if (reader.ValueTextEquals("born"))
        {
            reader.Read();
            return reader.GetInt32();
        }
        reader.Skip();  // another property: not into its value
    }
    return 0;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Text.Json

let bornIn (document: byte[]) =
    let mutable reader = Utf8JsonReader(document)
    let mutable born = 0
    let mutable found = false
    while not found && reader.Read() do
        if reader.TokenType = JsonTokenType.PropertyName then
            if reader.ValueTextEquals("born") then
                reader.Read() |> ignore
                born <- reader.GetInt32()
                found <- true
            else
                reader.Skip()  // another property: not into its value
    born
```

<!-- sample: samples/Json.cs born-use -->
```csharp
Console.WriteLine(BornIn("{\"name\":\"Alan\",\"born\":1912}"u8));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
Console.WriteLine(bornIn """{"name":"Alan","born":1912}"""B)
```

It prints `1912`. `Skip` jumps over the values of other properties, so a `born` inside one of them, such as the
birth year of a parent, isn't taken by mistake. After 100 calls, the program uses no more memory than before. For a string from the document,
use an [object scope](#use-an-explicit-arena).

### Numbers

`GetInt32` and the other calls for whole numbers accept only a whole number that fits. For `1.5`, `1e2`
or `99999999999` they throw a `FormatException`. `TryGetInt32` returns false instead.

`GetDouble` accepts every number, and gives infinity for one that is too large. `GetDecimal` keeps zeros
at the end, so `1.50` stays `1.50`.

### JSON with comments or extra commas

Strict JSON has no comments and no comma after the last item. `JsonReaderOptions` allows them, and also
several values one after another. It can also change how deep the document may be, which is 64 levels by
default. The temporary scope check currently accepts only the default reader options.

<a id="text-that-isnt-json"></a>

## When the text isn't JSON

A missing quote or a stray letter can stop a whole batch. In a native Zero
program, [`Catch.Run`](../../errors/recover-from-errors.html) lets you report the
bad input and continue with the next one. It returns the exception on failure
and `null` on success.

If you have a string and want to check the whole document, parse it once
inside a [temporary scope](../../memory/temporary/temporary-scopes-newer.html). Print the
location before the scope closes and return just a Boolean. This example
needs a **native SDK build newer than 0.27.0**.

<!-- sample: sdk/test/fixtures/temporaryjson/Program.cs check -->
```csharp
static bool CheckJson(string json)
{
    using var scope = Temporary.Open();
    Exception error = Parse(json);
    if (error == null) return true;
    if (error is JsonException problem)
    {
        var line = problem.LineNumber;
        var offset = problem.BytePositionInLine;
        if (line.HasValue && offset.HasValue)
        {
            Console.Write("Invalid JSON at line ");
            Console.Write(line.Value);
            Console.Write(", byte ");
            Console.WriteLine(offset.Value);
            return false;
        }
    }
    Console.WriteLine("Could not read JSON");
    return false;
}

static Exception Parse(string json)
{
    return Catch.Run(() => JsonDocument.Parse(json).Dispose());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjson/Program.fs check -->
```fsharp no-check reason="the temporary_json SDK test builds and runs it"
let parse (json: string) =
    Catch.Run(Action(fun () -> JsonDocument.Parse(json).Dispose()))

let checkJson (json: string) =
    use scope = Temporary.Open()
    match parse json with
    | null -> true
    | :? JsonException as problem ->
        let line = problem.LineNumber
        let offset = problem.BytePositionInLine
        if line.HasValue && offset.HasValue then
            Console.Write("Invalid JSON at line ")
            Console.Write(line.Value)
            Console.Write(", byte ")
            Console.WriteLine(offset.Value)
        else Console.WriteLine("Could not read JSON")
        false
    | _ ->
        Console.WriteLine("Could not read JSON")
        false
```

Try a letter where the third number should be.

<!-- sample: sdk/test/fixtures/temporaryjson/Program.cs bad-input -->
```csharp
bool valid = CheckJson("[1,\n 2,\n x]");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjson/Program.fs bad-input -->
```fsharp no-check reason="the temporary_json SDK test builds and runs it"
let valid = checkJson "[1,\n 2,\n x]"
```

```text
Invalid JSON at line 2, byte 1
```

The function returns `false`. Both numbers start at zero. The `x` is on the
third line, one byte after the start of that line. The offset counts UTF-8
bytes. In `["é",x]` the `x` is at byte 6 because `é` takes two bytes.

The helper creates the callback after the scope opens. The document,
callback and any exception are freed together. The text `null` is valid JSON,
so the function returns `true` for it.

If you only need to know whether a message is valid JSON, you can read to
the end without building a `JsonDocument`. Create the reader inside the callback
so it stays local to that call.

<!-- sample: sdk/test/fixtures/temporaryjsonreader/Program.cs validate -->
```csharp
static bool Check(string json)
{
    using var scope = Temporary.Open();
    return TryRead(Encoding.UTF8.GetBytes(json)) == null;
}

static Exception TryRead(byte[] document)
{
    return Catch.Run(() =>
    {
        var reader = new Utf8JsonReader(document);
        while (reader.Read()) { }
    });
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonreader/Program.fs validate -->
```fsharp no-check reason="the temporary_json_reader SDK test builds and runs it"
let tryRead (document: byte[]) =
    Catch.Run(Action(fun () ->
        let mutable reader = Utf8JsonReader(document)
        while reader.Read() do ()))

let check (json: string) =
    use scope = Temporary.Open()
    match tryRead (Encoding.UTF8.GetBytes(json)) with
    | null -> true
    | _ -> false
```

`Check("[1,2]")` returns `true` and `Check("[1,x]")` returns `false`. If you're
already reading fields, handle errors in the same pass. The reader reports
the same line and byte positions as `JsonDocument`. To diagnose a value of the
wrong type, see [the path to the property](serialize-json.html#when-the-json-doesnt-fit).

<a id="dates"></a>

## Dates

JSON has no type for dates. .NET writes them as strings in the ISO 8601 form, and so does the writer
here. `GetDateTime` and `GetDateTimeOffset` read them back:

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

For many messages, give each write its own buffer. Pass the two dates to this function.
The temporary scope frees the text after printing. To read dates from an existing message,
use the reader above outside this scope.

<!-- sample: sdk/test/fixtures/temporaryjsonwriter/Program.cs dates -->
```csharp
static void PrintDates(DateTime utc, DateTimeOffset there)
{
    using var scope = Temporary.Open();
    var output = new ArrayBufferWriter<byte>();
    using var json = new Utf8JsonWriter(output);
    json.WriteStartObject();
    json.WriteString("utc", utc);
    json.WriteString("istanbul", there);
    json.WriteEndObject();
    json.Flush();
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonwriter/Program.fs dates -->
```fsharp no-check reason="the temporary_json_writer SDK test builds and runs it"
let printDates (utc: DateTime) (there: DateTimeOffset) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output)
    json.WriteStartObject()
    json.WriteString("utc", utc)
    json.WriteString("istanbul", there)
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
```

The end of the text says which time zone is meant:

| The text ends with | Written for | `GetDateTime` returns |
|---|---|---|
| `Z` | a UTC `DateTime` | a UTC `DateTime` |
| an offset, such as `+03:00` | a local `DateTime`, or a `DateTimeOffset` | the same moment in local time |
| nothing | a `DateTime` without a kind | a `DateTime` without a kind |

`GetDateTimeOffset` reads a date that has neither `Z` nor an offset as local time.

The reader accepts these forms, as .NET does:

```text
  2026-12-01                          a date alone, at midnight
  2026-12-01T09:30                    seconds may be left out
  2026-12-01T09:30:15.123456789       up to 16 fraction digits, 7 kept
  2026-12-01T24:00                    the end of the day: the next one's 00:00
  2026-12-01T09:30Z                   UTC
  2026-12-01T09:30+03:00              an offset: hh:mm, or hh alone
  2026-12-01T09:30-02                 (not +0300: the colon is needed)
```

Anything else throws `FormatException`, for example a space in place of the `T`, February 30, or an
offset of more than 14 hours. `TryGetDateTime` returns false instead.

## Guids

A `Guid` is written as a string with dashes, and `GetGuid` reads it back. `id` is a `Guid` made
earlier:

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

To write many IDs, pass each `Guid` to this function. It prints one object per call and
frees the bytes before the next call.

<!-- sample: sdk/test/fixtures/temporaryjsonwriter/Program.cs id -->
```csharp
static void PrintId(Guid id)
{
    using var scope = Temporary.Open();
    var output = new ArrayBufferWriter<byte>();
    using var json = new Utf8JsonWriter(output);
    json.WriteStartObject();
    json.WriteString("id", id);
    json.WriteEndObject();
    json.Flush();
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryjsonwriter/Program.fs id -->
```fsharp no-check reason="the temporary_json_writer SDK test builds and runs it"
let printId (id: Guid) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output)
    json.WriteStartObject()
    json.WriteString("id", id)
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
```

There are three `Read()` calls because the third token is the value, after `{` and the name.

`GetGuid` accepts only this form, in upper or lower case. A Guid in braces, or without dashes, throws
`FormatException`. `TryGetGuid` returns false instead.

## Differences from .NET

- The reader needs the whole document as one span. In .NET it can also read a document in several
  parts, or from a `ReadOnlySequence`.
- The writer has no `FlushAsync`, `DisposeAsync` or `JsonEncodedText`.
- `JavaScriptEncoder` has the two encoders shown above. You can't create another one.
- In .NET the reader's exception is a `JsonReaderException`, an internal type derived from
  `JsonException`. The message is the same.

See also: [Read and write XML piece by piece](read-and-write-xml.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_json_reader` checks the C# and F# reader examples, malformed
  input and memory use across 100 calls after warmup.
- `sdk/test/run.sh temporary_json` checks the C# and F# error locations and memory use
  on valid and malformed inputs.
- `sdk/test/fixtures/temporaryjsonwriter/` runs the temporary writer examples in C# and F#.
- `samples/Json.cs` runs the other C# examples, and `samples/JsonErrors.cs` checks the exceptions.
- `scripts/json-check` compares the reader, the writer and `JsonDocument` with .NET 11's over millions of
  random documents and writer calls, right and wrong: the bytes written, every token's type, position and
  text, the values read, every element's answers, and the message of every exception.
