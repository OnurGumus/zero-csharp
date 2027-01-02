open System
open System.IO

[<Literal>]
let Name = "round.tmp"

// docs:count-lines
let countLines (path: string) =
    use scope = Temporary.Open()
    use file = File.OpenRead(path)
    use reader = new StreamReader(file)
    let mutable count = 0
    while not (isNull (reader.ReadLine())) do
        count <- count + 1
    count
// docs:end

// docs:edit
let edit (path: string) =
    use scope = Temporary.Open()
    use file = new FileStream(path, FileMode.Create)
    file.Write(ReadOnlySpan<byte>("0123456789"B))
    file.Position <- 4L
    file.Write(ReadOnlySpan<byte>("--"B))
    file.Seek(0L, SeekOrigin.Begin) |> ignore
    let start = Array.zeroCreate<byte> 6
    file.ReadExactly(Span<byte>(start))
// docs:end

// docs:append
let addRecord (path: string) (record: byte[]) =
    use scope = Temporary.Open()
    use file = new FileStream(path, FileMode.Append)
    file.Write(ReadOnlySpan<byte>(record))
// docs:end

// docs:write-log
let writeLog (path: string) =
    use scope = Temporary.Open()
    use writer = new StreamWriter(File.Create(path))
    writer.WriteLine("one")
    writer.WriteLine("two")
// docs:end

// docs:add-line
let addLine (path: string) =
    use scope = Temporary.Open()
    use writer = new StreamWriter(File.OpenAppend(path))
    writer.WriteLine("three")
// docs:end

// docs:write-lines
let writeLines (path: string) (lines: string[]) =
    use scope = Temporary.Open()
    use writer = new StreamWriter(File.Create(path))
    for line in lines do
        writer.Write(line)
        writer.Write("\n")
// docs:end

// docs:leave-open
let readBack () =
    use scope = Temporary.Open()
    use stream = new MemoryStream()
    do
        use writer = new StreamWriter(stream, null, -1, true)
        writer.WriteLine("hello")
    stream.Position <- 0L
    use reader = new StreamReader(stream)
    reader.ReadLine() = "hello"
// docs:end

// docs:copy
let copy (source: string) (destination: string) =
    use scope = Temporary.Open()
    use input = File.OpenRead(source)
    use output = File.Create(destination)
    input.CopyTo(output)
// docs:end

let roundTrip (text: string) =
    use scope = Temporary.Open()
    use input = new MemoryStream()
    use output = new MemoryStream()
    use writer = new StreamWriter(input, null, -1, true)
    writer.Write(text)
    writer.Flush()
    input.Position <- 0L
    input.CopyTo(output, 73)
    output.Position <- 0L
    use reader = new StreamReader(output, true)
    reader.ReadToEnd() = text

// docs:first-byte
let firstByte (path: string) =
    use scope = Temporary.Open()
    let mutable stream: FileStream = null
    let mutable error = FileError.None
    if FileStream.TryOpen(path, FileMode.Open, FileAccess.Read,
                          &stream, &error, 64) then
        use file = stream
        file.ReadByte()
    else -1
// docs:end

#if OUTPUT
let badOpen (path: string) =
    use scope = Temporary.Open()
    let mutable stream: FileStream = null
    let mutable error = FileError.None
    FileStream.TryOpen(path, FileMode.Open, FileAccess.Read, &stream, &error, 64)
    |> ignore
    stream

let badWriter (outside: Stream) =
    use scope = Temporary.Open()
    use writer = new StreamWriter(outside)
    ()

let badEncoding (encoding: System.Text.Encoding) =
    use scope = Temporary.Open()
    use writer = new StreamWriter(new MemoryStream(), encoding, -1, false)
    ()

let badCopy (outside: Stream) =
    use scope = Temporary.Open()
    use input = new MemoryStream()
    input.CopyTo(outside)

let badSource (outside: Stream) =
    use scope = Temporary.Open()
    outside.CopyTo(new MemoryStream(), 16)

let badReturn () =
    use scope = Temporary.Open()
    new StreamWriter(new MemoryStream())
#endif

// docs:print
let printLog (path: string) =
    use scope = Temporary.Open()
    use file = File.OpenRead(path)
    use reader = new StreamReader(file)
    let mutable line = reader.ReadLine()
    while not (isNull line) do
        Console.WriteLine(line)
        line <- reader.ReadLine()
// docs:end

// docs:memory
let readWord (word: byte[]) =
    use scope = Temporary.Open()
    use memory = new MemoryStream()
    memory.Write(ReadOnlySpan<byte>("hello, "B))
    memory.Write(ReadOnlySpan<byte>("world"B))
    memory.Position <- 7L
    memory.ReadExactly(word, 0, 5)
// docs:end

// docs:fixed
let fill (room: byte[]) =
    use scope = Temporary.Open()
    use bounded = new MemoryStream(room)
    bounded.Write(ReadOnlySpan<byte>("sixteen bytes!!!"B))
// docs:end

let inMemory () =
    use scope = Temporary.Open()
    use data = new MemoryStream()
    data.Write(ReadOnlySpan<byte>("hello"B))
    data.Position <- 0L
    use reader = new StreamReader(data, true)
    reader.ReadToEnd().Length

#if ESCAPE
let mutable saved: string = null
let save () =
    use scope = Temporary.Open()
    use file = File.OpenRead(Name)
    use reader = new StreamReader(file)
    saved <- reader.ReadLine()
#endif
#if RETAIN
let read ([<BorrowedMut>] outer: Stream) =
    use scope = Temporary.Open()
    use reader = new StreamReader(outer, true)
    reader.ReadLine() |> ignore
#endif

edit Name
if File.ReadAllText(Name) <> "0123--6789" then exit 1
let record = "one\n"B
addRecord Name record
if File.ReadAllText(Name) <> "0123--6789one\n" then exit 5
printLog Name
let word = Array.zeroCreate<byte> 5
let room = Array.zeroCreate<byte> 16
let expectedWord = "world"B
let expectedRoom = "sixteen bytes!!!"B
File.WriteAllText(Name, "one\r\n\n" + String('x', 5000))
if countLines Name <> 3 || inMemory () <> 5 then exit 2
let target = "copy.tmp"
copy Name target
if File.ReadAllText(target) <> File.ReadAllText(Name) then exit 8
let text = String('x', 5000) + "世界"
let fruit = [| "apple"; "pear" |]
writeLines target fruit
if File.ReadAllText(target) <> "apple\npear\n" then exit 11
writeLog target
addLine target
printLog target
if countLines target <> 3 || not (readBack ()) || not (roundTrip text) then exit 9
if firstByte Name <> 111 || firstByte "missing.tmp" <> -1 then exit 12
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do
    if firstByte Name <> 111 || firstByte "missing.tmp" <> -1 then exit 13
    if countLines Name <> 3 || inMemory () <> 5 then exit 3
    writeLines target fruit
    writeLog target
    addLine target
    copy Name target
    if not (readBack ()) || not (roundTrip text) then exit 10
    readWord word
    fill room
    for j in 0 .. 4 do
        if word.[j] <> expectedWord.[j] then exit 6
    for j in 0 .. 15 do
        if room.[j] <> expectedRoom.[j] then exit 7
for i in 1 .. 10 do
    edit Name
    addRecord Name record
    printLog Name
if GC.GetTotalAllocatedBytes() <> before then exit 4
File.Delete(target) |> ignore
File.Delete(Name) |> ignore
