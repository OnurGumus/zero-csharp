open System
open System.Collections.Generic
open System.Runtime.CompilerServices

[<MethodImpl(MethodImplOptions.NoInlining)>]
let countItems ([<Borrowed>] order: ResizeArray<string>) = order.Count

[<MethodImpl(MethodImplOptions.NoInlining)>]
let send ([<BorrowedMut>] kitchen: Queue<ResizeArray<string>>)
         ([<Owned>] order: ResizeArray<string>) =
    kitchen.Enqueue(order)

[<MethodImpl(MethodImplOptions.NoInlining)>]
let takeOrders ([<BorrowedMut>] kitchen: Queue<ResizeArray<string>>) =
    let first = ResizeArray<string>()
    first.Add("Soup")
    first.Add("Bread")
    send kitchen first

    let second = ResizeArray<string>()
    second.Add("Tea")
    send kitchen second

let kitchen = Queue<ResizeArray<string>>()
takeOrders kitchen
let mutable total = 0
while kitchen.Count > 0 do
    let ticket = kitchen.Dequeue()
    total <- total + countItems ticket
    Console.WriteLine("Ticket [" + String.Join(", ", ticket) + "]")
printfn "Dishes served: %d" total
