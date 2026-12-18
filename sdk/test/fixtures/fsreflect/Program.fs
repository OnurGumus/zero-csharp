module Example

open Zero.Reflection

type Order = { Total: int; Tier: string }
type Box<'T> = { Item: 'T }

[<EntryPoint>]
let main _ =
    let order = { Total = 42; Tier = "gold" }
    let fields = Reflect.GetProperties<Order>()
    let box = { Item = "hello" }
    let item = Reflect.GetProperties<Box<string>>().[0]
    if fields.Length <> 2 || fields.[0].Name <> "Total" ||
       unbox<int> (fields.[0].GetValue order) <> 42 ||
       fields.[1].Name <> "Tier" ||
       unbox<string> (fields.[1].GetValue order) <> "gold" ||
       unbox<string> (item.GetValue box) <> "hello" then 1
    else
        Out.Line "reflection passed"
        0
