// The contracts of specs/Contracts.cs, in F#, compiled against zerocore as
// F# programs are (check.sh): the same chain, the same
// results. Contract's calls are [Conditional("CONTRACTS_FULL")], which F#
// honours too, also through the inline helpers of Helpers.fs: built
// without the symbol, they are gone.
module Rates

open System
open ContractHelpers

/// <summary>Checks a specification for every allowed input. A Boolean result must be true.</summary>
[<AttributeUsage(AttributeTargets.Method)>]
type ProveAttribute() = inherit Attribute()

/// <summary>Expects a counterexample. To expect a skip, prefix the reason with <c>skipped:</c> and a space.</summary>
[<AttributeUsage(AttributeTargets.Method)>]
type ProveFailsAttribute(reason: string) =
    inherit Attribute()
    /// <summary>Text the expected diagnostic must contain, or null to accept any counterexample.</summary>
    member _.Reason = reason

// Levels 3, 4 and 5 have a rate.
let rateFor (level: int) =
    requires (level >= 3 && level <= 5)
    ensures (result<int> () >= 30 && result<int> () <= 50)
    level * 10

// Passes its requirement up to its callers.
let rateOf (level: int) =
    requires (level >= 3 && level <= 5)
    ensures (result<int> () >= 30)
    rateFor level

// Reads the input: checks it before it reaches rateOf.
let parse (input: int) =
    ensures (result<int> () = 0 || result<int> () >= 30)
    if input < 3 || input > 5 then 0 else rateOf input

// Forgets the check: input 6 reaches rateFor.
[<ProveFails("breaks the Requires of Rates::rateFor")>]
let parseUnchecked (input: int) =
    ensures (result<int> () >= 0)
    rateFor input

// Checks, but one too far.
[<ProveFails("breaks the Requires of Rates::rateOf")>]
let parseOffByOne (input: int) =
    ensures (result<int> () >= 0)
    if input >= 3 && input <= 6 then rateOf input else 0

// Promises more than rateFor does: rateFor 5 is 50.
[<ProveFails("breaks its Ensures")>]
let discounted (level: int) =
    requires (level >= 3 && level <= 5)
    ensures (result<int> () <= 40)
    rateFor level

[<Prove>]
let parseNeverBetween (input: int) =
    let rate = parse input
    rate = 0 || rate >= 30

// The same chain over an array: the requirement is about an index.
// rates holds levels 0..5; only 3..5 are priced.
let price (rates: int[]) (level: int) =
    requires (match rates with null -> false | r -> r.Length = 6)  // F# passes null arrays too
    requires (level >= 3 && level <= 5)
    rates.[level]

let priceOf (rates: int[]) (input: int) =
    requires (match rates with null -> false | r -> r.Length = 6)
    if input >= 3 && input <= 5 then price rates input else -1

// Any table: rates.[5] may not be there.
[<ProveFails("breaks the Requires of Rates::price")>]
let priceAnyTable (rates: int[]) (input: int) =
    if input = 5 then price rates input else -1

// A call into zerocore is proved too: its Math.Clamp is read and run.
let clamped (input: int) =
    ensures (result<int> () >= 30 && result<int> () <= 50)
    rateFor (System.Math.Clamp(input, 3, 5))

// Clamped to the wrong range: 6 reaches rateFor.
[<ProveFails("breaks the Requires of Rates::rateFor")>]
let clampedWrong (input: int) =
    ensures (result<int> () >= 30)
    rateFor (System.Math.Clamp(input, 3, 6))
