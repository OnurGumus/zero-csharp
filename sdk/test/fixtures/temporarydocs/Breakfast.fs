// docs:meal
open System

let cook (name: string) (milliseconds: int) =
    use scope = Temporary.Open()
    let label = name + " for table 4"
    Console.WriteLine(label + " started")
    Fiber.Sleep(int64 milliseconds)
    Console.WriteLine(label + " ready")

let tea = Action<int>(cook "tea")
let toast = Action<int>(cook "toast")

let meal () =
    Fiber.Spawn(30, tea) |> ignore
    Fiber.Spawn(10, toast) |> ignore
    Console.WriteLine("both created")
    Fiber.Run()
    Console.WriteLine("all done")

meal ()
// docs:end

// docs:stack
let makeTea () =
    Fiber.Spawn(30, tea, stackSize = 32 * 1024) |> ignore
    Fiber.Run()
// docs:end

// docs:watchdog
let busy (milliseconds: int) =
    let until = Clock.Monotonic + int64 milliseconds * 1_000_000L
    while Clock.Monotonic < until do ()

let testWatchdog () =
    Fiber.WatchdogMilliseconds <- 50
    Fiber.Spawn(200, busy) |> ignore
    Fiber.Spawn(10, fun ms -> Fiber.Sleep(int64 ms)) |> ignore
    Fiber.Run()
// docs:end

// docs:scratch
let checkBuffer =
    ScratchActionIn<int>(fun scratch id ->
        let numbers = scratch.AllocSpan<int>(256)
        numbers.Fill(id)
        Fiber.Yield()
        let mutable intact = true
        for value in numbers do
            if value <> id then intact <- false
        if intact then Console.WriteLine(id)
        else Console.WriteLine("buffer changed"))

let worker = Action<int>(fun id -> Arena.Scratch(id, checkBuffer))

let checkBuffers () =
    for id in 1 .. 2 do
        Fiber.Spawn(id, worker) |> ignore
    Fiber.Run()
// docs:end

makeTea ()
checkBuffers ()
let args = Environment.GetCommandLineArgs()
if args.Length > 1 && args.[1] = "watchdog" then testWatchdog ()
