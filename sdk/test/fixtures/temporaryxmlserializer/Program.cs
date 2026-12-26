// The test builds this with the Order and Drawing types in the XML guide.
#nullable enable
using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using XmlSerializationSample;

public static class Program
{
    // docs:count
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
    // docs:end

    // docs:show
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
    // docs:end

    // docs:try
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
    // docs:end

    // docs:drawing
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
    // docs:end

    // docs:prefix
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
    // docs:end

#if REJECT
    static Order? saved;
    static void BadSave(string xml)
    {
        using var scope = Temporary.Open();
        var orders = new XmlSerializer(typeof(Order));
        saved = (Order)orders.Deserialize(new StringReader(xml))!;
    }

    static string? BadText(string xml)
    {
        using var scope = Temporary.Open();
        var orders = new XmlSerializer(typeof(Order));
        return ((Order)orders.Deserialize(new StringReader(xml))!).Customer;
    }

    static Line BadLine(string xml)
    {
        using var scope = Temporary.Open();
        var orders = new XmlSerializer(typeof(Order));
        return ((Order)orders.Deserialize(new StringReader(xml))!).Lines[0];
    }

    static void BadReader(TextReader input)
    {
        using var scope = Temporary.Open();
        new XmlSerializer(typeof(Order)).Deserialize(input);
    }

    static void BadWriter(StringWriter output, Order order)
    {
        using var scope = Temporary.Open();
        new XmlSerializer(typeof(Order)).Serialize(output, order);
    }

    static void BadOuter(XmlSerializer orders, string xml)
    {
        using var scope = Temporary.Open();
        orders.Deserialize(new StringReader(xml));
    }

    static void BadNamespace(XmlSerializerNamespaces ns)
    {
        using var scope = Temporary.Open();
        ns.Add("s", "urn:shop");
    }

    static Exception? BadError(string xml)
    {
        using var scope = Temporary.Open();
        return TryOrder(xml);
    }
#endif

#if REGISTRY
    static void Replace(XmlSerializer other) =>
        XmlSerializerRegistry.Add(typeof(Order), "", other);
#elif EQUALITY
    sealed class CustomOrder : Order
    {
        public override bool Equals(object? value) => false;
        public override int GetHashCode() => 0;
    }
#elif SETTER
    public class WithHook
    {
        static string? saved;
        public string? Text { get => null; set => saved = value; }
    }

    static void ReadHook(string xml)
    {
        using var scope = Temporary.Open();
        new XmlSerializer(typeof(WithHook)).Deserialize(new StringReader(xml));
    }
#endif

    static int Main()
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
        var text = new StringWriter();
        new XmlSerializer(typeof(Order)).Serialize(text, order);
        string original = text.ToString();
        // docs:shapes
        var drawing = new Drawing();
        drawing.Shapes.Add(new Circle { Color = "red", Radius = 1.5 });
        drawing.Shapes.Add(new Square { Color = "blue", Side = 2 });
        // docs:end

        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (CountOrderItems(original) != 3 || !CanReadOrder(original))
                return 1;
            // docs:bad
            bool ok = CanReadOrder(
                "<order xmlns='urn:shop'>\n  <Total>cheap</Total>\n</order>");
            // docs:end
            if (ok) return 1;
            PrintOrder(order);
            // docs:loose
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
            // docs:end
            ShowDrawing(drawing);
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        return GC.GetTotalAllocatedBytes() == before ? 0 : 2;
    }
}
