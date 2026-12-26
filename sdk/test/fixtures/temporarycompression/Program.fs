module Program

open System
open System.IO
open System.IO.Compression

// docs:pack
let pack (source: string) (target: string) =
    use scope = Temporary.Open()
    use input = File.OpenRead(source)
    use output = File.Create(target)
    use gzip = new GZipStream(output, CompressionMode.Compress)
    input.CopyTo(gzip)
// docs:end

// docs:unpack
let unpack (source: string) (target: string) =
    use scope = Temporary.Open()
    use input = File.OpenRead(source)
    use gzip = new GZipStream(input, CompressionMode.Decompress)
    use output = File.Create(target)
    gzip.CopyTo(output)
// docs:end

// docs:memory
let packedLength (data: byte[]) =
    use scope = Temporary.Open()
    use packed = new MemoryStream()
    do
        use gzip = new GZipStream(packed, CompressionMode.Compress, true)
        gzip.Write(data, 0, data.Length)
    packed.Length
// docs:end

// docs:limit
let tryUnpack (path: string) (room: byte[]) =
    use scope = Temporary.Open()
    use input = File.OpenRead(path)
    use gzip = new GZipStream(input, CompressionMode.Decompress)
    let count = gzip.ReadAtLeast(Span<byte>(room), room.Length, false)
    if count = room.Length then -1 else count
// docs:end

// docs:zip
let makeZip (path: string) =
    use scope = Temporary.Open()
    use zip = ZipFile.Open(path, ZipArchiveMode.Create)
    zip.CreateEntryFromFile("b.txt", "old/b.txt") |> ignore
    use writer = new StreamWriter(zip.CreateEntry("c.txt").Open())
    writer.Write("made in memory\n")
// docs:end

// docs:list
let listZip (path: string) =
    use scope = Temporary.Open()
    use zip = ZipFile.OpenRead(path)
    let entries = zip.Entries
    for i in 0 .. entries.Count - 1 do
        let entry = entries[i]
        Console.Write(entry.FullName)
        Console.Write(": ")
        Console.Write(entry.Length)
        Console.WriteLine(" bytes")
// docs:end

// docs:extract
let extract (path: string) (name: string) (target: string) =
    use scope = Temporary.Open()
    use zip = ZipFile.OpenRead(path)
    let entry = zip.GetEntry(name)
    match entry with
    | null -> false
    | _ ->
        entry.ExtractToFile(target)
        true
// docs:end

let otherFormats (data: byte[]) (room: byte[]) =
    use scope = Temporary.Open()
    use buffer = new MemoryStream()
    do
        use z = new ZLibStream(buffer, CompressionLevel.Fastest, true)
        z.Write(data, 0, data.Length)
    buffer.Position <- 0L
    use input = new ZLibStream(buffer, CompressionMode.Decompress)
    use raw = new MemoryStream()
    do
        use deflate = new DeflateStream(raw, CompressionMode.Compress, true)
        input.CopyTo(deflate)
    raw.Position <- 0L
    use reader = new DeflateStream(raw, CompressionMode.Decompress)
    reader.ReadAtLeast(Span<byte>(room), room.Length, false)

#if REJECT
let mutable saved: obj = null

let badSave () =
    use scope = Temporary.Open()
    use stream = new MemoryStream()
    saved <- new GZipStream(stream, CompressionMode.Compress)

let badOuter (stream: Stream) =
    use scope = Temporary.Open()
    use gzip = new GZipStream(stream, CompressionMode.Compress)
    ()

let badCopy (stream: Stream) =
    use scope = Temporary.Open()
    use gzip = new GZipStream(new MemoryStream(), CompressionMode.Decompress)
    gzip.CopyTo(stream)

let badArchive (zip: ZipArchive) =
    use scope = Temporary.Open()
    zip.CreateEntry("item") |> ignore

let badEntry (entry: ZipArchiveEntry) =
    use scope = Temporary.Open()
    entry.ExtractToFile("copy")

let badName () =
    use scope = Temporary.Open()
    use zip = ZipFile.OpenRead("notes.zip")
    zip.Entries[0].FullName

let badList () =
    use scope = Temporary.Open()
    use zip = ZipFile.OpenRead("notes.zip")
    saved <- zip.Entries

let badMixed (other: ZipArchiveEntry) first =
    use scope = Temporary.Open()
    use zip = ZipFile.OpenRead("notes.zip")
    let entry = if first then zip.Entries[0] else other
    entry.Open() |> ignore

let badResult () =
    use scope = Temporary.Open()
    use gzip = new GZipStream(File.OpenRead("log.txt.gz"), CompressionMode.Decompress)
    let room: byte[] = Array.zeroCreate 16
    gzip.ReadAtLeast(Span<byte>(room), 16, false) |> ignore
    room
#endif

[<EntryPoint>]
let main _ =
    do
        use log = new StreamWriter(File.Create("log.txt"), NewLine = "\n")
        for _ in 1 .. 1000 do
            log.WriteLine("A line that is repeated many times.")
    let data = File.ReadAllBytes("log.txt")
    if data.Length <> 36000 then exit 1
    let room: byte[] = Array.zeroCreate 36001
    let small: byte[] = Array.zeroCreate 36000
    File.WriteAllText("empty", "")
    pack "empty" "empty.gz"
    if tryUnpack "empty.gz" (Array.zeroCreate 1) <> 0 then exit 2
    if otherFormats data room <> data.Length then exit 3
    for i in 0 .. data.Length - 1 do
        if data[i] <> room[i] then exit 3
    let mutable before = 0L
    for i in 0 .. 100 do
        pack "log.txt" "log.txt.gz"
        unpack "log.txt.gz" "back.txt"
        if packedLength data <> 516L then exit 4
        if tryUnpack "log.txt.gz" small <> -1 then exit 5
        room[0] <- 0uy
        if tryUnpack "log.txt.gz" room <> data.Length || room[0] <> 65uy then exit 6
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then exit 7
    let back = File.ReadAllBytes("back.txt")
    if back.Length <> data.Length || FileInfo("log.txt.gz").Length <> 516L then exit 8
    for i in 0 .. data.Length - 1 do
        if data[i] <> room[i] || data[i] <> back[i] then exit 8
    File.WriteAllText("b.txt", "second")
    let paths = [| "one.zip"; "two.zip"; "three.zip" |]
    let copies = [| "a1.txt"; "a2.txt"; "a3.txt" |]
    for i in 0 .. paths.Length - 1 do
        makeZip paths[i]
        listZip paths[i]
        if extract paths[i] "missing" copies[i] ||
           not (extract paths[i] "old/b.txt" copies[i]) then exit 9
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then exit 10
    for file in copies do
        if File.ReadAllText(file) <> "second" then exit 11
    0
