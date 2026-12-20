// Placed alongside the NBody kernel by sdk/test/run.sh temporary_vector.
module Program

open System
open System.Threading.Tasks
open NBodySample

let handle (id: int) = task {
    do! Task.Yield()
    return id
}

let measure (handler: Temporary.AsyncHandler) = task {
    let mutable heap = 0L
    let mutable total = 0
    for i in 1 .. 10001 do
        let! n = handler.RunAsync(i)
        total <- total + n
        if i = 1 then heap <- GC.GetTotalAllocatedBytes()
        if i = 10001 && GC.GetTotalAllocatedBytes() <> heap then failwith "heap grew"
    return total
}

[<EntryPoint>]
let main _ =
    let items =
        [| Body(Mass=1.0); Body(X=1.0, Mass=2.0)
           Body(X=2.0); Body(X=3.0) |]
    Kernel.advance items 1
    let handler = Temporary.AsyncHandler(fun id -> handle id)
    if (measure handler).Result = 50015001 then 0 else 1
