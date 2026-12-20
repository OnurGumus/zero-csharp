module Program
open System
open System.Runtime.CompilerServices
let mutable s_cache : int[] = [||]
let round n =
    temporary {
        let cells: int[] = Array.zeroCreate n
#if LEAK
        s_cache <- cells
#endif
#if OPAQUE
        Console.WriteLine(cells.Length)
#endif
        return cells.Length
    }

// docs:temporary
let countDishes () =
    temporary {
        let order = ResizeArray<string>()
        order.Add("Soup")
        order.Add("Bread")
        return order.Count
    }
// docs:end

let label (s: string) =
    temporary { return s + "!" }

[<MethodImpl(MethodImplOptions.NoInlining)>]
let countItems ([<Borrowed>] order: ResizeArray<string>) = order.Count

[<NoEscape; CheckOwnership>]
let countLunch () =
#if LATE
    let order =
        use scope = Temporary.Open()
        let items = ResizeArray<string>()
        items.Add("Soup")
        items.Add("Bread")
        items
    countItems order
#else
    use scope = Temporary.Open()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    countItems order
#endif

let fill n =
    temporary {
        let cells: int[] = Array.zeroCreate n
        cells.[0] <- 1
    }

[<EntryPoint>]
let main _ =
    let config = [| 16 |]
    let dishes = countDishes ()
    fill 8
    let text = label "ready"
    let mutable total = 0
    for _ in 1 .. 1000 do
        total <- total + round config.[0]
    if dishes = 2 && countLunch () = 2 && total = 16000 && text = "ready!" then 0 else 1
