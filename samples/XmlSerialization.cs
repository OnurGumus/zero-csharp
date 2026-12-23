// Test: XmlSerializer, as .NET's System.Xml.Serialization: objects to XML
// and back, shaped by [XmlRoot], [XmlElement], [XmlAttribute], [XmlText],
// [XmlArray], [XmlArrayItem], [XmlEnum], [XmlIgnore], [XmlType] and
// [XmlInclude]. In zero mode the generator (sdk/ZeroCSharp.Xml) writes the
// code for each `new XmlSerializer(typeof(T))` at build time; there is no
// reflection. Then what goes wrong, caught with Catch.Run: text that isn't
// a number, an element that isn't the root, an enum value without a name,
// a circular reference. The expected output is .NET 11's;
// scripts/xml-check compares far more against .NET.
// Build: ./build.sh XmlSerialization

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace XmlSerializationSample;

// docs:types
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
// docs:end

public struct Point
{
    public int X;
    public int Y;
}

// docs:shapes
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
// docs:end

public class Node
{
    public string? Name;
    public Node? Next;
}

public static class Program
{
    static string Write(XmlSerializer serializer, object o)
    {
        var text = new StringWriter();
        serializer.Serialize(text, o);
        return text.ToString();
    }

    // docs:free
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
    // docs:end

    // Zero mode's types have no names: the ones the errors here can be.
    static string Name(Exception e) => e switch
    {
        XmlException => "XmlException",
        FormatException => "FormatException",
        OverflowException => "OverflowException",
        InvalidOperationException => "InvalidOperationException",
        ArgumentException => "ArgumentException",
        _ => "Exception",
    };

    static void Report(Exception? error)
    {
        if (error == null)
            throw new InvalidOperationException("Expected deserialization to fail.");
        Console.WriteLine(Name(error) + ": " + error.Message);
        if (error.InnerException != null)
            Console.WriteLine("  " + Name(error.InnerException) + ": " + error.InnerException.Message);
    }

    public static void Main()
    {
        var order = new Order
        {
            Id = 42,
            Customer = "Ada & Co.",
            Status = Status.Shipped,
            Total = 19.90m,
            Tags = new[] { "gift", "express" },
        };
        order.Lines.Add(new Line { Sku = "B-1", Qty = 2, Description = "Notebook" });
        order.Lines.Add(new Line { Sku = "P-7", Qty = 1, Description = "Pen <blue>" });

        // docs:roundtrip
        var serializer = new XmlSerializer(typeof(Order));
        var text = new StringWriter();
        serializer.Serialize(text, order);
        Console.WriteLine(text.ToString());

        var back = (Order)serializer.Deserialize(new StringReader(text.ToString()))!;
        Console.WriteLine($"{back.Customer}: {back.Lines.Count} lines, {back.Total}");
        // docs:end
        Console.WriteLine($"{(int)back.Status} {back.Lines[1].Description} {back.Tags!.Length} {back.Discount.HasValue}");

        // docs:free-use
        Arena work = Arena.Create(32 * 1024);
        int items = CountItems(work, serializer, text.ToString());
        Console.WriteLine($"{items} items");
        // docs:end

        // docs:namespaces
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
        // docs:end

        // Members in any order, unknown ones skipped, missing ones left as
        // the constructor made them, xsi:nil for a nullable value.
        // docs:lenient
        string loose = """
            <order xmlns="urn:shop" id="7" unknown="1"
                   xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <Total>5</Total>
              <Notes>not a member</Notes>
              <Customer>Bob</Customer>
              <Discount xsi:nil="true" />
            </order>
            """;
        var read = (Order)serializer.Deserialize(new StringReader(loose))!;
        Console.WriteLine($"{read.Id} {read.Customer} {read.Total} {(int)read.Status}");
        // docs:end
        Console.WriteLine($"{read.Lines.Count} {read.Tags == null} {read.Discount == null}");

        // A stream, as UTF-8.
        var stream = new MemoryStream();
        serializer.Serialize(stream, order);
        // Without the "\r" of .NET's line ends on Windows.
        long length = stream.Length;
        foreach (byte b in stream.ToArray())
            if (b == '\r')
                length--;
        Console.WriteLine($"{length} bytes, starting {(char)stream.ToArray()[0]}{(char)stream.ToArray()[1]}");
        stream.Position = 0;
        Console.WriteLine(((Order)serializer.Deserialize(stream)!).Lines[0].Sku);

        // Polymorphism through [XmlInclude]: xsi:type says which shape.
        // docs:polymorphism
        var drawing = new Drawing();
        drawing.Shapes.Add(new Circle { Color = "red", Radius = 1.5 });
        drawing.Shapes.Add(new Square { Color = "blue", Side = 2 });
        var shapes = new XmlSerializer(typeof(Drawing));
        string xml = Write(shapes, drawing);
        Console.WriteLine(xml);
        var copy = (Drawing)shapes.Deserialize(new StringReader(xml))!;
        Console.WriteLine(copy.Shapes[0] is Circle c ? $"circle {c.Radius}" : "?");
        // docs:end

        // Lists, arrays and structs as the root; a default namespace.
        Console.WriteLine(Write(new XmlSerializer(typeof(List<Line>)), order.Lines));
        Console.WriteLine(Write(new XmlSerializer(typeof(Point[])), new[] { new Point { X = 1, Y = 2 } }));
        Console.WriteLine(Write(new XmlSerializer(typeof(Line), "urn:lines"), order.Lines[0]));
        var points = (Point[])new XmlSerializer(typeof(Point[])).Deserialize(new StringReader(
            "<ArrayOfPoint><Point><Y>9</Y></Point><Point/></ArrayOfPoint>"))!;
        Console.WriteLine($"{points.Length} points, {points[0].X},{points[0].Y}");
        Console.WriteLine(serializer.CanDeserialize(XmlReader.Create(new StringReader("<order xmlns='urn:shop'/>"))));
        Console.WriteLine(serializer.CanDeserialize(XmlReader.Create(new StringReader("<order/>"))));

        // What goes wrong.
        // docs:errors
        Exception? error = Catch.Run(() => serializer.Deserialize(new StringReader(
            "<order xmlns='urn:shop'>\n  <Total>cheap</Total>\n</order>")));
        Console.WriteLine(error?.Message);
        Console.WriteLine(error?.InnerException?.Message);
        // docs:end
        Report(Catch.Run(() => serializer.Deserialize(new StringReader("<invoice/>"))));
        Report(Catch.Run(() => serializer.Deserialize(new StringReader("<order xmlns='urn:shop'><Status>Lost</Status></order>"))));
        Report(Catch.Run(() => serializer.Deserialize(new StringReader("<order xmlns='urn:shop' id='99999999999'/>"))));
        Report(Catch.Run(() => serializer.Deserialize(new StringReader("<order xmlns='urn:shop'><Customer>a<b/></Customer></order>"))));
        Report(Catch.Run(() => serializer.Deserialize(new StringReader("<order xmlns='urn:shop'><lines>"))));
        Report(Catch.Run(() => shapes.Deserialize(new StringReader("<Drawing><Shapes><Shape/></Shapes></Drawing>"))));
        Report(Catch.Run(() => Write(serializer, new Order { Status = (Status)7 })));
        var loop = new Node { Name = "a" };
        loop.Next = new Node { Name = "b", Next = loop };
        Report(Catch.Run(() => Write(new XmlSerializer(typeof(Node)), loop)));
        Report(Catch.Run(() => namespaces.Add("1x", "urn:bad")));
    }
}
