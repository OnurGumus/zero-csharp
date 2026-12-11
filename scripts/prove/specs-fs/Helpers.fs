// Contract calls as F# functions. Inline, so fsc puts the Contract call
// itself in the caller and [Conditional("CONTRACTS_FULL")] applies there.
// In an assembly of their own: the prover proves the contracts of the last
// assembly it is given, and these only pass theirs on.
module ContractHelpers

open System.Diagnostics.Contracts

let inline requires c = Contract.Requires c
let inline ensures c = Contract.Ensures c
let inline result<'T> () = Contract.Result<'T>()
