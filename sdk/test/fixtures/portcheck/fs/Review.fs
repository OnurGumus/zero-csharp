for i in 1 .. 10 do
    let a = [|i|]
    try printfn "%d" a[0] with _ -> ()
printfn "%A" (typeof<int>.GetProperties())
