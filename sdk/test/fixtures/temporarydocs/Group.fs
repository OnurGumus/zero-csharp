open System
open System.Threading
open System.Threading.Tasks

let countPortion (dish: int) (token: CancellationToken) = task {
    do! Task.Yield()
    token.ThrowIfCancellationRequested()
    return 1
}

let countOrder (group: Temporary.Group) (dish: int) = task {
    let first = group.Run(dish)
    let second = group.Run(dish)
    let! a = first
    let! b = second
    return a + b
}

let count = Temporary.AsyncHandler(
    (fun group dish -> countOrder group dish),
    (fun dish token -> countPortion dish token))
let portions = count.RunAsync(7).Result
Console.WriteLine(portions)
