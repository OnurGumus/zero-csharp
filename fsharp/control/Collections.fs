// Random and Parallel live in BflatLib. FSharp.Core is a framework assembly
// and fsc cannot resolve BflatLib in its public signatures. Reopen the
// collection modules in FSharp.Control, alongside task and async.
namespace Microsoft.FSharp.Collections

    open System
    open System.Collections.Generic
    open Microsoft.FSharp.Core
    open Microsoft.FSharp.Core.Operators

    // The shuffle and both sampling strategies follow dotnet/fsharp (MIT).
    module private Sampling =
        let checkNonNull name (value: 'T) =
            if isNull (box value) then nullArg name

        let withRandom (random: Random) =
            if isNull random then nullArg "random"
            fun low high -> random.Next(low, high)

        let by randomizer low high =
            let value: float = randomizer ()
            if not (value >= 0.0 && value < 1.0) then
                let message = "The index is outside the legal range.\nrandomizer returned " +
                              string value + ", should be in range [0.0, 1.0)."
                raise (ArgumentOutOfRangeException("randomizer", message))
            low + int (value * float (high - low))

        let shuffle draw (source: 'T array) =
            for i = 0 to source.Length - 2 do
                let j = draw i source.Length
                let x = source.[i]
                source.[i] <- source.[j]
                source.[j] <- x

        let validate count =
            if count < 0 then
                invalidArg "count" ("The input must be non-negative.\ncount = " + string count)

        let checkSize count size =
            if size = 0 && count > 0 then invalidArg "source" "The input sequence was empty."

        let choice draw (items: 'T array) =
            checkSize 1 items.Length
            items.[draw 0 items.Length]

        let generator draw replacement count (items: 'T array) =
            let size = items.Length
            checkSize count size
            if replacement then fun _ -> items.[draw 0 size]
            elif count > size then invalidArg "count" "The input sequence has an insufficient number of elements."
            else
                let mutable threshold = 0L
                if count > 5 then
                    threshold <- 1L
                    while threshold < int64 count * 3L do threshold <- 4L * threshold
                if int64 size <= 21L + threshold then
                    let pool = Array.copy items
                    fun i ->
                        let j = draw 0 (size - i)
                        let x = pool.[j]
                        pool.[j] <- pool.[size - i - 1]
                        x
                else
                    let selected = HashSet<int>()
                    fun _ ->
                        let mutable j = draw 0 size
                        while not (selected.Add j) do j <- draw 0 size
                        items.[j]

    [<RequireQualifiedAccess>]
    module Seq =
        [<CompiledName("RandomShuffleWith")>]
        let randomShuffleWith<'T> (random: Random) (source: seq<'T>) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            let items = Seq.toArray source
            Sampling.shuffle draw items
            Seq.ofArray items

        [<CompiledName("RandomShuffleBy")>]
        let randomShuffleBy<'T> (randomizer: unit -> float) (source: seq<'T>) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            let items = Seq.toArray source
            Sampling.shuffle draw items
            Seq.ofArray items

        [<CompiledName("RandomShuffle")>]
        let randomShuffle<'T> (source: seq<'T>) =
            randomShuffleWith Random.Shared source

        [<CompiledName("RandomChoiceWith")>]
        let randomChoiceWith<'T> (random: Random) (source: seq<'T>) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            Sampling.choice draw (Seq.toArray source)

        [<CompiledName("RandomChoiceBy")>]
        let randomChoiceBy<'T> (randomizer: unit -> float) (source: seq<'T>) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            Sampling.choice draw (Seq.toArray source)

        [<CompiledName("RandomChoice")>]
        let randomChoice<'T> (source: seq<'T>) =
            randomChoiceWith Random.Shared source

        [<CompiledName("RandomChoicesWith")>]
        let randomChoicesWith<'T> (random: Random) count (source: seq<'T>) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            Sampling.validate count
            Seq.init count (Sampling.generator draw true count (Seq.toArray source))

        [<CompiledName("RandomChoicesBy")>]
        let randomChoicesBy<'T> (randomizer: unit -> float) count (source: seq<'T>) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            Sampling.validate count
            Seq.init count (Sampling.generator draw true count (Seq.toArray source))

        [<CompiledName("RandomChoices")>]
        let randomChoices<'T> count (source: seq<'T>) =
            randomChoicesWith Random.Shared count source

        // Materialize and validate now. Each enumerator needs a fresh pool
        // or index set, even after a previous enumeration stopped early.
        let private sample draw count source =
            Sampling.validate count
            let items = Seq.toArray source
            Sampling.checkSize count items.Length
            if count > items.Length then invalidArg "count" "The input sequence has an insufficient number of elements."
            Seq.delay (fun () -> Seq.init count (Sampling.generator draw false count items))

        [<CompiledName("RandomSampleWith")>]
        let randomSampleWith<'T> (random: Random) count (source: seq<'T>) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            sample draw count source

        [<CompiledName("RandomSampleBy")>]
        let randomSampleBy<'T> (randomizer: unit -> float) count (source: seq<'T>) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            sample draw count source

        [<CompiledName("RandomSample")>]
        let randomSample<'T> count (source: seq<'T>) =
            randomSampleWith Random.Shared count source

    [<RequireQualifiedAccess>]
    module Array =
        [<CompiledName("RandomShuffleWith")>]
        let randomShuffleWith<'T> (random: Random) (source: 'T array) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            let items = Array.copy source
            Sampling.shuffle draw items
            items

        [<CompiledName("RandomShuffleBy")>]
        let randomShuffleBy<'T> (randomizer: unit -> float) (source: 'T array) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            let items = Array.copy source
            Sampling.shuffle draw items
            items

        [<CompiledName("RandomShuffle")>]
        let randomShuffle<'T> (source: 'T array) =
            randomShuffleWith Random.Shared source

        [<CompiledName("RandomChoiceWith")>]
        let randomChoiceWith<'T> (random: Random) (source: 'T array) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            Sampling.choice draw source

        [<CompiledName("RandomChoiceBy")>]
        let randomChoiceBy<'T> (randomizer: unit -> float) (source: 'T array) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            Sampling.choice draw source

        [<CompiledName("RandomChoice")>]
        let randomChoice<'T> (source: 'T array) =
            randomChoiceWith Random.Shared source

        [<CompiledName("RandomChoicesWith")>]
        let randomChoicesWith<'T> (random: Random) count (source: 'T array) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            Sampling.validate count
            Array.init count (Sampling.generator draw true count source)

        [<CompiledName("RandomChoicesBy")>]
        let randomChoicesBy<'T> (randomizer: unit -> float) count (source: 'T array) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            Sampling.validate count
            Array.init count (Sampling.generator draw true count source)

        [<CompiledName("RandomChoices")>]
        let randomChoices<'T> count (source: 'T array) =
            randomChoicesWith Random.Shared count source

        [<CompiledName("RandomSampleWith")>]
        let randomSampleWith<'T> (random: Random) count (source: 'T array) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            Sampling.validate count
            Array.init count (Sampling.generator draw false count source)

        [<CompiledName("RandomSampleBy")>]
        let randomSampleBy<'T> (randomizer: unit -> float) count (source: 'T array) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            Sampling.validate count
            Array.init count (Sampling.generator draw false count source)

        [<CompiledName("RandomSample")>]
        let randomSample<'T> count (source: 'T array) =
            randomSampleWith Random.Shared count source

        [<CompiledName("RandomShuffleInPlaceWith")>]
        let randomShuffleInPlaceWith<'T> (random: Random) (source: 'T array) =
            let draw = Sampling.withRandom random
            Sampling.checkNonNull "source" source
            Sampling.shuffle draw source

        [<CompiledName("RandomShuffleInPlaceBy")>]
        let randomShuffleInPlaceBy<'T> (randomizer: unit -> float) (source: 'T array) =
            let draw = Sampling.by randomizer
            Sampling.checkNonNull "source" source
            Sampling.shuffle draw source

        [<CompiledName("RandomShuffleInPlace")>]
        let randomShuffleInPlace<'T> (source: 'T array) =
            randomShuffleInPlaceWith Random.Shared source

#if ZERO
        // The .NET target has FSharp.Core's Parallel module. Its Random
        // arguments, however, need the overloads using ZeroLib's Random.
        [<RequireQualifiedAccess>]
        module Parallel =
            // Catch errors on the worker stack. A throw across Parallel.For
            // would bypass the joins and leave workers using a dead job.
            let private workers count body =
                let mutable error: exn = null
                System.Threading.Tasks.Parallel.For(0, count, Action<int>(fun i ->
                    let e = global.Catch.Run(Action(fun () -> body i))
                    if not (isNull e) then
                        Threading.Interlocked.CompareExchange(&error, e, null) |> ignore))
                |> ignore
                if not (isNull error) then raise error

            let private chunks n =
                min System.Threading.Tasks.Parallel.ProcessorCount (max 1 (n / 2))

            let private run n body =
                if n > 0 then
                    let count = chunks n
                    workers count (fun p ->
                        let first = int (int64 n * int64 p / int64 count)
                        let last = int (int64 n * int64 (p + 1) / int64 count)
                        for i = first to last - 1 do body i)

            [<CompiledName("Initialize")>]
            let init<'T> count (initializer: int -> 'T) =
                if count < 0 then invalidArg "count" "The input must be non-negative."
                let result = Array.zeroCreate<'T> count
                run count (fun i -> result.[i] <- initializer i)
                result

            [<CompiledName("IterateIndexed")>]
            let iteri<'T> action (array: 'T array) =
                Sampling.checkNonNull "array" array
                run array.Length (fun i -> action i array.[i])

            [<CompiledName("Iterate")>]
            let iter<'T> action (array: 'T array) = iteri (fun _ x -> action x) array

            [<CompiledName("MapIndexed")>]
            let mapi<'T,'U> (mapping: int -> 'T -> 'U) (array: 'T array) =
                Sampling.checkNonNull "array" array
                init array.Length (fun i -> mapping i array.[i])

            [<CompiledName("Map")>]
            let map<'T,'U> (mapping: 'T -> 'U) array = mapi (fun _ x -> mapping x) array

            [<CompiledName("Choose")>]
            let choose<'T,'U> (chooser: 'T -> 'U option) array = map chooser array |> Array.choose id

            [<CompiledName("Collect")>]
            let collect<'T,'U> (mapping: 'T -> 'U array) array = map mapping array |> Array.concat

            [<CompiledName("Filter")>]
            let filter<'T> predicate (array: 'T array) =
                choose (fun x -> if predicate x then Some x else None) array

            [<CompiledName("PartitionWith")>]
            let partitionWith<'T,'T1,'T2> (partitioner: 'T -> Choice<'T1,'T2>) array =
                map partitioner array |> Array.partitionWith id

            [<CompiledName("Partition")>]
            let partition<'T> predicate (array: 'T array) =
                partitionWith (fun x -> if predicate x then Choice1Of2 x else Choice2Of2 x) array

            [<CompiledName("GroupBy")>]
            let groupBy<'T,'Key when 'Key: equality> (projection: 'T -> 'Key) array =
                map (fun x -> projection x, x) array
                |> Array.groupBy fst
                |> Array.map (fun (key, items) -> key, Array.map snd items)

            [<CompiledName("Zip")>]
            let zip<'T1,'T2> (array1: 'T1 array) (array2: 'T2 array) =
                Sampling.checkNonNull "array1" array1
                Sampling.checkNonNull "array2" array2
                if array1.Length <> array2.Length then invalidArg "array2" "The arrays have different lengths."
                init array1.Length (fun i -> array1.[i], array2.[i])

            // Later partitions can stop after an earlier one has a match.
            [<CompiledName("TryPick")>]
            let tryPick<'T,'U> (chooser: 'T -> 'U option) (array: 'T array) =
                Sampling.checkNonNull "array" array
                let mutable best = array.Length
                let mutable answer = None
                let gate = obj()
                run array.Length (fun i ->
                    if i < Threading.Volatile.Read(&best) then
                        match chooser array.[i] with
                        | None -> ()
                        | Some _ as found ->
                            Microsoft.FSharp.Control.Locking.lock gate (fun () ->
                                if i < best then
                                    answer <- found
                                    Threading.Volatile.Write(&best, i)))
                answer

            [<CompiledName("TryFind")>]
            let tryFind<'T> predicate (array: 'T array) =
                tryPick (fun x -> if predicate x then Some x else None) array

            [<CompiledName("TryFindIndex")>]
            let tryFindIndex<'T> predicate (array: 'T array) =
                Sampling.checkNonNull "array" array
                Array.init array.Length id |> tryFind (fun i -> predicate array.[i])

            [<CompiledName("Exists")>]
            let exists<'T> predicate (array: 'T array) = (tryFind predicate array).IsSome

            [<CompiledName("ForAll")>]
            let forall<'T> predicate (array: 'T array) = not (exists (predicate >> not) array)

            [<CompiledName("ReduceBy")>]
            let reduceBy<'T,'U> (projection: 'T -> 'U) reduction (array: 'T array) =
                Sampling.checkNonNull "array" array
                let n = array.Length
                if n = 0 then invalidArg "array" "The input array was empty."
                let count = chunks n
                let results = Array.zeroCreate<'U> count
                workers count (fun p ->
                    let first = int (int64 n * int64 p / int64 count)
                    let last = int (int64 n * int64 (p + 1) / int64 count)
                    let mutable value = projection array.[first]
                    for i = first + 1 to last - 1 do value <- reduction value (projection array.[i])
                    results.[p] <- value)
                Array.reduce reduction results

            [<CompiledName("Reduce")>]
            let reduce<'T> reduction (array: 'T array) = reduceBy id reduction array

            [<CompiledName("Min")>]
            let inline min<'T when 'T: comparison> (array: 'T array) =
                reduce (fun a b -> if a < b then a else b) array

            [<CompiledName("Max")>]
            let inline max<'T when 'T: comparison> (array: 'T array) =
                reduce (fun a b -> if a > b then a else b) array

            [<CompiledName("MinBy")>]
            let inline minBy<'T,'U when 'U: comparison> (projection: 'T -> 'U) array =
                reduceBy (fun x -> projection x,x) (fun a b -> if fst a < fst b then a else b) array |> snd

            [<CompiledName("MaxBy")>]
            let inline maxBy<'T,'U when 'U: comparison> (projection: 'T -> 'U) array =
                reduceBy (fun x -> projection x,x) (fun a b -> if fst a > fst b then a else b) array |> snd

            [<CompiledName("SumBy")>]
            let inline sumBy<'T, ^U when ^U: (static member (+): ^U * ^U -> ^U) and ^U: (static member Zero: ^U)>
                (projection: 'T -> ^U) (array: 'T array) =
                if isNull array then nullArg "array"
                if array.Length = 0 then LanguagePrimitives.GenericZero< ^U>
                else reduceBy projection Checked.(+) array

            [<CompiledName("Sum")>]
            let inline sum< ^T when ^T: (static member (+): ^T * ^T -> ^T) and ^T: (static member Zero: ^T)> (array: ^T array) =
                sumBy id array

            [<CompiledName("AverageBy")>]
            let inline averageBy<'T, ^U when ^U: (static member (+): ^U * ^U -> ^U) and ^U: (static member DivideByInt: ^U * int -> ^U)>
                (projection: 'T -> ^U) (array: 'T array) =
                LanguagePrimitives.DivideByInt (reduceBy projection Checked.(+) array) array.Length

            [<CompiledName("Average")>]
            let inline average< ^T when ^T: (static member (+): ^T * ^T -> ^T) and ^T: (static member DivideByInt: ^T * int -> ^T)> (array: ^T array) =
                averageBy id array

            // Sort two independent halves, then merge in input order for ties.
            [<CompiledName("SortInPlaceWith")>]
            let sortInPlaceWith<'T> comparer (array: 'T array) =
                Sampling.checkNonNull "array" array
                let mid = array.Length / 2
                if mid < 2 then Array.sortInPlaceWith comparer array
                else
                    let a = Array.sub array 0 mid
                    let b = Array.sub array mid (array.Length - mid)
                    workers 2 (fun p -> Array.sortInPlaceWith comparer (if p = 0 then a else b))
                    let mutable i = 0
                    let mutable j = 0
                    while i + j < array.Length do
                        if j = b.Length || (i < a.Length && comparer a.[i] b.[j] <= 0) then
                            array.[i+j] <- a.[i]
                            i <- i+1
                        else
                            array.[i+j] <- b.[j]
                            j <- j+1

            [<CompiledName("SortWith")>]
            let sortWith<'T> comparer (array: 'T array) =
                let result = Array.copy array
                sortInPlaceWith comparer result
                result

            [<CompiledName("Sort")>]
            let sort<'T when 'T: comparison> (array: 'T array) = sortWith compare array

            [<CompiledName("SortDescending")>]
            let sortDescending<'T when 'T: comparison> (array: 'T array) = sortWith (fun a b -> compare b a) array

            // Project once, before either the local sorts or the merge.
            // Sort indices so keys need no boxing and elements stay paired.
            let private sortedBy projection compareKeys (array: 'T array) =
                let keys = map projection array
                let order = Array.init array.Length id
                sortInPlaceWith (fun i j -> compareKeys keys.[i] keys.[j]) order
                Array.map (fun i -> array.[i]) order

            [<CompiledName("SortBy")>]
            let sortBy<'T,'Key when 'Key: comparison> (projection: 'T -> 'Key) array =
                sortedBy projection compare array

            [<CompiledName("SortByDescending")>]
            let sortByDescending<'T,'Key when 'Key: comparison> (projection: 'T -> 'Key) array =
                sortedBy projection (fun a b -> compare b a) array

            [<CompiledName("SortInPlace")>]
            let sortInPlace<'T when 'T: comparison> (array: 'T array) = sortInPlaceWith compare array

            [<CompiledName("SortInPlaceBy")>]
            let sortInPlaceBy<'T,'Key when 'Key: comparison> (projection: 'T -> 'Key) array =
                let sorted = sortedBy projection compare array
                Array.blit sorted 0 array 0 array.Length

#endif

    [<RequireQualifiedAccess>]
    module List =
        [<CompiledName("RandomShuffleWith")>]
        let randomShuffleWith<'T> (random: Random) (source: 'T list) =
            Array.randomShuffleWith random (List.toArray source) |> List.ofArray

        [<CompiledName("RandomShuffleBy")>]
        let randomShuffleBy<'T> (randomizer: unit -> float) (source: 'T list) =
            Array.randomShuffleBy randomizer (List.toArray source) |> List.ofArray

        [<CompiledName("RandomShuffle")>]
        let randomShuffle<'T> (source: 'T list) =
            randomShuffleWith Random.Shared source

        [<CompiledName("RandomChoiceWith")>]
        let randomChoiceWith<'T> (random: Random) (source: 'T list) =
            Array.randomChoiceWith random (List.toArray source)

        [<CompiledName("RandomChoiceBy")>]
        let randomChoiceBy<'T> (randomizer: unit -> float) (source: 'T list) =
            Array.randomChoiceBy randomizer (List.toArray source)

        [<CompiledName("RandomChoice")>]
        let randomChoice<'T> (source: 'T list) =
            randomChoiceWith Random.Shared source

        [<CompiledName("RandomChoicesWith")>]
        let randomChoicesWith<'T> (random: Random) count (source: 'T list) =
            Array.randomChoicesWith random count (List.toArray source) |> List.ofArray

        [<CompiledName("RandomChoicesBy")>]
        let randomChoicesBy<'T> (randomizer: unit -> float) count (source: 'T list) =
            Array.randomChoicesBy randomizer count (List.toArray source) |> List.ofArray

        [<CompiledName("RandomChoices")>]
        let randomChoices<'T> count (source: 'T list) =
            randomChoicesWith Random.Shared count source

        [<CompiledName("RandomSampleWith")>]
        let randomSampleWith<'T> (random: Random) count (source: 'T list) =
            Array.randomSampleWith random count (List.toArray source) |> List.ofArray

        [<CompiledName("RandomSampleBy")>]
        let randomSampleBy<'T> (randomizer: unit -> float) count (source: 'T list) =
            Array.randomSampleBy randomizer count (List.toArray source) |> List.ofArray

        [<CompiledName("RandomSample")>]
        let randomSample<'T> count (source: 'T list) =
            randomSampleWith Random.Shared count source

namespace Microsoft.FSharp

    [<assembly: AutoOpen("Microsoft.FSharp.Collections")>]
    do ()
