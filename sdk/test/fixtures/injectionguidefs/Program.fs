module Program

// docs:classes
open System
open Microsoft.Extensions.DependencyInjection

type IClock =
    abstract Hour: int

type ShopClock() =
    interface IClock with
        member _.Hour = 9

type IStore =
    abstract Save: string -> unit

type Store() =
    do Console.WriteLine "open the store"

    interface IStore with
        member _.Save line = Console.WriteLine("  save: " + line)

    interface IDisposable with
        member _.Dispose() = Console.WriteLine "close the store"

type Orders(store: IStore, clock: IClock) =
    member _.Place(item: string) =
        store.Save(item + " at " + string clock.Hour + ":00")
// docs:end

// docs:services
[<Safety "Nothing made in the round is kept.">]
let placeOrder (provider: ServiceProvider) (work: Arena) (item: string) =
    use _ = work.OpenObjectScope()
    use scope = provider.CreateScope()
    let orders = scope.ServiceProvider.GetRequiredService<Orders>()
    orders.Place item

[<EntryPoint>]
let main _ =
    let services = ServiceCollection()
    services.AddSingleton<IClock, ShopClock>() |> ignore
    services.AddScoped<IStore, Store>() |> ignore
    services.AddScoped<Orders>() |> ignore
    use provider = services.BuildServiceProvider()

    let work = Arena.Create()

    for item in [ "tea"; "cake" ] do
        placeOrder provider work item

    0
// docs:end
