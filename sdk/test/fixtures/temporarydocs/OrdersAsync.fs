open System
open System.Threading.Tasks

let countAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    do! Task.Yield()
    order.Add(dish)
    return order.Count
}

let run () = task {
    let count = Temporary.AsyncHandler(fun dish -> countAsync dish)
    let mutable total = 0
    for dish in 7 .. 8 do
        let! n = count.RunAsync(dish)
        total <- total + n

    Console.WriteLine(total)
}

(run ()).Wait()
