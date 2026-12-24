/// A native library with a container: host.cs calls it.
module Library

open System.Runtime.InteropServices
open Microsoft.Extensions.DependencyInjection

type IClock =
    abstract Hour: int

type ShopClock() =
    interface IClock with
        member _.Hour = 9

type Orders(clock: IClock) =
    member _.Total count = count * 10 + clock.Hour

[<UnmanagedCallersOnly(EntryPoint = "shop_total")>]
let total (count: int) : int =
    let services = ServiceCollection()
    services.AddSingleton<IClock, ShopClock>() |> ignore
    services.AddScoped<Orders>() |> ignore
    use provider = services.BuildServiceProvider()
    use scope = provider.CreateScope()
    scope.ServiceProvider.GetRequiredService<Orders>().Total count
