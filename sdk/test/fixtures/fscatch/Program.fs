// Catch.result and Catch.Run (lib/Catch.cs) from F#: a raise comes back as a
// value, and files opened with use are closed after it. Also what fsc
// emits for an incomplete match (MatchFailureException), and lock.
#nowarn "25" // describe below leaves cases out on purpose
open System
open System.IO

let mutable failed = 0

let check ok (what: string) =
    if ok then printfn "ok   %s" what
    else
        printfn "FAIL %s" what
        failed <- failed + 1

let rec deep n : int = if n = 0 then failwith "deep" else deep (n - 1) + 1

// Copies a file and returns its size.
let download (url: string) (path: string) : int64 =
    use source = new FileStream(url, FileMode.Open, FileAccess.Read)
    use target = new FileStream(path, FileMode.Create)
    source.CopyTo target
    target.Length

let report url path =
    // docs:result
    match Catch.result (fun () -> download url path) with
    | Ok size -> printfn "%d bytes" size
    | Error (:? IOException as e) -> printfn "couldn't: %s" e.Message
    | Error e -> raise e
    // docs:end

check (Catch.result (fun () -> 6 * 7) = Ok 42) "Catch.result: Ok with the result"

match Catch.result (fun () -> deep 3) with
| Error e -> check (e.Message = "deep") "Catch.result: Error with what failwith raised"
| Ok _ -> check false "Catch.result: Error with what failwith raised"

let e = Catch.Run(fun () -> raise (InvalidOperationException "direct"))
check (not (isNull e) && e.Message = "direct") "Catch.Run: the exception"
check (isNull (Catch.Run(fun () -> ()))) "Catch.Run: null when nothing is raised"

let rejectsBinary (parse: string -> int) (s: string) =
    match Catch.result (fun () -> parse s) with
    | Error (:? FormatException) -> true
    | _ -> false

check (rejectsBinary int "0b101\000" && rejectsBinary Checked.int32 "-0B1_01\000"
       && int "0B1_01" = 5 && Checked.int "0b11111111111111111111111111111111" = -1)
    "binary integers reject trailing NULs"

// An inner matching handler returns normally to Catch.result.
// Its implicit rethrow still reaches the caller for a different type.
let typedHandler n =
    try
        if n < 0 then raise (ArgumentException(string n))
        raise (IOException(string n))
    with :? IOException -> 0

check (Catch.result (fun () -> typedHandler 2) = Ok 0) "typed handler catches before Catch.result"
check (match Catch.result (fun () -> typedHandler -1) with
       | Error (:? ArgumentException as e) -> e.Message = "-1"
       | _ -> false) "typed handler rethrows an unmatched exception"

let mutable kept: FileStream = null
let halfway: Result<unit, exn> =
    Catch.result (fun () ->
        use f = new FileStream("fscatch.tmp", FileMode.Create, FileAccess.Write)
        kept <- f
        f.Write([| 1uy; 2uy |], 0, 2)
        f.Flush() // what's still buffered at a raise is lost
        failwith "halfway")
check ((match halfway with Error _ -> true | Ok _ -> false) && not kept.CanWrite)
    "a file opened with use is closed after a raise"

report "fscatch.tmp" "fscatch-copy.tmp"
let missing = "no-such-file"
let full = Path.GetFullPath(missing)
let missingResult = Catch.result (fun () -> download missing "fscatch-copy.tmp")
check (match missingResult with
       | Error (:? FileNotFoundException as error) ->
           error.FileName = full && error.Message = "Could not find file '" + full + "'."
       | _ -> false) "missing file reports its full path"

let outer =
    Catch.result (fun () ->
        match Catch.result (fun () -> failwith "inner") with
        | Error e -> raise e
        | Ok () -> ())
check (match outer with Error e -> e.Message = "inner" | Ok _ -> false) "raised again, it goes to the outer one"

let describe (n: int) =
    match n with
    | 1 -> "one"
    | 2 -> "two"

let missed = Catch.result (fun () -> describe 3)
check (match missed with Error (MatchFailureException (_, line, _)) -> line > 0 | _ -> false) "an incomplete match raises MatchFailureException"
check (match missed with Error e -> e.Message = "The match cases were incomplete" | Ok _ -> false) "with .NET's message"

let gate = obj ()
check (lock gate (fun () -> describe 2) = "two") "lock runs the function and returns its result"

File.Delete "fscatch.tmp" |> ignore
File.Delete "fscatch-copy.tmp" |> ignore
printfn "%s" (if failed = 0 then "All checks passed." else sprintf "%d checks failed." failed)
if failed <> 0 then Environment.Exit failed
