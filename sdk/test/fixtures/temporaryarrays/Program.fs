module Program
open System
open System.Collections
open System.Runtime.CompilerServices
open System.Numerics.Tensors

// docs:sieve
let countPrimes (primes: BitArray) =
    primes.SetAll(true)
    if primes.Length > 0 then primes[0] <- false
    if primes.Length > 1 then primes[1] <- false
    let mutable count = 0
    for i in 2 .. primes.Length - 1 do
        if primes[i] then
            count <- count + 1
            let mutable j = int64 i * int64 i
            while j < int64 primes.Length do
                primes[int j] <- false
                j <- j + int64 i
    count
// docs:end

// docs:bits
let countBelow (limit: int) =
    use scope = Temporary.Open()
    countPrimes (BitArray(limit))
// docs:end

// docs:copy
let checkCopy (numbers: int[]) (text: string) =
    use scope = Temporary.Open()
    let part = Range(Index.FromStart(1), Index.FromStart(3))
    let copy = RuntimeHelpers.GetSubArray(numbers, part)
    copy[0] <- 0
    numbers[1] = 20 && copy[1] = 30 && text.Substring(6) = "world"
// docs:end

// docs:similarity
let closerToKitten (cat: float32[]) =
    use scope = Temporary.Open()
    let kitten = [| 0.8f; 0.2f; 0.5f |]
    let car = [| -0.1f; 0.9f; -0.3f |]
    let input = ReadOnlySpan<float32>(cat)
    let close = TensorPrimitives.CosineSimilarity(
                    input, ReadOnlySpan<float32>(kitten))
    let far = TensorPrimitives.CosineSimilarity(
                  input, ReadOnlySpan<float32>(car))
    close > far
// docs:end

// docs:highest
let highest (scores: float32[]) =
    use scope = Temporary.Open()
    let p = Array.zeroCreate<float32> scores.Length
    TensorPrimitives.SoftMax(ReadOnlySpan<float32>(scores), Span<float32>(p))
    TensorPrimitives.Max(ReadOnlySpan<float32>(p))
// docs:end

#if REJECT
let badBits (n: int) =
    use scope = Temporary.Open()
    BitArray(n, true)

let badCopy (numbers: int[]) =
    use scope = Temporary.Open()
    RuntimeHelpers.GetSubArray(numbers, Range(Index.FromStart(1), Index.FromStart(3)))

let badSpan (n: int) =
    use scope = Temporary.Open()
    ReadOnlySpan<float32>(Array.zeroCreate<float32> n)

let badStrings (values: string[]) =
    use scope = Temporary.Open()
    RuntimeHelpers.GetSubArray(values, Range(Index.FromStart(1), Index.FromStart(3)))
#endif

[<EntryPoint>]
let main _ =
    let primes = BitArray(100)
    let numbers = [| 10; 20; 30; 40; 50 |]
    let cat = [| 0.9f; 0.1f; 0.4f |]
    let car = [| -0.1f; 0.9f; -0.3f |]
    let scores = [| 1000.0f; 1001.0f; 1002.0f |]
    let equal = Array.zeroCreate<float32> 1024
    if countBelow 50_000 <> 5133 then exit 6
    let mutable before = 0L
    for i in 0 .. 100 do
        if countPrimes primes <> 25 || primes[0] || primes[1] ||
           not primes[97] || primes[91] ||
           countBelow 0 <> 0 || countBelow 2 <> 0 ||
           countBelow 3 <> 1 || countBelow 100 <> 25 then exit 1
        if not (checkCopy numbers "hello world") || numbers[1] <> 20 ||
           checkCopy numbers "hello there" then exit 2
        if not (closerToKitten cat) || closerToKitten car then exit 3
        let best = highest scores
        if not (best > 0.6652f && best < 0.6653f) || scores[0] <> 1000.0f ||
           highest equal <> 1.0f / 1024.0f then exit 4
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 5
    Console.WriteLine("arrays passed")
    0
