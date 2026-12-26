module Program
open System
open System.IO

// docs:archive
let copyAndRename (folder: string) =
    use scope = Temporary.Open()
    let copy = folder + "/copy.txt"
    File.Copy(folder + "/notes.txt", copy, overwrite = true)
    File.Move(copy, folder + "/old.txt", overwrite = true)
// docs:end

// docs:delete
let removeOld (folder: string) =
    use scope = Temporary.Open()
    File.Delete(folder + "/old.txt")
// docs:end

// docs:info
let showInfo (path: string) =
    use scope = Temporary.Open()
    let info = FileInfo(path)
    if not info.Exists then -1L
    else
        Console.Write(info.Name)
        Console.Write(": ")
        Console.Write(info.Length)
        Console.WriteLine(" bytes")
        Console.WriteLine(info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"))
        info.Length
// docs:end

let checkCache (path: string) (copy: string) (moved: string) =
    use scope = Temporary.Open()
    File.Copy(path, copy)
    let info = FileInfo(copy)
    let length = info.Length
    let size = info.FullName.Length
    File.Move(copy, moved)
    let cached = info.Exists && not (File.Exists(copy)) && File.Exists(moved)
    info.Refresh()
    File.Delete(moved)
    length = 6L && size >= copy.Length && cached && not info.Exists

let checkFailure (path: string) =
    use scope = Temporary.Open()
    let copy = Catch.Run(Action(fun () -> File.Copy(path, "work/old.txt")))
    let move = Catch.Run(Action(fun () -> File.Move(path, "work/old.txt")))
    copy :? IOException && move :? IOException

#if REJECT
let mutable saved: obj = null

let badInfo (path: string) =
    use scope = Temporary.Open()
    FileInfo(path)

let badName (path: string) =
    use scope = Temporary.Open()
    FileInfo(path).Name

let badPath (path: string) =
    use scope = Temporary.Open()
    saved <- FileInfo(path).FullName

let badDate (path: string) =
    use scope = Temporary.Open()
    FileInfo(path).LastWriteTimeUtc.ToString("o")

let badMerge (outside: FileInfo) (path: string) local =
    use scope = Temporary.Open()
    let info = if local then FileInfo(path) else outside
    info.Length
#endif

[<EntryPoint>]
let main _ =
    let path = "work/notes.txt"
    let old = "work/old.txt"
    let copy = "work/copy.txt"
    Directory.CreateDirectory("work") |> ignore
    File.WriteAllText(path, "notes\n")
    File.WriteAllText(copy, "replace me")
    File.WriteAllText(old, "replace me")
    copyAndRename "work"
    if File.Exists(copy) || not (File.Exists(old)) ||
       File.ReadAllText(old) <> "notes\n" then exit 1
    let mutable before = 0L
    for i in 0 .. 100 do
        copyAndRename "work"
        if not (checkFailure path) then exit 2
        if showInfo path <> 6L || showInfo copy <> -1L then exit 3
        removeOld "work"
        removeOld "work"
        if not (checkCache path copy old) then exit 4
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 5
    if File.Exists(copy) || File.Exists(old) then 6 else 0
