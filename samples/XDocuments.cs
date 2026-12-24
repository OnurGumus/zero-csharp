// Test: LINQ to XML (System.Xml.Linq), as .NET has it: XDocument and
// XElement parsed, built in code, walked, changed and written out again;
// names and namespaces, attributes, values and their conversions, line
// info, and comparisons. The expected output is .NET 11's;
// scripts/xml-check compares far more against .NET over random trees.
// Build: ./build.sh XDocuments

using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace XDocumentsSample;

public static class Program
{
    // docs:free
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
    // docs:end

    public static void Main()
    {
        // docs:parse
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
        // docs:end

        // docs:free-use
        Arena work = Arena.Create(16 * 1024);
        const string shelf =
            "<library><book year='1965'/><book year='1949'/></library>";
        Console.WriteLine(CountBefore(work, shelf, 1960));
        // docs:end

        // docs:change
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
        // docs:end

        // docs:build
        XNamespace atom = "http://www.w3.org/2005/Atom";
        var feed = new XElement(atom + "feed",
            new XElement(atom + "title", "News"),
            new XElement(atom + "entry",
                new XAttribute(XNamespace.Xml + "lang", "en"),
                new XElement(atom + "title", "Hello & welcome")));
        Console.WriteLine(feed.ToString(SaveOptions.DisableFormatting));
        // docs:end

        // Walking: descendants, ancestors, siblings, document order.
        foreach (XElement title in doc.Descendants("title"))
            Console.WriteLine($"  {title.Value} in book {(string?)title.Parent!.Attribute("id")}");
        XElement? emma = null;
        foreach (XElement t in doc.Descendants("title"))
            if (t.Value == "Emma")
                emma = t;
        int ancestors = 0;
        foreach (XElement a in emma!.Ancestors())
            ancestors++;
        Console.WriteLine($"ancestors {ancestors}, previous {((XElement?)emma.Parent!.PreviousNode)?.Attribute("id")?.ToString()}");
        Console.WriteLine(XNode.CompareDocumentOrder(doc.Root!.FirstNode, emma));

        // Values and conversions; missing ones as null.
        var data = XElement.Parse("<d n=\"42\" f=\"1.5\" b=\"true\"><m>79228162514264337593543950335</m></d>");
        Console.WriteLine($"{(int)data.Attribute("n")! + 1} {(double)data.Attribute("f")! * 2} {(bool)data.Attribute("b")!} {(decimal)data.Element("m")!}");
        Console.WriteLine($"{(int?)data.Attribute("missing") == null} {(string?)data.Element("missing") == null}");

        // Namespaces: prefixes in the document, and looking them up.
        XElement ns = XElement.Parse("<p:a xmlns:p=\"urn:p\" xmlns=\"urn:d\"><b/><p:c/></p:a>");
        foreach (XElement e in ns.Elements())
            Console.WriteLine($"  {e.Name} ({e.Name.LocalName}, {e.Name.NamespaceName})");
        Console.WriteLine($"{ns.GetPrefixOfNamespace("urn:p")} {ns.GetDefaultNamespace()} {ns.Name == XName.Get("a", "urn:p")}");

        // Whitespace and line info, when asked for.
        XDocument lines = XDocument.Parse("<a>\n  <b> x </b>\n</a>", LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        var info = (IXmlLineInfo)lines.Root!.Element("b")!;
        Console.WriteLine($"line {info.LineNumber}, position {info.LinePosition}, nodes {Count(lines.Root.Nodes())}");

        // Comments, CDATA, processing instructions, the declaration.
        var full = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XComment(" made in code "),
            new XProcessingInstruction("app", "mode=\"x\""),
            new XElement("root", new XCData("a < b"), new XText("&")));
        var text = new StringWriter();
        full.Save(text);
        Console.WriteLine(text);
        Console.WriteLine(full.Declaration);

        // Saved to a stream, a declared encoding .NET has no data for (without
        // an encoding provider) gives way to the default, UTF-8.
        var stream = new MemoryStream();
        XDocument.Parse("<?xml version=\"1.0\" encoding=\"windows-1252\"?><a>\u00e9</a>")
            .Save(stream, SaveOptions.DisableFormatting);
        byte[] saved = stream.ToArray();
        Console.WriteLine($"{saved.Length} bytes, {saved[0]:X2} {saved[1]:X2} {saved[2]:X2}, "
            + Encoding.UTF8.GetString(saved, 3, saved.Length - 3));

        // Writing with an XmlWriter, and duplicate namespaces left out.
        var output = new StringBuilder();
        using (XmlWriter w = XmlWriter.Create(output, new XmlWriterSettings { OmitXmlDeclaration = true }))
            feed.WriteTo(w);
        Console.WriteLine(output);
        var dup = new XElement("a", new XAttribute(XNamespace.Xmlns + "p", "urn:p"),
            new XElement("b", new XAttribute(XNamespace.Xmlns + "p", "urn:p")));
        Console.WriteLine(dup.ToString(SaveOptions.DisableFormatting | SaveOptions.OmitDuplicateNamespaces));

        // Comparing and copying: a node with a parent is copied when added elsewhere.
        var copy = new XElement(first);
        Console.WriteLine($"{XNode.DeepEquals(copy, first)} {copy.Parent == null}");
        var other = new XElement("holder", first);
        Console.WriteLine($"{other.Element("book")!.Parent == other} {first.Parent == doc.Root}");
        copy.Element("title")!.Value = "Dune Messiah";
        Console.WriteLine($"{XNode.DeepEquals(copy, first)} {copy.Element("title")!.Value}");
    }

    static int Count(System.Collections.Generic.IEnumerable<XNode> nodes)
    {
        int n = 0;
        foreach (XNode node in nodes)
            n++;
        return n;
    }
}
