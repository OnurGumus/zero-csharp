// Test: XmlReader, as .NET's System.Xml has it: the nodes of a document with
// their names, values, depths and line positions; attributes and namespaces;
// typed content; ReadToFollowing, ReadInnerXml, ReadOuterXml and Skip;
// settings that skip whitespace and comments; a UTF-16 stream with a byte
// order mark; and the exceptions for what isn't well formed. The expected
// output is .NET 11's; scripts/xml-check compares far more over random
// documents.
// Build: ./build.sh XmlReading

using System;
using System.IO;
using System.Text;
using System.Xml;

namespace XmlReadingSample;

public static class Program
{
    // Zero mode prints enums as numbers: the names, for the same output on both.
    static string Kind(XmlNodeType type) => type switch
    {
        XmlNodeType.Element => "Element",
        XmlNodeType.EndElement => "EndElement",
        XmlNodeType.Text => "Text",
        XmlNodeType.CDATA => "CDATA",
        XmlNodeType.Comment => "Comment",
        XmlNodeType.ProcessingInstruction => "ProcessingInstruction",
        XmlNodeType.XmlDeclaration => "XmlDeclaration",
        XmlNodeType.Whitespace => "Whitespace",
        XmlNodeType.SignificantWhitespace => "SignificantWhitespace",
        XmlNodeType.DocumentType => "DocumentType",
        XmlNodeType.Attribute => "Attribute",
        _ => "None",
    };

    static string Show(string s)
    {
        var text = new StringBuilder();
        foreach (char c in s)
            text.Append(c == '\n' ? "\\n" : c == '\t' ? "\\t" : c.ToString());
        return text.ToString();
    }

    static void Try(string what, string xml, XmlReaderSettings? settings = null)
    {
        Exception? error = Catch.Run(() =>
        {
            using XmlReader reader = XmlReader.Create(new StringReader(xml), settings);
            while (reader.Read())
            {
            }
        });
        string kind = error is XmlException ? "XmlException" :
            error is InvalidOperationException ? "InvalidOperationException" : "another exception";
        Console.WriteLine(error == null ? $"{what}: no exception" : $"{what}: {kind}: {error.Message}");
    }

    public static void Main()
    {
        const string library =
            "<?xml version=\"1.0\"?>\n" +
            "<!-- the shelf -->\n" +
            "<library xmlns:m=\"urn:media\">\n" +
            "  <book id=\"7\" m:format='paper'>\n" +
            "    <title>Dune &amp; Children &lt;1&gt; &#x263A;</title>\n" +
            "    <year>1965</year>\n" +
            "    <price>9.50</price>\n" +
            "    <inStock>true</inStock>\n" +
            "    <blurb><![CDATA[a <b>bold</b> story]]></blurb>\n" +
            "    <?index dune?>\n" +
            "    <m:cover/>\n" +
            "  </book>\n" +
            "</library>";

        // Every node, with its depth and line position.
        // docs:nodes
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
        // docs:end

        // Typed content, skipping whitespace and comments.
        // docs:typed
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
        // docs:end

        using (var numbers = XmlReader.Create(new StringReader(
            "<r><n>1</n><n> 123 </n><n>-456</n><n>7<!-- split -->8</n><n>9<![CDATA[0]]></n></r>")))
        {
            numbers.ReadToDescendant("n");
            numbers.ReadElementContentAsInt(); // warm up the numeric parser
            long before = GC.GetTotalAllocatedBytes();
            int first = numbers.ReadElementContentAsInt();
            int second = numbers.ReadElementContentAsInt();
#if !ZERO_DOTNET
            if (GC.GetTotalAllocatedBytes() != before)
                Environment.FailFast("Reading a simple XML number allocated");
#endif
            if (first != 123 || second != -456 || numbers.ReadElementContentAsLong() != 78 ||
                numbers.ReadElementContentAsDouble() != 90 || numbers.NodeType != XmlNodeType.EndElement)
                Environment.FailFast("Reading XML numbers");
        }

        // Inner and outer XML, and the siblings after a node.
        using (XmlReader reader = XmlReader.Create(new StringReader("<r><a x='1'>one<b/></a><a>two</a><c>three</c></r>")))
        {
            reader.ReadToDescendant("a");
            Console.WriteLine($"inner: {reader.ReadInnerXml()}");
            Console.WriteLine($"outer: {reader.ReadOuterXml()}");
            Console.WriteLine($"then {reader.Name}: {reader.ReadElementContentAsString()}");
            Console.WriteLine($"another sibling: {reader.ReadToNextSibling("a")}, on {Kind(reader.NodeType)} {reader.Name}");
        }

        // xml:space and xml:lang, and a fragment of several roots.
        var fragment = new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment };
        using (XmlReader reader = XmlReader.Create(new StringReader("<p xml:lang='tr' xml:space='preserve'> <q/> </p>loose<p/>"), fragment))
        {
            while (reader.Read())
                Console.WriteLine($"{Kind(reader.NodeType)} {reader.Name} lang '{reader.XmlLang}' space {(int)reader.XmlSpace} value \"{Show(reader.Value)}\"");
        }

        // A stream in UTF-16 with a byte order mark: the encoding comes from it.
        byte[] bytes = Encoding.Unicode.GetPreamble();
        byte[] body = Encoding.Unicode.GetBytes("<?xml version='1.0' encoding='utf-16'?><café>é€</café>");
        var all = new byte[bytes.Length + body.Length];
        bytes.AsSpan().CopyTo(all);
        body.AsSpan().CopyTo(all.AsSpan(bytes.Length));
        using (XmlReader reader = XmlReader.Create(new MemoryStream(all)))
        {
            reader.MoveToContent();
            Console.WriteLine($"{reader.Name}: {reader.ReadElementContentAsString()}");
        }

        // What isn't well formed.
        Try("mismatched end tag", "<a><b></a>");
        Try("undeclared entity", "<a>&nbsp;</a>");
        Try("two roots", "<a/><b/>");
        Try("bad character reference", "<a>&#0;</a>");
        Try("duplicate attribute", "<a x='1' x='2'/>");
        Try("undeclared prefix", "<p:a/>");
        Try("unclosed", "<a><b>");
        Try("DTD by default", "<!DOCTYPE a><a/>");
        Try("DTD ignored", "<!DOCTYPE a><a/>", new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        Try("too long", "<a>0123456789</a>", new XmlReaderSettings { MaxCharactersInDocument = 10 });
        Exception? notNumber = Catch.Run(() =>
        {
            using XmlReader reader = XmlReader.Create(new StringReader("<n>twelve</n>"));
            reader.MoveToContent();
            reader.ReadElementContentAsInt();
        });
        Console.WriteLine($"not a number: {notNumber?.Message}");

        // XmlDocument's errors: loading, and changes the DOM refuses.
        var doc = new XmlDocument();
        Dom("load: undeclared entity", () => doc.LoadXml("<a x='&e;'/>"));
        Dom("load: broken", () => doc.LoadXml("<a><b></a>"));
        doc.LoadXml("<a><b/></a>");
        Dom("second root", () => doc.AppendChild(doc.CreateElement("c")));
        Dom("into itself", () => doc.DocumentElement!.FirstChild!.AppendChild(doc.DocumentElement));
        Dom("other document", () => doc.DocumentElement!.AppendChild(new XmlDocument().CreateElement("c")));
        Dom("bad name", () => doc.CreateElement("a b"));
        Dom("not a child", () => doc.DocumentElement!.RemoveChild(doc.CreateElement("c")));
        Dom("text has no children", () => doc.CreateTextNode("t").AppendChild(doc.CreateComment("c")));
        Dom("whitespace", () => doc.CreateWhitespace("x"));
        Dom("InnerXml", () => doc.DocumentElement!.InnerXml = "<c>");
        Dom("element value", () => doc.DocumentElement!.Value = "v");
        Console.WriteLine(doc.OuterXml);
    }

    static void Dom(string what, Action action)
    {
        Exception? error = Catch.Run(action);
        string kind = error switch
        {
            null => "ok",
            XmlException => "XmlException",
            ArgumentException => "ArgumentException",
            InvalidOperationException => "InvalidOperationException",
            _ => "other",
        };
        Console.WriteLine($"{what}: {kind}{(error == null ? "" : ": " + error.Message)}");
    }
}
