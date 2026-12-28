module Program
open System

let mutable order = 0
let step n = order <- order * 10 + n

let catchOutside i =
    try
        use scope = Temporary.Open()
        [|42|].[i]
    with :? IndexOutOfRangeException -> -1

let catchInside i =
    use scope = Temporary.Open()
    let cells = [|42|]
    try cells.[i]
    with :? IndexOutOfRangeException -> cells.[0] + 1

#if REJECT
let saveError (errors: exn[]) i =
    use scope = Temporary.Open()
    try [|42|].[i]
    with :? IndexOutOfRangeException as error ->
        errors.[0] <- error
        -1
#endif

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

exception Refused of string
exception Late of days: int * reason: string

let own work =
    try work (); "none"
    with Refused reason -> reason

let condition (retry: bool) work =
    try work (); "none"
    with e when retry -> e.Message

// fsc reads this through a property.
let mutable listening = false
let whenListening work =
    try work (); "none"
    with e when listening -> e.Message

let typed (last: bool) work =
    try work (); "none"
    with :? FormatException as e when not last -> e.Message

let mixed (retry: bool) work =
    try work (); "none"
    with
    | Refused reason -> reason
    | :? FormatException when retry -> "format"
    | Late (days, reason) when days > 3 -> reason

// An exception that no case accepts goes on to the next handler, and the
// finally between the two runs once.
let passed (inner: (unit -> unit) -> string) (error: exn) =
    order <- 0
    try
        try inner (fun () -> raise error)
        finally step 1
    with e -> step 2; if obj.ReferenceEquals(e, error) && order = 12 then "passed" else "wrong"

// In Release, fsc makes a tail call of the last call in these.
let ending (next: string -> string -> string) work =
    try work () with :? FormatException -> step 4
    next "a" "b"
[<Safety "only a number leaves the scope">]
let measured (work: Arena) = arena work {
    use stream = new System.IO.MemoryStream()
    stream.WriteByte 1uy
    return int stream.Length }
// Two functions that end by calling each other must not fill the stack.
#if DEBUG
let rounds = 1000
#else
let rounds = 3_000_000
#endif
let rec reading n =
    (try (if n = 3 then raise (FormatException "bad")) with :? FormatException -> step 5)
    waiting (n + 1)
and waiting n =
    (try () finally (if n = 4 then step 6))
    if n > rounds then n else reading (n + 1)
let ends () =
    order <- 0
    let text = ending (fun a b -> a + b) (fun () -> raise (FormatException "bad"))
    text = "ab" && order = 4 && measured (Arena.Create()) = 1 &&
        (order <- 0; reading 1 > rounds) && order = 56

let listens () =
    let fail () = raise (FormatException "bad")
    let first = try whenListening fail with _ -> "passed on"
    listening <- true
    first = "passed on" && whenListening fail = "bad"

// finally and use work in a sequence. A with doesn't, so the build refuses it.
let closed () =
    let numbers = seq {
        try
            yield 1
            raise (FormatException "bad")
        finally step 2 }
    order <- 0
    try (for n in numbers do step n)
    with :? FormatException -> step 3
    order = 123
#if SEQUENCE
let ignored = seq {
    try yield 1
    with _ -> yield 2 }
#endif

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
    && own (throw (Refused "r")) = "r" && passed own format = "passed"
    && condition true (throw format) = "bad" && passed (condition false) format = "passed"
    && typed false (throw format) = "bad" && passed (typed true) format = "passed"
    && passed (typed false) argument = "passed"
    && mixed true (throw format) = "format" && mixed false (throw (Late (4, "l"))) = "l"
    && passed (mixed false) format = "passed" && passed (mixed true) (Late (1, "l")) = "passed"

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
        elif not (closed ()) then 5
        elif not (listens ()) then 6
        elif not (ends ()) then 7
        elif catchOutside 0 <> 42 || catchOutside 1 <> -1 then 8
        elif catchInside 0 <> 42 || catchInside 1 <> 43 then 9
        else
            Console.WriteLine("PASS")
            0
