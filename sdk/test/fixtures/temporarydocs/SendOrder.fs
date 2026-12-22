open System

let sendOrder (id: int) = task {
    let! (line: string) = File.ReadAllTextAsync("order.txt")
    let fields = line.Trim().Split(',')
    if fields.Length <> 2 then
        return 0
    else
        let label = fields[0].ToUpper() + " x " + fields[1].Trim()
        do! File.WriteAllTextAsync("ticket.txt", label)
        Console.Write("Sent order ")
        Console.Write(id)
        Console.Write(": ")
        Console.WriteLine(label)
        return 1
}

let run () = task {
    File.WriteAllText("order.txt", "  apple, 3 ")
    let kitchen = Temporary.AsyncHandler(fun id -> sendOrder id)
    let! sent = kitchen.RunAsync(7)
    if sent = 0 then
        Console.WriteLine("Expected an item and a quantity.")
}

(run ()).Wait()
