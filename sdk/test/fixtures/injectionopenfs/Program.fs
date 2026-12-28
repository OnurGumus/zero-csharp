module Program

open System
open Microsoft.Extensions.DependencyInjection

type IStore<'T> =
    abstract Name: string

type IClock =
    abstract Hour: int

type FixedClock() =
    interface IClock with
        member _.Hour = 9

type Store<'T>(clock: IClock) =
    interface IStore<'T> with
        member _.Name = $"store at {clock.Hour}"

type Order = { Id: int }

type Orders(orders: IStore<Order>, names: IStore<string>, all: IStore<Order> seq) =
    member _.Text = $"{orders.Name}, {names.Name}, {Seq.length all}"

// The type argument comes from the caller.
let find<'T> (provider: IServiceProvider) =
    provider.GetRequiredService<IStore<'T>>()

type IBox<'T> =
    abstract Name: string

type Box<'T>() =
    interface IBox<'T> with
        member _.Name = "box"

// Nothing else names the open types.
let addOpen<'S, 'I> (services: IServiceCollection) =
    services.AddScoped(typedefof<'S>, typedefof<'I>) |> ignore

let check what ok =
    if not ok then
        failwith what

[<EntryPoint>]
let main _ =
    check "typedefof" (typedefof<IStore<_>> = typedefof<IStore<int>>)
    check "typedefof a list" (typedefof<int list> = typedefof<string list>)
    check "not open" (typedefof<IStore<_>> <> typeof<IStore<obj>>)
    check "not generic" (typedefof<Order> = typeof<Order>)

    let services = ServiceCollection()
    services.AddScoped(typedefof<IStore<_>>, typedefof<Store<_>>) |> ignore
    addOpen<IBox<obj>, Box<obj>> services
    services.AddSingleton<IClock, FixedClock>() |> ignore
    services.AddScoped<Orders>() |> ignore
    use provider = services.BuildServiceProvider(ServiceProviderOptions(ValidateOnBuild = true, ValidateScopes = true))

    for _ in 1..3 do
        use scope = provider.CreateScope()
        let orders = scope.ServiceProvider.GetRequiredService<Orders>()
        check "orders" (orders.Text = "store at 9, store at 9, 1")
        check "open in a helper" (scope.ServiceProvider.GetRequiredService<IBox<int>>().Name = "box")
        check "helper" ((find<float> scope.ServiceProvider).Name = "store at 9")

    printfn "open generics in F# passed"
    0
