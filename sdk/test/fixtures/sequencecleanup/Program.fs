module Program
open System

let once consume =
    let mutable disposals = 0
    let rows = seq {
        try
            yield "row"
            raise (FormatException())
        finally
            disposals <- disposals + 1
    }
    try
        consume rows
        false
    with :? FormatException -> disposals = 1

let zipped () =
    let mutable first = 0
    let mutable second = 0
    let a = seq {
        try yield 1
        finally
            first <- first + 1
            raise (FormatException())
    }
    let b = seq {
        try yield 2
        finally second <- second + 1
    }
    try
        Seq.zip a b |> Seq.head |> ignore
        false
    with :? FormatException -> first = 1 && second = 1

[<EntryPoint>]
let main _ =
    if not (once (Seq.iter ignore)) then 1
    elif not (once (Seq.toList >> ignore)) then 2
    elif not (once (Seq.length >> ignore)) then 3
    elif not (once (Seq.fold (fun n _ -> n + 1) 0 >> ignore)) then 4
    elif not (once (Seq.iter (fun _ -> raise (FormatException())))) then 5
    elif not (zipped ()) then 6
    else
        Console.WriteLine("PASS")
        0
