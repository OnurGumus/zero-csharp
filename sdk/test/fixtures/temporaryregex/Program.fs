open System

// docs:find
let findDate (date: Regex) (line: string) =
    let m = date.Match(line)
    if m.Success then
        Console.Write("found ")
        Console.Write(m.Value)
        Console.Write(" at ")
        Console.WriteLine(m.Index)
        Console.Write("year ")
        Console.WriteLine(m.Groups[1].Value)
        Console.Write("day ")
        Console.WriteLine(m.Groups[3].Value)
// docs:end

// docs:year
let yearOf (date: Regex) (line: string) =
    let m = date.Match(line)
    let mutable year = 0
    if m.Success && Int32.TryParse(m.Groups[1].Value, &year) then year
    else 0
// docs:end

// docs:sum
let sum (numbers: Regex) (line: string) =
    let mutable total = 0
    for number in numbers.Matches(line) do
        let mutable value = 0
        Str.TryParse(number.Value, &value) |> ignore
        total <- total + value
    total
// docs:end

// docs:named
let printMonth (work: Arena) (stamp: Regex) (line: string) =
    use scope = Temporary.Open(work)
    let text = stamp.Replace(work, line, "${month}/${year}")
    if not (isNull text) then Console.WriteLine(text)
// docs:end

// docs:replace
let printTurned (work: Arena) (date: Regex) (line: string) =
    use scope = Temporary.Open(work)
    let turned = date.Replace(work, line, "$3/$2/$1")
    if not (isNull turned) then Console.WriteLine(turned)
// docs:end

// docs:split
let fields (comma: Regex) (line: string) =
    let mutable count = 0
    for field in comma.Split(line) do
        count <- count + 1
    count
// docs:end

// docs:try
[<Safety "Only a bool leaves the scope.">]
let testPattern (work: Arena) (pattern: string) (line: string) =
    use scope = work.OpenScope()
    let mutable re = Unchecked.defaultof<Regex>
    let mutable error: string = null
    let mutable position = 0
    if Regex.TryCreate(work, pattern, RegexOptions.None,
                       &re, &error, &position) then
        re.IsMatch(line)
    else
        Console.Write(error)
        Console.Write(" at ")
        Console.WriteLine(position)
        false
// docs:end

let pooled (date: Regex) (line: string) =
    use scope = Temporary.Open()
    date.Replace(scope.Arena, line, "today") = "today"

let borrowed (work: Arena) (date: Regex) (line: string) =
    use scope = Temporary.Open(work)
    date.Replace(scope.Arena, line, "today") = "today"

#if REJECT
let badScopeReturn (date: Regex) (line: string) =
    use scope = Temporary.Open()
    date.Replace(scope.Arena, line, "today")

let mutable saved: string = null

let badSave (work: Arena) (date: Regex) (line: string) =
    use scope = Temporary.Open(work)
    saved <- date.Replace(work, line, "today")

let badReturn (work: Arena) (date: Regex) (line: string) =
    use scope = Temporary.Open(work)
    date.Replace(work, line, "today")

let badOther (work: Arena) (other: Arena) (date: Regex) (line: string) =
    use scope = Temporary.Open(work)
    Console.WriteLine(date.Replace(other, line, "today"))

let badPool (work: Arena) (date: Regex) (line: string) =
    use scope = Temporary.Open()
    Console.WriteLine(date.Replace(work, line, "today"))

let badBuilder (work: Arena) (date: Regex) (output: StrBuilder) =
    use scope = Temporary.Open(work)
    date.Replace(output, "2026-11-24", "today") |> ignore
#endif

[<EntryPoint; Safety "All matches and output are done before Destroy.">]
let main _ =
    // docs:date
    let work = Arena.Create(64un * 1024un)
    let date = Regex.Create(work, @"(\d{4})-(\d\d)-(\d\d)")
    // docs:end
    // docs:setup
    let numbers = Regex.Create(work, @"\d+")
    let stamp = Regex.Create(work, @"(?<year>\d{4})-(?<month>\d\d)")
    let comma = Regex.Create(work, @"\s*,\s*")
    let hello = Regex.Create(work, "hello", RegexOptions.IgnoreCase)
    let nested = Regex.Create(work, "(a+)+b")
    // docs:end
    let used = work.Used
    let mutable before = 0L
    for i in 0 .. 10 do
        // docs:run
        let line = "released on 2026-11-24, at last"
        findDate date line
        // docs:end
        if yearOf date line <> 2026 || yearOf date "no date" <> 0 then exit 1
        Console.WriteLine(sum numbers "10 20 30")
        // docs:group
        let m = stamp.Match("since 2026-11")
        if m.Success then Console.WriteLine(m.Groups["year"].Value)
        // docs:end
        printMonth work stamp "2026-11"
        if not (pooled date "2026-11-24" && borrowed work date "2026-11-24") then exit 6
        if work.Used <> used then exit 2
        // docs:lines
        printTurned work date "on 2026-11-25 and 2025-01-02"
        printTurned work date "no date"
        // docs:end
        Console.WriteLine(fields comma "a , b,c,,d")
        // docs:options
        Console.WriteLine(hello.Match("Say HeLLo").Index) // 4
        // docs:end
        if not (testPattern work "abc" "abc") ||
           testPattern work "(abc" "abc" then exit 3
        // docs:linear
        let aaa = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
        Console.WriteLine(nested.IsMatch(aaa)) // False
        // docs:end
        if work.Used <> used then exit 4
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then exit 5
    work.Destroy()
    0
