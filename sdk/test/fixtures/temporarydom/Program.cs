using System;
using System.IO;
using System.Xml;

static class Program
{
    // docs:load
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
    // docs:end

    // docs:edit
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
    // docs:end

    // docs:save
    static void PrintIndented(string xml)
    {
        using var scope = Temporary.Open();
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        using var text = new StringWriter();
        doc.Save(text);
        Console.WriteLine(text.ToString());
    }
    // docs:end

    // docs:build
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
    // docs:end

#if SAVE
    static XmlDocument saved = null!;
    static void Save()
    {
        using var scope = Temporary.Open();
        saved = new XmlDocument();
    }
#elif CHILD
    static XmlElement Child()
    {
        using var scope = Temporary.Open();
        var doc = new XmlDocument();
        doc.LoadXml("<a/>");
        return doc.DocumentElement!;
    }
#elif LIST
    static XmlNodeList Find()
    {
        using var scope = Temporary.Open();
        return new XmlDocument().GetElementsByTagName("a");
    }
#elif TEXT
    static string Text()
    {
        using var scope = Temporary.Open();
        return new XmlDocument().OuterXml;
    }
#elif OUTER
    static void Load(XmlDocument other)
    {
        using var scope = Temporary.Open();
        other.LoadXml("<a/>");
    }
#elif ATTACH
    static void Add(XmlNode other)
    {
        using var scope = Temporary.Open();
        new XmlDocument().AppendChild(other);
    }
#elif OUTPUT
    static void Save(TextWriter other)
    {
        using var scope = Temporary.Open();
        new XmlDocument().Save(other);
    }
#elif MERGE
    static void Load(XmlDocument other, bool local)
    {
        using var scope = Temporary.Open();
        var doc = local ? new XmlDocument() : other;
        doc.LoadXml("<a/>");
    }
#elif TABLE
    static void Load(XmlNameTable table)
    {
        using var scope = Temporary.Open();
        _ = new XmlDocument(table);
    }
#elif WRITER
    static void Save(System.Text.StringBuilder older)
    {
        using var scope = Temporary.Open();
        _ = new StringWriter(older);
    }
#elif CURSOR
    static object Cursor()
    {
        using var scope = Temporary.Open();
        return new XmlDocument().GetElementsByTagName("a").GetEnumerator();
    }
#elif PRINT
    static string Print()
    {
        using var scope = Temporary.Open();
        using var text = new StringWriter();
        new XmlDocument().Save(text);
        return text.ToString();
    }
#elif ITERATE
    static void Visit(XmlNodeList list)
    {
        using var scope = Temporary.Open();
        foreach (XmlElement book in list) book.InnerText = "x";
    }
#endif

    static void Run(string title)
    {
        const string shelf = "<library><book id='1' year='1965'><title>Dune</title></book>" +
            "<book id='2' year='1949'><title>1984</title></book></library>";
        PrintBooks(shelf);
        PrintBooks("<library/>");
        PrintChanges(shelf);
        PrintIndented(shelf);
        PrintFeed(title);
    }

    static int Main()
    {
        Run("Hello & welcome");
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++) Run("Updates & news");
        return GC.GetTotalAllocatedBytes() == before ? 0 : 2;
    }
}
