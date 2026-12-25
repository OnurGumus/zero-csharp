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

// fsc compiles each of these to a filter or a catch of its own shape.
let named work =
    try work (); "none"
    with :? FormatException as e -> e.Message

let last work =
    try work (); "none"
    with
    | :? FormatException -> "format"
    | e -> e.Message

let several work =
    try work (); "none"
    with
    | :? FormatException -> "format"
    | :? ArgumentException as e when e.ParamName = "x" -> "x"
    | :? InvalidOperationException | :? NotSupportedException -> "either"

let everything work =
    try work (); "none"
    with e -> e.Message

let failure work =
    try work (); "none"
    with Failure message -> message

// An exception that no case accepts goes on to the next handler, and the
// finally between the two runs once.
let passed (inner: (unit -> unit) -> string) (error: exn) =
    order <- 0
    try
        try inner (fun () -> raise error)
        finally step 1
    with e -> step 2; if obj.ReferenceEquals(e, error) && order = 12 then "passed" else "wrong"

let format = FormatException "bad" :> exn
let disposed = ObjectDisposedException "d" :> exn
let argument = ArgumentException("a", "y") :> exn

let matches () =
    let throw (e: exn) () : unit = raise e
    named (throw format) = "bad" && named ignore = "none"
    && passed named argument = "passed"
    && last (throw format) = "format" && last (throw (exn "other")) = "other"
    && several (throw format) = "format"
    && several (throw (ArgumentException("a", "x"))) = "x"
    && several (throw disposed) = "either" // a subclass
    && several (throw (NotSupportedException())) = "either"
    && passed several argument = "passed"
    && everything (throw format) = "bad"
    && failure (fun () -> failwith "f") = "f"
    && passed failure argument = "passed"

[<EntryPoint>]
let main _ =
    run false
    if order <> 12 then 1
    else
        order <- 0
        run true
        if order <> 123 then 2
        elif parse "bad" <> -1 || parse "42" <> 42 then 3
        elif not (matches ()) then 4
        else
            Console.WriteLine("PASS")
            0
