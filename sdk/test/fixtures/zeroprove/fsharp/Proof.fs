module Temperature

open System.Diagnostics.Contracts

let aboveFreezing (value: int) =
    Contract.Ensures(Contract.Result<int>() >= 0)
#if DEBUG
    0
#else
    value
#endif

let check (value: int) =
    Contract.Ensures(Contract.Result<int>() >= 0)
    Contract.Assert(value >= 0)
    if value < 0 then 0 else value
