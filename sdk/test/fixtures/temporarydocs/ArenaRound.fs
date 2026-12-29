module Program
open System
open System.Threading.Tasks

// docs:helper
let writeNumber (arena: Arena) (number: int) =
    let mutable text = StrBuilder.Create(arena)
    text.Append(number)

let writeRow number =
    use scope = Temporary.Open()
    writeNumber scope.Arena number
// docs:end

[<NoEscape>]
// docs:round
let countDistinct (arena: Arena) (input: byte[]) =
    use round = Temporary.Open(arena)
    let seen: bool[] = Array.zeroCreate 256
    let mutable count = 0
    for value in input do
        let index = int value
        if not seen.[index] then
            seen.[index] <- true
            count <- count + 1
    count
// docs:end

[<NoEscape>]
// docs:factorial
let factorialDigits (arena: Arena) (n: int) =
    use round = Temporary.Open(arena)
    let mutable product = 1I
    for i = 2 to n do
        product <- product * bigint i
    product.ToString().Length
// docs:end

#if LOCAL_PATH_LEAK
let mutable saved = ""
#endif
let localPathLength (arena: Arena) (text: string) =
    use round = Temporary.Open(arena)
    let uri = Uri(text)
#if LOCAL_PATH_LEAK
    saved <- uri.LocalPath
#endif
    if uri.IsFile && not uri.IsUnc then uri.LocalPath.Length else -1

// A value of a built-in type is a copy, so it may leave the round.
let numberItem (item: int) =
    use round = Temporary.Open()
    let items = ResizeArray<int>()
    items.Add item
    items.[0]

let boolItem (item: bool) =
    use round = Temporary.Open()
    let items = ResizeArray<bool>()
    items.Add item
    items.[0]

let charItem (item: char) =
    use round = Temporary.Open()
    let items = ResizeArray<char>()
    items.Add item
    items.[0]

let checkItems () =
    numberItem -7 = -7 && boolItem true && not (boolItem false) && charItem 'é' = 'é'

let checkNumbers (factor: int) =
    use round = Temporary.Open()
    let n = 12345678901234567890123I
    let m = n * bigint factor + 1I
    m > n && m.IsEven && int (m % 10I) = 0 &&
        pown 2I 100 = (1I <<< 100) &&
        bigint.IsNegative(bigint.CopySign(m, -n)) &&
        m.ToByteArray().Length > 8 && m.Sign = 1

#if LIST_RETURN
let leak () =
    use round = Temporary.Open()
    let words = ResizeArray<string>()
    words.Add "a"
    words.[0]
#endif
#if LIST_STRUCT
// A BigInteger can hold an array, so it isn't a plain number.
let leak (item: bigint) =
    use round = Temporary.Open()
    let items = ResizeArray<bigint>()
    items.Add item
    items.[0]
#endif
#if LIST_GENERIC
let leak<'T> (item: 'T) =
    use round = Temporary.Open()
    let items = ResizeArray<'T>()
    items.Add item
    items.[0]
#endif
#if BIGINT_LEAK
let mutable saved = 0I
let leak (a: bigint) (b: bigint) =
    use round = Temporary.Open()
    saved <- a + b
#endif
#if BIGINT_ARRAY
let leak (output: bigint[]) =
    use round = Temporary.Open()
    output.[0] <- 42I
#endif
#if BIGINT_RETURN
let leak (a: bigint) =
    use round = Temporary.Open()
    bigint.CopySign(-a, a)
#endif
#if BIGINT_TEXT
let mutable saved = ""
let leak (n: bigint) =
    use round = Temporary.Open()
    let copy = n
    saved <- copy.ToString()
#endif
#if BIGINT_PROVIDER
let parse (provider: IFormatProvider) =
    use round = Temporary.Open()
    bigint.Parse("42", provider) |> ignore
#endif
#if ARENA_HANDLE
let mutable saved = Unchecked.defaultof<Arena>
let saveHandle (arena: Arena) = saved <- arena
let leak () =
    use scope = Temporary.Open()
    saveHandle scope.Arena
#endif
#if ARENA_RETURN
let leak () =
    use scope = Temporary.Open()
    scope.Arena
#endif
#if ARENA_RUN_LEAK
let mutable saved: int[] = [||]
let leak (arena: Arena) =
    Temporary.Run(arena, Func<int>(fun () ->
        saved <- Array.zeroCreate 2
        0))
#endif
#if ARENA_LEAK
let mutable saved: int[] = [||]
let leak (arena: Arena) =
    use round = Temporary.Open(arena)
    saved <- Array.zeroCreate 2
#endif
#if ARENA_TASK
let start (arena: Arena) (work: Action) =
    use round = Temporary.Open(arena)
    Task.Run(work) |> ignore
#endif
#if ARENA_FIBER
let start (arena: Arena) (work: Action<int>) =
    use round = Temporary.Open(arena)
    Fiber.Spawn(1, work) |> ignore
#endif

#if ARENA_YIELD_LEAK
let mutable saved: int[] = [||]
#endif
let acrossYield (arena: Arena) marker =
    use round = Temporary.Open(arena)
    let handle = round.Arena
    let values: int[] = Array.zeroCreate 1
    values.[0] <- marker
    Fiber.Yield()
    let written = writeNumber handle marker
#if ARENA_YIELD_LEAK
    saved <- values
#endif
    if written then values.[0] else -1

[<Safety "Run copied its results out and all rounds have closed.">]
let worker marker =
    let arena = Arena.Create(4096un)
    let before = arena.Used
    let result = countDistinct arena [| 0uy; 255uy; 0uy; 42uy |]
    let restored = countDistinct arena [| 42uy; 42uy |] = 1 && arena.Used = before
#if ZERO_DOTNET
    let used = true
#else
    let used = arena.PeakUsed > before
#endif
    let row = Temporary.Run(arena, Func<int[]>(fun () -> [|42|]))
    let name = Temporary.Run(arena, Func<string>(fun () -> " Ada ".Trim()))
    let count = Temporary.Run(arena, Func<int>(fun () -> (Array.zeroCreate<int> 256).Length))
    let ran = arena.Used = before && count = 256 && writeRow 42
    let path = localPathLength arena "file:///a%20b" = 4 && arena.Used = before
    let numbers =
        factorialDigits arena 100 = 158 && arena.Used = before &&
        factorialDigits arena 20 = 19 && arena.Used = before && checkNumbers 3 && checkItems ()
    let resumed = marker = 0 || (acrossYield arena marker = marker && arena.Used = before)
    arena.Destroy()
    if restored && used && path && numbers && resumed &&
       ran && row.[0] = 42 && name = "Ada" then result else -1

[<EntryPoint>]
let main _ =
    let mutable first = 0
    let mutable second = 0
    Fiber.Spawn(1, fun n -> first <- worker n) |> ignore
    Fiber.Spawn(2, fun n -> second <- worker n) |> ignore
    let pending = Task.Run(Func<int>(fun () -> worker 0))
    Fiber.Run()
    if first = 3 && second = 3 && pending.Result = 3 then 0 else 1
