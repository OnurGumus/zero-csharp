---
title: Use XML documents
index: 5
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
request or file. In [zero mode](../../reference/glossary.html#zero-mode) there is no garbage collector, so the whole
tree of each document would stay in memory until the program ends.

Open a [temporary scope](../../memory/temporary/temporary-scopes.html) for each document. Count the
books published before a given year and return the number. When the function returns,
the scope frees the tree and its text. The SDK checks that you don't keep a reference
to a book, its attributes or the sequence returned by `Elements`.

**The examples with `Temporary.Open()` need a newer build than SDK 0.27.0.**
With 0.27.0, use [an explicit arena](#use-an-explicit-arena).
The F# example also needs `open System.Xml` for `XmlConvert`.

<!-- sample: sdk/test/fixtures/temporaryxdocument/Program.cs count -->
```csharp
static int CountBefore(string xml, int year)
{
    using var scope = Temporary.Open();
    XDocument doc = XDocument.Parse(xml);
    int count = 0;
    foreach (XElement book in doc.Root!.Elements("book"))
        if ((int)book.Attribute("year")! < year)
            count++;
    return count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryxdocument/Program.fs count -->
```fsharp no-check reason="the temporary_xdocument SDK test builds and runs it"
let countBefore (xml: string) (year: int) =
    use scope = Temporary.Open()
    let doc = XDocument.Parse(xml)
    let mutable count = 0
    for book in doc.Root.Elements("book") do
        let published = XmlConvert.ToInt32(book.Attribute("year").Value)
        if published < year then
            count <- count + 1
    count
```

For the two books above, a cutoff of `1960` gives `1`. The year must be present and
readable as an integer.

The library keeps a copy of each distinct XML name and namespace URI for the life of
the program. Reusing the same names with different titles and years reuses those
copies. If every document introduces new names, memory use still grows. Put changing
data in text or attribute values.

### Use an explicit arena

Use an [arena](../../reference/glossary.html#arena) if you need to copy a string
out of the scope or call methods the SDK can't check yet. Here is the same count with an arena supplied by the caller.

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

## Change the document and write it out

Pass the original XML text to `PrintChanges`. It changes the first book's year, adds
its author, removes the second book and adds a third. The function prints the
formatted text while the document is still alive.

<!-- sample: sdk/test/fixtures/temporaryxdocument/Program.cs change -->
```csharp
static void PrintChanges(string xml)
{
    using var scope = Temporary.Open();
    var doc = XDocument.Parse(xml);
    var root = doc.Root!;
    var first = root.Element("book")!;
    first.Attribute("year")!.Value = "1966";
    first.Add(new XElement("author", "Frank Herbert"));
    foreach (var book in root.Elements("book"))
    {
        if (book.Attribute("id")!.Value == "2")
        {
            book.Remove();
            break;
        }
    }
    var third = new XElement("book");
    third.SetAttributeValue("id", "3");
    third.Add(new XElement("title", "Emma"));
    root.Add(third);
    Console.WriteLine(doc.ToString());
}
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

Stop the loop as soon as you remove a book. Continuing to walk a list after
changing it can skip elements. Create each new child inside the same scope as
its parent. Attaching a child from outside could leave it pointing to a freed parent.

For a single book, `XElement.Parse` is enough. This F# function changes the title
and uses `SaveOptions.DisableFormatting` to print the result on one line.

<!-- sample: sdk/test/fixtures/temporaryxdocument/Program.fs edit -->
```fsharp no-check reason="the temporary_xdocument SDK test builds and runs it"
let printTitle (xml: string) (title: string) =
    use scope = Temporary.Open()
    let book = XElement.Parse(xml)
    book.Element("title").Value <- title
    Console.WriteLine(book.ToString(SaveOptions.DisableFormatting))
```

For example, replacing `Dune` with `Emma` prints `<book><title>Emma</title></book>`.

<a id="names-with-a-namespace"></a>

## Build a document, and names with a namespace

Build a news feed with one entry. Atom uses a namespace to distinguish its names
from those in other formats. In .NET the namespace is an `XNamespace`, and
`atom + "title"` is the name `title` in that namespace.

Create the elements in a temporary scope and add each child with `Add`. Use
strings for text and attribute values so the SDK can check the calls.

<!-- sample: sdk/test/fixtures/temporaryxdocument/Program.cs feed -->
```csharp
static void PrintFeed(string title)
{
    using var scope = Temporary.Open();
    XNamespace atom = "http://www.w3.org/2005/Atom";
    var feed = new XElement(atom + "feed");
    feed.Add(new XElement(atom + "title", "News"));
    var entry = new XElement(atom + "entry");
    entry.SetAttributeValue(XNamespace.Xml + "lang", "en");
    entry.Add(new XElement(atom + "title", title));
    feed.Add(entry);
    Console.WriteLine(feed.ToString(SaveOptions.DisableFormatting));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryxdocument/Program.fs feed -->
```fsharp no-check reason="the temporary_xdocument SDK test builds and runs it"
let printFeed (title: string) =
    use scope = Temporary.Open()
    let atom = XNamespace.Get("http://www.w3.org/2005/Atom")
    let feed = XElement(atom + "feed")
    feed.Add(XElement(atom + "title", "News"))
    let entry = XElement(atom + "entry")
    entry.SetAttributeValue(XNamespace.Xml + "lang", "en")
    entry.Add(XElement(atom + "title", title))
    feed.Add(entry)
    Console.WriteLine(feed.ToString(SaveOptions.DisableFormatting))
```

For the title `Hello & welcome`, the output is

```text
<feed xmlns="http://www.w3.org/2005/Atom"><title>News</title><entry xml:lang="en"><title>Hello &amp; welcome</title></entry></feed>
```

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

`XmlDocument` follows the W3C DOM, the same model that browsers use for web
pages. Everything is an `XmlNode` with a `ParentNode`, a `FirstChild` and a
`NextSibling`. The types are in `System.Xml`.

### Read one document per call

Pass the library XML from [the first example](#look-up-values-xdocument) to
`PrintBooks`. It creates a document inside a [temporary scope](../../memory/temporary/temporary-scopes.html)
and prints each book before the scope frees the document and its list of matches.
Only the input text needs to live across calls.

**These examples need a newer build than SDK 0.27.0.** With 0.27.0, use
[an explicit arena](#use-an-explicit-arena).

<!-- sample: sdk/test/fixtures/temporarydom/Program.cs load -->
```csharp
static void PrintBooks(string xml)
{
    using var scope = Temporary.Open();
    var doc = new XmlDocument();
    doc.LoadXml(xml);
    foreach (XmlElement book in doc.GetElementsByTagName("book"))
    {
        Console.Write(book!["title"]!.InnerText);
        Console.Write(": ");
        Console.WriteLine(book.GetAttribute("year"));
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydom/Program.fs load -->
```fsharp no-check reason="the temporary_dom SDK test builds and runs it"
let printBooks (xml: string) =
    use scope = Temporary.Open()
    let doc = XmlDocument()
    doc.LoadXml(xml)
    for item in doc.GetElementsByTagName("book") do
        let book = item :?> XmlElement
        Console.Write(book.["title"].InnerText)
        Console.Write(": ")
        Console.WriteLine(book.GetAttribute("year"))
```

```text
Dune: 1965
1984: 1949
```

### Change the tree

Use the same input for `PrintChanges`. Create each new node with the document
that will own it. `InnerText` sets plain text and `InnerXml` parses markup.
Print `OuterXml` inside the scope because the resulting string also belongs to it.

<!-- sample: sdk/test/fixtures/temporarydom/Program.cs edit -->
```csharp
static void PrintChanges(string xml)
{
    using var scope = Temporary.Open();
    var doc = new XmlDocument();
    doc.LoadXml(xml);
    var root = doc.DocumentElement!;
    var first = (XmlElement)root.FirstChild!;
    first.SetAttribute("year", "1966");
    XmlElement author = doc.CreateElement("author");
    author.InnerText = "Frank Herbert";
    first.AppendChild(author);
    root.RemoveChild(first.NextSibling!);
    XmlElement added = doc.CreateElement("book");
    added.SetAttribute("id", "3");
    added.InnerXml = "<title>Emma</title><note>&lt;new&gt;</note>";
    root.AppendChild(added);
    Console.WriteLine(doc.OuterXml);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydom/Program.fs edit -->
```fsharp no-check reason="the temporary_dom SDK test builds and runs it"
let printChanges (xml: string) =
    use scope = Temporary.Open()
    let doc = XmlDocument()
    doc.LoadXml(xml)
    let root = doc.DocumentElement
    let first = root.FirstChild :?> XmlElement
    first.SetAttribute("year", "1966")
    let author = doc.CreateElement("author")
    author.InnerText <- "Frank Herbert"
    first.AppendChild(author) |> ignore
    root.RemoveChild(first.NextSibling) |> ignore
    let added = doc.CreateElement("book")
    added.SetAttribute("id", "3")
    added.InnerXml <- "<title>Emma</title><note>&lt;new&gt;</note>"
    root.AppendChild(added) |> ignore
    Console.WriteLine(doc.OuterXml)
```

```text
<library><book id="1" year="1966"><title>Dune</title><author>Frank Herbert</author></book><book id="3"><title>Emma</title><note>&lt;new&gt;</note></book></library>
```

### Save indented XML

To print the original two books with indentation and an XML declaration, create
a `StringWriter` from `System.IO` inside the scope. `Save` uses the writer's
encoding for the declaration. The writer is disposed before the scope frees its
buffer. The SDK rejects a writer supplied by the caller because it could keep a
reference to temporary data.

<!-- sample: sdk/test/fixtures/temporarydom/Program.cs save -->
```csharp
static void PrintIndented(string xml)
{
    using var scope = Temporary.Open();
    var doc = new XmlDocument();
    doc.LoadXml(xml);
    using var text = new StringWriter();
    doc.Save(text);
    Console.WriteLine(text.ToString());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydom/Program.fs save -->
```fsharp no-check reason="the temporary_dom SDK test builds and runs it"
let printIndented (xml: string) =
    use scope = Temporary.Open()
    let doc = XmlDocument()
    doc.LoadXml(xml)
    use text = new StringWriter()
    doc.Save(text)
    Console.WriteLine(text.ToString())
```

```text
<?xml version="1.0" encoding="utf-16"?>
<library>
  <book id="1" year="1965">
    <title>Dune</title>
  </book>
  <book id="2" year="1949">
    <title>1984</title>
  </book>
</library>
```

### Build a feed

For an element in a namespace, pass the namespace to `CreateElement`. Names
that start with `xml:` or `xmlns:` get their namespace automatically.

<!-- sample: sdk/test/fixtures/temporarydom/Program.cs build -->
```csharp
static void PrintFeed(string title)
{
    using var scope = Temporary.Open();
    const string atom = "http://www.w3.org/2005/Atom";
    var feed = new XmlDocument();
    feed.AppendChild(feed.CreateXmlDeclaration("1.0", "utf-8", null));
    XmlElement root = feed.CreateElement("feed", atom);
    feed.AppendChild(root);
    XmlElement entry = feed.CreateElement("entry", atom);
    entry.SetAttribute("xml:lang", "en");
    XmlElement heading = feed.CreateElement("title", atom);
    heading.AppendChild(feed.CreateTextNode(title));
    entry.AppendChild(heading);
    root.AppendChild(entry);
    Console.WriteLine(feed.OuterXml);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydom/Program.fs build -->
```fsharp no-check reason="the temporary_dom SDK test builds and runs it"
let printFeed (title: string) =
    use scope = Temporary.Open()
    let atom = "http://www.w3.org/2005/Atom"
    let feed = XmlDocument()
    feed.AppendChild(feed.CreateXmlDeclaration("1.0", "utf-8", null)) |> ignore
    let root = feed.CreateElement("feed", atom)
    feed.AppendChild(root) |> ignore
    let entry = feed.CreateElement("entry", atom)
    entry.SetAttribute("xml:lang", "en")
    let heading = feed.CreateElement("title", atom)
    heading.AppendChild(feed.CreateTextNode(title)) |> ignore
    entry.AppendChild(heading) |> ignore
    root.AppendChild(entry) |> ignore
    Console.WriteLine(feed.OuterXml)
```

With `Hello & welcome` as the title, the result is

```text
<?xml version="1.0" encoding="utf-8"?><feed xmlns="http://www.w3.org/2005/Atom"><entry xml:lang="en"><title>Hello &amp; welcome</title></entry></feed>
```

### Working with nodes and lists

- **A node belongs to the document that created it.** To put it into another document, copy it with
  `ImportNode`.
- **`GetElementsByTagName` returns a live list.** It changes when you change the document. The
  document keeps the list until you dispose it. In `PrintBooks` both are freed together. If you
  keep the document and call the method in a loop, dispose each list when you finish using it.
- **Spaces between elements are dropped** when you load a document, unless you set
  `PreserveWhitespace` first. `Save` then writes the document without adding its own indentation.
- **Line breaks inside a text stay as they were**, so `\r\n` stays `\r\n`. `Load(XmlReader)` follows the
  reader's settings instead.

## When the text isn't valid XML

`Parse`, `Load` and `LoadXml` throw an `XmlException`.
[Catch it](../../errors/recover-from-errors.html) if your program should go on:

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

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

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
  in an [arena](../../reference/glossary.html#arena) and freed.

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

- `samples/XDocuments.cs` and `samples/XmlDocuments.cs` run the C# examples outside temporary scopes.
- `sdk/test/fixtures/temporaryxdocument/` and `sdk/test/fixtures/temporarydom/` run the
  temporary scope examples in C# and F#.
- Both types are made from .NET's own code. `scripts/xml-check` compares them with .NET 11 over random
  calls and random documents, right and broken.
