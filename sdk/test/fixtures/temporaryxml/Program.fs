open System
open System.IO
open System.Text
open System.Xml

// docs:write
let printBook (id: string) (title: string) =
    use scope = Temporary.Open()
    let text = StringBuilder()
    let settings = XmlWriterSettings(OmitXmlDeclaration = true)
    use xml = XmlWriter.Create(text, settings)
    xml.WriteStartElement("book")
    xml.WriteAttributeString("id", id)
    xml.WriteElementString("title", title)
    xml.WriteEndElement()
    xml.Flush()
    Console.WriteLine(text.ToString())
// docs:end

// docs:read
let printTitle (library: string) =
    use scope = Temporary.Open()
    let settings =
        XmlReaderSettings(IgnoreWhitespace = true, IgnoreComments = true)
    use input = new StringReader(library)
    use reader = XmlReader.Create(input, settings)
    if reader.ReadToFollowing("book") then
        Console.WriteLine(reader.GetAttribute("id"))
        reader.ReadStartElement("book")
        Console.WriteLine(reader.ReadElementContentAsString())
        reader.ReadElementContentAsInt()
    else -1
// docs:end

// docs:count
let countItems (xml: string) =
    use scope = Temporary.Open()
    use reader = XmlReader.Create(new StringReader(xml))
    let mutable count = 0
    while reader.ReadToFollowing("line", "urn:shop") do
        count <- count + XmlConvert.ToInt32(reader.GetAttribute("Qty"))
    count
// docs:end

#if SAVE
let mutable saved: XmlReader = null
let save (xml: string) =
    use scope = Temporary.Open()
    saved <- XmlReader.Create(new StringReader(xml))
#endif
#if WRITER
let mutable saved: XmlWriter = null
let save () =
    use scope = Temporary.Open()
    saved <- XmlWriter.Create(StringBuilder(), XmlWriterSettings())
#endif
#if TEXT
let read (xml: string) =
    use scope = Temporary.Open()
    use reader = XmlReader.Create(new StringReader(xml))
    reader.Read() |> ignore
    reader.GetAttribute("id")
#endif
#if INPUT
let read (input: TextReader) =
    use scope = Temporary.Open()
    use reader = XmlReader.Create(input)
    reader.Read() |> ignore
#endif
#if SETTINGS
let read (settings: XmlReaderSettings) =
    use scope = Temporary.Open()
    use reader = XmlReader.Create(new StringReader("<a/>"), settings)
    reader.Read() |> ignore
#endif
#if OUTER
let write (text: StringBuilder) =
    use scope = Temporary.Open()
    use writer = XmlWriter.Create(text, XmlWriterSettings())
    writer.Flush()
#endif

let run () =
    printBook "7" "Dune & Children <1>"
    if printTitle "<library><book id='7'><!--test-->\n<title>Dune &amp; Children &lt;1&gt;</title>\n<year>1965</year></book></library>" <> 1965 ||
       printTitle "<library/>" <> -1 ||
       countItems "<order xmlns='urn:shop'><lines><line Qty='2'/><line Qty='1'/></lines><line xmlns='' Qty='3'/></order>" <> 3 then exit 1

run ()
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do run ()
if GC.GetTotalAllocatedBytes() <> before then exit 2
