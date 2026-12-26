open System
open System.Buffers
open System.Text
open System.Text.Json

// docs:walk
let printSummary (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    for property in doc.RootElement.EnumerateObject() do
        Console.Write(property.Name)
        Console.Write(": ")
        let value = property.Value
        match value.ValueKind with
        | JsonValueKind.Object -> Console.WriteLine("object")
        | JsonValueKind.Array ->
            Console.Write("array of ")
            Console.WriteLine(value.GetArrayLength())
        | JsonValueKind.String ->
            Console.Write("string ")
            Console.WriteLine(value.GetRawText())
        | JsonValueKind.Number ->
            Console.Write("number ")
            Console.WriteLine(value.GetRawText())
        | JsonValueKind.True | JsonValueKind.False -> Console.WriteLine("bool")
        | _ -> Console.WriteLine("null")
// docs:end

// docs:array
let printTags (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let tags = doc.RootElement.GetProperty("tags")
    for tag in tags.EnumerateArray() do
        Console.WriteLine(tag.GetString())
// docs:end

// docs:write
let printParents (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let parents = doc.RootElement.GetProperty("parents")
    let output = ArrayBufferWriter<byte>()
    use writer = new Utf8JsonWriter(output)
    parents.WriteTo(writer)
    writer.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
// docs:end

// docs:compare
let sameJson (left: string) (right: string) =
    use scope = Temporary.Open()
    use one = JsonDocument.Parse(left)
    use two = JsonDocument.Parse(right)
    JsonElement.DeepEquals(one.RootElement, two.RootElement)
// docs:end

#if REJECT
let mutable saved = Unchecked.defaultof<JsonElement.ObjectEnumerator>

let badSave () =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("{}")
    saved <- doc.RootElement.EnumerateObject()

let badObject () =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("{}")
    doc.RootElement.EnumerateObject()

let badArray () =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("[1]")
    doc.RootElement.EnumerateArray()

let badProperty () =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("""{"x":1}""")
    let mutable items = doc.RootElement.EnumerateObject()
    items.MoveNext() |> ignore
    items.Current

let badName () =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("""{"x":1}""")
    let mutable items = doc.RootElement.EnumerateObject()
    items.MoveNext() |> ignore
    items.Current.Name

let badChild () =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("""{"x":1}""")
    let mutable items = doc.RootElement.EnumerateObject()
    items.MoveNext() |> ignore
    items.Current.Value

let badItem () =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("[1]")
    let mutable items = doc.RootElement.EnumerateArray()
    items.MoveNext() |> ignore
    items.Current

let badOutput (other: Utf8JsonWriter) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("{}")
    doc.RootElement.WriteTo(other)

let badMerged (other: Utf8JsonWriter) flag =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("{}")
    use local = new Utf8JsonWriter(ArrayBufferWriter<byte>())
    let writer = if flag then local else other
    doc.RootElement.WriteTo(writer)

let badBytes () =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse("{}")
    let output = ArrayBufferWriter<byte>()
    use writer = new Utf8JsonWriter(output)
    doc.RootElement.WriteTo(writer)
    writer.Flush()
    Encoding.UTF8.GetString(output.WrittenSpan)
#endif

let run (json: string) =
    printSummary json
    printTags json
    printParents json
    let left = """{"x": 1, "y": [10, 0.5]}"""
    if not (sameJson left """{"y": [1e1, 5E-1], "x": 1.0}""") ||
       sameJson left """{"x": 1, "y": [0.5, 10]}""" then exit 1

let person = """{"name":"Ada","born":1815,"ratio":0.5,"poet":false,"tags":["math","poetry"],"parents":{ "father": "Byron", "mother": null }}"""
run person
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do run person
if GC.GetTotalAllocatedBytes() <> before then exit 2
