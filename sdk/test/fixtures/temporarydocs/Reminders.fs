open System
open System.Threading
open System.Threading.Tasks

// docs:period
let countTicks () =
    task {
        use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10.0))
        let mutable ticks = 0
        let mutable running = true
        while running && ticks < 3 do
            let! tick = timer.WaitForNextTickAsync()
            if tick then ticks <- ticks + 1
            else running <- false
        return ticks
    }

[<Safety "The timer is disposed and the task finishes here">]
let runTimer (work: Arena) =
    use scope = work.OpenObjectScope()
    (countTicks ()).Result
// docs:end

// docs:change
[<Safety "All callbacks finish before we dispose the timer">]
let remind (work: Arena) (count: int) =
    use scope = work.OpenObjectScope()
    use timer =
        new Timer((fun _ -> Console.WriteLine("done")), null,
                  Timeout.Infinite, Timeout.Infinite)
    for i in 1 .. count do
        timer.Change(20, Timeout.Infinite) |> ignore
        Fiber.Run()
// docs:end

// docs:run
[<Safety "Both timers have stopped and their scopes have closed">]
let run () =
    let work = Arena.Create(16un * 1024un)
    try
        Console.WriteLine(runTimer work)
        remind work 3
    finally
        work.Destroy()

run ()
// docs:end
