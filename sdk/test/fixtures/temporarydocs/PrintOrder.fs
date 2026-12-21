open System

let printOrder (input: string) =
    use scope = Temporary.Open()
    let fields = input.Trim(' ', '\t').Split(',')
    Console.Write(fields[0].ToUpper())
    Console.Write(": ")
    Console.WriteLine(fields[1].Trim())

printOrder "  apple, 3 "
printOrder "\tpear, 12 "
