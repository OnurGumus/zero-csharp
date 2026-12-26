module Program
open System
open Zero.Reflection

type Order = { Total: int; Tier: string }

// docs:column
let printColumn (order: Order) (column: string) =
    use scope = Temporary.Open()
    for property in Reflect.GetProperties<Order>() do
        if property.Name = column then
            Console.Write(column + " = ")
            Console.WriteLine(property.GetValue order)
// docs:end

// docs:total
let readTotal (order: Order) =
    use scope = Temporary.Open()
    let mutable total = 0
    for property in Reflect.GetProperties<Order>() do
        if property.Name = "Total" then
            match property.GetValue order with
            | :? int as n -> total <- n
            | _ -> ()
    total
// docs:end

// docs:make
let makeOrder (total: int) (tier: string) =
    use scope = Temporary.Open()
    let constructor = Reflect.GetConstructors<Order>()[0]
    let made = constructor.Invoke(box total, box tier) :?> Order
    made.Total
// docs:end

// docs:all
let printAll (item: obj) =
    use scope = Temporary.Open()
    for property in Reflect.GetProperties(item.GetType()) do
        Console.Write(property.Name + " = ")
        Console.WriteLine(property.GetValue item)
// docs:end

#if REJECT || FULL_ONLY
let mutable saved: obj = null

[<Sealed>]
type LeakingGetter() =
    member this.Total =
        saved <- this
        1

#endif
#if REJECT
[<Sealed>]
type LeakingConstructor(text: string) =
    do saved <- text

let badGetter () =
    use scope = Temporary.Open()
    let p = Reflect.GetProperties<LeakingGetter>()[0]
    p.GetValue(LeakingGetter()) |> ignore

let badConstructor (input: string) =
    use scope = Temporary.Open()
    let ctor = Reflect.GetConstructors<LeakingConstructor>()[0]
    ctor.Invoke(box (input + "!")) |> ignore

let badOutside (p: Property) (order: Order) =
    use scope = Temporary.Open()
    p.GetValue(order) |> ignore

let badInvoke (ctor: Constructor) (input: string) =
    use scope = Temporary.Open()
    ctor.Invoke(box (input + "!")) |> ignore

let badArray (other: Property) (order: Order) =
    use scope = Temporary.Open()
    let fields = Reflect.GetProperties<Order>()
    let alias = fields
    alias[0] <- other
    fields[0].GetValue(order) |> ignore

let badSetter (order: Order) =
    use scope = Temporary.Open()
    Reflect.GetProperties<Order>().[0].SetValue(order, box 15)

let badBox (order: Order) =
    use scope = Temporary.Open()
    saved <- Reflect.GetProperties<Order>().[0].GetValue(order)

let badDescriptor () =
    use scope = Temporary.Open()
    saved <- Reflect.GetProperties<Order>().[0]

let badInstance () =
    use scope = Temporary.Open()
    saved <- Reflect.GetConstructors<Order>().[0].Invoke(box 1, box "silver")

let badLate (order: Order) =
    let value =
        use scope = Temporary.Open()
        Reflect.GetProperties<Order>().[0].GetValue(order)
    Console.WriteLine(value)
#endif

[<EntryPoint>]
let main _ =
    let order = { Total = 42; Tier = "gold" }
    printColumn order "Tier"
    printColumn order "Color"
    printAll order
    if readTotal order <> 42 || makeOrder 7 "silver" <> 7 then exit 1
#if CHECK_HEAP
    let before = GC.GetTotalAllocatedBytes()
    for i in 0 .. 99 do
        if readTotal order <> 42 || makeOrder i "silver" <> i then exit 2
        printColumn order "Total"
        printAll order
    if GC.GetTotalAllocatedBytes() <> before then exit 3
#endif
    Console.WriteLine("reflection passed")
    0
