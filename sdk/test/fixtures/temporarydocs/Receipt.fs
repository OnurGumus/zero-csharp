open System

let makeReceipt (dish: string) =
    temporary {
        let line = "Dish: " + dish
        return line + " x 2"
    }

let receipt = makeReceipt "Soup"
Console.WriteLine(receipt)
