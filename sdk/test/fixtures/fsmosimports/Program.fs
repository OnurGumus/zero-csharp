module Program

open System.Runtime.InteropServices

[<DllImport("libc", EntryPoint = "zn_count")>]
extern unativeint count(byte* data, int length, nativeint state)

[<EntryPoint>]
let main _ = 0
