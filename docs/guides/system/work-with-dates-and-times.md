---
title: Work with dates and times
index: 7
---

# Work with dates and times

This page shows how to build dates, calculate with them, print them, read them from text and convert
between time zones. The types are .NET's own: `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`
and `TimeSpan`. Most .NET code for dates works unchanged. Two things are missing: `ParseExact`, and
the database of the world's time zones.

To measure how long some code takes, see [Measure how long something takes](#measure-how-long-something-takes).

## Calculate with a date

A film starts on 24 December at 22:30 and lasts three hours. When does it end?

```csharp no-sample
var start = new DateTime(2026, 12, 24, 22, 30, 0);
DateTime end = start.AddHours(3);
Console.WriteLine($"{end:yyyy-MM-dd HH:mm}");
Console.WriteLine($"{end - start}");
```

```text
2026-12-25 01:30
03:00:00
```

`AddHours` returns a new date and leaves `start` as it was. Subtracting two dates gives a
`TimeSpan`, which is a length of time. There is also `AddDays`, `AddMonths` and so on. If the day
doesn't exist in the new month, `AddMonths` moves it back: 31 January plus one month is 28 February.

These types are small values (structs), not objects, so calculating with them uses no extra memory. `Console.WriteLine($"...")`
prints them without creating a string. `Console.WriteLine(end - start)` would create one, 62 bytes that stay in memory until
the program ends.

## Choose the right type

Each type keeps different information:

```text
  DateOnly        2026-12-24                a day, without a time
  TimeOnly                   22:30          a time of day, without a date
  DateTime        2026-12-24 22:30          a day and a time, but not where
  DateTimeOffset  2026-12-24 22:30 +03:00   a day, a time, and how far the
                                            clock is from UTC
  TimeSpan        1.02:03:04.5              a length of time: 1 day, 2 hours,
                                            3 minutes, 4.5 seconds
```

| You want to store | Use |
|---|---|
| the time a shop opens every day | `TimeOnly` |
| the day a shop is closed | `DateOnly` |
| how long something took | `TimeSpan` |
| the moment an order was placed | `DateTimeOffset` |
| a date and time that you only show, or that is always UTC | `DateTime` |

Why not `DateTime` for the order? 09:00 in Oslo and 09:00 in Tokyo are two different moments. A
`DateTime` stores only the 09:00. A `DateTimeOffset` also stores the distance from UTC, the
world's reference time, so you can compare the two:

```csharp no-sample
var oslo = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(2));
var tokyo = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(9));
Console.WriteLine(tokyo < oslo);
Console.WriteLine($"{oslo - tokyo}");
```

```text
True
07:00:00
```

For an appointment in the future, save the time zone too. A country can change its distance from
UTC before the day comes.

## Print a date

Put the format after a colon inside `$"..."`, or pass it to `ToString`. Both .NET's one-letter
formats and your own patterns work. In the examples below, `t` is 5 March 2026, 14:07:09 and 45
milliseconds. `Is(name, actual, expected)` is the sample's own check that the second value equals
the third, so the last text on each line is what you get:

<!-- sample: samples/Dates.cs formats -->
```csharp
Is("round trip", t.ToString("o"), "2026-03-05T14:07:09.0450000");
Is("sortable", t.ToString("s"), "2026-03-05T14:07:09");
Is("RFC 1123", t.ToString("R"), "Thu, 05 Mar 2026 14:07:09 GMT");
Is("short date", t.ToString("d"), "03/05/2026");
Is("long date", t.ToString("D"), "Thursday, 05 March 2026");
Is("custom", t.ToString("yyyy-MM-dd HH:mm:ss.fff"), "2026-03-05 14:07:09.045");
Is("names and 12 hours", t.ToString("dddd d MMMM, h:mm tt"),
    "Thursday 5 March, 2:07 PM");
Is("literals", t.ToString("'at' HH\\h"), "at 14h");
```

### Print dates in a loop

Each `ToString` creates a string. When you need it only for one call,
open a [temporary scope](../../memory/temporary/temporary-scopes-newer.html) inside
the function that prints it. The scope frees the strings when the
function returns. The scoped examples here need a native SDK build
newer than 0.27.0.

A program starts with the invariant culture, which uses English names.
To print the long date in German, look up the
[built-in culture](../text/use-cultures-and-sort-text.html#built-in-cultures)
once before the loop. Import `System` and `System.Globalization`.

<!-- sample: sdk/test/fixtures/temporarydates/Program.cs setup -->
```csharp
var german = CultureInfo.GetCultureInfo("de-DE");
var day = new DateTime(2026, 3, 5, 14, 7, 9, 45);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydates/Program.fs setup -->
```fsharp no-check reason="the temporary_dates SDK test builds and runs it"
let german = CultureInfo.GetCultureInfo("de-DE")
let day = DateTime(2026, 3, 5, 14, 7, 9, 45)
```

Pass `day` and `german` to this function. The round-trip format stays the
same in any culture. The long date uses the names from the culture you pass.

<!-- sample: sdk/test/fixtures/temporarydates/Program.cs formats -->
```csharp
static void PrintDate(DateTime day, CultureInfo culture)
{
    using var scope = Temporary.Open();
    Console.WriteLine(day.ToString("o"));
    Console.WriteLine(day.ToString("D", culture));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydates/Program.fs formats -->
```fsharp no-check reason="the temporary_dates SDK test builds and runs it"
let printDate (day: DateTime) (culture: CultureInfo) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString("o"))
    Console.WriteLine(day.ToString("D", culture))
```

```text
2026-03-05T14:07:09.0450000
Donnerstag, 5. März 2026
```

The date and the culture can be used again after the call. The SDK refuses
to return either string from the function because the scope would free it
before the caller could use it.

A letter that isn't a format, such as `"Q"`, throws a `FormatException` with the message
`Input string was not in a correct format.`

### Printing many dates

`ToString` creates a new string. A native Zero program has no garbage collector, so that string
normally stays in memory until the program ends. For a few dates this doesn't matter. In a loop, use
one of these:

- [Open a temporary scope](#print-dates-in-a-loop) if you need a string for one call.
- `Console.WriteLine($"{t:yyyy-MM-dd}")` prints the date directly and creates no string.
- `TryFormat` writes the text into a buffer that you reuse.
- `Str.Format(arena, $"{t:o}")` creates the string in an
  [arena](../../reference/glossary.html#arena), a block of memory that you free yourself when you no
  longer need the text.

Here is how to print three days in German. The C# example writes into a small
buffer. The F# example frees each string as soon as it has been printed.

```csharp no-sample
using System;
using System.Globalization;

static class Program
{
    // Looked up once, used by every call.
    static readonly CultureInfo s_german =
        CultureInfo.GetCultureInfo("de-DE");

    static void PrintDay(DateTime day)
    {
        Span<char> text = stackalloc char[64];
        if (day.TryFormat(text, out int length, "D", s_german))
            Console.WriteLine(text[..length]);
    }

    static void Main()
    {
        var day = new DateTime(2026, 3, 5);
        for (int i = 0; i < 3; i++)
            PrintDay(day.AddDays(i));
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="checked with the native SDK"
open System
open System.Globalization

let german = CultureInfo.GetCultureInfo("de-DE")

let printDay (culture: CultureInfo) (day: DateTime) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString("D", culture))

let day = DateTime(2026, 3, 5)
for i in 0 .. 2 do
    printDay german (day.AddDays(float i))
```

```text
Donnerstag, 5. März 2026
Freitag, 6. März 2026
Samstag, 7. März 2026
```

<span class="lang-text" data-lang="csharp">`stackalloc char[64]` makes a buffer that disappears when
the function returns. If the text is longer than the buffer, `TryFormat` returns `false`.</span><span class="lang-text" data-lang="fsharp">The
scope belongs inside `printDay`. A scope around the loop would keep all three strings
until the loop ended.</span>

## Read a date from text

Text from a user can be wrong, so use `TryParse`. It returns `false` for text that isn't a date:

```csharp no-sample
if (DateOnly.TryParse("24 Dec 2026", out DateOnly due))
    Console.WriteLine($"{due:yyyy-MM-dd}");
if (!DateOnly.TryParse("soon", out _))
    Console.WriteLine("That isn't a date.");
```

```text
2026-12-24
That isn't a date.
```

`Parse` is for text that must be right, for example from a file your own program wrote. It throws
when the text is wrong: `String '2026-02-30' was not recognized as a valid DateOnly.`

<!-- sample: samples/DateParsing.cs parse-date -->
```csharp
DateOnly day = DateOnly.Parse("2024-02-29");
DateTimeOffset instant = DateTimeOffset.Parse("2024-02-29T10:45:00+02:00");
TimeSpan duration = TimeSpan.Parse("1.02:03:04.005");
bool valid = DateTime.TryParse("2024-02-29T08:45:00Z", out var local);
```

These formats are accepted:

- ISO dates such as `2024-02-29` and `2024-02-29T08:45:00Z`. Use these to exchange dates with other
  programs.
- Dates with numbers only, in the order of month and day that the culture uses. Write the year with
  four digits.
- Dates such as `1 Dec 2026`.
- For a `TimeOnly`: `09:30`, `09:30:15.5` or `9:30 PM`. A format provider can also
  supply its own time separator and AM and PM designators.
- For a `TimeSpan`: a number of days (`90`), `hh:mm`, or `[d.]hh:mm:ss[.fffffff]`.

.NET accepts more than this. `ParseExact`, the style flags and the full set of
culture patterns aren't available.

**What happens to the time zone in the text?** If the text has none, `DateTime.Parse` gives a date
whose `Kind` is `Unspecified`. If the text ends with `Z` (UTC) or an offset such as `+02:00`,
`DateTime.Parse` converts it to local time. To keep the offset from the text, use
`DateTimeOffset.Parse`. For text without an offset, `DateTimeOffset` uses the local one for that
date.

For dates inside JSON, use [the JSON reader](../formats/read-and-write-json.html#dates). It follows
JSON's own rules and keeps a trailing `Z` as UTC.

## More with each type

The following pieces come from the `Dates` sample. `Check(name, condition)` states that the
condition is true, and `Is` compares two texts as before.

**`DateTime`.** `DateTimeKind.Utc` marks the date as UTC:

<!-- sample: samples/Dates.cs build -->
```csharp
DateTime landing = new DateTime(1969, 7, 20, 20, 17, 40, DateTimeKind.Utc);
Check("parts", landing.Year == 1969 && landing.Month == 7
    && landing.Day == 20 && landing.Hour == 20 && landing.Minute == 17);
Check("day of the week", landing.DayOfWeek == DayOfWeek.Sunday);
Check("day of the year", landing.DayOfYear == 201);
Check("Kind", landing.Kind == DateTimeKind.Utc);

DateTime later = landing.AddDays(1.5).AddMonths(6);
Is("AddDays, AddMonths", later.ToString("o"), "1970-01-22T08:17:40.0000000Z");
TimeSpan between = new DateTime(2026, 1, 1) - new DateTime(2000, 1, 1);
Check("subtracting gives a TimeSpan", between.Days == 9497);
```

A result outside the years 1 to 9999 throws `ArgumentOutOfRangeException`.

**`DateTimeOffset`.** Two values are equal when they are the same moment, even if their offsets
differ:

<!-- sample: samples/Dates.cs offsets -->
```csharp
DateTimeOffset meeting =
    new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(3));
Is("with its offset", meeting.ToString("o"),
    "2026-06-01T09:00:00.0000000+03:00");
Is("the same instant in UTC", meeting.ToUniversalTime().ToString("o"),
    "2026-06-01T06:00:00.0000000+00:00");
Check("equal across offsets",
    meeting == meeting.ToOffset(TimeSpan.FromHours(-5)));
Check("Unix seconds", meeting.ToUnixTimeSeconds() == 1780293600
    && DateTimeOffset.FromUnixTimeSeconds(1780293600) == meeting);
```

**`DateOnly` and `TimeOnly`.** Adding hours to a `TimeOnly` can go past midnight. `wrappedDays`
tells you how many times it did:

<!-- sample: samples/Dates.cs dateonly -->
```csharp
DateOnly due = new DateOnly(2026, 12, 24);
Is("a date", due.ToString("o"), "2026-12-24");
Check("days between",
    due.DayNumber - new DateOnly(2026, 11, 28).DayNumber == 26);
TimeOnly start = new TimeOnly(22, 30);
TimeOnly end = start.Add(TimeSpan.FromHours(3), out int wrappedDays);
Check("wraps past midnight", end == new TimeOnly(1, 30) && wrappedDays == 1);
Check("IsBetween across midnight", new TimeOnly(23, 0).IsBetween(start, end));
```

**`TimeSpan`.** `FromHours(1, 30)` takes whole numbers and is exact. `FromHours(1.5)` takes a
`double` and cuts off anything smaller than 100 nanoseconds. Both are as in .NET:

<!-- sample: samples/Dates.cs timespan -->
```csharp
TimeSpan span = new TimeSpan(1, 2, 3, 4, 500);
Is("constant", span.ToString(), "1.02:03:04.5000000");
Is("general", span.ToString("g"), "1:2:03:04.5");
Is("custom", span.ToString("hh\\:mm\\:ss"), "02:03:04");
Check("exact from integers",
    TimeSpan.FromHours(1, 30) == TimeSpan.FromMinutes(90));
Check("multiply", span * 2 == new TimeSpan(2, 4, 6, 9));
```

### Print a meeting time and a duration

The calculations above work on values. Only the formatted strings need
to be freed. Use the same scope for the strings you need together.
Pass `meeting`, `due` and `start` from the examples above and a duration
of three hours, `TimeSpan.FromHours(3)`.

<!-- sample: sdk/test/fixtures/temporarydates/Program.cs times -->
```csharp
static void PrintMeeting(DateTimeOffset meeting, DateOnly due,
    TimeOnly start, TimeSpan length)
{
    using var scope = Temporary.Open();
    Console.WriteLine(meeting.ToString("o"));
    Console.WriteLine(meeting.ToUniversalTime().ToString("o"));
    Console.WriteLine(due.ToString("o"));
    Console.WriteLine(start.ToString("HH:mm"));
    Console.WriteLine(length.ToString());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydates/Program.fs times -->
```fsharp no-check reason="the temporary_dates SDK test builds and runs it"
let printMeeting (meeting: DateTimeOffset) (due: DateOnly)
                 (start: TimeOnly) (length: TimeSpan) =
    use scope = Temporary.Open()
    Console.WriteLine(meeting.ToString("o"))
    Console.WriteLine(meeting.ToUniversalTime().ToString("o"))
    Console.WriteLine(due.ToString("o"))
    Console.WriteLine(start.ToString("HH:mm"))
    Console.WriteLine(length.ToString())
```

```text
2026-06-01T09:00:00.0000000+03:00
2026-06-01T06:00:00.0000000+00:00
2026-12-24
22:30
03:00:00
```

The first two lines show the same instant. The last line is the duration,
so it stays three hours even when the meeting ends the next day.

## Time zones and local time

`DateTime.Now`, `DateTimeOffset.Now` and `ToLocalTime` use the time zone of the computer, with its
daylight saving time. That is the only real time zone the program knows, apart from UTC. There is no
database of the others, so asking for one by name throws `TimeZoneNotFoundException`:

```text
The time zone ID 'Asia/Tokyo' was not found on the local computer.
```

You can make a zone with a fixed distance from UTC yourself. It can't have daylight saving time:

<!-- sample: samples/Dates.cs zones -->
```csharp
TimeZoneInfo india = TimeZoneInfo.CreateCustomTimeZone(
    "India", new TimeSpan(5, 30, 0), "India", "India Standard Time");
DateTime noonUtc = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
Is("to a zone", TimeZoneInfo.ConvertTime(noonUtc, india).ToString("o"),
    "2026-01-15T17:30:00.0000000");
DateTime inIndia = new DateTime(2026, 1, 15, 17, 30, 0);
Check("and back",
    TimeZoneInfo.ConvertTimeToUtc(inIndia, india) == noonUtc);

TimeSpan local = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
Check("Now is UtcNow plus the local offset",
    Math.Abs((DateTime.Now - DateTime.UtcNow - local).TotalSeconds) < 2);
```

A time zone is an object of 64 bytes. Create it once and keep it, for example in a `static readonly` field. Converting a date
with it creates nothing.

Where the program gets the local time zone:

| Target | Local time |
|---|---|
| Linux, macOS, iOS, Android | the system's time zone. Its `Id` is the value of `TZ`, or the zone that `/etc/localtime` points to |
| Windows | the system's settings. The `Id` is the value of `TZ`, or `"Local"` |
| WebAssembly, DOS, UEFI, C64, microcontrollers | none: local time is the same as UTC |

DOS and UEFI programs read the PC's clock, which usually shows local time. On those two, `UtcNow` is
therefore really the local time.

When the clocks change, one hour happens twice in autumn and one hour is skipped in spring. A local
time in such an hour counts as standard time, as in .NET. Offsets from the time before standard time
zones are rounded to whole minutes, also as in .NET.

## Use your own names and patterns

If no built-in culture fits, create a `DateTimeFormatInfo` once before the
loop. The last entry in the month array is empty because the Gregorian
calendar has no thirteenth month. Next to a day number, .NET uses the
genitive names, so set both arrays.

<!-- sample: sdk/test/fixtures/temporarydates/Program.cs rules -->
```csharp
string[] months = { "Januar", "Februar", "März", "April", "Mai", "Juni",
    "Juli", "August", "September", "Oktober", "November", "Dezember", "" };
var rules = new DateTimeFormatInfo
{
    ShortDatePattern = "dd.MM.yyyy",
    LongTimePattern = "HH:mm:ss",
    DayNames = new[] { "Sonntag", "Montag", "Dienstag", "Mittwoch",
        "Donnerstag", "Freitag", "Samstag" },
    MonthNames = months,
    MonthGenitiveNames = months
};
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydates/Program.fs rules -->
```fsharp no-check reason="the temporary_dates SDK test builds and runs it"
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
```

Pass the `day` from [the first loop](#print-dates-in-a-loop) and `rules`
to this function. Each call frees the two strings and keeps the rules
for the next call.

<!-- sample: sdk/test/fixtures/temporarydates/Program.cs custom -->
```csharp
static void PrintCustom(DateTime day, DateTimeFormatInfo rules)
{
    using var scope = Temporary.Open();
    Console.WriteLine(day.ToString("d", rules));
    Console.WriteLine(day.ToString("dddd, d. MMMM yyyy", rules));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydates/Program.fs custom -->
```fsharp no-check reason="the temporary_dates SDK test builds and runs it"
let printCustom (day: DateTime) (rules: DateTimeFormatInfo) =
    use scope = Temporary.Open()
    Console.WriteLine(day.ToString("d", rules))
    Console.WriteLine(day.ToString("dddd, d. MMMM yyyy", rules))
```

```text
05.03.2026
Donnerstag, 5. März 2026
```

You can change names, patterns, separators and AM/PM texts. The formats `"o"`, `"r"`, `"s"` and
`"u"` always stay the same, as in .NET, because programs use them to exchange dates.

<a id="the-date-on-a-small-target-clock-and-calendartime"></a>

## Get the date on a very small machine

`DateTime` brings a lot of code with it. On a Commodore 64 or a microcontroller, where every
kilobyte counts, use the smaller `Clock` class. `Clock.UtcNow` gives a `CalendarTime`, a struct with
the year, month, day, time and day of the week as fields.

Create an [arena](../../reference/glossary.html#arena) once before the loop.
Pass it as `work` and pass `Clock.UtcNow` as `now`. The function builds a
line, prints it and restores the arena to its previous position. Anything
already in the arena stays there.

<!-- sample: sdk/test/fixtures/temporarydates/Program.cs clock -->
```csharp
static void PrintClock(Arena work, CalendarTime now)
{
    using var scope = Temporary.Open(work);
    var text = StrBuilder.Create(work);
    text.Append($"{now.Year}-{now.Month:D2}-{now.Day:D2} "
        + $"{now.Hour:D2}:{now.Minute:D2}:{now.Second:D2}");
    Console.WriteLine(text.AsSpan());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydates/Program.fs clock -->
```fsharp no-check reason="the temporary_dates SDK test builds and runs it"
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
```

For example, a reading at 14:07:09 UTC on 5 March 2026 prints:

```text
2026-03-05 14:07:09
```

Use the same arena parameter for `Temporary.Open` and `StrBuilder.Create`.
Finish using the builder and its span before the function returns.

`Clock.UnixSeconds` and `Clock.UnixMilliseconds` count from 1 January 1970, 00:00 UTC.
`CalendarTime.FromUnixMilliseconds` and `ToUnixMilliseconds` convert between the two for the years 1
to 9999. `CalendarTime` knows no time zones.

The C64 has no date at all: its clock counts from when the machine was switched on.

On all larger machines use `DateTime`. It can do everything `CalendarTime` does, and more.

<a id="whats-different-from-net"></a>
<a id="whats-different-from.net"></a>

## What's different from .NET

- **No `ParseExact`.** `Parse` and `TryParse` read the
  [formats listed above](#read-a-date-from-text).
- **No time zone database.** `FindSystemTimeZoneById` knows `"UTC"` and the local zone's `Id`.
  `CreateCustomTimeZone` makes zones with a fixed offset.
- **On Windows**, the local zone's names are not the names Windows uses. Dates before 1970 or after
  3000 use the offset of the nearest year in that range.
- **Only the Gregorian calendar.** The overloads that take a `Calendar` aren't available, and
  neither are `IConvertible` and serialization.
- **`Stopwatch` ticks** are always nanoseconds. See
  [Measure how long something takes](#stopwatch-ticks).

## Measure how long something takes

To find out how long a part of your program takes, use `Stopwatch`, as in .NET. This part shows
how, how precise the result is on each machine, and how to test code that depends on the time.

### Time a piece of code

This example measures a pause of a quarter of a second:

```csharp no-sample
using System;
using System.Diagnostics;

Stopwatch watch = Stopwatch.StartNew();
Fiber.Sleep(250);                       // the work to measure
watch.Stop();
Console.WriteLine($"{watch.ElapsedMilliseconds} ms");
```

On one Mac it printed:

```text
254 ms
```

`StartNew` starts the clock and `Stop` stops it. `Fiber.Sleep` is this library's pause and stands
for your own work here. `ElapsedMilliseconds` gives whole milliseconds, and `Elapsed` gives a
`TimeSpan`, which also has the parts of a millisecond.

Don't measure by subtracting two values of `DateTime.Now`. Someone, or the system itself, can change
the time of day while your code runs. `Stopwatch` uses a clock that only goes forward.

### Get a result you can trust

Very short work gives a poor result, because the clock moves in steps. How large a step is depends
on the machine:

| Target | One step of the clock |
|---|---|
| Linux, macOS, Windows, UEFI | well under a microsecond |
| DOS | about a millisecond |
| Commodore 64 | a sixtieth of a second |

Measure something that takes many steps. If your code is faster than that, run it in a loop and
divide:

<!-- sample: samples/Dates.cs stopwatch -->
```csharp
Stopwatch watch = Stopwatch.StartNew();
long sum = 0;
for (int i = 0; i < 100_000; i++)
    sum += i;
watch.Stop();
TimeSpan took = watch.Elapsed;
```

Use the result of the loop afterwards, for example by printing `sum`. If nothing uses it, the
compiler may leave the loop out, and you measure nothing.

Build in Release mode (`dotnet run -c Release`) when you want to know how fast the finished program
is.

<a id="without-an-object"></a>

### Measure without creating an object

`Stopwatch` is a class. If you measure inside a loop, or on a very small machine, read the clock
yourself. `Clock.Monotonic` is a number of nanoseconds, so you subtract the first reading from the
second. *Monotonic* means that the clock never goes back:

<!-- sample: samples/Dice.cs time -->
```csharp
long start = Clock.Monotonic;
long sum = 0;
for (int i = 0; i < 1_000_000; i++)
    sum += Opaque(i);
long elapsed = Clock.Monotonic - start; // nanoseconds
```

`Opaque` is a small method in the sample. It hides the number from the compiler, so that the loop is
really executed.

`Stopwatch.GetTimestamp()` and `Stopwatch.GetElapsedTime(start)` do the same with .NET's names:

```csharp no-sample
long start = Stopwatch.GetTimestamp();
DoWork();
TimeSpan took = Stopwatch.GetElapsedTime(start);
```

If milliseconds are enough, subtract two readings of `Environment.TickCount64`.

<a id="stopwatch-ticks"></a>

### `Stopwatch` ticks are nanoseconds

`ElapsedTicks` and `GetTimestamp` count in ticks of the stopwatch. Here a tick is one nanosecond on
every target, and `Stopwatch.Frequency` is 1,000,000,000. In .NET it depends on the system: a tick
is one nanosecond on Linux and 100 nanoseconds on Windows.

A `TimeSpan` also has ticks, and those are always 100 nanoseconds. So don't make a `TimeSpan` from
`ElapsedTicks`. Use `Elapsed` or `GetElapsedTime`, which convert correctly. If you calculate with
ticks yourself, divide by `Stopwatch.Frequency`.

### Test code that depends on time

A test for "the session ends after 30 minutes" shouldn't take 30 minutes. Let your code ask a
`TimeProvider` for the time. In the program, pass `TimeProvider.System`, which has `GetUtcNow`,
`GetTimestamp` and `CreateTimer`. In a test, pass a class of your own that returns any time you
like. [Use another clock](../concurrency/use-timers.html#use-another-clock) has an example.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`samples/Dates.cs`
runs the date calculations and `samples/Dice.cs` uses `Clock`. The SDK test
`temporary_dates` checks the original date excerpts inside a scope and runs the
scoped C# and F# examples for 100 calls after a warm-up. It checks the output,
arena usage and total allocated bytes.
`scripts/datetime-check/check-datetime.sh` compares dates with .NET's over millions of values, in
nine time zones.
