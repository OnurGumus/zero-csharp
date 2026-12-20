open System

// docs:count
let countDishes () =
    use scope = Temporary.Open()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    order.Count
// docs:end

let mutable total = 0
for i in 1 .. 1000 do
    total <- total + countDishes ()

Console.WriteLine(total)
