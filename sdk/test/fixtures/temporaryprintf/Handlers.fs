// printf and ReadLine where an exception runs a handler or a finally.
module Program
open System
type Box() =
    member val Text = "" with get, set

let goodPrint (cells: int[]) (at: int) =
    use scope = Temporary.Open()
    try
        try
            printfn "cell %d" cells[at]
            (sprintf "%d!" cells[at]).Length
        with :? IndexOutOfRangeException ->
            printfn "no cell %d" at
            -1
    finally
        printf "done %d\n" at

let goodText (cells: int[]) (at: int) =
    use scope = Temporary.Open()
    let mutable text: string = null
    try
        text <- sprintf "<%d>" cells[at]
    finally
        match text with
        | null -> printfn "nothing"
        | t -> printfn "%s" t

let goodLine () =
    use scope = Temporary.Open()
    let mutable line: string = null
    try
        line <- Console.ReadLine()
        printfn "read %s" (line.Trim())
    finally
        match line with
        | null -> printfn "no line"
        | t -> printfn "%d" t.Length

let goodShow (cells: int[]) (at: int) =
    use scope = Temporary.Open()
    let show = printfn "%s %d"
    try show "a" cells[at]
    with :? IndexOutOfRangeException -> show "b" at

#if REJECT
let mutable saved = ""
let mutable printer: int -> unit = ignore

let badText (cells: int[]) (at: int) =
    let mutable text = ""
    try
        use scope = Temporary.Open()
        text <- sprintf "<%d>" cells[at]
        printfn "%d" cells[at + 1]
    with :? IndexOutOfRangeException -> ()
    printfn "%s" text

let badCatch (cells: int[]) (at: int) =
    use scope = Temporary.Open()
    try printfn "%d" cells[at]
    with :? IndexOutOfRangeException -> saved <- sprintf "%d" at

let badFinally (cells: int[]) (at: int) =
    use scope = Temporary.Open()
    try printfn "%d" cells[at]
    finally printer <- printfn "%d %d" at

let badBox (cells: int[]) (at: int) (outer: Box) =
    use scope = Temporary.Open()
    let mutable box = outer
    try
        printfn "%d" cells[at]
        box <- Box()
    finally
        box.Text <- sprintf "%d" at

let badRound (cells: int[]) =
    let mutable last: string = null
    for i in 0 .. 3 do
        use scope = Temporary.Open()
        try
            printfn "%d" cells[i]
            last <- sprintf "%d" i
        with :? IndexOutOfRangeException ->
            match last with
            | null -> ()
            | t -> printfn "%s" t

let badLine (outer: Box) =
    use scope = Temporary.Open()
    let mutable box = outer
    try
        let line = Console.ReadLine()
        box <- Box()
        box.Text <- line
    finally
        box.Text <- Console.ReadLine()
#endif

let invalid () =
    printfn (PrintfFormat<int -> unit, unit, unit, unit, int>("%q")) 42

let scopedInvalid () =
    use scope = Temporary.Open()
    invalid ()

let checkError (run: unit -> unit) =
    try
        run ()
        failwith "bad format succeeded"
    with :? NotSupportedException as error ->
        printfn "again %d" 42
        let next = sprintf "another %d" 17
        if next <> "another 17" || error.Message <> "%q isn't supported in zero mode (no reflection)" then
            failwith "lost the format exception"

[<EntryPoint>]
let main _ =
    let cells = [| 5; 6 |]
    printfn "%d" (goodPrint cells 0)
    printfn "%d" (goodPrint cells 7)
    goodText cells 1
    (try goodText cells 7 with :? IndexOutOfRangeException -> printfn "caught")
    goodLine ()
    goodShow cells 0
    goodShow cells 7
    checkError invalid
    checkError scopedInvalid
    0
