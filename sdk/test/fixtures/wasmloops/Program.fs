module Program

open NBodySample

// The same function must work on an array that misses the length guard.
let check (items: Body[]) =
    Kernel.advance items 0
    if items[0].X <> 0.0 then false
    else
        Kernel.advance items 1
        items[0].Vx = 0.02 && items[1].Vx = -0.01
        && items[0].X = 0.0002 && items[1].X = 0.9999

[<EntryPoint>]
let main _ =
    let four =
        [| Body(Mass=1.0); Body(X=1.0, Mass=2.0)
           Body(X=2.0); Body(X=3.0) |]
    let two = [| Body(Mass=1.0); Body(X=1.0, Mass=2.0) |]
    if check four && check two then
        System.Console.WriteLine("array loops passed")
        0
    else 1
