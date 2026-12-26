open System
open System.Buffers
open System.Text
open System.Text.Encodings.Web
open System.Text.Json

// docs:person
let printPerson (name: string) (born: int) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output)
    json.WriteStartObject()
    json.WriteString("name", name)
    json.WriteNumber("born", born)
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
// docs:end

// docs:note
let printNote relaxed =
    use scope = Temporary.Open()
    let mutable options = JsonWriterOptions()
    if relaxed then
        options.Encoder <- JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    else
        options.Indented <- true
        options.NewLine <- "\n"
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output, options)
    json.WriteStartObject()
    json.WriteString("note", "say \"hi\" <b>")
    json.WriteNumber("ratio", 0.5)
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
// docs:end

// docs:dates
let printDates (utc: DateTime) (there: DateTimeOffset) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output)
    json.WriteStartObject()
    json.WriteString("utc", utc)
    json.WriteString("istanbul", there)
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
// docs:end

// docs:id
let printId (id: Guid) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output)
    json.WriteStartObject()
    json.WriteString("id", id)
    json.WriteEndObject()
    json.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
// docs:end

let roundTrip (word: string) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>(1)
    use writer = new Utf8JsonWriter(output)
    writer.WriteStartObject()
    writer.WriteNumber("id", 7)
    writer.Flush()
    writer.WriteStartArray("tags")
    writer.WriteStringValue(word)
    writer.WriteEndArray()
    writer.WriteBoolean("ok", true)
    writer.WriteNull("other")
    writer.WriteEndObject()
    writer.Flush()
    let text = Encoding.UTF8.GetString(output.WrittenSpan)
    if text.Length <> output.WrittenCount then -1
    else
        use document = JsonDocument.Parse(text)
        document.RootElement.GetProperty("tags").[0].GetString().Length

#if OUTER || MERGE
let outside (other: IBufferWriter<byte>) (local: bool) =
    use scope = Temporary.Open()
#if MERGE
    let output = if local then ArrayBufferWriter<byte>() :> IBufferWriter<byte> else other
#else
    let output = other
#endif
    use writer = new Utf8JsonWriter(output)
    writer.WriteNullValue()
#endif
#if OPTIONS
let unknown (options: JsonWriterOptions) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    use writer = new Utf8JsonWriter(output, options)
    ()
#endif
#if RESET
let redirect (other: IBufferWriter<byte>) =
    use scope = Temporary.Open()
    use writer = new Utf8JsonWriter(ArrayBufferWriter<byte>())
    writer.Reset(other)
#endif
#if WRITER
let mutable saved: Utf8JsonWriter = null
let save () =
    use scope = Temporary.Open()
    saved <- new Utf8JsonWriter(ArrayBufferWriter<byte>())
#endif
#if BUFFER
let mutable saved: ArrayBufferWriter<byte> = null
let save () =
    use scope = Temporary.Open()
    saved <- ArrayBufferWriter<byte>()
#endif
#if TEXT
let mutable saved: string = null
let save () =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    saved <- Encoding.UTF8.GetString(output.WrittenSpan)
#endif
#if LATE
let late () =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    output.WrittenSpan
#endif
#if OLDER
let write (writer: Utf8JsonWriter) =
    use scope = Temporary.Open()
    writer.WriteStringValue("abc")
#endif
#if ENCODING
let decode (encoding: Encoding) =
    use scope = Temporary.Open()
    let output = ArrayBufferWriter<byte>()
    encoding.GetString(output.WrittenSpan) |> ignore
#endif

let utc = DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc)
let there = DateTimeOffset(2026, 12, 1, 12, 30, 0, 500, TimeSpan.FromHours(3.0))
let guid = Guid("ca761232-ed42-11ce-bacd-00aa0057b223")
let word = String('a', 600) + "☃"
printNote false
printNote true
printPerson "Ada" 1815
printDates utc there
printId guid
if roundTrip word <> 601 then exit 1
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do
    printNote false
    printNote true
    printPerson "Alan" 1912
    printDates utc there
    printId guid
    if roundTrip word <> 601 then exit 2
if GC.GetTotalAllocatedBytes() <> before then exit 3
