module Calls

open Zero.Reflection

type Order = { mutable Total: int; Tier: string }
type Payment = Cash | Card of id: int * owner: string
type Outcome<'T> = No | Yes of 'T

[<EntryPoint>]
let main _ =
    let order = Reflect.GetConstructors<Order>().[0].Invoke([| box 12; box "gold" |]) :?> Order
    let total = Reflect.GetProperties<Order>().[0]
    total.SetValue(order, box 21)
    let cases = Reflect.GetUnionCases<Payment>()
    let generic = Reflect.GetUnionCases<Outcome<int>>()
    if order.Total <> 21 || order.Tier <> "gold" then 1
    elif cases.Length <> 2 || cases.[0].Name <> "Cash" || cases.[1].Name <> "Card" then 2
    elif cases.[1].Tag <> 1 || not (cases.[1].GetParameterType(0).Equals(typeof<int>)) then 3
    else
        let cash = cases.[0].Create() :?> Payment
        let card = cases.[1].Create([| box 7; box "Ann" |]) :?> Payment
        let result = generic.[1].Create([| box 42 |]) :?> Outcome<int>
        match cash, card, result with
        | Cash, Card(7, "Ann"), Yes 42 ->
            Out.Line "reflection passed"
            0
        | _ -> 4
