// ZERO028 in F#: an arena, ArenaList or Dict shared between threads. Each
// line marked "warns" must get the warning, and no other line.
module Program

open Microsoft.Extensions.DependencyInjection
open System.Threading.Tasks

let arena = Arena.Create 4096un

let usedBeforeWait () =
    let list = ArenaList<int>.Create arena
    let t = Task.RunOnThread(fun () -> list.Add 1 |> ignore)
    list.Add 2 |> ignore // warns
    t.Wait()

let waitsFirst () =
    let list = ArenaList<int>.Create arena
    let t = Task.RunOnThread(fun () -> list.Add 1 |> ignore)
    t.Wait()
    list.Add 2 |> ignore

let addsInParallel () =
    let list = ArenaList<int>.Create arena
    Parallel.For(0, 100, list, fun l i -> l.Add i |> ignore) // warns

let readsInParallel () =
    let list = ArenaList<int>.Create arena
    list.Add 7 |> ignore
    let sums = Array.zeroCreate<int> 100
    Parallel.For(0, 100, sums, fun s i -> s.[i] <- list.Get 0 + i)

type Clock() = class end

let resolve (provider: ServiceProvider) =
    let work = Task.RunOnThread(fun () -> provider.GetRequiredService<Clock>() |> ignore)
    provider.GetRequiredService<Clock>() |> ignore
    work.Wait()

let resolveLocal () =
    let provider = ServiceCollection().BuildServiceProvider()
    let work = Task.RunOnThread(fun () -> provider.GetRequiredService<Clock>() |> ignore)
    provider.GetService<Clock>() |> ignore
    work.Wait()
    provider.Dispose()

let close (provider: ServiceProvider) =
    let work = Task.RunOnThread(fun () -> provider.GetRequiredService<Clock>() |> ignore)
    provider.Dispose() // warns
    work.Wait()

let workerCloses (provider: ServiceProvider) =
    let work = Task.RunOnThread(fun () -> provider.Dispose())
    provider.GetRequiredService<Clock>() |> ignore // warns
    work.Wait()

[<EntryPoint>]
let main _ =
    usedBeforeWait ()
    waitsFirst ()
    addsInParallel ()
    readsInParallel ()
    0
