// specs/Heap.cs's objects that hold objects, in F#: a record holding a
// record, a closed class hierarchy and its virtual calls.
module Heap

open Rates

type Customer = { Id: int; mutable Visits: int }

type Sale = { Amount: int; Buyer: Customer }

[<Prove>]
let buyerOfNew (id: int) =
    let sale = { Amount = 1; Buyer = { Id = id; Visits = 0 } }
    sale.Buyer.Id = id

// A field of an F# type isn't null: F# can't make it so.
[<Prove>]
let buyerIsThere (a: Sale) = a.Buyer.Id = a.Buyer.Id

// Two sales may have one buyer: a visit counted on one shows on the other.
[<ProveFails("returns false")>]
let visitsAreSeparate (a: Sale) (b: Sale) =
    let before = b.Buyer.Visits
    a.Buyer.Visits <- a.Buyer.Visits + 1
    b.Buyer.Visits = before

// Closed: its constructor is internal, and each class of it sealed.
[<AbstractClass>]
type Animal internal () =
    abstract Legs: unit -> int

[<Sealed>]
type Bird() =
    inherit Animal()
    override _.Legs() = 2

[<Sealed>]
type Dog() =
    inherit Animal()
    override _.Legs() = 4

[<Prove>]
let legsOfAny (a: Animal) =
    match a with
    | :? Bird -> a.Legs() = 2
    | _ -> a.Legs() = 4

[<ProveFails("casts a Bird to Dog")>]
let everyAnimalIsADog (a: Animal) = (a :?> Dog).Legs() = 4

// A constructor's object is new: its F# field is null until the
// constructor stores it, not "never null". Its division by zero is found.
type Ledger =
    val Buyer: Customer
    val Total: int
    [<ProveFails("divides by zero")>]
    new(c: Customer, d: int) = { Buyer = c; Total = 100 / d }
