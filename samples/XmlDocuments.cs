// Test: the XML DOM (System.Xml.XmlDocument), as .NET has it: documents
// loaded, walked, changed by node and by markup (InnerXml), built in code
// with namespaces, copied between documents and saved. The expected output
// is .NET 11's; scripts/xml-check compares far more against .NET over
// random trees. No exceptions here, so it runs on WebAssembly too.
// Build: ./build.sh XmlDocuments

using System;
using System.IO;
using System.Text;
using System.Xml;

namespace XmlDocumentsSample;

public static class Program
{
    public static void Main()
    {
        // docs:load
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
        // docs:end

        // docs:edit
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
        // docs:end

        // docs:save
        var text = new StringWriter();
        doc.Save(text);
        Console.WriteLine(text);
        // docs:end

        // docs:build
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
        // docs:end

        // Node types, names and values.
        var mixed = new XmlDocument();
        mixed.PreserveWhitespace = true;
        mixed.LoadXml("<?xml version=\"1.0\"?><!--top--><p:a xmlns:p=\"urn:p\" x=\"1\"> <b>t<![CDATA[<c>]]></b><?pi data?></p:a>");
        foreach (XmlNode? n in mixed.ChildNodes)
            Console.WriteLine($"{(int)n!.NodeType} {n.Name} [{n.Value}]");
        XmlElement a = mixed.DocumentElement!;
        Console.WriteLine($"{a.Name} {a.LocalName} {a.Prefix} {a.NamespaceURI} {a.ChildNodes.Count} {a.InnerText}");
        foreach (XmlNode? n in a.ChildNodes)
            Console.WriteLine($"  {(int)n!.NodeType} {n.Name} [{n.Value}] {n.ParentNode!.Name} {n.PreviousSibling?.Name ?? "-"}");
        Console.WriteLine(a.GetNamespaceOfPrefix("p") + " " + a.GetPrefixOfNamespace("urn:p") + " [" + a.GetNamespaceOfPrefix("q") + "]");

        // Attributes: by name, by namespace, the collection.
        XmlAttributeCollection attrs = a.Attributes;
        Console.WriteLine($"{attrs.Count} {attrs[0].Name}={attrs[0].Value} {attrs["x"]!.Value} {a.HasAttribute("x")} {a.HasAttribute("y")}");
        a.SetAttribute("y", "urn:q", "2");
        a.Attributes.Prepend(mixed.CreateAttribute("first"));
        a.RemoveAttribute("x");
        foreach (XmlAttribute? attr in a.Attributes)
            Console.WriteLine($"  {attr!.Name} {attr.NamespaceURI} [{attr.Value}] {attr.OwnerElement!.Name}");
        Console.WriteLine(a.OuterXml);

        // Text: InnerText, Normalize, splitting, character data.
        XmlElement p = mixed.CreateElement("p");
        p.AppendChild(mixed.CreateTextNode("one "));
        p.AppendChild(mixed.CreateTextNode("two"));
        p.AppendChild(mixed.CreateCDataSection(" three"));
        Console.WriteLine($"{p.ChildNodes.Count} [{p.InnerText}]");
        p.Normalize();
        Console.WriteLine($"{p.ChildNodes.Count} {p.OuterXml}");
        XmlText split = ((XmlText)p.FirstChild!).SplitText(4);
        split.AppendData("!");
        split.InsertData(0, "<");
        Console.WriteLine($"{p.ChildNodes.Count} {p.OuterXml} {split.Length}");
        p.InnerText = "a < b & c";
        Console.WriteLine(p.OuterXml + " " + p.InnerXml);

        // Copies: CloneNode deep and shallow, ImportNode into another document.
        XmlNode deep = doc.DocumentElement!.CloneNode(true);
        XmlNode shallow = doc.DocumentElement!.CloneNode(false);
        Console.WriteLine($"{deep.ChildNodes.Count} {shallow.ChildNodes.Count} {deep.ParentNode == null} {deep.OwnerDocument == doc}");
        XmlNode imported = feed.ImportNode(doc.DocumentElement!.FirstChild!, true);
        feed.DocumentElement!.AppendChild(imported);
        Console.WriteLine(feed.DocumentElement.OuterXml);

        // Moving nodes: InsertBefore, InsertAfter, ReplaceChild, fragments.
        XmlElement list = mixed.CreateElement("list");
        XmlElement i1 = mixed.CreateElement("i1"), i2 = mixed.CreateElement("i2"), i3 = mixed.CreateElement("i3");
        list.AppendChild(i2);
        list.PrependChild(i1);
        list.InsertAfter(i3, i2);
        list.InsertBefore(i3, i1);
        XmlDocumentFragment fragment = mixed.CreateDocumentFragment();
        fragment.InnerXml = "<f1/>text<f2/>";
        list.ReplaceChild(fragment, i2);
        Console.WriteLine($"{list.OuterXml} {fragment.ChildNodes.Count}");
        XmlNodeList live = list.GetElementsByTagName("*");
        Console.WriteLine(live.Count);
        list.RemoveChild(list.LastChild!);
        list.AppendChild(mixed.CreateElement("i4"));
        list.AppendChild(mixed.CreateElement("i5"));
        Console.WriteLine($"{live.Count} {live[live.Count - 1]!.Name}");

        // Saving with an XmlWriter, and loading from a stream and a reader.
        var output = new StringBuilder();
        var settings = new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true };
        using (XmlWriter writer = XmlWriter.Create(output, settings))
            doc.Save(writer);
        Console.WriteLine(output);
        var bytes = new MemoryStream(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<r a=\"x\r\ny\">line1\r\nline2</r>"));
        // Whitespace kept, so Save writes the line ends it read, not
        // Environment.NewLine (which differs on Windows).
        var fromStream = new XmlDocument { PreserveWhitespace = true };
        fromStream.Load(bytes);
        Console.WriteLine(Escape(fromStream.DocumentElement!.InnerText));
        Console.WriteLine(Escape(fromStream.DocumentElement.GetAttribute("a")));
        var saved = new MemoryStream();
        fromStream.Save(saved);
        Console.WriteLine(Escape(Encoding.UTF8.GetString(saved.ToArray())));
        var fromReader = new XmlDocument();
        using (XmlReader reader = XmlReader.Create(new StringReader("<r>  <s/>  </r>"), new XmlReaderSettings { IgnoreWhitespace = true }))
            fromReader.Load(reader);
        Console.WriteLine(fromReader.OuterXml);
    }

    // Line ends and a byte order mark, shown.
    static string Escape(string s)
    {
        var b = new StringBuilder();
        foreach (char c in s)
            b.Append(c == '\r' ? "\\r" : c == '\n' ? "\\n" : c == '\uFEFF' ? "<BOM>" : c.ToString());
        return b.ToString();
    }
}
