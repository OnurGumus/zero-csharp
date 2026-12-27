module Program
open System

// An exception runs a finally in a scope with the locals as they were where
// it was thrown, not as they are at the end of the try.
type Box() =
    member val Text = "" with get, set

let mutable cleaned = 0

let work (text: string) (numbers: int[]) (at: int) =
    use scope = Temporary.Open()
    let mutable last = "nothing read"
    let box = Box()
    try
        box.Text <- text.Trim()
        let number = numbers[at]
        last <- String.Concat(box.Text, number.ToString())
        number
    finally
        cleaned <- cleaned + box.Text.Length
        Console.WriteLine last

#if REJECT
let badStore (text: string) (numbers: int[]) (at: int) (outer: Box) =
    use scope = Temporary.Open()
    let mutable box = outer
    try
        Console.WriteLine numbers[at]
        box <- Box()
    finally
        box.Text <- text.Trim()

let badRound (text: string) (numbers: int[]) =
    let mutable last = ""
    for i in 0 .. 5 do
        use scope = Temporary.Open()
        try
            Console.WriteLine numbers[i]
            last <- text.Trim()
        finally
            Console.WriteLine last
#endif

[<EntryPoint>]
let main _ =
    let numbers = [| 10; 20 |]
    let mutable before = 0L
    for i in 0 .. 100 do
        if work " tea " numbers 1 <> 20 then exit 1
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 2
    for i in 1 .. 3 do
        let before = cleaned
        let failed = try work " tea " numbers 2 = 0 with _ -> true
        if not failed || cleaned <> before + 3 then exit 3
    Console.WriteLine "finally passed"
    0
