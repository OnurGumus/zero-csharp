open System
open System.IO

// docs:paths
[<Safety "All three strings are printed or used here">]
let showPaths (work: Arena) (folder: string) (name: string) =
    use scope = work.OpenObjectScope()
    let path = Path.Combine(folder, name)
    let clean = Path.Normalize(path)
    Console.WriteLine(clean)
    Console.WriteLine(Path.ChangeExtension(clean, ".bak"))
// docs:end

// docs:parts
let printParts (path: ReadOnlySpan<char>) =
    Console.Out.WriteLine(Path.GetFileName(path))
    Console.Out.WriteLine(Path.GetFileNameWithoutExtension(path))
    Console.Out.WriteLine(Path.GetExtension(path))
    Console.Out.WriteLine(Path.GetDirectoryName(path))
// docs:end

// docs:create
[<Safety "The DirectoryInfo and its name stay in the scope">]
let makeFolder (work: Arena) (path: string) =
    use scope = work.OpenObjectScope()
    let folder = Directory.CreateDirectory(path)
    Console.WriteLine(folder.Name)
// docs:end

// docs:list
[<Safety "Only the count leaves the scope">]
let listFiles (work: Arena) (path: string) =
    use scope = work.OpenObjectScope()
    let files = Directory.GetFiles(path)
    for file in files do
        Console.WriteLine(Path.GetFileName(file))
    files.Length
// docs:end

// docs:enumerate
let countFiles (path: string) =
    let mutable count = 0
    let mutable entries = Directory.Enumerate(path)
    try
        while entries.MoveNext() do
            if entries.Current.IsFile then count <- count + 1
        if entries.Error = FileError.None then count else -1
    finally
        entries.Dispose()
// docs:end

// docs:delete
let removeEmpty (path: string) =
    Directory.Delete(path.AsSpan())
// docs:end

// docs:run
[<Safety "All calls using the arena finish before it is destroyed">]
let run () =
    let work = Arena.Create(4096un)
    try
        showPaths work "logs/./old/.." "today.txt"
        printParts ("logs/today.txt".AsSpan())
        makeFolder work "logs/2026"
        Console.WriteLine(listFiles work "logs/2026")
    finally
        work.Destroy()

run ()
// docs:end

if countFiles "logs/2026" <> 0 || countFiles "missing" <> -1 then
    failwith "count"
if removeEmpty "logs" <> FileError.NotEmpty then failwith "not empty"
