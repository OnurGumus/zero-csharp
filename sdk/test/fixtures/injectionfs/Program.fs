module Program

open System
open System.Threading.Tasks
open Microsoft.Extensions.DependencyInjection

type IClock =
    abstract Hour: int

type FixedClock() =
    interface IClock with
        member _.Hour = 9

type IDb =
    abstract Id: int

let mutable made = 0
let mutable closed = 0

type Db() =
    let id =
        made <- made + 1
        made

    interface IDb with
        member _.Id = id

    interface IDisposable with
        member _.Dispose() = closed <- closed + 1

type IOrders =
    abstract Describe: unit -> string

type Orders(db: IDb, clock: IClock) =
    interface IOrders with
        member _.Describe() = $"db {db.Id} at {clock.Hour}"

let mutable tenants = 0

type Tenant() =
    member val Name =
        tenants <- tenants + 1
        "tenant " + string tenants

type Held(list: string list, map: Map<int, string>) =
    inherit Exception("held")
    member _.List = list
    member _.Map = map

type IPlugin =
    abstract Name: string

type Plugin(clock: IClock) =
    interface IPlugin with
        member _.Name = $"plugin at {clock.Hour}"

type Host(plugins: IPlugin seq) =
    member _.Count = Seq.length plugins

// Closes the scope with an object scope of its own open.
[<Safety "nothing made in the round is kept">]
let closeInRound (work: Arena) (scope: ServiceScope) =
    use _ = work.OpenObjectScope()
    scope.Dispose()

[<Safety "only its own strings">]
let overwrite (work: Arena) =
    use _ = work.OpenObjectScope()
    let mutable length = 0

    for i in 1..40 do
        length <- length + (string i + " overwritten").Length

    length

let check what ok =
    if not ok then
        failwith what

// Only the service is live in the handler. Its scope has no use binding.
let caught (provider: ServiceProvider) =
    let mutable db = Unchecked.defaultof<IDb>
    let before = closed
    try
        let scope = provider.CreateScope()
        db <- scope.ServiceProvider.GetRequiredService<IDb>()
        invalidOp "failed"
    with :? InvalidOperationException ->
        check "service in handler" (closed = before && db.Id = made)

[<EntryPoint>]
let main _ =
    let services = ServiceCollection()

    services
        .AddSingleton<IClock, FixedClock>()
        .AddScoped<IDb, Db>()
        .AddScoped<IOrders, Orders>()
        .AddTransient<IPlugin, Plugin>()
        .AddSingleton<IPlugin>(fun s -> Plugin(s.GetRequiredService<IClock>()) :> IPlugin)
        .AddScoped<Host>()
        .AddScoped<Tenant>()
    |> ignore

    use provider = services.BuildServiceProvider()

    let serve () =
        use scope = provider.CreateScope()
        let orders = scope.ServiceProvider.GetRequiredService<IOrders>()
        printfn "%s" (orders.Describe())
        check "one per scope" (obj.ReferenceEquals(orders, scope.ServiceProvider.GetRequiredService<IOrders>()))
        check "plugins" (scope.ServiceProvider.GetRequiredService<Host>().Count = 2)

    serve ()
    serve ()
    check "a db for each scope" (made = 2)
    check "closed with it" (closed = 2)

    // An exception with a scope's text leaves the scope before its memory goes.
    let tenant (scope: ServiceScope) = scope.ServiceProvider.GetRequiredService<Tenant>().Name

    let fails =
        [| fun () ->
               task {
                   use scope = provider.CreateScope()
                   return invalidOp (tenant scope)
               }
           fun () ->
               task {
                   use scope = provider.CreateScope()
                   do! Task.Delay 1
                   return invalidOp (tenant scope)
               }
           fun () ->
               async {
                   use scope = provider.CreateScope()
                   return invalidOp (tenant scope)
               }
               |> Async.StartAsTask
           fun () ->
               async {
                   use scope = provider.CreateScope()
                   use inner = provider.CreateScope()
                   do! Async.Sleep 1
                   return invalidOp (tenant inner)
               }
               |> Async.StartAsTask |]

    // The caller fails while a computation waits, which goes on using its scope.
    let waits =
        [| fun () ->
               task {
                   use scope = provider.CreateScope()
                   let mine = scope.ServiceProvider.GetRequiredService<Tenant>()
                   let before = String.Concat(mine.Name, "")
                   do! Task.Delay 5
                   return mine.Name = before && scope.ServiceProvider.GetRequiredService<Host>().Count = 2
               }
           fun () ->
               async {
                   use scope = provider.CreateScope()
                   let mine = scope.ServiceProvider.GetRequiredService<Tenant>()
                   let before = String.Concat(mine.Name, "")
                   try
                       do! Async.Sleep 5
                       invalidOp "handled inside"
                   with _ -> ()
                   return mine.Name = before && scope.ServiceProvider.GetRequiredService<Host>().Count = 2
               }
               |> Async.StartAsTask |]

    for start in waits do
        let waiting = ref Unchecked.defaultof<Task<bool>>
        let error = Catch.Run(fun () ->
            waiting.Value <- start ()
            invalidOp "the caller")
        check "the caller failed" (not (isNull error) && error.Message = "the caller")
        for _ in 1..3 do
            use next = provider.CreateScope()
            check "another tenant" (tenant next <> "")
        check "the computation kept its scope" (waiting.Value.GetAwaiter().GetResult())

    // A file opened without `use` before a wait is still closed when the
    // Catch.RunAsync around the computation fails.
    let path = "injectionfs-kept.txt"
    let opened = ref Unchecked.defaultof<IO.FileStream>
    let error =
        Catch.RunAsync(fun () ->
            task {
                use scope = provider.CreateScope()
                opened.Value <- new IO.FileStream(path, IO.FileMode.Create)
                let before = String.Concat(tenant scope, "")
                do! Task.Delay 1
                if tenant scope = before then invalidOp "after the wait"
            } :> Task).GetAwaiter().GetResult()
    check "the task failed" (not (isNull error) && error.Message = "after the wait")
    check "its file is closed" (not opened.Value.CanWrite)

    // An F# list and map are followed to their end.
    let keeps (scope: ServiceScope) = Held([ for _ in 1..6 -> tenant scope ], Map [ for i in 1..6 -> i, tenant scope ])
    for _ in 1..2 do
        let expected = ref ""
        let error = Catch.Run(fun () ->
            use scope = provider.CreateScope()
            expected.Value <- String.Concat(tenant scope, "!")
            raise (keeps scope))
        for _ in 1..3 do
            use next = provider.CreateScope()
            check "yet another tenant" (tenant next <> "")
        match error with
        | :? Held as held ->
            check "list" (held.List |> List.forall (fun name -> name + "!" = expected.Value))
            check "map" (held.Map |> Map.forall (fun _ name -> name + "!" = expected.Value))
        | _ -> check "held" false

    // Closed by a cleanup that uses an arena of its own.
    let work = Arena.Create()

    let late () =
        task {
            let scope = provider.CreateScope()

            try
                do! Task.Delay 1
                return invalidOp (tenant scope)
            finally
                closeInRound work scope
                check "the next round" (overwrite work > 0)
        }

    for start in Array.append fails [| late |] do
        let mutable text = ""

        (task {
            try
                let! (_: int) = start ()
                ()
            with e ->
                // The next scope gets the same memory.
                use next = provider.CreateScope()
                let name = tenant next
                text <- e.Message + ", then " + name
         })
            .Wait()

        printfn "%s" text
        check "the exception's text" (text = $"tenant {tenants - 1}, then tenant {tenants}")

    caught provider
    printfn "injection passed"
    0
