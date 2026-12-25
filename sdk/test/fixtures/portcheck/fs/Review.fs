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

// Not in a protected block: fixed has no handler, a temporary scope has rules
// of its own, and a builder or lazy gets a function.
let pinned (text: byte[]) =
    use p = fixed text
    NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore
let scoped () =
    use scope = Temporary.Open()
    NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore
let waiting () = task {
    use stream = new System.IO.MemoryStream()
    try NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore
    with _ -> ()
}
let later () =
    try lazy (NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore)
    with _ -> lazy ()

// An ordinary try inside a builder is one.
let mixed () = task {
    let size =
        try
            NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore
            4
        with _ -> 0
    return size
}

// These handlers end up in the method itself.
let listed () = [
    use stream = new System.IO.MemoryStream()
    NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore
    yield 1 ]
let around (work: Arena) =
    try arena work { return NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore }
    with _ -> ()

// A builder of your own gets functions, unless it is inline.
type Log() =
    member _.Delay(body: unit -> int) = body
    member _.Run(body: unit -> int) = body ()
    member _.Return(value: int) = value
let log = Log()
let logged () =
    try log {
            NativeInterop.NativePtr.stackalloc<byte> 4 |> ignore
            return 1 }
    with _ -> 0
