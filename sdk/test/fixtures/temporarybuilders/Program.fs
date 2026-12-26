open System

// docs:write
let printValues () =
    use scope = Temporary.Open()
    Console.WriteLine("Hello, {0}!", "world")
    Console.WriteLine($"[{42,5}] [{3.14159:F2}] [{true}]")
    Console.Write(1.5m)
    Console.Write(' ')
    Console.Write(0.1f)
    Console.Write(' ')
    Console.WriteLine(UInt64.MaxValue)
// docs:end

// docs:format
let printFormats (count: int) (sum: double) =
    use scope = Temporary.Open()
    Console.WriteLine(count.ToString("N0"))
    Console.WriteLine(sum.ToString("F2"))
    let row = String.Format("[{0,5}][{0,-5}][{1,8:F2}]", 42, 3.14159)
    Console.WriteLine(row)
// docs:end

// docs:scale
let keepsScale (price: decimal) =
    use scope = Temporary.Open()
    price.ToString() = "1234.50"
// docs:end

// docs:letter
let printLetter (work: Arena) (amount: decimal) =
    use scope = Temporary.Open(work)
    let mutable letter = StrBuilder.Create(work)
    letter.Append("Dear Ada,\n") |> ignore
    letter.Append("You owe ") |> ignore
    letter.Append(amount.ToString("F2")) |> ignore
    letter.Append('.') |> ignore
    Console.WriteLine(letter.AsSpan())
// docs:end

// docs:edit
let edit (work: Arena) =
    use scope = Temporary.Open(work)
    let mutable text = StrBuilder.Create(work)
    text.Append("the cat sat on the mat") |> ignore
    text.Replace("at", "og") |> ignore
    text.Insert(0, "Look: ") |> ignore
    text.Remove(10, 4) |> ignore
    text[6] <- 'T'
    Console.WriteLine(text.AsSpan())
// docs:end

// docs:line
let printLine (work: Arena) (count: int) (item: string) =
    use scope = Temporary.Open(work)
    let line = String.Format("{0} x {1}", count, item)
    Console.WriteLine(line)
// docs:end

// docs:draft
let draftLength (work: Arena) =
    use scope = Temporary.Open(work)
    let mutable draft = StrBuilder.Create(work)
    for i in 0 .. 49 do
        draft.Append(i) |> ignore
        draft.Append(' ') |> ignore
    let text = draft.ToArenaString(work)
    if isNull text then 0 else text.Length
// docs:end

#if REJECT
let mutable saved: string = null
let badSave (work: Arena) =
    use scope = Temporary.Open(work)
    let mutable draft = StrBuilder.Create(work)
    saved <- draft.ToArenaString(work)

let badReturn (number: int) =
    use scope = Temporary.Open()
    String.Format("{0}", number)

let badDraft (work: Arena) =
    use scope = Temporary.Open(work)
    StrBuilder.Create(work)

let badWrong (work: Arena) (other: Arena) =
    use scope = Temporary.Open(work)
    StrBuilder.Create(other) |> ignore

let badCopy (work: Arena) (other: Arena) =
    use scope = Temporary.Open(work)
    let mutable draft = StrBuilder.Create(work)
    draft.ToArenaString(other) |> ignore

let badOlder (work: Arena) (outside: StrBuilder) useOutside =
    use scope = Temporary.Open(work)
    let mutable draft = if useOutside then outside else StrBuilder.Create(work)
    draft.Append('!') |> ignore

let badArray (args: obj[]) =
    use scope = Temporary.Open()
    Console.WriteLine("{0}", args)

let badObject (value: obj) =
    use scope = Temporary.Open()
    Console.WriteLine("{0}", value)

let badCustom (provider: IFormatProvider) (value: int) =
    use scope = Temporary.Open()
    String.Format(provider, "{0}", value) |> ignore

let badLate (work: Arena) =
    let mutable draft =
        use scope = Temporary.Open(work)
        StrBuilder.Create(work)
    draft.Append('!') |> ignore
#endif

[<EntryPoint; Safety "All uses of the builder have finished before Destroy.">]
let main _ =
    let work = Arena.Create(4096un)
    let mutable kept = StrBuilder.Create(work)
    kept.Append("kept") |> ignore
    let used = work.Used
    let mutable before = 0L
    for i in 0 .. 100 do
        if not (keepsScale 1234.50M) then exit 4
        printValues ()
        printFormats 1234567 (0.1 + 0.2)
        printLine work 3 "apple"
        printLine work 12 "melon"
        printLetter work 12.5m
        edit work
        if draftLength work <> 140 then exit 1
        if work.Used <> used || kept.Length <> 4 || kept[0] <> 'k' then exit 2
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then exit 3
    work.Destroy()
    0
