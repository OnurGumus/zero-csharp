open System
open System.IO
open System.Xml

// docs:load
let printBooks (xml: string) =
    use scope = Temporary.Open()
    let doc = XmlDocument()
    doc.LoadXml(xml)
    for item in doc.GetElementsByTagName("book") do
        let book = item :?> XmlElement
        Console.Write(book.["title"].InnerText)
        Console.Write(": ")
        Console.WriteLine(book.GetAttribute("year"))
// docs:end

// docs:edit
let printChanges (xml: string) =
    use scope = Temporary.Open()
    let doc = XmlDocument()
    doc.LoadXml(xml)
    let root = doc.DocumentElement
    let first = root.FirstChild :?> XmlElement
    first.SetAttribute("year", "1966")
    let author = doc.CreateElement("author")
    author.InnerText <- "Frank Herbert"
    first.AppendChild(author) |> ignore
    root.RemoveChild(first.NextSibling) |> ignore
    let added = doc.CreateElement("book")
    added.SetAttribute("id", "3")
    added.InnerXml <- "<title>Emma</title><note>&lt;new&gt;</note>"
    root.AppendChild(added) |> ignore
    Console.WriteLine(doc.OuterXml)
// docs:end

// docs:save
let printIndented (xml: string) =
    use scope = Temporary.Open()
    let doc = XmlDocument()
    doc.LoadXml(xml)
    use text = new StringWriter()
    doc.Save(text)
    Console.WriteLine(text.ToString())
// docs:end

// docs:build
let printFeed (title: string) =
    use scope = Temporary.Open()
    let atom = "http://www.w3.org/2005/Atom"
    let feed = XmlDocument()
    feed.AppendChild(feed.CreateXmlDeclaration("1.0", "utf-8", null)) |> ignore
    let root = feed.CreateElement("feed", atom)
    feed.AppendChild(root) |> ignore
    let entry = feed.CreateElement("entry", atom)
    entry.SetAttribute("xml:lang", "en")
    let heading = feed.CreateElement("title", atom)
    heading.AppendChild(feed.CreateTextNode(title)) |> ignore
    entry.AppendChild(heading) |> ignore
    root.AppendChild(entry) |> ignore
    Console.WriteLine(feed.OuterXml)
// docs:end

#if SAVE
let mutable saved: XmlDocument = null
let save () =
    use scope = Temporary.Open()
    saved <- XmlDocument()
#endif
#if CHILD
let child () =
    use scope = Temporary.Open()
    let doc = XmlDocument()
    doc.LoadXml("<a/>")
    doc.DocumentElement
#endif
#if LIST
let find () =
    use scope = Temporary.Open()
    XmlDocument().GetElementsByTagName("a")
#endif
#if TEXT
let text () =
    use scope = Temporary.Open()
    XmlDocument().OuterXml
#endif
#if OUTER
let load (other: XmlDocument) =
    use scope = Temporary.Open()
    other.LoadXml("<a/>")
#endif
#if ATTACH
let add (other: XmlNode) =
    use scope = Temporary.Open()
    XmlDocument().AppendChild(other) |> ignore
#endif
#if OUTPUT
let save (other: TextWriter) =
    use scope = Temporary.Open()
    XmlDocument().Save(other)
#endif

let shelf =
    "<library><book id='1' year='1965'><title>Dune</title></book>" +
    "<book id='2' year='1949'><title>1984</title></book></library>"

let run title =
    printBooks shelf
    printBooks "<library/>"
    printChanges shelf
    printIndented shelf
    printFeed title

run "Hello & welcome"
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do run "Updates & news"
if GC.GetTotalAllocatedBytes() <> before then exit 2
