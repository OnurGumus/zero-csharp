// The F# examples of docs/guides/packages/options.md and configuration.md.
module Program

open System
open System.Collections.Generic
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Options

// docs:class
type Mail() =
    member val Host = "localhost" with get, set
    member val Port = 25 with get, set
    member val To = List<string>() with get
// docs:end

// docs:service
type Sender(options: IOptions<Mail>) =
    member _.Send(text: string) =
        let mail = options.Value
        printfn "%s:%d sends: %s" mail.Host mail.Port text
// docs:end

let shopSettings () : IConfiguration =
    ConfigurationBuilder()
        .AddInMemoryCollection(
            [ KeyValuePair("Mail:Host", "smtp.shop")
              KeyValuePair("Mail:Port", "2525")
              KeyValuePair("Mail:To:0", "ann@shop")
              KeyValuePair("Mail:To:1", "bob@shop")
              KeyValuePair("Backup:Host", "smtp.backup")
              KeyValuePair("Bad:Port", "0") ]
        )
        .Build()

let validated (settings: IConfiguration) =
    // docs:validate
    let services = ServiceCollection()
    services
        .AddOptions<Mail>()
        .Bind(settings.GetSection("Bad"))
        .Validate((fun mail -> mail.Port > 0), "Mail:Port must be above 0")
    |> ignore
    use provider = services.BuildServiceProvider()
    try
        let mail = provider.GetRequiredService<IOptions<Mail>>().Value
        printfn "%d" mail.Port
    with :? OptionsValidationException as e ->
        printfn "%s" e.Message
    // docs:end

let named (settings: IConfiguration) =
    // docs:named
    let services = ServiceCollection()
    services.Configure<Mail>("main", settings.GetSection("Mail")) |> ignore
    services.Configure<Mail>("backup", settings.GetSection("Backup"))
    |> ignore
    use provider = services.BuildServiceProvider()

    let all = provider.GetRequiredService<IOptionsMonitor<Mail>>()
    printfn "%s" (all.Get("main").Host)
    printfn "%s" (all.Get("backup").Host)
    // docs:end

let perRequest (settings: IConfiguration) =
    let services = ServiceCollection()
    services.Configure<Mail>(settings.GetSection("Mail")) |> ignore
    use provider = services.BuildServiceProvider()
    // docs:snapshot
    for request in 1..2 do
        use scope = provider.CreateScope()
        let snapshot =
            scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<Mail>>()
        let mail = snapshot.Value
        mail.Port <- mail.Port + request
        printfn "%d" mail.Port
    // docs:end

[<EntryPoint>]
let main _ =
    let settings = shopSettings ()
    // docs:get
    let mail = settings.GetSection("Mail").Get<Mail>()
    printfn "%s:%d, %d addresses" mail.Host mail.Port mail.To.Count
    // docs:end

    // docs:setup
    let services = ServiceCollection()
    services.Configure<Mail>(settings.GetSection("Mail")) |> ignore
    services.AddTransient<Sender>() |> ignore

    use provider = services.BuildServiceProvider()
    provider.GetRequiredService<Sender>().Send("Your order is on its way")
    // docs:end
    validated settings
    named settings
    perRequest settings
    0
