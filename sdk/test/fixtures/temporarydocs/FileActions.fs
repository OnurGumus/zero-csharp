open System
open System.IO

// docs:settings
let showSettings (path: string) =
    use scope = Temporary.Open()
    try
        use file = File.OpenRead(path)
        use reader = new StreamReader(file)
        Console.WriteLine(reader.ReadToEnd())
    with :? FileNotFoundException ->
        Console.WriteLine("volume=5")
// docs:end

// docs:save
let saveSettings (path: string) (settings: string) =
    File.TryWriteAllText(path, settings)
// docs:end

// docs:log
let log (path: string) (message: string) =
    File.TryAppendAllText(path, message)
    && File.TryAppendAllText(path, "\n")
// docs:end

// docs:reason
let reportCopy (path: string) (copy: string) =
    match File.Copy(path.AsSpan(), copy) with
    | FileError.None -> Console.WriteLine("copied")
    | FileError.NotFound -> Console.WriteLine("no such file or folder")
    | _ -> Console.WriteLine("not copied")
// docs:end

// docs:backup
let backup (path: string) (copy: string) =
    let mutable status = FileStatus()
    if File.GetInfo(path, &status) <> FileError.None then
        -1L
    else
        match File.Copy(path.AsSpan(), copy, overwrite = true) with
        | FileError.None -> status.Length
        | _ -> -1L
// docs:end

let checkLog (path: string) =
    use scope = Temporary.Open()
    use file = File.OpenRead(path)
    use reader = new StreamReader(file)
    let mutable last = null
    let mutable line = reader.ReadLine()
    while not (isNull line) do
        last <- line
        line <- reader.ReadLine()
    last = "three"

showSettings "missing.txt"
if not (saveSettings "settings.txt" "volume=7") then failwith "save failed"
showSettings "settings.txt"
if not (log "log.txt" "three" && checkLog "log.txt") then
    failwith "log failed"
Directory.CreateDirectory("work") |> ignore
if not (File.TryWriteAllText("work/notes.txt", "notes\n")) then failwith "notes"
reportCopy "work/notes.txt" "backup/notes.txt"
Console.WriteLine(backup "work/notes.txt" "work/notes.bak")
Console.WriteLine(backup "work/missing.txt" "work/missing.bak")
