// Test: a null dereference, or an integer division by zero, inside
// Catch.result (lib/Catch.cs's Catch.Run as F# has it) comes back as the
// exception .NET raises: the part docs/how-to/errors/recover-from-errors.md shows
// next to Faults.cs's. Exit code = number of failed checks. The SDK's tests
// (fsharp_doc_samples) build it as an F# zero project's Program.fs and
// compare what it prints with tests/expected/Faults.fs.txt.

open System
open System.Runtime.CompilerServices

let mutable failures = 0
let check (name: string) ok =
    if not ok then
        failures <- failures + 1
        printfn "  failed: %s" name

// Opaque to the compiler, so the faults happen when the program runs.
[<MethodImpl(MethodImplOptions.NoInlining)>]
let noText () : string = null

[<MethodImpl(MethodImplOptions.NoInlining)>]
let opaque (value: int) = value

// docs:catch-null
let length: Result<int, exn> = Catch.result (fun () -> noText().Length)
// Error (NullReferenceException)
// docs:end
check "null" (match length with Error (:? NullReferenceException) -> true | _ -> false)

let quotient: Result<int, exn> = Catch.result (fun () -> 7 / opaque 0)
check "divide" (match quotient with Error (:? DivideByZeroException) -> true | _ -> false)

let overflow: Result<int, exn> = Catch.result (fun () -> opaque Int32.MinValue / opaque -1)
check "overflow" (match overflow with Error (:? OverflowException) -> true | _ -> false)

printfn "%s" (if failures = 0 then "All checks passed." else sprintf "%d checks FAILED." failures)
exit failures
