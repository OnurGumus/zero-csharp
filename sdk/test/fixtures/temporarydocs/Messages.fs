// docs:write
open System

[<Safety "The lines are printed before the scope and arena close">]
let printMessages (path: string) =
    let work = Arena.Create(4096un)
    try
        use scope = work.OpenObjectScope()
        File.WriteAllText(path, "naïve café\n")
        File.AppendAllText(path, "snow ☃ and a clef 𝄞\n")
        for line in File.ReadAllLines(path) do
            Console.WriteLine(line)
    finally
        work.Destroy()

printMessages "messages.txt"
// docs:end

// docs:read
[<Safety "Only the length leaves this function">]
let messageLength (path: string) =
    let arena = Arena.Create(4096un)
    let length =
        match File.TryReadAllText(arena, path) with
        | true, text -> text.Length
        | false, _ -> -1
    arena.Destroy()
    length

Console.WriteLine(messageLength "messages.txt")
Console.WriteLine(messageLength "missing.txt")
// docs:end

// docs:count
[<Safety "Only the count leaves the scope">]
let countLines (work: Arena) (path: string) =
    use scope = work.OpenObjectScope()
    let lines = File.ReadAllLines(path)
    lines.Length

[<Safety "Every call to countLines finishes before the arena closes">]
let repeat (path: string) =
    let work = Arena.Create(4096un)
    try
        for i in 1 .. 3 do
            Console.WriteLine(countLines work path)
        Console.WriteLine(work.Used)
    finally
        work.Destroy()

repeat "messages.txt"
// docs:end
