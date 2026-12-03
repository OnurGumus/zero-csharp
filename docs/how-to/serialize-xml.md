---
title: Turn objects into XML and back
index: 37
---

# Turn objects into XML and back

[XmlWriter and XmlReader](read-and-write-xml.html) handle XML one node at a time, which means a few
lines of code for every element and attribute, both ways, and a loop that skips what it doesn't know.
.NET's `XmlSerializer` does it from the classes: it looks at their fields and properties when the
serializer is made, writes code that turns them into XML and back, and compiles it. That needs
reflection and a compiler at run time, and zero mode has neither.

So here the code is written while the program is built. A source generator finds every
`new XmlSerializer(typeof(T))` in the program and writes, for `T` and every type `T` reaches through
its members, the code .NET would write for it:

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

The source is .NET's: the same program builds on .NET, where .NET's own `XmlSerializer` does the
work. Only the types a serializer is made for, and the types their members reach, get code, so a
program without `new XmlSerializer` pays nothing. `samples/XmlSerialization.cs` runs every example
below. What it writes, what it reads back and the messages of its exceptions are .NET 11's:
`scripts/xml-check` writes random objects and reads random documents, right and broken, with both.

## A class and its serializer

Public fields and properties with a getter and a setter are written, in the order they are declared,
fields first, a base class's before its own. The attributes from `System.Xml.Serialization` choose
what becomes an element, an attribute or the element's text, and the names:

<!-- sample: samples/XmlSerialization.cs types -->
```csharp
public enum Status { Draft, Paid, [XmlEnum("sent")] Shipped }

[XmlRoot("order", Namespace = "urn:shop")]
public class Order
{
    [XmlAttribute("id")]
    public int Id;

    public string Customer;
    public Status Status;
    public decimal Total;
    public int? Discount;

    [XmlArray("lines"), XmlArrayItem("line")]
    public List<Line> Lines = new List<Line>();

    [XmlElement("tag")]
    public string[] Tags;

    [XmlIgnore]
    public bool Dirty;
}

public class Line
{
    [XmlAttribute]
    public string Sku;

    [XmlAttribute]
    public int Qty;

    [XmlText]
    public string Description;
}
```

The serializer is made with the type, and writes to a `TextWriter`, a `Stream` or an `XmlWriter`:

<!-- sample: samples/XmlSerialization.cs roundtrip -->
```csharp
var serializer = new XmlSerializer(typeof(Order));
var text = new StringWriter();
serializer.Serialize(text, order);
Console.WriteLine(text.ToString());

var back = (Order)serializer.Deserialize(new StringReader(text.ToString()));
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

What each piece turned into:

```text
[XmlRoot("order", Namespace)]   the root's name, and the namespace of
                                everything in it
[XmlAttribute("id")]            id="42" on the element
string, decimal                 <Customer>, <Total>: numbers as XmlConvert
                                writes them, so in any culture the same
enum + [XmlEnum("sent")]        <Status>sent</Status>: the name, not 2
int? holding null               <Discount xsi:nil="true" />
[XmlArray] + [XmlArrayItem]     <lines> around one <line> per item
[XmlElement] on an array        one <tag> per item, nothing around them
[XmlText]                       the element's text: >Notebook<
[XmlIgnore]                     left out
```

A string or object that is null is left out; a nullable value is written with `xsi:nil`, and so is
anything marked `[XmlElement(IsNullable = true)]`. `[XmlType]` names a class where it is an item of
a list (`<item>` instead of `<Item>`) and gives its members' elements a namespace of their own.

Members can be `bool`, the integers, `float`, `double`, `decimal`, `char` (as its number), `string`,
enums (`[Flags]` ones as their names with spaces between), nullable values, other public classes and
structs, one-dimensional arrays and `List<T>`. A class needs a public parameterless constructor. A
`List<T>` property with only a getter is filled in when reading, as on .NET.

## Namespaces and writer settings

The root gets the declarations of `xsi` and `xsd` unless the call names namespaces of its own;
`XmlSerializerNamespaces` gives a prefix to a namespace, and an `XmlWriter` decides the layout:

<!-- sample: samples/XmlSerialization.cs namespaces -->
```csharp
var namespaces = new XmlSerializerNamespaces();
namespaces.Add("s", "urn:shop");
var settings = new XmlWriterSettings
{
    Indent = true,
    OmitXmlDeclaration = true,
};
var compact = new StringBuilder();
using (XmlWriter writer = XmlWriter.Create(compact, settings))
    serializer.Serialize(writer, order, namespaces);
Console.WriteLine(compact.ToString());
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

`namespaces.Add("", "")` alone is the usual way to have no declarations at all.
`new XmlSerializer(typeof(Line), "urn:lines")` puts the elements of a type without a namespace of its
own into that one. Writing to a `Stream` writes UTF-8 without a byte order mark.

## Reading

Reading is forgiving in the ways .NET's is: members in any order, elements and attributes the class
doesn't have skipped, a member the document doesn't mention left as the constructor made it:

<!-- sample: samples/XmlSerialization.cs lenient -->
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
var read = (Order)serializer.Deserialize(new StringReader(loose));
Console.WriteLine($"{read.Id} {read.Customer} {read.Total} {(int)read.Status}");
```

```text
7 Bob 5 0
```

(`Status` is printed as its number: zero mode's enums print that, where .NET's print the name.) The
names must match exactly, namespace included: `<order>` without `urn:shop` is
another element. `CanDeserialize` says whether an `XmlReader` is on the start of the root.
`Deserialize` reads from a `TextReader`, a `Stream` or an `XmlReader`, and leaves an `XmlReader` on
the root's end tag.

## Derived types

A member typed as a base class can hold a derived one when the serializer knows the derived type:
when `[XmlInclude]` names it, or when it is part of the same graph anyway. The element then says
which type it is with `xsi:type`, and reading makes that type:

<!-- sample: samples/XmlSerialization.cs shapes -->
```csharp
[XmlInclude(typeof(Circle)), XmlInclude(typeof(Square))]
public abstract class Shape
{
    [XmlAttribute]
    public string Color;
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

<!-- sample: samples/XmlSerialization.cs polymorphism -->
```csharp
var drawing = new Drawing();
drawing.Shapes.Add(new Circle { Color = "red", Radius = 1.5 });
drawing.Shapes.Add(new Square { Color = "blue", Side = 2 });
var shapes = new XmlSerializer(typeof(Drawing));
string xml = Write(shapes, drawing);
Console.WriteLine(xml);
var copy = (Drawing)shapes.Deserialize(new StringReader(xml));
Console.WriteLine(copy.Shapes[0] is Circle c ? $"circle {c.Radius}" : "?");
```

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

A derived object the serializer doesn't know is an error, as on .NET (`The type ... was not expected.
Use the XmlInclude or SoapInclude attribute ...`).

## XML that doesn't fit

A value that isn't a number, a root element of another name, an enum name the type doesn't have, or
text that isn't XML throws `InvalidOperationException` that says where, with what went wrong inside
it, as .NET's does:

<!-- sample: samples/XmlSerialization.cs errors -->
```csharp
Exception error = Catch.Run(() => serializer.Deserialize(new StringReader(
    "<order xmlns='urn:shop'>\n  <Total>cheap</Total>\n</order>")));
Console.WriteLine(error.Message);
Console.WriteLine(error.InnerException.Message);
```

```text
There is an error in XML document (3, 3).
The input string 'cheap' was not in a correct format.
```

The position is the reader's when the value failed: after `<Total>cheap</Total>`, on the next tag.
Writing throws `InvalidOperationException` ("There was an error generating the XML document.") around
an enum value that has no name, a character XML can't hold, a circular reference or a derived type
the serializer doesn't know.

A throw ends the program unless a `Catch.Run` is waiting for it (see
[Recover from errors](recover-from-errors.html)). `XmlSerializer` uses `Catch.Run` itself to wrap
what went wrong, as .NET does with try/catch; WebAssembly can't jump back to one, so there the first
error ends the program.

## Building it

The SDK runs the generator as part of `dotnet build`. `build.sh` can't have bflat run it, so it runs
the generator itself first (`sdk/ZeroCSharp.Generate`, on the .NET SDK) for every sample with a
`new XmlSerializer(`, into `bin/gen/<Sample>.g.cs`. With `ZeroTarget=dotnet` the generator writes the
code for `lib/`'s `XmlSerializer`; with `ZeroDotnetTypes=Net` there is nothing to write, and .NET's
own serializer does the work.

The type must be written as `typeof(T)` where the serializer is made, and a default namespace as a
constant: the generator has to know them while the program is built. Anything else is a warning,
`ZERO020`, and that serializer throws `InvalidOperationException` when made, since there is no code
for it. A member the generator can't serialize is an error that names it, also `ZERO020`.

F# compilers don't run source generators, so F# has no zero-mode `XmlSerializer`.

## What differs from .NET

- The type must be given as `typeof(T)`, with `new XmlSerializer(typeof(T))` or
  `new XmlSerializer(typeof(T), "namespace")`; the other constructors (`XmlAttributeOverrides`, extra
  types, an `XmlRootAttribute`, `XmlTypeMapping`) and `XmlSerializer.FromTypes` aren't there. A
  `Type` has no name in zero mode, so the exception for a type without code can't name it.
- Not supported yet: `DateTime`, `TimeSpan`, `Guid`, `byte[]` and `object` members; `XmlNode`,
  `[XmlAnyElement]`, `[XmlAnyAttribute]`, `[XmlChoiceIdentifier]`, `IXmlSerializable`;
  `[XmlElement(Order = ...)]`, `DataType` and `Form`; `[DefaultValue]`, `ShouldSerializeX()` and
  `XSpecified`; `init` and `required` members; mixed content; a primitive, a string or an enum as the
  root. The generator says which member it can't do (ZERO020), where .NET throws when the serializer
  is made. .NET's errors for types it refuses (no public setter, no parameterless constructor) come
  at build time instead.
- No `UnknownNode`, `UnknownElement` or `UnknownAttribute` events and no `encodingStyle`.
- `Deserialize(TextReader)` reads the way `XmlReader.Create` does; .NET uses the older `XmlTextReader`
  there, which parses a DTD and leaves entities it doesn't know alone. Here a DTD is skipped and an
  undeclared entity is an error, as with `Deserialize(Stream)` on both.
- Types are public and constructors parameterless and public, as .NET requires; .NET can also call a
  private parameterless constructor, which compiled code can't.
- An object to `Serialize` that isn't of the serializer's type throws `InvalidCastException` without
  its type's name, and a derived type the serializer doesn't know is named only if the program
  declares it.
- On WebAssembly an error ends the program instead of coming back as an exception.
- Not on the C64, the Commander X16 or the microcontrollers: the serializers are registered by a
  `[ModuleInitializer]`, which doesn't run there, so making one throws `InvalidOperationException`.
