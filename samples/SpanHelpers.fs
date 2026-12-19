// Test the F# span helpers without enabling native pointer warnings.
open System
open Microsoft.FSharp.Core.ZeroSpanHelpers

#if ZERO_DOTNET
[<Struct>]
type WithReference = { Text: string }
#endif

let mutable failures = 0
let check name ok =
    if not ok then
        failures <- failures + 1
        printfn "  failed: %s" name

let test () =
    let chars = Span.stackalloc<char> 3
    chars[0] <- '1'
    chars[1] <- '2'
    chars[2] <- '3'
    let readOnly = Span.asReadOnly chars
    check "TryParse" (Int32.TryParse(readOnly) = (true, 123))
    chars[0] <- '4'
    check "read-only view shares storage" (readOnly[0] = '4')

    let numbers = Span.stackalloc<uint32> 2
    numbers[0] <- 0x12345678u
    numbers[1] <- 0xabcdef01u
    let bytes = Span.cast<uint32, byte> numbers
    check "cast length" (bytes.Length = 8)
    let roundtrip = Span.cast<byte, uint32> (bytes.Slice(0, 7))
    check "cast truncates partial elements" (roundtrip.Length = 1 && roundtrip[0] = numbers[0])
    roundtrip[0] <- 42u
    check "cast shares writable storage" (numbers[0] = 42u)
    let readBytes = Span.castReadOnly<uint32, byte> (Span.asReadOnly numbers)
    let readNumbers = Span.castReadOnly<byte, uint32> readBytes
    check "read-only cast" (readNumbers.Length = 2 && readNumbers[1] = numbers[1])
    check "empty cast" ((Span.cast<byte, uint32> Span<byte>.Empty).IsEmpty)
    // A let of its own: F# 10 would leave "empty stackalloc" on the stack
    // under the localloc, which is invalid IL.
    let empty = Span.stackalloc<int> 0
    check "empty stackalloc" empty.IsEmpty

#if ZERO_DOTNET
    let negative =
        try
            let span = Span.stackalloc<int> -1
            span.Length = 0
        with :? OverflowException -> true
    check "negative stackalloc" negative
    let overflow =
        try
            let span = Span.stackalloc<int> Int32.MaxValue
            span.Length = 0
        with :? OverflowException -> true
    check "stackalloc size overflow" overflow
    let references =
        try
            let values = [| { Text = "text" } |]
            let span = Span.cast<WithReference, byte> (Span<WithReference>(values))
            span.Length = 0
        with :? ArgumentException -> true
    check "cast rejects references" references
#endif

test ()
printfn "%s" (if failures = 0 then "All checks passed." else sprintf "%d checks FAILED." failures)
exit failures
