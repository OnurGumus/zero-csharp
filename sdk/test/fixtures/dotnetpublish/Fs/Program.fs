// As ../Cs, from F#: the same source with lib/'s types and with .NET's own.
// .NET's Console prints first: the code page has to be UTF-8 before lib/ loads.
open System.IO
open System.Threading.Tasks

printfn "caf\u00e9"
Directory.CreateDirectory "caf\u00e9.dir" |> ignore
File.WriteAllText("caf\u00e9.dir/one.txt", "one\ntwo\n")
printfn "%d characters" (File.ReadAllText("caf\u00e9.dir/one.txt").Length)
File.Delete "caf\u00e9.dir/one.txt"
Directory.Delete "caf\u00e9.dir"
let work =
    task {
        do! Task.Delay 5
        return 42
    }
printfn "task %d" work.Result
