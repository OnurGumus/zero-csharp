module Program

[<EntryPoint>]
let main _ =
    for x in -2 .. 2 do
        Out.Line("result ", int64 (Kernel.run x))
    0
