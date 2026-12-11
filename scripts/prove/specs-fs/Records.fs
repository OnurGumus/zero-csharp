// specs/Records.cs's pricing rules over an F# record: the same results.
module Pricing

open System
open ContractHelpers
open Rates

type Tier =
    | Basic = 0
    | Silver = 1
    | Gold = 2

type Order = { Total: int; Tier: Tier; Coupon: bool }

let rawDiscount (o: Order) =
    let tier = if o.Tier = Tier.Gold then 15 elif o.Tier = Tier.Silver then 10 else 0
    tier + (if o.Coupon then 10 else 0) + (if o.Total >= 1000 then 5 else 0)

// "No one gets more than 25% off": Gold, a coupon and a big order make 30.
[<ProveFails("breaks its Ensures")>]
let discount (o: Order) =
    ensures (result<int> () <= 25)
    rawDiscount o

let discountCapped (o: Order) =
    ensures (result<int> () >= 0 && result<int> () <= 25)
    Math.Min(rawDiscount o, 25)

// A record made here keeps what it was given; a copy changes one field.
[<Prove>]
let newOrderKeepsTotal (total: int) =
    { Total = total; Tier = Tier.Silver; Coupon = true }.Total = total

[<Prove>]
let withKeepsTheRest (o: Order) =
    let plain = { o with Coupon = false }
    plain.Total = o.Total && plain.Tier = o.Tier && not plain.Coupon
