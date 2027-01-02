module Program

#if CONTRACTS_FULL
open System.Diagnostics.Contracts

// Checked by dotnet build -p:ZeroProve=true, including Int32 wraparound.
let threeSteps (x: int) =
    Contract.Ensures(Contract.Result<int>() = 27 * x + 13)
    Kernel.run x

let fiveSteps (x: int) =
    Contract.Ensures(Contract.Result<int>() = 243 * x + 121)
    Kernel.five x

let scope (x: int) =
    Contract.Ensures(Contract.Result<int>() = (x + 1) * (x + 1) - x)
    Kernel.difference x

let bounds (x: int) =
    Contract.Ensures(Contract.Result<bool>() = (x < 0 || x >= 10))
    Kernel.outside x
#endif

[<EntryPoint>]
let main _ =
    Kernel.print ()
    for x in -2 .. 2 do
        Out.Line("result ", int64 (Kernel.run x))
    Out.Line("five ", int64 (Kernel.five 1))
    Out.Line("difference ", int64 (Kernel.difference 3))
    Out.Line("clamp ", int64 (Kernel.clamp -3 + Kernel.clamp 16))
    Out.Line("target ", int64 Kernel.target)
    if Kernel.outside 0 || not (Kernel.outside 10) then 1 else 0
