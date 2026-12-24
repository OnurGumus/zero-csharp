open System
open System.Text.Json

// docs:read
let printCity (json: string) =
    use scope = Temporary.Open()
    use order = JsonDocument.Parse(json)
    let root = order.RootElement
    let address = root.GetProperty("address")
    Console.WriteLine(address.GetProperty("city").GetString())
    root.GetProperty("id").GetInt32()
// docs:end

// docs:keep
let secondNumber (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    doc.RootElement.[1].GetProperty("a").[1].GetInt32()
// docs:end

let inspect (json: string) (key: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let root = doc.RootElement
    if not (root.GetProperty("ok").GetBoolean()) then -1
    elif root.GetProperty("id").GetRawText() <> "7" then -2
    elif root.GetPropertyCount() <> 3 then -3
    else
        let tags = root.GetProperty(key)
        let mutable count = 0
        for i in 0 .. tags.GetArrayLength() - 1 do
            count <- count + tags.[i].GetString().Length
        count

#if SAVE
let mutable saved = Unchecked.defaultof<JsonElement>
let save (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    saved <- doc.RootElement.GetProperty("tags").[0]
#endif
#if MERGE
let mutable saved = Unchecked.defaultof<JsonElement>
let save (json: string) (previous: JsonElement) replace =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let item = if replace then doc.RootElement.[0] else previous
    saved <- item
#endif
#if TEXT
let mutable saved: string = null
let save (outside: JsonElement) =
    use scope = Temporary.Open()
    saved <- outside.GetString()
#endif
#if DOC
let mutable saved: JsonDocument = null
let save (json: string) =
    use scope = Temporary.Open()
    saved <- JsonDocument.Parse(json)
#endif
#if LATE
let late (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    doc.RootElement
#endif
#if STREAM
let parseStream (input: System.IO.Stream) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(input)
    ()
#endif

// docs:check
let parse (json: string) =
    Catch.Run(Action(fun () -> JsonDocument.Parse(json).Dispose()))

let checkJson (json: string) =
    use scope = Temporary.Open()
    match parse json with
    | null -> true
    | :? JsonException as problem ->
        let line = problem.LineNumber
        let offset = problem.BytePositionInLine
        if line.HasValue && offset.HasValue then
            Console.Write("Invalid JSON at line ")
            Console.Write(line.Value)
            Console.Write(", byte ")
            Console.WriteLine(offset.Value)
        else Console.WriteLine("Could not read JSON")
        false
    | _ ->
        Console.WriteLine("Could not read JSON")
        false
// docs:end

let checkInputs () =
    // docs:bad-input
    let valid = checkJson "[1,\n 2,\n x]"
    // docs:end
    not valid && not (checkJson "[\"é\",x]") &&
        checkJson "null" && checkJson "[1,2,3]"

#if REJECT
let mutable savedPath: string = null
let badPath (json: string) =
    use scope = Temporary.Open()
    match parse json with
    | :? JsonException as problem -> savedPath <- problem.Path
    | _ -> ()

let badException (json: string) =
    use scope = Temporary.Open()
    parse json

let badMessage (json: string) =
    use scope = Temporary.Open()
    match parse json with
    | :? JsonException as problem -> Console.WriteLine(problem.Message)
    | _ -> ()
#endif

let order = """{"id":7,"address":{"city":"Oslo"}}"""
let other = """{"id":8,"address":{"city":"Rome"}}"""
let data = """{"id":7,"ok":true,"tags":["a","b"]}"""
let array = """[1, {"a": [2, 3]}]"""
if printCity order <> 7 || secondNumber array <> 3 || inspect data "tags" <> 2 then exit 1
if not (checkInputs ()) then exit 4
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do
    if printCity other <> 8 || secondNumber array <> 3 || inspect data "tags" <> 2 then exit 2
for i in 1 .. 100 do
    if not (checkInputs ()) then exit 4
if GC.GetTotalAllocatedBytes() <> before then exit 3
