module Program
open System
open System.Runtime.CompilerServices
let mutable s_cache : int[] = [||]
#if LEXICAL
// docs:temporary-lexical
let round n =
    use scope = Temporary.Open()
    let cells: int[] = Array.zeroCreate n
    cells.Length
// docs:end
#else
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
#endif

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

#if !LEXICAL
let fill n =
    temporary {
        let cells: int[] = Array.zeroCreate n
        cells.[0] <- 1
    }
#endif

let readPort (text: string) =
    use scope = Temporary.Open()
    let uri = Uri(text)
    uri.Port

[<EntryPoint>]
let main _ =
    let port = readPort "https://example.org/"
    let config = [| 16 |]
#if !LEXICAL
    let dishes = countDishes ()
    fill 8
    let text = label "ready"
    let examplesOk = dishes = 2 && text = "ready!"
#else
    let examplesOk = true
#endif
    let warm = round config.[0]
#if CHECK_HEAP || LEXICAL
    let before = GC.GetTotalAllocatedBytes()
#endif
    let mutable total = 0
    for _ in 1 .. 1000 do
        total <- total + round config.[0]
#if CHECK_HEAP || LEXICAL
    let stable = GC.GetTotalAllocatedBytes() = before
#else
    // The GC target can allocate and collect these arrays normally.
    let stable = true
#endif
    if port = 443 && stable && examplesOk && countLunch () = 2 && warm = 16 && total = 16000 then 0 else 1
