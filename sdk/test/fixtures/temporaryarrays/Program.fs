module Program
open System
open System.Collections
open System.Collections.Generic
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

// docs:list
let longestWord (text: string) =
    use scope = Temporary.Open()
    let words = List<string>()
    for part in text.Split(',') do
        words.Add(part.Trim())
    let mutable longest = 0
    for i in 0 .. words.Count - 1 do
        if words[i].Length > longest then longest <- words[i].Length
    longest
// docs:end

let addTrimmed (words: List<string>) (text: string) = words.Add(text.Trim())

let countMixed (text: string) =
    use scope = Temporary.Open()
    let words = List<string>()
    words.Add(text)
    words.Add(text.ToUpperInvariant())
    addTrimmed words text
    words.Count

let totalLength (words: List<string>) =
    let mutable total = 0
    for word in words do total <- total + word.Length
    total

// A loop inside a loop, numbers, and a helper with a loop of its own, over a
// list from this scope and one from outside it.
let eachWord (text: string) (outer: List<string>) =
    use scope = Temporary.Open()
    let words = List<string>()
    for part in text.Split(',') do words.Add(part.Trim())
    let lengths = List<int>()
    for word in words do
        if word <> "coffee" && word <> "stop" then lengths.Add(word.Length)
    let mutable total = 0
    for length in lengths do total <- total + length
    for a in words do
        for b in outer do
            if a.Length = b.Trim().Length then total <- total + 100
    total + totalLength words + totalLength outer

#if REJECT
let kept = List<string>()
let mutable saved = ""

let badOuterList (text: string) =
    use scope = Temporary.Open()
    kept.Add(text.Trim())

let badEitherList (own: bool) (text: string) =
    use scope = Temporary.Open()
    let words = if own then List<string>() else kept
    words.Add(text.Trim())

let badInnerList (text: string) =
    use scope = Temporary.Open()
    let lists = List<List<string>>()
    lists.Add(kept)
    lists[0].Add(text.Trim())

let badListItem (text: string) =
    use scope = Temporary.Open()
    let words = List<string>()
    words.Add(text.Trim())
    words[0]

let badListSave (text: string) =
    use scope = Temporary.Open()
    let words = List<string>()
    words.Add(text.Trim())
    saved <- words[0]

let badEachSave (text: string) =
    use scope = Temporary.Open()
    let words = List<string>()
    words.Add(text.Trim())
    for word in words do saved <- word

let badEachAdd (text: string) =
    use scope = Temporary.Open()
    let words = List<string>()
    words.Add(text.Trim())
    for word in words do kept.Add(word)

let badEachInner (text: string) =
    use scope = Temporary.Open()
    let lists = List<List<string>>()
    lists.Add(kept)
    for list in lists do list.Add(text.Trim())

let badEachItem (text: string) =
    use scope = Temporary.Open()
    let words = List<string>()
    words.Add(text.Trim())
    let mutable last = ""
    for word in words do last <- word
    last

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
    let mutable text = "tea , coffee , milk"
    for _ in 1 .. 5 do text <- text + " , " + text
    let sweet = List<string>([| "sugar"; " mint " |])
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
        if longestWord text <> 6 || countMixed " tea " <> 3 then exit 7
        if eachWord "tea, coffee ,milk,stop,cake" sweet <> 343 then exit 8
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 5
    Console.WriteLine("arrays passed")
    0
