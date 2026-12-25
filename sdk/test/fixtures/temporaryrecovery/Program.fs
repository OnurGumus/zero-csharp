module Program
open System
open System.IO
open System.Threading
open System.Threading.Tasks

// docs:show
type ReadStatus = Shown = 0 | Missing = 1 | Failed = 2

let showFile (path: string) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use file = File.OpenRead(path)
        use reader = new StreamReader(file)
        Console.WriteLine(reader.ReadToEnd())))
    match error with
    | null -> ReadStatus.Shown
    | :? FileNotFoundException -> ReadStatus.Missing
    | _ -> ReadStatus.Failed
// docs:end

// docs:parallel
let canOpen (path: string) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use file = File.OpenRead(path)
        ()))
    match error with null -> true | _ -> false

type FileChecks(paths: string[]) =
    let mutable failed = 0

    let check = Action<int>(fun i ->
        if not (canOpen paths[i]) then
            Interlocked.Increment(&failed) |> ignore)

    member _.CountFailures() =
        failed <- 0
        Parallel.For(0, paths.Length, check) |> ignore
        failed
// docs:end

// docs:backup
type BackupStatus = Copied = 0 | IoError = 1 | OtherError = 2

let backUp (name: string) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use source = File.OpenRead(name)
        use target = File.Create(name + ".bak")
        source.CopyTo(target)))
    match error with
    | null -> BackupStatus.Copied
    | :? IOException -> BackupStatus.IoError
    | _ -> BackupStatus.OtherError
// docs:end

// docs:slot
let backUpWithSlot (slots: SemaphoreSlim) name =
    slots.Wait()
    let status = backUp name
    slots.Release() |> ignore
    status
// docs:end

// docs:parse
let readCount (text: string) fallback =
    let mutable count = 0
    if Int32.TryParse(text, &count) then count else fallback
// docs:end

#if REJECT
let mutable saved: obj = null

let badFinally (name: string) skip =
    use scope = Temporary.Open()
    Catch.Run(Action(fun () ->
        use source = File.OpenRead(name)
        try
            if not skip then source.ReadByte() |> ignore
        finally
            saved <- source)) |> ignore

let badCatch (name: string) =
    use scope = Temporary.Open()
    Catch.Run(Action(fun () ->
        try File.OpenRead(name).Dispose()
        with :? IOException as e -> saved <- e)) |> ignore

let badReturn (name: string) =
    use scope = Temporary.Open()
    Catch.Run(Action(fun () ->
        use source = File.OpenRead(name)
        source.ReadByte() |> ignore))
#endif

[<EntryPoint>]
let main _ =
    File.WriteAllText("a.txt", "one")
    File.WriteAllText("c.txt", "three")
    File.WriteAllText("blocked.txt", "data")
    Directory.CreateDirectory("blocked.txt.bak") |> ignore
    use slots = new SemaphoreSlim(1, 1)
    // Count allocations on the calling thread before starting other workers.
    let paths = Array.zeroCreate<string> 1
    let checks = FileChecks(paths)
    let mutable before = 0L
    for i in 0 .. 100 do
        if backUpWithSlot slots "a.txt" <> BackupStatus.Copied then exit 1
        if backUpWithSlot slots "b.txt" <> BackupStatus.IoError then exit 2
        if backUpWithSlot slots "c.txt" <> BackupStatus.Copied then exit 3
        if backUpWithSlot slots null <> BackupStatus.OtherError then exit 6
        if backUpWithSlot slots "blocked.txt" = BackupStatus.Copied then exit 7
        if slots.CurrentCount <> 1 then exit 8
        if readCount "42" -1 <> 42 || readCount "forty" -1 <> -1 ||
           readCount "2147483648" -1 <> -1 then exit 9
        if showFile "a.txt" <> ReadStatus.Shown ||
           showFile "b.txt" <> ReadStatus.Missing ||
           showFile null <> ReadStatus.Failed then exit 10
        paths[0] <- if i % 2 = 0 then "a.txt" else "b.txt"
        if checks.CountFailures() <> i % 2 then exit 11
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 4
    let batch = Array.zeroCreate<string> 16
    let parallelChecks = FileChecks(batch)
    for missing = batch.Length downto 0 do
        for j in 0 .. batch.Length - 1 do
            batch[j] <- if j < missing then "b.txt" else "a.txt"
        if parallelChecks.CountFailures() <> missing then exit 12
    if File.ReadAllText("a.txt.bak") <> "one" ||
       File.ReadAllText("c.txt.bak") <> "three" ||
       File.Exists("b.txt.bak") then exit 5
    Directory.Delete("blocked.txt.bak")
    Console.WriteLine("recovery passed")
    0
