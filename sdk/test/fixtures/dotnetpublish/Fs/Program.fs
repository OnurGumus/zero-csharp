// As ../Cs, from F#: the same source with lib/'s types and with .NET's own.
// .NET's Console prints first: the code page has to be UTF-8 before lib/ loads.
// (No printfn with a %d: F#'s needs reflection that NativeAOT doesn't have.)
open System.IO
open System.Runtime.InteropServices
open System.Threading.Tasks

// An import of the program's own, by a name only glibc has: elsewhere it is
// the helper library's.
[<DllImport("libc")>]
extern nativeint __errno_location()

printfn "caf\u00e9"
Directory.CreateDirectory "caf\u00e9.dir" |> ignore
File.WriteAllText("caf\u00e9.dir/one.txt", "one\ntwo\n")
System.Console.WriteLine(string (File.ReadAllText("caf\u00e9.dir/one.txt").Length) + " characters")
File.Delete "caf\u00e9.dir/one.txt"
Directory.Delete "caf\u00e9.dir"
let work =
    task {
        do! Task.Delay 5
        return 42
    }
System.Console.WriteLine("task " + string work.Result)
System.Console.WriteLine("own import " + (if __errno_location () <> 0n then "true" else "false"))
