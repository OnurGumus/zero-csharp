module Program
open System
open System.Net.Http
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open ZeroScript

// docs:lookup
let price (client: HttpClient) (url: string) (id: int) =
    if id <= 0 then -1
    else
        use scope = Temporary.Open()
        use request =
            new HttpRequestMessage(HttpMethod.Get, url + id.ToString())
        match client.TrySend(request) with
        | true, reply, _ when reply.IsSuccessStatusCode ->
            let text = reply.Content.ReadAsString()
            let mutable cents = 0
            if Int32.TryParse(text, &cents) && cents >= 0 then cents else -1
        | _ -> -1
// docs:end

// docs:bind
let prepare (client: HttpClient) (url: string) =
    let host = ScriptHost()
    let api = host.Bind("api", client)
    if not (api.TryAdd("price", 1u, 10, fun http id -> price http url id)) then
        failwith "Could not register price"
    let vm = ScriptEngine(host)
    if vm.Compile("return api.price(input);".AsSpan())
       <> ScriptStatus.Ready then
        failwith "Invalid rule"
    vm

let quote (vm: ScriptEngine) (item: int) =
    if vm.Start(item, fuel = 12, permissions = 1u) = ScriptStatus.Running
       && vm.Run() = ScriptStatus.Completed then vm.Value
    else -1
// docs:end

// docs:async-price
let readPrices = 1u

let lookup (id: int) (token: CancellationToken) = task {
    if id < 0 || id > Int32.MaxValue / 2 then return -1
    else
        do! Task.Delay(10, token)
        return id * 2
}

let preparePrices (lookup: int -> CancellationToken -> Task<int>) =
    let host = ScriptHost()
    let call = Func<int, CancellationToken, Task<int>>(lookup)
    if not (host.TryAddAsync("price", readPrices, 5, call)) then
        failwith "Could not register price"
    let vm = ScriptEngine(host)
    if vm.Compile("return await price(input);".AsSpan())
       <> ScriptStatus.Ready then
        failwith "Invalid rule"
    vm

let quoteAsync (vm: ScriptEngine) (item: int) = task {
    if vm.Start(item, fuel = 7, permissions = readPrices)
       <> ScriptStatus.Running then return -1
    else
        let! status = vm.RunAsync(timeoutMilliseconds = 1000,
                                  maxAsyncCalls = 1)
        return if status = ScriptStatus.Completed then vm.Value else -1
}
// docs:end

// docs:joined-price
let loadPrice (id: int) = task {
    if id < 0 || id > Int32.MaxValue - id then return -1
    else
        do! Temporary.Delay(10)
        return id * 2
}

let prepareJoined (prices: Temporary.AsyncHandler) =
    let host = ScriptHost()
    let call = Func<int, int>(fun id -> prices.RunAsync(id).Result)
    if not (host.TryAdd("price", readPrices, 5, call)) then
        failwith "Could not register price"
    let vm = ScriptEngine(host)
    if vm.Compile("return price(input);".AsSpan())
       <> ScriptStatus.Ready then
        failwith "Invalid rule"
    vm

let joinedQuote (vm: ScriptEngine) (item: int) =
    if vm.Start(item, fuel = 7, permissions = readPrices)
       = ScriptStatus.Running && vm.Run() = ScriptStatus.Completed then
        vm.Value
    else -1
// docs:end

// docs:timed-price
let timedLookup (prices: Temporary.AsyncHandler) =
    let busy = Task.FromResult(-1)
    let mutable pending = busy
    fun id token ->
        if not pending.IsCompleted then busy
        else
            pending <- prices.RunAsync(id, token).AsTask()
            pending
// docs:end

let checkJoined () =
    let prices = Temporary.AsyncHandler(fun id -> loadPrice id)
    let vm = prepareJoined prices
    vm.Start(21, fuel = 7, permissions = 0u) |> ignore
    if vm.Run() <> ScriptStatus.PermissionDenied then
        failwith "missing permission check"
    vm.Start(21, fuel = 5, permissions = readPrices) |> ignore
    if vm.Run() <> ScriptStatus.FuelExhausted || prices.Completed <> 0L then
        failwith "missing fuel check"
    if joinedQuote vm -1 <> -1 || joinedQuote vm (Int32.MaxValue / 2 + 1) <> -1 ||
       joinedQuote vm (Int32.MaxValue / 2) <> Int32.MaxValue - 1 then
        failwith "joined price bounds"
    let completed = prices.Completed
    let before = GC.GetTotalAllocatedBytes()
    for i = 1 to 100 do
        if joinedQuote vm i <> i * 2 then failwith "joined price"
    if prices.Completed <> completed + 100L || prices.Outstanding <> 0 ||
       prices.LiveCapacity <> 0un || GC.GetTotalAllocatedBytes() <> before then
        failwith "joined price storage"

let gate = TaskCompletionSource<int>()

let gatedPrice (id: int) = task {
    let items = System.Collections.Generic.List<int>()
    items.Add(id)
    let! extra = gate.Task
    return items[0] + extra
}

let checkTimed () =
    let fastPrices = Temporary.AsyncHandler(fun id -> loadPrice id)
    let fast = preparePrices (timedLookup fastPrices)
    if (quoteAsync fast 21).Result <> 42 || (quoteAsync fast 22).Result <> 44 then
        failwith "timed price"

    let prices = Temporary.AsyncHandler(fun id -> gatedPrice id)
    let lookup = timedLookup prices
    let mutable last : Task<int> = null
    let vm = preparePrices (fun id token ->
        last <- lookup id token
        last)
    vm.Start(21, fuel = 7, permissions = readPrices) |> ignore
    if vm.RunAsync(timeoutMilliseconds = 50, maxAsyncCalls = 1).Result
       <> ScriptStatus.TimedOut || prices.Outstanding <> 1 ||
       prices.LiveCapacity = 0un || prices.Completed <> 0L then
        failwith "pending price lost"
    let firstPending = last
    if isNull firstPending || firstPending.IsCompleted then
        failwith "lookup ended before gate release"
    if (quoteAsync vm 22).Result <> -1 || vm.Status <> ScriptStatus.Completed ||
       prices.Outstanding <> 1 then
        failwith "busy price"
    gate.SetResult(10)
    Fiber.Run()
    if not firstPending.IsCanceled then
        failwith "timed-out lookup was not canceled"
    if prices.Completed <> 1L || prices.Outstanding <> 0 ||
       prices.LiveCapacity <> 0un || vm.Value <> -1 then
        failwith "late price"
    if (quoteAsync vm 32).Result <> 42 || prices.Completed <> 2L then
        failwith "reuse after timeout"

let checkAsync () = task {
    let start = GC.GetTotalAllocatedBytes()
    let vm = preparePrices lookup
    let setup = GC.GetTotalAllocatedBytes() - start
    let! price = quoteAsync vm 21
    let! negative = quoteAsync vm -1
    let! last = quoteAsync vm (Int32.MaxValue / 2)
    let! over = quoteAsync vm (Int32.MaxValue / 2 + 1)
    if price <> 42 || negative <> -1 || last <> Int32.MaxValue - 1 || over <> -1 then
        failwith "price bounds"
    let before = GC.GetTotalAllocatedBytes()
    for i = 1 to 20 do
        let! value = quoteAsync vm i
        if value <> 2 * i then failwith "stale price"
    let perQuote = (GC.GetTotalAllocatedBytes() - before) / 20L
    if perQuote >= setup then failwith "price setup repeated"
    Console.WriteLine("Setup " + string setup + " bytes, average " +
                      string perQuote + " bytes per quote")

    let first = TaskCompletionSource<int>()
    let second = TaskCompletionSource<int>()
    let mutable calls = 0
    let delayed = preparePrices (fun _ _ ->
        calls <- calls + 1
        if calls = 1 then first.Task else second.Task)
    if delayed.Start(1, fuel = 7, permissions = readPrices)
       <> ScriptStatus.Running then failwith "failed to start"
    let! status = delayed.RunAsync(timeoutMilliseconds = 50)
    if status <> ScriptStatus.TimedOut || calls <> 1 || first.Task.IsCompleted then
        failwith "expected pending lookup"
    let next = quoteAsync delayed 2
    if calls <> 2 then failwith "failed to restart"
    first.SetResult(11)
    do! Task.Yield()
    if next.IsCompleted then failwith "late result reached next run"
    second.SetResult(22)
    let! result = next
    if result <> 22 then failwith "wrong result after timeout"
}

#if REJECT
let mutable saved = 0

let badOutput (text: string) =
    use scope = Temporary.Open()
    Int32.TryParse(text, &saved)

let badText (digits: string) =
    use scope = Temporary.Open()
    let text = "1" + digits
    let mutable cents = 0
    if Int32.TryParse(text, &cents) then text else null

let badAsync (vm: ScriptEngine) =
    use scope = Temporary.Open()
    vm.RunAsync() |> ignore
#endif

[<EntryPoint>]
let main _ =
    use app = WebApplication.Create()
    app.MapGet("/price/21", fun () -> "42") |> ignore
    app.MapGet("/price/22", fun () -> "sold out") |> ignore
    app.MapGet("/price/23", fun () -> "-5") |> ignore
    app.MapGet("/price/24", fun () -> "2147483648") |> ignore
    app.MapGet("/price/25", fun () -> "0") |> ignore
    let server = app.RunAsync(0)
    let url = "http://127.0.0.1:" + string app.Port + "/price/"
    use client = new HttpClient(Timeout = TimeSpan.FromSeconds(2.0),
                                MaxResponseContentBufferSize = 32L)
    let vm = prepare client url
    if vm.Start(21) <> ScriptStatus.PermissionDenied then
        failwith "missing permission check"
    let mutable before = 0L
    for i = 0 to 100 do
        if quote vm 21 <> 42 || quote vm 22 <> -1 ||
           quote vm 23 <> -1 || quote vm 24 <> -1 ||
           quote vm 25 <> 0 || quote vm 26 <> -1 || quote vm 0 <> -1 then
            failwith "wrong price"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "heap grew"
    app.Stop()
    server.Wait()
    checkJoined ()
    checkTimed ()
    (checkAsync ()).Wait()
    Console.WriteLine("prices passed")
    0
