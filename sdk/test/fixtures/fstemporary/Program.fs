module Program
open System
open System.Collections.Generic
open System.Text
open System.Runtime.CompilerServices
open System.Runtime.InteropServices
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

[<NoEscape>]
// docs:temporary-loop
let countDigits (digits: int[]) =
    use scope = Temporary.Open()
    let seen: bool[] = Array.zeroCreate 10
    let mutable count = 0
    let mutable i = 0
    while i < digits.Length && count >= 0 do
        let digit = digits.[i]
        if digit < 0 || digit > 9 then count <- -1
        elif not seen.[digit] then
            seen.[digit] <- true
            count <- count + 1
        i <- i + 1
    count
// docs:end

#if BRANCH_LEAK
let choose (outside: int[]) n =
    use scope = Temporary.Open()
    s_cache <- if n > 0 then outside else Array.zeroCreate 2
#endif

// docs:temporary-callback
let countAbove (limit: int) =
    use scope = Temporary.Open()
    let readings = Array.init 6 (fun i -> i * 2)
    let high = readings |> Array.filter (fun x -> x > limit)
    high.Length
// docs:end

let checkCallbacks (offset: int) =
    use scope = Temporary.Open()
    let cells: int[] = Array.zeroCreate 2
    let read i = cells.[i] + offset
    let values = Array.map (fun n -> n + offset) cells
    Array.iter (fun n -> cells.[0] <- n) values
    Array.exists (fun n -> n > 0) values &&
    Array.forall (fun n -> n = offset) values && read 0 = offset * 2

let checkRows (width: int) =
    use scope = Temporary.Open()
    let rows = Array.init 3 (fun i -> Array.zeroCreate<int> (width + i))
#if CALLBACK_ELEMENT
    Array.exists (fun row -> s_cache <- row; true) rows
#else
    let copied = Array.map (fun row -> row) rows
    copied.[2].Length = width + 2
#endif

#if CALLBACK_STORE
let publish (limit: int) =
    use scope = Temporary.Open()
    let cells: int[] = Array.zeroCreate 2
    Array.filter (fun n -> s_cache <- cells; n > limit) cells
    |> Array.length
#endif
#if CALLBACK_SINGLETON
let publishSingleton (cells: int[]) =
    use scope = Temporary.Open()
    Array.exists (fun n -> s_cache <- Array.zeroCreate n; true) cells
#endif
#if CALLBACK_UNKNOWN
let unknown (predicate: int -> bool) (cells: int[]) =
    use scope = Temporary.Open()
    Array.exists predicate cells
#endif

// docs:temporary-builders
let requestLength () =
    use scope = Temporary.Open()
    let counts = Dictionary<string, int>()
    counts.Add("n", 1)
    counts.["n"] <- counts.["n"] + 1
    let mutable n = 0
    if not (counts.TryGetValue("n", &n)) then -1
    else
        let text = StringBuilder().Append("n=").Append(n)
        let url = UriBuilder("https", "example.org")
        url.Path <- "/a"
        url.Query <- text.ToString()
        url.Uri.PathAndQuery.Length
// docs:end

#if TEXT_LEAK
let mutable s_text = ""
let retain () =
    use scope = Temporary.Open()
    s_text <- StringBuilder().Append("hello").ToString()
#endif

let countWords (line: string) =
    use scope = Temporary.Open()
    let counts = Dictionary<string, int>()
    let keys = counts.GetAlternateLookup<ReadOnlySpan<char>>()
    let mutable found = false
    let count = &CollectionsMarshal.GetValueRefOrAddDefault(keys, line.AsSpan(0, 3), &found)
    count <- count + 1
    let saved = &CollectionsMarshal.GetValueRefOrNullRef(keys, line.AsSpan(4))
    if Unsafe.IsNullRef(&saved) then -1 else saved

let readPort (text: string) =
    use scope = Temporary.Open()
    let uri = Uri(text)
    uri.Port

[<EntryPoint>]
let main _ =
    let valid =
        countAbove 4 = 3 && checkCallbacks 5 && checkRows 2 &&
        requestLength () = 6 && countWords "red red" = 1 &&
        countDigits [||] = 0 && countDigits [|1; 2; 1; 0|] = 3 &&
        countDigits [|9; 10|] = -1 && countDigits [|-1|] = -1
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
    if valid && widths && port = 443 && stable && examplesOk && countLunch () = 2 && warm = 16 && first = 9 && total = 25000 then 0 else 1
