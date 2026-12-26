module Program
open System
open System.Threading.Tasks

let isPrime n =
    let mutable d = 2
    while d <= n / d && n % d <> 0 do
        d <- d + 1
    d > n / d

let countPrimes limit =
    let mutable count = 0
    for n in 2 .. limit - 1 do
        if isPrime n then count <- count + 1
    count

// docs:primes
let primesBelow limit =
    use scope = Temporary.Open()
    let primes = Task.RunOnThread(fun () -> countPrimes limit)
    primes.Result
// docs:end

// docs:answer
let getAnswer () =
    use scope = Temporary.Open()
    let source = ThreadCompletionSource<int>()
    let worker = Task.RunOnThread(fun () -> source.SetResult(42))
    worker.Wait()
    source.Task.Result
// docs:end

#if REJECT
let mutable saved = 0
let mutable kept: Task<int> = null

let badKeep limit =
    use scope = Temporary.Open()
    let worker = Task.RunOnThread(fun () -> countPrimes limit)
    let answer = worker.Result
    kept <- worker
    answer

let badDrop limit =
    use scope = Temporary.Open()
    Task.RunOnThread(fun () -> countPrimes limit) |> ignore

let badSkip limit skip =
    use scope = Temporary.Open()
    let pending = Task.RunOnThread(fun () -> countPrimes limit)
    if skip then 0 else pending.Result

let badOther limit (other: Task<int>) =
    use scope = Temporary.Open()
    let worker = Task.RunOnThread(fun () -> countPrimes limit)
    let answer = other.Result
    worker.Result + answer

let badStore limit =
    use scope = Temporary.Open()
    let pending = Task.RunOnThread(fun () -> saved <- limit; limit)
    pending.Result

let badWorker () =
    use scope = Temporary.Open()
    let source = ThreadCompletionSource<int>()
    Task.RunOnThread(fun () -> source.SetResult(42)) |> ignore
    source.Task.Result

let badSource () =
    use scope = Temporary.Open()
    let source = ThreadCompletionSource<int>()
    Task.RunOnThread(fun () -> source.SetResult(42)).Wait()

let badPublish () =
    use scope = Temporary.Open()
    let source = ThreadCompletionSource<int>()
    Task.RunOnThread(fun () -> source.SetResult(42); saved <- 1).Wait()
    source.Task.Result
#endif

let repeat () =
    let mutable before = 0L
    for i = 0 to 100 do
        if primesBelow 1000 <> 168 || getAnswer () <> 42 then
            failwith "wrong result"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "heap grew"

[<EntryPoint>]
let main _ =
    if primesBelow 3_000_000 <> 216816 then failwith "wrong count"
    repeat ()
    Fiber.Spawn(0, Action<int>(fun _ -> repeat ())) |> ignore
    Fiber.Run()
    Console.WriteLine("threads passed")
    0
