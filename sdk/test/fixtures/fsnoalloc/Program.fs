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

// docs:frame
[<Struct>]
type Particle = { mutable X: int; Dx: int }

// The SDK checks this loop at build time.
[<NoAlloc>]
let step (particles: Span<Particle>) =
    for i in 0 .. particles.Length - 1 do
        particles[i].X <- particles[i].X + particles[i].Dx

// In a test, check a frame after warming up the list.
[<Safety "the list and its arena stay intact until step returns">]
let frame (arena: Arena) (particles: byref<ArenaList<Particle>>) =
    use _ = arena.AssertNoGrowth()
    step (particles.AsSpan())
// docs:end

[<NoAlloc; Safety "nothing is made in the scope">]
let opensScope (arena: Arena) =
    use _ = arena.OpenScope() // warns
    ()

[<NoAlloc; Safety "nothing is made in the scope">]
let opensObjectScope (arena: Arena) =
    use _ = arena.OpenObjectScope() // warns
    ()

[<Safety "the list is used only inside this function">]
let checkFrame () =
    let arena = Arena.Create()
    let mutable particles = ArenaList<Particle>.Create(arena)
    particles.Add { X = 1; Dx = 2 } |> ignore
    frame arena &particles
    total <- total + particles.Get(0).X
    opensScope arena
    opensObjectScope arena
    arena.Destroy()

[<NoAlloc>]
let later () =
    total <- total + 1
    snapshot () // warns

[<NoAlloc; HandlerSafe("The caller supplies a fixed callback", "Func.Invoke")>]
let accepted (f: Func<int>) = f.Invoke()

[<EntryPoint>]
let main _ =
    samples[0] <- 3
    count <- 1
    keep 2
    checkFrame ()
    addLocked 1
    addAtomic 2
    let sum =
        (label 1).Length + average () + largest () + largestInPlace ()
        + (text 1).Length + (pair 1).Length + (if isNull (boxed 1) then 0 else 1)
    if sum > 0 then 0 else 1
