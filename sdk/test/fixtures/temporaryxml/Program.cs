using System;
using System.IO;
using System.Text;
using System.Xml;

static class Program
{
    // docs:write
    static void PrintBook(string id, string title)
    {
        using var scope = Temporary.Open();
        var text = new StringBuilder();
        var settings = new XmlWriterSettings { OmitXmlDeclaration = true };
        using (XmlWriter xml = XmlWriter.Create(text, settings))
        {
            xml.WriteStartElement("book");
            xml.WriteAttributeString("id", id);
            xml.WriteElementString("title", title);
            xml.WriteEndElement();
        }
        Console.WriteLine(text.ToString());
    }
    // docs:end

    // docs:read
    static int PrintTitle(string library)
    {
        using var scope = Temporary.Open();
        var settings = new XmlReaderSettings
        {
            IgnoreWhitespace = true,
            IgnoreComments = true
        };
        using var input = new StringReader(library);
        using var reader = XmlReader.Create(input, settings);
        if (!reader.ReadToFollowing("book")) return -1;
        Console.WriteLine(reader.GetAttribute("id"));
        reader.ReadStartElement("book");
        Console.WriteLine(reader.ReadElementContentAsString());
        return reader.ReadElementContentAsInt();
    }
    // docs:end

    // docs:count
    static int CountItems(string xml)
    {
        using var scope = Temporary.Open();
        using var reader = XmlReader.Create(new StringReader(xml));
        int count = 0;
        while (reader.ReadToFollowing("line", "urn:shop"))
            count += XmlConvert.ToInt32(reader.GetAttribute("Qty")!);
        return count;
    }
    // docs:end

    // docs:feed
    static void PrintFeed(string title)
    {
        using var scope = Temporary.Open();
        var text = new StringBuilder();
        var settings = new XmlWriterSettings { OmitXmlDeclaration = true };
        using (var xml = XmlWriter.Create(text, settings))
        {
            xml.WriteStartElement("feed", "http://www.w3.org/2005/Atom");
            xml.WriteStartElement("m", "entry", "urn:media");
            xml.WriteAttributeString("lang", "urn:meta", "en");
            xml.WriteElementString("title", "http://www.w3.org/2005/Atom", title);
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
        Console.WriteLine(text.ToString());
    }
    // docs:end

    // docs:nodes
    static int CountNodes(string xml)
    {
        using var scope = Temporary.Open();
        using var reader = XmlReader.Create(new StringReader(xml));
        int count = 0;
        while (reader.Read()) count++;
        return count;
    }
    // docs:end

#if SAVE
    static XmlReader saved;
    static void Save(string xml)
    {
        using var scope = Temporary.Open();
        saved = XmlReader.Create(new StringReader(xml));
    }
#elif WRITER
    static XmlWriter saved;
    static void Save()
    {
        using var scope = Temporary.Open();
        saved = XmlWriter.Create(new StringBuilder(), new XmlWriterSettings());
    }
#elif TEXT
    static string Read(string xml)
    {
        using var scope = Temporary.Open();
        using var reader = XmlReader.Create(new StringReader(xml));
        reader.Read();
        return reader.GetAttribute("id");
    }
#elif INPUT
    static void Read(TextReader input)
    {
        using var scope = Temporary.Open();
        using var reader = XmlReader.Create(input);
    }
#elif SETTINGS
    static void Read(XmlReaderSettings settings)
    {
        using var scope = Temporary.Open();
        using var reader = XmlReader.Create(new StringReader("<a/>"), settings);
    }
#elif TABLE
    static void Read(XmlNameTable table)
    {
        using var scope = Temporary.Open();
        var settings = new XmlReaderSettings { NameTable = table };
        using var reader = XmlReader.Create(new StringReader("<a/>"), settings);
    }
#elif OUTER
    static void Write(StringBuilder text)
    {
        using var scope = Temporary.Open();
        using var writer = XmlWriter.Create(text, new XmlWriterSettings());
    }
#elif MERGE
    static void Read(XmlReader other, bool local)
    {
        using var scope = Temporary.Open();
        var reader = local ? XmlReader.Create(new StringReader("<a/>")) : other;
        reader.Read();
    }
#elif SERIALIZER
    static void Read(System.Xml.Serialization.XmlSerializer orders, string xml)
    {
        using var scope = Temporary.Open();
        orders.Deserialize(new StringReader(xml));
    }
#elif LATE
    static string Write()
    {
        using var scope = Temporary.Open();
        var text = new StringBuilder();
        using var writer = XmlWriter.Create(text, new XmlWriterSettings());
        writer.WriteStartElement("book");
        writer.WriteEndElement();
        writer.Flush();
        return text.ToString();
    }
#endif

    static void Run()
    {
        PrintBook("7", "Dune & Children <1>");
        PrintFeed("Hi");
        if (PrintTitle("<library><book id='7'><!--test-->\n<title>Dune &amp; Children &lt;1&gt;</title>\n<year>1965</year></book></library>") != 1965 ||
            PrintTitle("<library/>") != -1 || CountNodes("<a><b/>text</a>") != 4 ||
            CountItems("<order xmlns='urn:shop'><lines><line Qty='2'/><line Qty='1'/></lines><line xmlns='' Qty='3'/></order>") != 3)
            Environment.Exit(1);
    }

    static int Main()
    {
        Run();
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++) Run();
        return GC.GetTotalAllocatedBytes() == before ? 0 : 2;
    }
}
