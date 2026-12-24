---
title: Read and write XML piece by piece
index: 16
---

# Read and write XML piece by piece

You want to write XML with a layout you control completely, such as a news feed, or read a file that is
too large to keep in memory. `XmlWriter` and `XmlReader` do this. They handle one piece of the document
at a time, such as the start of an element or a text.

Most programs are better served by one of the two other pages:

| You want to | Use |
|---|---|
| save and load objects of your own classes | [Turn objects into XML and back](serialize-xml.html) |
| look up or change some values in a document | [Use XML documents](use-xml-documents.html) |
| write or read the pieces yourself | this page |

It may look simpler to build XML by joining strings. But then the first value with a `&` or a `<` in it
breaks the document. The writer takes care of that.

## Write

You tell the writer what comes next: an element starts, an attribute, an element with a text in it, the
element ends. This writes into a `StringBuilder`:

<!-- sample: samples/XmlWriting.cs write -->
```csharp
var text = new StringBuilder();
var settings = new XmlWriterSettings { Indent = true, NewLineChars = "\n" };
using (XmlWriter xml = XmlWriter.Create(text, settings))
{
    xml.WriteStartElement("library");
    xml.WriteStartElement("book");
    xml.WriteAttributeString("id", "7");
    xml.WriteElementString("title", "Dune & Children <1>");
    xml.WriteElementString("year", "1965");
    xml.WriteEndElement();
    xml.WriteComment(" more to come ");
    xml.WriteEndElement();
}
Console.WriteLine(text);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let text = StringBuilder()
let writeLibrary () =
    let settings = XmlWriterSettings(Indent = true, NewLineChars = "\n")
    use xml = XmlWriter.Create(text, settings)
    xml.WriteStartElement("library")
    xml.WriteStartElement("book")
    xml.WriteAttributeString("id", "7")
    xml.WriteElementString("title", "Dune & Children <1>")
    xml.WriteElementString("year", "1965")
    xml.WriteEndElement()
    xml.WriteComment(" more to come ")
    xml.WriteEndElement()
writeLibrary ()
printfn "%s" (text.ToString())
```

```text
<?xml version="1.0" encoding="utf-16"?>
<library>
  <book id="7">
    <title>Dune &amp; Children &lt;1&gt;</title>
    <year>1965</year>
  </book>
  <!-- more to come -->
</library>
```

The types are in `System.Xml`, and `StringBuilder` is in `System.Text`. In the title, `&` became
`&amp;` and `<` became `&lt;`. When somebody reads the document, they become the original characters
again.

The first line says `utf-16` because strings in .NET are UTF-16. For a file or a network connection, pass
a `Stream` to `XmlWriter.Create`. The writer then uses UTF-8, unless `settings.Encoding` says something
else, and puts a byte order mark at the start. You can also pass a `TextWriter`.

The writer also checks your calls. A second outermost element, an attribute after the content of its
element, a name that isn't allowed, or a character that XML can't hold throws an exception. In
[zero mode](../../concepts/glossary.html#zero-mode), that ends the program unless you run the code with
[`Catch.Run`](../errors/recover-from-errors.html).

### Free what the writer made

The writer, its settings and the text are objects. In [zero mode](../../concepts/glossary.html#zero-mode) there is
no garbage collector, and `Dispose` doesn't free memory, so they stay until the program ends. That is fine if you
write one document. A program that writes one for each request or message must free them.

Open a [temporary scope](../memory/temporary-scopes.html) for each book. Create the
`StringBuilder`, settings and writer inside the function. Print the finished text before
the scope closes. Then the buffers and text are freed together.

**The XML examples with `Temporary.Open()` need a newer build than SDK 0.27.0.**
With 0.27.0, use [an explicit arena](#use-an-explicit-arena).

<!-- sample: sdk/test/fixtures/temporaryxml/Program.cs write -->
```csharp
static void PrintBook(string id, string title)
{
    using var scope = Temporary.Open();
    var text = new StringBuilder();
    var settings = new XmlWriterSettings { OmitXmlDeclaration = true };
    using (XmlWriter xml = XmlWriter.Create(text, settings))
    {
        xml.WriteStartElement("book");
        xml.WriteAttributeString("id", id);
        xml.WriteElementString("title", title);
        xml.WriteEndElement();
    }
    Console.WriteLine(text.ToString());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryxml/Program.fs write -->
```fsharp no-check reason="the temporary_xml SDK test builds and runs it"
let printBook (id: string) (title: string) =
    use scope = Temporary.Open()
    let text = StringBuilder()
    let settings = XmlWriterSettings(OmitXmlDeclaration = true)
    use xml = XmlWriter.Create(text, settings)
    xml.WriteStartElement("book")
    xml.WriteAttributeString("id", id)
    xml.WriteElementString("title", title)
    xml.WriteEndElement()
    xml.Flush()
    Console.WriteLine(text.ToString())
```

With `"7"` and `"Dune & Children <1>"`, the function prints this line.

```text
<book id="7"><title>Dune &amp; Children &lt;1&gt;</title></book>
```

The C# block closes the writer before you read the text. In F#, `use` keeps the writer
open until the function returns, so call `Flush()` first. Passing in a builder from
outside the scope stops the build with `ZERO036` because it could keep a new buffer.

### Use an explicit arena

To keep the finished text, use an object scope and copy the string out. You supply the
[arena](../../concepts/glossary.html#arena) and can reuse it on the next call. Here is
the same function with an arena.

<!-- sample: samples/XmlWriting.cs free -->
```csharp
static void PrintBook(Arena work, string id, string title)
{
    Arena.ObjectScope scope;
    // SAFETY: nothing made in the block is used after it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        var text = new StringBuilder();
        var settings = new XmlWriterSettings { OmitXmlDeclaration = true };
        using (XmlWriter xml = XmlWriter.Create(text, settings))
        {
            xml.WriteStartElement("book");
            xml.WriteAttributeString("id", id);
            xml.WriteElementString("title", title);
            xml.WriteEndElement();
        }
        Console.WriteLine(text);
    }   // the writer, its settings and the text are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing made in the scope is used after it">]
let printBook (work: Arena) (id: string) (title: string) =
    arena work {
        let text = StringBuilder()
        let settings = XmlWriterSettings(OmitXmlDeclaration = true)
        use xml = XmlWriter.Create(text, settings)
        xml.WriteStartElement("book")
        xml.WriteAttributeString("id", id)
        xml.WriteElementString("title", title)
        xml.WriteEndElement()
        xml.Flush()
        printfn "%s" (text.ToString())
    }   // the writer, its settings and the text are freed here
```

Make the arena once, and pass it to every call:

<!-- sample: samples/XmlWriting.cs free-use -->
```csharp
Arena work = Arena.Create(16 * 1024);
PrintBook(work, "7", "Dune");
PrintBook(work, "8", "Emma");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(16un * 1024un)
printBook work "7" "Dune"
printBook work "8" "Emma"
```

```text
<book id="7"><title>Dune</title></book>
<book id="8"><title>Emma</title></book>
```

Without the scope, each call of the C# function leaves about 14 KB, most of it the writer's buffers. With it, 100
calls leave nothing.

- To return the text and not print it, copy it out of the scope: `return scope.CopyOut(text.ToString());` in C#, or
  `return text.ToString()` in F#, where `arena { }` makes the copy. Only the copy then stays in memory.
- Calls that use the same arena must run one after another. Give each thread, and each task or fiber that
  can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

### Write names in a namespace

Many XML formats put their names in a **namespace**, which is a text, usually a web address, that keeps
the names of one format apart from the same names in another. Give it with each name, and the writer
adds the `xmlns` declarations. For repeated messages, give each one a fresh builder in a
[temporary scope](#free-what-the-writer-made).

<!-- sample: sdk/test/fixtures/temporaryxml/Program.cs feed -->
```csharp
static void PrintFeed(string title)
{
    using var scope = Temporary.Open();
    var text = new StringBuilder();
    var settings = new XmlWriterSettings { OmitXmlDeclaration = true };
    using (var xml = XmlWriter.Create(text, settings))
    {
        xml.WriteStartElement("feed", "http://www.w3.org/2005/Atom");
        xml.WriteStartElement("m", "entry", "urn:media");
        xml.WriteAttributeString("lang", "urn:meta", "en");
        xml.WriteElementString("title", "http://www.w3.org/2005/Atom", title);
        xml.WriteEndElement();
        xml.WriteEndElement();
    }
    Console.WriteLine(text.ToString());
}
```

Calling `PrintFeed("Hi")` prints this XML.

```text
<feed xmlns="http://www.w3.org/2005/Atom"><m:entry p2:lang="en" xmlns:p2="urn:meta" xmlns:m="urn:media"><title>Hi</title></m:entry></feed>
```

In `WriteStartElement("m", "entry", "urn:media")`, `m` is the **prefix**, a short name for the
namespace. The attribute `lang` has a namespace but no prefix. An attribute needs one, so the writer
made up `p2`. .NET's writer does the same.

## Read some values

The reader goes through the document from start to end and keeps only the piece it is on. So the reader
itself needs the same small amount of memory for a document of any size.

The strings that you take from it are extra. `Value`, `GetAttribute` and `ReadElementContentAsString` make a
new string each time, and in [zero mode](../../concepts/glossary.html#zero-mode) a string stays in memory
until the program ends, unless you free it with a
[temporary scope](#read-one-book-per-call) or an [explicit arena](#use-an-explicit-arena). Reading 200,000 short titles took about 13 MB,
measured on a Mac with SDK 0.27.0. `ReadElementContentAsInt` and the other number methods
also make a string first, and leave about 40 bytes for each number. So take only the values you need.

Usually you move to the element you want, and then read the values inside it in their order. The
example reads this document, which is in the string `library`:

```xml
<?xml version="1.0"?>
<!-- the shelf -->
<library xmlns:m="urn:media">
  <book id="7" m:format='paper'>
    <title>Dune &amp; Children &lt;1&gt; &#x263A;</title>
    <year>1965</year>
    <price>9.50</price>
    <inStock>true</inStock>
    <blurb><![CDATA[a <b>bold</b> story]]></blurb>
    <?index dune?>
    <m:cover/>
  </book>
</library>
```

<!-- sample: samples/XmlReading.cs typed -->
```csharp
var settings = new XmlReaderSettings
{
    IgnoreWhitespace = true,
    IgnoreComments = true,
};
using (var reader = XmlReader.Create(new StringReader(library), settings))
{
    reader.ReadToFollowing("book");
    string? id = reader.GetAttribute("id");
    string? format = reader.GetAttribute("format", "urn:media");
    string? m = reader.LookupNamespace("m");
    Console.WriteLine($"book {id}, format {format}, m is {m}");
    reader.ReadStartElement("book");
    string title = reader.ReadElementContentAsString();
    int year = reader.ReadElementContentAsInt();
    decimal price = reader.ReadElementContentAsDecimal();
    bool inStock = reader.ReadElementContentAsBoolean();
    Console.WriteLine($"{title}, {year}, {price}, {inStock}");
    Console.WriteLine($"blurb: {reader.ReadElementContentAsString()}");
    Console.WriteLine($"now on {Kind(reader.NodeType)} {reader.Name}");
    reader.Skip();
    Console.WriteLine($"after Skip: {Kind(reader.NodeType)} {reader.Name}");
}
```

```text
book 7, format paper, m is urn:media
Dune & Children <1> ☺, 1965, 9.50, True
blurb: a <b>bold</b> story
now on ProcessingInstruction index
after Skip: Element m:cover
```

- The settings leave out the comments and the spaces between elements. Without `IgnoreWhitespace`, the
  reader also stops at every line break between two elements.
- `ReadToFollowing("book")` moves forward to the next `book` element. While the reader is on it, you can
  get its attributes with `GetAttribute`.
- `ReadStartElement` goes into the element, to its first child.
- `ReadElementContentAsInt` and the similar calls read the text of an element as a type, and move behind
  the element. They expect the elements in this order. If the order can change, look at `reader.Name`
  first, or use an [`XDocument`](use-xml-documents.html).
- `Skip` jumps over a piece with everything in it.

`Kind` is a function in the sample that gives the name of a `NodeType`. It is there because some
targets, such as microcontrollers, print an enum as its number.

### Read one book per call

For many messages like the one above, put the reader in a [temporary scope](#free-what-the-writer-made).
The following function prints the first book's ID and title, then returns the year.
It expects the title and year in that order. If there is no book it returns `-1`.

<!-- sample: sdk/test/fixtures/temporaryxml/Program.cs read -->
```csharp
static int PrintTitle(string library)
{
    using var scope = Temporary.Open();
    var settings = new XmlReaderSettings
    {
        IgnoreWhitespace = true,
        IgnoreComments = true
    };
    using var input = new StringReader(library);
    using var reader = XmlReader.Create(input, settings);
    if (!reader.ReadToFollowing("book")) return -1;
    Console.WriteLine(reader.GetAttribute("id"));
    reader.ReadStartElement("book");
    Console.WriteLine(reader.ReadElementContentAsString());
    return reader.ReadElementContentAsInt();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryxml/Program.fs read -->
```fsharp no-check reason="the temporary_xml SDK test builds and runs it"
let printTitle (library: string) =
    use scope = Temporary.Open()
    let settings =
        XmlReaderSettings(IgnoreWhitespace = true, IgnoreComments = true)
    use input = new StringReader(library)
    use reader = XmlReader.Create(input, settings)
    if reader.ReadToFollowing("book") then
        Console.WriteLine(reader.GetAttribute("id"))
        reader.ReadStartElement("book")
        Console.WriteLine(reader.ReadElementContentAsString())
        reader.ReadElementContentAsInt()
    else -1
```

`StringReader` is in `System.IO`. Create it and the settings inside the scope. A reader
supplied by a caller could keep a reference to the temporary buffer. The SDK also refuses
an outside settings object because its name table could keep strings from the document.

With the example above, the function prints `7` and `Dune & Children <1> ☺`. The number
`1965` can leave the scope. Returning the title stops the build with `ZERO035`.
To keep a string, use [an explicit arena](#use-an-explicit-arena) and `CopyOut`.

## Read every piece

A **node** is what the reader calls one piece: the start of an element, its end, a text, a comment and
so on. Each call to `Read()` moves to the next one, and returns false at the end. This loop prints all
nodes of the same document, with the line and position of each:

<!-- sample: samples/XmlReading.cs nodes -->
```csharp
using (XmlReader reader = XmlReader.Create(new StringReader(library)))
{
    var lines = (IXmlLineInfo)reader;
    while (reader.Read())
    {
        string indent = new string(' ', reader.Depth * 2);
        string value = reader.HasValue
            ? " = \"" + Show(reader.Value) + "\"" : "";
        string empty = reader.IsEmptyElement ? " (empty)" : "";
        string at = $"{lines.LineNumber}:{lines.LinePosition}";
        string kind = Kind(reader.NodeType);
        string name = reader.Name;
        Console.WriteLine($"{indent}{kind} {name}{value}{empty} at {at}");
        bool element = reader.NodeType == XmlNodeType.Element;
        if (element && reader.HasAttributes)
        {
            while (reader.MoveToNextAttribute())
            {
                // An attribute is one deeper than its element.
                string inner = new string(' ', reader.Depth * 2);
                string ns = reader.NamespaceURI;
                Console.WriteLine($"{inner}@{reader.LocalName} prefix " +
                    $"'{reader.Prefix}' ns '{ns}' = {reader.Value}");
            }
            reader.MoveToElement();
        }
    }
    Console.WriteLine($"EOF {reader.EOF}");
}
```

The output starts like this:

```text
XmlDeclaration xml = "version="1.0"" at 1:3
Whitespace  = "\n" at 1:22
Comment  = " the shelf " at 2:5
Whitespace  = "\n" at 2:19
Element library at 3:2
  @m prefix 'xmlns' ns 'http://www.w3.org/2000/xmlns/' = urn:media
  Whitespace  = "\n  " at 3:30
  Element book at 4:4
    @id prefix '' ns '' = 7
    @format prefix 'm' ns 'urn:media' = paper
...
```

Attributes aren't nodes of their own in this loop. You reach them from their element with
`MoveToNextAttribute`, and go back to the element with `MoveToElement`. `Depth` tells you how many
elements you are inside of. `Show` is another function of the sample. It prints a line break as `\n`.

If you only need a count, each call to `Read()` gives you one more node. This version
doesn't build a string for each line. It uses the same [temporary scope](#read-one-book-per-call)
as the book reader.

<!-- sample: sdk/test/fixtures/temporaryxml/Program.cs nodes -->
```csharp
static int CountNodes(string xml)
{
    using var scope = Temporary.Open();
    using var reader = XmlReader.Create(new StringReader(xml));
    int count = 0;
    while (reader.Read()) count++;
    return count;
}
```

For `<a><b/>text</a>` the count is four. The empty element `<b/>` is one node.
For the full listing above, use [an explicit arena](#use-an-explicit-arena) to free the
formatted strings after printing.

## When the document is wrong

If the text isn't valid XML, the reader throws an `XmlException`. Its message says what is wrong, and
gives the line and the position, both counted from 1. For `<a><b></a>`:

```text
The 'b' start tag on line 1 position 5 does not match the end tag of 'a'. Line 1, position 9.
```

The reader finds out the encoding by itself, from the byte order mark or from the first line of the
document. It knows UTF-8, UTF-16 and UCS-4 in both byte orders, and Latin-1.

## Differences from .NET

**`XmlWriter`**

- It writes to a `Stream`, a `TextWriter` or a `StringBuilder`. It can't open a file by its name.
- If you choose an encoding that can't hold a character, the character isn't replaced by a code such as
  `&#x263A;`, as .NET does. Use UTF-8 or UTF-16, which can hold every character.
- It has no async methods, and can't write into another `XmlWriter`.

**`XmlReader`**

- It doesn't process a DTD, which is a description of the format at the start of some documents, in a
  `DOCTYPE`. By default the reader refuses such a document, as in .NET. With `DtdProcessing.Ignore` it
  skips the DTD. `DtdProcessing.Parse` throws `NotSupportedException`. So the only entities are XML's own,
  such as `&amp;`.
- `XmlResolver`, validation, async methods, `ReadValueChunk`, `ReadContentAsBase64`, `ReadSubtree` and
  `DateTime` values don't exist.

**Both**

- `XmlException` derives from `Exception`. In .NET it derives from `SystemException`, which the library
  doesn't have.

See also: [Read and write JSON piece by piece](read-and-write-json.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/fixtures/temporaryxml/` runs the temporary scope examples in C# and F#.
- `samples/XmlWriting.cs` and `samples/XmlReading.cs` run the other C# examples.
- Both types are made from .NET's own code. `scripts/xml-check` compares what they write and read, and the
  messages of their exceptions, with .NET 11 over random calls and random documents, right and broken.
