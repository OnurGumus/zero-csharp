open System
open System.Globalization

// docs:price
let printPrice (culture: CultureInfo) (day: DateTime) (price: decimal) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString("D", culture))
    Console.WriteLine(price.ToString("N2", culture))
// docs:end

// docs:numbers
let printNumbers (german: CultureInfo) (hindi: CultureInfo) =
    use scope = Temporary.Open()
    Console.WriteLine((1234567.891).ToString("N2", german))
    Console.WriteLine((1234.5M).ToString("C", german))
    Console.WriteLine((12345678).ToString("N0", hindi))
// docs:end

// docs:date
let printDate (day: DateTime) (format: string) (culture: CultureInfo) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString(format, culture))
// docs:end

// docs:current
let printCurrent (word: string) (number: double) =
    use scope = Temporary.Open()
    Console.WriteLine(word.ToUpper())
    Console.WriteLine(number.ToString("G"))
// docs:end

// docs:invariant
let printInvariant (number: double) =
    use scope = Temporary.Open()
    Console.WriteLine(number.ToString("N1", CultureInfo.InvariantCulture))
// docs:end

// docs:casing
let printCase (turkish: CultureInfo) =
    use scope = Temporary.Open()
    Console.WriteLine("istanbul".ToUpper(turkish))
    Console.WriteLine("ISPARTA".ToLower(turkish))
    Console.WriteLine("istanbul".ToUpperInvariant())
// docs:end

// docs:money
let printMoney (rules: NumberFormatInfo) (amount: decimal) =
    use scope = Temporary.Open()
    Console.WriteLine(amount.ToString("C", rules))
// docs:end

let shortDate (day: DateTime) (rules: DateTimeFormatInfo) =
    use scope = Temporary.Open()
    day.ToString("d", rules) = "05.03.2026"

let localRules (day: DateTime) (culture: CultureInfo) =
    let rules = culture.DateTimeFormat
    use scope = Temporary.Open()
    day.ToString("d", rules) = "05.03.2026"

#if REJECT
let mutable saved: string = null
let badSave (day: DateTime) (culture: CultureInfo) =
    use scope = Temporary.Open()
    saved <- day.ToString("D", culture)

let badReturn (amount: decimal) (rules: NumberFormatInfo) =
    use scope = Temporary.Open()
    amount.ToString("C", rules)

let badCase (input: string) (culture: CultureInfo) =
    use scope = Temporary.Open()
    input.Trim().ToUpper(culture)

let badProvider (number: double) (provider: IFormatProvider) =
    use scope = Temporary.Open()
    Console.WriteLine(number.ToString("N1", provider))

let badDate (day: DateTime) (provider: IFormatProvider) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString("D", provider))

let badMixed (number: double) (culture: CultureInfo) (other: IFormatProvider) useOther =
    let rules = if useOther then other else culture :> IFormatProvider
    use scope = Temporary.Open()
    Console.WriteLine(number.ToString("N2", rules))

let badSet (culture: CultureInfo) =
    use scope = Temporary.Open()
    CultureInfo.CurrentCulture <- culture
#endif

[<EntryPoint>]
let main _ =
    // docs:setup
    let german = CultureInfo.GetCultureInfo("de-DE")
    let day = DateTime(2026, 3, 5, 14, 7, 9)
    // docs:end
    // docs:others
    let hindi = CultureInfo.GetCultureInfo("hi-IN")
    let japanese = CultureInfo.GetCultureInfo("ja-JP")
    let french = CultureInfo.GetCultureInfo("fr-FR")
    let american = CultureInfo.GetCultureInfo("en-US")
    // docs:end
    // docs:rules
    let rules = NumberFormatInfo()
    rules.NumberDecimalSeparator <- ","
    rules.NumberGroupSeparator <- "."
    rules.CurrencySymbol <- "₺"
    rules.CurrencyDecimalSeparator <- ","
    rules.CurrencyGroupSeparator <- "."
    rules.CurrencyPositivePattern <- 2
    rules.CurrencyNegativePattern <- 1
    // docs:end
    // docs:clone
    let mine = CultureInfo.InvariantCulture.Clone() :?> CultureInfo
    mine.NumberFormat.NumberDecimalSeparator <- ","
    mine.DateTimeFormat.ShortDatePattern <- "dd.MM.yyyy"
    // docs:end
    // docs:set
    let previous = CultureInfo.CurrentCulture
    let turkish = CultureInfo.GetCultureInfo("tr-TR")
    CultureInfo.CurrentCulture <- turkish
    // docs:end
    let mutable before = 0L
    for i in 0 .. 100 do
        // docs:prices
        printPrice german day 1234.5M
        printPrice german (day.AddDays(1.0)) 1250M
        // docs:end
        // docs:locales
        printNumbers german hindi
        printDate day "D" japanese
        printDate day "d" french
        printDate day "g" american
        // docs:end
        // docs:parse
        let value = Double.Parse("1.234,5", german)
        // docs:end
        if value <> 1234.5 then exit 1
        printCurrent "i" 1.5
        printInvariant value
        printCase turkish
        printMoney rules 1234.5M
        printMoney rules -5M
        printPrice mine day 3.25M
        printDate day "d" mine
        if not (shortDate day mine.DateTimeFormat && localRules day mine) then exit 2
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    CultureInfo.CurrentCulture <- previous
    if GC.GetTotalAllocatedBytes() = before then 0 else 3
