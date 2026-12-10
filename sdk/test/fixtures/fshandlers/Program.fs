// ZERO027 in F#: functions marked [<NoAlloc>] or [<NoLock>] that allocate
// or may wait for a lock. Each line that must warn says so; the rest must not.
module Program

open System
open System.Threading

let mutable ticks = 0
let gate = obj ()

// docs:marks
[<NoAlloc; NoLock>]
let counts () = Interlocked.Increment &ticks |> ignore

[<NoAlloc>]
let makesList () = [ ticks; ticks ] |> List.length // warns

[<NoAlloc>]
let prints () = Console.WriteLine(string ticks) // warns

[<NoLock>]
let locks () = lock gate (fun () -> ticks <- ticks + 1) // warns
// docs:end

[<EntryPoint>]
let main _ =
    counts ()
    locks ()
    makesList () + (prints (); 0)
