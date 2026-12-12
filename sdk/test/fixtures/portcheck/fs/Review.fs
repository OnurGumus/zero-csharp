for i in 1 .. 10 do
    let a = [|i|]
    try printfn "%d" a[0] with _ -> ()
printfn "%A" (typeof<int>.GetProperties())

let nested (items: int[]) = task {
    let first () = try items[0] with _ -> -1
    let last = fun () -> try items[items.Length - 1] finally ()
    try return first () + last () with _ -> return 0
}

let nestedTask (items: int[]) = async {
    let value = try items[0] with _ -> -1
    do System.Console.WriteLine(try items[0] with _ -> -1)
    return task { try return value with _ -> return 0 }
}
