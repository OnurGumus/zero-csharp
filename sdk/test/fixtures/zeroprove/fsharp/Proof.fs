module Temperature

open System.Diagnostics.Contracts

let aboveFreezing (value: int) =
    Contract.Ensures(Contract.Result<int>() >= 0)
    // Deliberately false. Even in Release the proof must include Assert.
    Contract.Assert(value >= 0)
    if value < 0 then 0 else value
