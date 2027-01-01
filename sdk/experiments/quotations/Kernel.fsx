#load "Emit.fs"

open Microsoft.FSharp.Quotations

// Specialize a fixed number of steps at build time.
let rec repeat count (step: Expr<int -> int>) =
    match count with
    | n when n < 0 -> invalidArg "count" "Expected a nonnegative step count"
    | 0 -> <@ fun x -> x @>
    | 1 -> step
    | _ ->
        let previous = repeat (count - 1) step
        <@ fun x -> (%step) ((%previous) x) @>

let affine scale offset : Expr<int -> int> =
    <@ fun x -> x * scale + offset @>

let kernel = repeat 3 (affine 3 1)
Emit.write fsi.CommandLineArgs.[1] kernel
