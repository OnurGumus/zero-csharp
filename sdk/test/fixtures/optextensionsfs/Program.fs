module Program

open System
open System.Collections.Generic
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Options

type Level =
    | Low = 0
    | High = 1

type Sender() =
    member val Name = "" with get, set
    member val Address: string = null with get, set

type Mail() =
    member val Host = "localhost" with get, set
    member val Port = 25 with get, set
    member val Level = Level.Low with get, set
    member val Limit = Nullable<int>() with get, set
    member val To = List<string>([ "default" ]) with get, set
    member val Limits = Dictionary<string, int>() with get
    member val Sender = Sender() with get, set

[<CLIMutable>]
type Shop = { Name: string; Size: int; Tags: string[] }

type Fixed = { Title: string; Count: int }

[<Struct; CLIMutable>]
type Place = { X: int; Y: int }

type Clock() =
    member _.Hour = 9

type Sending(mail: IOptions<Mail>, sender: IOptionsSnapshot<Sender>) =
    member _.Send() = Console.WriteLine("send by " + mail.Value.Host + " from " + sender.Value.Name)

let settings (pairs: (string * string) list) : IConfiguration =
    let values = List<KeyValuePair<string, string>>()
    for name, value in pairs do
        values.Add(KeyValuePair(name, value))
    ConfigurationBuilder().AddInMemoryCollection(values).Build()

let attempt (name: string) (run: unit -> unit) =
    try
        run ()
        Console.WriteLine(name + ": ok")
    with e ->
        Console.WriteLine(name + ": " + e.Message)

let load<'T> (section: string) (config: IConfiguration) = config.GetSection(section).Get<'T>()

[<EntryPoint>]
let main _ =
    let config =
        settings
            [ "Mail:Host", "smtp.shop"
              "Mail:Port", "2525"
              "Mail:Level", "high"
              "Mail:Limit", "7"
              "Mail:To:0", "first"
              "Mail:Limits:daily", "10"
              "Mail:Sender:Name", "Shop"
              "Shop:Name", "s"
              "Shop:Size", "3"
              "Shop:Tags:0", "a"
              "Shop:Tags:1", "b"
              "Fixed:Title", "t"
              "Fixed:Count", "4"
              "Half:Title", "t"
              "Place:X", "1"
              "Place:Y", "2" ]

    let mail = config.GetSection("Mail").Get<Mail>()
    Console.WriteLine(mail.Host + " " + string mail.Port + " " + string mail.Level + " " + string mail.Limit.Value)
    Console.WriteLine(String.Join(",", mail.To) + " " + string mail.Limits["daily"] + " " + mail.Sender.Name)
    let shop = load<Shop> "Shop" config
    Console.WriteLine(shop.Name + " " + string shop.Size + " " + String.Join(",", shop.Tags))
    let fixedOne = load<Fixed> "Fixed" config
    Console.WriteLine(fixedOne.Title + " " + string fixedOne.Count)
    attempt "half a record" (fun () -> load<Fixed> "Half" config |> ignore)
    let place = load<Place> "Place" config
    Console.WriteLine(string place.X + " " + string place.Y)
    Console.WriteLine(config.GetValue<int>("Mail:Port") + 1)
    let sender = Sender()
    config.GetSection("Mail:Sender").Bind(sender)
    Console.WriteLine(sender.Name)
    attempt "bad number" (fun () -> settings [ "Port", "many" ] |> fun c -> c.Get<Mail>() |> ignore)

    let services = ServiceCollection()
    services.Configure<Mail>(config.GetSection("Mail")) |> ignore
    services.Configure<Mail>(fun (m: Mail) -> m.Port <- m.Port + 1) |> ignore
    services.PostConfigure<Mail>(fun (m: Mail) -> m.Host <- m.Host + "!") |> ignore
    services.Configure<Sender>(fun (s: Sender) -> s.Name <- "by code") |> ignore
    services.AddSingleton<Clock>() |> ignore
    services.AddTransient<Sending>() |> ignore
    services.AddOptions<Sender>("clock").Configure<Clock>(fun (s: Sender) (clock: Clock) -> s.Name <- "at " + string clock.Hour)
    |> ignore
    services.AddOptions<Shop>().Bind(config.GetSection("Shop")).Validate((fun s -> s.Size > 100), "Size is too small")
    |> ignore
    use provider = services.BuildServiceProvider()
    let options = provider.GetRequiredService<IOptions<Mail>>().Value
    Console.WriteLine(options.Host + " " + string options.Port)
    Console.WriteLine(provider.GetRequiredService<IOptionsMonitor<Sender>>().Get("clock").Name)
    let listening = provider.GetRequiredService<IOptionsMonitor<Sender>>().OnChange(fun _ _ -> Console.WriteLine "changed")
    listening.Dispose()
    attempt "validation" (fun () -> provider.GetRequiredService<IOptions<Shop>>().Value |> ignore)
    use scope = provider.CreateScope()
    scope.ServiceProvider.GetRequiredService<Sending>().Send()
    Console.WriteLine("F# options passed")
    0
