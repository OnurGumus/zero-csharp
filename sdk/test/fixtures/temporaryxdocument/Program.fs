open System
open System.Xml
open System.Xml.Linq

// docs:count
let countBefore (xml: string) (year: int) =
    use scope = Temporary.Open()
    let doc = XDocument.Parse(xml)
    let mutable count = 0
    for book in doc.Root.Elements("book") do
        let published = XmlConvert.ToInt32(book.Attribute("year").Value)
        if published < year then
            count <- count + 1
    count
// docs:end

// docs:edit
let printTitle (xml: string) (title: string) =
    use scope = Temporary.Open()
    let book = XElement.Parse(xml)
    book.Element("title").Value <- title
    Console.WriteLine(book.ToString(SaveOptions.DisableFormatting))
// docs:end

// docs:feed
let printFeed (title: string) =
    use scope = Temporary.Open()
    let atom = XNamespace.Get("http://www.w3.org/2005/Atom")
    let feed = XElement(atom + "feed")
    feed.Add(XElement(atom + "title", "News"))
    let entry = XElement(atom + "entry")
    entry.SetAttributeValue(XNamespace.Xml + "lang", "en")
    entry.Add(XElement(atom + "title", title))
    feed.Add(entry)
    Console.WriteLine(feed.ToString(SaveOptions.DisableFormatting))
// docs:end

#if SAVE
let mutable saved: XDocument = null
let save () =
    use scope = Temporary.Open()
    saved <- XDocument.Parse("<a/>")
#endif
#if TEXT
let read () =
    use scope = Temporary.Open()
    XElement.Parse("<a/>").Value
#endif
#if CHILD
let child () =
    use scope = Temporary.Open()
    XDocument.Parse("<a><b/></a>").Root.Element("b")
#endif
#if SEQUENCE
let children () =
    use scope = Temporary.Open()
    XElement.Parse("<a/>").Elements("b")
#endif
#if OUTER
let add (parent: XElement) =
    use scope = Temporary.Open()
    parent.Add(XElement("b"))
#endif
#if ATTACH
let add (child: XElement) =
    use scope = Temporary.Open()
    XElement("a").Add(child)
#endif
#if CONTENT
let create (content: obj) =
    use scope = Temporary.Open()
    XElement("a", content) |> ignore
#endif
#if ATTRIBUTE
let setValue (value: obj) =
    use scope = Temporary.Open()
    XElement("a").SetAttributeValue("b", value)
#endif

let run title =
    let shelf = "<library><book year='1965'/><book year='1949'/></library>"
    if countBefore shelf 1960 <> 1 || countBefore "<library/>" 1960 <> 0 then exit 1
    printTitle "<book><title>Dune</title></book>" "Emma"
    printFeed title

run "Hello & welcome"
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do run "Updates & news"
if GC.GetTotalAllocatedBytes() <> before then exit 2
