// docs:splice
module Kernel

open System.Runtime.CompilerServices

let step = ZeroQuotation.compile <@ fun x -> 3 * x + 1 @>

[<MethodImpl(MethodImplOptions.NoInlining)>]
let run =
    ZeroQuotation.compile <@ fun x -> (%step) ((%step) ((%step) x)) @>
// docs:end

// docs:repeat
let five =
    ZeroQuotation.compile (
        let rec repeat n =
            if n = 0 then <@ fun (x: int) -> x @>
            else <@ fun x -> (%step) ((%(repeat (n - 1))) x) @>
        repeat 5)
// docs:end

// The argument and the lambda bind different variables named x.
let add = ZeroQuotation.compile <@ fun (x: int) y -> x + y @>
let square = ZeroQuotation.compile <@ fun (x: int) -> x * x @>
let difference = ZeroQuotation.compile <@ fun x -> (%square) ((%add) x 1) - x @>

let clamp =
    ZeroQuotation.compile <@ fun x ->
        let x = x - 1
        if x < 0 then -x elif x >= 10 then 10 else x @>

let inside = ZeroQuotation.compile <@ fun x -> x >= 0 && x < 10 @>
let outside = ZeroQuotation.compile <@ fun x -> not ((%inside) x) @>

#if ZERO_DOTNET
let target = ZeroQuotation.compile <@ 10 + 1 @>
#else
let target = ZeroQuotation.compile <@ 11 @>
#endif

// Target code must stay on the target. Text that looks like a marker is inert.
let print () = Out.Line("ZeroQuotation.compile <@ x @>")
