module Example

open Zero.Reflection

// docs:order
type Order = { Total: int; Tier: string }
// docs:end
type Box<'T> = { Item: 'T }

[<EntryPoint>]
let main _ =
    // docs:read-total
    let order = { Total = 42; Tier = "gold" }
    let fields = Reflect.GetProperties<Order>()
    let mutable total = 0
    for property in fields do
        if property.Name = "Total" && property.PropertyType = typeof<int> then
            total <- unbox<int> (property.GetValue order)
    // docs:end
    let box = { Item = "hello" }
    let item = Reflect.GetProperties<Box<string>>().[0]
    if total <> 42 || fields.Length <> 2 || fields.[0].Name <> "Total" ||
       unbox<int> (fields.[0].GetValue order) <> 42 ||
       fields.[1].Name <> "Tier" ||
       unbox<string> (fields.[1].GetValue order) <> "gold" ||
       unbox<string> (item.GetValue box) <> "hello" then 1
    else
        Out.Line "reflection passed"
        0
