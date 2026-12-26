module Program
open System
open System.Collections.Generic

// docs:ask
let greet () =
    use scope = Temporary.Open()
    Console.Write("Your name? ")
    let name = Console.ReadLine()
    if isNull name then false
    else
        Console.WriteLine("Hello, " + name.Trim() + "!")
        true
// docs:end

// Ask again until the answer is a number.
let askNumber () =
    use scope = Temporary.Open()
    let mutable number = 0
    let mutable line = Console.ReadLine()
    while not (isNull line) && not (Int32.TryParse(line, &number)) do
        Console.WriteLine("'" + line + "' is not a number")
        line <- Console.ReadLine()
    if isNull line then -1 else number

// docs:order
let readOrder () =
    use scope = Temporary.Open()
    let prices = List<int>()
    let totals = Dictionary<string, int>()
    let mutable line = Console.ReadLine()
    while not (isNull line) && line <> "done" do
        let parts = line.Split(' ')
        let mutable price = 0
        if parts.Length = 2 && Int32.TryParse(parts[1], &price) then
            prices.Add(price)
            totals[parts[0]] <- price
        else
            Console.WriteLine("Skipped: " + line)
        line <- Console.ReadLine()
    let mutable sum = 0
    for i in 0 .. prices.Count - 1 do
        sum <- sum + prices[i]
    Console.WriteLine($"{totals.Count} dishes, {sum}")
    sum
// docs:end

let readShort () =
    use scope = Temporary.Open()
    let lines: string[] = Array.zeroCreate 2
    for i in 0 .. lines.Length - 1 do
        lines[i] <- Console.ReadLine()
    Console.WriteLine(lines[1] + lines[0])
    let mutable count = 0
    let mutable c = Console.Read()
    while c >= 0 && c <> int '\n' do
        count <- count + 1
        c <- Console.Read()
    count

let length () = Console.ReadLine().Length

#if INLINED
let readCallback () = temporary { return length () }
#else
let readCallback () =
    use scope = Temporary.Open()
    length ()
#endif

#if REJECT
let mutable saved: string = null
let all: string[] = Array.zeroCreate 1

let badReturn () =
    use scope = Temporary.Open()
    Console.ReadLine()

let badSave () =
    use scope = Temporary.Open()
    let mutable line = Console.ReadLine()
    while not (isNull line) do
        saved <- line
        line <- Console.ReadLine()

let badArray () =
    use scope = Temporary.Open()
    all[0] <- Console.ReadLine()

let badWord () =
    use scope = Temporary.Open()
    let line = Console.ReadLine()
    if not (isNull line) then saved <- line.Split(' ')[0]

let badLate () =
    let mutable last: string = null
    for i in 0 .. 1 do
        if not (isNull last) then Console.WriteLine(last)
        use scope = Temporary.Open()
        last <- Console.ReadLine()
#endif

[<EntryPoint>]
let main _ =
    let mutable before = 0L
    for i in 0 .. 100 do
        if not (greet ()) then exit 1
        if askNumber () <> 12 then exit 2
        if readOrder () <> 13 then exit 3
        if readShort () <> 5 then exit 4
        if readCallback () <> 7 then exit 5
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 6
    // The end of input gives null, here and in the loops.
    if greet () || askNumber () <> -1 || readOrder () <> 0 then 7 else 0
