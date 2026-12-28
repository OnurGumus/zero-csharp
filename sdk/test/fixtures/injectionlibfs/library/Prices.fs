/// Has a container of its own. The native library's code never mentions it.
module Prices

open Microsoft.Extensions.DependencyInjection

type IPrice<'T> =
    abstract Of: 'T -> int

type Price<'T>() =
    interface IPrice<'T> with
        member _.Of _ = 10

let ofTea () =
    let services = ServiceCollection()
    services.AddSingleton(typedefof<IPrice<_>>, typedefof<Price<_>>) |> ignore
    use provider = services.BuildServiceProvider()
    provider.GetRequiredService<IPrice<string>>().Of "tea"
