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

// And one from a library that only the program knows how to find.
[<DllImport("renamed", EntryPoint = "abs")>]
extern int absolute(int value)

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
NativeResolver.Other <-
    DllImportResolver(fun name _ _ ->
        if name <> "renamed" then 0n
        elif System.OperatingSystem.IsWindows() then NativeLibrary.Load "ucrtbase.dll"
        elif System.OperatingSystem.IsMacOS() then NativeLibrary.Load "/usr/lib/libSystem.dylib"
        else NativeLibrary.Load "libc.so.6")
System.Console.WriteLine("own library " + string (absolute -7))
