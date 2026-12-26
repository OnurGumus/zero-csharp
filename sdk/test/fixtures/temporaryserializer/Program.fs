open System
open System.Buffers
open System.Text
open System.Text.Json

type Pos = { X: int; Y: int }

// docs:point
let printPoint (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let root = doc.RootElement
    let p =
        { X = root.GetProperty("x").GetInt32()
          Y = root.GetProperty("y").GetInt32() }
    let output = ArrayBufferWriter<byte>()
    use writer = new Utf8JsonWriter(output)
    writer.WriteStartObject()
    writer.WriteNumber("x", p.X)
    writer.WriteNumber("y", p.Y)
    writer.WriteEndObject()
    writer.Flush()
    Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan))
    p.X
// docs:end

#if SAVE
let mutable saved = { X = 0; Y = 0 }
let save (json: string) =
    use scope = Temporary.Open()
    use doc = JsonDocument.Parse(json)
    let root = doc.RootElement
    saved <- { X = root.GetProperty("x").GetInt32(); Y = 2 }
#endif

let run () =
    if printPoint """{"y":2,"x":1}""" <> 1 then exit 1
run ()
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do run ()
if GC.GetTotalAllocatedBytes() <> before then exit 2
