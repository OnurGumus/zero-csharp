using System;
using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

// docs:person
static void PrintPerson(string name, int born)
{
    using var scope = Temporary.Open();
    var output = new ArrayBufferWriter<byte>();
    using (var json = new Utf8JsonWriter(output))
    {
        json.WriteStartObject();
        json.WriteString("name", name);
        json.WriteNumber("born", born);
        json.WriteStartArray("tags");
        json.WriteStringValue("math");
        json.WriteStringValue("poetry");
        json.WriteEndArray();
        json.WriteEndObject();
    }
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
}

PrintPerson("Ada", 1815);
// docs:end

// docs:profile
static void PrintProfile(string text)
{
    using var scope = Temporary.Open();
    using var document = JsonDocument.Parse(text);
    JsonElement root = document.RootElement;
    Console.WriteLine(root.GetProperty("name").GetString());
    Console.WriteLine(root.GetProperty("born").GetInt32() + 1);
    JsonElement tags = root.GetProperty("tags");
    Console.WriteLine(tags[1].GetString());
    JsonElement parents = root.GetProperty("parents");
    Console.WriteLine(parents.GetProperty("father").GetString());
}

const string profile = """
    {
      "name": "Ada",
      "born": 1815,
      "ratio": 0.5,
      "poet": false,
      "tags": ["math", "poetry"],
      "parents": { "father": "Byron", "mother": null }
    }
    """;
PrintProfile(profile);
// docs:end

// docs:library
static void PrintLibrary(string title)
{
    using var scope = Temporary.Open();
    var text = new StringBuilder();
    var settings = new XmlWriterSettings { Indent = true, NewLineChars = "\n" };
    using (XmlWriter xml = XmlWriter.Create(text, settings))
    {
        xml.WriteStartElement("library");
        xml.WriteStartElement("book");
        xml.WriteAttributeString("id", "7");
        xml.WriteElementString("title", title);
        xml.WriteElementString("year", "1965");
        xml.WriteEndElement();
        xml.WriteEndElement();
    }
    Console.WriteLine(text.ToString());
}

PrintLibrary("Dune & Children <1>");
// docs:end

// docs:books
static void PrintBooks(string xml)
{
    using var scope = Temporary.Open();
    XDocument doc = XDocument.Parse(xml);
    foreach (XElement book in doc.Root!.Elements("book"))
    {
        string title = book.Element("title")!.Value;
        int year = (int)book.Attribute("year")!;
        Console.WriteLine($"{title}: {year}");
    }
}

const string shelf = """
    <library>
      <book id="1" year="1965"><title>Dune</title></book>
      <book id="2" year="1949"><title>1984</title></book>
    </library>
    """;
PrintBooks(shelf);
// docs:end
