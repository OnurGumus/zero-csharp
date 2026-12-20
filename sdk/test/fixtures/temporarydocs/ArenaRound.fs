module Program
open System
open System.Threading.Tasks

[<NoEscape>]
// docs:round
let countDistinct (arena: Arena) (input: byte[]) =
    use round = Temporary.Open(arena)
    let seen: bool[] = Array.zeroCreate 256
    let mutable count = 0
    for value in input do
        let index = int value
        if not seen.[index] then
            seen.[index] <- true
            count <- count + 1
    count
// docs:end

#if ARENA_LEAK
let mutable saved: int[] = [||]
let leak (arena: Arena) =
    use round = Temporary.Open(arena)
    saved <- Array.zeroCreate 2
#endif
#if ARENA_TASK
let start (arena: Arena) (work: Action) =
    use round = Temporary.Open(arena)
    Task.Run(work) |> ignore
#endif
#if ARENA_FIBER
let start (arena: Arena) (work: Action<int>) =
    use round = Temporary.Open(arena)
    Fiber.Spawn(1, work) |> ignore
#endif
#if ARENA_YIELD
let suspend (arena: Arena) =
    use round = Temporary.Open(arena)
    Fiber.Yield()
#endif

[<Safety "Both calls returned only numbers and closed their rounds.">]
let worker () =
    let arena = Arena.Create(4096un)
    let before = arena.Used
    let result = countDistinct arena [| 0uy; 255uy; 0uy; 42uy |]
    let restored = countDistinct arena [| 42uy; 42uy |] = 1 && arena.Used = before
#if ZERO_DOTNET
    let used = true
#else
    let used = arena.PeakUsed > before
#endif
    arena.Destroy()
    if restored && used then result else -1

[<EntryPoint>]
let main _ =
    let mutable fiber = 0
    Fiber.Spawn(0, fun _ -> fiber <- worker ()) |> ignore
    let pending = Task.Run(Func<int>(worker))
    Fiber.Run()
    if fiber = 3 && pending.Result = 3 then 0 else 1
