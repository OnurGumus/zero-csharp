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
        Console.WriteLine(cells :> obj)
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

#if SAVE_FIELD
let mutable s_item = ""
#endif
#if SAVE_ARRAY
let mutable s_parts: string[] = [||]
#endif
#if SAVE_HELPER
let mutable s_saved = ""
[<MethodImpl(MethodImplOptions.NoInlining)>]
let firstField (row: string) = (row.Split(',').[0]).Trim()
let saveFirst (row: string) =
    use scope = Temporary.Open()
    let first = firstField row
    Console.WriteLine(first)
    s_saved <- first
#endif
#if COMPOSITE
let formatRow (row: string) (values: obj[]) =
    use scope = Temporary.Open()
    Console.Write(row.Trim(), values)
#endif
#if LATE_TEXT
let lateText (source: string) =
    use scope = Temporary.Open()
    source.Trim().ToUpper()
#endif

// A match and a value that only one branch makes.
let width (row: string) (trim: bool) =
    use scope = Temporary.Open()
    let text = if trim then row.Trim() else row
    match text with
    | "" -> 0
    | "stop" -> -1
    | _ -> text.Length

#if BRANCH_FIELD
let mutable s_text = ""
let saveOnOnePath (row: string) (trim: bool) =
    use scope = Temporary.Open()
    s_text <- (if trim then row.Trim() else row)
#endif
#if INNER_LOOP
let loopInside (row: string) =
    use scope = Temporary.Open()
    for _ in 1 .. 3 do Console.WriteLine(row.Trim())
#endif

let itemLength (row: string) =
    use scope = Temporary.Open()
    let fields = row.Trim().Replace(';', ',').Split(',')
#if SAVE_FIELD
    s_item <- fields[0]
#endif
#if SAVE_ARRAY
    s_parts <- fields
#endif
    let item = fields[0].Substring(1).Replace("_", " ").ToUpper()
    item.Length

let printSummary (row: string) =
    use scope = Temporary.Open()
    let parts = row.TrimStart(' ', '\t').TrimEnd(' ', '\t').Split(":", 2)
    Console.Write(parts[0].Substring(0, 5).ToLowerInvariant())
    Console.Write(':')
    Console.WriteLine(parts[1].Split(',').Length)
    Console.WriteLine(1.5M)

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

[<EntryPoint>]
let main _ =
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
    let row = " #green_tea; 2 "
    printSummary "\t FRUIT:apple,pear,plum \t"
    let first = itemLength row
#if CHECK_HEAP || LEXICAL
    let before = GC.GetTotalAllocatedBytes()
#endif
    let mutable total = 0
    for _ in 1 .. 1000 do
        total <- total + round config.[0] + itemLength row
#if CHECK_HEAP || LEXICAL
    let stable = GC.GetTotalAllocatedBytes() = before
#else
    // The GC target can allocate and collect these arrays normally.
    let stable = true
#endif
    let widths = width "  ab " true = 2 && width "  ab " false = 5 && width " " true = 0 && width "stop" false = -1
    if stable && examplesOk && widths && countLunch () = 2 && warm = 16 && first = 9 && total = 25000 then 0 else 1
