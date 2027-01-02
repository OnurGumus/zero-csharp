open System
open System.Globalization

// docs:film
let showFilm () =
    let start = DateTime(2026, 12, 24, 22, 30, 0)
    let finish = start.AddHours(3.0)
    let duration = finish - start
    use scope = Temporary.Open()
    Console.WriteLine(finish.ToString("yyyy-MM-dd HH:mm"))
    Console.WriteLine(duration.ToString())
// docs:end

// docs:compare
let compareStarts () =
    let oslo = DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(2.0))
    let tokyo = DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(9.0))
    Console.WriteLine(DateTimeOffset.Compare(tokyo, oslo) < 0)
    let gap = oslo - tokyo
    use scope = Temporary.Open()
    Console.WriteLine(gap.ToString())
// docs:end

// docs:formats
let printDate (day: DateTime) (culture: CultureInfo) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString("o"))
    Console.WriteLine(day.ToString("D", culture))
// docs:end

// docs:times
let printMeeting (meeting: DateTimeOffset) (due: DateOnly)
                 (start: TimeOnly) (length: TimeSpan) =
    use scope = Temporary.Open()
    Console.WriteLine(meeting.ToString("o"))
    Console.WriteLine(meeting.ToUniversalTime().ToString("o"))
    Console.WriteLine(due.ToString("o"))
    Console.WriteLine(start.ToString("HH:mm"))
    Console.WriteLine(length.ToString())
// docs:end

// docs:custom
let printCustom (day: DateTime) (rules: DateTimeFormatInfo) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString("d", rules))
    Console.WriteLine(day.ToString("dddd, d. MMMM yyyy", rules))
// docs:end

// docs:clock
let twoDigits (value: int) = value.ToString("D2")

let printClock (work: Arena) (now: CalendarTime) =
    use scope = Temporary.Open(work)
    let mutable text = StrBuilder.Create(work)
    text.Append(now.Year) |> ignore
    text.Append('-') |> ignore
    text.Append(twoDigits now.Month) |> ignore
    text.Append('-') |> ignore
    text.Append(twoDigits now.Day) |> ignore
    text.Append(' ') |> ignore
    text.Append(twoDigits now.Hour) |> ignore
    text.Append(':') |> ignore
    text.Append(twoDigits now.Minute) |> ignore
    text.Append(':') |> ignore
    text.Append(twoDigits now.Second) |> ignore
    Console.WriteLine(text.AsSpan())
// docs:end

#if REJECT
let mutable saved: string = null
let badSave (due: DateOnly) =
    use scope = Temporary.Open()
    saved <- due.ToString("o")

let badReturn (length: TimeSpan) =
    use scope = Temporary.Open()
    length.ToString()

let badProvider (time: TimeOnly) (other: IFormatProvider) =
    use scope = Temporary.Open()
    Console.WriteLine(time.ToString("t", other))

let badDate (date: DateTimeOffset) (other: IFormatProvider) =
    use scope = Temporary.Open()
    Console.WriteLine(date.ToString("D", other))

let badInterval (length: TimeSpan) (other: IFormatProvider) =
    use scope = Temporary.Open()
    Console.WriteLine(length.ToString("g", other))
#endif

[<EntryPoint; Safety "The clock text has been printed before Destroy.">]
let main _ =
    // docs:setup
    let german = CultureInfo.GetCultureInfo("de-DE")
    let day = DateTime(2026, 3, 5, 14, 7, 9, 45)
    // docs:end
    // docs:rules
    let months =
        [| "Januar"; "Februar"; "März"; "April"; "Mai"; "Juni"; "Juli"
           "August"; "September"; "Oktober"; "November"; "Dezember"; "" |]
    let rules = DateTimeFormatInfo()
    rules.ShortDatePattern <- "dd.MM.yyyy"
    rules.LongTimePattern <- "HH:mm:ss"
    rules.DayNames <-
        [| "Sonntag"; "Montag"; "Dienstag"; "Mittwoch"
           "Donnerstag"; "Freitag"; "Samstag" |]
    rules.MonthNames <- months
    rules.MonthGenitiveNames <- months
    // docs:end
    let meeting = DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(3))
    let due = DateOnly(2026, 12, 24)
    let start = TimeOnly(22, 30)
    let length = TimeSpan.FromHours(3)
    let work = Arena.Create(4096un)
    let now = CalendarTime.FromUnixMilliseconds(1772719629045L)
    let mutable before = 0L
    for i in 0 .. 100 do
        showFilm ()
        compareStarts ()
        printDate day german
        printMeeting meeting due start length
        printCustom day rules
        printClock work now
        if work.Used <> 0un then exit 1
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then exit 2
    work.Destroy()
    0
