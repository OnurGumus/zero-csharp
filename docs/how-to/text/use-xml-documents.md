---
title: Use XML documents
index: 14
---

# Use XML documents

You have an XML file and want to look up some values, or change a few and save it again. Load the whole
document into memory as a tree of objects, where every element knows its children, and change the tree.

.NET has two types for this, and both work here:

- `XDocument`, also called LINQ to XML, needs less code. Use it for new programs.
- `XmlDocument` is older. Use it for code that is already written for it, or for a library that wants
  `XmlNode` objects. It is [further down this page](#use-xmldocument).

Other tasks have other pages. [Turn objects into XML and back](serialize-xml.html) saves and loads
objects of your own classes. [Read and write XML piece by piece](read-and-write-xml.html) never holds
the whole document in memory, which matters for very large files.

## Look up values: XDocument

`XDocument.Parse` reads the text. `Root` is the outermost element, `Elements("book")` gives its children
with that name, and `Element("title")` gives the first such child:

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

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let doc =
    XDocument.Parse("""
    <library>
      <book id="1" year="1965"><title>Dune</title></book>
      <book id="2" year="1949"><title>1984</title></book>
    </library>
    """)
for book in doc.Root.Elements("book") do
    let title = book.Element("title").Value
    let year = int (book.Attribute("year").Value)
    printfn "%s: %d" title year
```

```text
Dune: 1965
1984: 1949
```

The types are in `System.Xml.Linq`. This is the tree for a part of that document:

```text
<library>                                XDocument
  <book id="1">                           └ XElement library
    <title>Dune</title>                     ├ XElement book
  </book>                                   │   ├ XAttribute id = "1"
</library>                                  │   └ XElement title
                                            │       └ XText "Dune"
                                            └ ...
```

`Value` is the text of an element or attribute. In C# you can also use a cast, as in
`(int)book.Attribute("year")`, which reads the text as a number or a `bool`.

If an element or attribute doesn't exist, `Element` and `Attribute` return null. The `!` in the
example tells the C# compiler that you are sure it exists. For a document from outside, check for null.
`Descendants` finds elements at any depth, and `Ancestors` goes the other way, towards the root.

A common surprise is a document with `xmlns="..."` on its root, where `Element("title")` finds nothing.
The names in it belong to a **namespace**, and you have to include that:
[Names with a namespace](#names-with-a-namespace) shows how.

### Free the document

The program above reads one document and ends, so it needs nothing more. Most programs read many, one for each
request or file. In [zero mode](../../concepts/glossary.html#zero-mode) there is no garbage collector, so the whole
tree of each document would stay in memory until the program ends.

So read a document in a function that opens an **object scope**. While the scope is open, new objects go into an
[arena](../../concepts/glossary.html#arena), a block of memory that you made before. When it closes, they are all
freed, and the next call uses the same memory:

<!-- sample: samples/XDocuments.cs free -->
```csharp
static int CountBefore(Arena work, string xml, int year)
{
    Arena.ObjectScope scope;
    // SAFETY: only the number leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        XDocument doc = XDocument.Parse(xml);
        int count = 0;
        foreach (XElement book in doc.Root!.Elements("book"))
            if ((int)book.Attribute("year")! < year)
                count++;
        return count;
    }   // the document and its strings are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Xml.Linq

[<Safety "only a number leaves the scope">]
let countBefore (work: Arena) (xml: string) (year: int) =
    arena work {
        let doc = XDocument.Parse(xml)
        let mutable count = 0
        for book in doc.Root.Elements("book") do
            if int (book.Attribute("year").Value) < year then
                count <- count + 1
        return count
    }   // the document and its strings are freed here
```

Make the arena once, and pass it to every call:

<!-- sample: samples/XDocuments.cs free-use -->
```csharp
Arena work = Arena.Create(16 * 1024);
const string shelf =
    "<library><book year='1965'/><book year='1949'/></library>";
Console.WriteLine(CountBefore(work, shelf, 1960));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(16un * 1024un)
let shelf = "<library><book year='1965'/><book year='1949'/></library>"
Console.WriteLine(countBefore work shelf 1960)
```

It prints `1`. Without the scope, each call of the C# function leaves about 11 KB, even for this small document. With
it, 100 calls leave nothing. The same works for `XmlDocument`.

- The document can't leave the function, because its memory is gone then. A number can. To return a string, copy it
  out of the scope: `return scope.CopyOut(title);` in C#, or `return title` in F#, where `arena { }` makes the copy.
- If the text may be wrong, put the `try` inside the scope, as
  [`TryGreet`](serialize-json.html#catch-the-error-and-free-the-objects) does. The exception is then freed too. If it leaves
  the scope, it stays in memory in C#. In F#, `arena { }` then keeps
  what the scope created, and it has no `try ... with` of its own. Call a function that has one.
- Calls that use the same arena must run one after another. Give each thread, and each task or fiber that
  can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).
- A [temporary scope](../memory/temporary-scopes.html) would be simpler, but the SDK can't check these types in it
  yet and stops with error `ZERO036`.
## Change the document and write it out

This changes the year of the first book and gives it an author, removes the second book and adds a third. `doc` is the
document from above. `ToString`, which `Console.WriteLine(doc)` calls, gives the new text:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Every new element is an object, and `WriteLine(doc)` makes the whole text as a string. Change the document in the function that reads it, inside its [object scope](#free-the-document).

</div>

The text is indented. For everything on one line, pass `SaveOptions.DisableFormatting` to `ToString`.
`Save` writes to a stream or a `TextWriter`.

The loop only remembers the second book, and `Remove` comes after it. Don't remove an element while you
go through the list that contains it.

If you add an element that is already part of a tree, it is copied, and the original stays where it is.

<a id="names-with-a-namespace"></a>

## Build a document, and names with a namespace

You can write a whole document as one expression. The constructor of `XElement` takes the name, and then
attributes, child elements and text in any number.

This one is a news feed in the Atom format, whose names are in a namespace. A namespace is a text, usually a
web address, that keeps the names of one format apart from the same names in another. In .NET it is an
`XNamespace`, and `atom + "title"` is the name `title` in that namespace:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Every element and the text are new objects. Build the document in a function with an [object scope](#free-the-document), and return the text with `CopyOut`.

</div>

The `xmlns` attribute is written for you, and `&` becomes `&amp;`.

Use the same form for looking up: `feed.Element(atom + "title")` finds the title, and
`feed.Element("title")` returns null.

## Keep spaces, or know the line of an element

`Parse` and `Load` take a `LoadOptions` value. `PreserveWhitespace` keeps the spaces and line breaks
between elements, which are otherwise dropped. `SetLineInfo` remembers the line and position of every
element. You read them by casting the element to `IXmlLineInfo`.

`XNode.DeepEquals` compares two trees by their content.

<a id="edit-a-document-the-dom-way-xmldocument"></a>
<a id="use-xmldocument"></a>

## Use XmlDocument

`XmlDocument` follows the W3C DOM, the same model that browsers use for web pages. Everything is an
`XmlNode` with a `ParentNode`, a `FirstChild` and a `NextSibling`. The types are in `System.Xml`:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Every node is an object, and `Dispose` doesn't free them. Read the document in a function with an [object scope](#free-the-document), as for `XDocument`.

</div>

You create new nodes with the document, and then put them in their place:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The new nodes and the `OuterXml` text are objects. Change the document in the function that reads it, inside its [object scope](#free-the-document).

</div>

`InnerXml` turns markup into nodes, and `InnerText` sets plain text. `OuterXml` is the node as text, on
one line here. `Save` writes the whole document, indented and with a declaration at the top:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The `StringWriter` and its text are objects. Save the document in the function that reads it, inside its [object scope](#free-the-document).

</div>

For an element in a namespace, pass the namespace to `CreateElement`. Names that start with `xml:` or
`xmlns:` get their namespace by themselves:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Every node and the text are objects. Build the document in a function with an [object scope](#free-the-document), and return the text with `CopyOut`.

</div>

Four things to know:

- **A node belongs to the document that created it.** To put it into another document, copy it with
  `ImportNode`.
- **`GetElementsByTagName` returns a live list.** It changes when you change the document. The
  document also keeps every such list until you dispose it. If you call it in a loop, dispose each
  list. (In .NET the garbage collector does this.)
- **Spaces between elements are dropped** when you load a document, unless you set
  `PreserveWhitespace` first. `Save` then writes the document without adding its own indentation.
- **Line breaks inside a text stay as they were**, so `\r\n` stays `\r\n`. `Load(XmlReader)` follows the
  reader's settings instead.

## When the text isn't valid XML

`Parse`, `Load` and `LoadXml` throw an `XmlException`.
[Catch it](../errors/recover-from-errors.html) if your program should go on:

```csharp no-sample
try
{
    XDocument.Parse("<a><b></a>");
}
catch (XmlException e)
{
    Console.WriteLine(e.Message);
}
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../errors/without-catch-blocks.html).

```text
The 'b' start tag on line 1 position 5 does not match the end tag of 'a'. Line 1, position 9.
```

## Differences from .NET

**`XDocument`**

- `Changed` and `Changing` events, `XStreamingElement`, XPath, `CreateReader` and `CreateWriter` don't
  exist.
- It can't load from or save to a file name. Use a stream.
- Casts to `DateTime`, `DateTimeOffset`, `TimeSpan` and `Guid` don't exist.
- Annotations are found by their type parameter (`Annotation<T>`), not by a `Type` object.
- Names (`XName`, `XNamespace`) stay in memory until the program ends, even if the document was created
  in an [arena](../../concepts/glossary.html#arena) and freed.

**`XmlDocument`**

- `CreateDocumentType` doesn't read what is inside a `DOCTYPE`. So there are no declared entities, default
  attributes or IDs, and `GetElementById` returns null.
- XPath (`SelectNodes`, `SelectSingleNode`), schema validation, `XmlNodeReader` and change events such as
  `NodeInserted` don't exist.
- It can't load from or save to a file name. Use a stream.

**Both**

- A document with a `DOCTYPE` line at the start doesn't load. The program gets a `NotSupportedException`
  with the message `DtdProcessing.Parse is not supported.` For an `XDocument`, you can create an
  `XmlReader` with `DtdProcessing.Ignore`, which skips that line, and pass it to `Load`.
- `XmlException` derives from `Exception`. In .NET it derives from `SystemException`, which the library
  doesn't have.
- You can put an element, attribute, text node or name into an interpolated string (`$"{element}"`), and get its
  `ToString()`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/XDocuments.cs` and `samples/XmlDocuments.cs` run the C# examples. The F# one has no sample.
- Both types are made from .NET's own code. `scripts/xml-check` compares them with .NET 11 over random
  calls and random documents, right and broken.
