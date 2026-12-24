using System;
using System.Xml.Linq;

static class Program
{
    // docs:count
    static int CountBefore(string xml, int year)
    {
        using var scope = Temporary.Open();
        XDocument doc = XDocument.Parse(xml);
        int count = 0;
        foreach (XElement book in doc.Root!.Elements("book"))
            if ((int)book.Attribute("year")! < year)
                count++;
        return count;
    }
    // docs:end

    // docs:change
    static void PrintChanges(string xml)
    {
        using var scope = Temporary.Open();
        var doc = XDocument.Parse(xml);
        var root = doc.Root!;
        var first = root.Element("book")!;
        first.Attribute("year")!.Value = "1966";
        first.Add(new XElement("author", "Frank Herbert"));
        foreach (var book in root.Elements("book"))
        {
            if (book.Attribute("id")!.Value == "2")
            {
                book.Remove();
                break;
            }
        }
        var third = new XElement("book");
        third.SetAttributeValue("id", "3");
        third.Add(new XElement("title", "Emma"));
        root.Add(third);
        Console.WriteLine(doc.ToString());
    }
    // docs:end

    // docs:feed
    static void PrintFeed(string title)
    {
        using var scope = Temporary.Open();
        XNamespace atom = "http://www.w3.org/2005/Atom";
        var feed = new XElement(atom + "feed");
        feed.Add(new XElement(atom + "title", "News"));
        var entry = new XElement(atom + "entry");
        entry.SetAttributeValue(XNamespace.Xml + "lang", "en");
        entry.Add(new XElement(atom + "title", title));
        feed.Add(entry);
        Console.WriteLine(feed.ToString(SaveOptions.DisableFormatting));
    }
    // docs:end

#if SAVE
    static XDocument? saved;
    static void Save()
    {
        using var scope = Temporary.Open();
        saved = XDocument.Parse("<a/>");
    }
#elif TEXT
    static string Read()
    {
        using var scope = Temporary.Open();
        return XElement.Parse("<a/>").Value;
    }
#elif CHILD
    static XElement Child()
    {
        using var scope = Temporary.Open();
        return XDocument.Parse("<a><b/></a>").Root!.Element("b")!;
    }
#elif SEQUENCE
    static System.Collections.Generic.IEnumerable<XElement> Children()
    {
        using var scope = Temporary.Open();
        return XElement.Parse("<a/>").Elements("b");
    }
#elif OUTER
    static void Add(XElement parent)
    {
        using var scope = Temporary.Open();
        parent.Add(new XElement("b"));
    }
#elif ATTACH
    static void Add(XElement child)
    {
        using var scope = Temporary.Open();
        new XElement("a").Add(child);
    }
#elif CONTENT
    static void Create(object content)
    {
        using var scope = Temporary.Open();
        _ = new XElement("a", content);
    }
#elif ATTRIBUTE
    static void Set(object value)
    {
        using var scope = Temporary.Open();
        new XElement("a").SetAttributeValue("b", value);
    }
#elif MERGE
    static void Add(XElement other, bool local)
    {
        using var scope = Temporary.Open();
        var parent = local ? new XElement("a") : other;
        parent.Add(new XElement("b"));
    }
#elif ITERATOR
    static void Visit(System.Collections.Generic.IEnumerable<XElement> nodes)
    {
        using var scope = Temporary.Open();
        foreach (var node in nodes) node.Remove();
    }
#elif FORMAT
    static string Format()
    {
        using var scope = Temporary.Open();
        return new XElement("a").ToString();
    }
#endif

    static void Run(string title)
    {
        const string shelf = "<library><book id='1' year='1965'><title>Dune</title></book>" +
            "<book id='2' year='1949'><title>1984</title></book></library>";
        if (CountBefore(shelf, 1960) != 1 || CountBefore("<library/>", 1960) != 0)
            Environment.Exit(1);
        PrintChanges(shelf);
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
