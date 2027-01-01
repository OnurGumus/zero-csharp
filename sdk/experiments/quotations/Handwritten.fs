module Kernel

open System.Runtime.CompilerServices

[<MethodImpl(MethodImplOptions.NoInlining)>]
let run (x: int) =
    let a = x * 3 + 1
    let b = a * 3 + 1
    b * 3 + 1
