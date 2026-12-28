/// A native library with a container: host.cs calls it.
module Library

open System.Runtime.InteropServices
open Microsoft.Extensions.DependencyInjection

type IClock =
    abstract Hour: int

type ShopClock() =
    interface IClock with
        member _.Hour = 9

type IPrice<'T> =
    abstract Of: 'T -> int

type Price<'T>() =
    interface IPrice<'T> with
        member _.Of _ = 10

type Orders(clock: IClock, price: IPrice<string>) =
    member _.Total count = count * price.Of "tea" + clock.Hour

[<UnmanagedCallersOnly(EntryPoint = "shop_total")>]
let total (count: int) : int =
    let services = ServiceCollection()
    services.AddSingleton<IClock, ShopClock>() |> ignore
    services.AddSingleton(typedefof<IPrice<_>>, typedefof<Price<_>>) |> ignore
    services.AddScoped<Orders>() |> ignore
    use provider = services.BuildServiceProvider()
    use scope = provider.CreateScope()
    scope.ServiceProvider.GetRequiredService<Orders>().Total count

[<UnmanagedCallersOnly(EntryPoint = "shop_price")>]
let price () : int = Prices.ofTea ()
