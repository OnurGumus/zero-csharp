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

let conditional (items: int[]) = task {
    if (try items[0] > 0 with _ -> false) then
        try return items[0] with _ -> return -1
    else return 0
}

let buffer () =
    try
        let bytes = NativeInterop.NativePtr.stackalloc<byte> 4
        NativeInterop.NativePtr.read bytes
    with _ -> 0uy

let recovered (items: seq<int>) = seq {
    try yield! items
    with _ -> yield 0
}

// These handlers are in ordinary values, so the build accepts them.
let numbers (texts: string list) = [ for s in texts -> try int s with _ -> 0 ]
let more (texts: string list) = seq {
    for s in texts do
        let n = try int s with _ -> 0
        yield n
        yield (try int s with _ -> 1)
}

// The callback is a method of its own, so its buffer isn't inside the try.
let callback run =
    try run (fun () -> NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore)
    with _ -> ()

let afterUse () =
    use stream = new System.IO.MemoryStream()
    let bytes = NativeInterop.NativePtr.stackalloc<byte> 4
    stream.Length
