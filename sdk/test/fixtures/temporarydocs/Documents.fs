open System
open System.Buffers
open System.Text
open System.Text.Json
open System.Xml
open System.Xml.Linq

// docs:person
let printPerson (name: string) (born: int) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output)
    json.WriteStartObject()
    json.WriteString("name", name)
    json.WriteNumber("born", born)
    json.WriteStartArray("tags")
    json.WriteStringValue("math")
    json.WriteStringValue("poetry")
    json.WriteEndArray()
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))

printPerson "Ada" 1815
// docs:end

// docs:profile
let printProfile (text: string) =
    use scope = Temporary.Open()
    use document = JsonDocument.Parse(text)
    let root = document.RootElement
    Console.WriteLine(root.GetProperty("name").GetString())
    Console.WriteLine(root.GetProperty("born").GetInt32() + 1)
    let tags = root.GetProperty("tags")
    Console.WriteLine(tags.[1].GetString())
    let parents = root.GetProperty("parents")
    Console.WriteLine(parents.GetProperty("father").GetString())

let profile = """
    {
      "name": "Ada",
      "born": 1815,
      "ratio": 0.5,
      "poet": false,
      "tags": ["math", "poetry"],
      "parents": { "father": "Byron", "mother": null }
    }
    """
printProfile profile
// docs:end

// docs:library
let printLibrary (title: string) =
    use scope = Temporary.Open()
    let text = StringBuilder()
    let settings = XmlWriterSettings(Indent = true, NewLineChars = "\n")
    use xml = XmlWriter.Create(text, settings)
    xml.WriteStartElement("library")
    xml.WriteStartElement("book")
    xml.WriteAttributeString("id", "7")
    xml.WriteElementString("title", title)
    xml.WriteElementString("year", "1965")
    xml.WriteEndElement()
    xml.WriteEndElement()
    xml.Flush()
    Console.WriteLine(text.ToString())

printLibrary "Dune & Children <1>"
// docs:end

// docs:books
let printBooks (xml: string) =
    use scope = Temporary.Open()
    let doc = XDocument.Parse(xml)
    for book in doc.Root.Elements("book") do
        let title = book.Element("title").Value
        let year = XmlConvert.ToInt32(book.Attribute("year").Value)
        Console.WriteLine($"{title}: {year}")

let shelf = """
    <library>
      <book id="1" year="1965"><title>Dune</title></book>
      <book id="2" year="1949"><title>1984</title></book>
    </library>
    """
printBooks shelf
// docs:end
