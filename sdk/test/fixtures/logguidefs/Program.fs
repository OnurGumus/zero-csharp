open System.Collections.Generic
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Logging

// docs:class
type Orders(log: ILogger<Orders>) =
    member _.Send(id: int, customer: string) =
        log.LogInformation("Order {Id} sent to {Customer}", id, customer)
        log.LogDebug "The cart was checked"
// docs:end

// docs:setup
let shop () =
    let services = ServiceCollection()
    services.AddLogging(fun logging -> logging.AddConsole() |> ignore)
    |> ignore
    services.AddScoped<Orders>() |> ignore

    use provider = services.BuildServiceProvider()
    use scope = provider.CreateScope()
    scope.ServiceProvider.GetRequiredService<Orders>().Send(42, "Alice")
// docs:end

// docs:factory
let start () =
    use factory =
        LoggerFactory.Create(fun logging -> logging.AddConsole() |> ignore)
    let startup = factory.CreateLogger "Startup"
    startup.LogInformation("Listening on port {Port}", 8080)
// docs:end

// docs:json
let json () =
    use factory =
        LoggerFactory.Create(fun logging ->
            logging.AddJsonConsole(fun o -> o.IncludeScopes <- true)
            |> ignore)
    let log = factory.CreateLogger "Shop"
    use _ = log.BeginScope("request {RequestId}", 7)
    log.LogInformation("Order {Id} costs {Price}", 42, 12.5)
// docs:end

// docs:levels
let levels () =
    let settings = Dictionary<string, string>()
    settings["Logging:LogLevel:Default"] <- "Warning"
    settings["Logging:LogLevel:Shop"] <- "Debug"
    let config =
        ConfigurationBuilder().AddInMemoryCollection(settings).Build()

    use factory =
        LoggerFactory.Create(fun logging ->
            logging
                .AddConfiguration(config.GetSection "Logging")
                .AddConsole()
            |> ignore)
    factory.CreateLogger("Shop.Orders").LogDebug "shown"
    factory.CreateLogger("Mail").LogInformation "left out"
// docs:end

shop ()
start ()
json ()
levels ()

// Each enum is only ever logged: its names must still be there.
type Stage =
    | New = 0
    | Sent = 1

type Color =
    | Blue = 0
    | Red = 1

type Size =
    | Small = 0
    | Large = 1

type Pet =
    | Cat = 0
    | Dog = 1

type Day =
    | Sunday = 0
    | Monday = 1

type Tree =
    | Elm = 0
    | Oak = 1

type Bird =
    | Crow = 0
    | Owl = 1

type Birds() =
    inherit ResizeArray<Bird>()

let note (log: ILogger) (value: 'T) = log.LogInformation("note {A}", value)

let all (log: ILogger) (values: 'T[]) = log.LogInformation("all {A}", values)

let enums () =
    use factory =
        LoggerFactory.Create(fun logging -> logging.AddConsole() |> ignore)
    let log = factory.CreateLogger "Enums"
    log.LogInformation("stage {A}", Stage.Sent)
    note log Color.Red
    log.LogInformation("list {A}", [ Size.Small; Size.Large ])
    note log [| Pet.Dog |]
    all log [| Day.Monday |]
    log.LogInformation("{A}{B}{C}{D}{E}{F} {G}", 1, 2, 3, 4, 5, 6, [ Tree.Oak ])
    let birds = Birds()
    birds.Add Bird.Owl
    log.LogInformation("own list {A}", birds)
    // An array of strings is one value here: only one of objects isn't.
    log.LogInformation("one {A}", [| "p"; "q" |])
    log.LogInformation("two {A} {B}", [| box 5; box "r" |])

enums ()
