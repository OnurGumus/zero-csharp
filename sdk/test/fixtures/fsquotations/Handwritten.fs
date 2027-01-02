module Kernel

open System.Runtime.CompilerServices

let step x = 3 * x + 1

[<MethodImpl(MethodImplOptions.NoInlining)>]
let run x =
    let a = 3 * x + 1
    let b = 3 * a + 1
    3 * b + 1

let five x =
    let a = 3 * x + 1
    let b = 3 * a + 1
    let c = 3 * b + 1
    let d = 3 * c + 1
    3 * d + 1
let add (x: int) y = x + y
let square (x: int) = x * x
let difference x = square (x + 1) - x
let clamp x =
    let x = x - 1
    if x < 0 then -x elif x >= 10 then 10 else x
let inside x = x >= 0 && x < 10
let outside x = not (inside x)
let target = 11
let print () = Out.Line("ZeroQuotation.compile <@ x @>")
