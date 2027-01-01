module Emit

open System.IO
open Microsoft.FSharp.Quotations
open Microsoft.FSharp.Quotations.Patterns
open Microsoft.FSharp.Quotations.DerivedPatterns

// A quotation variable's identity determines which binder a splice refers to.
// Only our own identifiers and integer literals reach the generated source.
let render (kernel: Expr<int -> int>) =
    let bindings = ResizeArray<string>()
    let rec emit env (expr: Expr) =
        if expr.Type <> typeof<int> then
            failwithf "Expected an int, got %O" expr.Type
        match expr with
        | Value(:? int as n, _) -> sprintf "(%d)" n
        | Var v ->
            match List.tryFind (fun (key, _) -> key = v) env with
            | Some (_, name) -> name
            | None -> failwithf "Unbound variable %s" v.Name
        | Let(v, value, body)
        | Application(Lambda(v, body), value) ->
            // Evaluate the argument once, even when the lambda uses it twice.
            let rhs = emit env value
            let name =
                match value with
                | Var _ -> rhs
                | _ ->
                    let id = $"v{bindings.Count}"
                    bindings.Add($"    let {id} = {rhs}")
                    id
            emit ((v, name) :: env) body
        | SpecificCall <@ (+) @> (_, _, [a; b]) -> $"({emit env a} + {emit env b})"
        | SpecificCall <@ (-) @> (_, _, [a; b]) -> $"({emit env a} - {emit env b})"
        | SpecificCall <@ (*) @> (_, _, [a; b]) -> $"({emit env a} * {emit env b})"
        | _ -> failwithf "Unsupported quotation: %O" expr

    match kernel with
    | Lambda(arg, body) ->
        let result = emit [(arg, "x")] body
        bindings.Add($"    {result}")
        String.concat "\n" bindings
    | _ -> failwith "Expected an int -> int lambda"

let write path kernel =
    let body = render kernel
    File.WriteAllText(path, $"""module Kernel

open System.Runtime.CompilerServices

[<MethodImpl(MethodImplOptions.NoInlining)>]
let run (x: int) =
{body}
""")
