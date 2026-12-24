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
let edit () =
    use scope = Temporary.Open()
    use file = new FileStream(Name, FileMode.Create)
    file.Write(ReadOnlySpan<byte>("0123456789"B))
    file.Position <- 4L
    file.Write(ReadOnlySpan<byte>("--"B))
    file.Seek(0L, SeekOrigin.Begin) |> ignore
    let start = Array.zeroCreate<byte> 6
    file.ReadExactly(Span<byte>(start))
// docs:end

// docs:append
let addRecord (record: byte[]) =
    use scope = Temporary.Open()
    use file = new FileStream(Name, FileMode.Append)
    file.Write(ReadOnlySpan<byte>(record))
// docs:end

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

edit ()
if File.ReadAllText(Name) <> "0123--6789" then exit 1
let record = "one\n"B
addRecord record
if File.ReadAllText(Name) <> "0123--6789one\n" then exit 5
printLog Name
let word = Array.zeroCreate<byte> 5
let room = Array.zeroCreate<byte> 16
let expectedWord = "world"B
let expectedRoom = "sixteen bytes!!!"B
File.WriteAllText(Name, "one\r\n\n" + String('x', 5000))
if countLines Name <> 3 || inMemory () <> 5 then exit 2
let before = GC.GetTotalAllocatedBytes()
for i in 1 .. 10 do
    if countLines Name <> 3 || inMemory () <> 5 then exit 3
    readWord word
    fill room
    for j in 0 .. 4 do
        if word.[j] <> expectedWord.[j] then exit 6
    for j in 0 .. 15 do
        if room.[j] <> expectedRoom.[j] then exit 7
for i in 1 .. 10 do
    edit ()
    addRecord record
    printLog Name
if GC.GetTotalAllocatedBytes() <> before then exit 4
File.Delete(Name) |> ignore
