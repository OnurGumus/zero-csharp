// Test: the decimal parts docs/how-to/text/format-text.md shows next to
// Decimals.cs's: rounding with MidpointRounding and the conversions.
// Decimals.cs checks far more. Exit code = number of failed checks. The SDK's
// tests (fsharp_doc_samples) build it as an F# zero project's Program.fs and
// compare what it prints with tests/expected/Decimals.fs.txt.

open System

let mutable failures = 0
let check (name: string) ok =
    if not ok then
        failures <- failures + 1
        printfn "  failed: %s" name

// docs:rounding
// 2.675 as a double is really 2.67499999999999982236431605997...
check "double" (Math.Round(2.675, 2) = 2.67)
// As a decimal it is exactly 2.675: a tie, to the even digit.
check "decimal tie" (Math.Round(2.675M, 2) = 2.68M)
check "decimal tie, even" (Math.Round(2.665M, 2) = 2.66M)
check "away from zero"
    (Math.Round(2.665M, 2, MidpointRounding.AwayFromZero) = 2.67M)
check "down"
    (Decimal.Round(-2.341M, 2, MidpointRounding.ToNegativeInfinity) = -2.35M)
check "to an integer"
    (Math.Round 2.5M = 2M
     && Math.Round(2.5M, MidpointRounding.AwayFromZero) = 3M)
// docs:end

// docs:conversions
// A double becomes its exact value, to 28 places at most.
let rate = 1.23
check "from double" (decimal rate = 1.2299999999999999822364316060M)
check "to double" (float 0.1M = 0.1)
check "Convert rounds"
    (Convert.ToInt32 2.5M = 2 && Convert.ToInt32 3.5M = 4)
check "int truncates" (int 3.9M = 3)
// docs:end

printfn "%s" (if failures = 0 then "All checks passed." else sprintf "%d checks FAILED." failures)
exit failures
