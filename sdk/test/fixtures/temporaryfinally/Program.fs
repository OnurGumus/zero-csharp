module Program
open System
open System.IO

// An exception runs a finally in a scope with the locals as they were where
// it was thrown, not as they are at the end of the try.
[<AllowNullLiteral>]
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

let firstByte (name: string) =
    use scope = Temporary.Open()
    let mutable stream: Stream = null
    try
        stream <- File.OpenRead name
        stream.ReadByte()
    finally
        if not (isNull stream) then stream.Dispose()

// fsc doesn't store the first null.
let fill (text: string) (numbers: int[]) (at: int) =
    use scope = Temporary.Open()
    let mutable box: Box = null
    try
        cleaned <- cleaned + numbers[at]
        box <- Box()
    finally
        match box with
        | null -> ()
        | box -> box.Text <- text.Trim()

let nulls (text: string) (numbers: int[]) (at: int) =
    use scope = Temporary.Open()
    let mutable line: string = null
    try
        let number = numbers[at]
        line <- text.Trim()
        number
    finally
        match line with
        | null -> ()
        | line -> cleaned <- cleaned + line.Length

// The inner finally always sets what the outer one uses.
let inner (text: string) (numbers: int[]) (at: int) (outer: Box) =
    use scope = Temporary.Open()
    let mine = Box()
    let mutable box = outer
    try
        try
            cleaned <- cleaned + numbers[at]
        finally
            box <- mine
    finally
        box.Text <- text.Trim()

#if REJECT
let badStore (text: string) (numbers: int[]) (at: int) (outer: Box) =
    use scope = Temporary.Open()
    let mutable box = outer
    try
        Console.WriteLine numbers[at]
        box <- Box()
    finally
        box.Text <- text.Trim()

let badPutBack (text: string) (numbers: int[]) (at: int) (outer: Box) =
    use scope = Temporary.Open()
    let mine = Box()
    let mutable box = mine
    try
        try
            Console.WriteLine numbers[at]
        finally
            box <- outer
        box <- mine
    finally
        box.Text <- text.Trim()

let badReset (text: string) (numbers: int[]) =
    let mutable line = "none"
    for number in numbers do
        if number <> 0 then line <- "again"
        use scope = Temporary.Open()
        try
            Console.WriteLine(100 / number)
            line <- text.Trim()
        finally
            Console.WriteLine line

let badBefore (text: string) (numbers: int[]) =
    let mutable box: Box = null
    for number in numbers do
        use scope = Temporary.Open()
        if not (isNull box) then Console.WriteLine box.Text
        box <- Box()
        box.Text <- text.Trim()

let badMaybe (text: string) (mine: bool) (outer: Box) =
    use scope = Temporary.Open()
    let mutable box: Box = null
    if mine then box <- Box()
    elif text.Length > 3 then box <- outer
    if not (isNull box) then box.Text <- text.Trim()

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
    let kept = Box()
    File.WriteAllText("byte.txt", "A")
    for i in 0 .. 100 do
        if work " tea " numbers 1 <> 20 then exit 1
        if firstByte "byte.txt" <> 65 || nulls " tea " numbers 0 <> 10 then exit 4
        inner " tea " numbers 0 kept
        fill " tea " numbers 0
        if kept.Text <> "" then exit 5
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 2
    for i in 1 .. 3 do
        let before = cleaned
        let failed = try work " tea " numbers 2 = 0 with _ -> true
        if not failed || cleaned <> before + 3 then exit 3
        if not (try firstByte "missing.txt" = 0 with _ -> true) then exit 6
        if not (try nulls " tea " numbers 2 = 0 with _ -> true) then exit 7
        if not (try inner " tea " numbers 2 kept; false with _ -> true) || kept.Text <> "" then exit 8
    Console.WriteLine "finally passed"
    0
