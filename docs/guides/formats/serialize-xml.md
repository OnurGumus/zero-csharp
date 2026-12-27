---
title: Turn objects into XML and back
index: 4
---

# Turn objects into XML and back

You have an object, for example an `Order`, and another system wants it as XML in a certain form. Or you
receive such a file and want an object. This is the page for that. `XmlSerializer` does it as in .NET:
you describe the form with attributes on your class, and the serializer writes and reads it.

There are two other ways to work with XML:

- [Use XML documents](use-xml-documents.html) to look up or change a few values in XML that has no
  matching class.
- [Read and write XML piece by piece](read-and-write-xml.html) for very large files, or for a layout you
  control completely.

This page is for C#. F# has no `XmlSerializer` in zero mode ([why](#in-f)), so use one of the two pages
above.

## Save an object and load it again

This is the class. Without any attributes, every public field and property becomes an element with the
same name. The attributes come from `System.Xml.Serialization` and change that:

<!-- sample: samples/XmlSerialization.cs types -->
```csharp
public enum Status { Draft, Paid, [XmlEnum("sent")] Shipped }

[XmlRoot("order", Namespace = "urn:shop")]
public class Order
{
    [XmlAttribute("id")]
    public int Id;

    public string? Customer;
    public Status Status;
    public decimal Total;
    public int? Discount;

    [XmlArray("lines"), XmlArrayItem("line")]
    public List<Line> Lines = new List<Line>();

    [XmlElement("tag")]
    public string[]? Tags;

    [XmlIgnore]
    public bool Dirty;
}

public class Line
{
    [XmlAttribute]
    public string? Sku;

    [XmlAttribute]
    public int Qty;

    [XmlText]
    public string? Description;
}
```

Create the serializer with `typeof(Order)`. `order` is an order with two lines and two tags. The
serializer writes it into a `StringWriter`, which collects text, and then reads it back from there:

<!-- sample: samples/XmlSerialization.cs roundtrip -->
```csharp
var serializer = new XmlSerializer(typeof(Order));
var text = new StringWriter();
serializer.Serialize(text, order);
Console.WriteLine(text.ToString());

var back = (Order)serializer.Deserialize(new StringReader(text.ToString()))!;
Console.WriteLine($"{back.Customer}: {back.Lines.Count} lines, {back.Total}");
```

```text
<?xml version="1.0" encoding="utf-16"?>
<order xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" id="42" xmlns="urn:shop">
  <Customer>Ada &amp; Co.</Customer>
  <Status>sent</Status>
  <Total>19.90</Total>
  <Discount xsi:nil="true" />
  <lines>
    <line Sku="B-1" Qty="2">Notebook</line>
    <line Sku="P-7" Qty="1">Pen &lt;blue&gt;</line>
  </lines>
  <tag>gift</tag>
  <tag>express</tag>
</order>
Ada & Co.: 2 lines, 19.90
```

You can also write to a `Stream`, for example a file. That gives UTF-8 without a byte order mark.

You need no package and no setting. While `dotnet build` runs, a source generator, which is a part of the
compiler that writes code, finds each `new XmlSerializer(typeof(T))` in your program and adds the code
that writes and reads that type.

### Free the objects

The example above handles one order. Most programs handle many, one for each request or file. In
[zero mode](../../reference/glossary.html#zero-mode) there is no garbage collector, so each order that
`Deserialize` makes, with its lines and strings, stays in memory until the program ends.

If you only need the number of items, you can read the quantities directly with
[`XmlReader`](read-and-write-xml.html#read-one-book-per-call). Open a temporary scope
per message. This needs a newer build than SDK 0.27.0.

<!-- sample: sdk/test/fixtures/temporaryxml/Program.cs count -->
```csharp
static int CountItems(string xml)
{
    using var scope = Temporary.Open();
    using var reader = XmlReader.Create(new StringReader(xml));
    int count = 0;
    while (reader.ReadToFollowing("line", "urn:shop"))
        count += XmlConvert.ToInt32(reader.GetAttribute("Qty")!);
    return count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryxml/Program.fs count -->
```fsharp no-check reason="the temporary_xml SDK test builds and runs it"
let countItems (xml: string) =
    use scope = Temporary.Open()
    use reader = XmlReader.Create(new StringReader(xml))
    let mutable count = 0
    while reader.ReadToFollowing("line", "urn:shop") do
        count <- count + XmlConvert.ToInt32(reader.GetAttribute("Qty"))
    count
```

For the order above, the function returns `3` and frees the reader and strings.
It counts every `line` in the `urn:shop` namespace anywhere in the document. Use it
when each such element is an order line with an integer `Qty`. It doesn't check the
order's structure. The types are in `System.IO` and `System.Xml`.

### Deserialize the whole order

If you need the whole order, create the serializer inside
[`Temporary.Open()`](../../memory/temporary/temporary-scopes-newer.html). You can then work with the
lines and return the number of items. The scope frees the reader, order, lines and
strings together. This and the other temporary serializer examples on this page
need a **native C# SDK build newer than 0.27.0**.

<!-- sample: sdk/test/fixtures/temporaryxmlserializer/Program.cs count -->
```csharp
static int CountOrderItems(string xml)
{
    using var scope = Temporary.Open();
    var orders = new XmlSerializer(typeof(Order));
    var order = (Order)orders.Deserialize(new StringReader(xml))!;
    int count = 0;
    for (int i = 0; i < order.Lines.Count; i++)
        count += order.Lines[i].Qty;
    return count;
}
```

Pass in the XML string you already have. For the order above, `CountOrderItems`
returns `3`. If you start with a `StringWriter`, call `ToString()` once before the loop.
The function counts the lines in the deserialized order. The earlier `XmlReader`
example counts every matching element, including any inside an unknown element.

The SDK checks the generated code for `new XmlSerializer(typeof(Order))` and how it
was registered. These examples work in an executable that references only the core
library and BflatLib. A serializer passed as an argument, another assembly that could
register a serializer, or a custom property setter can make the check fail with
`ZERO036`. Keep the objects and text in the scope. You can return a number or a Boolean.

### Reuse a serializer from outside the scope

If you need to pass in an existing serializer, use an explicit object scope.
You choose the [arena](../../reference/glossary.html#arena) and take responsibility
for what leaves it.

<!-- sample: samples/XmlSerialization.cs free -->
```csharp
static int CountItems(Arena work, XmlSerializer orders, string xml)
{
    Arena.ObjectScope scope;
    // SAFETY: only the number leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        var order = (Order)orders.Deserialize(new StringReader(xml))!;
        int count = 0;
        foreach (Line line in order.Lines)
            count += line.Qty;
        return count;
    }   // the order, its lines and the reader are freed here
}
```

Create the arena and the serializer once, and pass them to every call. `text` is the XML from above:

<!-- sample: samples/XmlSerialization.cs free-use -->
```csharp
Arena work = Arena.Create(32 * 1024);
int items = CountItems(work, serializer, text.ToString());
Console.WriteLine($"{items} items");
```

```text
3 items
```

Without the scope, each call leaves about 13 KB, most of it the reader's buffers. With it, 100 calls leave
nothing. The same works for `Serialize`.

- The number can leave the function as it is. To return one string, copy it out of the scope:
  `return scope.CopyOut(order.Customer);`. For a whole object, see
  [Keep a result with `CopyOut`](../../memory/arenas/run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout).
- If the text may be wrong, put the `try` inside the scope, as
  [`TryGreet`](serialize-json.html#catch-the-error-and-free-the-objects) does. The exception is then freed too. If it leaves
  the scope, it stays in memory.
- Calls that use the same arena must run one after another. Give each thread, and each task or fiber that
  can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

## What each attribute does

| In the class | In the XML | |
|---|---|---|
| `[XmlRoot("order", Namespace = "urn:shop")]` | `<order xmlns="urn:shop">` | the name of the outermost element, and the namespace of everything in it |
| `[XmlAttribute("id")]` | `id="42"` | an attribute in the tag, not an element |
| `string`, `decimal` without an attribute | `<Total>19.90</Total>` | numbers look the same in every culture |
| an enum with `[XmlEnum("sent")]` | `<Status>sent</Status>` | the name you choose for the value |
| an `int?` that is null | `<Discount xsi:nil="true" />` | the standard way in XML to say "no value" |
| `[XmlArray("lines"), XmlArrayItem("line")]` | `<lines>` with a `<line>` for each item | a list with an element around it |
| `[XmlElement("tag")]` on an array | one `<tag>` for each item | a list without an element around it |
| `[XmlText]` | the text between the tags: `>Notebook<` | |
| `[XmlIgnore]` | nothing | the member is left out |

The **namespace** `urn:shop` is a text that keeps the names of one format apart from the same names in
another. If the format you must produce has one, its description says which.

A `string` or an object that is null is left out completely. If you want `xsi:nil` for it too, use
`[XmlElement(IsNullable = true)]`.

`[XmlType("item")]` on a class changes the name of its elements, for example the items of a list, from `<Item>`
to `<item>`. It can also give the elements inside it a namespace of their own.

Members are written in the order of the class, fields before properties. The members of a base class come
first.

### Which types you can use

| Kind | Which |
|---|---|
| numbers | all integer types, `float`, `double`, `decimal` |
| simple values | `bool`, `string`, `char` (written as its number), and nullable values such as `int?` |
| enums | written as their names. An enum with `[Flags]` gives several names with spaces between |
| your own types | public classes and structs. A class needs a public constructor without parameters |
| collections | arrays with one dimension, and `List<T>`. A `List<T>` property may have only a getter |

## Reading is tolerant

A document from somebody else rarely looks exactly like yours. The elements can be in another order. An
element or attribute that your class doesn't have is skipped. If a member isn't in the document, it keeps
the value that the constructor gave it. Here each call frees the order after printing its fields.

<!-- sample: sdk/test/fixtures/temporaryxmlserializer/Program.cs show -->
```csharp
static void ShowOrder(string xml)
{
    using var scope = Temporary.Open();
    var orders = new XmlSerializer(typeof(Order));
    var read = (Order)orders.Deserialize(new StringReader(xml))!;
    Console.Write(read.Id);
    Console.Write(" ");
    Console.Write(read.Customer ?? "");
    Console.Write(" ");
    Console.Write(read.Total);
    Console.Write(" ");
    Console.WriteLine((int)read.Status);
}
```

<!-- sample: sdk/test/fixtures/temporaryxmlserializer/Program.cs loose -->
```csharp
string loose = """
    <order xmlns="urn:shop" id="7" unknown="1"
           xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
      <Total>5</Total>
      <Notes>not a member</Notes>
      <Customer>Bob</Customer>
      <Discount xsi:nil="true" />
    </order>
    """;
ShowOrder(loose);
```

```text
7 Bob 5 0
```

The last number is `Status`. It wasn't in the document, so it is `Draft`, the first value of the enum.

But the names must be exactly right, and the namespace is a part of the name. `<order>` without
`xmlns="urn:shop"` is a different element, and reading it fails.

`Deserialize` reads from a `TextReader`, a `Stream` or an `XmlReader`. With an `XmlReader`, you can first
call `CanDeserialize` to find out whether the reader is at the right element. After `Deserialize`, the
reader is on the end tag of that element.

## When the XML doesn't fit

`Deserialize` throws `InvalidOperationException`, which says where the problem is. Its `InnerException` says
what the problem is. To read the message, [catch the exception](../../errors/recover-from-errors.html)
outside a temporary scope.

To accept or reject each message in a batch, create the callback inside a temporary
scope. The helper returns the exception to `CanReadOrder`, which tests it before the
scope closes. Only the Boolean leaves the scope.

<!-- sample: sdk/test/fixtures/temporaryxmlserializer/Program.cs try -->
```csharp
static bool CanReadOrder(string xml)
{
    using var scope = Temporary.Open();
    return TryOrder(xml) == null;
}

static Exception? TryOrder(string xml)
{
    return Catch.Run(() =>
    {
        var orders = new XmlSerializer(typeof(Order));
        orders.Deserialize(new StringReader(xml));
    });
}
```

<!-- sample: sdk/test/fixtures/temporaryxmlserializer/Program.cs bad -->
```csharp
bool ok = CanReadOrder(
    "<order xmlns='urn:shop'>\n  <Total>cheap</Total>\n</order>");
```

Here `ok` is `false`. The next call can read another order. This checks whether
deserialization succeeded, so [unknown elements](#reading-is-tolerant) are still accepted.

For a one-off diagnosis, print both messages with the serializer from the
first example. For repeated diagnostics use an
[explicit object scope](#reuse-a-serializer-from-outside-the-scope)
and print the messages inside it. The temporary scope checker refuses
`Exception.Message` because a subclass can override it.

```csharp no-sample
try
{
    serializer.Deserialize(new StringReader(
        "<order xmlns='urn:shop'>\n  <Total>cheap</Total>\n</order>"));
}
catch (InvalidOperationException e)
{
    Console.WriteLine(e.Message);
    Console.WriteLine(e.InnerException?.Message);
}
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

```text
There is an error in XML document (3, 3).
The input string 'cheap' was not in a correct format.
```

The position is the line and the column, counted from 1. It is where the reader was when it noticed the
problem, which is just after the bad value. Here that is the next tag, on line 3.

These inner messages are common:

| Message | What happened |
|---|---|
| `<invoice xmlns=''> was not expected.` | the outermost element has another name or another namespace |
| `Instance validation error: 'Lost' is not a valid value for Status.` | the enum has no such name |
| `Unexpected end of file has occurred. ...` | the document is cut off |

Writing can fail too, with `There was an error generating the XML document.` The reasons are an enum value
without a name, a character that XML can't hold, an object that contains itself, or a
[derived type](#save-derived-classes) that the serializer doesn't know.

## Save derived classes

A list of `Shape` can hold circles and squares, which are derived from `Shape`. The serializer must know
these classes when the program is built. Name them with `[XmlInclude]` on the base class:

<!-- sample: samples/XmlSerialization.cs shapes -->
```csharp
[XmlInclude(typeof(Circle)), XmlInclude(typeof(Square))]
public abstract class Shape
{
    [XmlAttribute]
    public string? Color;
}

public class Circle : Shape
{
    public double Radius;
}

public class Square : Shape
{
    public double Side;
}

public class Drawing
{
    public List<Shape> Shapes = new List<Shape>();
}
```

Pass an existing drawing to `ShowDrawing`. The temporary scope frees the writer,
the text and the copy after printing. The original drawing is still yours.

<!-- sample: sdk/test/fixtures/temporaryxmlserializer/Program.cs drawing -->
```csharp
static void ShowDrawing(Drawing drawing)
{
    using var scope = Temporary.Open();
    var shapes = new XmlSerializer(typeof(Drawing));
    var text = new StringWriter();
    shapes.Serialize(text, drawing);
    string xml = text.ToString();
    Console.WriteLine(xml);
    var copy = (Drawing)shapes.Deserialize(new StringReader(xml))!;
    if (copy.Shapes[0] is Circle circle)
    {
        Console.Write("circle ");
        Console.WriteLine(circle.Radius);
    }
}
```

<!-- sample: sdk/test/fixtures/temporaryxmlserializer/Program.cs shapes -->
```csharp
var drawing = new Drawing();
drawing.Shapes.Add(new Circle { Color = "red", Radius = 1.5 });
drawing.Shapes.Add(new Square { Color = "blue", Side = 2 });
```

Call `ShowDrawing(drawing)`. Each shape gets an attribute `xsi:type`, which tells
the reader which class to create.

```text
<?xml version="1.0" encoding="utf-16"?>
<Drawing xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
  <Shapes>
    <Shape xsi:type="Circle" Color="red">
      <Radius>1.5</Radius>
    </Shape>
    <Shape xsi:type="Square" Color="blue">
      <Side>2</Side>
    </Shape>
  </Shapes>
</Drawing>
circle 1.5
```

You don't need `[XmlInclude]` for a derived class that the serializer finds in another way, for example
because another member has that type. Without either, writing fails with
`The type ... was not expected. Use the XmlInclude or SoapInclude attribute ...`.

## Choose prefixes and layout

By default, the outermost element declares the two standard namespaces `xsi` and `xsd`. With
`XmlSerializerNamespaces` you decide which ones are declared, and can give your namespace a **prefix**, a
short name that is written in front of each element. With an `XmlWriter` you decide about indentation and
the first line. Create the namespaces, settings and output buffer inside the scope.
Close the writer before reading the text. Call `PrintOrder(order)` for each order.

<!-- sample: sdk/test/fixtures/temporaryxmlserializer/Program.cs prefix -->
```csharp
static void PrintOrder(Order order)
{
    using var scope = Temporary.Open();
    var orders = new XmlSerializer(typeof(Order));
    var namespaces = new XmlSerializerNamespaces();
    namespaces.Add("s", "urn:shop");
    var settings = new XmlWriterSettings
    {
        Indent = true,
        OmitXmlDeclaration = true,
    };
    var compact = new StringBuilder();
    using (XmlWriter writer = XmlWriter.Create(compact, settings))
        orders.Serialize(writer, order, namespaces);
    Console.WriteLine(compact.ToString());
}
```

```text
<s:order id="42" xmlns:s="urn:shop">
  <s:Customer>Ada &amp; Co.</s:Customer>
  <s:Status>sent</s:Status>
  <s:Total>19.90</s:Total>
  <s:Discount p2:nil="true" xmlns:p2="http://www.w3.org/2001/XMLSchema-instance" />
  <s:lines>
    <s:line Sku="B-1" Qty="2">Notebook</s:line>
    <s:line Sku="P-7" Qty="1">Pen &lt;blue&gt;</s:line>
  </s:lines>
  <s:tag>gift</s:tag>
  <s:tag>express</s:tag>
</s:order>
```

If you want no declarations at all, add only an empty one: `namespaces.Add("", "")`.

`new XmlSerializer(typeof(Line), "urn:lines")` puts a type that has no namespace of its own into the one
you give.

<a id="building-it"></a>

## When the build fails: ZERO020

The generator must see at build time which type you want. So write the type as `typeof(Order)` directly in
the call, and a namespace as a constant. If it can't know the type, you get
[warning ZERO020](../../reference/glossary.html#zero-warnings), and creating that serializer throws
`InvalidOperationException` when the program runs, because there is no code for it.

A member that the generator can't handle is an error, also ZERO020, which names the member. If you don't
need it in the XML, put `[XmlIgnore]` on it. These aren't supported:

- the types `DateTime`, `TimeSpan`, `Guid`, `byte[]`, `object` and `XmlNode`
- `init` and `required` members
- `[XmlAnyElement]`, `[XmlAnyAttribute]`, `[XmlChoiceIdentifier]`, `[DefaultValue]`, and `Order`, `DataType`
  and `Form` in `[XmlElement]`
- the interface `IXmlSerializable`, and .NET's naming patterns `ShouldSerializeX()` and `XSpecified`
- text and elements mixed in one element
- a number, a string or an enum as the outermost value

.NET refuses some types too, for example a class without a constructor it can call. There you find out
when the program runs. Here the build tells you.

<a id="in-f"></a>

## In F#

The generator looks for `new XmlSerializer(typeof(T))` in C# code, and an F# project has no C# code. So
there is no `XmlSerializer` for F# in zero mode.
[In an F# project](../generated-code/generate-code-at-build-time.html#in-an-f-project) explains what generators
can do there.

## Differences from .NET

- Only `new XmlSerializer(typeof(T))` and `new XmlSerializer(typeof(T), "namespace")` exist. The other
  constructors (`XmlAttributeOverrides`, extra types, an `XmlRootAttribute`, `XmlTypeMapping`) and
  `XmlSerializer.FromTypes` don't.
- The events `UnknownNode`, `UnknownElement` and `UnknownAttribute`, and `encodingStyle`, don't exist.
- `Deserialize(TextReader)` skips a DTD, which is a description of the format that some documents start
  with. An entity that isn't declared, such as `&name;`, is an error. .NET uses an older reader here,
  which processes the DTD and accepts such an entity. With a `Stream`, both do the same.
- The constructor must be public. .NET can also call a private one.
- Some messages can't name a type, because a type has no name in zero mode. This concerns a serializer
  without code, and an object that isn't of the serializer's type, which throws `InvalidCastException`. A
  derived type that the serializer doesn't know is named only if your program declares it.
- On the Commodore 64, the Commander X16 and microcontrollers, creating a serializer throws
  `InvalidOperationException`. The generated code is registered when the program starts, by a
  `[ModuleInitializer]`, and that doesn't run there.

## How the code is generated

```text
you write                          the generator writes (at build time)
---------                          -------------------------------------
new XmlSerializer(typeof(Order))   a writer: WriteStartElement("order"),
                                     an attribute, an element per member
                                   a reader: match each element's name,
                                     read its value, skip the rest
                                   registered under typeof(Order) before
                                     Main ([ModuleInitializer])
```

The generated code uses [`XmlWriter` and `XmlReader`](read-and-write-xml.html). Only the types you create
a serializer for, and the types of their members, get such code. A program without an `XmlSerializer`
doesn't grow.

The same source builds for .NET. With `ZeroTarget=dotnet` and
[`ZeroDotnetTypes=Net`](../../reference/glossary.html#zerodotnettypes), .NET's own `XmlSerializer` does the
work and nothing is generated. [How the code is generated](serialize-json.html#building-it) for JSON has a
table of all cases.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/fixtures/temporaryxml/` checks the item count in C# and F#.
- `sdk/test/run.sh temporary_xml_serializer` builds the scoped C# examples with the
  classes from `samples/XmlSerialization.cs`, checks the output and measures 100 calls
  after warmup. The sample runs the other serializer examples.
- `scripts/xml-check` writes random objects and reads random documents, right and broken, with this
  serializer and with .NET 11's. The XML, the objects and the messages must be the same.
- The generator is `sdk/ZeroCSharp.Xml`.
