open System
open System.Text
open System.Text.Json

// docs:read
let readFields (document: byte[]) =
    let mutable reader = Utf8JsonReader(document)
    while reader.Read() do
        if reader.TokenType = JsonTokenType.PropertyName then
            if reader.ValueTextEquals("name") then
                reader.Read() |> ignore
                Console.Write("name: ")
                Console.WriteLine(reader.GetString())
            elif reader.ValueTextEquals("born") then
                reader.Read() |> ignore
                Console.Write("born: ")
                Console.WriteLine(reader.GetInt32())
            else
                reader.Skip()
// docs:end

// docs:show
let show (json: string) =
    use scope = Temporary.Open()
    readFields (Encoding.UTF8.GetBytes(json))

let showBytes (document: byte[]) =
    use scope = Temporary.Open()
    readFields document
// docs:end

// docs:validate
let tryRead (document: byte[]) =
    Catch.Run(Action(fun () ->
        let mutable reader = Utf8JsonReader(document)
        while reader.Read() do ()))

let check (json: string) =
    use scope = Temporary.Open()
    match tryRead (Encoding.UTF8.GetBytes(json)) with
    | null -> true
    | _ -> false
// docs:end

let first (document: byte[]) =
    use scope = Temporary.Open()
    let mutable reader = Utf8JsonReader(document)
    reader.Read() |> ignore
    reader.GetInt32()

#if REJECT
let mutable saved: string = null
let badSave (document: byte[]) =
    use scope = Temporary.Open()
    let mutable reader = Utf8JsonReader(document)
    reader.Read() |> ignore
    saved <- reader.GetString()

let badReturn (document: byte[]) =
    use scope = Temporary.Open()
    let mutable reader = Utf8JsonReader(document)
    reader.Read() |> ignore
    reader.GetString()

let badBytes (json: string) =
    use scope = Temporary.Open()
    Encoding.UTF8.GetBytes(json)

let badReader (document: byte[]) =
    let mutable reader = Utf8JsonReader(document)
    use scope = Temporary.Open()
    reader.Read()

let badMixedReader (document: byte[]) replace =
    let outer = Utf8JsonReader(document)
    use scope = Temporary.Open()
    let mutable reader = Utf8JsonReader(document)
    if replace then reader <- outer
    reader.Read()

let badLate (document: byte[]) =
    let mutable reader =
        use scope = Temporary.Open()
        Utf8JsonReader(document)
    reader.Read()

let badOptions (document: byte[]) (options: JsonReaderOptions) =
    use scope = Temporary.Open()
    let mutable reader = Utf8JsonReader(document, options)
    reader.Read()

let badEncoding (encoding: Encoding) (json: string) =
    use scope = Temporary.Open()
    readFields (encoding.GetBytes(json))
#endif

[<EntryPoint>]
let main _ =
    let other = Encoding.UTF8.GetBytes(
        """{"born":1918,"other":{"name":"skip"},"na\u006de":"Jo\u00e3o"}""")
    let number = Encoding.UTF8.GetBytes("-42")
    let mutable before = 0L
    for i in 0 .. 100 do
        // docs:input
        show """{"name":"Ada","born":1815,"tags":["math","poetry"]}"""
        // docs:end
        showBytes other
        if first number <> -42 || not (check "[1,2]") || check "[1,x]" then exit 1
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() = before then 0 else 2
