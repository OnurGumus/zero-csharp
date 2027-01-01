#load "Emit.fs"

open Microsoft.FSharp.Quotations

// Both binders are called x. The final subtraction uses the outer one.
let square = <@ fun (x: int) -> x * x @>
let body = Emit.render <@ fun x -> (%square) (x + 1) - x @>
if body <> "    let v0 = (x + (1))\n    ((v0 * v0) - x)" then
    failwithf "Splice changed scope or duplicated the argument:\n%s" body

let local = Emit.render <@ fun x -> let x = x + 1 in x * x @>
if local <> "    let v0 = (x + (1))\n    (v0 * v0)" then
    failwithf "Shadowed binding changed scope:\n%s" local

let reject (reason: string) expr =
    let result =
        try Ok (Emit.render expr)
        with Failure message -> Error message
    match result with
    | Error message when message.Contains(reason) -> ()
    | _ -> failwithf "Expected %s, got %A" reason result

reject "Unsupported quotation" <@ fun x -> x / 2 @>
reject "Unsupported quotation" <@ fun x -> Checked.(+) x 1 @>
reject "Unsupported quotation" <@ fun x -> if x > 0 then x else 0 @>
let free = Expr.Var(Var("x", typeof<int>)) |> Expr.Cast<int>
reject "Unbound variable" <@ fun x -> x + %free @>
printfn "Quotation checks passed"
