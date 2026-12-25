module Program
open System

let mutable order = 0
let step n = order <- order * 10 + n

let work fail =
    step 1
    if fail then raise (ArgumentNullException("x"))

let run fail =
    try
        try work fail
        finally step 2
    with
    | :? ArgumentException -> step 3

// docs:parse
let parse (text: string) =
    try System.Int32.Parse(text)
    with :? System.FormatException -> -1
// docs:end

[<EntryPoint>]
let main _ =
    run false
    if order <> 12 then 1
    else
        order <- 0
        run true
        if order <> 123 then 2
        elif parse "bad" <> -1 || parse "42" <> 42 then 3
        else
            Console.WriteLine("PASS")
            0
