// Test: XmlWriter, as .NET's System.Xml has it: elements, attributes,
// escaping, indentation, namespaces (with the prefixes .NET makes up),
// comments, CDATA, values, output to a StringBuilder and to a stream in
// UTF-8, and the exceptions for what wouldn't be well formed. The expected
// output is .NET 11's; scripts/xml-check compares far more over random calls.
// Build: ./build.sh XmlWriting

using System;
using System.IO;
using System.Text;
using System.Xml;

namespace XmlWritingSample;

public static class Program
{
    static string Kind(Exception e) =>
        e is XmlException ? "XmlException" :
        e is ArgumentException ? "ArgumentException" :
        e is InvalidOperationException ? "InvalidOperationException" : "another exception";

    static void Try(string what, Action<XmlWriter> calls, XmlWriterSettings? settings = null)
    {
        var text = new StringBuilder();
        XmlWriter xml = XmlWriter.Create(text, settings ?? new XmlWriterSettings { OmitXmlDeclaration = true });
        Exception? error = Catch.Run(() => calls(xml));
        Console.WriteLine(error == null ? $"{what}: no exception" : $"{what}: {Kind(error)}: {error.Message}");
    }

    // docs:free
    static void PrintBook(Arena work, string id, string title)
    {
        Arena.ObjectScope scope;
        // SAFETY: nothing made in the block is used after it.
        unsafe { scope = work.OpenObjectScope(); }
        using (scope)
        {
            var text = new StringBuilder();
            var settings = new XmlWriterSettings { OmitXmlDeclaration = true };
            using (XmlWriter xml = XmlWriter.Create(text, settings))
            {
                xml.WriteStartElement("book");
                xml.WriteAttributeString("id", id);
                xml.WriteElementString("title", title);
                xml.WriteEndElement();
            }
            Console.WriteLine(text);
        }   // the writer, its settings and the text are freed here
    }
    // docs:end

    public static void Main()
    {
        // docs:write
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
        // docs:end

        // docs:free-use
        Arena work = Arena.Create(16 * 1024);
        PrintBook(work, "7", "Dune");
        PrintBook(work, "8", "Emma");
        // docs:end

        // Namespaces: a prefix given, the default one, and one made up for an
        // attribute in a namespace without a prefix.
        // docs:namespaces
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
        // docs:end

        // Values, CDATA, escaping in attributes, an empty element in full.
        text.Clear();
        using (XmlWriter xml = XmlWriter.Create(text, oneLine))
        {
            xml.WriteStartElement("data");
            xml.WriteAttributeString("note", "say \"hi\"\tnow\n");
            xml.WriteStartElement("n");
            xml.WriteValue(42);
            xml.WriteEndElement();
            xml.WriteStartElement("ratio");
            xml.WriteValue(0.1 + 0.2);
            xml.WriteEndElement();
            xml.WriteStartElement("ok");
            xml.WriteValue(true);
            xml.WriteEndElement();
            xml.WriteStartElement("script");
            xml.WriteCData("if (a < b && c]]>d) {}");
            xml.WriteEndElement();
            xml.WriteStartElement("empty");
            xml.WriteFullEndElement();
            xml.WriteEndElement();
        }
        Console.WriteLine(text);

        // To a stream in UTF-8: the byte order mark, then the declaration.
        var stream = new MemoryStream();
        using (XmlWriter xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
        {
            xml.WriteStartDocument();
            xml.WriteElementString("café", "é");
        }
        byte[] bytes = stream.ToArray();
        Console.WriteLine($"{bytes.Length} bytes: {Encoding.UTF8.GetString(bytes)}");
        var withBom = new MemoryStream();
        using (XmlWriter xml = XmlWriter.Create(withBom))
            xml.WriteElementString("a", "b");
        Console.WriteLine($"with a byte order mark: {withBom.ToArray().Length} bytes, first {withBom.ToArray()[0]}");

        // What wouldn't be well formed.
        Try("two roots", w => { w.WriteElementString("a", ""); w.WriteElementString("b", ""); });
        Try("attribute after content", w => { w.WriteStartElement("a"); w.WriteString("x"); w.WriteAttributeString("b", "c"); });
        Try("bad name", w => w.WriteStartElement("1st"));
        Try("bad character", w => { w.WriteStartElement("a"); w.WriteString("\u0001"); });
        Try("end without start", w => w.WriteEndElement());
        Try("duplicate attribute", w => { w.WriteStartElement("a"); w.WriteAttributeString("b", "1"); w.WriteAttributeString("b", "2"); });
        Try("undefined prefix", w => w.WriteStartElement("p", "a", null));
        Try("fragment text", w => w.WriteString("loose"), new XmlWriterSettings { ConformanceLevel = ConformanceLevel.Fragment });
        Try("document text", w => w.WriteString("loose"));
    }
}
