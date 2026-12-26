open System
open System.Text.Json
open System.Text.Json.Nodes

// docs:edit
let printChanges (json: string) =
    use scope = Temporary.Open()
    let root = JsonNode.Parse(json)
    root.["born"] <- JsonValue.Create(1816)
    root.["tags"].AsArray().Add("poetry")
    root.["home"].["street"] <- JsonValue.Create("St James's Square")
    root.AsObject().Remove("name") |> ignore
    root.["name"] <- JsonValue.Create("Ada Lovelace")
    Console.WriteLine(root.ToJsonString())
// docs:end

// docs:read
let printDetails (json: string) =
    use scope = Temporary.Open()
    let root = JsonNode.Parse(json)
    Console.WriteLine(root.["home"].["city"].GetValue<string>())
    Console.WriteLine(root.["born"].GetValue<int>())
    Console.WriteLine(isNull root.["missing"])
    Console.WriteLine(root.["tags"].[1].GetPath())
    Console.WriteLine(root.["home"].["street"].GetPath())
    root.["tags"].AsArray().Count
// docs:end

// docs:build
let printBook (title: string) =
    use scope = Temporary.Open()
    let tags = JsonArray()
    tags.Add("sf")
    tags.Add("classic")
    let book = JsonObject()
    book.["title"] <- JsonValue.Create(title)
    book.["year"] <- JsonValue.Create(1965)
    book.["price"] <- JsonValue.Create(9.5)
    book.["tags"] <- tags
    book.["sequel"] <- null
    tags.Insert(0, JsonValue.Create("novel"))
    let options = JsonSerializerOptions(WriteIndented = true)
    Console.WriteLine(book.ToJsonString(options))
// docs:end

// docs:move
let printMoved (json: string) =
    use scope = Temporary.Open()
    let book = JsonNode.Parse(json).AsObject()
    let title = book.["title"]
    book.Remove("title") |> ignore
    book.["name"] <- title
    Console.WriteLine(book.ToJsonString())
// docs:end

#if REJECT
let mutable saved: JsonNode = null

let badSave () =
    use scope = Temporary.Open()
    saved <- JsonNode.Parse("{}")

let badChild (json: string) =
    use scope = Temporary.Open()
    JsonNode.Parse(json).["x"]

let badText (json: string) =
    use scope = Temporary.Open()
    JsonNode.Parse(json).ToJsonString()

let badPath (json: string) =
    use scope = Temporary.Open()
    JsonNode.Parse(json).["x"].GetPath()

let badValue (json: string) =
    use scope = Temporary.Open()
    JsonNode.Parse(json).GetValue<string>()

let badParent (older: JsonObject) =
    use scope = Temporary.Open()
    older.["x"] <- JsonArray()

let badAttach (older: JsonNode) =
    use scope = Temporary.Open()
    let obj = JsonObject()
    obj.["x"] <- older

let badAppend (older: JsonNode) =
    use scope = Temporary.Open()
    JsonArray().Add(older)

let badInsert (older: JsonNode) =
    use scope = Temporary.Open()
    JsonArray().Insert(0, older)

let badOptions (options: JsonSerializerOptions) =
    use scope = Temporary.Open()
    JsonObject().ToJsonString(options)

let badGeneric (older: obj) =
    use scope = Temporary.Open()
    JsonArray().Add<obj>(older)

let badMerged (older: JsonNode) flag =
    use scope = Temporary.Open()
    let item = if flag then JsonObject() :> JsonNode else older
    JsonArray().Add(item)

let badItems (older: JsonNode[]) =
    use scope = Temporary.Open()
    JsonArray(older)

let badElement (older: JsonNode) =
    use scope = Temporary.Open()
    let items = JsonArray()
    items.[0] <- older
#endif

let run (title: string) =
    printChanges """{"name":"Ada","born":1815,"tags":["math"],"home":{"city":"London"}}"""
    let edited = """{"born":1816,"tags":["math","poetry"],"home":{"city":"London","street":"St James's Square"},"name":"Ada Lovelace"}"""
    if printDetails edited <> 2 then exit 1
    printBook title
    printMoved """{"title":"Dune"}"""

run "Dune"
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do run "Emma"
if GC.GetTotalAllocatedBytes() <> before then exit 2
