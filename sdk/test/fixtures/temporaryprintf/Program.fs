module Program
open System

// The first printf of the program runs in the scope: what the library makes
// once must not be freed with it.
let order (dish: string) (count: int) (price: decimal) =
    use scope = Temporary.Open()
    printfn "Order"
    printf "%s x %d" dish count
    printfn ": %M" price

// docs:receipt
let receipt (dish: string) (count: int) =
    use scope = Temporary.Open()
    let line = sprintf "%-6s|%4d" dish count
    printfn "%s" line
    line.Length
// docs:end

let shapes (n: int) (x: float) =
    use scope = Temporary.Open()
    printfn "%05d %x %.2f %e %b %c %%" n n x x (n > 1) 'z'
    printfn "%d %d %d %d %d" 1 2 3 4 n
    printfn "%*d|%O|%i" 4 n (int64 n) (0 - n)
    n |> printfn "piped %d"
    (sprintf "none").Length

let values (n: int) (dish: string) (price: decimal) =
    use scope = Temporary.Open()
    printfn $"{dish}: {n}, {n:D3}, {price}"
    for i in 1 .. 3 do
        printfn $"{i} is {(if i % 2 = 0 then dish.Trim() else dish)}, {(if i > 1 then n else i)}"
    let text = $"{n} of {dish}"
    printfn "%s" text
    printfn $"{nativeint n} {unativeint n:D2}"
    Console.WriteLine("{0}: {1}", dish, price)

// Only the verified library may be handed text of the scope. The test also
// checks this one against a library that keeps things.
let handed (dish: string) =
    use scope = Temporary.Open()
    (PrintfRun.Keep(dish.Trim())).Length

let steps (n: int) (dish: string) =
    use scope = Temporary.Open()
    let show = printfn "%d %s"
    let mine = show n
    mine dish
    mine "again"
    let total = sprintf "%d+%d=%d" n
    Console.WriteLine(total n (n + n))

let each (counts: int[]) =
    use scope = Temporary.Open()
    counts |> Array.iter (printf "%d ")
    let texts = counts |> Array.map (sprintf "<%d>")
    printfn "%s%s" texts[0] texts[1]

// More than printf's buffer holds.
let long () =
    use scope = Temporary.Open()
    let text = sprintf "%6000d" 1
    (sprintf "%s%s" text text).Length

let inline log format = printfn format

// These take something before the format as well.
let inline note (level: string) format = printf "%s: " level; printfn format
let inline tagged (tag: int) (name: string) format = printf "%d%s " tag name; sprintf format

let logged (n: int) =
    use scope = Temporary.Open()
    log "logged %d" n
    note "info" "n is %d" n
    note "info" "%d %s" n (tagged 1 "a" "%d-%d" n n)
    note "info" "plain"
    if n > 100 then printfn "big %d" n else printfn "small"

// All the values printf takes, also from a function that the scope calls.
let twelve (n: int) = printfn "%d %d %d %d %d %d %d %d %d %d %d %d" 1 2 3 4 5 6 7 8 9 10 11 n

let most (n: int) =
    use scope = Temporary.Open()
    printfn "%d%d%d%d%d%d%d%d%d%d%d%s" 1 2 3 4 5 6 7 8 9 0 n "!"
    twelve n

// Printf's functions, held by other functions.
let captured (names: string[]) (n: int) =
    use scope = Temporary.Open()
    let show = printf "%s %d;"
    let dish = printf "<%s>"
    names |> Array.iter (fun name -> show name n)
    names |> Array.iter (fun name -> if name.Length > 3 then dish name)
    [| 1; 2 |] |> Array.iter (fun i -> names |> Array.iter (fun name -> show name i))
    printfn ""

// The compiler keeps the formats of all these calls in one local, and an
// optimized build the functions as well.
let around (n: int) =
    printfn $"before {n}"
    let show = printfn "%d %s"
    let first = $"{n} a"
    for i in 1 .. 2 do
        use scope = Temporary.Open()
        printfn $"in {i}"
        let show = printfn "%d %s"
        let inner = $"{i} b"
        show i inner
    (use scope = Temporary.Open()
     printfn $"again {n}")
    printfn $"after {n}"
    show n (first + $"{n} c")

#if INLINED
let built (n: int) = temporary {
    printfn "built %d" n
    return (sprintf "<%d>" n).Length }

// The builder copies the text out, for its caller.
let label (n: int) = temporary { return sprintf "label %d" n }
#else
let built (n: int) =
    use scope = Temporary.Open()
    printfn "built %d" n
    (sprintf "<%d>" n).Length

let label (n: int) = "label " + string n
#endif

#if REJECT
type Dish = { Name: string } with override this.ToString() = this.Name

let mutable saved = ""
let kept = box { Name = "Tea" }
let mutable printer: string -> unit = ignore

let badReturn (n: int) =
    use scope = Temporary.Open()
    sprintf "%d" n

let badSave (n: int) =
    use scope = Temporary.Open()
    saved <- sprintf "%d" n

let badPartial (n: int) =
    use scope = Temporary.Open()
    printer <- printfn "%d %s" n

let badError (n: int) =
    use scope = Temporary.Open()
    eprintfn "%d" n

let badObject (dish: Dish) =
    use scope = Temporary.Open()
    printfn "%O" dish

let badFive (dish: Dish) =
    use scope = Temporary.Open()
    printfn "%d %d %d %d %O" 1 2 3 4 dish

let badHole (dish: Dish) =
    use scope = Temporary.Open()
    printfn $"{dish}"

let badFunction (write: unit -> unit) =
    use scope = Temporary.Open()
    printfn "%t" write

let badThen (n: int) =
    use scope = Temporary.Open()
    Printf.ksprintf (fun text -> saved <- text) "%d" n

let inline via (keep: string -> int) (level: string) format = Printf.ksprintf keep format

let badVia (n: int) =
    use scope = Temporary.Open()
    via (fun text -> saved <- text; 1) "info" "%d" n

let badNote (n: int) =
    use scope = Temporary.Open()
    saved <- tagged 1 "a" "%d-%d" n n

let inline remember (level: string) format = saved <- level; printfn format

let badLevel (level: string) (n: int) =
    use scope = Temporary.Open()
    remember (level.Trim()) "%d" n

let badFormat (format: PrintfFormat<unit, unit, unit, unit, unit>) =
    use scope = Temporary.Open()
    printfn format

// The value the format reads isn't the one it was made with.
let badArray (other: obj) =
    use scope = Temporary.Open()
    let values: obj[] = [| box 1 |]
    let format = PrintfFormat<unit, unit, unit, unit, int>("%P()", values, null)
    values[0] <- other
    printfn format

// Only one of the branches makes an array of checked values.
let badBranch (own: bool) (other: obj[]) =
    use scope = Temporary.Open()
    let values: obj[] = if own then [| box 1 |] else other
    printfn (PrintfFormat<unit, unit, unit, unit, int>("%P()", values, null))

let badCaptures (other: obj) =
    use scope = Temporary.Open()
    let format = PrintfFormat<unit, unit, unit, unit, int>("%P()", [| box 1 |], null)
    format.Captures[0] <- other
    printfn format

// Read after the scope, with nothing stored in between.
let badLater (n: int) =
    let mutable last = ""
    (use scope = Temporary.Open()
     last <- sprintf "%d" n)
    printfn "%s" last

let badShow (n: int) =
    let mutable show = ignore
    (use scope = Temporary.Open()
     show <- printfn "%d %d" n)
    show n

// Next to a checked printf function, or in place of one.
let badBeside (write: string -> unit) (names: string[]) =
    use scope = Temporary.Open()
    let show = printf "%s"
    names |> Array.iter (fun name ->
        show name
        write (name.Trim()))

let badEither (write: string -> unit) (names: string[]) (own: bool) =
    use scope = Temporary.Open()
    let show = if own then printf "%s" else write
    names |> Array.iter (fun name -> if name.Length > 3 then show (name.Trim()))

// The same array, through a sink in an object.
type SinkBox() =
    [<DefaultValue>]
    val mutable Sink: PrintfSink<unit, PrintfToOut>

let badExposed (other: obj) =
    use scope = Temporary.Open()
    let format = PrintfFormat<unit, unit, unit, unit, int>("%P()", [| box 1 |], null)
    let next: string -> unit = Unchecked.defaultof<_>
    let arena = Unchecked.defaultof<Arena>
    let holder = SinkBox()
    holder.Sink <- PrintfSink<unit, PrintfToOut>(format.Value, format.Captures, next, arena)
    holder.Sink.Captures[0] <- other
    PrintfRun.Run0 holder.Sink

// The same array, through the sink that a function holds.
let badSink (counts: int[]) =
    use scope = Temporary.Open()
    let format = PrintfFormat<unit, unit, unit, unit, int>("%P()", [| box 1 |], null)
    let next: string -> unit = Unchecked.defaultof<_>
    let arena = Unchecked.defaultof<Arena>
    let sink = PrintfSink<unit, PrintfToOut>(format.Value, format.Captures, next, arena)
    counts |> Array.iter (fun _ ->
        sink.Captures[0] <- kept
        PrintfRun.Run0 sink)
#endif

[<EntryPoint>]
let main _ =
    let counts = [| 4; 5 |]
    let names = [| "Tea"; "Soup" |]
    let mutable before = 0L
    for i in 0 .. 100 do
        order "Soup" 2 4.50m
        if receipt "Tea" 3 <> 11 then exit 1
        if shapes 26 2.345 <> 4 then exit 2
        values 7 " Bread " 1.25m
        if handed " Tea " <> 3 then exit 7
        steps 3 "eggs"
        each counts
        if long () <> 12000 then exit 3
        logged 5
        most 12
        captured names 7
        if built 9 <> 3 then exit 4
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 5
    around 5
    let kept = label 12
    if built 3 <> 3 || kept <> "label 12" then 6 else 0
