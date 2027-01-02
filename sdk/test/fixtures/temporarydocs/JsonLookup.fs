open System
open System.Text.Json

// docs:optional
[<Safety "All elements are used before the scope closes">]
let printDates (work: Arena) (json: string) =
    use scope = work.OpenObjectScope()
    use doc = JsonDocument.Parse(json)
    let root = doc.RootElement
    let mutable died = JsonElement()
    if root.TryGetProperty("died", &died) then
        Console.WriteLine($"died {died.GetInt32()}")
    else
        Console.WriteLine("no date of death")
    let mutable value = 0uy
    let small = root.GetProperty("born").TryGetByte(&value)
    Console.WriteLine($"born fits a byte: {small}")
// docs:end

// docs:clone
[<Safety "Both documents stay here. Only the number leaves">]
let readCopy (work: Arena) (json: string) =
    use scope = work.OpenObjectScope()
    let kept =
        use doc = JsonDocument.Parse(json)
        doc.RootElement.[1].Clone()
    kept.GetProperty("a").[1].GetInt32()
// docs:end

// docs:run
[<Safety "Both functions close their scopes before the arena is destroyed">]
let run () =
    let work = Arena.Create(16un * 1024un)
    try
        printDates work """{"born":1815}"""
        printDates work """{"born":7,"died":70}"""
        Console.WriteLine(readCopy work """[1, {"a": [2, 3]}]""")
    finally
        work.Destroy()

run ()
// docs:end
