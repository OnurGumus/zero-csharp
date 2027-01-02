open System

// docs:bytes
let countBytes (chunk: Span<byte>) =
    if chunk.IsEmpty then -1L
    else
        let mutable total = 0L
        let mutable count = In.Read(chunk)
        while count > 0 do
            total <- total + int64 count
            count <- In.Read(chunk)
        total
// docs:end

// docs:keys
let has (key: ConsoleKeyInfo) (modifier: ConsoleModifiers) =
    if key.Modifiers &&& modifier <> enum 0 then 1 else 0

let printKey (key: ConsoleKeyInfo) =
    let shift = has key ConsoleModifiers.Shift
    let alt = has key ConsoleModifiers.Alt
    let ctrl = has key ConsoleModifiers.Control
    let code = int key.Key
    let character = int key.KeyChar
    use scope = Temporary.Open()
    Console.Write($"key {code,3} char {character,4} ")
    Console.WriteLine($"shift {shift} alt {alt} ctrl {ctrl}")

let readKeys () =
    let mutable key = Console.ReadKey(true)
    while key.KeyChar <> 'q' do
        printKey key
        key <- Console.ReadKey(true)
// docs:end

readKeys ()
Console.WriteLine(countBytes (Span<byte>(Array.zeroCreate<byte> 7)))
