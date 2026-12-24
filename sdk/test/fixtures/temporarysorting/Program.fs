open System
open System.Collections.Generic
open System.Globalization

// docs:copy
let printSorted (words: string[]) (order: CompareInfo) options =
    use scope = Temporary.Open()
    let copy = List<string>(words.Length)
    for i = 0 to words.Length - 1 do
        copy.Add(words[i])
    copy.Sort(Comparison<string>(fun a b -> order.Compare(a, b, options)))
    for i = 0 to copy.Count - 1 do
        if i > 0 then Console.Write(" ")
        Console.Write(copy[i])
    Console.WriteLine()
// docs:end

// docs:in-place
let sortNames (names: List<string>) (compare: Comparison<string>) =
    names.Sort(compare)
    for i = 0 to names.Count - 1 do
        if i > 0 then Console.Write(" ")
        Console.Write(names[i])
    Console.WriteLine()
// docs:end

// docs:find
let find (order: CompareInfo) (line: string) (query: string) =
    let loose = CompareOptions.IgnoreCase ||| CompareOptions.IgnoreNonSpace
    order.IndexOf(line, query, loose)
// docs:end

// docs:trim
let findTrimmed (order: CompareInfo) (line: string) (query: string) =
    use scope = Temporary.Open()
    let loose = CompareOptions.IgnoreCase ||| CompareOptions.IgnoreNonSpace
    order.IndexOf(line, query.Trim(), loose)
// docs:end

// docs:case
let sameName (culture: CultureInfo) (a: string) (b: string) =
    String.Compare(a, b, culture, CompareOptions.IgnoreCase) = 0
// docs:end

// docs:kana
let findKana (japanese: CompareInfo) =
    japanese.IndexOf("ファイル名", "ｲﾙ", CompareOptions.IgnoreWidth)
// docs:end

let checkEnds (french: CompareInfo) (culture: CultureInfo) (text: string) =
    use scope = Temporary.Open()
    let word = " résumé ".Trim()
    let options = CompareOptions.IgnoreCase
    String.Compare(word, "RÉSUMÉ", culture, options) = 0 &&
    french.IsPrefix(text, word, options) &&
    french.IsSuffix(text, word, options) &&
    french.LastIndexOf(text, word, options) = text.Length - word.Length &&
    french.Compare(word, "résumé") = 0

#if REJECT
let mutable saved: string = null
let badSave (words: string[]) =
    use scope = Temporary.Open()
    let copy = List<string>()
    copy.Add(words[0])
    copy.Add(words[1])
    copy.Sort(Comparison<string>(fun a b ->
        saved <- a
        0))

let badItem (word: string) =
    use scope = Temporary.Open()
    let copy = List<string>()
    copy.Add(word)
    copy[0]

let badReturn (order: CompareInfo) =
    use scope = Temporary.Open()
    let copy = List<string>()
    copy.Sort(Comparison<string>(fun a b -> order.Compare(a, b, CompareOptions.None)))
    copy

let badUnknown (compare: Comparison<string>) =
    use scope = Temporary.Open()
    let copy = List<string>()
    copy.Sort(compare)

let badChoice (order: CompareInfo) (other: Comparison<string>) flag =
    use scope = Temporary.Open()
    let copy = List<string>()
    let compare =
        if flag then Comparison<string>(fun a b -> order.Compare(a, b, CompareOptions.None))
        else other
    copy.Sort(compare)

let badOuter (names: List<string>) (order: CompareInfo) =
    use scope = Temporary.Open()
    names.Sort(Comparison<string>(fun a b -> order.Compare(a, b, CompareOptions.None)))
#endif

[<EntryPoint>]
let main _ =
    // docs:setup
    let swedish = CultureInfo.GetCultureInfo("sv-SE").CompareInfo
    let bySwedish = Comparison<string>(fun a b -> swedish.Compare(a, b))
    let names = List<string>()
    names.Add("zon")
    names.Add("öl")
    names.Add("ost")
    // docs:end
    // docs:orders
    let german = CultureInfo.GetCultureInfo("de-DE").CompareInfo
    let turkish = CultureInfo.GetCultureInfo("tr-TR")
    let american = CultureInfo.GetCultureInfo("en-US")
    let chinese = CultureInfo.GetCultureInfo("zh-CN").CompareInfo
    let french = CultureInfo.GetCultureInfo("fr-FR").CompareInfo
    let japanese = CultureInfo.GetCultureInfo("ja-JP").CompareInfo
    // docs:end
    // docs:words
    let words = [| "ılık"; "ilaç"; "çay"; "cami"; "ısı"; "İzmir" |]
    let shortWords = [| "zon"; "öl"; "ost" |]
    let places = [| "中国"; "北京"; "上海" |]
    let files = [| "file10"; "file2"; "File3"; "file1" |]
    // docs:end
    let longText = "RÉSUMÉ" + String('x', 300) + "résumé"
    let mutable before = 0L
    for i in 0 .. 100 do
        // docs:sort
        sortNames names bySwedish
        // docs:end
        // docs:show
        printSorted words turkish.CompareInfo CompareOptions.None
        printSorted words american.CompareInfo CompareOptions.None
        printSorted shortWords swedish CompareOptions.None
        printSorted shortWords german CompareOptions.None
        printSorted places chinese CompareOptions.None
        // docs:end
        // docs:files
        printSorted files american.CompareInfo CompareOptions.NumericOrdering
        printSorted files american.CompareInfo CompareOptions.None
        // docs:end
        if words[0] <> "ılık" || shortWords[0] <> "zon" || files[0] <> "file10" then exit 1
        if not (sameName turkish "İSTANBUL" "istanbul") ||
           sameName american "İSTANBUL" "istanbul" then exit 2
        if find french "Un résumé" "RESUME" <> 3 ||
           findTrimmed french "Un résumé" " RESUME " <> 3 ||
           find french longText "missing" <> -1 ||
           not (checkEnds french american longText) then exit 3
        if findKana japanese <> 2 then exit 4
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() = before then 0 else 5
