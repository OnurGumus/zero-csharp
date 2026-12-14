---
title: Read and write XML
index: 7
---

# Read and write XML

Feeds, configuration files, office documents and older web services speak XML. Writing it with string
concatenation breaks at the first `&` or `<` in a value, and picking it apart with `IndexOf` breaks at
the first document laid out differently, or the first namespace. `lib/` has .NET's three ways of
handling it, so code written against them compiles here and on .NET alike:

```text
XmlWriter    one node after another, out      a feed, a report, a SOAP request
XmlReader    one node after another, in       a large file, or picking out a few values
XDocument    the whole document as a tree     changing a document, or asking it questions
```

To turn whole objects into XML and back, without a line per element, see
[Turn objects into XML and back](serialize-xml.html): `XmlSerializer`, built on these.

`samples/XmlWriting.cs`, `samples/XmlReading.cs`, `samples/XDocuments.cs` and
`samples/XmlDocuments.cs` run every example below. Each is ported from .NET's own code, so what it
writes, what it reads and the messages of its exceptions are .NET's: `scripts/xml-check` compares
all four with .NET 11 over random calls and random documents, right and broken.

## Write

An `XmlWriter` is told the document one node at a time. It escapes what needs escaping, adds the
`xmlns` declarations, indents if asked, and checks that what it is told stays well formed:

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

`XmlWriter.Create` writes to a `StringBuilder` (the declaration then says `utf-16`, as on .NET), a
`TextWriter`, or a `Stream` in `Settings.Encoding`: UTF-8 with a byte order mark unless told
otherwise. A second root element, an attribute after content, a name that isn't a name or a character
XML can't hold throws, with .NET's message. A throw ends the program unless a
[`Catch.Run`](../errors/recover-from-errors.html) is waiting for it.

Namespaces are given with each name. The writer declares each one where it is first used, and makes
up a prefix (`p1`, `p2`...) for an attribute in a namespace that has none in scope, as .NET's does:

<!-- sample: samples/XmlWriting.cs namespaces -->
```csharp
text.Clear();
var oneLine = new XmlWriterSettings { OmitXmlDeclaration = true };
using (XmlWriter xml = XmlWriter.Create(text, oneLine))
{
    xml.WriteStartElement("feed", "http://www.w3.org/2005/Atom");
    xml.WriteStartElement("m", "entry", "urn:media");
    xml.WriteAttributeString("lang", "urn:meta", "en");
    xml.WriteElementString("title", "http://www.w3.org/2005/Atom", "Hi");
    xml.WriteEndElement();
    xml.WriteEndElement();
}
Console.WriteLine(text);
```

```text
<feed xmlns="http://www.w3.org/2005/Atom"><m:entry p2:lang="en" xmlns:p2="urn:meta" xmlns:m="urn:media"><title>Hi</title></m:entry></feed>
```

## Read

An `XmlReader` goes the other way: each `Read` moves it to the next node, and its properties say what
that node is. It keeps only the node it is on, so a document of any size reads in the same memory:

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

(`Kind` turns the node type into its name; zero mode prints an enum as its number.) Most code doesn't
walk every node: it skips to an element, reads its content as the type it holds, and skips what it
doesn't want. `XmlReaderSettings` can drop whitespace and comments on the way:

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

The reader finds the encoding as .NET's does, from a byte order mark or the declaration: UTF-8, UTF-16
and UCS-4 in either byte order, and Latin-1. Text that isn't well formed throws `XmlException`, whose
message says what was wrong and where, line and position counted from 1.

## Change a document: XDocument

A reader and a writer go through a document once, front to back. To change a document, or to ask it
questions in any order, LINQ to XML reads it into a tree of objects:

```text
<library>                                XDocument
  <book id="1">                           └ XElement library
    <title>Dune</title>                     ├ XElement book
  </book>                                   │   ├ XAttribute id = "1"
</library>                                  │   └ XElement title
                                            │       └ XText "Dune"
                                            └ ...
```

Each element knows its parent, its attributes and its children; `Elements`, `Descendants`,
`Ancestors` and the others walk the tree, and a cast reads a value as a number or a `bool`:

<!-- sample: samples/XDocuments.cs parse -->
```csharp
XDocument doc = XDocument.Parse("""
    <library>
      <book id="1" year="1965"><title>Dune</title></book>
      <book id="2" year="1949"><title>1984</title></book>
    </library>
    """);
foreach (XElement book in doc.Root!.Elements("book"))
{
    string title = book.Element("title")!.Value;
    int year = (int)book.Attribute("year")!;
    Console.WriteLine($"{title}: {year}");
}
```

```text
Dune: 1965
1984: 1949
```

Changing the tree is a matter of calling methods on it, and `ToString` (or `Save`) writes it out
again, indented unless `SaveOptions.DisableFormatting` says otherwise:

<!-- sample: samples/XDocuments.cs change -->
```csharp
XElement? first = doc.Root!.Element("book");
first!.SetAttributeValue("year", 1966);
first.Add(new XElement("author", "Frank Herbert"));
XElement? second = null;
foreach (XElement book in doc.Root!.Elements("book"))
    if ((string?)book.Attribute("id") == "2")
        second = book;
second!.Remove();
doc.Root!.Add(new XElement("book",
    new XAttribute("id", 3),
    new XElement("title", "Emma")));
Console.WriteLine(doc);
```

```text
<library>
  <book id="1" year="1966">
    <title>Dune</title>
    <author>Frank Herbert</author>
  </book>
  <book id="3">
    <title>Emma</title>
  </book>
</library>
```

A tree is also the shortest way to build a document in code: a constructor takes the name, then any
mix of attributes, child elements and text. A name in a namespace is an `XNamespace` plus a local
name, and the namespaces are declared when the tree is written:

<!-- sample: samples/XDocuments.cs build -->
```csharp
XNamespace atom = "http://www.w3.org/2005/Atom";
var feed = new XElement(atom + "feed",
    new XElement(atom + "title", "News"),
    new XElement(atom + "entry",
        new XAttribute(XNamespace.Xml + "lang", "en"),
        new XElement(atom + "title", "Hello & welcome")));
Console.WriteLine(feed.ToString(SaveOptions.DisableFormatting));
```

```text
<feed xmlns="http://www.w3.org/2005/Atom"><title>News</title><entry xml:lang="en"><title>Hello &amp; welcome</title></entry></feed>
```

`XDocument.Parse` and `Load` take `LoadOptions.PreserveWhitespace` (keep the whitespace between
elements) and `LoadOptions.SetLineInfo` (each node's line and position, through `IXmlLineInfo`). An
element added somewhere when it already has a parent is copied, as on .NET, and `XNode.DeepEquals`
compares two trees by what they hold. The tree's objects, and the strings in it, come from wherever
objects come from, which can be an arena; the names (`XName`, `XNamespace`) are kept for the whole
program, since .NET compares them by reference.

## Edit a document the DOM way: XmlDocument

`XmlDocument` is the older tree, the W3C DOM: nodes with `ParentNode`, `FirstChild` and
`NextSibling`, made by the document (`CreateElement`, `CreateTextNode`) and put in place with
`AppendChild`, `InsertBefore` or `RemoveChild`. LINQ to XML is shorter to write and to query; choose
`XmlDocument` for code written against it already, for markup read straight into a node
(`InnerXml`), or when the same nodes must be shared with code that expects `XmlNode`:

<!-- sample: samples/XmlDocuments.cs load -->
```csharp
var doc = new XmlDocument();
doc.LoadXml("""
    <library>
      <book id="1" year="1965"><title>Dune</title></book>
      <book id="2" year="1949"><title>1984</title></book>
    </library>
    """);
foreach (XmlElement? book in doc.GetElementsByTagName("book"))
{
    string title = book!["title"]!.InnerText;
    Console.WriteLine($"{title}: {book.GetAttribute("year")}");
}
```

```text
Dune: 1965
1984: 1949
```

`GetElementsByTagName` returns a live list: it follows the changes made to the document after it.
A node belongs to the document that created it, wherever it is in the tree or out of it; moving a
node to another document takes `ImportNode`, which copies it.

<!-- sample: samples/XmlDocuments.cs edit -->
```csharp
XmlElement first = (XmlElement)doc.DocumentElement!.FirstChild!;
first.SetAttribute("year", "1966");
XmlElement author = doc.CreateElement("author");
author.InnerText = "Frank Herbert";
first.AppendChild(author);
XmlNode? second = first.NextSibling;
doc.DocumentElement!.RemoveChild(second!);
XmlElement added = doc.CreateElement("book");
added.SetAttribute("id", "3");
added.InnerXml = "<title>Emma</title><note>&lt;new&gt;</note>";
doc.DocumentElement!.AppendChild(added);
Console.WriteLine(doc.OuterXml);
```

```text
<library><book id="1" year="1966"><title>Dune</title><author>Frank Herbert</author></book><book id="3"><title>Emma</title><note>&lt;new&gt;</note></book></library>
```

`OuterXml` writes the node as it is; `Save` writes the whole document, indented unless
`PreserveWhitespace` is set, with an XML declaration for the writer's encoding:

<!-- sample: samples/XmlDocuments.cs save -->
```csharp
var text = new StringWriter();
doc.Save(text);
Console.WriteLine(text);
```

```text
<?xml version="1.0" encoding="utf-16"?>
<library>
  <book id="1" year="1966">
    <title>Dune</title>
    <author>Frank Herbert</author>
  </book>
  <book id="3">
    <title>Emma</title>
    <note>&lt;new&gt;</note>
  </book>
</library>
```

An element in a namespace is made with its namespace URI, and the writer declares it; a name with
`xml:` or `xmlns:` gets its reserved namespace by itself:

<!-- sample: samples/XmlDocuments.cs build -->
```csharp
const string atom = "http://www.w3.org/2005/Atom";
var feed = new XmlDocument();
feed.AppendChild(feed.CreateXmlDeclaration("1.0", "utf-8", null));
XmlElement root = feed.CreateElement("feed", atom);
feed.AppendChild(root);
XmlElement entry = feed.CreateElement("entry", atom);
entry.SetAttribute("xml:lang", "en");
XmlElement heading = feed.CreateElement("title", atom);
heading.AppendChild(feed.CreateTextNode("Hello & welcome"));
entry.AppendChild(heading);
root.AppendChild(entry);
Console.WriteLine(feed.OuterXml);
```

```text
<?xml version="1.0" encoding="utf-8"?><feed xmlns="http://www.w3.org/2005/Atom"><entry xml:lang="en"><title>Hello &amp; welcome</title></entry></feed>
```

`Load` and `LoadXml` read as .NET's `XmlDocument` does, with the settings of the old
`XmlTextReader`: line ends inside the text are kept as they were (`\r\n` stays `\r\n`), and
whitespace between elements is dropped unless `PreserveWhitespace` is set. `Load(XmlReader)` takes
the reader's settings instead.

## What differs from .NET

- **XmlWriter**: output goes to a `Stream`, a `TextWriter` or a `StringBuilder`, not to a file
  name. A character the stream's encoding can't hold isn't written as a character reference, as .NET
  does: use UTF-8 or UTF-16. No async methods, no writer over another writer.
- **XmlReader**: no DTD processing: `DtdProcessing.Parse` throws `NotSupportedException` at a
  `DOCTYPE` (`Prohibit`, the default, refuses it as on .NET, and `Ignore` skips it), so there are no
  entities but XML's own. No `XmlResolver`, no validation, no async methods, no `ReadValueChunk`,
  `ReadContentAsBase64` or `ReadSubtree`, and no `DateTime` values.
- **XDocument**: no `Changed` and `Changing` events, no `XStreamingElement`, no XPath, no
  `CreateReader` or `CreateWriter`, no loading from or saving to a file name, and no `DateTime`,
  `DateTimeOffset`, `TimeSpan` or `Guid` conversions. Annotations are found by their type parameter
  (`Annotation<T>`), not by a `Type` object.
- **XmlDocument**: no DTDs: a document with a `DOCTYPE` doesn't load (`NotSupportedException`),
  and `CreateDocumentType` doesn't read its internal subset, so there are no declared entities,
  default attributes or IDs (`GetElementById` returns null). No XPath (`SelectNodes`,
  `SelectSingleNode`), no schema validation, no `XmlNodeReader`, no `NodeInserted` and other change
  events, no loading from or saving to a file name. The lists `GetElementsByTagName` returns stay
  registered with their document until disposed, where .NET's garbage collector drops them: dispose
  those made in a loop.
- `XmlException` derives from `Exception`; on .NET it derives from `SystemException`, which zerocore
  doesn't have. A text node, element, attribute or name can be put straight into an interpolated
  string (`$"{element}"`): they implement `ISpanFormattable` here, which zero mode's interpolation
  needs, and give their `ToString()`.
