// The F# examples of the docs page "Check that a method never allocates or
// waits" (docs/how-to/memory/check-a-method-never-allocates.md): functions
// marked [<NoAlloc>] or [<NoLock>] in a program for the host. Each line
// with the warns comment gets warning ZERO027, and no other line does.
module Program

open System
open System.Threading

let samples: int[] = Array.zeroCreate 64
let history = ResizeArray<int>()
let gate = obj ()
let mutable count = 0
let mutable total = 0

// docs:first
[<NoAlloc>]
let label (frame: int) = "frame " + string frame // warns
// docs:end

// docs:clean
[<NoAlloc>]
let average () =
    let mutable sum = 0
    for i in 0 .. count - 1 do
        sum <- sum + samples[i]
    if count = 0 then 0 else sum / count
// docs:end

// docs:through-a-helper
let snapshot () = Array.copy samples

[<NoAlloc>]
let largest () =
    let copy = snapshot () // warns
    let mutable best = 0
    for x in copy do
        if x > best then best <- x
    best
// docs:end

// docs:in-place
[<NoAlloc>]
let largestInPlace () =
    let mutable best = 0
    for x in samples do
        if x > best then best <- x
    best
// docs:end

// docs:allocates
[<NoAlloc>]
let keep (x: int) = history.Add x // warns

[<NoAlloc>]
let boxed (x: int) = box x // warns

[<NoAlloc>]
let text (x: int) = $"x = {x}" // warns

[<NoAlloc>]
let pair (x: int) = [ x; x ] // warns
// docs:end

// docs:lock
[<NoLock>]
let addLocked x = lock gate (fun () -> total <- total + x) // warns

[<NoAlloc; NoLock>]
let addAtomic (x: int) = Interlocked.Add(&total, x) |> ignore
// docs:end

[<EntryPoint>]
let main _ =
    samples[0] <- 3
    count <- 1
    keep 2
    addLocked 1
    addAtomic 2
    let sum =
        (label 1).Length + average () + largest () + largestInPlace ()
        + (text 1).Length + (pair 1).Length + (if isNull (boxed 1) then 0 else 1)
    if sum > 0 then 0 else 1
